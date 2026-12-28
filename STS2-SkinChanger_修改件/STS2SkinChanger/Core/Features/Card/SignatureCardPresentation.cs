using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using STS2SkinChanger.Catalog;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace STS2SkinChanger.Core;

internal enum CardSignatureMode
{
    ExplicitVanilla,
    NormalCardPack,
    SelectedExternalSignature,
    FollowExternal
}

internal readonly record struct CardPriorityCategoryInput(
    string GroupId,
    IReadOnlyList<CardSkinPriorityEntry> Entries,
    bool ExplicitAllOriginal);

internal readonly record struct CardVisualDecision(
    CardSignatureMode Mode,
    string EffectiveOptionId,
    string? SelectedExternalRawId,
    bool ExternalEnabled,
    bool ExternalHasCurrent,
    string? ExternalCurrentRawId = null,
    string? WinningGroupId = null,
    string? SourcePackageId = null)
{
    public bool SuppressExternal =>
        Mode is CardSignatureMode.ExplicitVanilla or CardSignatureMode.NormalCardPack ||
        (Mode == CardSignatureMode.SelectedExternalSignature && !ExternalEnabled);

    public bool ShouldRenderExternal =>
        (Mode == CardSignatureMode.SelectedExternalSignature &&
         ExternalEnabled &&
         !string.IsNullOrEmpty(SelectedExternalRawId)) ||
        (Mode == CardSignatureMode.FollowExternal &&
         ExternalEnabled &&
         ExternalHasCurrent);

    public bool IsSelectedExternalDisabled =>
        Mode == CardSignatureMode.SelectedExternalSignature && !ExternalEnabled;

    public string RenderRefreshKey =>
        $"{EffectiveOptionId}\n{(int)Mode}\n{SelectedExternalRawId ?? string.Empty}\n{ExternalEnabled}\n{ExternalHasCurrent}\n{ExternalCurrentRawId ?? string.Empty}\n{SourcePackageId ?? string.Empty}";
}

internal readonly record struct ExternalModHostInfo(
    string ModId,
    string DisplayName,
    IReadOnlyList<Assembly> Assemblies);

internal readonly record struct ExternalSignatureCatalogEntry(
    string OptionId,
    string RawSignatureId,
    string DisplayName,
    IReadOnlyDictionary<string, string> CoveredModelNames,
    string? PackageOptionId = null,
    string? PackageDisplayName = null);

internal readonly record struct NodePreviewOverride(string CardId, string OptionId);

/// <summary>
/// Capability-based runtime bridge for external full-card signature systems (e.g. SignatureLib).
/// Keeps author files and external save data untouched while enforcing Skin Changer precedence
/// and per-node projection scopes.
/// </summary>
internal static partial class SignatureCardPresentation
{
    public const string ExternalOptionIdPrefix = "extsig:";
    public const string ExternalPackageOptionIdPrefix = "extsigpack:";
    public const string ExternalUnattributedPackageOptionId = "extsigpack:unknown";
    private const string HarmonyOwnerId = "Gurio.SkinChanger.ExternalSignatureCompat";

    private static readonly object Sync = new();
    private static readonly HashSet<Assembly> DegradedAssemblies = [];
    private static readonly HashSet<string> LoggedMissingCardResources = new(StringComparer.Ordinal);
    private static readonly HashSet<string> LoggedCardRuntimeFailures = new(StringComparer.Ordinal);
    private static readonly Dictionary<(string ModelId, string RawId), Assembly> LateRegisteredAssemblies = [];
    private static readonly ConditionalWeakTable<NCard, NodeSignatureState> NodeStates = new();
    private static readonly PropertyInfo? HolderCardNodeProperty =
        AccessTools.Property(typeof(NCardHolder), "CardNode");
    private static readonly FieldInfo? HolderCardNodeField =
        AccessTools.Field(typeof(NCardHolder), "_cardNode");

    [ThreadStatic]
    private static List<ScopeFrame>? _scopeStack;

    private static SignatureLibContract? _contract;
    private static Harmony? _harmony;
    private static volatile bool _dirtyScheduled;

    internal static Action? ExternalRegistryChangedHandler { get; set; }
    internal static Action<NCard>? ExternalNodeStateChangedHandler { get; set; }
    internal static Action<NCard>? ReleaseNormalPresentationHandler { get; set; }
    internal static Action<NCard>? RestoreBaselineHandler { get; set; }
    internal static Func<NCard?, CardModel, CardVisualDecision>? DecisionResolver { get; set; }
    internal static Func<NCard, bool>? NodeReadyCheckForTests { get; set; }
    internal static Func<IReadOnlyList<ExternalModHostInfo>>? ModHostsResolverForTests { get; set; }

    public static bool IsActive
    {
        get
        {
            lock (Sync)
            {
                return _contract != null;
            }
        }
    }

    public static bool HasDegradedContract
    {
        get
        {
            lock (Sync)
            {
                return DegradedAssemblies.Count > 0 && _contract == null;
            }
        }
    }

    public static string EncodeOptionId(string rawId)
    {
        if (string.IsNullOrEmpty(rawId))
        {
            throw new ArgumentException("External signature id cannot be empty.", nameof(rawId));
        }

        return ExternalOptionIdPrefix +
               Convert.ToHexString(Encoding.UTF8.GetBytes(rawId)).ToLowerInvariant();
    }

    public static bool TryDecodeOptionId(string? optionId, out string rawId)
    {
        rawId = string.Empty;
        if (string.IsNullOrWhiteSpace(optionId) ||
            !optionId.StartsWith(ExternalOptionIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var hex = optionId[ExternalOptionIdPrefix.Length..];
        if (hex.Length == 0 || (hex.Length & 1) != 0)
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromHexString(hex);
            rawId = Encoding.UTF8.GetString(bytes);
            return rawId.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string EncodePackageOptionId(string packageKey)
    {
        if (string.IsNullOrWhiteSpace(packageKey) ||
            packageKey.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalUnattributedPackageOptionId;
        }

        return ExternalPackageOptionIdPrefix +
               Convert.ToHexString(Encoding.UTF8.GetBytes(packageKey)).ToLowerInvariant();
    }

    public static bool TryDecodePackageOptionId(string? optionId, out string packageKey)
    {
        packageKey = string.Empty;
        if (string.IsNullOrWhiteSpace(optionId) ||
            !optionId.StartsWith(ExternalPackageOptionIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (optionId.Equals(ExternalUnattributedPackageOptionId, StringComparison.OrdinalIgnoreCase))
        {
            packageKey = "unknown";
            return true;
        }

        var hex = optionId[ExternalPackageOptionIdPrefix.Length..];
        if (hex.Length == 0 || (hex.Length & 1) != 0)
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromHexString(hex);
            packageKey = Encoding.UTF8.GetString(bytes);
            return packageKey.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool IsConcreteExternalSignatureOptionId(string? optionId) =>
        TryDecodeOptionId(optionId, out _);

    public static bool IsExternalSignaturePackageOptionId(string? optionId) =>
        TryDecodePackageOptionId(optionId, out _);

    public static bool IsExternalSignatureOptionId(string? optionId) =>
        IsConcreteExternalSignatureOptionId(optionId) || IsExternalSignaturePackageOptionId(optionId);

    public static CardVisualDecision EvaluateArbitration(
        string individualSelection,
        Func<string, bool> individualOptionExistsForCard,
        Func<string, bool> priorityOptionCoversCard,
        Func<string, string?> resolvePackageFallbackRawId,
        Func<string, string?> resolvePackageIdForRawId,
        IReadOnlyList<CardPriorityCategoryInput> priorityGroups,
        bool externalEnabled,
        bool externalHasCurrent,
        string? currentRawId = null,
        string? currentPackageId = null)
    {
        if (individualSelection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return new CardVisualDecision(
                CardSignatureMode.ExplicitVanilla,
                SkinCatalog.BaseOptionId,
                null,
                externalEnabled,
                externalHasCurrent,
                currentRawId,
                null,
                null);
        }

        if (!string.IsNullOrWhiteSpace(individualSelection) &&
            !individualSelection.Equals("__inherit__", StringComparison.OrdinalIgnoreCase) &&
            individualOptionExistsForCard(individualSelection))
        {
            return TryDecodeOptionId(individualSelection, out var rawIndividualId)
                ? new CardVisualDecision(
                    CardSignatureMode.SelectedExternalSignature,
                    individualSelection,
                    rawIndividualId,
                    externalEnabled,
                    externalHasCurrent,
                    currentRawId,
                    null,
                    resolvePackageIdForRawId(rawIndividualId))
                : new CardVisualDecision(
                    CardSignatureMode.NormalCardPack,
                    individualSelection,
                    null,
                    externalEnabled,
                    externalHasCurrent,
                    currentRawId,
                    null,
                    null);
        }

        HashSet<string>? excluded = null;
        var currentPackDisabled = false;
        var currentPackDisabledOnlyLegacy = true;

        for (var index = 0; index < priorityGroups.Count; index++)
        {
            var group = priorityGroups[index];
            foreach (var entry in group.Entries)
            {
                if (!entry.Enabled)
                {
                    if (IsExternalSignaturePackageOptionId(entry.OptionId) &&
                        !string.IsNullOrEmpty(currentPackageId) &&
                        entry.OptionId.Equals(currentPackageId, StringComparison.OrdinalIgnoreCase) &&
                        priorityOptionCoversCard(entry.OptionId))
                    {
                        currentPackDisabled = true;
                        if (!entry.LegacyFollowWhenUnmatched)
                        {
                            currentPackDisabledOnlyLegacy = false;
                        }
                    }

                    continue;
                }

                if (excluded?.Contains(entry.OptionId) == true ||
                    !priorityOptionCoversCard(entry.OptionId))
                {
                    continue;
                }

                if (IsExternalSignaturePackageOptionId(entry.OptionId))
                {
                    if (!externalEnabled)
                    {
                        continue;
                    }

                    if (externalHasCurrent &&
                        !string.IsNullOrEmpty(currentPackageId) &&
                        !string.IsNullOrEmpty(currentRawId) &&
                        entry.OptionId.Equals(currentPackageId, StringComparison.OrdinalIgnoreCase))
                    {
                        return new CardVisualDecision(
                            CardSignatureMode.FollowExternal,
                            EncodeOptionId(currentRawId),
                            null,
                            externalEnabled,
                            externalHasCurrent,
                            currentRawId,
                            group.GroupId,
                            entry.OptionId);
                    }

                    var fallbackRawId = resolvePackageFallbackRawId(entry.OptionId);
                    if (!string.IsNullOrEmpty(fallbackRawId))
                    {
                        return new CardVisualDecision(
                            CardSignatureMode.SelectedExternalSignature,
                            EncodeOptionId(fallbackRawId),
                            fallbackRawId,
                            externalEnabled,
                            externalHasCurrent,
                            currentRawId,
                            group.GroupId,
                            entry.OptionId);
                    }

                    continue;
                }

                return new CardVisualDecision(
                    CardSignatureMode.NormalCardPack,
                    entry.OptionId,
                    null,
                    externalEnabled,
                    externalHasCurrent,
                    currentRawId,
                    group.GroupId,
                    null);
            }

            if (group.ExplicitAllOriginal)
            {
                return new CardVisualDecision(
                    CardSignatureMode.ExplicitVanilla,
                    SkinCatalog.BaseOptionId,
                    null,
                    externalEnabled,
                    externalHasCurrent,
                    currentRawId,
                    group.GroupId,
                    null);
            }

            if (index + 1 < priorityGroups.Count)
            {
                excluded ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                excluded.UnionWith(group.Entries.Where(entry => !entry.Enabled).Select(entry => entry.OptionId));
            }
        }

        if (currentPackDisabled && !currentPackDisabledOnlyLegacy)
        {
            return new CardVisualDecision(
                CardSignatureMode.ExplicitVanilla,
                SkinCatalog.BaseOptionId,
                null,
                externalEnabled,
                externalHasCurrent,
                currentRawId,
                null,
                null);
        }

        var followOptionId = externalEnabled && externalHasCurrent && !string.IsNullOrEmpty(currentRawId)
            ? EncodeOptionId(currentRawId)
            : SkinCatalog.BaseOptionId;
        var followPackageId = externalEnabled && externalHasCurrent ? currentPackageId : null;
        return new CardVisualDecision(
            CardSignatureMode.FollowExternal,
            followOptionId,
            null,
            externalEnabled,
            externalHasCurrent,
            currentRawId,
            null,
            followPackageId);
    }

    public static bool TryBindAssembly(Assembly assembly, IReadOnlyCollection<Type> types)
    {
        lock (Sync)
        {
            if (_contract != null)
            {
                return _contract.Assembly == assembly;
            }

            if (DegradedAssemblies.Contains(assembly))
            {
                return false;
            }

            if (!SignatureLibContract.TryDiscover(assembly, types, out var contract, out var failureReason))
            {
                if (!string.IsNullOrWhiteSpace(failureReason))
                {
                    DegradeAndWarnLocked(assembly, failureReason!);
                }

                return false;
            }

            if (!InstallHarmonyPatchesLocked(contract!, out var patchFailure))
            {
                DegradeAndWarnLocked(assembly, patchFailure!);
                return false;
            }

            _contract = contract;
            ModLog.Info(
                $"已接入外部异画呈现桥接：{assembly.GetName().Name} " +
                $"v{assembly.GetName().Version}（支持原版/普通卡面包压制与异画目录同步）。");
            return true;
        }
    }

    internal static void ResetForTests()
    {
        lock (Sync)
        {
            _harmony?.UnpatchAll(HarmonyOwnerId);
            _harmony = null;
            _contract = null;
            _dirtyScheduled = false;
            DegradedAssemblies.Clear();
            LoggedMissingCardResources.Clear();
            LoggedCardRuntimeFailures.Clear();
            LateRegisteredAssemblies.Clear();
            PairedInfos.Clear();
        }

        _scopeStack?.Clear();
        ExternalRegistryChangedHandler = null;
        ExternalNodeStateChangedHandler = null;
        ReleaseNormalPresentationHandler = null;
        RestoreBaselineHandler = null;
        DecisionResolver = null;
        NodeReadyCheckForTests = null;
        ModHostsResolverForTests = null;
    }

    internal static bool BindContractForTests(Assembly assembly) =>
        TryBindAssembly(assembly, GetLoadableTypes(assembly));

    public static IReadOnlyList<ExternalSignatureCatalogEntry> CaptureCatalogSnapshot(IEnumerable<CardModel> cards)
    {
        SignatureLibContract? contract;
        Dictionary<(string ModelId, string RawId), Assembly> lateRegisteredSnapshot;
        lock (Sync)
        {
            contract = _contract;
            lateRegisteredSnapshot = LateRegisteredAssemblies.Count == 0
                ? []
                : new Dictionary<(string ModelId, string RawId), Assembly>(LateRegisteredAssemblies);
        }

        if (contract == null)
        {
            return [];
        }

        var hosts = BuildHostIndex();
        var byKey = new Dictionary<(string RawId, string PackageOptionId), (string RawId, string DisplayName, string PackageOptionId, string PackageDisplayName, Dictionary<string, string> ModelNames)>();
        foreach (var card in cards)
        {
            string modelId;
            try
            {
                modelId = card.Id.ToString();
            }
            catch
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(modelId))
            {
                continue;
            }

            IReadOnlyList<object> infos;
            try
            {
                infos = ReadRawSignatureInfos(contract, card);
            }
            catch (Exception exception)
            {
                DegradeAtRuntime(contract.Assembly, $"读取卡牌 {modelId} 异画列表失败：{exception.GetBaseException().Message}");
                return [];
            }

            foreach (var info in infos)
            {
                // The ordinary option already represents this pack in the selector.
                if (PairedInfos.TryGetValue(info, out _)) continue;
                var rawId = ReadInfoId(contract, info);
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    continue;
                }

                var localizedName = ReadInfoDisplayName(contract, info, rawId);
                var (packageOptionId, packageDisplayName) = ResolvePackageAttribution(
                    contract,
                    card,
                    modelId,
                    info,
                    rawId,
                    hosts,
                    lateRegisteredSnapshot);
                var groupKey = (rawId, packageOptionId);
                if (!byKey.TryGetValue(groupKey, out var entry))
                {
                    entry = (
                        rawId,
                        localizedName,
                        packageOptionId,
                        packageDisplayName,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    byKey[groupKey] = entry;
                }
                else if (entry.DisplayName.Equals(entry.RawId, StringComparison.Ordinal) &&
                         !localizedName.Equals(rawId, StringComparison.Ordinal))
                {
                    entry = (entry.RawId, localizedName, entry.PackageOptionId, entry.PackageDisplayName, entry.ModelNames);
                    byKey[groupKey] = entry;
                }

                if (!entry.ModelNames.ContainsKey(modelId))
                {
                    entry.ModelNames[modelId] = localizedName;
                }
            }
        }

        return byKey.Values
            .Select(entry => new ExternalSignatureCatalogEntry(
                EncodeOptionId(entry.RawId),
                entry.RawId,
                entry.DisplayName,
                entry.ModelNames,
                entry.PackageOptionId,
                entry.PackageDisplayName))
            .OrderBy(entry => entry.PackageDisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.PackageOptionId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.RawSignatureId, StringComparer.Ordinal)
            .ToArray();
    }

    public static (bool Enabled, bool HasCurrent, string? CurrentRawId) ReadRawCardStatus(CardModel card)
    {
        SignatureLibContract? contract;
        lock (Sync)
        {
            contract = _contract;
        }

        if (contract == null)
        {
            return (false, false, null);
        }

        try
        {
            var stack = EnsureScopeStack();
            stack.Add(new ScopeFrame(ScopeKind.ReadRaw, null, card, null));
            try
            {
                var hasSignature = contract.HasSignature(card);
                var enabled = hasSignature && contract.IsEnableSignature(card);
                var current = hasSignature ? contract.GetCurrentSignatureObject(card) : null;
                var currentRawId = current == null ? null : ReadInfoId(contract, current);
                return (enabled, current != null, currentRawId);
            }
            finally
            {
                stack.RemoveAt(stack.Count - 1);
            }
        }
        catch (Exception exception)
        {
            DegradeAtRuntime(contract.Assembly, $"读取原始异画开关状态失败：{exception.GetBaseException().Message}");
            return (false, false, null);
        }
    }

    public static ExternalCardVisualOwnership GetOwnership(NCard? cardNode, CardModel card)
    {
        SignatureLibContract? contract;
        lock (Sync)
        {
            contract = _contract;
        }

        if (contract == null)
        {
            return default;
        }

        if (cardNode != null &&
            (!IsCardNodeReadySafe(cardNode) ||
             !HasExternalLayerNodes(contract, cardNode) ||
             !IsExternalOverlayVisible(contract, cardNode)))
        {
            return default;
        }

        var decision = ResolveDecision(cardNode, card);
        if (!decision.ShouldRenderExternal ||
            (cardNode != null && HasFailedExternalAttempt(cardNode, card, decision)))
        {
            return default;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
            !string.IsNullOrEmpty(decision.SelectedExternalRawId) &&
            FindSignatureInfoObject(contract, card, decision.SelectedExternalRawId) == null)
        {
            return default;
        }

        return new ExternalCardVisualOwnership(true, true, true);
    }

    public static void SetInspectNodePreview(NCard card, string cardId, string optionId)
    {
        var state = GetNodeState(card);
        state.PreviewOverride = new NodePreviewOverride(cardId, optionId);
    }

    public static void ClearInspectNodePreview(NCard card)
    {
        if (NodeStates.TryGetValue(card, out var state))
        {
            state.PreviewOverride = null;
        }
    }

    public static NodePreviewOverride? GetInspectNodePreview(NCard? card, CardModel? model)
    {
        if (card == null || model == null || !NodeStates.TryGetValue(card, out var state))
        {
            return null;
        }

        if (state.PreviewOverride is not { } preview)
        {
            return null;
        }

        try
        {
            if (!preview.CardId.Equals(model.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                state.PreviewOverride = null;
                return null;
            }
        }
        catch
        {
            state.PreviewOverride = null;
            return null;
        }

        return preview;
    }

    public static void PrepareForBaselineOrReuse(NCard card, bool isReuse)
    {
        var contract = GetActiveContract();
        var state = GetNodeState(card);
        state.FailedExternalKey = null;
        if (isReuse)
        {
            state.PreviewOverride = null;
            state.BoundModel = card.Model;
        }

        if (contract == null || !IsCardNodeReadySafe(card))
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
            return;
        }

        var hasLayers = HasExternalLayerNodes(contract, card);
        var shouldClean = hasLayers &&
                          (state.HasDisplayedExternal || IsExternalOverlayVisible(contract, card));
        if (shouldClean && !state.InCleanup)
        {
            InvokeHideSignatureGuarded(contract, card, state);
        }
        else if (!hasLayers)
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
        }
    }

    public static bool ShouldYieldPortraitToExternalSignature(NCard? card)
    {
        if (card?.Model == null)
        {
            return false;
        }

        var contract = GetActiveContract();
        if (contract == null)
        {
            return false;
        }

        var decision = ResolveDecision(card, card.Model);
        if (decision.Mode != CardSignatureMode.FollowExternal || !decision.ShouldRenderExternal)
        {
            return false;
        }

        var state = GetNodeState(card);
        var attemptKey = GetExternalAttemptKey(card.Model, decision);
        if (!string.IsNullOrEmpty(attemptKey) &&
            string.Equals(state.FailedExternalKey, attemptKey, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    public static void SynchronizeCardNode(NCard card)
    {
        if (card.Model == null || !IsCardNodeReadySafe(card))
        {
            return;
        }

        var contract = GetActiveContract();
        if (contract == null)
        {
            return;
        }

        var state = GetNodeState(card);
        if (state.InSync)
        {
            return;
        }

        state.InSync = true;
        if (!ReferenceEquals(state.BoundModel, card.Model))
        {
            state.FailedExternalKey = null;
            state.BoundModel = card.Model;
        }

        try
        {
            var decision = ResolveDecision(card, card.Model);
            var hasLayers = HasExternalLayerNodes(contract, card);
            var overlayVisible = hasLayers && IsExternalOverlayVisible(contract, card);
            if (decision.SuppressExternal)
            {
                state.FailedExternalKey = null;
                if (hasLayers && (overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                {
                    InvokeHideSignatureGuarded(contract, card, state);
                }
                else
                {
                    state.DisplayedExternalRawId = null;
                    state.DisplayedFollowExternal = false;
                }

                return;
            }

            var attemptKey = GetExternalAttemptKey(card.Model, decision);
            if (!string.IsNullOrEmpty(attemptKey) &&
                string.Equals(state.FailedExternalKey, attemptKey, StringComparison.Ordinal))
            {
                if (hasLayers && (overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                {
                    InvokeHideSignatureGuarded(contract, card, state);
                }
                else
                {
                    state.DisplayedExternalRawId = null;
                    state.DisplayedFollowExternal = false;
                }

                return;
            }

            if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
                decision.ShouldRenderExternal &&
                !string.IsNullOrEmpty(decision.SelectedExternalRawId))
            {
                var targetInfo = FindSignatureInfoObject(contract, card.Model, decision.SelectedExternalRawId);
                if (targetInfo == null)
                {
                    state.FailedExternalKey = null;
                    WarnMissingCardResourceOnce(card.Model, decision.SelectedExternalRawId);
                    if (hasLayers && (overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                    {
                        InvokeHideSignatureGuarded(contract, card, state);
                    }
                    else
                    {
                        state.DisplayedExternalRawId = null;
                        state.DisplayedFollowExternal = false;
                    }

                    return;
                }

                ReleaseNormalPresentationHandler?.Invoke(card);
                if (!hasLayers)
                {
                    // Ready card where SkinChanger's Reload postfix arrived before SignatureLib created
                    // its %Signature* layers: delegate initialization once through AfterReload under
                    // our projection scope so layers are created and ShowSignature runs only once.
                    InvokeAfterReloadWithGuard(contract, card, state, attemptKey);
                    return;
                }

                if (!overlayVisible ||
                    state.DisplayedFollowExternal ||
                    !string.Equals(state.DisplayedExternalRawId, decision.SelectedExternalRawId, StringComparison.Ordinal))
                {
                    if ((overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                    {
                        InvokeHideSignatureGuarded(contract, card, state);
                    }

                    InvokeShowWithScope(contract, card, card.Model, targetInfo, state, isSelectedExternal: true, decision.SelectedExternalRawId, attemptKey);
                }

                return;
            }

            if (decision.Mode == CardSignatureMode.FollowExternal && decision.ShouldRenderExternal)
            {
                ReleaseNormalPresentationHandler?.Invoke(card);
                if (!hasLayers)
                {
                    InvokeAfterReloadWithGuard(contract, card, state, attemptKey);
                    return;
                }

                var rawStatus = ReadRawCardStatus(card.Model);
                if (!overlayVisible || !state.DisplayedFollowExternal ||
                    !string.Equals(state.DisplayedExternalRawId, rawStatus.CurrentRawId, StringComparison.Ordinal))
                {
                    if ((overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                    {
                        InvokeHideSignatureGuarded(contract, card, state);
                    }

                    InvokeShowWithScope(contract, card, card.Model, null, state, isSelectedExternal: false, rawStatus.CurrentRawId, attemptKey);
                }
            }
            else if (decision.Mode == CardSignatureMode.FollowExternal)
            {
                if (hasLayers && (overlayVisible || state.HasDisplayedExternal) && !state.InCleanup)
                {
                    InvokeHideSignatureGuarded(contract, card, state);
                }
                else
                {
                    state.DisplayedExternalRawId = null;
                    state.DisplayedFollowExternal = false;
                }
            }
        }
        finally
        {
            state.InSync = false;
        }
    }

    public static void FlushDirtyNotificationsIfNeeded()
    {
        if (!_dirtyScheduled)
        {
            return;
        }

        _dirtyScheduled = false;
        ExternalRegistryChangedHandler?.Invoke();
    }

    public static void ScheduleDeferredCatalogSync()
    {
        if (!IsActive || _dirtyScheduled)
        {
            return;
        }

        _dirtyScheduled = true;
        if (Engine.GetMainLoop() is SceneTree)
        {
            Callable.From(FlushDirtyNotificationsIfNeeded).CallDeferred();
        }
    }

    private static SignatureLibContract? GetActiveContract()
    {
        lock (Sync)
        {
            return _contract;
        }
    }

    private static NodeSignatureState GetNodeState(NCard card) =>
        NodeStates.GetValue(card, static _ => new NodeSignatureState());

    private static List<ScopeFrame> EnsureScopeStack() =>
        _scopeStack ??= [];

    private static CardVisualDecision ResolveDecision(NCard? cardNode, CardModel model)
    {
        if (DecisionResolver != null)
        {
            return DecisionResolver(cardNode, model);
        }

        var contract = GetActiveContract();
        if (contract == null)
        {
            return new CardVisualDecision(CardSignatureMode.ExplicitVanilla, SkinCatalog.BaseOptionId, null, false, false);
        }

        var status = ReadRawCardStatus(model);
        var packageOptionId = status.Enabled && status.HasCurrent && !string.IsNullOrEmpty(status.CurrentRawId)
            ? ResolveCurrentPackageOptionId(contract, model, status.CurrentRawId)
            : null;
        var effectiveId = status.Enabled && status.HasCurrent && !string.IsNullOrEmpty(status.CurrentRawId)
            ? EncodeOptionId(status.CurrentRawId)
            : SkinCatalog.BaseOptionId;
        return new CardVisualDecision(
            CardSignatureMode.FollowExternal,
            effectiveId,
            null,
            status.Enabled,
            status.HasCurrent,
            status.CurrentRawId,
            null,
            packageOptionId);
    }

    private static string? ResolveCurrentPackageOptionId(
        SignatureLibContract contract,
        CardModel model,
        string currentRawId)
    {
        var currentInfo = FindSignatureInfoObject(contract, model, currentRawId);
        if (currentInfo == null)
        {
            return null;
        }

        Dictionary<(string ModelId, string RawId), Assembly> lateRegisteredSnapshot;
        lock (Sync)
        {
            lateRegisteredSnapshot = LateRegisteredAssemblies.Count == 0
                ? []
                : new Dictionary<(string ModelId, string RawId), Assembly>(LateRegisteredAssemblies);
        }

        string modelId;
        try
        {
            modelId = model.Id.ToString();
        }
        catch
        {
            return null;
        }

        var (packageOptionId, _) = ResolvePackageAttribution(
            contract,
            model,
            modelId,
            currentInfo,
            currentRawId,
            BuildHostIndex(),
            lateRegisteredSnapshot);
        return packageOptionId;
    }

    private sealed class ExternalModHostIndex(
        Dictionary<Assembly, ExternalModHostInfo> byAssembly,
        Dictionary<string, ExternalModHostInfo> byModId)
    {
        public Dictionary<Assembly, ExternalModHostInfo> ByAssembly { get; } = byAssembly;
        public Dictionary<string, ExternalModHostInfo> ByModId { get; } = byModId;
    }

    private static ExternalModHostIndex BuildHostIndex()
    {
        var byAssembly = new Dictionary<Assembly, ExternalModHostInfo>();
        var byModId = new Dictionary<string, ExternalModHostInfo>(StringComparer.OrdinalIgnoreCase);
        var hosts = ModHostsResolverForTests?.Invoke() ?? ReadLoadedModHosts();
        foreach (var host in hosts)
        {
            if (string.IsNullOrWhiteSpace(host.ModId))
            {
                continue;
            }

            var displayName = string.IsNullOrWhiteSpace(host.DisplayName) ? host.ModId : host.DisplayName.Trim();
            var normalized = new ExternalModHostInfo(host.ModId.Trim(), displayName, host.Assemblies);
            byModId.TryAdd(normalized.ModId, normalized);
            foreach (var assembly in normalized.Assemblies)
            {
                if (assembly != null)
                {
                    byAssembly.TryAdd(assembly, normalized);
                }
            }
        }

        return new ExternalModHostIndex(byAssembly, byModId);
    }

    private static IReadOnlyList<ExternalModHostInfo> ReadLoadedModHosts()
    {
        try
        {
            var results = new List<ExternalModHostInfo>();
            foreach (var mod in ModManager.Mods)
            {
                if (mod.state != ModLoadState.Loaded || mod.manifest == null || string.IsNullOrWhiteSpace(mod.manifest.id))
                {
                    continue;
                }

                var id = mod.manifest.id.Trim();
                var name = !string.IsNullOrWhiteSpace(mod.manifest.name) ? mod.manifest.name.Trim() : id;
                results.Add(new ExternalModHostInfo(id, name, ModAssemblyLookup.GetAssemblies(mod)));
            }

            return results;
        }
        catch
        {
            return [];
        }
    }

    private static (string PackageOptionId, string PackageDisplayName) ResolvePackageAttribution(
        SignatureLibContract contract,
        CardModel card,
        string modelId,
        object info,
        string rawId,
        ExternalModHostIndex hosts,
        IReadOnlyDictionary<(string ModelId, string RawId), Assembly> lateRegisteredSnapshot)
    {
        var infoAssembly = info.GetType().Assembly;
        var candidateAssembly = infoAssembly != contract.Assembly ? infoAssembly : null;
        candidateAssembly ??= ReadDelegateDeclaringAssembly(contract, contract.ReadInfoName(info));
        candidateAssembly ??= ReadDelegateDeclaringAssembly(contract, contract.ReadInfoDescription(info));
        if (candidateAssembly == null && lateRegisteredSnapshot.TryGetValue((modelId, rawId), out var lateAssembly))
        {
            candidateAssembly = lateAssembly;
        }

        if (candidateAssembly == null && HasInterfaceFromAssembly(card.GetType(), contract.Assembly))
        {
            var cardAssembly = card.GetType().Assembly;
            if (!IsInfrastructureOrGameAssembly(cardAssembly, contract.Assembly))
            {
                candidateAssembly = cardAssembly;
            }
        }

        if (candidateAssembly != null)
        {
            if (TryResolveHostByAssembly(candidateAssembly, hosts, out var matchedHost))
            {
                return (EncodePackageOptionId(matchedHost.ModId), matchedHost.DisplayName);
            }

            if (TryResolveHostByImg(contract.ReadInfoImg(info), hosts, out var imgHost))
            {
                return (EncodePackageOptionId(imgHost.ModId), imgHost.DisplayName);
            }

            var fallbackId = NormalizeAdapterModId(candidateAssembly.GetName().Name);
            if (!string.IsNullOrWhiteSpace(fallbackId) &&
                !IsInfrastructureOrGameAssembly(candidateAssembly, contract.Assembly))
            {
                return (EncodePackageOptionId(fallbackId), fallbackId);
            }
        }

        if (TryResolveHostByImg(contract.ReadInfoImg(info), hosts, out var fallbackImgHost))
        {
            return (EncodePackageOptionId(fallbackImgHost.ModId), fallbackImgHost.DisplayName);
        }

        return (ExternalUnattributedPackageOptionId, ModLocalization.ExternalSignatureUnattributedMarker);
    }

    private static Assembly? ReadDelegateDeclaringAssembly(SignatureLibContract contract, object? value) =>
        value is Delegate del && del.Method.DeclaringType?.Assembly is { } asm && asm != contract.Assembly
            ? asm
            : null;

    private static bool TryResolveHostByAssembly(
        Assembly assembly,
        ExternalModHostIndex hosts,
        out ExternalModHostInfo host)
    {
        if (hosts.ByAssembly.TryGetValue(assembly, out host))
        {
            return true;
        }

        var normalizedName = NormalizeAdapterModId(assembly.GetName().Name);
        if (!string.IsNullOrWhiteSpace(normalizedName) && hosts.ByModId.TryGetValue(normalizedName, out host))
        {
            return true;
        }

        host = default;
        return false;
    }

    private static bool TryResolveHostByImg(
        string? imgPath,
        ExternalModHostIndex hosts,
        out ExternalModHostInfo host)
    {
        host = default;
        if (string.IsNullOrWhiteSpace(imgPath) ||
            !imgPath.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = imgPath["res://".Length..];
        var slashIndex = rest.IndexOf('/');
        if (slashIndex <= 0)
        {
            return false;
        }

        var modSegment = rest[..slashIndex];
        return hosts.ByModId.TryGetValue(modSegment, out host);
    }

    private static string? NormalizeAdapterModId(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return null;
        }

        const string integrationSuffix = ".SignatureIntegration";
        return assemblyName.EndsWith(integrationSuffix, StringComparison.OrdinalIgnoreCase) &&
               assemblyName.Length > integrationSuffix.Length
            ? assemblyName[..^integrationSuffix.Length]
            : assemblyName;
    }

    private static bool HasInterfaceFromAssembly(Type candidateType, Assembly interfaceAssembly) =>
        candidateType.GetInterfaces().Any(iface => iface.Assembly == interfaceAssembly);

    private static bool IsInfrastructureOrGameAssembly(Assembly assembly, Assembly contractAssembly)
    {
        if (assembly == contractAssembly ||
            assembly == typeof(SignatureCardPresentation).Assembly ||
            assembly == typeof(CardModel).Assembly ||
            assembly == typeof(Node).Assembly ||
            assembly == typeof(Harmony).Assembly)
        {
            return true;
        }

        var name = assembly.GetName().Name;
        return string.IsNullOrWhiteSpace(name) ||
               name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("System", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase);
    }

    private static void InvokeAfterReloadWithGuard(
        SignatureLibContract contract,
        NCard card,
        NodeSignatureState state,
        string? attemptKey)
    {
        try
        {
            var rendered = contract.AfterReload(card);
            if (rendered && HasExternalLayerNodes(contract, card) && IsExternalOverlayVisible(contract, card))
            {
                state.FailedExternalKey = null;
                return;
            }

            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
        }
        catch (Exception exception)
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
            HandleExternalInvocationFailure(contract, card.Model, "初始化异画层", exception, invokedViaReflection: true);
            if (!IsContractFailureException(exception, invokedViaReflection: true))
            {
                RecoverCardAfterExternalFailure(contract, card, attemptKey);
            }
        }
    }

    private static void InvokeHideSignatureGuarded(
        SignatureLibContract contract,
        NCard card,
        NodeSignatureState state)
    {
        if (state.InCleanup)
        {
            return;
        }

        state.InCleanup = true;
        try
        {
            contract.HideSignature(card);
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
        }
        catch (Exception exception)
        {
            HandleExternalInvocationFailure(contract, card.Model, "清理外部异画层", exception, invokedViaReflection: true);
        }
        finally
        {
            state.InCleanup = false;
        }
    }

    private static void InvokeShowWithScope(
        SignatureLibContract contract,
        NCard card,
        CardModel model,
        object? projectedInfo,
        NodeSignatureState state,
        bool isSelectedExternal,
        string? rawId,
        string? attemptKey)
    {
        var stack = EnsureScopeStack();
        var pushed = false;
        if (projectedInfo != null)
        {
            stack.Add(new ScopeFrame(ScopeKind.ProjectSelected, card, model, projectedInfo));
            pushed = true;
        }

        Exception? failure = null;
        try
        {
            contract.ShowSignature(card);
            if (HasExternalLayerNodes(contract, card) && IsExternalOverlayVisible(contract, card))
            {
                state.DisplayedExternalRawId = rawId;
                state.DisplayedFollowExternal = !isSelectedExternal;
                state.FailedExternalKey = null;
            }
            else
            {
                state.DisplayedExternalRawId = null;
                state.DisplayedFollowExternal = false;
            }
        }
        catch (Exception exception)
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
            failure = exception;
        }
        finally
        {
            if (pushed)
            {
                stack.RemoveAt(stack.Count - 1);
            }
        }

        if (failure != null)
        {
            HandleExternalInvocationFailure(contract, model, "显示外部异画", failure, invokedViaReflection: true);
            if (!IsContractFailureException(failure, invokedViaReflection: true))
            {
                RecoverCardAfterExternalFailure(contract, card, attemptKey);
            }
        }
    }

    private static IReadOnlyList<object> ReadRawSignatureInfos(SignatureLibContract contract, CardModel card)
    {
        var stack = EnsureScopeStack();
        stack.Add(new ScopeFrame(ScopeKind.ReadRaw, null, card, null));
        try
        {
            return contract.GetSignatureInfos(card);
        }
        finally
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    internal static string? GetPriorityPreviewPath(CardModel card, string optionId)
    {
        if (!TryDecodeOptionId(optionId, out var rawId) || GetActiveContract() is not { } contract)
            return null;
        var info = FindSignatureInfoObject(contract, card, rawId);
        return info == null ? null : contract.ReadInfoImg(info);
    }

    private static object? FindSignatureInfoObject(SignatureLibContract contract, CardModel card, string rawId)
    {
        try
        {
            foreach (var info in ReadRawSignatureInfos(contract, card))
            {
                if (string.Equals(ReadInfoId(contract, info), rawId, StringComparison.Ordinal))
                {
                    return info;
                }
            }
        }
        catch (Exception exception)
        {
            DegradeAtRuntime(contract.Assembly, $"查找指定异画信息失败：{exception.GetBaseException().Message}");
        }

        return null;
    }

    private static string? ReadInfoId(SignatureLibContract contract, object info)
    {
        try
        {
            return contract.ReadInfoId(info);
        }
        catch
        {
            return null;
        }
    }

    private static string ReadInfoDisplayName(SignatureLibContract contract, object info, string fallbackId)
    {
        try
        {
            var rawName = contract.ReadInfoName(info);
            var resolved = ResolveLocalizedText(rawName);
            return string.IsNullOrWhiteSpace(resolved) ? fallbackId : resolved.Trim();
        }
        catch
        {
            return fallbackId;
        }
    }

    private static string? ResolveLocalizedText(object? value) => value switch
    {
        null => null,
        string text => text,
        LocString loc => loc.GetFormattedText(),
        Delegate del when del.Method.GetParameters().Length == 0 => ResolveLocalizedText(del.DynamicInvoke()),
        _ => null
    };

    private static bool IsCardNodeReadySafe(NCard? card)
    {
        if (card == null)
        {
            return false;
        }

        if (NodeReadyCheckForTests != null)
        {
            return NodeReadyCheckForTests(card);
        }

        try
        {
            return GodotObject.IsInstanceValid(card) &&
                   !card.IsQueuedForDeletion() &&
                   card.IsNodeReady();
        }
        catch
        {
            return false;
        }
    }

    private static bool HasExternalLayerNodes(SignatureLibContract contract, NCard card)
    {
        try
        {
            var node = contract.GetSignatureImgNode(card);
            if (node == null)
            {
                return false;
            }

            return node is not CanvasItem canvasItem || GodotObject.IsInstanceValid(canvasItem);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsExternalOverlayVisible(SignatureLibContract contract, NCard card)
    {
        try
        {
            return contract.IsSignatureImgVisible(card);
        }
        catch
        {
            return false;
        }
    }

    private static string? GetExternalAttemptKey(CardModel model, CardVisualDecision decision)
    {
        if (!decision.ShouldRenderExternal)
        {
            return null;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature)
        {
            return string.IsNullOrEmpty(decision.SelectedExternalRawId)
                ? null
                : "sel:" + decision.SelectedExternalRawId;
        }

        if (decision.Mode == CardSignatureMode.FollowExternal)
        {
            var rawId = ReadRawCardStatus(model).CurrentRawId ?? string.Empty;
            return "fol:" + rawId;
        }

        return null;
    }

    private static bool HasFailedExternalAttempt(NCard card, CardModel model, CardVisualDecision decision)
    {
        if (!NodeStates.TryGetValue(card, out var state) || string.IsNullOrEmpty(state.FailedExternalKey))
        {
            return false;
        }

        var attemptKey = GetExternalAttemptKey(model, decision);
        return !string.IsNullOrEmpty(attemptKey) &&
               string.Equals(state.FailedExternalKey, attemptKey, StringComparison.Ordinal);
    }

    private static void ClearAfterReloadFlag(NCard? card, ref bool tracked)
    {
        if (!tracked)
        {
            return;
        }

        tracked = false;
        if (card != null && NodeStates.TryGetValue(card, out var state))
        {
            state.InAfterReload = false;
        }
    }

    private static int ReleaseShowApplyDepth(NCard? card, ref bool tracked)
    {
        if (!tracked)
        {
            return card != null && NodeStates.TryGetValue(card, out var existing)
                ? existing.ShowApplyDepth
                : 0;
        }

        tracked = false;
        if (card != null && NodeStates.TryGetValue(card, out var state))
        {
            state.ShowApplyDepth = Math.Max(0, state.ShowApplyDepth - 1);
            return state.ShowApplyDepth;
        }

        return 0;
    }

    private static void RecoverCardAfterExternalFailure(
        SignatureLibContract contract,
        NCard card,
        string? attemptKey)
    {
        var state = GetNodeState(card);
        state.DisplayedExternalRawId = null;
        state.DisplayedFollowExternal = false;
        if (!string.IsNullOrEmpty(attemptKey))
        {
            state.FailedExternalKey = attemptKey;
        }

        if (IsCardNodeReadySafe(card) && HasExternalLayerNodes(contract, card) && !state.InCleanup)
        {
            InvokeHideSignatureGuarded(contract, card, state);
        }

        if (!state.InCleanup)
        {
            try
            {
                RestoreBaselineHandler?.Invoke(card);
            }
            catch (Exception restoreException)
            {
                ModLog.Warn(
                    $"恢复卡牌 {card.Model?.Id.ToString() ?? "<unknown>"} 基线布局时出现异常：" +
                    restoreException.GetBaseException().Message);
            }
        }

        if (!state.InSync && !state.InCleanup)
        {
            try
            {
                ExternalNodeStateChangedHandler?.Invoke(card);
            }
            catch (Exception refreshException)
            {
                ModLog.Warn(
                    $"恢复卡牌 {card.Model?.Id.ToString() ?? "<unknown>"} 的原版/切换器呈现时出现异常：" +
                    refreshException.GetBaseException().Message);
            }
        }
    }

    private static void HandleExternalInvocationFailure(
        SignatureLibContract contract,
        CardModel? card,
        string operation,
        Exception exception,
        bool invokedViaReflection)
    {
        if (IsContractFailureException(exception, invokedViaReflection))
        {
            DegradeAtRuntime(contract.Assembly, $"{operation}失败：{exception.GetBaseException().Message}");
            return;
        }

        var baseException = exception.GetBaseException();
        var cardId = card?.Id.ToString() ?? "<unknown>";
        var key = $"{cardId}\n{operation}\n{baseException.GetType().FullName}";
        lock (Sync)
        {
            if (!LoggedCardRuntimeFailures.Add(key))
            {
                return;
            }
        }

        ModLog.Warn(
            $"外部异画系统在卡牌 {cardId} 执行{operation}时异常，已保留原版/切换器呈现：" +
            $"{baseException.GetType().Name}: {baseException.Message}");
    }

    private static bool IsContractFailureException(Exception exception, bool invokedViaReflection)
    {
        if (invokedViaReflection && exception is not TargetInvocationException)
        {
            return true;
        }

        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is MissingMemberException or MemberAccessException or
                TypeLoadException or BadImageFormatException or InvalidProgramException)
            {
                return true;
            }
        }

        return false;
    }

    private static void WarnMissingCardResourceOnce(CardModel card, string rawId)
    {
        var key = $"{card.Id}\n{rawId}";
        lock (Sync)
        {
            if (!LoggedMissingCardResources.Add(key))
            {
                return;
            }
        }

        ModLog.Warn($"外部异画 {rawId} 在卡牌 {card.Id} 上当前无可用注册资源，已临时回退到原版显示。");
    }

    private static void DegradeAtRuntime(Assembly assembly, string reason)
    {
        lock (Sync)
        {
            if (_contract == null || _contract.Assembly != assembly)
            {
                return;
            }

            DegradeAndWarnLocked(assembly, reason);
        }

        ExternalRegistryChangedHandler?.Invoke();
    }

    private static void DegradeAndWarnLocked(Assembly assembly, string reason)
    {
        _harmony?.UnpatchAll(HarmonyOwnerId);
        _harmony = null;
        _contract = null;
        _dirtyScheduled = false;
        if (!DegradedAssemblies.Add(assembly))
        {
            return;
        }

        var name = assembly.GetName();
        ModLog.Warn(
            $"检测到外部异画系统 {name.Name}（v{name.Version}）兼容契约不完整或安装失败，" +
            $"已整体停用异画库桥接并保留其独立原行为：{reason}");
    }

    private static bool InstallHarmonyPatchesLocked(SignatureLibContract contract, out string? error)
    {
        error = null;
        var harmony = new Harmony(HarmonyOwnerId);
        try
        {
            PatchWithDynamicOrdering(
                harmony,
                contract.IsEnableSignatureMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(IsEnableSignaturePrefix))
                {
                    priority = Priority.First
                });
            var getCurrentPrefix = typeof(SignatureCardPresentation)
                .GetMethod(nameof(GetCurrentSignaturePrefix), BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(contract.GetCurrentSignatureMethod.ReturnType);
            PatchWithDynamicOrdering(
                harmony,
                contract.GetCurrentSignatureMethod,
                prefix: new HarmonyMethod(getCurrentPrefix)
                {
                    priority = Priority.First
                });
            PatchWithDynamicOrdering(
                harmony,
                contract.AfterReloadMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(AfterReloadPrefix))
                {
                    priority = Priority.First
                },
                postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(AfterReloadPostfix))
                {
                    priority = Priority.Last
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(AfterReloadFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.ShowSignatureMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ShowSignaturePrefix))
                {
                    priority = Priority.First
                },
                postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ShowSignaturePostfix))
                {
                    priority = Priority.Last
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ShowOrApplyFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.ApplySignatureMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ApplySignaturePrefix))
                {
                    priority = Priority.First
                },
                postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ApplySignaturePostfix))
                {
                    priority = Priority.Last
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(ShowOrApplyFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.HideSignatureMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(HideSignaturePrefix))
                {
                    priority = Priority.First
                },
                postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(HideSignaturePostfix))
                {
                    priority = Priority.Last
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(HideSignatureFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.FadeDescriptionMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(FadeDescriptionPrefix))
                {
                    priority = Priority.First
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(FadeDescriptionFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.VerifyMethod,
                prefix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(VerifyPrefix))
                {
                    priority = Priority.First
                },
                finalizer: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(VerifyFinalizer)));
            PatchWithDynamicOrdering(
                harmony,
                contract.AddSignatureByCardIdMethod,
                postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(AddSignatureByCardIdPostfix))
                {
                    priority = Priority.Last
                });
            if (contract.SwitchCardNodeSignatureMethod != null)
            {
                PatchWithDynamicOrdering(
                    harmony,
                    contract.SwitchCardNodeSignatureMethod,
                    postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(BatchSignatureNodeChangedPostfix))
                    {
                        priority = Priority.Last
                    });
            }

            if (contract.ApplyCardNodeSignatureMethod != null)
            {
                PatchWithDynamicOrdering(
                    harmony,
                    contract.ApplyCardNodeSignatureMethod,
                    postfix: new HarmonyMethod(typeof(SignatureCardPresentation), nameof(BatchSignatureNodeChangedPostfix))
                    {
                        priority = Priority.Last
                    });
            }

            // The library restores per-card settings only for signatures registered by
            // this point. A late binding still gets a chance during catalog sync.
            TryPatchPairedRegistration(harmony, contract);
            _harmony = harmony;
            return true;
        }
        catch (Exception exception)
        {
            try
            {
                harmony.UnpatchAll(HarmonyOwnerId);
            }
            catch
            {
                // Ignore secondary cleanup errors during fail-closed teardown.
            }

            error = $"安装 Harmony 补丁失败：{exception.GetBaseException().Message}";
            return false;
        }
    }

    private static void PatchWithDynamicOrdering(
        Harmony harmony,
        MethodInfo target,
        HarmonyMethod? prefix = null,
        HarmonyMethod? postfix = null,
        HarmonyMethod? finalizer = null)
    {
        var existingOwners = GetOtherPatchOwners(target);
        if (prefix != null && existingOwners.Length > 0)
        {
            prefix.before = existingOwners;
        }

        if (postfix != null && existingOwners.Length > 0)
        {
            postfix.after = existingOwners;
        }

        harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
    }

    private static string[] GetOtherPatchOwners(MethodInfo target)
    {
        var info = Harmony.GetPatchInfo(target);
        if (info == null)
        {
            return [];
        }

        return info.Owners
            .Where(owner => !string.IsNullOrWhiteSpace(owner) &&
                            !owner.Equals(HarmonyOwnerId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static ScopeFrame? FindEffectiveScope(CardModel card)
    {
        var stack = _scopeStack;
        if (stack == null || stack.Count == 0)
        {
            return null;
        }

        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var frame = stack[i];
            if (frame.Kind == ScopeKind.CleanupFade)
            {
                continue;
            }

            if (frame.Model == null || ReferenceEquals(frame.Model, card))
            {
                return frame;
            }
        }

        return null;
    }

    private static bool HasActiveCleanupFade(NCard card)
    {
        var stack = _scopeStack;
        if (stack == null || stack.Count == 0)
        {
            return false;
        }

        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var frame = stack[i];
            if (frame.Kind == ScopeKind.CleanupFade && ReferenceEquals(frame.CardNode, card))
            {
                return true;
            }
        }

        return false;
    }

    private static ScopeFrame? FindActiveNodeScope(NCard card)
    {
        var stack = _scopeStack;
        if (stack == null || stack.Count == 0)
        {
            return null;
        }

        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var frame = stack[i];
            if (frame.Kind is ScopeKind.Suppress or ScopeKind.ProjectSelected &&
                ReferenceEquals(frame.CardNode, card))
            {
                return frame;
            }
        }

        return null;
    }

    private static bool IsEnableSignaturePrefix(CardModel __0, ref bool __result)
    {
        if (FindEffectiveScope(__0) is { } frame)
        {
            if (frame.Kind == ScopeKind.ReadRaw)
            {
                return true;
            }

            if (frame.Kind == ScopeKind.Suppress)
            {
                __result = false;
                return false;
            }
        }

        return true;
    }

    private static bool GetCurrentSignaturePrefix<TInfo>(CardModel __0, ref TInfo? __result)
        where TInfo : class
    {
        if (FindEffectiveScope(__0) is { } frame)
        {
            if (frame.Kind == ScopeKind.ReadRaw)
            {
                return true;
            }

            if (frame.Kind == ScopeKind.Suppress)
            {
                __result = null;
                return false;
            }

            if (frame.Kind == ScopeKind.ProjectSelected)
            {
                __result = frame.ProjectedInfo as TInfo;
                return false;
            }
        }

        return true;
    }

    private static bool AfterReloadPrefix(NCard __0, ref bool __result, out ReloadPatchState __state)
    {
        __state = default;
        var contract = GetActiveContract();
        if (contract == null || __0?.Model == null || !IsCardNodeReadySafe(__0))
        {
            return true;
        }

        var state = GetNodeState(__0);
        if (!ReferenceEquals(state.BoundModel, __0.Model))
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
            state.FailedExternalKey = null;
            state.BoundModel = __0.Model;
        }

        var decision = ResolveDecision(__0, __0.Model);
        if (decision.SuppressExternal)
        {
            state.FailedExternalKey = null;
            state.InAfterReload = true;
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, __0, __0.Model, null));
            __state = new ReloadPatchState(Pushed: true, TrackedAfterReload: true, Suppressed: true, decision, RawId: null, AttemptKey: null);
            return true;
        }

        var attemptKey = GetExternalAttemptKey(__0.Model, decision);
        if (!string.IsNullOrEmpty(attemptKey) &&
            string.Equals(state.FailedExternalKey, attemptKey, StringComparison.Ordinal))
        {
            __result = false;
            return false;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
            decision.ShouldRenderExternal &&
            !string.IsNullOrEmpty(decision.SelectedExternalRawId))
        {
            if (!state.InSync &&
                HasExternalLayerNodes(contract, __0) &&
                IsExternalOverlayVisible(contract, __0) &&
                !state.DisplayedFollowExternal &&
                string.Equals(state.DisplayedExternalRawId, decision.SelectedExternalRawId, StringComparison.Ordinal))
            {
                __result = true;
                return false;
            }

            var targetInfo = FindSignatureInfoObject(contract, __0.Model, decision.SelectedExternalRawId);
            if (targetInfo == null)
            {
                state.FailedExternalKey = null;
                state.InAfterReload = true;
                WarnMissingCardResourceOnce(__0.Model, decision.SelectedExternalRawId);
                EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, __0, __0.Model, null));
                __state = new ReloadPatchState(Pushed: true, TrackedAfterReload: true, Suppressed: true, decision, RawId: null, AttemptKey: null);
                return true;
            }

            state.InAfterReload = true;
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.ProjectSelected, __0, __0.Model, targetInfo));
            __state = new ReloadPatchState(Pushed: true, TrackedAfterReload: true, Suppressed: false, decision, RawId: decision.SelectedExternalRawId, AttemptKey: attemptKey);
            return true;
        }

        if (decision.Mode == CardSignatureMode.FollowExternal &&
            decision.ShouldRenderExternal &&
            !state.InSync &&
            HasExternalLayerNodes(contract, __0) &&
            IsExternalOverlayVisible(contract, __0) &&
            state.DisplayedFollowExternal &&
            string.Equals(state.DisplayedExternalRawId, ReadRawCardStatus(__0.Model).CurrentRawId, StringComparison.Ordinal))
        {
            __result = true;
            return false;
        }

        state.InAfterReload = true;
        __state = new ReloadPatchState(Pushed: false, TrackedAfterReload: true, Suppressed: false, decision, RawId: null, AttemptKey: attemptKey);
        return true;
    }

    private static void AfterReloadPostfix(NCard __0, ref ReloadPatchState __state)
    {
        PopScopeIfNeeded(ref __state.Pushed);
        ClearAfterReloadFlag(__0, ref __state.TrackedAfterReload);
        var contract = GetActiveContract();
        if (contract == null || __0?.Model == null || !IsCardNodeReadySafe(__0))
        {
            return;
        }

        var state = GetNodeState(__0);
        var hasLayers = HasExternalLayerNodes(contract, __0);
        if (__state.Suppressed)
        {
            if (hasLayers && (state.HasDisplayedExternal || IsExternalOverlayVisible(contract, __0)) && !state.InCleanup)
            {
                InvokeHideSignatureGuarded(contract, __0, state);
            }
            else if (!hasLayers)
            {
                state.DisplayedExternalRawId = null;
                state.DisplayedFollowExternal = false;
            }

            return;
        }

        if (__state.Decision.ShouldRenderExternal && hasLayers && IsExternalOverlayVisible(contract, __0))
        {
            state.DisplayedExternalRawId = __state.Decision.Mode == CardSignatureMode.SelectedExternalSignature
                ? __state.RawId
                : ReadRawCardStatus(__0.Model).CurrentRawId;
            state.DisplayedFollowExternal = __state.Decision.Mode == CardSignatureMode.FollowExternal;
            state.FailedExternalKey = null;
        }
        else if (!hasLayers || !IsExternalOverlayVisible(contract, __0))
        {
            state.DisplayedExternalRawId = null;
            state.DisplayedFollowExternal = false;
        }
    }

    private static Exception? AfterReloadFinalizer(
        Exception? __exception,
        NCard? __0,
        ref bool __result,
        ref ReloadPatchState __state)
    {
        PopScopeIfNeeded(ref __state.Pushed);
        ClearAfterReloadFlag(__0, ref __state.TrackedAfterReload);
        if (__exception == null)
        {
            return null;
        }

        var contract = GetActiveContract();
        if (contract == null)
        {
            return __exception;
        }

        if (IsContractFailureException(__exception, invokedViaReflection: false))
        {
            DegradeAtRuntime(contract.Assembly, $"初始化异画层失败：{__exception.GetBaseException().Message}");
            return __exception;
        }

        if (__0 == null)
        {
            return __exception;
        }

        __result = false;
        var attemptKey = __state.AttemptKey;
        if (string.IsNullOrEmpty(attemptKey) && __0.Model != null)
        {
            attemptKey = GetExternalAttemptKey(__0.Model, ResolveDecision(__0, __0.Model));
        }

        HandleExternalInvocationFailure(contract, __0.Model, "初始化异画层", __exception, invokedViaReflection: false);
        RecoverCardAfterExternalFailure(contract, __0, attemptKey);
        return null;
    }

    private static bool ShowSignaturePrefix(NCard __0, out ShowApplyPatchState __state) =>
        EnterShowOrApply(__0, isShow: true, out __state);

    private static bool ApplySignaturePrefix(NCard __0, out ShowApplyPatchState __state) =>
        EnterShowOrApply(__0, isShow: false, out __state);

    private static bool EnterShowOrApply(NCard? card, bool isShow, out ShowApplyPatchState state)
    {
        state = default;
        var contract = GetActiveContract();
        if (contract == null || card?.Model == null || !IsCardNodeReadySafe(card))
        {
            return true;
        }

        var nodeState = GetNodeState(card);
        if (nodeState.InCleanup)
        {
            return true;
        }

        if (FindActiveNodeScope(card) is { } outerFrame)
        {
            // Inherit the active projection/suppression scope when InvokeShowWithScope ->
            // ShowSignature -> ApplySignature runs nested on the same card node.
            var runOriginal = outerFrame.Kind != ScopeKind.Suppress;
            if (runOriginal)
            {
                nodeState.ShowApplyDepth++;
            }

            state = new ShowApplyPatchState(
                Pushed: false,
                TrackedDepth: runOriginal,
                Suppressed: outerFrame.Kind == ScopeKind.Suppress,
                InheritedFromOuter: true,
                Decision: default,
                RawId: null,
                AttemptKey: null);
            return runOriginal;
        }

        var decision = ResolveDecision(card, card.Model);
        if (decision.SuppressExternal)
        {
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, card, card.Model, null));
            state = new ShowApplyPatchState(
                Pushed: true,
                TrackedDepth: false,
                Suppressed: true,
                InheritedFromOuter: false,
                Decision: decision,
                RawId: null,
                AttemptKey: null);
            return false;
        }

        var attemptKey = GetExternalAttemptKey(card.Model, decision);
        if (!string.IsNullOrEmpty(attemptKey) &&
            string.Equals(nodeState.FailedExternalKey, attemptKey, StringComparison.Ordinal))
        {
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, card, card.Model, null));
            state = new ShowApplyPatchState(
                Pushed: true,
                TrackedDepth: false,
                Suppressed: true,
                InheritedFromOuter: false,
                Decision: decision,
                RawId: null,
                AttemptKey: attemptKey);
            return false;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
            !string.IsNullOrEmpty(decision.SelectedExternalRawId))
        {
            var targetInfo = FindSignatureInfoObject(contract, card.Model, decision.SelectedExternalRawId);
            if (targetInfo == null)
            {
                WarnMissingCardResourceOnce(card.Model, decision.SelectedExternalRawId);
                EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, card, card.Model, null));
                state = new ShowApplyPatchState(
                    Pushed: true,
                    TrackedDepth: false,
                    Suppressed: true,
                    InheritedFromOuter: false,
                    Decision: decision,
                    RawId: null,
                    AttemptKey: null);
                return false;
            }

            if (isShow &&
                nodeState.HasDisplayedExternal &&
                HasExternalLayerNodes(contract, card) &&
                (nodeState.DisplayedFollowExternal ||
                 !string.Equals(nodeState.DisplayedExternalRawId, decision.SelectedExternalRawId, StringComparison.Ordinal)))
            {
                InvokeHideSignatureGuarded(contract, card, nodeState);
            }

            nodeState.ShowApplyDepth++;
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.ProjectSelected, card, card.Model, targetInfo));
            state = new ShowApplyPatchState(
                Pushed: true,
                TrackedDepth: true,
                Suppressed: false,
                InheritedFromOuter: false,
                Decision: decision,
                RawId: decision.SelectedExternalRawId,
                AttemptKey: attemptKey);
            return true;
        }

        nodeState.ShowApplyDepth++;
        state = new ShowApplyPatchState(
            Pushed: false,
            TrackedDepth: true,
            Suppressed: false,
            InheritedFromOuter: false,
            Decision: decision,
            RawId: null,
            AttemptKey: attemptKey);
        return true;
    }

    private static void ShowSignaturePostfix(NCard __0, ref ShowApplyPatchState __state) =>
        ExitShowOrApply(__0, ref __state);

    private static void ApplySignaturePostfix(NCard __0, ref ShowApplyPatchState __state) =>
        ExitShowOrApply(__0, ref __state);

    private static void ExitShowOrApply(NCard? card, ref ShowApplyPatchState state)
    {
        PopScopeIfNeeded(ref state.Pushed);
        ReleaseShowApplyDepth(card, ref state.TrackedDepth);
        if (state.InheritedFromOuter)
        {
            return;
        }

        var contract = GetActiveContract();
        if (contract == null || card?.Model == null || !IsCardNodeReadySafe(card))
        {
            return;
        }

        var nodeState = GetNodeState(card);
        var hasLayers = HasExternalLayerNodes(contract, card);
        if (state.Suppressed)
        {
            if (hasLayers && !nodeState.InCleanup)
            {
                InvokeHideSignatureGuarded(contract, card, nodeState);
            }
            else if (!hasLayers)
            {
                nodeState.DisplayedExternalRawId = null;
                nodeState.DisplayedFollowExternal = false;
            }

            if (!nodeState.InSync)
            {
                ExternalNodeStateChangedHandler?.Invoke(card);
            }

            return;
        }

        if (state.Decision.ShouldRenderExternal && hasLayers && IsExternalOverlayVisible(contract, card))
        {
            if (!nodeState.InSync)
            {
                ReleaseNormalPresentationHandler?.Invoke(card);
            }

            nodeState.DisplayedExternalRawId = state.Decision.Mode == CardSignatureMode.SelectedExternalSignature
                ? state.RawId
                : ReadRawCardStatus(card.Model).CurrentRawId;
            nodeState.DisplayedFollowExternal = state.Decision.Mode == CardSignatureMode.FollowExternal;
            nodeState.FailedExternalKey = null;
        }
    }

    private static Exception? ShowOrApplyFinalizer(
        Exception? __exception,
        NCard? __0,
        ref ShowApplyPatchState __state)
    {
        PopScopeIfNeeded(ref __state.Pushed);
        var remainingDepth = ReleaseShowApplyDepth(__0, ref __state.TrackedDepth);
        if (__exception == null)
        {
            return null;
        }

        if (__0 != null &&
            NodeStates.TryGetValue(__0, out var nodeState) &&
            (nodeState.InAfterReload || nodeState.InSync || remainingDepth > 0))
        {
            return __exception;
        }

        var contract = GetActiveContract();
        if (contract == null)
        {
            return __exception;
        }

        if (IsContractFailureException(__exception, invokedViaReflection: false))
        {
            DegradeAtRuntime(contract.Assembly, $"显示外部异画失败：{__exception.GetBaseException().Message}");
            return __exception;
        }

        if (__0 == null)
        {
            return __exception;
        }

        var attemptKey = __state.AttemptKey;
        if (string.IsNullOrEmpty(attemptKey) && __0.Model != null)
        {
            attemptKey = GetExternalAttemptKey(__0.Model, ResolveDecision(__0, __0.Model));
        }

        HandleExternalInvocationFailure(contract, __0.Model, "显示外部异画", __exception, invokedViaReflection: false);
        RecoverCardAfterExternalFailure(contract, __0, attemptKey);
        return null;
    }

    private static void HideSignaturePrefix(NCard __0, out bool __state)
    {
        EnsureScopeStack().Add(new ScopeFrame(ScopeKind.CleanupFade, __0, __0?.Model, null));
        __state = true;
    }

    private static void HideSignaturePostfix(NCard __0, ref bool __state)
    {
        PopScopeIfNeeded(ref __state);
        if (__0 == null)
        {
            return;
        }

        var nodeState = GetNodeState(__0);
        nodeState.DisplayedExternalRawId = null;
        nodeState.DisplayedFollowExternal = false;
        if (!nodeState.InCleanup && !nodeState.InSync)
        {
            ExternalNodeStateChangedHandler?.Invoke(__0);
        }
    }

    private static Exception? HideSignatureFinalizer(Exception? __exception, ref bool __state)
    {
        PopScopeIfNeeded(ref __state);
        return __exception;
    }

    private static bool FadeDescriptionPrefix(NCard __0, out bool __state)
    {
        __state = false;
        if (__0 == null || HasActiveCleanupFade(__0))
        {
            return true;
        }

        var contract = GetActiveContract();
        if (contract == null || __0.Model == null)
        {
            return true;
        }

        if (FindActiveNodeScope(__0) is { } activeFrame)
        {
            return activeFrame.Kind != ScopeKind.Suppress;
        }

        var decision = ResolveDecision(__0, __0.Model);
        if (decision.SuppressExternal || HasFailedExternalAttempt(__0, __0.Model, decision))
        {
            return false;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
            !string.IsNullOrEmpty(decision.SelectedExternalRawId) &&
            FindSignatureInfoObject(contract, __0.Model, decision.SelectedExternalRawId) is { } targetInfo)
        {
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.ProjectSelected, __0, __0.Model, targetInfo));
            __state = true;
        }

        return true;
    }

    private static Exception? FadeDescriptionFinalizer(Exception? __exception, ref bool __state)
    {
        PopScopeIfNeeded(ref __state);
        return __exception;
    }

    private static void VerifyPrefix(NCardHolder __0, out bool __state)
    {
        __state = false;
        var contract = GetActiveContract();
        var cardNode = __0 == null ? null : TryGetHolderCardNode(__0);
        if (contract == null || cardNode?.Model == null)
        {
            return;
        }

        var decision = ResolveDecision(cardNode, cardNode.Model);
        if (decision.SuppressExternal || HasFailedExternalAttempt(cardNode, cardNode.Model, decision))
        {
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.Suppress, cardNode, cardNode.Model, null));
            __state = true;
            return;
        }

        if (decision.Mode == CardSignatureMode.SelectedExternalSignature &&
            !string.IsNullOrEmpty(decision.SelectedExternalRawId) &&
            FindSignatureInfoObject(contract, cardNode.Model, decision.SelectedExternalRawId) is { } targetInfo)
        {
            EnsureScopeStack().Add(new ScopeFrame(ScopeKind.ProjectSelected, cardNode, cardNode.Model, targetInfo));
            __state = true;
        }
    }

    private static Exception? VerifyFinalizer(Exception? __exception, ref bool __state)
    {
        PopScopeIfNeeded(ref __state);
        return __exception;
    }

    private static void AddSignatureByCardIdPostfix(ModelId __0, object? __1)
    {
        var contract = GetActiveContract();
        if (contract != null && __1 != null)
        {
            try
            {
                var hasMetadataAttribution =
                    __1.GetType().Assembly != contract.Assembly ||
                    ReadDelegateDeclaringAssembly(contract, contract.ReadInfoName(__1)) != null ||
                    ReadDelegateDeclaringAssembly(contract, contract.ReadInfoDescription(__1)) != null;
                if (!hasMetadataAttribution)
                {
                    var rawId = ReadInfoId(contract, __1);
                    var modelId = __0.ToString();
                    if (!string.IsNullOrWhiteSpace(rawId) &&
                        !string.IsNullOrWhiteSpace(modelId) &&
                        FindCallerAssemblyFromStack(contract.Assembly) is { } callerAssembly)
                    {
                        lock (Sync)
                        {
                            LateRegisteredAssemblies[(modelId, rawId)] = callerAssembly;
                        }
                    }
                }
            }
            catch
            {
                // Keep signature registration non-throwing.
            }
        }

        ScheduleDeferredCatalogSync();
    }

    private static Assembly? FindCallerAssemblyFromStack(Assembly contractAssembly)
    {
        var frames = new StackTrace(skipFrames: 1, fNeedFileInfo: false).GetFrames();
        foreach (var frame in frames)
        {
            var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            if (assembly != null && !IsInfrastructureOrGameAssembly(assembly, contractAssembly))
            {
                return assembly;
            }
        }

        return null;
    }

    private static void BatchSignatureNodeChangedPostfix() => ExternalRegistryChangedHandler?.Invoke();

    private static NCard? TryGetHolderCardNode(NCardHolder holder)
    {
        try
        {
            if (HolderCardNodeProperty?.GetValue(holder) is NCard propertyCard)
            {
                return propertyCard;
            }

            if (HolderCardNodeField?.GetValue(holder) is NCard fieldCard)
            {
                return fieldCard;
            }
        }
        catch
        {
            // Ignore uninitialized fake/pooled holder reads.
        }

        return null;
    }

    private static void PopScopeIfNeeded(ref bool pushed)
    {
        if (!pushed)
        {
            return;
        }

        pushed = false;
        var stack = _scopeStack;
        if (stack != null && stack.Count > 0)
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private static Type[] GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type != null).Cast<Type>().ToArray();
        }
    }

    private enum ScopeKind
    {
        ReadRaw,
        Suppress,
        ProjectSelected,
        CleanupFade
    }

    private readonly record struct ScopeFrame(
        ScopeKind Kind,
        NCard? CardNode,
        CardModel? Model,
        object? ProjectedInfo);

    private struct ReloadPatchState
    {
        public bool Pushed;
        public bool TrackedAfterReload;
        public bool Suppressed;
        public CardVisualDecision Decision;
        public string? RawId;
        public string? AttemptKey;

        public ReloadPatchState(
            bool Pushed,
            bool TrackedAfterReload,
            bool Suppressed,
            CardVisualDecision Decision,
            string? RawId,
            string? AttemptKey)
        {
            this.Pushed = Pushed;
            this.TrackedAfterReload = TrackedAfterReload;
            this.Suppressed = Suppressed;
            this.Decision = Decision;
            this.RawId = RawId;
            this.AttemptKey = AttemptKey;
        }
    }

    private struct ShowApplyPatchState
    {
        public bool Pushed;
        public bool TrackedDepth;
        public bool Suppressed;
        public bool InheritedFromOuter;
        public CardVisualDecision Decision;
        public string? RawId;
        public string? AttemptKey;

        public ShowApplyPatchState(
            bool Pushed,
            bool TrackedDepth,
            bool Suppressed,
            bool InheritedFromOuter,
            CardVisualDecision Decision,
            string? RawId,
            string? AttemptKey)
        {
            this.Pushed = Pushed;
            this.TrackedDepth = TrackedDepth;
            this.Suppressed = Suppressed;
            this.InheritedFromOuter = InheritedFromOuter;
            this.Decision = Decision;
            this.RawId = RawId;
            this.AttemptKey = AttemptKey;
        }
    }

    private sealed class NodeSignatureState
    {
        public CardModel? BoundModel { get; set; }
        public string? DisplayedExternalRawId { get; set; }
        public bool DisplayedFollowExternal { get; set; }
        public bool HasDisplayedExternal => DisplayedFollowExternal || !string.IsNullOrEmpty(DisplayedExternalRawId);
        public string? FailedExternalKey { get; set; }
        public bool InCleanup { get; set; }
        public bool InSync { get; set; }
        public bool InAfterReload { get; set; }
        public int ShowApplyDepth { get; set; }
        public NodePreviewOverride? PreviewOverride { get; set; }
    }

    private sealed class SignatureLibContract
    {
        private const BindingFlags AllStatic =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public Assembly Assembly { get; }
        public MethodInfo HasSignatureMethod { get; }
        public MethodInfo IsEnableSignatureMethod { get; }
        public MethodInfo GetCurrentSignatureMethod { get; }
        public MethodInfo GetSignatureInfosMethod { get; }
        public MethodInfo AddSignatureByCardIdMethod { get; }
        public MethodInfo AfterReloadMethod { get; }
        public MethodInfo ShowSignatureMethod { get; }
        public MethodInfo ApplySignatureMethod { get; }
        public MethodInfo HideSignatureMethod { get; }
        public MethodInfo SignatureImgMethod { get; }
        public MethodInfo FadeDescriptionMethod { get; }
        public MethodInfo VerifyMethod { get; }
        public MethodInfo? SwitchCardNodeSignatureMethod { get; }
        public MethodInfo? ApplyCardNodeSignatureMethod { get; }

        private readonly FieldInfo? _idField;
        private readonly PropertyInfo? _idProperty;
        private readonly FieldInfo? _nameField;
        private readonly PropertyInfo? _nameProperty;
        private readonly FieldInfo? _descriptionField;
        private readonly PropertyInfo? _descriptionProperty;
        private readonly FieldInfo? _imgField;
        private readonly PropertyInfo? _imgProperty;
        private readonly PropertyInfo? _visibleProperty;

        private SignatureLibContract(
            Assembly assembly,
            MethodInfo hasSignature,
            MethodInfo isEnableSignature,
            MethodInfo getCurrentSignature,
            MethodInfo getSignatureInfos,
            MethodInfo addSignatureByCardId,
            MethodInfo afterReload,
            MethodInfo showSignature,
            MethodInfo applySignature,
            MethodInfo hideSignature,
            MethodInfo signatureImg,
            MethodInfo fadeDescription,
            MethodInfo verify,
            MethodInfo? switchCardNodeSignature,
            MethodInfo? applyCardNodeSignature,
            FieldInfo? idField,
            PropertyInfo? idProperty,
            FieldInfo? nameField,
            PropertyInfo? nameProperty,
            FieldInfo? descriptionField,
            PropertyInfo? descriptionProperty,
            FieldInfo? imgField,
            PropertyInfo? imgProperty,
            PropertyInfo? visibleProperty)
        {
            Assembly = assembly;
            HasSignatureMethod = hasSignature;
            IsEnableSignatureMethod = isEnableSignature;
            GetCurrentSignatureMethod = getCurrentSignature;
            GetSignatureInfosMethod = getSignatureInfos;
            AddSignatureByCardIdMethod = addSignatureByCardId;
            AfterReloadMethod = afterReload;
            ShowSignatureMethod = showSignature;
            ApplySignatureMethod = applySignature;
            HideSignatureMethod = hideSignature;
            SignatureImgMethod = signatureImg;
            FadeDescriptionMethod = fadeDescription;
            VerifyMethod = verify;
            SwitchCardNodeSignatureMethod = switchCardNodeSignature;
            ApplyCardNodeSignatureMethod = applyCardNodeSignature;
            _idField = idField;
            _idProperty = idProperty;
            _nameField = nameField;
            _nameProperty = nameProperty;
            _descriptionField = descriptionField;
            _descriptionProperty = descriptionProperty;
            _imgField = imgField;
            _imgProperty = imgProperty;
            _visibleProperty = visibleProperty;
        }

        public bool HasSignature(CardModel card) =>
            HasSignatureMethod.Invoke(null, [card]) is true;

        public bool IsEnableSignature(CardModel card) =>
            IsEnableSignatureMethod.Invoke(null, [card]) is true;

        public object? GetCurrentSignatureObject(CardModel card) =>
            GetCurrentSignatureMethod.Invoke(null, [card]);

        public IReadOnlyList<object> GetSignatureInfos(CardModel card)
        {
            if (GetSignatureInfosMethod.Invoke(null, [card]) is not System.Collections.IEnumerable enumerable)
            {
                return [];
            }

            var items = new List<object>();
            foreach (var item in enumerable)
            {
                if (item != null)
                {
                    items.Add(item);
                }
            }

            return items;
        }

        public bool AfterReload(NCard card) => AfterReloadMethod.Invoke(null, [card]) is true;

        public void ShowSignature(NCard card) => ShowSignatureMethod.Invoke(null, [card]);

        public void HideSignature(NCard card) => HideSignatureMethod.Invoke(null, [card]);

        public object? GetSignatureImgNode(NCard card) => SignatureImgMethod.Invoke(null, [card]);

        public bool IsSignatureImgVisible(NCard card)
        {
            var node = GetSignatureImgNode(card);
            if (node == null)
            {
                return false;
            }

            if (node is CanvasItem canvasItem)
            {
                return GodotObject.IsInstanceValid(canvasItem) && canvasItem.Visible;
            }

            return _visibleProperty?.GetValue(node) is true;
        }

        public string? ReadInfoId(object info) =>
            _idField != null
                ? _idField.GetValue(info) as string
                : _idProperty?.GetValue(info) as string;

        public object? ReadInfoName(object info) =>
            _nameField != null
                ? _nameField.GetValue(info)
                : _nameProperty?.GetValue(info);

        public object? ReadInfoDescription(object info) =>
            _descriptionField != null
                ? _descriptionField.GetValue(info)
                : _descriptionProperty?.GetValue(info);

        public string? ReadInfoImg(object info) =>
            _imgField != null
                ? _imgField.GetValue(info) as string
                : _imgProperty?.GetValue(info) as string;

        public static bool TryDiscover(
            Assembly assembly,
            IReadOnlyCollection<Type> types,
            out SignatureLibContract? contract,
            out string? failureReason)
        {
            contract = null;
            failureReason = null;

            var hasSigPeek = FindMethods(types, "HasSignature", p => p.Length == 1 && Accepts<CardModel>(p[0].ParameterType), typeof(bool));
            var isEnablePeek = FindMethods(types, "IsEnableSignature", p => p.Length == 1 && Accepts<CardModel>(p[0].ParameterType), typeof(bool));
            var afterReloadPeek = FindMethods(types, "AfterReload", p => p.Length == 1 && Accepts<NCard>(p[0].ParameterType), typeof(bool));
            var showSigPeek = FindMethods(types, "ShowSignature", p => p.Length == 1 && Accepts<NCard>(p[0].ParameterType), typeof(void));

            var looksLikeSignatureSystem =
                hasSigPeek.Count > 0 ||
                isEnablePeek.Count > 0 ||
                (afterReloadPeek.Count > 0 && showSigPeek.Count > 0);
            if (!looksLikeSignatureSystem)
            {
                return false;
            }

            if (!TrySinglePublicMethod(hasSigPeek, "HasSignature(CardModel):bool", out var hasSignature, out failureReason) ||
                !TrySinglePublicMethod(isEnablePeek, "IsEnableSignature(CardModel):bool", out var isEnableSignature, out failureReason))
            {
                return false;
            }

            var getCurrentCandidates = FindMethods(
                types,
                "GetCurrentSignature",
                p => p.Length == 1 && Accepts<CardModel>(p[0].ParameterType),
                returnType: null,
                predicate: m => m.IsPublic && !m.ReturnType.IsValueType && m.ReturnType != typeof(void));
            if (!TrySinglePublicMethod(getCurrentCandidates, "GetCurrentSignature(CardModel):SignatureInfo", out var getCurrentSignature, out failureReason))
            {
                return false;
            }

            var infoType = getCurrentSignature!.ReturnType;
            var getInfosCandidates = FindMethods(
                types,
                "GetSignatureInfos",
                p => p.Length == 1 && Accepts<CardModel>(p[0].ParameterType),
                returnType: null,
                predicate: m => m.IsPublic && IsEnumerableOf(m.ReturnType, infoType));
            if (!TrySinglePublicMethod(getInfosCandidates, $"GetSignatureInfos(CardModel):IEnumerable<{infoType.Name}>", out var getSignatureInfos, out failureReason))
            {
                return false;
            }

            var addByIdCandidates = FindMethods(
                types,
                "AddSignatureByCardId",
                p => p.Length == 2 && Accepts<ModelId>(p[0].ParameterType) && infoType.IsAssignableFrom(p[1].ParameterType),
                returnType: null,
                predicate: m => m.IsPublic);
            if (!TrySinglePublicMethod(addByIdCandidates, $"AddSignatureByCardId(ModelId, {infoType.Name})", out var addSignatureByCardId, out failureReason))
            {
                return false;
            }

            if (hasSignature!.DeclaringType != isEnableSignature!.DeclaringType ||
                hasSignature.DeclaringType != getCurrentSignature.DeclaringType ||
                hasSignature.DeclaringType != getSignatureInfos!.DeclaringType ||
                hasSignature.DeclaringType != addSignatureByCardId!.DeclaringType)
            {
                failureReason = "异画管理器静态方法不在同一个闭合同型声明类型上";
                return false;
            }

            var idField = infoType.GetField("Id", BindingFlags.Instance | BindingFlags.Public);
            var idProperty = idField == null
                ? infoType.GetProperty("Id", BindingFlags.Instance | BindingFlags.Public)
                : null;
            if (!((idField != null && idField.FieldType == typeof(string)) ||
                  (idProperty != null && idProperty.CanRead && idProperty.PropertyType == typeof(string))))
            {
                failureReason = $"{infoType.Name} 缺少可读的 string Id 成员";
                return false;
            }

            var nameField = infoType.GetField("Name", BindingFlags.Instance | BindingFlags.Public);
            var nameProperty = nameField == null
                ? infoType.GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)
                : null;
            if (nameProperty != null && !nameProperty.CanRead)
            {
                nameProperty = null;
            }

            var descriptionField = infoType.GetField("Description", BindingFlags.Instance | BindingFlags.Public);
            var descriptionProperty = descriptionField == null
                ? infoType.GetProperty("Description", BindingFlags.Instance | BindingFlags.Public)
                : null;
            if (descriptionProperty != null && !descriptionProperty.CanRead)
            {
                descriptionProperty = null;
            }

            var imgField = infoType.GetField("Img", BindingFlags.Instance | BindingFlags.Public);
            if (imgField != null && imgField.FieldType != typeof(string))
            {
                imgField = null;
            }

            var imgProperty = imgField == null
                ? infoType.GetProperty("Img", BindingFlags.Instance | BindingFlags.Public)
                : null;
            if (imgProperty != null && (!imgProperty.CanRead || imgProperty.PropertyType != typeof(string)))
            {
                imgProperty = null;
            }

            if (!TrySinglePublicMethod(afterReloadPeek, "AfterReload(NCard):bool", out var afterReload, out failureReason) ||
                !TrySinglePublicMethod(showSigPeek, "ShowSignature(NCard):void", out var showSignature, out failureReason))
            {
                return false;
            }

            var applyCandidates = FindMethods(types, "ApplySignature", p => p.Length == 1 && Accepts<NCard>(p[0].ParameterType), typeof(void), m => m.IsPublic);
            var hideCandidates = FindMethods(types, "HideSignature", p => p.Length == 1 && Accepts<NCard>(p[0].ParameterType), typeof(void), m => m.IsPublic);
            var sigImgCandidates = FindMethods(
                types,
                "SignatureImg",
                p => p.Length == 1 && Accepts<NCard>(p[0].ParameterType),
                returnType: null,
                predicate: m => m.IsPublic && m.ReturnType != typeof(void));
            var fadeCandidates = FindMethods(
                types,
                "FadeDescription",
                p => p.Length == 4 &&
                     Accepts<NCard>(p[0].ParameterType) &&
                     p[1].ParameterType == typeof(float) &&
                     p[2].ParameterType == typeof(float?) &&
                     p[3].ParameterType == typeof(bool),
                typeof(void),
                m => m.IsPublic);
            var verifyCandidates = FindMethods(
                types,
                "Verify",
                p => p.Length == 2 &&
                     Accepts<NCardHolder>(p[0].ParameterType) &&
                     p[1].ParameterType == typeof(bool).MakeByRefType(),
                typeof(bool),
                m => m.IsPublic);

            if (!TrySinglePublicMethod(applyCandidates, "ApplySignature(NCard):void", out var applySignature, out failureReason) ||
                !TrySinglePublicMethod(hideCandidates, "HideSignature(NCard):void", out var hideSignature, out failureReason) ||
                !TrySinglePublicMethod(sigImgCandidates, "SignatureImg(NCard)", out var signatureImg, out failureReason) ||
                !TrySinglePublicMethod(fadeCandidates, "FadeDescription(NCard, float, float?, bool):void", out var fadeDescription, out failureReason) ||
                !TrySinglePublicMethod(verifyCandidates, "Verify(NCardHolder, out bool):bool", out var verify, out failureReason))
            {
                return false;
            }

            if (afterReload!.DeclaringType != showSignature!.DeclaringType ||
                afterReload.DeclaringType != applySignature!.DeclaringType ||
                afterReload.DeclaringType != hideSignature!.DeclaringType ||
                afterReload.DeclaringType != signatureImg!.DeclaringType ||
                afterReload.DeclaringType != fadeDescription!.DeclaringType)
            {
                failureReason = "NCardHelper 静态方法不在同一个闭合同型声明类型上";
                return false;
            }

            var visibleProperty = signatureImg.ReturnType.GetProperty("Visible", BindingFlags.Instance | BindingFlags.Public);
            if (!typeof(CanvasItem).IsAssignableFrom(signatureImg.ReturnType) &&
                visibleProperty?.PropertyType != typeof(bool))
            {
                failureReason = $"SignatureImg(NCard) 返回类型 {signatureImg.ReturnType.Name} 不提供可见性状态";
                return false;
            }

            var switchCandidates = FindMethods(
                types,
                "SwitchCardNodeSignature",
                p => p.Length == 3 &&
                     p[0].ParameterType == typeof(Func<NCard, bool>) &&
                     p[1].ParameterType == typeof(bool) &&
                     typeof(Node).IsAssignableFrom(p[2].ParameterType),
                typeof(void),
                m => m.IsPublic);
            var applyNodeCandidates = FindMethods(
                types,
                "ApplyCardNodeSignature",
                p => p.Length == 2 &&
                     p[0].ParameterType == typeof(Func<NCard, bool>) &&
                     typeof(Node).IsAssignableFrom(p[1].ParameterType),
                typeof(void),
                m => m.IsPublic);

            contract = new SignatureLibContract(
                assembly,
                hasSignature!,
                isEnableSignature!,
                getCurrentSignature!,
                getSignatureInfos!,
                addSignatureByCardId!,
                afterReload!,
                showSignature!,
                applySignature!,
                hideSignature!,
                signatureImg!,
                fadeDescription!,
                verify!,
                switchCandidates.Count == 1 ? switchCandidates[0] : null,
                applyNodeCandidates.Count == 1 ? applyNodeCandidates[0] : null,
                idField,
                idProperty,
                nameField,
                nameProperty,
                descriptionField,
                descriptionProperty,
                imgField,
                imgProperty,
                visibleProperty);
            return true;
        }

        private static List<MethodInfo> FindMethods(
            IReadOnlyCollection<Type> types,
            string methodName,
            Func<ParameterInfo[], bool> parameterMatcher,
            Type? returnType,
            Func<MethodInfo, bool>? predicate = null)
        {
            var results = new List<MethodInfo>();
            foreach (var type in types)
            {
                foreach (var method in type.GetMethods(AllStatic))
                {
                    if (!method.Name.Equals(methodName, StringComparison.Ordinal) ||
                        method.IsGenericMethodDefinition ||
                        (returnType != null && method.ReturnType != returnType) ||
                        !parameterMatcher(method.GetParameters()) ||
                        (predicate != null && !predicate(method)))
                    {
                        continue;
                    }

                    results.Add(method);
                }
            }

            return results;
        }

        private static bool TrySinglePublicMethod(
            List<MethodInfo> candidates,
            string contractDescription,
            out MethodInfo? method,
            out string? failureReason)
        {
            var publicCandidates = candidates.Where(candidate => candidate.IsPublic).ToList();
            if (publicCandidates.Count == 1)
            {
                method = publicCandidates[0];
                failureReason = null;
                return true;
            }

            method = null;
            failureReason = publicCandidates.Count == 0
                ? $"缺少必需公开成员 {contractDescription}"
                : $"存在多个歧义成员 {contractDescription}（数量={publicCandidates.Count}）";
            return false;
        }

        private static bool Accepts<TTarget>(Type parameterType) =>
            parameterType == typeof(TTarget) || parameterType.IsAssignableFrom(typeof(TTarget));

        private static bool IsEnumerableOf(Type type, Type elementType)
        {
            if (type.IsGenericType &&
                typeof(IEnumerable<>).MakeGenericType(elementType).IsAssignableFrom(type))
            {
                return true;
            }

            return type.GetInterfaces().Any(@interface =>
                @interface.IsGenericType &&
                @interface.GetGenericTypeDefinition() == typeof(IEnumerable<>) &&
                elementType.IsAssignableFrom(@interface.GetGenericArguments()[0]));
        }
    }
}
