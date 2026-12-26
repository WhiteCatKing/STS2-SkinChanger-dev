using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.RestSite;

namespace WhiteCat.Czn;

internal static class CampCompanion
{
    private const string Slot = "WhiteCatCznCampCompanion";
    private static MethodInfo Resolve = null!;
    private static PropertyInfo Follow = null!, Provider = null!;

    internal static void Install(Harmony hooks, Assembly sc)
    {
        Resolve = AccessTools.Method(sc.GetType("STS2SkinChanger.Core.MultiplayerSkinSync", true),
            "ResolveCompanionSelection", [typeof(Player), typeof(string), typeof(Creature)]);
        Follow = AccessTools.Property(Resolve.ReturnType, "FollowsOwnerBody") ?? throw new MissingMemberException("FollowsOwnerBody");
        Provider = AccessTools.Property(Resolve.ReturnType, "OwnerEffectiveProviderId") ?? throw new MissingMemberException("OwnerEffectiveProviderId");
        hooks.Patch(AccessTools.Method(sc.GetType("STS2SkinChanger.Core.RestSiteCompanionCoordinator", true),
                "BindCharacter", [typeof(NRestSiteCharacter)]),
            prefix: new HarmonyMethod(typeof(CampCompanion), nameof(Release)),
            postfix: new HarmonyMethod(typeof(CampCompanion), nameof(Bind)));
        hooks.Patch(AccessTools.Method(typeof(NRestSiteCharacter), "FlipX"),
            postfix: new HarmonyMethod(typeof(CampCompanion), nameof(Align)));
    }

    // Only bridge a menu companion when the provider has no authored camp actor.
    internal static string? PathFor(bool follow, string? provider) =>
        SelectionModels.CompanionPath("osty", follow, provider) == SelectionModels.Coco ? SelectionModels.Coco : null;

    // Restore before SC saves visibility for a hand-picked companion. Only a
    // successful mount over a visible Osty owns a slot.
    private static void Release(NRestSiteCharacter __0)
    {
        if (!GodotObject.IsInstanceValid(__0) || __0.GetNodeOrNull<Node2D>(Slot) is not { } previous) return;
        __0.RemoveChild(previous);
        previous.QueueFree();
        __0.GetNodeOrNull<Node2D>("Osty")?.Show();
    }

    private static void Bind(NRestSiteCharacter __0)
    {
        Node2D? holder = null;
        try
        {
            if (!GodotObject.IsInstanceValid(__0) || __0.Player is not { Character: Necrobinder } owner ||
                __0.GetNodeOrNull<Node2D>("Osty") is not { Visible: true } osty ||
                __0.HasNode(Slot)) return;
            var choice = Resolve.Invoke(null, [owner, "osty", null]);
            if (PathFor(Follow.GetValue(choice) is true, Provider.GetValue(choice) as string) is not { } path ||
                !ResourceLoader.Exists(path) || ResourceLoader.Load<Resource>(path) is not { } data ||
                data.GetClass() != "SpineSkeletonDataResource") return;

            // Keep the sprite out of the game's direct-child act animation loop.
            holder = new Node2D { Name = Slot };
            using var created = ClassDB.Instantiate("SpineSprite");
            if (created.AsGodotObject() is not Node2D actor) return;
            holder.AddChild(actor);
            actor.Set("skeleton_data_res", data);
            __0.AddChild(holder);
            __0.MoveChild(holder, osty.GetIndex());
            Place(holder, osty);
            SelectionModels.PrepareCoco(actor, data);
            var sprite = new MegaSprite(actor);
            if (!sprite.HasAnimation("idle_loop")) return;
            var state = sprite.GetAnimationState();
            state.SetAnimation("idle_loop", loop: true);
            if (state.GetCurrentAnimationName() != "idle_loop") return;
            using var update = actor.Call("update_skeleton", 0f);
            osty.Hide();
            holder = null;
        }
        catch (Exception e) { BridgeLog.Warn("Camp companion: " + e.GetBaseException().Message); }
        finally { holder?.Free(); }
    }

    private static void Align(NRestSiteCharacter __instance)
    {
        if (__instance.GetNodeOrNull<Node2D>(Slot) is { } holder &&
            __instance.GetNodeOrNull<Node2D>("Osty") is { } osty) Place(holder, osty);
    }

    private static void Place(Node2D holder, Node2D osty)
    {
        // The source sprite faces left. Use the native seat's scale and mirror.
        holder.Transform = osty.Transform.ScaledLocal(new Vector2(-.76f, .76f));
    }
}
