using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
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
    private static GDScript? _actorScript;
    private static GDScript[]? _actorDependencies;
    private const string BattleNode = "SkinChangerFencerTom";
    private const string RestNode = "SkinChangerFencerTomRest";
    private const string AuthorBattleNode = "TomJerry_TomRoot";
    private const string AuthorRestNodePrefix = "TomJerryCampTom_";
    private static readonly StringName DeathStarted = new("skin_changer_fencer_tom_death_started");
    private static readonly StringName PendingBattleAttach = new("skin_changer_fencer_tom_pending");
    private static readonly StringName RestOstyHiddenByTom = new("skin_changer_fencer_tom_hid_rest_osty");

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
    /// Decides whether Fencer Tom should be bound for an Osty owner:
    /// - Remote multiplayer owner: follows that player's scoped osty choice, or falls back to their
    ///   scoped necrobinder choice when osty was omitted (e.g. local client has decoupled osty).
    /// - Local owner: respects explicit scoped override first, yields to independent impostor/poro
    ///   choices, uses local osty choice when decoupled, and follows necrobinder when coupled.
    /// </summary>
    internal static string? ResolveSelection(
        string? scopedOsty,
        string? scopedOwner,
        bool localOwner,
        bool decoupled,
        string? localOsty,
        string? localOwnerSelection,
        string? localImpostorSkinId,
        string? localProviderVariantId)
    {
        if (!localOwner)
        {
            var remote = !string.IsNullOrWhiteSpace(scopedOsty) ? scopedOsty : scopedOwner;
            return MatchesProvider(remote) ? remote : null;
        }

        if (!string.IsNullOrWhiteSpace(scopedOsty))
            return MatchesProvider(scopedOsty) ? scopedOsty : null;

        if (!string.IsNullOrWhiteSpace(localImpostorSkinId) ||
            !string.IsNullOrWhiteSpace(localProviderVariantId))
            return null;

        if (decoupled)
            return MatchesProvider(localOsty) ? localOsty : null;

        return MatchesProvider(localOwnerSelection) ? ProviderId : null;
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

        var selection = ResolveSelectionForOwner(owner);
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

    internal static void BindRestSiteVisual(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) || character.Player is not { } owner ||
            owner.Character is not Necrobinder)
            return;

        var selection = ResolveSelectionForOwner(owner);
        if (selection == null)
        {
            RemoveRestSiteVisual(character, restoreOriginalOsty: true);
            return;
        }

        if (HasAuthorRestTom(character))
        {
            RemoveRestSiteVisual(character, restoreOriginalOsty: false);
            return;
        }

        var option = FindOption(selection);
        if (!IsTomOption(option))
            return;

        if (character.GetNodeOrNull<Node2D>(RestNode) is not { } actor)
        {
            actor = AttachRestActor(character, option!);
            if (actor == null)
                return;
            ModLog.Info("奥斯提篝火外观：已挂载独立剑客汤姆。");
        }

        HideRestOriginalOsty(character);
    }

    internal static void RefreshActiveRestSite()
    {
        if (NRestSiteRoom.Instance is { } room && GodotObject.IsInstanceValid(room))
            RefreshRestSiteRoom(room);
    }

    internal static void RefreshRestSiteRoom(NRestSiteRoom room)
    {
        if (!GodotObject.IsInstanceValid(room) || room.Characters == null)
            return;

        foreach (var character in room.Characters)
        {
            if (!GodotObject.IsInstanceValid(character) || character.Player == null)
                continue;

            try
            {
                using var scope = MultiplayerSkinSync.BeginPlayerRuntimeScope(
                    character.Player,
                    character.Player.Character.RestSiteAnimPath);
                BindRestSiteVisual(character);
            }
            catch (Exception error)
            {
                CombatAppearanceBoundary.Warn("Fencer Tom RestSite", error);
            }
        }
    }

    internal static void DeduplicateRestSiteRoom(NRestSiteRoom room)
    {
        if (!GodotObject.IsInstanceValid(room) || room.Characters == null)
            return;

        foreach (var character in room.Characters)
        {
            if (GodotObject.IsInstanceValid(character) && HasAuthorRestTom(character))
                RemoveRestSiteVisual(character, restoreOriginalOsty: false);
        }
    }

    private static string? ResolveSelectionForOwner(Player owner) =>
        ResolveSelection(
            scopedOsty: MultiplayerSkinSync.GetScopedSelection("osty"),
            scopedOwner: ResolveVisualProvider("necrobinder", MultiplayerSkinSync.GetScopedSelection("necrobinder")),
            localOwner: LocalContext.IsMe(owner),
            decoupled: SkinService.Config.CompanionSelectionDecoupled,
            localOsty: SkinService.Config.GetSelection("osty"),
            localOwnerSelection: ResolveVisualProvider("necrobinder", SkinService.Config.GetSelection("necrobinder")),
            localImpostorSkinId: SkinService.Config.CompanionImpostorSkinId,
            localProviderVariantId: SkinService.Config.CompanionProviderVariantId);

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

    private static bool HasAuthorRestTom(NRestSiteCharacter character)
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

    private static void HideRestOriginalOsty(NRestSiteCharacter character)
    {
        if (character.GetNodeOrNull<CanvasItem>("Osty") is not { } osty)
            return;
        osty.SetMeta(RestOstyHiddenByTom, true);
        osty.Hide();
    }

    private static void RemoveRestSiteVisual(NRestSiteCharacter character, bool restoreOriginalOsty)
    {
        RemoveNamedNode(character, RestNode);
        if (!restoreOriginalOsty)
            return;
        if (character.GetNodeOrNull<CanvasItem>("Osty") is { } osty && osty.HasMeta(RestOstyHiddenByTom))
        {
            osty.RemoveMeta(RestOstyHiddenByTom);
            osty.Show();
        }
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
