using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

internal enum CompanionSelectionMode
{
    FollowOwner,
    GameDefault,
    IndependentOption,
    ProviderVariant,
    IndependentMod
}

internal readonly record struct ResolvedCompanionSelection(
    Player Owner,
    bool IsLocalOwner,
    string CompanionGroupId,
    string? OwnerGroupId,
    string OwnerEffectiveSelection,
    string? OwnerEffectiveProviderId,
    CompanionSelectionMode Mode,
    string UiOptionId,
    string ResourceOptionId,
    string? EffectiveProviderId,
    string? EffectiveBehaviorProviderId,
    string? ProviderVariantSkinId,
    string? IndependentModSkinId)
{
    internal bool FollowsOwnerBody => Mode == CompanionSelectionMode.FollowOwner;
    internal bool IsIndependentCompanion => Mode != CompanionSelectionMode.FollowOwner;
}

internal readonly record struct CreatureVisualOwnership(
    Player? OwnerPlayer,
    string? TargetGroupId,
    string EffectiveSelection,
    string? EffectiveProviderId,
    string? EffectiveBehaviorProviderId,
    bool IsCompanion,
    bool FollowsOwnerBody,
    bool IsIndependentCompanion);

[Flags]
internal enum PendingPlayerRefreshParts
{
    None = 0,
    Visual = 1,
    Hand = 2,
    All = Visual | Hand
}

internal static class MultiplayerSkinSync
{
    // Run-scoped local display state for teammates:
    //   1) BaselineSelections + TeammateBodySnapshots: frozen once from committed local Config at
    //      run start (after local random-skin resolution, ignoring previews and thread scopes).
    //   2) ManualSelections: in-run manual body overrides per (PlayerId, CharacterId).
    //   3) ManualCompanionSelections: in-run manual companion overrides per (PlayerId, CompanionGroupId);
    //      absent means FollowOwner (derived from that teammate's effective body, never local Osty switches).
    // On save/quit, all three tables are persisted to a per-seat sidecar and suspended in memory under
    // the run identity; resuming that same run restores them before first-room preload. Entering a new
    // StartRunLobby, ending/abandoning, or starting a new run clears them and deletes this seat's record.
    private static readonly Dictionary<string, string> BaselineSelections = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> SuspendedBaselineSelections = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<ulong, CharacterModel> SessionPlayerCharacters = [];
    private static readonly Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>
        TeammateBodySnapshots = [];
    private static readonly Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>
        SuspendedTeammateBodySnapshots = [];
    private static readonly Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>
        ManualSelections = [];
    private static readonly Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>
        SuspendedManualSelections = [];
    private static readonly Dictionary<(ulong PlayerId, string CompanionGroupId), string>
        ManualCompanionSelections = new(CompanionKeyComparer.Instance);
    private static readonly Dictionary<(ulong PlayerId, string CompanionGroupId), string>
        SuspendedManualCompanionSelections = new(CompanionKeyComparer.Instance);
    private static readonly Dictionary<(ulong PlayerId, string TransformKey), CharacterCombatTransform>
        LocalFallbackTransforms = [];
    private static readonly ConditionalWeakTable<Creature, CharacterCombatTransform> PetTransforms = new();
    private static readonly HashSet<ulong> PendingRefreshes = [];
    private static readonly Dictionary<ulong, PendingPlayerRefreshParts> PendingRefreshParts = [];
    private static readonly HashSet<ulong> PendingIconRefreshes = [];
    private static readonly Dictionary<ulong, long> SelectionVersions = [];
    private static readonly object Sync = new();
    private static readonly FieldInfo? RunStartTimeField = AccessTools.Field(typeof(RunManager), "_startTime");
    private static readonly PropertyInfo? RunHasEndedProperty = AccessTools.Property(typeof(RunManager), "HasRunEnded");
    private static readonly FieldInfo? SaveManagerRunSaveManagerField = AccessTools.Field(typeof(SaveManager), "_runSaveManager");
    private static readonly MethodInfo? LoadMultiplayerRunSaveMethod = AccessTools.Method(typeof(RunSaveManager), "LoadMultiplayerRunSave");

    internal static Func<SaveManager?, SerializableRun?>? SavedMultiplayerRunReaderForTests;
    internal static Func<PlatformType, ulong?>? LocalPlayerIdResolverForTests;
    internal static Func<INetGameService?>? LoadRunNetServiceResolverForTests;
    internal static Func<IReadOnlyList<(ulong PlayerId, CharacterModel Character)>>? ActiveRunPlayersResolverForTests;

    [ThreadStatic]
    private static Stack<IReadOnlyDictionary<string, string>?>? _selectionScopes;

    private static INetGameService? _netService;
    private static StartRunLobby? _lobby;
    private static bool _runtimeProvidersDirty;
    private static double _appearanceRetryCooldown;
    private static bool _inRun;
    private static bool _hasLobbySession;
    private static bool _hasActiveRunAppearanceState;
    private static string? _activeRunIdentity;
    private static ulong? _activeLocalPlayerId;
    private static string? _activeRecordPath;
    private static string? _suspendedRunIdentity;
    private static ulong? _suspendedLocalPlayerId;
    private static bool _activeRunEnded;
    private static PendingSavedRunContext? _pendingSavedRun;
    // The combat scene exits before the next StartRunLobby is attached, and both scenes reuse
    // the same Steam net service. Keep this hand-off marker separate from _inRun so the lobby
    // attach can still clear the previous round's manual overrides.
    private static bool _needsLobbyRoundReset;
    private static long _selectionVersionSequence;
    private static long _runAppearanceEpoch;
    private static string? _lastReadinessEnsuredKey;
    private static PendingFirstModelDiagnostic? _pendingFirstModelDiagnostic;

    private sealed record PendingFirstModelDiagnostic(
        string? RunIdentity,
        ulong? LocalNetId,
        string LoadPath);

    // Retained for local players who have multiple live summons of the same species in combat.
    // Teammate companions use ManualCompanionSelections keyed by (owner NetId, companionGroupId).
    private static readonly ConditionalWeakTable<Creature, PetSkinChoice>
        PetSkinChoices = new();

    private sealed record PetSkinChoice(string GroupId, string OptionId);

    private sealed record PendingSavedRunContext(
        string? RunIdentity,
        INetGameService Service,
        IReadOnlyList<(ulong PlayerId, CharacterModel Character)> Players);

    private sealed class CompanionKeyComparer : IEqualityComparer<(ulong PlayerId, string CompanionGroupId)>
    {
        internal static readonly CompanionKeyComparer Instance = new();

        public bool Equals((ulong PlayerId, string CompanionGroupId) x, (ulong PlayerId, string CompanionGroupId) y) =>
            x.PlayerId == y.PlayerId &&
            StringComparer.OrdinalIgnoreCase.Equals(x.CompanionGroupId, y.CompanionGroupId);

        public int GetHashCode((ulong PlayerId, string CompanionGroupId) obj) =>
            HashCode.Combine(obj.PlayerId, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CompanionGroupId ?? string.Empty));
    }

    internal static ulong? LocalPlayerNetId => ShouldApplyRemoteAppearance() ? _netService?.NetId : null;

    internal static long CurrentRunAppearanceEpoch
    {
        get
        {
            lock (Sync)
            {
                return _runAppearanceEpoch;
            }
        }
    }

    internal static bool IsTeammateNetId(ulong playerNetId) =>
        ShouldApplyRemoteAppearance() &&
        _netService is { } service &&
        service.Type.IsMultiplayer() &&
        playerNetId != service.NetId;

    internal static long GetPlayerPortraitVersion(ulong playerNetId)
    {
        lock (Sync)
        {
            return SelectionVersions.GetValueOrDefault(playerNetId);
        }
    }

    internal static string FormatRunIdentitySummaryForDiagnostics(string? runIdentity) =>
        FormatRunIdentitySummary(runIdentity);

    internal static bool IsTeammatePlayer(Player? player) =>
        ShouldApplyRemoteAppearance() &&
        player != null &&
        !FrameworkModelPreview.IsPreviewPlayer(player) &&
        _netService is { } service &&
        player.NetId != service.NetId;

    internal static string? GetManualPetSkin(Creature creature)
    {
        if (creature.PetOwner is { } owner && IsTeammatePlayer(owner))
        {
            var groupId = ResolveCompanionGroupId(creature);
            if (groupId == null)
            {
                return null;
            }

            lock (Sync)
            {
                return ManualCompanionSelections.TryGetValue((owner.NetId, groupId), out var optionId)
                    ? optionId
                    : null;
            }
        }

        return PetSkinChoices.TryGetValue(creature, out var choice) ? choice.OptionId : null;
    }

    internal static string? GetTeammateCompanionSelection(ulong playerNetId, string companionGroupId)
    {
        if (string.IsNullOrWhiteSpace(companionGroupId))
        {
            return null;
        }

        lock (Sync)
        {
            return ManualCompanionSelections.TryGetValue((playerNetId, companionGroupId), out var optionId)
                ? optionId
                : null;
        }
    }

    internal static bool CanEditPetIndividually(Creature creature)
    {
        if (!_inRun || !ShouldApplyRemoteAppearance() || creature.PetOwner is not { } owner)
        {
            return false;
        }

        if (_netService is { } service && owner.NetId != service.NetId)
        {
            return true;
        }

        return HasMultipleSamePets(creature, owner);
    }

    private static bool HasMultipleSamePets(Creature creature, Player owner)
    {
        try
        {
            if (NCombatRoom.Instance is not { } room)
            {
                return false;
            }

            var count = 0;
            foreach (var node in room.CreatureNodes)
            {
                if (node?.Entity?.PetOwner == owner &&
                    node.Entity.ModelId == creature.ModelId &&
                    ++count > 1)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Headless / offline test environments without an active Godot combat room.
        }

        return false;
    }

    internal static bool TrySetPetSkin(NCreature target, SkinGroup group, string optionId, out string? error)
    {
        var creature = target.Entity;
        error = null;
        if (creature?.PetOwner is not { } owner ||
            !CanEditPetIndividually(creature) ||
            !IsValidCompanionChoiceForGroup(creature.Monster is Osty, group, optionId))
        {
            error = "该外观没有可单独应用到这只随从的资源。";
            return false;
        }

        if (IsTeammatePlayer(owner))
        {
            return TrySetTeammateCompanionSkin(target, owner, group.Id, optionId, out error);
        }

        // Local player with multiple live summons of the same species: keep per-creature override.
        PetSkinChoices.TryGetValue(creature, out var previous);
        PetSkinChoices.AddOrUpdate(creature, new(group.Id, optionId));
        if (CharacterAppearanceRuntime.RefreshIndividualPet(target, out error)) return true;

        PetSkinChoices.Remove(creature);
        if (previous != null) PetSkinChoices.Add(creature, previous);
        return false;
    }

    private static bool IsValidCompanionChoiceForGroup(bool isOsty, SkinGroup group, string optionId) =>
        !string.IsNullOrWhiteSpace(optionId) &&
        (optionId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
         (isOsty && (OstySkinChoices.IsFollowOwner(optionId) || PoroVariantBridge.TryParseOption(optionId, out _))) ||
         group.Options.Any(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase)));

    private static bool TrySetTeammateCompanionSkin(
        NCreature target,
        Player owner,
        string companionGroupId,
        string optionId,
        out string? error)
    {
        var key = (owner.NetId, companionGroupId);
        bool hadPrevious;
        string? previousOption;
        long version;
        lock (Sync)
        {
            hadPrevious = ManualCompanionSelections.TryGetValue(key, out previousOption);
            if (OstySkinChoices.IsFollowOwner(optionId))
            {
                ManualCompanionSelections.Remove(key);
            }
            else
            {
                ManualCompanionSelections[key] = optionId;
            }

            version = BumpSelectionVersionLocked(owner.NetId);
        }

        if (!CharacterAppearanceRuntime.RefreshIndividualPet(target, out error))
        {
            lock (Sync)
            {
                if (hadPrevious && previousOption != null)
                {
                    ManualCompanionSelections[key] = previousOption;
                }
                else
                {
                    ManualCompanionSelections.Remove(key);
                }

                BumpSelectionVersionLocked(owner.NetId);
            }

            return false;
        }

        // Refresh any other visible summons of the same owner and companion group in the current room;
        // siblings that cannot rebuild right now (e.g. active death animation) join this owner's retry boundary.
        var failedSiblings = new List<NCreature>();
        try
        {
            if (NCombatRoom.Instance is { } room)
            {
                foreach (var sibling in room.CreatureNodes.ToArray())
                {
                    if (sibling == null || ReferenceEquals(sibling, target) ||
                        sibling.Entity?.PetOwner?.NetId != owner.NetId)
                    {
                        continue;
                    }

                    var siblingGroupId = ResolveCompanionGroupId(sibling.Entity);
                    if (siblingGroupId == null ||
                        !siblingGroupId.Equals(companionGroupId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (CharacterAppearanceRuntime.HasActiveDeathAnimation(sibling) ||
                        !CharacterAppearanceRuntime.RefreshIndividualPet(sibling, out _))
                    {
                        failedSiblings.Add(sibling);
                    }
                }
            }
        }
        catch
        {
            // Headless / offline test environments without an active Godot combat room.
        }

        if (failedSiblings.Count > 0)
        {
            CharacterAppearanceRuntime.SetPendingCombatRetryCreatures(owner.NetId, failedSiblings);
            EnqueuePendingRefreshIfCurrentVersion(owner.NetId, version, PendingPlayerRefreshParts.Visual);
        }
        else
        {
            ClearPendingRefreshIfCurrentVersion(owner.NetId, version);
        }

        var displayChoice = OstySkinChoices.IsFollowOwner(optionId) ? OstySkinChoices.FollowOwnerOptionId : optionId;
        ModLog.Info($"本机为联机玩家 {owner.NetId} 设置随从 {companionGroupId} 外观：{displayChoice}（本局持续生效）。");
        return true;
    }

    private static string? ResolveCompanionGroupId(Creature? creature)
    {
        if (creature?.Monster is not { } monster)
        {
            return null;
        }

        return ContextualSkinControls.FindGroup(monster.Id.Entry, monster.GetType().Name)?.Id ??
               (monster is Osty ? "osty" : null);
    }

    /// <summary>
    /// Single authoritative companion selection resolver shared by combat visual ownership,
    /// selection/resource scopes, dropdown UI, battle factories, and rest-site / compat layers.
    /// Teammate companions read ONLY (owner NetId, companionGroupId) in ManualCompanionSelections and
    /// otherwise follow that teammate's effective body — local companion switches (decoupled,
    /// impostor, provider variant, random) apply ONLY to the local player.
    /// </summary>
    internal static ResolvedCompanionSelection ResolveCompanionSelection(
        Player owner,
        string companionGroupId,
        Creature? creature = null)
    {
        var isLocalOwner = !IsTeammatePlayer(owner);
        var ownerCharacter = owner.Character;
        var ownerGroup = ContextualSkinControls.FindGroup(
            ownerCharacter.Id.Entry,
            ownerCharacter.GetType().Name);
        var ownerGroupId = ownerGroup?.Id;
        var ownerSelection = ownerGroupId == null
            ? SkinCatalog.BaseOptionId
            : ResolveEffectivePlayerSelection(owner, ownerGroupId);
        var ownerProviderId = ownerGroupId == null
            ? null
            : ResolveRuntimeProvider(ownerGroupId, ownerSelection);

        ResolvedCompanionSelection BuildFollow()
        {
            var catalog = SkinService.Catalog;
            var derivedOption = catalog != null && ownerGroupId != null && !string.IsNullOrWhiteSpace(companionGroupId)
                ? catalog.ResolveCompanionOptionForOwner(ownerGroupId, ownerSelection, companionGroupId)
                : SkinCatalog.BaseOptionId;
            var derivedProvider = (string.IsNullOrWhiteSpace(companionGroupId)
                                      ? null
                                      : ResolveRuntimeProvider(companionGroupId, derivedOption)) ??
                                  ownerProviderId;
            var derivedBehavior = derivedProvider == null
                ? null
                : ManagedSkinModLoader.ResolveBehaviorProviderId(derivedProvider);
            return new ResolvedCompanionSelection(
                Owner: owner,
                IsLocalOwner: isLocalOwner,
                CompanionGroupId: companionGroupId,
                OwnerGroupId: ownerGroupId,
                OwnerEffectiveSelection: ownerSelection,
                OwnerEffectiveProviderId: ownerProviderId,
                Mode: CompanionSelectionMode.FollowOwner,
                UiOptionId: OstySkinChoices.FollowOwnerOptionId,
                ResourceOptionId: derivedOption,
                EffectiveProviderId: derivedProvider,
                EffectiveBehaviorProviderId: derivedBehavior,
                ProviderVariantSkinId: null,
                IndependentModSkinId: null);
        }

        ResolvedCompanionSelection BuildExplicit(string explicitOptionId)
        {
            if (OstySkinChoices.IsFollowOwner(explicitOptionId))
            {
                return BuildFollow();
            }

            if (explicitOptionId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                return new ResolvedCompanionSelection(
                    Owner: owner,
                    IsLocalOwner: isLocalOwner,
                    CompanionGroupId: companionGroupId,
                    OwnerGroupId: ownerGroupId,
                    OwnerEffectiveSelection: ownerSelection,
                    OwnerEffectiveProviderId: ownerProviderId,
                    Mode: CompanionSelectionMode.GameDefault,
                    UiOptionId: SkinCatalog.BaseOptionId,
                    ResourceOptionId: SkinCatalog.BaseOptionId,
                    EffectiveProviderId: null,
                    EffectiveBehaviorProviderId: null,
                    ProviderVariantSkinId: null,
                    IndependentModSkinId: null);
            }

            if (PoroVariantBridge.IsPoroOption(explicitOptionId))
            {
                var skinId = PoroVariantBridge.TryParseOption(explicitOptionId, out var poroOption)
                    ? poroOption.SkinId
                    : null;
                return new ResolvedCompanionSelection(
                    Owner: owner,
                    IsLocalOwner: isLocalOwner,
                    CompanionGroupId: companionGroupId,
                    OwnerGroupId: ownerGroupId,
                    OwnerEffectiveSelection: ownerSelection,
                    OwnerEffectiveProviderId: ownerProviderId,
                    Mode: CompanionSelectionMode.ProviderVariant,
                    UiOptionId: explicitOptionId,
                    ResourceOptionId: SkinCatalog.BaseOptionId,
                    EffectiveProviderId: null,
                    EffectiveBehaviorProviderId: null,
                    ProviderVariantSkinId: skinId,
                    IndependentModSkinId: null);
            }

            var provider = string.IsNullOrWhiteSpace(companionGroupId)
                ? null
                : ResolveRuntimeProvider(companionGroupId, explicitOptionId);
            var behavior = provider == null
                ? null
                : ManagedSkinModLoader.ResolveBehaviorProviderId(provider);
            return new ResolvedCompanionSelection(
                Owner: owner,
                IsLocalOwner: isLocalOwner,
                CompanionGroupId: companionGroupId,
                OwnerGroupId: ownerGroupId,
                OwnerEffectiveSelection: ownerSelection,
                OwnerEffectiveProviderId: ownerProviderId,
                Mode: CompanionSelectionMode.IndependentOption,
                UiOptionId: explicitOptionId,
                ResourceOptionId: explicitOptionId,
                EffectiveProviderId: provider,
                EffectiveBehaviorProviderId: behavior,
                ProviderVariantSkinId: null,
                IndependentModSkinId: null);
        }

        if (!isLocalOwner)
        {
            string? teammateOption = null;
            if (!string.IsNullOrWhiteSpace(companionGroupId))
            {
                lock (Sync)
                {
                    ManualCompanionSelections.TryGetValue((owner.NetId, companionGroupId), out teammateOption);
                }
            }

            if (string.IsNullOrWhiteSpace(teammateOption))
            {
                return BuildFollow();
            }

            if (!IsCompanionOptionAvailableInCatalog(companionGroupId, teammateOption))
            {
                return BuildFollow();
            }

            return BuildExplicit(teammateOption);
        }

        // Local player path: per-creature override (when multiple same summons exist) -> local companion config -> follow owner.
        if (creature != null && PetSkinChoices.TryGetValue(creature, out var localPerCreature))
        {
            return BuildExplicit(localPerCreature.OptionId);
        }

        var isCompanionSelectable = !string.IsNullOrWhiteSpace(companionGroupId) &&
            (creature?.Monster is Osty ||
             companionGroupId.Equals("osty", StringComparison.OrdinalIgnoreCase) ||
             SkinService.CanSelectCompanionSkin(companionGroupId));
        var hasImpostor = !string.IsNullOrEmpty(SkinService.Config.CompanionImpostorSkinId);
        var hasProviderVariant = !string.IsNullOrEmpty(SkinService.Config.CompanionProviderVariantId);
        var isDecoupled = isCompanionSelectable &&
            (SkinService.Config.CompanionSelectionDecoupled || hasImpostor || hasProviderVariant);
        if (isDecoupled)
        {
            if (hasImpostor)
            {
                var impostorSkin = SkinService.Config.CompanionImpostorSkinId!;
                return new ResolvedCompanionSelection(
                    Owner: owner,
                    IsLocalOwner: true,
                    CompanionGroupId: companionGroupId,
                    OwnerGroupId: ownerGroupId,
                    OwnerEffectiveSelection: ownerSelection,
                    OwnerEffectiveProviderId: ownerProviderId,
                    Mode: CompanionSelectionMode.IndependentMod,
                    UiOptionId: OstyImpostorBridge.CreateOptionId(impostorSkin),
                    ResourceOptionId: SkinCatalog.BaseOptionId,
                    EffectiveProviderId: null,
                    EffectiveBehaviorProviderId: null,
                    ProviderVariantSkinId: null,
                    IndependentModSkinId: impostorSkin);
            }

            if (hasProviderVariant)
            {
                var variantSkin = SkinService.Config.CompanionProviderVariantId!;
                var uiOption = PoroVariantBridge.CurrentOptionId;
                if (string.IsNullOrEmpty(uiOption))
                {
                    uiOption = PoroVariantBridge.OptionPrefix + variantSkin;
                }

                return new ResolvedCompanionSelection(
                    Owner: owner,
                    IsLocalOwner: true,
                    CompanionGroupId: companionGroupId,
                    OwnerGroupId: ownerGroupId,
                    OwnerEffectiveSelection: ownerSelection,
                    OwnerEffectiveProviderId: ownerProviderId,
                    Mode: CompanionSelectionMode.ProviderVariant,
                    UiOptionId: uiOption,
                    ResourceOptionId: SkinCatalog.BaseOptionId,
                    EffectiveProviderId: null,
                    EffectiveBehaviorProviderId: null,
                    ProviderVariantSkinId: variantSkin,
                    IndependentModSkinId: null);
            }

            return BuildExplicit(SkinService.GetGlobalDisplayedSelection(companionGroupId));
        }

        if (!isCompanionSelectable && !string.IsNullOrWhiteSpace(companionGroupId))
        {
            var nonSelectable = SkinService.GetGlobalDisplayedSelection(companionGroupId);
            if (!string.IsNullOrWhiteSpace(nonSelectable) &&
                !nonSelectable.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                return BuildExplicit(nonSelectable);
            }
        }

        return BuildFollow();
    }

    /// <summary>
    /// True when this Osty is driven by an independent choice (teammate per-owner companion table,
    /// local per-creature override, or local decoupled companion config including explicit game
    /// default) instead of following its owner's effective body skin.
    /// </summary>
    internal static bool HasIndependentOsty(Creature creature) =>
        creature.Monster is Osty && creature.PetOwner != null &&
        ResolveCreatureVisualOwnership(creature).IsIndependentCompanion;

    /// <summary>
    /// Single authoritative combat visual ownership resolver for player bodies, companions (Osty),
    /// and enemies. Used uniformly by isolated factory prefixes, outer combat-visual callback gates,
    /// provenance checks, NCreature._Ready replay, and companion compat layers.
    /// </summary>
    internal static CreatureVisualOwnership ResolveCreatureVisualOwnership(Creature? creature)
    {
        if (creature == null)
        {
            return new CreatureVisualOwnership(
                OwnerPlayer: null,
                TargetGroupId: null,
                EffectiveSelection: SkinCatalog.BaseOptionId,
                EffectiveProviderId: null,
                EffectiveBehaviorProviderId: null,
                IsCompanion: false,
                FollowsOwnerBody: false,
                IsIndependentCompanion: false);
        }

        if (creature.Player is { } player)
        {
            var character = player.Character;
            var group = ContextualSkinControls.FindGroup(character.Id.Entry, character.GetType().Name);
            if (group == null)
            {
                return new CreatureVisualOwnership(
                    player, null, SkinCatalog.BaseOptionId, null, null,
                    IsCompanion: false, FollowsOwnerBody: false, IsIndependentCompanion: false);
            }

            var selection = ResolveEffectivePlayerSelection(player, group.Id);
            var providerId = ResolveRuntimeProvider(group.Id, selection);
            var behaviorId = providerId == null ? null : ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
            return new CreatureVisualOwnership(
                player, group.Id, selection, providerId, behaviorId,
                IsCompanion: false, FollowsOwnerBody: false, IsIndependentCompanion: false);
        }

        if (creature.PetOwner is { } petOwner)
        {
            var petGroupId = ResolveCompanionGroupId(creature) ?? string.Empty;
            var resolved = ResolveCompanionSelection(petOwner, petGroupId, creature);
            return new CreatureVisualOwnership(
                OwnerPlayer: petOwner,
                TargetGroupId: string.IsNullOrWhiteSpace(petGroupId) ? null : petGroupId,
                EffectiveSelection: resolved.ResourceOptionId,
                EffectiveProviderId: resolved.EffectiveProviderId,
                EffectiveBehaviorProviderId: resolved.EffectiveBehaviorProviderId,
                IsCompanion: true,
                FollowsOwnerBody: resolved.FollowsOwnerBody,
                IsIndependentCompanion: resolved.IsIndependentCompanion);
        }

        if (creature.Monster is { } enemy)
        {
            var group = ContextualSkinControls.FindGroup(enemy.Id.Entry, enemy.GetType().Name);
            if (group != null)
            {
                var selection = SkinService.GetGlobalDisplayedSelection(group.Id);
                var providerId = ResolveRuntimeProvider(group.Id, selection);
                var behaviorId = providerId == null ? null : ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
                return new CreatureVisualOwnership(
                    null, group.Id, selection, providerId, behaviorId,
                    IsCompanion: false, FollowsOwnerBody: false, IsIndependentCompanion: false);
            }
        }

        return new CreatureVisualOwnership(
            null, null, SkinCatalog.BaseOptionId, null, null,
            IsCompanion: false, FollowsOwnerBody: false, IsIndependentCompanion: false);
    }

    internal static bool DoesProviderOwnCreatureVisual(string? providerId, Creature? creature)
    {
        if (string.IsNullOrWhiteSpace(providerId) || creature == null)
        {
            return false;
        }

        var ownership = ResolveCreatureVisualOwnership(creature);
        if (string.IsNullOrWhiteSpace(ownership.EffectiveBehaviorProviderId))
        {
            return false;
        }

        var requestedBehaviorId = ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
        return ownership.EffectiveBehaviorProviderId.Equals(requestedBehaviorId, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool DoesProviderAssemblyOwnCreatureVisual(Assembly assembly, Creature? creature)
    {
        if (creature == null)
        {
            return false;
        }

        var ownership = ResolveCreatureVisualOwnership(creature);
        return !string.IsNullOrWhiteSpace(ownership.EffectiveBehaviorProviderId) &&
               ManagedSkinModLoader.IsProviderAssemblyFor(ownership.EffectiveBehaviorProviderId, assembly);
    }

    internal static bool DoesProviderAssemblyOwnPlayerCharacterAppearance(
        Assembly assembly,
        Player? player,
        out string effectiveSelection)
    {
        effectiveSelection = SkinCatalog.BaseOptionId;
        if (player?.Character == null)
        {
            return false;
        }

        var group = ContextualSkinControls.FindGroup(
            player.Character.Id.Entry,
            player.Character.GetType().Name);
        if (group == null)
        {
            return false;
        }

        effectiveSelection = ResolveEffectivePlayerSelection(player, group.Id);
        if (string.IsNullOrWhiteSpace(effectiveSelection) ||
            effectiveSelection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ResolveRuntimeProvider(group.Id, effectiveSelection) is { } providerId &&
            ManagedSkinModLoader.IsProviderAssemblyFor(providerId, assembly))
        {
            return true;
        }

        var contributors = SkinService.Catalog?.GetSelectionProviderIds(group.Id, effectiveSelection);
        if (contributors != null)
        {
            foreach (var contributorId in contributors)
            {
                if (ManagedSkinModLoader.IsProviderAssemblyFor(contributorId, assembly))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string FormatCreatureDiagnosticContext(
        Creature? creature,
        NCreatureVisuals? visuals,
        string? actualProvider)
    {
        var ownership = ResolveCreatureVisualOwnership(creature);
        var localNetId = _netService?.NetId;
        var targetNetId = ownership.OwnerPlayer?.NetId;
        var modelId = creature?.ModelId.Entry ?? "<null>";
        var creatureHash = creature == null ? 0 : RuntimeHelpers.GetHashCode(creature);
        ulong visualId = 0;
        if (visuals != null)
        {
            try { if (GodotObject.IsInstanceValid(visuals)) visualId = visuals.GetInstanceId(); }
            catch { visualId = 0; }
        }

        var room = "Other";
        try
        {
            room = NCombatRoom.Instance != null ? "Combat"
                : NRestSiteRoom.Instance != null ? "RestSite"
                : NMerchantRoom.Instance != null ? "Merchant"
                : "Other";
        }
        catch
        {
            room = "Other";
        }

        var companionDetail = string.Empty;
        if (creature?.PetOwner is { } petOwner && ResolveCompanionGroupId(creature) is { } petGroupId)
        {
            var resolved = ResolveCompanionSelection(petOwner, petGroupId, creature);
            companionDetail = $" companionMode={resolved.Mode} ownerSelected={resolved.OwnerEffectiveSelection} " +
                              $"uiOption={resolved.UiOptionId}";
        }

        return $"pid={System.Environment.ProcessId} localNetId={localNetId?.ToString() ?? "-"} " +
               $"targetNetId={targetNetId?.ToString() ?? "-"} creature={modelId}#{creatureHash} " +
               $"visualId={visualId} room={room} selected={ownership.EffectiveSelection} " +
               $"selectedProvider={ownership.EffectiveBehaviorProviderId ?? "<none>"} " +
               $"actualProvider={actualProvider ?? "<none>"}{companionDetail}";
    }

    private static string ResolveEffectivePlayerSelection(Player player, string groupId)
    {
        if (IsTeammatePlayer(player))
        {
            return ResolveRemoteVisualSelection(player.NetId, player.Character.Id.Entry, groupId);
        }

        return SkinService.GetGlobalDisplayedSelection(groupId);
    }

    private static string? ResolveRuntimeProvider(string groupId, string? selection)
    {
        if (string.IsNullOrWhiteSpace(selection) ||
            selection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (SkinService.Catalog != null)
        {
            return SkinService.ResolveRuntimeProviderForSelection(groupId, selection);
        }

        return selection.Split("::", 2)[0];
    }

    private static string ResolveRemoteOstyFollowOption(
        IReadOnlyDictionary<string, string> scoped,
        string companionGroupId)
    {
        var catalog = SkinService.Catalog;
        if (catalog != null &&
            catalog.CompanionOwnerGroup(companionGroupId) is { } ownerGroupId &&
            scoped.TryGetValue(ownerGroupId, out var ownerOptionId) &&
            !string.IsNullOrEmpty(ownerOptionId))
        {
            return catalog.ResolveCompanionOptionForOwner(ownerGroupId, ownerOptionId, companionGroupId);
        }

        return SkinCatalog.BaseOptionId;
    }

    private static bool ShouldApplyRemoteAppearance() =>
        _netService?.Type.IsMultiplayer() == true;

    internal static bool IsMultiplayerSession => ShouldApplyRemoteAppearance();

    internal static string? GetScopedSelection(string groupId)
    {
        var scopes = _selectionScopes;
        if (scopes == null || scopes.Count == 0)
        {
            return null;
        }

        return scopes.Peek()?.GetValueOrDefault(groupId);
    }

    internal static IReadOnlyDictionary<string, string>? GetScopedSelections()
    {
        var scopes = _selectionScopes;
        return scopes is { Count: > 0 } ? scopes.Peek() : null;
    }

    internal static IReadOnlyList<IReadOnlyDictionary<string, string>> GetAvailableSelectionMaps()
    {
        if (!ShouldApplyRemoteAppearance())
        {
            return [];
        }

        Dictionary<string, string>? baselineCopy;
        List<(string GroupId, string OptionId)> effectiveBodies;
        List<(string CompanionGroupId, string OptionId)> independentCompanions;
        lock (Sync)
        {
            var effectiveByKey = new Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>(
                TeammateBodySnapshots);
            foreach (var entry in ManualSelections)
            {
                effectiveByKey[entry.Key] = entry.Value;
            }

            if (effectiveByKey.Count == 0 && ManualCompanionSelections.Count == 0)
            {
                return [];
            }

            baselineCopy = _hasActiveRunAppearanceState || BaselineSelections.Count > 0
                ? new Dictionary<string, string>(BaselineSelections, StringComparer.OrdinalIgnoreCase)
                : null;
            effectiveBodies = effectiveByKey.Values.ToList();
            independentCompanions = ManualCompanionSelections
                .Where(pair =>
                    !string.IsNullOrWhiteSpace(pair.Value) &&
                    !OstySkinChoices.IsFollowOwner(pair.Value) &&
                    !pair.Value.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
                    !PoroVariantBridge.IsPoroOption(pair.Value))
                .Select(pair => (pair.Key.CompanionGroupId, pair.Value))
                .ToList();
        }

        var maps = new List<IReadOnlyDictionary<string, string>>(effectiveBodies.Count + independentCompanions.Count);
        foreach (var (groupId, optionId) in effectiveBodies)
        {
            if (SkinService.TryBuildSessionCharacterSelectionWithBaseline(
                    groupId,
                    optionId,
                    baselineCopy,
                    out var overrides))
            {
                maps.Add(overrides);
            }
            else if (SkinService.Catalog == null)
            {
                maps.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [groupId] = optionId });
            }
        }

        // Single-group maps for independent teammate companion choices keep CustomSkeletonLoaderCompat
        // yielding while SkinCatalog.IsCompanionOnlyProviderSelection prevents companion-only packs
        // from activating character-wide behavior patches.
        foreach (var (companionGroupId, optionId) in independentCompanions)
        {
            if (IsCompanionOptionAvailableInCatalog(companionGroupId, optionId))
            {
                maps.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [companionGroupId] = optionId
                });
            }
        }

        return maps;
    }

    /// <summary>
    /// Resolves what this client draws for another player's character:
    /// In-run precedence is: manual teammate body override -> frozen run-entry snapshot ->
    /// (lazy baseline snapshot for mid-run joiner) -> vanilla (__base__).
    /// Before run start (character-select lobby), falls back to this client's current local config.
    /// </summary>
    internal static string ResolveRemoteVisualSelection(
        ulong playerNetId,
        string characterId,
        string groupId)
    {
        if (TryGetEffectiveTeammateBodyChoice(playerNetId, characterId, groupId, out _, out var optionId, out _))
        {
            return optionId;
        }

        if (_inRun && (_hasActiveRunAppearanceState || !string.IsNullOrWhiteSpace(_activeRunIdentity)))
        {
            return SkinCatalog.BaseOptionId;
        }

        return SkinService.Config.GetSelection(groupId);
    }

    internal static string GetSelectionForCreature(Creature creature, string groupId)
    {
        if (creature.PetOwner is { } petOwner)
        {
            if (IsTeammatePlayer(petOwner))
            {
                return ResolveCompanionSelection(petOwner, groupId, creature).UiOptionId;
            }

            if (PetSkinChoices.TryGetValue(creature, out var localManualPet))
            {
                return localManualPet.OptionId;
            }

            if (creature.Monster is Osty &&
                groupId.Equals("osty", StringComparison.OrdinalIgnoreCase))
            {
                return OstySkinChoices.Current(groupId);
            }

            return SkinService.Config.GetSelection(groupId);
        }

        var player = creature.Player;
        if (player == null)
        {
            return SkinService.Config.GetSelection(groupId);
        }

        return GetSelectionForPlayer(player, groupId);
    }

    internal static string GetSelectionForPlayer(Player player, string groupId)
    {
        if (FrameworkModelPreview.IsPreviewPlayer(player) || !IsTeammatePlayer(player))
        {
            return SkinService.Config.GetSelection(groupId);
        }

        return ResolveRemoteVisualSelection(player.NetId, player.Character.Id.Entry, groupId);
    }

    internal static bool CanEditSkinForCreature(Creature creature) => true;

    internal static bool CanEditSkinForPlayer(Player? player) => player != null;

    internal static bool CanEditLocalPlayerSkinInRun() => true;

    internal static Func<Player, string?>? TeammateDisplayNameResolverForTests { get; set; }

    internal static string? ResolveTeammateDisplayName(Player? player)
    {
        if (player == null)
        {
            return null;
        }

        if (TeammateDisplayNameResolverForTests is { } resolver)
        {
            return resolver(player);
        }

        try
        {
            var service = _netService ?? RunManager.Instance?.NetService;
            if (service != null)
            {
                var raw = PlatformUtil.GetPlayerNameRaw(service.Platform, player.NetId);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    return raw.Trim();
                }
            }
        }
        catch
        {
            // 测试环境或平台服务未就绪时退回 Creature.Name 或 NetId 标识。
        }

        try
        {
            var creatureName = player.Creature?.Name;
            if (!string.IsNullOrWhiteSpace(creatureName))
            {
                return creatureName.Trim();
            }
        }
        catch
        {
        }

        return null;
    }

    internal static void RequestIconRefresh(ulong playerNetId)
    {
        lock (Sync)
        {
            PendingIconRefreshes.Add(playerNetId);
        }
    }

    private static bool HasManualSelection(ulong playerNetId, string characterId)
    {
        lock (Sync)
        {
            return ManualSelections.ContainsKey((playerNetId, characterId));
        }
    }

    internal static bool HasManualTeammateSkin(Player player) =>
        _inRun && _netService is { } service && service.Type.IsMultiplayer() &&
        player.NetId != service.NetId && HasManualSelection(player.NetId, player.Character.Id.Entry);

    internal static bool UsesLocalFallbackControls(Creature creature) =>
        UsesLocalFallbackControls(creature.Player ?? creature.PetOwner);

    internal static bool UsesLocalFallbackControls(Player? owner)
    {
        if (!ShouldApplyRemoteAppearance())
        {
            return false;
        }

        var service = _netService;
        return owner != null &&
               service != null &&
               service.Type.IsMultiplayer() &&
               owner.NetId != service.NetId;
    }

    internal static bool TryGetIndividualTransform(
        Creature creature,
        string transformKey,
        out CharacterCombatTransform transform)
    {
        if (CanEditPetIndividually(creature))
        {
            return PetTransforms.TryGetValue(creature, out transform!);
        }

        if (UsesLocalFallbackControls(creature) && creature.Player is { } player)
        {
            lock (Sync)
            {
                return LocalFallbackTransforms.TryGetValue((player.NetId, transformKey), out transform!);
            }
        }

        transform = null!;
        return false;
    }

    internal static CharacterCombatTransform SetIndividualTransform(
        Creature creature,
        string transformKey,
        CharacterCombatTransform value)
    {
        var normalized = SkinService.NormalizeCharacterCombatTransform(value);
        if (CanEditPetIndividually(creature))
        {
            // The game keeps the same Creature when replacing its visuals. A second pet,
            // including another pet of the same owner and species, has a separate record.
            PetTransforms.AddOrUpdate(creature, normalized);
        }
        else if (UsesLocalFallbackControls(creature) && creature.Player is { } player)
        {
            lock (Sync)
            {
                LocalFallbackTransforms[(player.NetId, transformKey)] = normalized;
            }
        }
        return normalized;
    }

    internal static bool TrySetLocalFallbackSkin(
        Creature creature,
        string groupId,
        string optionId,
        out string? error)
    {
        var owner = creature.Player ?? creature.PetOwner;
        if (owner == null || !CanEditSkinForCreature(creature))
        {
            error = "当前联机外观由角色所属玩家控制。";
            return false;
        }

        return TrySetLocalFallbackSkinForPlayer(owner, groupId, optionId, out error);
    }

    internal static bool TrySetLocalFallbackSkinForPlayer(
        Player owner,
        string groupId,
        string optionId,
        out string? error)
    {
        error = null;
        var service = _netService;
        if (owner == null || service == null || owner.NetId == service.NetId ||
            !service.Type.IsMultiplayer() || !CanEditSkinForPlayer(owner))
        {
            error = "当前联机外观由角色所属玩家控制。";
            return false;
        }
        Dictionary<string, string>? baselineCopy;
        lock (Sync)
        {
            baselineCopy = _hasActiveRunAppearanceState || BaselineSelections.Count > 0
                ? new Dictionary<string, string>(BaselineSelections, StringComparer.OrdinalIgnoreCase)
                : null;
        }

        if (!SkinService.TryBuildSessionCharacterSelectionWithBaseline(
                groupId,
                optionId,
                baselineCopy,
                out _))
        {
            error = "找不到所选角色外观。";
            return false;
        }

        lock (Sync)
        {
            ManualSelections[(owner.NetId, owner.Character.Id.Entry)] = (groupId, optionId);
            foreach (var key in LocalFallbackTransforms.Keys
                         .Where(key => key.PlayerId == owner.NetId)
                         .ToArray())
            {
                LocalFallbackTransforms.Remove(key);
            }
            BumpSelectionVersionLocked(owner.NetId);
            PendingRefreshes.Add(owner.NetId);
            PendingRefreshParts[owner.NetId] = PendingPlayerRefreshParts.All;
            PendingIconRefreshes.Add(owner.NetId);
            _runtimeProvidersDirty = true;
            _appearanceRetryCooldown = 0;
        }
        CharacterAppearanceRuntime.ClearPendingCombatRetryCreatures(owner.NetId);
        ModLog.Info($"本机手动为联机玩家 {owner.NetId} 设置替代外观：{groupId}/{optionId}。");
        return true;
    }

    private static IDisposable PushScope(IReadOnlyDictionary<string, string>? selections)
    {
        _selectionScopes ??= new Stack<IReadOnlyDictionary<string, string>?>();
        _selectionScopes.Push(selections);
        return new SelectionScope();
    }

    internal static IDisposable? BeginCompanionGroupSelectionOverride(string companionGroupId, string resourceOptionId)
    {
        if (string.IsNullOrWhiteSpace(companionGroupId) || string.IsNullOrWhiteSpace(resourceOptionId))
        {
            return null;
        }

        var current = _selectionScopes is { Count: > 0 } ? _selectionScopes.Peek() : null;
        var merged = current != null
            ? new Dictionary<string, string>(current, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(SkinService.Config.Selections, StringComparer.OrdinalIgnoreCase);
        merged[companionGroupId] = resourceOptionId;
        return PushScope(merged);
    }

    /// <summary>
    /// When an outer player/creature scope is active on this thread and nested code enters a
    /// different target that uses local defaults (no override), pushing a null mask hides the
    /// outer override until disposed without affecting non-nested fast paths.
    /// </summary>
    internal static IDisposable? BeginLocalDefaultMaskIfNested() =>
        _selectionScopes is { Count: > 0 } && _selectionScopes.Peek() != null
            ? PushScope(null)
            : null;

    internal static IDisposable? BeginCreatureSelectionScope(Creature creature)
    {
        if (creature.PetOwner is { } petOwner)
        {
            if (FrameworkModelPreview.IsPreviewPlayer(petOwner))
            {
                return BeginLocalDefaultMaskIfNested();
            }

            var petGroupId = ResolveCompanionGroupId(creature);
            if (IsTeammatePlayer(petOwner))
            {
                var hasOwnerScope = TryGetPlayerSelectionMap(petOwner.NetId, petOwner.Character, out var ownerSelections);
                if (string.IsNullOrWhiteSpace(petGroupId))
                {
                    return hasOwnerScope ? PushScope(ownerSelections) : BeginLocalDefaultMaskIfNested();
                }

                var resolved = ResolveCompanionSelection(petOwner, petGroupId, creature);
                // Always write an explicit companion entry for teammates so local Config.Selections["osty"]
                // can never leak into a teammate's companion scope.
                var scoped = hasOwnerScope
                    ? new Dictionary<string, string>(ownerSelections, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                scoped[petGroupId] = resolved.ResourceOptionId;
                return PushScope(scoped);
            }

            if (PetSkinChoices.TryGetValue(creature, out var choice))
            {
                var scoped = new Dictionary<string, string>(
                    SkinService.Config.Selections,
                    StringComparer.OrdinalIgnoreCase);
                scoped[choice.GroupId] = OstySkinChoices.IsFollowOwner(choice.OptionId)
                    ? ResolveRemoteOstyFollowOption(scoped, choice.GroupId)
                    : PoroVariantBridge.IsPoroOption(choice.OptionId)
                        ? SkinCatalog.BaseOptionId
                        : choice.OptionId;
                return PushScope(scoped);
            }

            return BeginLocalDefaultMaskIfNested();
        }

        var player = creature.Player;
        if (player == null || FrameworkModelPreview.IsPreviewPlayer(player))
        {
            return BeginLocalDefaultMaskIfNested();
        }

        if (TryGetPlayerSelectionMap(player.NetId, player.Character, out var selections))
        {
            return PushScope(selections);
        }

        return BeginLocalDefaultMaskIfNested();
    }

    internal static IDisposable? BeginCreatureRuntimeScope(Creature creature)
    {
        var selectionScope = BeginCreatureSelectionScope(creature);
        if (selectionScope == null)
        {
            return null;
        }

        try
        {
            var modelId = creature.Player?.Character.Id.Entry ?? creature.Monster?.Id.Entry;
            var modelTypeName = creature.Player?.Character.GetType().Name ??
                                creature.Monster?.GetType().Name;
            var group = modelId == null
                ? null
                : ContextualSkinControls.FindGroup(modelId, modelTypeName);
            if (group == null)
            {
                return selectionScope;
            }

            var scenePath = creature.Player != null
                ? ContextualSkinControls.CanonicalScenePath(
                    "creature_visuals/" + modelId!.ToLowerInvariant())
                : ContextualSkinControls.GetMonsterVisualsPath(creature.Monster!);
            var resourceScope = SkinService.BeginCharacterRuntimeResourceScope(group.Id, scenePath);
            return resourceScope == null ? selectionScope : new CombinedScope(selectionScope, resourceScope);
        }
        catch
        {
            selectionScope.Dispose();
            throw;
        }
    }

    internal static bool IsSelectionOnlyScope(IDisposable scope) => scope is SelectionScope;

    /// <summary>
    /// Temporarily selects a player's local override map while the game builds a UI or visual
    /// object for that player (for example the multiplayer health-bar avatar). CharacterModel's
    /// icon getters do not receive a Player argument, so the caller must provide this context.
    /// </summary>
    /// <remarks>
    /// External HpWear and visual skin packs look up this exact 1-parameter signature via
    /// reflection: both <c>Type.GetMethod("BeginPlayerSelectionScope", ..., new[] { typeof(ulong) }, null)</c>
    /// and parameterless <c>AccessTools.Method(type, "BeginPlayerSelectionScope")</c>. Keep this
    /// name as a single 1-parameter method; internal callers that also pass a
    /// <see cref="CharacterModel"/> must use <see cref="BeginPlayerSelectionScopeForCharacter"/>.
    /// </remarks>
    internal static IDisposable? BeginPlayerSelectionScope(ulong playerNetId) =>
        BeginPlayerSelectionScopeForCharacter(playerNetId, character: null);

    internal static IDisposable? BeginPlayerSelectionScopeForCharacter(
        ulong playerNetId,
        CharacterModel? character)
    {
        if (!TryGetPlayerSelectionMap(playerNetId, character, out var selections))
        {
            return BeginLocalDefaultMaskIfNested();
        }

        return PushScope(selections);
    }

    /// <summary>
    /// Strictly resolves the selected runtime visual provider for <paramref name="player"/> in
    /// <paramref name="groupId"/>. Distinguishes three states:
    /// (1) single-player or confirmed local player in multiplayer -> returns <c>true</c> with the
    ///     local player's runtime provider ID (or <c>null</c> for vanilla / resource-only), masking
    ///     any outer nested teammate scope;
    /// (2) multiplayer teammate with an established selection projection (manual assignment or
    ///     run-start / restored snapshot) containing <paramref name="groupId"/> -> returns <c>true</c>
    ///     with that teammate's runtime provider ID (or <c>null</c> for vanilla / resource-only);
    /// (3) null/preview player, unavailable catalog, group mismatch with <c>player.Character</c>,
    ///     or unresolved teammate projection -> returns <c>false</c> and <c>providerId = null</c>
    ///     without falling back to local configuration or leaking outer thread scopes.
    /// </summary>
    /// <remarks>
    /// Public §5.8 reflection contract. Keep exact declaring type, method name, parameter order
    /// (<c>Player?</c>, <c>string</c>, <c>out string?</c>), and <c>bool</c> return type as a single
    /// overload.
    /// </remarks>
    public static bool TryGetPlayerSelectedRuntimeProvider(
        Player? player,
        string groupId,
        out string? providerId)
    {
        providerId = null;
        if (player == null ||
            string.IsNullOrWhiteSpace(groupId) ||
            SkinService.Catalog == null ||
            FrameworkModelPreview.IsPreviewPlayer(player) ||
            player.Character?.Id?.Entry is not { } characterEntry)
        {
            return false;
        }

        var playerGroupId = ContextualSkinControls.FindGroup(
            characterEntry,
            player.Character.GetType().Name)?.Id;
        if (playerGroupId == null ||
            !playerGroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var service = _netService;
        if (IsConfirmedLocalPlayer(player.NetId, service))
        {
            using var localMask = BeginLocalDefaultMaskIfNested();
            providerId = SkinService.GetSelectedRuntimeProvider(playerGroupId);
            return true;
        }

        if (!ShouldApplyRemoteAppearance() ||
            service == null ||
            !service.Type.IsMultiplayer() ||
            player.NetId == service.NetId ||
            !IsVerifiedSessionTeammate(player.NetId, characterEntry) ||
            !TryResolveStrictTeammateBodyOptionReadOnly(
                player.NetId,
                characterEntry,
                playerGroupId,
                out var optionId))
        {
            return false;
        }

        providerId = SkinService.ResolveRuntimeProviderForSelection(playerGroupId, optionId);
        return true;
    }

    internal static bool TryGetPlayerSelectedRuntimeProviderByNetId(
        ulong playerNetId,
        CharacterModel? character,
        out string groupId,
        out string? providerId)
    {
        groupId = string.Empty;
        providerId = null;
        if (character?.Id?.Entry is not { } characterEntry ||
            SkinService.Catalog == null)
        {
            return false;
        }

        var playerGroupId = ContextualSkinControls.FindGroup(
            characterEntry,
            character.GetType().Name)?.Id;
        if (string.IsNullOrWhiteSpace(playerGroupId))
        {
            return false;
        }

        groupId = playerGroupId;
        var service = _netService;
        if (IsConfirmedLocalPlayer(playerNetId, service))
        {
            using var localMask = BeginLocalDefaultMaskIfNested();
            providerId = SkinService.GetSelectedRuntimeProvider(playerGroupId);
            return true;
        }

        if (!ShouldApplyRemoteAppearance() ||
            service == null ||
            !service.Type.IsMultiplayer() ||
            playerNetId == service.NetId ||
            !IsVerifiedSessionTeammate(playerNetId, characterEntry) ||
            !TryResolveStrictTeammateBodyOptionReadOnly(
                playerNetId,
                characterEntry,
                playerGroupId,
                out var optionId))
        {
            return false;
        }

        providerId = SkinService.ResolveRuntimeProviderForSelection(playerGroupId, optionId);
        return true;
    }

    internal static IDisposable? BeginVerifiedPlayerControlledReplayScope(Player? player)
    {
        if (player != null && FrameworkModelPreview.IsPreviewPlayer(player))
        {
            return null;
        }

        if (player?.Character?.Id?.Entry is { } characterEntry &&
            ContextualSkinControls.FindGroup(characterEntry, player.Character.GetType().Name)?.Id is { } groupId &&
            TryGetPlayerSelectedRuntimeProvider(player, groupId, out var providerId) &&
            !string.IsNullOrWhiteSpace(providerId))
        {
            return SkinService.BeginControlledReplayScope(
                groupId,
                ManagedSkinModLoader.ResolveBehaviorProviderId(providerId));
        }

        return SkinService.BeginControlledReplayMaskIfNested();
    }

    internal static IDisposable? BeginVerifiedLocalPlayerControlledReplayScope(Player? player)
    {
        if (player != null && FrameworkModelPreview.IsPreviewPlayer(player))
        {
            return null;
        }

        if (player != null && IsConfirmedLocalPlayer(player.NetId, _netService))
        {
            return BeginVerifiedPlayerControlledReplayScope(player);
        }

        return SkinService.BeginControlledReplayMaskIfNested();
    }

    private static IReadOnlyList<(ulong PlayerId, CharacterModel Character)> GetActiveRunPlayers() =>
        ActiveRunPlayersResolverForTests?.Invoke() ?? CharacterAppearanceRuntime.GetRunPlayers();

    private static bool TryGetAuthoritativeSessionRoster(
        out IReadOnlyList<(ulong PlayerId, CharacterModel Character)> roster)
    {
        var lobby = _lobby;
        if (lobby != null)
        {
            var lobbyPlayers = EnumerateLobbyPlayers(lobby);
            if (lobbyPlayers.Count > 0)
            {
                roster = lobbyPlayers;
                return true;
            }
        }

        var runPlayers = GetActiveRunPlayers();
        if (runPlayers.Count > 0)
        {
            roster = runPlayers;
            return true;
        }

        roster = [];
        return false;
    }

    private static bool IsConfirmedLocalPlayer(ulong playerNetId, INetGameService? service)
    {
        if (service != null)
        {
            if (service.Type.IsMultiplayer())
            {
                return playerNetId == service.NetId;
            }

            return playerNetId == service.NetId || IsConfirmedSinglePlayerSeat(playerNetId);
        }

        try
        {
            if (LocalContext.NetId is { } localNetId && playerNetId == localNetId)
            {
                return true;
            }
        }
        catch
        {
            // Ignore partially initialized runtime context when verifying local identity.
        }

        return IsConfirmedSinglePlayerSeat(playerNetId);
    }

    private static bool IsConfirmedSinglePlayerSeat(ulong playerNetId)
    {
        var activePlayers = GetActiveRunPlayers();
        return activePlayers.Count == 1 && activePlayers[0].PlayerId == playerNetId;
    }

    private static bool IsVerifiedSessionTeammate(ulong playerNetId, string characterEntry)
    {
        if (TryGetAuthoritativeSessionRoster(out var authoritativeRoster))
        {
            foreach (var (activePlayerId, activeCharacter) in authoritativeRoster)
            {
                if (activePlayerId == playerNetId)
                {
                    return string.Equals(
                        activeCharacter?.Id?.Entry,
                        characterEntry,
                        StringComparison.OrdinalIgnoreCase);
                }
            }

            // Authoritative lobby / live NRun roster is available and explicitly excludes this seat:
            // never allow stale SessionPlayerCharacters or passed-in RunState to self-attest.
            return false;
        }

        lock (Sync)
        {
            if (SessionPlayerCharacters.TryGetValue(playerNetId, out var sessionCharacter))
            {
                return string.Equals(
                    sessionCharacter?.Id?.Entry,
                    characterEntry,
                    StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static bool TryResolveStrictTeammateBodyOptionReadOnly(
        ulong playerNetId,
        string characterId,
        string expectedGroupId,
        out string resolvedOptionId)
    {
        (string GroupId, string OptionId) manual = default;
        var hasManual = false;
        (string GroupId, string OptionId) snapshot = default;
        var hasSnapshot = false;
        var hasBaselineFallback = false;
        var baselineOption = SkinCatalog.BaseOptionId;

        lock (Sync)
        {
            hasManual = ManualSelections.TryGetValue((playerNetId, characterId), out manual);
            hasSnapshot = TeammateBodySnapshots.TryGetValue((playerNetId, characterId), out snapshot);
            if (!hasManual && !hasSnapshot && _inRun && _hasActiveRunAppearanceState)
            {
                baselineOption = BaselineSelections.TryGetValue(expectedGroupId, out var fromBaseline)
                    ? NormalizeSnapshotOption(fromBaseline)
                    : SkinCatalog.BaseOptionId;
                hasBaselineFallback = true;
            }
        }

        if (hasManual &&
            manual.GroupId.Equals(expectedGroupId, StringComparison.OrdinalIgnoreCase))
        {
            if (IsCharacterOptionAvailableInCatalog(manual.GroupId, manual.OptionId))
            {
                resolvedOptionId = manual.OptionId;
                return true;
            }
        }

        if (hasSnapshot &&
            snapshot.GroupId.Equals(expectedGroupId, StringComparison.OrdinalIgnoreCase))
        {
            resolvedOptionId = IsCharacterOptionAvailableInCatalog(snapshot.GroupId, snapshot.OptionId)
                ? snapshot.OptionId
                : SkinCatalog.BaseOptionId;
            return true;
        }

        if (hasManual &&
            manual.GroupId.Equals(expectedGroupId, StringComparison.OrdinalIgnoreCase))
        {
            resolvedOptionId = SkinCatalog.BaseOptionId;
            return true;
        }

        if (hasBaselineFallback)
        {
            resolvedOptionId = IsCharacterOptionAvailableInCatalog(expectedGroupId, baselineOption)
                ? baselineOption
                : SkinCatalog.BaseOptionId;
            return true;
        }

        resolvedOptionId = SkinCatalog.BaseOptionId;
        return false;
    }

    /// <summary>
    /// Keeps both a player's selected option map and that option's private Godot resource overlay
    /// active while a non-combat character scene is loaded and attached to the tree. Merchant and
    /// rest-site visuals are created from a shared CharacterModel, so selection-only scoping is not
    /// enough for skins with their own skeleton dependencies or managed Godot scripts.
    /// </summary>
    internal static IDisposable? BeginPlayerRuntimeScope(Player player, string scenePath)
    {
        var selectionScope = BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        if (selectionScope == null)
        {
            return null;
        }

        try
        {
            var group = ContextualSkinControls.FindGroup(
                player.Character.Id.Entry,
                player.Character.GetType().Name);
            if (group == null)
            {
                return selectionScope;
            }

            var resourceScope = SkinService.BeginRuntimeResourceScope(group.Id, scenePath);
            return new CombinedScope(selectionScope, resourceScope);
        }
        catch
        {
            selectionScope.Dispose();
            throw;
        }
    }

    private static bool TryGetEffectiveTeammateBodyChoice(
        ulong playerNetId,
        string characterId,
        string? knownGroupId,
        out string resolvedGroupId,
        out string resolvedOptionId,
        out Dictionary<string, string>? baselineCopy)
    {
        (string GroupId, string OptionId) manual = default;
        var hasManual = false;
        (string GroupId, string OptionId) snapshot = default;
        var hasSnapshot = false;
        lock (Sync)
        {
            hasManual = ManualSelections.TryGetValue((playerNetId, characterId), out manual);
            hasSnapshot = TeammateBodySnapshots.TryGetValue((playerNetId, characterId), out snapshot);
            if (!hasManual && !hasSnapshot && _inRun && _hasActiveRunAppearanceState)
            {
                var fallbackGroupId = string.IsNullOrWhiteSpace(knownGroupId)
                    ? characterId.ToLowerInvariant()
                    : knownGroupId;
                var baselineOption = BaselineSelections.TryGetValue(fallbackGroupId, out var fromBaseline)
                    ? NormalizeSnapshotOption(fromBaseline)
                    : SkinCatalog.BaseOptionId;
                snapshot = (fallbackGroupId, baselineOption);
                TeammateBodySnapshots[(playerNetId, characterId)] = snapshot;
                hasSnapshot = true;
            }

            baselineCopy = _hasActiveRunAppearanceState || BaselineSelections.Count > 0
                ? new Dictionary<string, string>(BaselineSelections, StringComparer.OrdinalIgnoreCase)
                : null;
        }

        if (hasManual)
        {
            if (IsCharacterOptionAvailableInCatalog(manual.GroupId, manual.OptionId))
            {
                resolvedGroupId = manual.GroupId;
                resolvedOptionId = manual.OptionId;
                return true;
            }

            // Uninstalled manual body pack degrades only this entry back to the teammate's snapshot / vanilla.
        }

        if (hasSnapshot)
        {
            resolvedGroupId = snapshot.GroupId;
            resolvedOptionId = IsCharacterOptionAvailableInCatalog(snapshot.GroupId, snapshot.OptionId)
                ? snapshot.OptionId
                : SkinCatalog.BaseOptionId;
            return true;
        }

        if (hasManual)
        {
            resolvedGroupId = manual.GroupId;
            resolvedOptionId = SkinCatalog.BaseOptionId;
            return true;
        }

        resolvedGroupId = string.Empty;
        resolvedOptionId = SkinCatalog.BaseOptionId;
        return false;
    }

    private static bool TryGetPlayerSelectionMap(
        ulong playerNetId,
        CharacterModel? character,
        out IReadOnlyDictionary<string, string> selections)
    {
        var service = _netService;
        if (!ShouldApplyRemoteAppearance() || service == null ||
            !service.Type.IsMultiplayer() || playerNetId == service.NetId)
        {
            selections = null!;
            return false;
        }

        var resolvedCharacter = character;
        if (resolvedCharacter == null &&
            TryGetPlayerCharacter(playerNetId, out var discoveredCharacter))
        {
            resolvedCharacter = discoveredCharacter;
        }

        if (resolvedCharacter == null)
        {
            selections = null!;
            return false;
        }

        var knownGroupId = ContextualSkinControls.FindGroup(
            resolvedCharacter.Id.Entry,
            resolvedCharacter.GetType().Name)?.Id;
        if (!TryGetEffectiveTeammateBodyChoice(
                playerNetId,
                resolvedCharacter.Id.Entry,
                knownGroupId,
                out var groupId,
                out var optionId,
                out var baselineCopy))
        {
            selections = null!;
            return false;
        }

        if (SkinService.TryBuildSessionCharacterSelectionWithBaseline(
                groupId,
                optionId,
                baselineCopy,
                out selections))
        {
            return true;
        }

        if (SkinService.Catalog == null)
        {
            selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [groupId] = optionId
            };
            return true;
        }

        // Option became unavailable: explicitly scope this teammate to vanilla so live local config never leaks.
        if (SkinService.TryBuildSessionCharacterSelectionWithBaseline(
                groupId,
                SkinCatalog.BaseOptionId,
                baselineCopy,
                out selections))
        {
            return true;
        }

        selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [groupId] = SkinCatalog.BaseOptionId
        };
        return true;
    }

    private static string NormalizeSnapshotOption(string? optionId)
    {
        if (string.IsNullOrWhiteSpace(optionId) ||
            RandomCharacterSkinPolicy.IsRandom(optionId) ||
            CharacterSkinBundlePolicy.TryGetSelectionBundleName(optionId, out _))
        {
            return SkinCatalog.BaseOptionId;
        }

        return optionId!;
    }

    private static bool IsCharacterOptionAvailableInCatalog(string groupId, string optionId)
    {
        if (string.IsNullOrWhiteSpace(optionId) ||
            optionId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var catalog = SkinService.Catalog;
        if (catalog == null)
        {
            return true;
        }

        var group = catalog.Groups.FirstOrDefault(candidate =>
            candidate.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        return group != null &&
               catalog.IsCharacterAppearanceGroup(group.Id) &&
               group.Options.Any(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsCompanionOptionAvailableInCatalog(string companionGroupId, string optionId)
    {
        if (string.IsNullOrWhiteSpace(optionId) ||
            optionId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
            OstySkinChoices.IsFollowOwner(optionId))
        {
            return true;
        }

        var catalog = SkinService.Catalog;
        if (PoroVariantBridge.IsPoroOption(optionId))
        {
            return catalog == null || PoroVariantBridge.TryParseOption(optionId, out _);
        }

        if (catalog == null)
        {
            return true;
        }

        var group = catalog.Groups.FirstOrDefault(candidate =>
            candidate.Id.Equals(companionGroupId, StringComparison.OrdinalIgnoreCase));
        return group != null &&
               group.Options.Any(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatRunIdentitySummary(string? runIdentity)
    {
        if (string.IsNullOrWhiteSpace(runIdentity))
        {
            return "<none>";
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(runIdentity)));
        return hash[..12];
    }

    private static Dictionary<string, string> CaptureCommittedBaselineSelections()
    {
        // Deliberately read committed Config.Selections only (never CharacterPreviewSelections or thread scopes).
        var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var catalog = SkinService.Catalog;
        foreach (var pair in SkinService.Config.Selections)
        {
            var normalized = NormalizeSnapshotOption(pair.Value);
            if (catalog != null && !normalized.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                normalized = catalog.ResolveStoredVisualSelectionId(pair.Key, normalized);
            }

            baseline[pair.Key] = string.IsNullOrWhiteSpace(normalized)
                ? SkinCatalog.BaseOptionId
                : normalized;
        }

        return baseline;
    }

    private static Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>
        CaptureTeammateBodySnapshots(
            IReadOnlyList<(ulong PlayerId, CharacterModel Character)> players,
            ulong localPlayerId,
            IReadOnlyDictionary<string, string> baseline)
    {
        var snapshots = new Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>();
        var catalog = SkinService.Catalog;
        foreach (var (playerId, character) in players)
        {
            if (playerId == localPlayerId || character == null)
            {
                continue;
            }

            var characterId = character.Id.Entry;
            var groupId = ContextualSkinControls.FindGroup(characterId, character.GetType().Name)?.Id ??
                          characterId.ToLowerInvariant();
            var rawOption = baseline.TryGetValue(groupId, out var baselineOption)
                ? baselineOption
                : SkinCatalog.BaseOptionId;
            var normalized = NormalizeSnapshotOption(rawOption);
            if (catalog != null && !IsCharacterOptionAvailableInCatalog(groupId, normalized))
            {
                normalized = SkinCatalog.BaseOptionId;
            }

            // Explicit __base__ is recorded too so a later local switch cannot pull this teammate off vanilla.
            snapshots[(playerId, characterId)] = (groupId, normalized);
        }

        return snapshots;
    }

    internal static void PreparePendingSavedRun(
        string? runIdentity,
        INetGameService? service,
        IReadOnlyList<(ulong PlayerId, CharacterModel Character)> players)
    {
        if (service?.Type.IsMultiplayer() != true)
        {
            return;
        }

        lock (Sync)
        {
            _pendingSavedRun = new PendingSavedRunContext(runIdentity, service, players.ToArray());
        }

        ModLog.Info(
            $"联机读档待恢复登记：pid={System.Environment.ProcessId} localNetId={service.NetId} " +
            $"runId={FormatRunIdentitySummary(runIdentity)} event=SavedSetupPending players={players.Count}（暂不消费挂起记录）。");
    }

    internal static void ClearPendingSavedRun(string reason)
    {
        PendingSavedRunContext? cleared;
        lock (Sync)
        {
            cleared = _pendingSavedRun;
            _pendingSavedRun = null;
        }

        if (cleared != null)
        {
            ModLog.Info(
                $"联机读档未进入房间，保留挂起记录不消费：pid={System.Environment.ProcessId} " +
                $"localNetId={cleared.Service.NetId} runId={FormatRunIdentitySummary(cleared.RunIdentity)} reason={reason}。");
        }
    }

    internal static void OnLoadRunEntering(RunState? state)
    {
        PendingSavedRunContext? pending;
        lock (Sync)
        {
            pending = _pendingSavedRun;
            _pendingSavedRun = null;
        }

        var manager = RunManager.Instance;
        var liveService = LoadRunNetServiceResolverForTests?.Invoke() ?? manager?.NetService;
        if (liveService?.Type.IsMultiplayer() != true)
        {
            // Never let a stale pending multiplayer load context pollute a subsequent single-player run
            // or prematurely consume suspended multiplayer state.
            if (pending != null)
            {
                ModLog.Info(
                    $"检测到非联机读档入口，忽略残留待恢复上下文并保留联机挂起记录：pid={System.Environment.ProcessId} " +
                    $"staleRunId={FormatRunIdentitySummary(pending.RunIdentity)}。");
            }

            var singlePlayers = state?.Players is { Count: > 0 } stateOnlyPlayers
                ? ExtractLocalCharacterGroups(stateOnlyPlayers, filterPlayerId: null)
                : ExtractLocalCharacterGroups(CharacterAppearanceRuntime.GetRunPlayers(), filterPlayerId: null);
            var singleRunIdentity = state?.Rng?.StringSeed;
            EnsureRunCharacterResourcesReadyOnce(
                singlePlayers,
                singleRunIdentity,
                localNetId: null,
                loadPath: "SingleplayerLoadRun");
            ArmFirstModelBuildDiagnostic(singleRunIdentity, localNetId: null, loadPath: "SingleplayerLoadRun");
            return;
        }

        var players = state?.Players is { Count: > 0 } statePlayers
            ? statePlayers.Select(player => (player.NetId, player.Character)).ToArray()
            : pending?.Players ?? GetSessionPlayers();
        var liveIdentity = TryBuildRunIdentity(manager, state, liveService.NetId);
        var pendingMatchesLive = pending != null &&
            ReferenceEquals(pending.Service, liveService) &&
            (string.IsNullOrWhiteSpace(liveIdentity) ||
             string.Equals(pending.RunIdentity, liveIdentity, StringComparison.Ordinal));
        var identity = liveIdentity ?? (pendingMatchesLive ? pending!.RunIdentity : null);
        OnMultiplayerRunStarting(identity, liveService, players, isSavedRun: true);

        var localCharacters = ExtractLocalCharacterGroups(players, liveService.NetId);
        var teammateProviders = ExtractTeammateRequiredProviderIds(players, liveService.NetId);
        EnsureRunCharacterResourcesReadyOnce(
            localCharacters,
            identity,
            liveService.NetId,
            loadPath: "MultiplayerLoadRun",
            teammateProviders);
        ArmFirstModelBuildDiagnostic(identity, liveService.NetId, loadPath: "MultiplayerLoadRun");
    }

    internal static void OnSaveRun()
    {
        PersistActiveRunAppearanceState(reason: "SaveRun");
    }

    private static void PersistActiveRunAppearanceState(string reason)
    {
        MultiplayerRunAppearanceState? record = null;
        string? recordPath = null;
        lock (Sync)
        {
            if (!_inRun || !_hasActiveRunAppearanceState || _activeRunEnded ||
                string.IsNullOrWhiteSpace(_activeRunIdentity) || !_activeLocalPlayerId.HasValue)
            {
                return;
            }

            recordPath = _activeRecordPath;
            record = BuildAppearanceRecordLocked(_activeRunIdentity, _activeLocalPlayerId.Value);
        }

        if (string.IsNullOrWhiteSpace(recordPath) && record != null)
        {
            recordPath = MultiplayerRunAppearanceStore.TryResolveRecordPath(record.LocalPlayerId);
            if (!string.IsNullOrWhiteSpace(recordPath))
            {
                lock (Sync)
                {
                    if (_inRun && string.Equals(_activeRunIdentity, record.RunIdentity, StringComparison.Ordinal))
                    {
                        _activeRecordPath = recordPath;
                    }
                }
            }
        }

        if (record == null || string.IsNullOrWhiteSpace(recordPath))
        {
            return;
        }

        try
        {
            MultiplayerRunAppearanceStore.Save(recordPath, record);
            ModLog.Info(
                $"联机外观对局记录已写入：pid={System.Environment.ProcessId} localNetId={record.LocalPlayerId} " +
                $"runId={FormatRunIdentitySummary(record.RunIdentity)} reason={reason} " +
                $"snapshots={record.TeammateBodySnapshots.Count} manualBodies={record.TeammateManualBodies.Count} " +
                $"manualCompanions={record.TeammateCompanions.Count}。");
        }
        catch (Exception exception)
        {
            ModLog.Warn("写入联机外观对局记录失败，不影响游戏存档：" + exception.GetBaseException().Message);
        }
    }

    private static MultiplayerRunAppearanceState BuildAppearanceRecordLocked(string runIdentity, ulong localPlayerId) =>
        new()
        {
            Version = 1,
            RunIdentity = runIdentity,
            LocalPlayerId = localPlayerId,
            BaselineSelections = new Dictionary<string, string>(BaselineSelections, StringComparer.OrdinalIgnoreCase),
            TeammateBodySnapshots = TeammateBodySnapshots
                .Select(entry => new TeammateBodySnapshotRecord
                {
                    PlayerId = entry.Key.PlayerId,
                    CharacterId = entry.Key.CharacterId,
                    GroupId = entry.Value.GroupId,
                    OptionId = entry.Value.OptionId
                })
                .ToList(),
            TeammateManualBodies = ManualSelections
                .Select(entry => new TeammateManualBodyRecord
                {
                    PlayerId = entry.Key.PlayerId,
                    CharacterId = entry.Key.CharacterId,
                    GroupId = entry.Value.GroupId,
                    OptionId = entry.Value.OptionId
                })
                .ToList(),
            TeammateCompanions = ManualCompanionSelections
                .Select(entry => new TeammateCompanionRecord
                {
                    PlayerId = entry.Key.PlayerId,
                    CompanionGroupId = entry.Key.CompanionGroupId,
                    OptionId = entry.Value
                })
                .ToList()
        };

    private static void DeleteSeatAppearanceRecord(ulong? localPlayerId, string? knownPath, string reason)
    {
        var path = knownPath ?? (localPlayerId.HasValue
            ? MultiplayerRunAppearanceStore.TryResolveRecordPath(localPlayerId.Value)
            : null);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (MultiplayerRunAppearanceStore.Delete(path))
        {
            ModLog.Info(
                $"已清理本席位联机外观对局记录：pid={System.Environment.ProcessId} " +
                $"localNetId={localPlayerId?.ToString() ?? "-"} reason={reason}。");
        }
    }

    private static bool DeleteMatchingSeatAppearanceRecord(
        ulong? localPlayerId,
        string? knownPath,
        string expectedIdentity,
        string reason)
    {
        var path = knownPath ?? (localPlayerId.HasValue
            ? MultiplayerRunAppearanceStore.TryResolveRecordPath(localPlayerId.Value)
            : null);
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (MultiplayerRunAppearanceStore.DeleteIfMatching(path, expectedIdentity))
        {
            ModLog.Info(
                $"已清理匹配本局的本席位联机外观对局记录：pid={System.Environment.ProcessId} " +
                $"localNetId={localPlayerId?.ToString() ?? "-"} runId={FormatRunIdentitySummary(expectedIdentity)} reason={reason}。");
            return true;
        }

        return false;
    }

    internal static string? TryBuildRunIdentity(
        long startTime,
        string? seed,
        ulong localPlayerId,
        IEnumerable<ulong> playerIds)
    {
        if (string.IsNullOrWhiteSpace(seed))
        {
            return null;
        }

        var ids = playerIds.ToArray();
        return ids.Length == 0
            ? null
            : CharacterSkinBundleRunState.Identity(startTime, seed, localPlayerId, ids);
    }

    private static string? TryBuildRunIdentity(RunManager? manager, RunState? state, ulong? localPlayerId = null)
    {
        try
        {
            if (manager == null)
            {
                return null;
            }

            state ??= manager.DebugOnlyGetState();
            if (state == null || state.Players.Count == 0)
            {
                return null;
            }

            if (RunStartTimeField?.GetValue(manager) is not long startTime)
            {
                return null;
            }

            var localId = localPlayerId ?? manager.NetService?.NetId;
            return localId.HasValue
                ? TryBuildRunIdentity(startTime, state.Rng?.StringSeed, localId.Value, state.Players.Select(p => p.NetId))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsRunEndedOrAbandoned(RunManager manager)
    {
        try
        {
            if (manager.IsGameOver || manager.IsAbandoned)
            {
                return true;
            }

            return RunHasEndedProperty?.GetValue(manager) is true;
        }
        catch
        {
            return false;
        }
    }

    internal static void OnMultiplayerRunStarting(
        string? runIdentity,
        INetGameService? service,
        bool isSavedRun) =>
        OnMultiplayerRunStarting(runIdentity, service, players: null, isSavedRun);

    internal static void OnMultiplayerRunStarting(
        string? runIdentity,
        INetGameService? service,
        IReadOnlyList<(ulong PlayerId, CharacterModel Character)>? players,
        bool isSavedRun)
    {
        if (service?.Type.IsMultiplayer() != true)
        {
            return;
        }

        lock (Sync)
        {
            if (_inRun && _hasActiveRunAppearanceState &&
                !string.IsNullOrWhiteSpace(runIdentity) &&
                string.Equals(_activeRunIdentity, runIdentity, StringComparison.Ordinal) &&
                ReferenceEquals(_netService, service))
            {
                // Run start / resume binds business state once per run.
                return;
            }
        }

        LegacySkinSyncCompat.EnsureRegistered(service);
        var sessionPlayers = players is { Count: > 0 }
            ? players
            : GetSessionPlayers();
        var recordPath = MultiplayerRunAppearanceStore.TryResolveRecordPath(service.NetId);

        _lobby = null;
        _needsLobbyRoundReset = false;
        _activeRunEnded = false;
        _netService = service;
        _inRun = true;
        _activeRunIdentity = runIdentity;
        _activeLocalPlayerId = service.NetId;
        _activeRecordPath = recordPath;

        bool hadActive;
        MultiplayerRunAppearanceState? suspendedRecord = null;
        lock (Sync)
        {
            _pendingSavedRun = null;
            hadActive = ManualSelections.Count > 0 || TeammateBodySnapshots.Count > 0 || ManualCompanionSelections.Count > 0;

            if (isSavedRun &&
                !string.IsNullOrWhiteSpace(runIdentity) &&
                string.Equals(_suspendedRunIdentity, runIdentity, StringComparison.Ordinal))
            {
                suspendedRecord = new MultiplayerRunAppearanceState
                {
                    Version = 1,
                    RunIdentity = runIdentity,
                    LocalPlayerId = _suspendedLocalPlayerId ?? service.NetId,
                    BaselineSelections = new Dictionary<string, string>(
                        SuspendedBaselineSelections,
                        StringComparer.OrdinalIgnoreCase),
                    TeammateBodySnapshots = SuspendedTeammateBodySnapshots
                        .Select(e => new TeammateBodySnapshotRecord
                        {
                            PlayerId = e.Key.PlayerId,
                            CharacterId = e.Key.CharacterId,
                            GroupId = e.Value.GroupId,
                            OptionId = e.Value.OptionId
                        })
                        .ToList(),
                    TeammateManualBodies = SuspendedManualSelections
                        .Select(e => new TeammateManualBodyRecord
                        {
                            PlayerId = e.Key.PlayerId,
                            CharacterId = e.Key.CharacterId,
                            GroupId = e.Value.GroupId,
                            OptionId = e.Value.OptionId
                        })
                        .ToList(),
                    TeammateCompanions = SuspendedManualCompanionSelections
                        .Select(e => new TeammateCompanionRecord
                        {
                            PlayerId = e.Key.PlayerId,
                            CompanionGroupId = e.Key.CompanionGroupId,
                            OptionId = e.Value
                        })
                        .ToList()
                };
            }

            ClearActiveTablesLocked();
            ClearSuspendedTablesLocked();
            LocalFallbackTransforms.Clear();
            PendingRefreshes.Clear();
            PendingRefreshParts.Clear();
            PendingIconRefreshes.Clear();
            SelectionVersions.Clear();
            _runAppearanceEpoch++;
            _lastReadinessEnsuredKey = null;
            _runtimeProvidersDirty = false;
            _appearanceRetryCooldown = 0;
        }
        CharacterAppearanceRuntime.ClearAllPendingCombatRetryCreatures();

        string source;
        MultiplayerRunAppearanceState? recordToRestore = null;
        if (!isSavedRun)
        {
            // New multiplayer run: discard any previous run record for this seat and freeze fresh snapshots.
            DeleteSeatAppearanceRecord(service.NetId, recordPath, "NewMultiplayerRun");
            source = "NewRunSnapshot";
        }
        else if (suspendedRecord != null)
        {
            recordToRestore = suspendedRecord;
            source = "MemorySuspended";
        }
        else if (!string.IsNullOrWhiteSpace(runIdentity) && !string.IsNullOrWhiteSpace(recordPath))
        {
            recordToRestore = MultiplayerRunAppearanceStore.LoadMatching(recordPath, runIdentity);
            source = recordToRestore != null ? "DiskSidecar" : "SavedRunFreshSnapshot";
        }
        else
        {
            source = "SavedRunFreshSnapshot";
        }

        Dictionary<string, string> nextBaseline;
        Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)> nextSnapshots;
        Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)> nextManualBodies;
        Dictionary<(ulong PlayerId, string CompanionGroupId), string> nextManualCompanions;
        var degradedCount = 0;

        if (recordToRestore != null)
        {
            ValidateRestoredRecord(
                recordToRestore,
                sessionPlayers,
                service.NetId,
                out nextBaseline,
                out nextSnapshots,
                out nextManualBodies,
                out nextManualCompanions,
                out degradedCount);
        }
        else
        {
            nextBaseline = CaptureCommittedBaselineSelections();
            nextSnapshots = CaptureTeammateBodySnapshots(sessionPlayers, service.NetId, nextBaseline);
            nextManualBodies = [];
            nextManualCompanions = new Dictionary<(ulong PlayerId, string CompanionGroupId), string>(
                CompanionKeyComparer.Instance);
        }

        var hasAnyTeammateState = false;
        lock (Sync)
        {
            if (_inRun && string.Equals(_activeRunIdentity, runIdentity, StringComparison.Ordinal))
            {
                foreach (var pair in nextBaseline)
                {
                    BaselineSelections[pair.Key] = pair.Value;
                }

                foreach (var pair in nextSnapshots)
                {
                    TeammateBodySnapshots[pair.Key] = pair.Value;
                }

                foreach (var pair in nextManualBodies)
                {
                    ManualSelections[pair.Key] = pair.Value;
                }

                foreach (var pair in nextManualCompanions)
                {
                    ManualCompanionSelections[pair.Key] = pair.Value;
                }

                foreach (var (playerId, character) in sessionPlayers)
                {
                    if (character != null)
                    {
                        SessionPlayerCharacters[playerId] = character;
                    }
                }

                _hasActiveRunAppearanceState = true;
                hasAnyTeammateState = TeammateBodySnapshots.Count > 0 ||
                                      ManualSelections.Count > 0 ||
                                      ManualCompanionSelections.Count > 0;
            }
        }

        ModLog.Info(
            $"联机对局外观状态就绪：pid={System.Environment.ProcessId} localNetId={service.NetId} " +
            $"runId={FormatRunIdentitySummary(runIdentity)} event={(isSavedRun ? "ResumeSavedRun" : "NewRun")} " +
            $"source={source} degraded={degradedCount} baseline={nextBaseline.Count} " +
            $"snapshots={nextSnapshots.Count} manualBodies={nextManualBodies.Count} " +
            $"manualCompanions={nextManualCompanions.Count}。");

        if (hasAnyTeammateState || hadActive)
        {
            try
            {
                SkinService.RefreshSessionRuntimeProviders();
            }
            catch (Exception exception)
            {
                lock (Sync)
                {
                    _runtimeProvidersDirty = true;
                }
                ModLog.Warn("刷新联机外观运行时提供者失败，已保留重试：" + exception.GetBaseException().Message);
            }
        }

        if (!isSavedRun)
        {
            var localCharacters = ExtractLocalCharacterGroups(sessionPlayers, service.NetId);
            var teammateProviders = ExtractTeammateRequiredProviderIds(sessionPlayers, service.NetId);
            EnsureRunCharacterResourcesReadyOnce(
                localCharacters,
                runIdentity,
                service.NetId,
                loadPath: "MultiplayerNewRun",
                teammateProviders);
            ArmFirstModelBuildDiagnostic(runIdentity, service.NetId, loadPath: "MultiplayerNewRun");
        }
    }

    private static void ValidateRestoredRecord(
        MultiplayerRunAppearanceState record,
        IReadOnlyList<(ulong PlayerId, CharacterModel Character)> sessionPlayers,
        ulong localPlayerId,
        out Dictionary<string, string> baseline,
        out Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)> snapshots,
        out Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)> manualBodies,
        out Dictionary<(ulong PlayerId, string CompanionGroupId), string> manualCompanions,
        out int degradedCount)
    {
        degradedCount = 0;
        var catalog = SkinService.Catalog;
        baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in record.BaselineSelections)
        {
            var normalized = NormalizeSnapshotOption(pair.Value);
            if (catalog != null && !normalized.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                var resolved = catalog.ResolveStoredVisualSelectionId(pair.Key, normalized);
                if (!resolved.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    normalized = resolved;
                }
            }

            baseline[pair.Key] = string.IsNullOrWhiteSpace(normalized)
                ? SkinCatalog.BaseOptionId
                : normalized;
        }

        // Map live session players by NetId so we verify real character ids when present.
        var playerCharacterByNetId = new Dictionary<ulong, CharacterModel>();
        foreach (var (playerId, character) in sessionPlayers)
        {
            if (playerId != localPlayerId && character != null)
            {
                playerCharacterByNetId[playerId] = character;
            }
        }

        snapshots = [];
        foreach (var item in record.TeammateBodySnapshots)
        {
            if (item == null || item.PlayerId == localPlayerId ||
                string.IsNullOrWhiteSpace(item.CharacterId) || string.IsNullOrWhiteSpace(item.GroupId))
            {
                continue;
            }

            var canonicalCharacterId = item.CharacterId;
            if (playerCharacterByNetId.TryGetValue(item.PlayerId, out var actualChar))
            {
                if (!actualChar.Id.Entry.Equals(item.CharacterId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                canonicalCharacterId = actualChar.Id.Entry;
            }

            var option = NormalizeSnapshotOption(item.OptionId);
            if (!IsCharacterOptionAvailableInCatalog(item.GroupId, option))
            {
                degradedCount++;
                ModLog.Warn(
                    $"恢复联机队友入局快照降级：玩家 {item.PlayerId}（{item.GroupId}）原皮肤 {option} 已不可用，仅该条目回退原版。");
                option = SkinCatalog.BaseOptionId;
            }

            snapshots[(item.PlayerId, canonicalCharacterId)] = (item.GroupId, option);
        }

        // Ensure every live teammate has an entry (e.g. player joined after record was written).
        foreach (var (playerId, character) in playerCharacterByNetId)
        {
            var key = (playerId, character.Id.Entry);
            if (!snapshots.ContainsKey(key))
            {
                var groupId = ContextualSkinControls.FindGroup(character.Id.Entry, character.GetType().Name)?.Id ??
                              character.Id.Entry.ToLowerInvariant();
                var fromBaseline = baseline.TryGetValue(groupId, out var option)
                    ? NormalizeSnapshotOption(option)
                    : SkinCatalog.BaseOptionId;
                if (!IsCharacterOptionAvailableInCatalog(groupId, fromBaseline))
                {
                    fromBaseline = SkinCatalog.BaseOptionId;
                }

                snapshots[key] = (groupId, fromBaseline);
            }
        }

        manualBodies = [];
        foreach (var item in record.TeammateManualBodies)
        {
            if (item == null || item.PlayerId == localPlayerId ||
                string.IsNullOrWhiteSpace(item.CharacterId) || string.IsNullOrWhiteSpace(item.GroupId))
            {
                continue;
            }

            var canonicalCharacterId = item.CharacterId;
            if (playerCharacterByNetId.TryGetValue(item.PlayerId, out var actualChar))
            {
                if (!actualChar.Id.Entry.Equals(item.CharacterId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                canonicalCharacterId = actualChar.Id.Entry;
            }

            var option = NormalizeSnapshotOption(item.OptionId);
            if (!IsCharacterOptionAvailableInCatalog(item.GroupId, option))
            {
                degradedCount++;
                ModLog.Warn(
                    $"恢复联机队友本体手选降级：玩家 {item.PlayerId}（{item.GroupId}）手选皮肤 {option} 已不可用，仅移除该条手选并回退快照/原版。");
                continue;
            }

            manualBodies[(item.PlayerId, canonicalCharacterId)] = (item.GroupId, option);
        }

        manualCompanions = new Dictionary<(ulong PlayerId, string CompanionGroupId), string>(
            CompanionKeyComparer.Instance);
        foreach (var item in record.TeammateCompanions)
        {
            if (item == null || item.PlayerId == localPlayerId ||
                string.IsNullOrWhiteSpace(item.CompanionGroupId) || string.IsNullOrWhiteSpace(item.OptionId))
            {
                continue;
            }

            if (OstySkinChoices.IsFollowOwner(item.OptionId))
            {
                continue;
            }

            if (!IsCompanionOptionAvailableInCatalog(item.CompanionGroupId, item.OptionId))
            {
                degradedCount++;
                ModLog.Warn(
                    $"恢复联机队友随从手选降级：玩家 {item.PlayerId}（{item.CompanionGroupId}）手选随从 {item.OptionId} 已不可用，仅该条目回退跟随主人。");
                continue;
            }

            manualCompanions[(item.PlayerId, item.CompanionGroupId)] = item.OptionId;
        }
    }

    private static void ClearActiveTablesLocked()
    {
        SessionPlayerCharacters.Clear();
        BaselineSelections.Clear();
        TeammateBodySnapshots.Clear();
        ManualSelections.Clear();
        ManualCompanionSelections.Clear();
        _hasActiveRunAppearanceState = false;
    }

    private static void ClearSuspendedTablesLocked()
    {
        SuspendedBaselineSelections.Clear();
        SuspendedTeammateBodySnapshots.Clear();
        SuspendedManualSelections.Clear();
        SuspendedManualCompanionSelections.Clear();
        _suspendedRunIdentity = null;
        _suspendedLocalPlayerId = null;
    }

    internal static void OnRunEndedOrAbandoned(RunManager? manager)
    {
        var service = manager?.NetService;
        if (service?.Type.IsMultiplayer() != true)
        {
            return;
        }

        var endingSeat = service.NetId;
        var endingIdentity = TryBuildRunIdentity(manager, state: null, localPlayerId: endingSeat);
        bool matchesActive;
        string? effectiveIdentity;
        string? knownPath = null;
        lock (Sync)
        {
            matchesActive = (_inRun || _hasActiveRunAppearanceState || !string.IsNullOrWhiteSpace(_activeRunIdentity)) &&
                            (!_activeLocalPlayerId.HasValue || _activeLocalPlayerId.Value == endingSeat) &&
                            (string.IsNullOrWhiteSpace(endingIdentity) ||
                             string.IsNullOrWhiteSpace(_activeRunIdentity) ||
                             string.Equals(_activeRunIdentity, endingIdentity, StringComparison.Ordinal));
            effectiveIdentity = !string.IsNullOrWhiteSpace(endingIdentity)
                ? endingIdentity
                : (matchesActive ? _activeRunIdentity : null);
            if (matchesActive)
            {
                _activeRunEnded = true;
                knownPath = _activeRecordPath;
            }

            if (_pendingSavedRun != null &&
                _pendingSavedRun.Service.NetId == endingSeat &&
                (string.IsNullOrWhiteSpace(effectiveIdentity) ||
                 string.Equals(_pendingSavedRun.RunIdentity, effectiveIdentity, StringComparison.Ordinal)))
            {
                _pendingSavedRun = null;
            }

            if (_suspendedLocalPlayerId == endingSeat &&
                !string.IsNullOrWhiteSpace(effectiveIdentity) &&
                string.Equals(_suspendedRunIdentity, effectiveIdentity, StringComparison.Ordinal))
            {
                ClearSuspendedTablesLocked();
            }
        }

        if (!string.IsNullOrWhiteSpace(effectiveIdentity))
        {
            DeleteMatchingSeatAppearanceRecord(endingSeat, knownPath, effectiveIdentity, "RunEndedOrAbandoned");
        }
        else if (matchesActive)
        {
            DeleteSeatAppearanceRecord(endingSeat, knownPath, "RunEndedOrAbandoned");
        }
    }

    // Captured before the game deletes the saved multiplayer run; appearance records are only
    // cleared after the game returns and the same saved run is confirmed gone (a failed delete
    // keeps the save resumable, so its teammate appearance must survive too).
    internal static SerializableRun? CaptureSavedMultiplayerRunForDeletion(SaveManager? saveManager) =>
        TryReadSavedMultiplayerRun(saveManager);

    internal static void OnSavedMultiplayerRunDeleted(SaveManager? saveManager, SerializableRun? deletedRun)
    {
        if (deletedRun == null)
        {
            return;
        }

        if (TryReadSavedMultiplayerRun(saveManager) is { } stillSaved &&
            stillSaved.StartTime == deletedRun.StartTime &&
            string.Equals(stillSaved.SerializableRng?.Seed, deletedRun.SerializableRng?.Seed, StringComparison.Ordinal))
        {
            ModLog.Warn("联机存档删除后仍可读取，保留该局的队友外观记录。");
            return;
        }

        ClearAppearanceForDeletedSavedRun(deletedRun);
    }

    private static void ClearAppearanceForDeletedSavedRun(SerializableRun? savedRun)
    {
        var seed = savedRun?.SerializableRng?.Seed;
        if (savedRun == null || savedRun.Players is not { Count: > 0 } || string.IsNullOrWhiteSpace(seed))
        {
            return;
        }

        var startTime = savedRun.StartTime;
        var playerIds = savedRun.Players.Select(p => p.NetId).ToArray();
        var seatsToDelete = new HashSet<ulong>();

        if (RunManager.Instance?.NetService is { } liveService &&
            liveService.Type.IsMultiplayer() &&
            playerIds.Contains(liveService.NetId))
        {
            seatsToDelete.Add(liveService.NetId);
        }

        if (seatsToDelete.Count == 0 &&
            TryResolvePlatformLocalPlayerId(savedRun.PlatformType) is { } platformPlayerId &&
            playerIds.Contains(platformPlayerId))
        {
            seatsToDelete.Add(platformPlayerId);
        }

        if (seatsToDelete.Count == 0 &&
            LocalPlayerIdResolverForTests == null &&
            TryResolvePlatformLocalPlayerId(PlatformUtil.PrimaryPlatform) is { } primaryPlayerId &&
            playerIds.Contains(primaryPlayerId))
        {
            seatsToDelete.Add(primaryPlayerId);
        }

        lock (Sync)
        {
            if (_suspendedLocalPlayerId is { } suspendedSeat && playerIds.Contains(suspendedSeat))
            {
                var suspendedCandidateIdentity = TryBuildRunIdentity(startTime, seed, suspendedSeat, playerIds);
                if (!string.IsNullOrWhiteSpace(suspendedCandidateIdentity) &&
                    string.Equals(_suspendedRunIdentity, suspendedCandidateIdentity, StringComparison.Ordinal))
                {
                    seatsToDelete.Add(suspendedSeat);
                }
            }
        }

        foreach (var seat in seatsToDelete)
        {
            var identity = TryBuildRunIdentity(startTime, seed, seat, playerIds);
            if (string.IsNullOrWhiteSpace(identity))
            {
                continue;
            }

            string? knownPath = null;
            lock (Sync)
            {
                if (_suspendedLocalPlayerId == seat &&
                    string.Equals(_suspendedRunIdentity, identity, StringComparison.Ordinal))
                {
                    ClearSuspendedTablesLocked();
                }

                if (_pendingSavedRun != null &&
                    _pendingSavedRun.Service.NetId == seat &&
                    string.Equals(_pendingSavedRun.RunIdentity, identity, StringComparison.Ordinal))
                {
                    _pendingSavedRun = null;
                }

                if (_inRun &&
                    _activeLocalPlayerId == seat &&
                    string.Equals(_activeRunIdentity, identity, StringComparison.Ordinal))
                {
                    _activeRunEnded = true;
                    knownPath = _activeRecordPath;
                }
            }

            DeleteMatchingSeatAppearanceRecord(seat, knownPath, identity, "DeleteCurrentMultiplayerRun");
        }
    }

    private static SerializableRun? TryReadSavedMultiplayerRun(SaveManager? saveManager)
    {
        if (SavedMultiplayerRunReaderForTests is { } reader)
        {
            return reader(saveManager);
        }

        try
        {
            var runSaveManager = saveManager != null
                ? SaveManagerRunSaveManagerField?.GetValue(saveManager) as RunSaveManager
                : null;
            if (runSaveManager == null || LoadMultiplayerRunSaveMethod == null)
            {
                return null;
            }

            var result = LoadMultiplayerRunSaveMethod.Invoke(runSaveManager, null);
            if (result == null)
            {
                return null;
            }

            var resultType = result.GetType();
            if (AccessTools.Property(resultType, "Success")?.GetValue(result) is not true)
            {
                return null;
            }

            return AccessTools.Property(resultType, "SaveData")?.GetValue(result) as SerializableRun;
        }
        catch (Exception exception)
        {
            ModLog.Warn("读取待删除的联机存档身份失败，不阻止游戏删档：" + exception.GetBaseException().Message);
            return null;
        }
    }

    private static ulong? TryResolvePlatformLocalPlayerId(PlatformType platformType)
    {
        if (LocalPlayerIdResolverForTests is { } resolver)
        {
            return resolver(platformType);
        }

        try
        {
            return PlatformUtil.GetLocalPlayerId(platformType);
        }
        catch
        {
            return null;
        }
    }

    internal static void OnRunCleanUp(RunManager? manager)
    {
        ClearPendingSavedRun("RunCleanUp");
        if (manager?.NetService is { } mgrService &&
            !mgrService.Type.IsMultiplayer() &&
            !_inRun &&
            !_hasActiveRunAppearanceState)
        {
            return;
        }

        if (_netService?.Type.IsMultiplayer() != true && !_inRun && !_hasLobbySession &&
            _activeRunIdentity == null && !_hasActiveRunAppearanceState)
        {
            return;
        }

        var runEnded = _activeRunEnded || (manager != null && IsRunEndedOrAbandoned(manager));
        var identity = _activeRunIdentity ?? TryBuildRunIdentity(manager, null);
        var preserveIdentity = !runEnded && !string.IsNullOrWhiteSpace(identity)
            ? identity
            : null;
        if (preserveIdentity != null)
        {
            // Ensure any in-combat manual changes made after the last SaveRun are flushed to disk too.
            PersistActiveRunAppearanceState(reason: "SaveAndQuitCleanUp");
        }
        else if (runEnded)
        {
            var endingSeat = _activeLocalPlayerId ?? _netService?.NetId;
            if (!string.IsNullOrWhiteSpace(identity))
            {
                DeleteMatchingSeatAppearanceRecord(endingSeat, _activeRecordPath, identity, "RunCleanUpEnded");
            }
            else if (_activeLocalPlayerId.HasValue)
            {
                DeleteSeatAppearanceRecord(_activeLocalPlayerId, _activeRecordPath, "RunCleanUpEnded");
            }
        }

        DetachFromRun(
            clearManualSelections: true,
            refreshRuntimeProviders: true,
            preserveSuspendedIdentity: preserveIdentity);
    }

    internal static void AttachToRun()
    {
        var service = RunManager.Instance.NetService;
        _lobby = null;
        _needsLobbyRoundReset = false;
        if (service?.Type.IsMultiplayer() != true)
        {
            return;
        }

        LegacySkinSyncCompat.EnsureRegistered(service);
        _netService = service;
        _inRun = true;
        _activeRunEnded = false;
        var identity = _activeRunIdentity ?? TryBuildRunIdentity(RunManager.Instance, null, service.NetId);
        _activeRunIdentity = identity;
        _activeLocalPlayerId ??= service.NetId;
        _activeRecordPath ??= MultiplayerRunAppearanceStore.TryResolveRecordPath(service.NetId);

        // NRun._Ready only supplements connection & UI icon queues; run start/resume binds snapshots once.
        var sessionPlayers = GetSessionPlayers();
        lock (Sync)
        {
            foreach (var (playerId, _) in sessionPlayers)
            {
                PendingIconRefreshes.Add(playerId);
            }

            if (ManualSelections.Count > 0 || TeammateBodySnapshots.Count > 0 || ManualCompanionSelections.Count > 0)
            {
                _runtimeProvidersDirty = true;
            }
        }
    }

    internal static void AttachToLobby(StartRunLobby lobby)
    {
        var service = lobby.NetService;
        if (service?.Type.IsMultiplayer() != true)
        {
            return;
        }

        var changedLobby = !ReferenceEquals(_lobby, lobby);
        var resetRound = _needsLobbyRoundReset || changedLobby;
        if (resetRound)
        {
            ResetRoundStateForLobby(service.NetId);
        }
        _needsLobbyRoundReset = false;

        LegacySkinSyncCompat.EnsureRegistered(service);
        _netService = service;
        _lobby = lobby;
        _hasLobbySession = true;
        _inRun = false;
    }

    private static void ResetRoundStateForLobby(ulong localPlayerId)
    {
        bool hadActiveState;
        string? knownPath;
        lock (Sync)
        {
            hadActiveState = ManualSelections.Count > 0 ||
                             TeammateBodySnapshots.Count > 0 ||
                             ManualCompanionSelections.Count > 0;
            knownPath = _activeRecordPath;
            ClearActiveTablesLocked();
            ClearSuspendedTablesLocked();
            _activeRunIdentity = null;
            _activeLocalPlayerId = null;
            _activeRecordPath = null;
            _activeRunEnded = false;
            _pendingSavedRun = null;
            LocalFallbackTransforms.Clear();
            PendingRefreshes.Clear();
            PendingRefreshParts.Clear();
            PendingIconRefreshes.Clear();
            SelectionVersions.Clear();
            _runAppearanceEpoch++;
            _lastReadinessEnsuredKey = null;
            _pendingFirstModelDiagnostic = null;
            _runtimeProvidersDirty = false;
            _appearanceRetryCooldown = 0;
        }
        CharacterAppearanceRuntime.ClearAllPendingCombatRetryCreatures();
        DeleteSeatAppearanceRecord(localPlayerId, knownPath, "NewStartRunLobby");

        if (hadActiveState)
        {
            try
            {
                SkinService.RefreshSessionRuntimeProviders();
            }
            catch (Exception exception)
            {
                ModLog.Warn("清理上一局联机外观运行时失败：" + exception.GetBaseException().Message);
            }
        }

        ModLog.Info(
            $"已进入新的联机选角大厅：pid={System.Environment.ProcessId} localNetId={localPlayerId} " +
            "event=NewStartRunLobby reason=EnteredNewCharacterSelectLobby（已清理活动/挂起表与本席位落盘记录）。");
    }

    internal static void DetachFromRun(
        bool clearManualSelections = false,
        bool refreshRuntimeProviders = false,
        string? preserveSuspendedIdentity = null)
    {
        var service = _netService;
        if (service != null && !clearManualSelections)
        {
            _needsLobbyRoundReset = true;
        }
        else if (clearManualSelections)
        {
            _needsLobbyRoundReset = false;
        }

        _netService = null;
        _lobby = null;
        _inRun = false;
        bool hadActiveState;
        lock (Sync)
        {
            hadActiveState = ManualSelections.Count > 0 ||
                             TeammateBodySnapshots.Count > 0 ||
                             ManualCompanionSelections.Count > 0;
            _pendingSavedRun = null;
            if (!string.IsNullOrWhiteSpace(preserveSuspendedIdentity))
            {
                ClearSuspendedTablesLocked();
                var hasStateToPreserve = _hasActiveRunAppearanceState ||
                                         BaselineSelections.Count > 0 ||
                                         TeammateBodySnapshots.Count > 0 ||
                                         ManualSelections.Count > 0 ||
                                         ManualCompanionSelections.Count > 0;
                if (hasStateToPreserve)
                {
                    foreach (var entry in BaselineSelections)
                    {
                        SuspendedBaselineSelections[entry.Key] = entry.Value;
                    }

                    foreach (var entry in TeammateBodySnapshots)
                    {
                        SuspendedTeammateBodySnapshots[entry.Key] = entry.Value;
                    }

                    foreach (var entry in ManualSelections)
                    {
                        SuspendedManualSelections[entry.Key] = entry.Value;
                    }

                    foreach (var entry in ManualCompanionSelections)
                    {
                        SuspendedManualCompanionSelections[entry.Key] = entry.Value;
                    }

                    _suspendedRunIdentity = preserveSuspendedIdentity;
                    _suspendedLocalPlayerId = _activeLocalPlayerId ?? service?.NetId;
                }

                ClearActiveTablesLocked();
                _hasLobbySession = false;
                _activeRunIdentity = null;
                _activeLocalPlayerId = null;
                _activeRecordPath = null;
                _activeRunEnded = false;
            }
            else if (clearManualSelections)
            {
                ClearActiveTablesLocked();
                ClearSuspendedTablesLocked();
                _hasLobbySession = false;
                _activeRunIdentity = null;
                _activeLocalPlayerId = null;
                _activeRecordPath = null;
                _activeRunEnded = false;
            }
            LocalFallbackTransforms.Clear();
            PendingRefreshes.Clear();
            PendingRefreshParts.Clear();
            PendingIconRefreshes.Clear();
            SelectionVersions.Clear();
            _runAppearanceEpoch++;
            _lastReadinessEnsuredKey = null;
            _pendingFirstModelDiagnostic = null;
            _runtimeProvidersDirty = false;
            _appearanceRetryCooldown = 0;
        }
        CharacterAppearanceRuntime.ClearAllPendingCombatRetryCreatures();

        if (hadActiveState && clearManualSelections && refreshRuntimeProviders)
        {
            try
            {
                SkinService.RefreshSessionRuntimeProviders();
            }
            catch (Exception exception)
            {
                ModLog.Warn("清理联机外观运行时失败：" + exception.GetBaseException().Message);
            }
        }
    }

    internal static void ResetConnectionState(bool refreshRuntimeProviders = false)
    {
        ClearPendingSavedRun("ResetConnectionState");
        DetachFromRun(
            clearManualSelections: false,
            refreshRuntimeProviders: refreshRuntimeProviders);
    }

    /// <summary>
    /// Ends the actual multiplayer run (abandon, finish, or explicit full reset) and clears
    /// active/suspended run tables plus this seat's persisted record.
    /// </summary>
    internal static void EndMultiplayerRunSession()
    {
        if (_netService?.Type.IsMultiplayer() != true && !_inRun && !_hasLobbySession &&
            _activeRunIdentity == null && _suspendedRunIdentity == null && !_hasActiveRunAppearanceState)
        {
            return;
        }

        var seatId = _activeLocalPlayerId ?? _suspendedLocalPlayerId ?? _netService?.NetId;
        var knownPath = _activeRecordPath;
        DetachFromRun(
            clearManualSelections: true,
            refreshRuntimeProviders: true,
            preserveSuspendedIdentity: null);
        DeleteSeatAppearanceRecord(seatId, knownPath, "EndMultiplayerRunSession");
    }

    internal static void Tick(double delta)
    {
        SkinService.TryRunDeferredRuntimePressureCleanup();
        // A skin pack's own variant hotkey changes the pack's setting directly, so the dropdown has
        // to be told. This runs in single-player too, hence before the multiplayer check.
        VariantHotkeyBridge.Tick(delta);

        // The pack's own appearance hotkey has to be driven from here when the pack cannot receive
        // it (or its assembly lost the identity race to the other Joan pack).
        VariantHotkeyPoller.Tick(delta);
        // Save reload rebuilds the shop room after the selection was stored; keep it in sync.
        MerchantRuntimeAppearance.TickRefreshAfterLoad();

        // A selection made from the Appearance screen can be queued while the game is busy; drive
        // the queue from this always-running tick so "apply on self" cannot silently never happen.
        CharacterAppearanceRuntime.ProcessPendingSelection();
        // A monster skin may raise its draw order after the last intent update; re-check on a timer
        // so the intent never ends up behind the model.
        STS2SkinChanger.Ui.CreatureIntentDepth.Tick();

        if (!ShouldApplyRemoteAppearance())
        {
            return;
        }

        var service = _netService;
        if (service == null || !service.IsConnected)
        {
            return;
        }

        _appearanceRetryCooldown = Math.Max(0, _appearanceRetryCooldown - delta);

        ulong[] pending;
        ulong[] pendingIcons;
        bool refreshProviders;
        Dictionary<ulong, long> versionSnapshot;
        Dictionary<ulong, PendingPlayerRefreshParts> partsSnapshot;
        lock (Sync)
        {
            if (!_runtimeProvidersDirty && PendingRefreshes.Count == 0 && PendingIconRefreshes.Count == 0)
            {
                return;
            }

            pending = PendingRefreshes.ToArray();
            pendingIcons = PendingIconRefreshes.ToArray();
            refreshProviders = _runtimeProvidersDirty;
            versionSnapshot = new(SelectionVersions);
            partsSnapshot = new(PendingRefreshParts);
        }

        if (_appearanceRetryCooldown > 0 ||
            (!refreshProviders && pending.Length == 0 && pendingIcons.Length == 0))
        {
            return;
        }

        var canApply = CharacterAppearanceRuntime.CanApplySelectionImmediately();
        if (refreshProviders)
        {
            if (!canApply) return;
            // Clear before mounting: a reentrant new selection is allowed to dirty it again.
            lock (Sync) _runtimeProvidersDirty = false;
            try
            {
                SkinService.RefreshSessionRuntimeProviders();
            }
            catch (Exception exception)
            {
                lock (Sync) _runtimeProvidersDirty = true;
                _appearanceRetryCooldown = 1;
                ModLog.Warn("刷新联机皮肤运行时失败，保留请求稍后重试：" + exception.GetBaseException().Message);
                return;
            }
            lock (Sync) if (_runtimeProvidersDirty) return;
        }

        // Completion belongs to each target independently. A model rebuild must never discard an
        // avatar that has not entered the tree yet, and a newer selection must stay queued.
        _appearanceRetryCooldown = 1;
        foreach (var playerId in pendingIcons)
        {
            try
            {
                if (ContextualSkinControls.RefreshMultiplayerPlayerIcons(playerId))
                {
                    lock (Sync)
                    {
                        if (IsCurrentSelectionVersionLocked(playerId, versionSnapshot))
                        {
                            PendingIconRefreshes.Remove(playerId);
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                ModLog.Warn($"刷新联机玩家 {playerId} 的头像失败，保留重试：" + exception.GetBaseException().Message);
            }
        }

        if (!canApply) return;
        foreach (var playerId in pending)
        {
            var parts = partsSnapshot.GetValueOrDefault(playerId, PendingPlayerRefreshParts.All);
            Func<ulong, PlayerRoomRefreshStatus> refresher = parts == PendingPlayerRefreshParts.Hand
                ? RefreshTreasureHandOnlyWithStatus
                : CharacterAppearanceRuntime.RefreshPlayerAppearanceWithStatus;
            TryDrainPendingRefreshTarget(
                playerId,
                versionSnapshot,
                refresher);
        }
    }

    private static PlayerRoomRefreshStatus RefreshTreasureHandOnlyWithStatus(ulong playerId) =>
        MultiplayerTreasureHandAppearance.RefreshPlayer(playerId)
            ? PlayerRoomRefreshStatus.Succeeded
            : PlayerRoomRefreshStatus.NotApplicable;

    internal static bool TryFlushNonCombatTeammateRefreshNow(ulong playerNetId)
    {
        bool refreshProviders;
        Dictionary<ulong, long> versionSnapshot;
        lock (Sync)
        {
            refreshProviders = _runtimeProvidersDirty;
            versionSnapshot = new(SelectionVersions);
        }

        var canApply = CharacterAppearanceRuntime.CanApplySelectionImmediately();
        if (refreshProviders)
        {
            if (!canApply)
            {
                return false;
            }

            lock (Sync) _runtimeProvidersDirty = false;
            try
            {
                SkinService.RefreshSessionRuntimeProviders();
            }
            catch (Exception exception)
            {
                lock (Sync) _runtimeProvidersDirty = true;
                _appearanceRetryCooldown = 1;
                ModLog.Warn("刷新联机皮肤运行时失败，保留请求稍后重试：" + exception.GetBaseException().Message);
                return false;
            }

            lock (Sync)
            {
                if (_runtimeProvidersDirty)
                {
                    return false;
                }
            }
        }

        try
        {
            if (ContextualSkinControls.RefreshMultiplayerPlayerIcons(playerNetId))
            {
                lock (Sync)
                {
                    if (IsCurrentSelectionVersionLocked(playerNetId, versionSnapshot))
                    {
                        PendingIconRefreshes.Remove(playerNetId);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn($"刷新联机玩家 {playerNetId} 的头像失败，保留重试：" + exception.GetBaseException().Message);
        }

        if (!canApply)
        {
            return false;
        }

        return TryDrainPendingRefreshTarget(
            playerNetId,
            versionSnapshot,
            CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus);
    }

    internal static bool TryDrainPendingRefreshTarget(
        ulong playerId,
        IReadOnlyDictionary<ulong, long> versionSnapshot,
        Func<ulong, PlayerRoomRefreshStatus> refresher)
    {
        try
        {
            var status = refresher(playerId);
            if (status != PlayerRoomRefreshStatus.FailedOrPending)
            {
                var cleared = false;
                lock (Sync)
                {
                    if (IsCurrentSelectionVersionLocked(playerId, versionSnapshot))
                    {
                        PendingRefreshes.Remove(playerId);
                        PendingRefreshParts.Remove(playerId);
                        cleared = true;
                        if (status == PlayerRoomRefreshStatus.Succeeded)
                        {
                            ModLog.Info($"联机玩家 {playerId} 的场景外观刷新完成。");
                        }
                    }
                }

                if (cleared)
                {
                    CharacterAppearanceRuntime.ClearPendingCombatRetryCreatures(playerId);
                    return true;
                }
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn(
                $"刷新联机玩家 {playerId} 的外观失败，保留重试：" +
                exception.GetBaseException().Message);
        }

        return false;
    }

    internal static void OnLocalCharacterSelectionChanged(string groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return;
        }

        OnLocalSelectionsChanged(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { groupId },
            combatOutcome: null);
    }

    internal static void OnLocalSelectionsChanged(
        IReadOnlySet<string> affectedGroups,
        CombatRefreshOutcome? combatOutcome = null)
    {
        if (affectedGroups.Count == 0 || !ShouldApplyRemoteAppearance())
        {
            return;
        }

        var targets = ResolvePlayersAffectedByLocalGroups(affectedGroups);
        if (targets.Count == 0)
        {
            return;
        }

        var canApply = _inRun && CharacterAppearanceRuntime.CanApplySelectionImmediately();
        var inCombatRoom = _inRun && NCombatRoom.Instance != null;
        ApplyLocalSelectionRefreshTargets(
            targets,
            combatOutcome,
            inRun: _inRun,
            inCombatRoom: inCombatRoom,
            canApply: canApply,
            refreshIcon: ContextualSkinControls.RefreshMultiplayerPlayerIcons,
            refreshHand: MultiplayerTreasureHandAppearance.RefreshPlayer,
            refreshNonCombat: CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus,
            refreshCombat: CharacterAppearanceRuntime.RefreshPlayerAppearanceWithStatus);
    }

    internal static void ApplyLocalSelectionRefreshTargets(
        IReadOnlyList<(ulong PlayerId, bool IsTeammate)> targets,
        CombatRefreshOutcome? combatOutcome,
        bool inRun,
        bool inCombatRoom,
        bool canApply,
        Func<ulong, bool> refreshIcon,
        Func<ulong, bool> refreshHand,
        Func<ulong, PlayerRoomRefreshStatus> refreshNonCombat,
        Func<ulong, PlayerRoomRefreshStatus> refreshCombat)
    {
        var localId = _netService?.NetId;
        foreach (var (playerId, isTeammate) in targets)
        {
            var version = BumpSelectionVersion(playerId);
            var iconRefreshed = false;
            try
            {
                iconRefreshed = refreshIcon(playerId);
            }
            catch (Exception exception)
            {
                ModLog.Warn($"刷新联机玩家 {playerId} 的头像失败，保留重试：" + exception.GetBaseException().Message);
            }

            if (!iconRefreshed)
            {
                EnqueuePendingIconRefreshIfCurrentVersion(playerId, version);
            }
            else
            {
                ClearPendingIconRefreshIfCurrentVersion(playerId, version);
            }

            if (!inRun)
            {
                ClearPendingRefreshIfCurrentVersion(playerId, version);
                continue;
            }

            var handFailed = false;
            try
            {
                refreshHand(playerId);
            }
            catch (Exception exception)
            {
                handFailed = true;
                ModLog.Warn($"刷新联机玩家 {playerId} 宝箱手部失败，保留重试：{exception.GetBaseException().Message}");
            }

            var combatSucceeded = combatOutcome?.SucceededPlayers.Contains(playerId) == true;
            var combatFailed = combatOutcome?.FailedPlayers.Contains(playerId) == true;
            if (!combatFailed)
            {
                CharacterAppearanceRuntime.ClearPendingCombatRetryCreatures(playerId);
            }

            if (!isTeammate && playerId == localId)
            {
                var localParts = PendingPlayerRefreshParts.None;
                if (handFailed)
                {
                    localParts |= PendingPlayerRefreshParts.Hand;
                }
                if (combatFailed)
                {
                    localParts |= PendingPlayerRefreshParts.Visual;
                }

                if (localParts != PendingPlayerRefreshParts.None)
                {
                    EnqueuePendingRefreshIfCurrentVersion(playerId, version, localParts);
                }
                else
                {
                    ClearPendingRefreshIfCurrentVersion(playerId, version);
                }
                continue;
            }

            var pendingParts = PendingPlayerRefreshParts.None;
            if (handFailed)
            {
                pendingParts |= PendingPlayerRefreshParts.Hand;
            }
            if (combatFailed)
            {
                pendingParts |= PendingPlayerRefreshParts.Visual;
            }

            if (!combatSucceeded && !combatFailed)
            {
                var nonCombatStatus = PlayerRoomRefreshStatus.NotApplicable;
                try
                {
                    nonCombatStatus = refreshNonCombat(playerId);
                }
                catch (Exception exception)
                {
                    nonCombatStatus = PlayerRoomRefreshStatus.FailedOrPending;
                    ModLog.Warn($"刷新联机玩家 {playerId} 非战斗房间外观失败，保留重试：{exception.GetBaseException().Message}");
                }

                if (nonCombatStatus == PlayerRoomRefreshStatus.FailedOrPending)
                {
                    pendingParts |= PendingPlayerRefreshParts.Visual;
                }
                else if (nonCombatStatus == PlayerRoomRefreshStatus.NotApplicable && inCombatRoom)
                {
                    var combatStatus = PlayerRoomRefreshStatus.FailedOrPending;
                    if (canApply)
                    {
                        try
                        {
                            combatStatus = refreshCombat(playerId);
                        }
                        catch (Exception exception)
                        {
                            ModLog.Warn($"刷新联机玩家 {playerId} 战斗外观失败，保留重试：{exception.GetBaseException().Message}");
                        }
                    }

                    if (combatStatus == PlayerRoomRefreshStatus.FailedOrPending)
                    {
                        pendingParts |= PendingPlayerRefreshParts.Visual;
                    }
                }
            }

            if (pendingParts != PendingPlayerRefreshParts.None)
            {
                EnqueuePendingRefreshIfCurrentVersion(playerId, version, pendingParts);
            }
            else
            {
                ClearPendingRefreshIfCurrentVersion(playerId, version);
            }
        }
    }

    private static void EnqueuePendingIconRefreshIfCurrentVersion(ulong playerId, long version)
    {
        lock (Sync)
        {
            if (SelectionVersions.GetValueOrDefault(playerId) == version)
            {
                PendingIconRefreshes.Add(playerId);
                _appearanceRetryCooldown = 0;
            }
        }
    }

    private static void ClearPendingIconRefreshIfCurrentVersion(ulong playerId, long version)
    {
        lock (Sync)
        {
            if (SelectionVersions.GetValueOrDefault(playerId) == version)
            {
                PendingIconRefreshes.Remove(playerId);
            }
        }
    }

    private static void EnqueuePendingRefreshIfCurrentVersion(
        ulong playerId,
        long version,
        PendingPlayerRefreshParts parts)
    {
        lock (Sync)
        {
            if (SelectionVersions.GetValueOrDefault(playerId) == version)
            {
                PendingRefreshes.Add(playerId);
                PendingRefreshParts[playerId] = parts;
                _appearanceRetryCooldown = 0;
            }
        }
    }

    private static void ClearPendingRefreshIfCurrentVersion(ulong playerId, long version)
    {
        var cleared = false;
        lock (Sync)
        {
            if (SelectionVersions.GetValueOrDefault(playerId) == version)
            {
                PendingRefreshes.Remove(playerId);
                PendingRefreshParts.Remove(playerId);
                cleared = true;
            }
        }

        if (cleared)
        {
            CharacterAppearanceRuntime.ClearPendingCombatRetryCreatures(playerId);
        }
    }

    internal static void OnLobbyCharacterChanged(StartRunLobby lobby, ulong playerId)
    {
        if (!ReferenceEquals(_lobby, lobby) || _netService?.Type.IsMultiplayer() != true)
        {
            return;
        }

        lock (Sync)
        {
            BumpSelectionVersionLocked(playerId);
            PendingIconRefreshes.Add(playerId);
            _appearanceRetryCooldown = 0;
        }
    }

    private static List<(ulong PlayerId, bool IsTeammate)> ResolvePlayersAffectedByLocalGroups(
        IReadOnlySet<string> affectedGroups)
    {
        var catalog = SkinService.Catalog;
        var companionOwnerGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog != null)
        {
            foreach (var groupId in affectedGroups)
            {
                if (catalog.CompanionOwnerGroup(groupId) is { } ownerGroupId)
                {
                    companionOwnerGroups.Add(ownerGroupId);
                }
            }
        }
        else if (affectedGroups.Contains("osty"))
        {
            companionOwnerGroups.Add("necrobinder");
        }

        var localId = _netService?.NetId;
        var results = new List<(ulong PlayerId, bool IsTeammate)>();
        var seen = new HashSet<ulong>();
        foreach (var (playerId, character) in GetSessionPlayers())
        {
            if (!seen.Add(playerId))
            {
                continue;
            }

            var isTeammate = localId.HasValue && playerId != localId.Value;
            // In an active run, teammates are strictly isolated from live local config changes
            // (both body and companion switches only refresh the local player).
            if (_inRun && isTeammate)
            {
                continue;
            }

            var group = ContextualSkinControls.FindGroup(
                character.Id.Entry,
                character.GetType().Name);
            if (group == null)
            {
                continue;
            }

            var bodyAffected = affectedGroups.Contains(group.Id) &&
                               (!isTeammate || !HasManualSelection(playerId, character.Id.Entry));
            var companionAffected = !isTeammate && companionOwnerGroups.Contains(group.Id);
            if (bodyAffected || companionAffected)
            {
                results.Add((playerId, isTeammate));
            }
        }

        return results;
    }

    private static List<(ulong PlayerId, CharacterModel Character)> GetSessionPlayers()
    {
        var result = new List<(ulong PlayerId, CharacterModel Character)>();
        var seen = new HashSet<ulong>();

        if (_lobby != null)
        {
            foreach (var entry in EnumerateLobbyPlayers(_lobby))
            {
                if (seen.Add(entry.PlayerId))
                {
                    result.Add(entry);
                }
            }
        }

        foreach (var entry in CharacterAppearanceRuntime.GetRunPlayers())
        {
            if (seen.Add(entry.PlayerId))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    internal static bool TryGetPlayerCharacter(ulong playerNetId, out CharacterModel character)
    {
        if (TryGetLobbyCharacter(playerNetId, out character))
        {
            return true;
        }

        lock (Sync)
        {
            if (SessionPlayerCharacters.TryGetValue(playerNetId, out character!))
            {
                return true;
            }
        }

        if (CharacterAppearanceRuntime.TryGetPlayerCharacter(playerNetId, out character))
        {
            return true;
        }

        foreach (var (id, candidate) in CharacterAppearanceRuntime.GetRunPlayers())
        {
            if (id == playerNetId && candidate != null)
            {
                character = candidate;
                return true;
            }
        }

        character = null!;
        return false;
    }

    private static bool TryGetLobbyCharacter(ulong playerNetId, out CharacterModel character)
    {
        character = null!;
        var lobby = _lobby;
        if (lobby == null)
        {
            return false;
        }

        foreach (var (id, candidateCharacter) in EnumerateLobbyPlayers(lobby))
        {
            if (id == playerNetId)
            {
                character = candidateCharacter;
                return true;
            }
        }

        return false;
    }

    private static List<(ulong PlayerId, CharacterModel Character)> EnumerateLobbyPlayers(StartRunLobby lobby)
    {
        var result = new List<(ulong PlayerId, CharacterModel Character)>();
        try
        {
            // 0.107.1 exposes List<LobbyPlayer>, while 0.111.0 exposes
            // List<StartRunLobbyPlayer>. Reflection keeps the same AnyCPU DLL compatible with
            // both return signatures.
            if (AccessTools.Property(typeof(StartRunLobby), "Players")?.GetValue(lobby)
                    is not System.Collections.IEnumerable players)
            {
                return result;
            }

            foreach (var candidate in players)
            {
                if (candidate == null)
                {
                    continue;
                }

                var candidateType = candidate.GetType();
                if (AccessTools.Field(candidateType, "id")?.GetValue(candidate) is ulong id &&
                    AccessTools.Field(candidateType, "character")?.GetValue(candidate)
                        is CharacterModel candidateCharacter)
                {
                    result.Add((id, candidateCharacter));
                }
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn("读取联机选角玩家失败：" + exception.GetBaseException().Message);
        }

        return result;
    }

    private static long BumpSelectionVersion(ulong playerId)
    {
        lock (Sync)
        {
            return BumpSelectionVersionLocked(playerId);
        }
    }

    private static long BumpSelectionVersionLocked(ulong playerId)
    {
        var next = ++_selectionVersionSequence;
        SelectionVersions[playerId] = next;
        return next;
    }

    private static bool IsCurrentSelectionVersionLocked(ulong playerId, IReadOnlyDictionary<ulong, long> snapshot) =>
        SelectionVersions.GetValueOrDefault(playerId) == snapshot.GetValueOrDefault(playerId);

    private static (string CharacterId, string? ExplicitGroupId)[] ExtractLocalCharacterGroups(
        IEnumerable<Player> players,
        ulong? filterPlayerId)
    {
        return ExtractLocalCharacterGroups(
            players
                .Where(player => player?.Character != null)
                .Select(player => (player.NetId, player.Character)),
            filterPlayerId);
    }

    private static (string CharacterId, string? ExplicitGroupId)[] ExtractLocalCharacterGroups(
        IEnumerable<(ulong PlayerId, CharacterModel Character)> players,
        ulong? filterPlayerId)
    {
        var list = new List<(string CharacterId, string? ExplicitGroupId)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (playerId, character) in players)
        {
            if (character == null)
            {
                continue;
            }

            if (filterPlayerId.HasValue && playerId != filterPlayerId.Value)
            {
                continue;
            }

            var characterId = character.Id.Entry;
            if (!seen.Add(characterId))
            {
                continue;
            }

            var groupId = ContextualSkinControls.FindGroup(characterId, character.GetType().Name)?.Id;
            list.Add((characterId, groupId));
        }

        return list.ToArray();
    }

    private static string[] ExtractTeammateRequiredProviderIds(
        IReadOnlyList<(ulong PlayerId, CharacterModel Character)> players,
        ulong localPlayerId)
    {
        var providers = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var catalog = SkinService.Catalog;
        foreach (var (playerId, character) in players)
        {
            if (playerId == localPlayerId || character == null)
            {
                continue;
            }

            var groupId = ContextualSkinControls.FindGroup(character.Id.Entry, character.GetType().Name)?.Id ??
                          character.Id.Entry.ToLowerInvariant();
            var effectiveOption = ResolveRemoteVisualSelection(playerId, character.Id.Entry, groupId);
            if (string.IsNullOrWhiteSpace(effectiveOption) ||
                effectiveOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var providerId = SkinService.ResolveRuntimeProviderForSelection(groupId, effectiveOption);
            if (!string.IsNullOrWhiteSpace(providerId) && seen.Add(providerId))
            {
                providers.Add(providerId);
            }
            else if (catalog != null &&
                     catalog.TryGetVisualProviderId(groupId, effectiveOption, out var visualProvider) &&
                     !string.IsNullOrWhiteSpace(visualProvider) &&
                     seen.Add(visualProvider))
            {
                providers.Add(visualProvider);
            }
        }

        return providers.ToArray();
    }

    private static void EnsureRunCharacterResourcesReadyOnce(
        IReadOnlyList<(string CharacterId, string? ExplicitGroupId)> localCharacters,
        string? runIdentity,
        ulong? localNetId,
        string loadPath,
        IReadOnlyList<string>? teammateProviderIds = null)
    {
        if (localCharacters.Count == 0)
        {
            return;
        }

        var selectionSignature = string.Join(
            ";",
            localCharacters.Select(entry =>
            {
                var groupId = entry.ExplicitGroupId ?? entry.CharacterId.ToLowerInvariant();
                return $"{groupId}={SkinService.Config.GetSelection(groupId)}";
            }));
        long epoch;
        lock (Sync)
        {
            epoch = _runAppearanceEpoch;
            var key = $"{loadPath}|{runIdentity ?? "<none>"}|{localNetId?.ToString() ?? "-"}|{epoch}|{selectionSignature}";
            if (string.Equals(_lastReadinessEnsuredKey, key, StringComparison.Ordinal))
            {
                return;
            }

            _lastReadinessEnsuredKey = key;
        }

        try
        {
            SkinService.EnsureRunCharacterResourcesReady(
                localCharacters,
                runIdentity,
                localNetId,
                loadPath,
                teammateProviderIds);
        }
        catch (Exception exception)
        {
            ModLog.Warn($"读档/入局前同步检查本机角色资源失败（loadPath={loadPath}）：{exception.GetBaseException().Message}");
        }
    }

    private static void ArmFirstModelBuildDiagnostic(string? runIdentity, ulong? localNetId, string loadPath)
    {
        lock (Sync)
        {
            _pendingFirstModelDiagnostic = new PendingFirstModelDiagnostic(runIdentity, localNetId, loadPath);
        }
    }

    internal static void LogFirstModelBuildIfArmed(Creature? creature, NCreatureVisuals? visuals)
    {
        if (creature is not { IsPlayer: true, Player: { } ownerPlayer })
        {
            return;
        }

        PendingFirstModelDiagnostic? pending;
        lock (Sync)
        {
            pending = _pendingFirstModelDiagnostic;
            if (pending == null)
            {
                return;
            }

            if (pending.LocalNetId.HasValue && ownerPlayer.NetId != pending.LocalNetId.Value)
            {
                return;
            }

            _pendingFirstModelDiagnostic = null;
        }

        try
        {
            var characterId = ownerPlayer.Character?.Id.Entry ?? creature.ModelId.Entry;
            var groupId = ContextualSkinControls.FindGroup(
                characterId,
                ownerPlayer.Character?.GetType().Name)?.Id ?? characterId.ToLowerInvariant();
            var rawOption = SkinService.Config.GetSelection(groupId);
            var ownership = ResolveCreatureVisualOwnership(creature);
            var actualProvider = ContextualSkinControls.TryGetManagedCombatVisualProvenance(visuals, out var provenance)
                ? provenance.ProviderId
                : ownership.EffectiveBehaviorProviderId;
            var mountedSource = SkinService.DescribeMountedSceneSourceForGroup(characterId, groupId);
            var context = FormatCreatureDiagnosticContext(creature, visuals, actualProvider);
            var fallback = !ownership.EffectiveSelection.Equals(rawOption, StringComparison.OrdinalIgnoreCase);
            var fallbackReason = fallback ? "selection_mismatch_before_first_model" : "none";
            ModLog.Info(
                $"[首次模型构建] {context} runId={FormatRunIdentitySummary(pending.RunIdentity)} " +
                $"loadPath={pending.LoadPath} group={groupId} rawOption={rawOption} " +
                $"mountedSource={mountedSource} fallback={fallback} fallbackReason={fallbackReason}");
        }
        catch (Exception exception)
        {
            ModLog.Warn("记录首次模型构建诊断失败：" + exception.GetBaseException().Message);
        }
    }

    private sealed class SelectionScope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            var scopes = _selectionScopes;
            if (scopes is { Count: > 0 })
            {
                scopes.Pop();
            }
        }
    }

    private sealed class CombinedScope(IDisposable selectionScope, IDisposable resourceScope) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try { selectionScope.Dispose(); }
            finally { resourceScope.Dispose(); }
        }
    }
}

[HarmonyPatch(typeof(NCharacterSelectScreen), "AfterInitialized")]
internal static class MultiplayerSkinLobbyAttachPatch
{
    private static void Postfix(Control __instance) =>
        MultiplayerSkinSync.AttachToLobby(Ui.CharacterSelectScreenAccess.Lobby(__instance));
}

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen._Process))]
internal static class MultiplayerSkinLobbyTickPatch
{
    private static void Postfix(double delta) => MultiplayerSkinSync.Tick(delta);
}

[HarmonyPatch(typeof(StartRunLobby), "ChangeCharacter")]
internal static class MultiplayerLobbyCharacterChangedPatch
{
    // The game branches give the third argument different meanings. Refresh this player's lobby
    // avatar from this machine's local selection regardless of that argument.
    private static void Postfix(StartRunLobby __instance, ulong playerId)
    {
        try
        {
            MultiplayerSkinSync.OnLobbyCharacterChanged(__instance, playerId);
        }
        catch (Exception exception)
        {
            ModLog.Warn("大厅角色改变后的本机头像刷新失败：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch(typeof(NRun), nameof(NRun._Process))]
internal static class MultiplayerSkinRunTickPatch
{
    // NRun is the persistent process owner for the live combat/map scene. Keep this hook so
    // single-player maintenance and queued multiplayer local refreshes run consistently.
    private static void Postfix(double delta) => MultiplayerSkinSync.Tick(delta);
}

[HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.CleanUp))]
internal static class MultiplayerSkinLobbyCleanupPatch
{
    private static void Prefix(bool disconnectSession)
    {
        if (disconnectSession)
        {
            MultiplayerSkinSync.ResetConnectionState();
        }
    }
}

[HarmonyPatch(typeof(LoadRunLobby), nameof(LoadRunLobby.CleanUp))]
internal static class MultiplayerSkinLoadLobbyCleanupPatch
{
    // Exiting a LoadRunLobby or failing to reconnect must clear any stale pending saved-run handoff,
    // while intentionally preserving suspended/persisted appearance state untouched.
    private static void Prefix() => MultiplayerSkinSync.ClearPendingSavedRun("LoadRunLobbyCleanUp");
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewMultiplayer))]
internal static class MultiplayerSkinNewRunBindingPatch
{
    // Run after CharacterSkinBundleNewRunBindingPatch (Normal priority) so any local random
    // character skin has already resolved to a concrete option before teammate snapshots are taken.
    [HarmonyPriority(Priority.Low)]
    private static void Postfix(RunManager __instance, RunState state, object[] __args)
    {
        try
        {
            var lobby = __args.OfType<StartRunLobby>().FirstOrDefault();
            var service = lobby?.NetService ?? __instance.NetService;
            if (service?.Type.IsMultiplayer() != true)
            {
                return;
            }

            var startTime = AccessTools.Field(typeof(RunManager), "_startTime")?.GetValue(__instance) as long?;
            var identity = startTime.HasValue
                ? MultiplayerSkinSync.TryBuildRunIdentity(
                    startTime.Value,
                    state.Rng?.StringSeed,
                    service.NetId,
                    state.Players.Select(player => player.NetId))
                : null;
            var players = state.Players.Select(player => (player.NetId, player.Character)).ToArray();
            MultiplayerSkinSync.OnMultiplayerRunStarting(identity, service, players, isSavedRun: false);
        }
        catch (Exception exception)
        {
            ModLog.Warn("绑定联机新局身份与队友快照失败：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpSavedMultiplayer))]
internal static class MultiplayerSkinSavedRunBindingPatch
{
    private static void Postfix(RunManager __instance, RunState state, object[] __args, Task? __result)
    {
        try
        {
            if (__result is { IsFaulted: true } or { IsCanceled: true })
            {
                MultiplayerSkinSync.ClearPendingSavedRun("SetUpSavedMultiplayerFailed");
                return;
            }

            var lobby = __args.OfType<LoadRunLobby>().FirstOrDefault();
            var service = lobby?.NetService ?? __instance.NetService;
            if (service?.Type.IsMultiplayer() != true)
            {
                return;
            }

            var startTime = lobby?.Run?.StartTime ??
                            (AccessTools.Field(typeof(RunManager), "_startTime")?.GetValue(__instance) as long?);
            var identity = startTime.HasValue
                ? MultiplayerSkinSync.TryBuildRunIdentity(
                    startTime.Value,
                    state.Rng?.StringSeed,
                    service.NetId,
                    state.Players.Select(player => player.NetId))
                : null;
            var players = state.Players.Select(player => (player.NetId, player.Character)).ToArray();
            // Do not consume suspended/persisted state until NGame.LoadRun begins after saved setup succeeds.
            MultiplayerSkinSync.PreparePendingSavedRun(identity, service, players);
        }
        catch (Exception exception)
        {
            ModLog.Warn("登记继续联机存档恢复上下文失败：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame.LoadRun))]
internal static class MultiplayerSkinLoadRunBindingPatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(RunState __0)
    {
        try
        {
            MultiplayerSkinSync.OnLoadRunEntering(__0);
        }
        catch (Exception exception)
        {
            ModLog.Warn("联机读档进房前恢复队友外观失败，不阻止游戏读档：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRun))]
internal static class MultiplayerSkinRunSavePatch
{
    private static void Prefix()
    {
        try
        {
            MultiplayerSkinSync.OnSaveRun();
        }
        catch (Exception exception)
        {
            ModLog.Warn("保存联机外观对局记录失败，不阻止游戏存档：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch]
internal static class MultiplayerSkinRunEndedPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (AccessTools.Method(typeof(RunManager), "OnEnded") is { } onEnded)
        {
            yield return onEnded;
        }

        if (AccessTools.Method(typeof(RunManager), "AbandonInternal") is { } abandonInternal)
        {
            yield return abandonInternal;
        }
    }

    private static void Prefix(RunManager __instance) => MultiplayerSkinSync.OnRunEndedOrAbandoned(__instance);
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.DeleteCurrentMultiplayerRun))]
internal static class MultiplayerSkinDeleteSavedRunPatch
{
    private static void Prefix(SaveManager __instance, out SerializableRun? __state)
    {
        __state = null;
        try
        {
            __state = MultiplayerSkinSync.CaptureSavedMultiplayerRunForDeletion(__instance);
        }
        catch (Exception exception)
        {
            ModLog.Warn("删除联机存档前读取存档身份失败，不阻止游戏删档：" + exception.GetBaseException().Message);
        }
    }

    private static void Postfix(SaveManager __instance, SerializableRun? __state)
    {
        try
        {
            MultiplayerSkinSync.OnSavedMultiplayerRunDeleted(__instance, __state);
        }
        catch (Exception exception)
        {
            ModLog.Warn("联机存档删除后清理联机外观记录失败：" + exception.GetBaseException().Message);
        }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class MultiplayerSkinRunCleanupPatch
{
    private static void Prefix(RunManager __instance) => MultiplayerSkinSync.OnRunCleanUp(__instance);
}

[HarmonyPatch(typeof(NetClientGameService), nameof(NetClientGameService.Initialize))]
internal static class SkinChangerClientConnectionResetPatch
{
    private static void Prefix() => MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: true);
}

[HarmonyPatch]
internal static class SkinChangerHostConnectionResetPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(NetHostGameService), nameof(NetHostGameService.StartSteamHost));
        yield return AccessTools.Method(typeof(NetHostGameService), nameof(NetHostGameService.StartENetHost));
    }

    private static void Prefix() => MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: true);
}

[HarmonyPatch(typeof(Creature), nameof(Creature.CreateVisuals))]
internal static class MultiplayerCreatureVisualScopePatch
{
    private static readonly ConditionalWeakTable<CombatAppearanceBoundary, IDisposable> ControlledReplayScopes = new();

    private static void ReleaseControlledReplayScope(CombatAppearanceBoundary? boundary)
    {
        if (boundary == null || !ControlledReplayScopes.TryGetValue(boundary, out var scope)) return;
        ControlledReplayScopes.Remove(boundary);
        try { scope.Dispose(); }
        catch (Exception error) { CombatAppearanceBoundary.Warn("受控重放范围清理", error); }
    }

    [HarmonyPriority(Priority.First)]
    private static bool Prefix(
        Creature __instance,
        ref NCreatureVisuals? __result,
        out CombatAppearanceBoundary? __state)
    {
        __state = CombatAppearanceBoundary.Begin(() => MultiplayerSkinSync.BeginCreatureRuntimeScope(__instance));
        if (CombatAppearanceBoundary.SkipAppearance)
        {
            return true;
        }

        try
        {
            var controlledReplayScope = MultiplayerSkinSync.BeginVerifiedPlayerControlledReplayScope(__instance.Player);
            if (controlledReplayScope != null)
            {
                ControlledReplayScopes.AddOrUpdate(__state, controlledReplayScope);
            }

            var ownership = MultiplayerSkinSync.ResolveCreatureVisualOwnership(__instance);
            if (!string.IsNullOrWhiteSpace(ownership.EffectiveBehaviorProviderId) &&
                ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes(
                    ownership.EffectiveBehaviorProviderId,
                    __instance,
                    ref __result,
                    out var shortCircuited) &&
                shortCircuited && __result != null)
            {
                ContextualSkinControls.MarkManagedCombatVisual(
                    __result,
                    __instance,
                    ownership.EffectiveBehaviorProviderId);
                if (AppearanceDiagnostics.Enabled)
                {
                    AppearanceDiagnostics.Log(
                        "战斗视觉工厂",
                        MultiplayerSkinSync.FormatCreatureDiagnosticContext(
                            __instance,
                            __result,
                            ownership.EffectiveBehaviorProviderId),
                        50);
                }
                return false;
            }
        }
        catch (Exception error)
        {
            ReleaseControlledReplayScope(__state);
            CombatAppearanceBoundary.SkipAfterFailure(error);
        }

        return true;
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(
        Creature __instance,
        ref NCreatureVisuals? __result,
        CombatAppearanceBoundary? __state)
    {
        if (__result == null) return;
        var original = __result;
        NCreatureVisuals? replacement = original;
        if (!CombatAppearanceBoundary.SkipAppearance)
        {
            try
            {
                if (__state?.HasResourceScope == true ||
                    !ContextualSkinControls.IsManagedCombatVisualValidForCreature(__instance, replacement))
                {
                    ContextualSkinControls.ReplaceCreatedCreatureVisuals(__instance, ref replacement, original);
                }
                if (!CombatAppearanceBoundary.SkipAppearance)
                {
                    ContextualSkinControls.ApplySelectedCreatureVisualPostfix(__instance, ref replacement);
                    if (replacement != null) IndependentFoolSkinCompat.BindAbandonedRunVisual(__instance, replacement);
                }
            }
            catch (Exception error)
            {
                ReleaseControlledReplayScope(__state);
                CombatAppearanceBoundary.SkipAfterFailure(error);
            }
        }

        __result = CombatAppearanceBoundary.FinishVisual(original, replacement);
        MultiplayerSkinSync.LogFirstModelBuildIfArmed(__instance, __result);
    }

    private static Exception? Finalizer(Exception? __exception, CombatAppearanceBoundary? __state)
    {
        ReleaseControlledReplayScope(__state);
        __state?.Dispose();
        return __exception;
    }
}

// Creature.CreateVisuals covers the initial scene construction, but NCreature._Ready then
// attaches the scene and initializes its Spine/auxiliary nodes. Those nodes may resolve deferred
// binary resources or run a provider's selected visual finishing code. Keep the same owner scope
// active for the whole node initialization so a manually overridden teammate's model cannot fall
// back to the local player's skin between CreateVisuals and _Ready.
[HarmonyPatch(typeof(NCreature), nameof(NCreature._Ready))]
internal static class MultiplayerCreatureReadyScopePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(NCreature __instance, out CombatAppearanceBoundary __state) =>
        __state = CombatAppearanceBoundary.Begin(
            () => __instance.Entity == null ? null : MultiplayerSkinSync.BeginCreatureRuntimeScope(__instance.Entity),
            skip: CombatAppearanceBoundary.IsFallback(__instance.Visuals));

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NCreature __instance)
    {
        if (CombatAppearanceBoundary.SkipAppearance) return;
        try
        {
            if (__instance.Entity != null)
            {
                CharacterAppearanceRuntime.ReplaySelectedCreatureNodeReady(__instance);
            }
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.SkipAfterFailure(error);
        }

        if (__instance.Entity == null) return;
        try { BlueWitchHandCompat.BindBattleVisual(__instance.Entity, __instance.Visuals); }
        catch (Exception error) { CombatAppearanceBoundary.Warn("BlueWitch Osty", error); }
        try { TomJerryOstyCompat.BindBattleVisual(__instance.Entity, __instance.Visuals); }
        catch (Exception error) { CombatAppearanceBoundary.Warn("Fencer Tom Osty", error); }
    }

    private static Exception? Finalizer(Exception? __exception, CombatAppearanceBoundary? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}
