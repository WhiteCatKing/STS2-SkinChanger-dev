using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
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
        "Shared/ActorPolishRig.gd", "Shared/VfxPlayer.gd", "Shared/CombatFxLayer.gd",
        "FencerJerry/Runtime/Actor.gd", "FencerTom/Runtime/Actor.gd", "Shared/PresentationRunner.gd"
    ];
    private static readonly string[][] RestSnackGroups =
    [
        ["fencer_tom_drinkmilk_all"],
        ["fencer_tom_eatcake"],
        [
            "fencer_tom_heyaoshui_caise", "fencer_tom_heyaoshui_hongse",
            "fencer_tom_heyaoshui_lanse", "fencer_tom_heyaoshui_lvjinse",
            "fencer_tom_heyaoshui_lvse", "fencer_tom_heyaoshui_yinbaise"
        ]
    ];
    private static readonly FieldInfo? RestSiteIndexField =
        AccessTools.Field(typeof(NRestSiteCharacter), "_characterIndex");
    private static readonly FieldInfo? PlayerCharacterField =
        AccessTools.Field(typeof(Player), "<Character>k__BackingField");
    private static readonly FieldInfo? PlayerNetIdField =
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField");
    private static readonly FieldInfo? AbstractModelIdField =
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField");
    private static GDScript? _actorScript;
    private static GDScript[]? _actorDependencies;
    private const string BattleNode = "SkinChangerFencerTom";
    private const string RestNode = "SkinChangerFencerTomRest";
    private const string AuthorBattleNode = "TomJerry_TomRoot";
    internal const string AuthorShopNodePrefix = "TomJerryShop_";
    internal const string AuthorRestJerryNodePrefix = "TomJerryCampJerry_";
    internal const string AuthorRestNodePrefix = "TomJerryCampTom_";
    private static StringName? _deathStarted;
    private static StringName? _pendingBattleAttach;
    private static StringName DeathStarted => _deathStarted ??= new("skin_changer_fencer_tom_death_started");
    private static StringName PendingBattleAttach => _pendingBattleAttach ??= new("skin_changer_fencer_tom_pending");

    internal readonly record struct RestSiteLayout(
        float Facing,
        float ActorScale,
        Vector2 LocalPosition,
        bool PlaceBehindOwner);

    internal static ResourceAsset? FindActor(PckResourceIndex index) =>
        index.Mod.Id.Equals(ProviderId, StringComparison.OrdinalIgnoreCase)
            ? index.TryBuildAsset(ActorScript)
            : null;

    internal static bool MatchesProvider(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        (id.Equals(ProviderId, StringComparison.OrdinalIgnoreCase) ||
         id.StartsWith(ProviderId + "::", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Decides whether Fencer Tom should be bound for an Osty owner (unified across local player
    /// and teammates):
    /// - Explicit per-creature manual pet choice wins first (<c>FollowOwner</c> follows this
    ///   owner's effective body; any other explicit option binds Tom only if it matches Tom).
    /// - Otherwise, yields to independent impostor/poro choices; when decoupled, follows local
    ///   osty selection; when coupled (follow-owner), follows this owner's effective body
    ///   (scoped manual body override if any, else local necrobinder selection).
    /// </summary>
    internal static string? ResolveSelection(
        string? manualPetSkin,
        string? scopedOwner,
        bool decoupled,
        string? localOsty,
        string? localOwnerSelection,
        string? localImpostorSkinId,
        string? localProviderVariantId)
    {
        var effectiveOwner = !string.IsNullOrWhiteSpace(scopedOwner) ? scopedOwner : localOwnerSelection;
        if (!string.IsNullOrWhiteSpace(manualPetSkin))
        {
            return Ui.OstySkinChoices.IsFollowOwner(manualPetSkin)
                ? (MatchesProvider(effectiveOwner) ? ProviderId : null)
                : (MatchesProvider(manualPetSkin) ? manualPetSkin : null);
        }

        if (!string.IsNullOrWhiteSpace(localImpostorSkinId) ||
            !string.IsNullOrWhiteSpace(localProviderVariantId))
        {
            return null;
        }

        if (decoupled)
        {
            return MatchesProvider(localOsty) ? localOsty : null;
        }

        return MatchesProvider(effectiveOwner) ? ProviderId : null;
    }

    internal static RestSiteLayout ComputeRestSiteLayout(int characterIndex, Vector2 parentScale)
    {
        var worldFacing = characterIndex % 2 == 1 ? -1f : 1f;
        var signX = parentScale.X < 0f ? -1f : 1f;
        var scaleX = MathF.Max(MathF.Abs(parentScale.X), 0.1f);
        var scaleY = MathF.Max(MathF.Abs(parentScale.Y), 0.1f);
        var backRow = characterIndex >= 2;
        var worldPos = backRow
            ? new Vector2(185f * worldFacing, 110f)
            : new Vector2(-200f * worldFacing, 215f);
        return new RestSiteLayout(
            Facing: worldFacing * signX,
            ActorScale: 1.35f / scaleY,
            LocalPosition: new Vector2(worldPos.X / (scaleX * signX), worldPos.Y / scaleY),
            PlaceBehindOwner: backRow);
    }

    internal const string PreviewActorMeta = "sts2sc_tom_preview";

    internal static Node2D? AttachPreview(Node parent, SkinOption? option)
    {
        var actor = AttachActor(parent, option, "OstyPreviewScene", 1f, false);
        actor?.SetMeta(PreviewActorMeta, true);
        return actor;
    }

    internal static void BindBattleVisual(Creature creature, NCreatureVisuals visuals)
    {
        if (creature.Monster is not Osty || creature.PetOwner is not { } owner ||
            !GodotObject.IsInstanceValid(visuals) ||
            CombatAppearanceBoundary.SkipAppearance || CombatAppearanceBoundary.IsFallback(visuals))
            return;

        var selection = ResolveSelectionForCompanion(
            MultiplayerSkinSync.ResolveCompanionSelection(owner, "osty", creature));
        if (selection == null)
            return;

        var option = FindOption(selection);
        if (!IsTomOption(option) || HasAuthorBattleTom(visuals))
            return;

        if (visuals.IsInsideTree())
        {
            AttachBattleActorNow(creature, visuals, option!);
            return;
        }

        // NCreature._Ready attaches Visuals via AddChildSafely, which defers AddChild whenever
        // NCreature is still inside _Ready (every fresh combat, SL reload and summon). Preload the
        // GDScript while the resource scope is open and mount once visuals.Ready fires in-tree so
        // Actor._ready() populates its scratch buffers before setup_role evaluates the idle pose.
        if (visuals.HasMeta(PendingBattleAttach) || !ResourceLoader.Exists(ActorScript) || LoadActorScript() == null)
            return;

        visuals.SetMeta(PendingBattleAttach, true);
        visuals.Connect(
            Node.SignalName.Ready,
            Callable.From(() =>
            {
                try
                {
                    if (!GodotObject.IsInstanceValid(visuals)) return;
                    visuals.RemoveMeta(PendingBattleAttach);
                    if (!visuals.IsInsideTree() || CombatAppearanceBoundary.IsFallback(visuals) ||
                        HasAuthorBattleTom(visuals))
                        return;
                    AttachBattleActorNow(creature, visuals, option!);
                }
                catch (Exception error)
                {
                    CombatAppearanceBoundary.Warn("Fencer Tom Osty", error);
                }
            }),
            (uint)GodotObject.ConnectFlags.OneShot);
    }

    internal static void DeduplicateBattleActor(NCreature creature)
    {
        if (!GodotObject.IsInstanceValid(creature) || !GodotObject.IsInstanceValid(creature.Visuals))
            return;
        if (!HasAuthorBattleTom(creature.Visuals))
            return;
        RemoveNamedNode(creature.Visuals, BattleNode);
    }

    internal static void BindRestSiteVisual(NRestSiteCharacter character) =>
        RestSiteCompanionCoordinator.BindCharacter(character);

    internal static bool HasRestSiteActor(NRestSiteCharacter character) =>
        GodotObject.IsInstanceValid(character) && character.GetNodeOrNull<Node2D>(RestNode) != null;

    internal static string? ResolveRestSiteSelection(Player owner) =>
        ResolveSelectionForCompanion(
            MultiplayerSkinSync.ResolveCompanionSelection(owner, "osty", creature: null));

    internal static SkinOption? ResolveTomOption(string selection)
    {
        var option = FindOption(selection);
        return IsTomOption(option) ? option : null;
    }

    internal static bool TryAttachRestSiteActor(NRestSiteCharacter character, SkinOption option)
    {
        if (!GodotObject.IsInstanceValid(character))
            return false;
        var actor = AttachRestActor(character, option);
        if (actor == null)
            return false;
        ModLog.Info("奥斯提篝火外观：已挂载独立剑客汤姆。");
        return true;
    }

    internal static void RemoveRestSiteActor(NRestSiteCharacter character) =>
        RemoveNamedNode(character, RestNode);

    internal static bool EnsureRestSiteActorVisible(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) ||
            character.GetNodeOrNull<Node2D>(RestNode) is not { } node)
        {
            return false;
        }

        if (!node.Visible)
        {
            node.Visible = true;
        }

        return true;
    }

    /// <summary>
    /// Builds a lightweight sentinel <see cref="Player"/> whose <see cref="CharacterModel"/> is
    /// guaranteed not to match <paramref name="targetCharacter"/>. Used during slot-preserving
    /// room callback replay so whole-room patches (e.g. TomAndJerry's shop and rest-site loops)
    /// skip other players without shifting the target player's slot index.
    /// </summary>
    internal static Player CreateNonMatchingSentinelPlayer(CharacterModel? targetCharacter)
    {
        var useSilent = targetCharacter is Ironclad;
        CharacterModel sentinelCharacter;
        try
        {
            sentinelCharacter = useSilent ? ModelDb.Character<Silent>() : ModelDb.Character<Ironclad>();
        }
        catch
        {
            sentinelCharacter = useSilent
                ? (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(Silent))
                : (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(Ironclad));
            AbstractModelIdField?.SetValue(
                sentinelCharacter,
                new ModelId("CHARACTER", useSilent ? "SILENT" : "IRONCLAD"));
        }

        var sentinelPlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        PlayerCharacterField?.SetValue(sentinelPlayer, sentinelCharacter);
        PlayerNetIdField?.SetValue(sentinelPlayer, 0UL);
        return sentinelPlayer;
    }

    internal sealed class OutgoingShopActorGuard(Node actor, string originalName)
    {
        private bool _settled;

        internal void Commit()
        {
            if (_settled)
            {
                return;
            }

            _settled = true;
            if (!GodotObject.IsInstanceValid(actor))
            {
                return;
            }

            actor.GetParent()?.RemoveChild(actor);
            actor.QueueFree();
        }

        internal void Rollback()
        {
            if (_settled)
            {
                return;
            }

            _settled = true;
            if (GodotObject.IsInstanceValid(actor))
            {
                actor.Name = originalName;
            }
        }
    }

    /// <summary>
    /// Temporarily isolates an existing <c>TomJerryShop_&lt;slotIndex&gt;</c> node before a shop
    /// slot swap so replaying the same slot creates a fresh actor (instead of reusing a node owned
    /// by the outgoing visual), and switching away from TomAndJerry cleans up ONLY this slot.
    /// Other players' <c>TomJerryShop_&lt;other&gt;</c> nodes are never inspected or touched.
    /// </summary>
    internal static OutgoingShopActorGuard? TryIsolateOutgoingShopActor(Node? parent, int slotIndex)
    {
        if (slotIndex < 0 || parent == null || !GodotObject.IsInstanceValid(parent))
        {
            return null;
        }

        var expectedName = AuthorShopNodePrefix + slotIndex;
        if (parent.GetNodeOrNull<Node>(expectedName) is not { } existing ||
            !GodotObject.IsInstanceValid(existing))
        {
            return null;
        }

        existing.Name = expectedName + "__SkinChangerPrevious";
        return new OutgoingShopActorGuard(existing, expectedName);
    }

    /// <summary>
    /// Cleans up any author-created TomAndJerry rest-site actor nodes belonging strictly to
    /// <paramref name="slotIndex"/> under <paramref name="container"/> (<c>Character_&lt;slot+1&gt;</c>),
    /// never touching any other player's slot container or actor.
    /// </summary>
    internal static void CleanupRestSiteSlotActors(Node? container, int slotIndex)
    {
        if (slotIndex < 0 || container == null || !GodotObject.IsInstanceValid(container))
        {
            return;
        }

        RemoveNamedNode(container, AuthorRestJerryNodePrefix + slotIndex);
        RemoveNamedNode(container, AuthorRestNodePrefix + slotIndex);
    }

    internal static bool RemoveAuthorRestTomActors(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) || character.GetParent() is not { } container ||
            !GodotObject.IsInstanceValid(container))
        {
            return false;
        }

        List<Node>? toRemove = null;
        foreach (var child in container.GetChildren())
        {
            if (child != null && GodotObject.IsInstanceValid(child) &&
                child.Name.ToString().StartsWith(AuthorRestNodePrefix, StringComparison.Ordinal))
            {
                toRemove ??= [];
                toRemove.Add(child);
            }
        }

        if (toRemove == null)
        {
            return false;
        }

        foreach (var node in toRemove)
        {
            container.RemoveChild(node);
            node.QueueFree();
        }

        return true;
    }

    internal static void DeduplicateRestSiteRoom(NRestSiteRoom room)
    {
        if (!GodotObject.IsInstanceValid(room) || room.Characters == null)
            return;

        foreach (var character in room.Characters)
        {
            if (!GodotObject.IsInstanceValid(character))
                continue;

            if (character.Player is { } owner && owner.Character is Necrobinder)
            {
                if (ResolveRestSiteSelection(owner) != null)
                {
                    if (HasAuthorRestTom(character))
                        RestSiteCompanionCoordinator.ReleaseTomToAuthor(character);
                }
                else if (RemoveAuthorRestTomActors(character))
                {
                    RestSiteCompanionCoordinator.ReconcileAfterAuthorTomRemoval(character, owner);
                }

                continue;
            }

            if (HasAuthorRestTom(character))
                RestSiteCompanionCoordinator.ReleaseTomToAuthor(character);
        }
    }

    internal static string? ResolveSelectionForCompanion(ResolvedCompanionSelection resolved) =>
        resolved.Mode switch
        {
            CompanionSelectionMode.FollowOwner =>
                MatchesProvider(ResolveVisualProvider("necrobinder", resolved.OwnerEffectiveSelection))
                    ? ProviderId
                    : null,
            CompanionSelectionMode.IndependentOption =>
                MatchesProvider(resolved.ResourceOptionId)
                    ? resolved.ResourceOptionId
                    : null,
            _ => null
        };

    private static string? ResolveVisualProvider(string groupId, string? selection)
    {
        if (string.IsNullOrWhiteSpace(selection))
            return null;
        return SkinService.Catalog?.ResolveGroupVisualProviderId(groupId, selection) ?? selection;
    }

    private static SkinOption? FindOption(string selection) =>
        SkinService.GetCompanionSelectedOption("osty", selection) ??
        SkinService.GetCompanionSelectedOption("osty", ProviderId);

    private static bool IsTomOption(SkinOption? option) =>
        option != null &&
        (MatchesProvider(option.EffectiveProviderId) || MatchesProvider(option.Id)) &&
        option.Assets.ContainsKey(ActorScript);

    private static bool HasAuthorBattleTom(NCreatureVisuals visuals) =>
        GodotObject.IsInstanceValid(visuals) &&
        visuals.GetNodeOrNull<Node>(AuthorBattleNode) != null;

    internal static bool HasAuthorRestTom(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) || character.GetParent() is not { } container)
            return false;
        foreach (var child in container.GetChildren())
        {
            if (child.Name.ToString().StartsWith(AuthorRestNodePrefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static void AttachBattleActorNow(Creature creature, NCreatureVisuals visuals, SkinOption option)
    {
        var actor = visuals.GetNodeOrNull<Node2D>(BattleNode);
        if (actor == null)
        {
            actor = AttachActor(visuals, option, BattleNode, 0.88f, true);
            if (actor == null)
                return;
            ModLog.Info("奥斯提战斗外观：已挂载独立剑客汤姆。");
        }

        void HideOriginal()
        {
            if (GodotObject.IsInstanceValid(visuals) && GodotObject.IsInstanceValid(actor) &&
                actor.GetParent() == visuals)
                visuals.GetCurrentBody()?.Hide();
        }

        if (visuals.IsNodeReady()) HideOriginal();
        else visuals.Connect(Node.SignalName.Ready, Callable.From(HideOriginal), (uint)GodotObject.ConnectFlags.OneShot);

        if (creature.IsDead && !actor.HasMeta(DeathStarted))
        {
            actor.SetMeta(DeathStarted, true);
            using var dead = actor.Call("handle_trigger", "Dead");
        }
    }

    private static Node2D? AttachRestActor(NRestSiteCharacter character, SkinOption option)
    {
        if (!IsTomOption(option) || !ResourceLoader.Exists(ActorScript) || LoadActorScript() is not { } script)
            return null;

        using var created = script.New();
        if (created.AsGodotObject() is not Node2D actor)
            return null;

        var index = RestSiteIndexField?.GetValue(character) is int seat ? seat : 0;
        var layout = ComputeRestSiteLayout(index, character.Scale);
        actor.Name = RestNode;
        actor.Position = layout.LocalPosition;
        character.AddChild(actor);
        if (layout.PlaceBehindOwner)
            character.MoveChild(actor, 0);
        try
        {
            using var setup = actor.Call("setup_role", "tom", layout.ActorScale, 0f, false, false);
            using var facing = actor.Call("set_facing", layout.Facing);
            using var rest = actor.Call("start_rest_loop", "fencer_tom_idle", BuildRestSnackGroups(), 2.2f, 5.2f);
            return actor;
        }
        catch
        {
            character.RemoveChild(actor);
            actor.QueueFree();
            throw;
        }
    }

    private static Godot.Collections.Array BuildRestSnackGroups()
    {
        var groups = new Godot.Collections.Array();
        foreach (var clipGroup in RestSnackGroups)
        {
            var inner = new Godot.Collections.Array();
            foreach (var clip in clipGroup)
                inner.Add(clip);
            groups.Add(inner);
        }
        return groups;
    }

    private static void RemoveNamedNode(Node parent, string name)
    {
        if (!GodotObject.IsInstanceValid(parent))
            return;
        if (parent.GetNodeOrNull<Node>(name) is not { } node)
            return;
        parent.RemoveChild(node);
        node.QueueFree();
    }

    private static Node2D? AttachActor(Node parent, SkinOption? option, string name, float scale, bool battle)
    {
        if (!IsTomOption(option) ||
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

        if (!LoadActorDependencies()) return null;
        var script = ResourceLoader.Load<GDScript>(ActorScript, "GDScript", ResourceLoader.CacheMode.Replace);
        return script != null && script.CanInstantiate() ? _actorScript = script : null;
    }

    internal static void ApplySelectionBackground(string providerId, Control? host)
    {
        if (host == null || !host.Visible ||
            !providerId.Equals(ProviderId, StringComparison.OrdinalIgnoreCase) ||
            ManagedSkinModLoader.GetActiveProviderAssembly(providerId) is not { } assembly ||
            assembly.GetType("Hcxmmx.TomAndJerryMod.Scripts.TomJerrySelectBackground") is not { } background)
            return;

        PrepareSelectionScripts(providerId);
        if (_selectScripts != null)
            AccessTools.DeclaredMethod(background, "ApplyToHost", [typeof(Control), typeof(bool)])
                ?.Invoke(null, [host, false]);
    }

    internal static void PrepareSelectionScripts(string providerId)
    {
        if (!providerId.Equals(ProviderId, StringComparison.OrdinalIgnoreCase) ||
            !LoadActorDependencies())
            return;

        // The author runs these scripts for the background and preview in its callbacks.
        // Prime their canonical script dependencies before either callback can parse them.
        if (_selectScripts != null) return;
        var scripts = new List<GDScript>();
        foreach (var path in new[] { "Shared/ShowcaseActor.gd", "Shared/SelectStage.gd", "Shared/TomJerryWarmup.gd" })
        {
            var script = ResourceLoader.Load<GDScript>(PrivateRoot + path, "GDScript");
            if (script == null || !script.CanInstantiate()) return;
            scripts.Add(script);
        }
        _selectScripts = scripts.ToArray();
    }

    private static GDScript[]? _selectScripts;

    private static bool LoadActorDependencies()
    {
        // Load the provider's private preloads as scripts before parsing CombatActor.
        // Keep them alive so Godot can reuse their typed resources during nested preload calls.
        if (_actorDependencies == null)
        {
            var dependencies = new List<GDScript>();
            foreach (var path in ActorDependencies)
            {
                var dependency = ResourceLoader.Load<GDScript>(PrivateRoot + path, "GDScript");
                if (dependency == null || !dependency.CanInstantiate()) return false;
                dependencies.Add(dependency);
            }
            _actorDependencies = dependencies.ToArray();
        }
        return true;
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
