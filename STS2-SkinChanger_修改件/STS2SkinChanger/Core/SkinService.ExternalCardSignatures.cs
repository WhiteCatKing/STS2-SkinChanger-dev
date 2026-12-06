using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using STS2SkinChanger.Catalog;
using System.Runtime.CompilerServices;
using System.Text;

namespace STS2SkinChanger.Core;

internal static partial class SkinService
{
    private static string _lastExternalSignatureFingerprint = string.Empty;
    private static SkinCatalog? _lastExternalSignatureCatalog;

    public static int CardCatalogGeneration { get; private set; }

    internal static Action<IReadOnlySet<string>?>? CardCatalogRefreshedHandler { get; set; }

    internal static void WireExternalSignatureBridge()
    {
        SignatureCardPresentation.DecisionResolver = ResolveCardVisualDecisionForBridge;
        SignatureCardPresentation.ExternalRegistryChangedHandler = OnExternalSignatureRegistryOrNodesChanged;
    }

    public static bool RefreshExternalCardSignatures(IEnumerable<CardModel>? cardsOverride = null)
    {
        WireExternalSignatureBridge();
        var cards = cardsOverride ?? TryGetAllModelDbCards();
        var snapshot = SignatureCardPresentation.IsActive
            ? SignatureCardPresentation.CaptureCatalogSnapshot(cards)
            : [];
        var fingerprint = ComputeExternalSignatureFingerprint(snapshot);

        HashSet<string>? changedGroupIds = null;
        lock (Sync)
        {
            if (Catalog == null)
            {
                return false;
            }

            if (string.Equals(fingerprint, _lastExternalSignatureFingerprint, StringComparison.Ordinal) &&
                (ReferenceEquals(Catalog, _lastExternalSignatureCatalog) ||
                 (snapshot.Count == 0 &&
                  !Catalog.CardGroups.Any(group => group.Options.Any(option => option.IsExternalSignature)))))
            {
                _lastExternalSignatureCatalog = Catalog;
                return false;
            }

            var beforeSignatureGroups = CaptureExternalGroupSignaturesLocked();
            Catalog.ReplaceExternalCardSignatureOptions(snapshot);
            _cardLookupCache = new ConditionalWeakTable<CardModel, CardLookup>();
            CardCoverageCache.Clear();
            _lastExternalSignatureCatalog = Catalog;
            _lastExternalSignatureFingerprint = fingerprint;
            CardCatalogGeneration++;
            var afterSignatureGroups = CaptureExternalGroupSignaturesLocked();
            changedGroupIds = CollectChangedExternalGroupIds(beforeSignatureGroups, afterSignatureGroups);
        }

        ModLog.Info(
            $"已同步外部异画目录快照：异画来源={snapshot.Count}，目录代次={CardCatalogGeneration}。");
        CardCatalogRefreshedHandler?.Invoke(changedGroupIds);
        return true;
    }

    internal static CardVisualDecision ResolveCardVisualDecision(CardModel card, NCard? node = null)
    {
        WireExternalSignatureBridge();
        return ResolveCardVisualDecisionForBridge(node, card);
    }

    internal static string GetCardRenderRefreshKey(CardModel card, NCard? node = null) =>
        ResolveCardVisualDecision(card, node).RenderRefreshKey;

    internal static string GetCardLibraryRefreshKey(CardModel card, NCard? node = null)
    {
        var selection = GetEffectiveCardSelection(card);
        if (!SignatureCardPresentation.IsActive)
        {
            return selection;
        }

        return selection + "\n" + ResolveCardVisualDecision(card, node).RenderRefreshKey;
    }

    internal static bool IsCardExternalSignatureDisabledByLib(CardModel card, NCard? node = null) =>
        ResolveCardVisualDecision(card, node).IsSelectedExternalDisabled;

    internal static void SetInspectNodePreview(NCard node, string cardId, string optionId) =>
        SignatureCardPresentation.SetInspectNodePreview(node, cardId, optionId);

    internal static void ClearInspectNodePreview(NCard node) =>
        SignatureCardPresentation.ClearInspectNodePreview(node);

    private static CardVisualDecision ResolveCardVisualDecisionForBridge(NCard? node, CardModel card)
    {
        var externalStatus = SignatureCardPresentation.ReadRawCardStatus(card);
        var nodePreview = SignatureCardPresentation.GetInspectNodePreview(node, card);

        string effectiveIndividual;
        bool hasOptionForIndividual;
        CardPriorityCategoryInput[] priorityInputs;

        lock (Sync)
        {
            if (Catalog == null)
            {
                return new CardVisualDecision(
                    CardSignatureMode.FollowExternal,
                    SkinCatalog.BaseOptionId,
                    null,
                    externalStatus.Enabled,
                    externalStatus.HasCurrent);
            }

            var lookup = GetCardLookup(card);
            var key = IndividualCardSelectionKey(card);
            effectiveIndividual = nodePreview is { } preview
                ? preview.OptionId
                : CardPreviewSelections.TryGetValue(key, out var previewSelection)
                    ? previewSelection
                    : Config.Selections.GetValueOrDefault(key, InheritCardSelectionId);
            hasOptionForIndividual = !string.IsNullOrWhiteSpace(effectiveIndividual) &&
                                     !effectiveIndividual.Equals(InheritCardSelectionId, StringComparison.OrdinalIgnoreCase) &&
                                     !effectiveIndividual.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
                                     lookup.OptionsById.ContainsKey(effectiveIndividual);

            priorityInputs = lookup.PriorityGroups
                .Select(group =>
                {
                    var groupEntries = GetCardPriorityEntriesInternal(group);
                    return new CardPriorityCategoryInput(
                        group.Id,
                        groupEntries,
                        IsCategoryExplicitAllOriginalEffectiveLocked(group.Id, groupEntries));
                })
                .ToArray();

            var localDecision = SignatureCardPresentation.EvaluateArbitration(
                effectiveIndividual,
                optionId => lookup.OptionsById.ContainsKey(optionId),
                priorityInputs,
                externalStatus.Enabled,
                externalStatus.HasCurrent);
            return localDecision;
        }
    }

    private static void MigrateCardAllOriginalIntentLocked()
    {
        if (Config.CardAllOriginalIntentVersion >= 1 || Catalog == null)
        {
            return;
        }

        foreach (var group in Catalog.CardGroups)
        {
            var activePresetName = GetActiveCardSkinPreset(group.Id);
            var activePresetIsAllOriginal = !string.IsNullOrWhiteSpace(activePresetName) &&
                Config.CardSkinPresets.Any(preset =>
                    string.Equals(preset.CategoryId, group.Id, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(preset.Name, activePresetName, StringComparison.OrdinalIgnoreCase) &&
                    preset.AllOriginal);
            if (activePresetIsAllOriginal)
            {
                SetCategoryExplicitAllOriginalLocked(group.Id, true);
                continue;
            }

            if (Config.CardSkinPriorities.TryGetValue(group.Id, out var entries) && entries.Count > 0)
            {
                if (entries.All(entry => !entry.Enabled))
                {
                    SetCategoryExplicitAllOriginalLocked(group.Id, true);
                }

                continue;
            }

            if (Config.Selections.TryGetValue(CardSelectionKey(group.Id), out var legacySelection) &&
                legacySelection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                SetCategoryExplicitAllOriginalLocked(group.Id, true);
            }
        }

        foreach (var pair in Config.CardSkinPriorities)
        {
            if (pair.Value.Count > 0 && pair.Value.All(entry => !entry.Enabled))
            {
                SetCategoryExplicitAllOriginalLocked(pair.Key, true);
            }
        }

        Config.CardAllOriginalIntentVersion = 1;
    }

    internal static bool IsCategoryExplicitAllOriginal(string groupId)
    {
        lock (Sync)
        {
            return IsCategoryExplicitAllOriginalLocked(groupId);
        }
    }

    private static bool IsCategoryExplicitAllOriginalEffectiveLocked(
        string groupId,
        IReadOnlyList<CardSkinPriorityEntry> entries) =>
        IsCategoryExplicitAllOriginalLocked(groupId) ||
        (Config.CardAllOriginalIntentVersion < 1 &&
         entries.Count > 0 &&
         entries.All(entry => !entry.Enabled) &&
         entries.Any(entry => !SignatureCardPresentation.IsExternalSignatureOptionId(entry.OptionId)));

    private static bool IsCategoryExplicitAllOriginalLocked(string groupId) =>
        !string.IsNullOrWhiteSpace(groupId) &&
        Config.CardExplicitAllOriginalGroups.Contains(groupId, StringComparer.OrdinalIgnoreCase);

    private static void SetCategoryExplicitAllOriginalLocked(string groupId, bool explicitAllOriginal)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return;
        }

        var existingIndex = Config.CardExplicitAllOriginalGroups.FindIndex(candidate =>
            candidate.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        if (explicitAllOriginal)
        {
            if (existingIndex < 0)
            {
                Config.CardExplicitAllOriginalGroups.Add(groupId.Trim().ToLowerInvariant());
            }
        }
        else if (existingIndex >= 0)
        {
            Config.CardExplicitAllOriginalGroups.RemoveAt(existingIndex);
        }
    }

    private static void OnExternalSignatureRegistryOrNodesChanged()
    {
        if (!RefreshExternalCardSignatures())
        {
            CardCatalogRefreshedHandler?.Invoke(null);
        }
    }

    private static IEnumerable<CardModel> TryGetAllModelDbCards()
    {
        try
        {
            return ModelDb.AllCards;
        }
        catch
        {
            return [];
        }
    }

    private static string ComputeExternalSignatureFingerprint(
        IReadOnlyList<ExternalSignatureCatalogEntry> snapshot)
    {
        if (snapshot.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var entry in snapshot)
        {
            builder.Append(entry.OptionId)
                .Append('|')
                .Append(entry.DisplayName)
                .Append('\n');
            foreach (var model in entry.CoveredModelNames.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append("  ")
                    .Append(model.Key)
                    .Append('=')
                    .Append(model.Value)
                    .Append('\n');
            }
        }

        return builder.ToString();
    }

    private static Dictionary<string, string> CaptureExternalGroupSignaturesLocked()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Catalog == null)
        {
            return result;
        }

        foreach (var group in Catalog.CardGroups)
        {
            var externalOptions = group.Options
                .Where(option => option.IsExternalSignature)
                .OrderBy(option => option.Id, StringComparer.Ordinal)
                .ToArray();
            if (externalOptions.Length == 0)
            {
                continue;
            }

            var builder = new StringBuilder();
            foreach (var option in externalOptions)
            {
                builder.Append(option.Id).Append('|').Append(option.Name).Append('\n');
                foreach (var pair in option.ExternalSignatureModelNames.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                {
                    builder.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
                }
            }

            result[group.Id] = builder.ToString();
        }

        return result;
    }

    private static HashSet<string> CollectChangedExternalGroupIds(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after)
    {
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var hasBefore = before.TryGetValue(key, out var beforeVal);
            var hasAfter = after.TryGetValue(key, out var afterVal);
            if (hasBefore != hasAfter || !string.Equals(beforeVal, afterVal, StringComparison.Ordinal))
            {
                changed.Add(key);
            }
        }

        return changed;
    }
}
