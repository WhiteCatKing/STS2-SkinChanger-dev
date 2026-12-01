using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal static class TomJerryOstyCompat
{
    internal const string ProviderId = "Hcxmmx_TomAndJerry_Skin";
    private const string PrivateRoot = "res://Hcxmmx_TomAndJerry_Skin/";
    private const string ActorScript = PrivateRoot + "Shared/CombatActor.gd";
    private static readonly string[] ActorDependencies =
    [
        "Shared/ActorPolishRig.gd", "Shared/VfxPlayer.gd", "Shared/CombatFxLayer.gd",
        "FencerJerry/Runtime/Actor.gd", "FencerTom/Runtime/Actor.gd", "Shared/PresentationRunner.gd"
    ];
    private static GDScript? _actorScript;
    private static GDScript[]? _actorDependencies;
    private const string BattleNode = "SkinChangerFencerTom";
    private static readonly StringName DeathStarted = new("skin_changer_fencer_tom_death_started");

    internal static ResourceAsset? FindActor(PckResourceIndex index) =>
        index.Mod.Id.Equals(ProviderId, StringComparison.OrdinalIgnoreCase)
            ? index.TryBuildAsset(ActorScript)
            : null;

    internal static Node2D? AttachPreview(Node parent, SkinOption? option) =>
        AttachActor(parent, option, "OstyPreviewScene", 1f, false);

    internal static void BindBattleVisual(Creature creature, NCreatureVisuals visuals)
    {
        if (creature.Monster is not Osty || creature.PetOwner is not { } owner || !visuals.IsInsideTree() ||
            CombatAppearanceBoundary.SkipAppearance || CombatAppearanceBoundary.IsFallback(visuals))
            return;

        var selection = BlueWitchHandCompat.HandSelectionSource(
            MultiplayerSkinSync.GetScopedSelection("osty"), LocalContext.IsMe(owner),
            SkinService.Config.CompanionSelectionDecoupled, SkinService.Config.GetSelection("osty"));
        if (!string.Equals(selection, ProviderId, StringComparison.OrdinalIgnoreCase))
            return;

        if (visuals.GetNodeOrNull<Node2D>(BattleNode) == null &&
            AttachActor(visuals, SkinService.GetCompanionSelectedOption("osty", selection),
                BattleNode, 0.88f, true) is { } actor)
        {
            void HideOriginal()
            {
                if (GodotObject.IsInstanceValid(actor) && actor.GetParent() == visuals)
                    visuals.GetCurrentBody()?.Hide();
            }

            if (visuals.IsNodeReady()) HideOriginal();
            else visuals.Ready += HideOriginal;
            ModLog.Info("奥斯提战斗外观：已挂载独立剑客汤姆。");
        }
    }

    private static Node2D? AttachActor(Node parent, SkinOption? option, string name, float scale, bool battle)
    {
        if (option?.Id != ProviderId || !option.Assets.ContainsKey(ActorScript) ||
            !ResourceLoader.Exists(ActorScript) ||
            LoadActorScript() is not { } script)
            return null;

        using var created = script.New();
        if (created.AsGodotObject() is not Node2D actor)
            return null;

        actor.Name = name;
        parent.AddChild(actor);
        try
        {
            using var setup = actor.Call("setup_role", "tom", scale, 0f, battle, false);
            // play_clip_only enables visual_only, which makes the author's actor ignore combat triggers.
            // setup_role already starts the battle idle through its animation runner.
            if (!battle)
            {
                using var idle = actor.Call("play_clip_only", "fencer_tom_idle", true);
            }
            return actor;
        }
        catch
        {
            parent.RemoveChild(actor);
            actor.QueueFree();
            throw;
        }
    }

    private static GDScript? LoadActorScript()
    {
        if (_actorScript != null) return _actorScript;

        // Load the provider's private preloads as scripts before parsing CombatActor.
        // Keep them alive so Godot can reuse their typed resources during nested preload calls.
        if (_actorDependencies == null)
        {
            var dependencies = new List<GDScript>();
            foreach (var path in ActorDependencies)
            {
                var dependency = ResourceLoader.Load<GDScript>(PrivateRoot + path, "GDScript");
                if (dependency == null || !dependency.CanInstantiate()) return null;
                dependencies.Add(dependency);
            }
            _actorDependencies = dependencies.ToArray();
        }
        var script = ResourceLoader.Load<GDScript>(ActorScript, "GDScript", ResourceLoader.CacheMode.Replace);
        return script != null && script.CanInstantiate() ? _actorScript = script : null;
    }

    [HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
    private static class AnimationPatch
    {
        private static void Postfix(NCreature __instance, string __0) => ForwardTrigger(__instance, __0);
    }

    [HarmonyPatch(typeof(NCreature), nameof(NCreature.StartDeathAnim))]
    private static class DeathAnimationPatch
    {
        private static void Prefix(NCreature __instance)
        {
            ForwardTrigger(__instance, "Dead");
            // The defeat path can animate the owner without issuing an Osty trigger.
            if (__instance.Entity?.Player is not { } owner || NCombatRoom.Instance is not { } room)
                return;

            foreach (var pet in room.CreatureNodes)
            {
                if (pet.Entity?.PetOwner == owner && pet.Entity.Monster is Osty)
                    ForwardTrigger(pet, "Dead");
            }
        }
    }

    private static void ForwardTrigger(NCreature creature, string trigger)
    {
        try
        {
            if (creature.Visuals?.GetNodeOrNull<Node2D>(BattleNode) is not { } actor)
                return;

            if (trigger.Equals("Dead", StringComparison.OrdinalIgnoreCase))
            {
                if (actor.HasMeta(DeathStarted))
                    return;
                actor.SetMeta(DeathStarted, true);
            }
            else if (trigger.Equals("Revive", StringComparison.OrdinalIgnoreCase))
                actor.RemoveMeta(DeathStarted);

            using var result = actor.Call("handle_trigger", trigger);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("Fencer Tom animation", error);
        }
    }
}
