using Godot;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal sealed record CardIndividualPriorityOptionState(
    string OptionId,
    string Name,
    bool Enabled,
    int ColorIndex,
    bool IsCurrent);

internal static partial class SkinService
{
    public static bool IsCardPriorityLocked(CardModel card)
    {
        lock (Sync)
        {
            return CardIndividualPriorityPolicy.IsLocked(
                Config.IndividualCardPriorityLocks,
                IndividualCardSelectionKey(card));
        }
    }

    public static bool SetCardPriorityLocked(CardModel card, bool locked)
    {
        lock (Sync)
        {
            var key = IndividualCardSelectionKey(card);
            var previousLocked = CardIndividualPriorityPolicy.IsLocked(Config.IndividualCardPriorityLocks, key);
            if (previousLocked == locked)
            {
                LastError = null;
                return true;
            }

            CardIndividualPriorityPolicy.SetLocked(Config.IndividualCardPriorityLocks, key, locked);
            try
            {
                Config.Save(ConfigPath);
                LastError = null;
                return true;
            }
            catch (Exception exception)
            {
                CardIndividualPriorityPolicy.SetLocked(Config.IndividualCardPriorityLocks, key, previousLocked);
                LastError = exception.Message;
                ModLog.Error($"更新单卡 {card.Id} 优先级锁定状态失败：{exception}");
                return false;
            }
        }
    }

    public static bool HasIndividualCardPriority(CardModel card)
    {
        lock (Sync)
        {
            return Config.IndividualCardSkinPriorities.TryGetValue(
                IndividualCardSelectionKey(card),
                out var entries) && entries.Count > 0;
        }
    }

    public static IReadOnlyList<CardIndividualPriorityOptionState> GetIndividualCardPriorityOptions(CardModel card)
    {
        lock (Sync)
        {
            var lookup = GetCardLookup(card);
            if (lookup.Group == null || lookup.Options.Count == 0)
            {
                return [];
            }

            var entries = GetEffectiveIndividualCardPriorityEntriesLocked(card, lookup);
            var current = GetEffectiveCardSelection(card, lookup);
            var globallyEnabled = GetGloballyEnabledCardOptionIdsLocked(lookup);
            var groupColorOrder = GetCardPriorityEntriesInternal(lookup.Group)
                .Select((entry, index) => (entry.OptionId, index))
                .ToDictionary(pair => pair.OptionId, pair => pair.index, StringComparer.OrdinalIgnoreCase);

            var result = new List<CardIndividualPriorityOptionState>(entries.Count);
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (!lookup.OptionsById.TryGetValue(entry.OptionId, out var optionLookup))
                {
                    continue;
                }

                var colorIndex = groupColorOrder.TryGetValue(entry.OptionId, out var mappedColor)
                    ? mappedColor
                    : index;
                result.Add(new CardIndividualPriorityOptionState(
                    optionLookup.Option.Id,
                    optionLookup.Option.Name,
                    globallyEnabled.Contains(optionLookup.Option.Id),
                    colorIndex,
                    optionLookup.Option.Id.Equals(current, StringComparison.OrdinalIgnoreCase)));
            }

            return result;
        }
    }

    public static bool MoveIndividualCardPriority(CardModel card, string optionId, int offset)
    {
        lock (Sync)
        {
            var lookup = GetCardLookup(card);
            if (lookup.Group == null || !lookup.OptionsById.ContainsKey(optionId))
            {
                LastError = $"未知的单卡优先级选项：{card.Id}/{optionId}";
                return false;
            }

            var entries = GetEffectiveIndividualCardPriorityEntriesLocked(card, lookup).ToList();
            var index = entries.FindIndex(entry =>
                entry.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            var target = Math.Clamp(index + offset, 0, entries.Count - 1);
            if (index < 0 || target == index)
            {
                return index >= 0;
            }

            var moved = entries[index];
            entries.RemoveAt(index);
            entries.Insert(target, moved);
            return SaveIndividualCardPriorityLocked(card, lookup, entries);
        }
    }

    public static bool ResetIndividualCardPriority(CardModel card)
    {
        lock (Sync)
        {
            var lookup = GetCardLookup(card);
            var group = lookup.Group;
            if (group == null)
            {
                LastError = $"没有找到卡牌 {card.Id} 的皮肤分类。";
                return false;
            }

            var key = IndividualCardSelectionKey(card);
            var hadPriority = Config.IndividualCardSkinPriorities.TryGetValue(key, out var previousPriority);
            var hadSelection = Config.Selections.TryGetValue(key, out var previousSelection);
            var previousActivePreset = GetActiveCardSkinPreset(group.Id);
            try
            {
                Config.IndividualCardSkinPriorities.Remove(key);
                Config.Selections.Remove(key);
                SetActiveCardSkinPreset(group.Id, null);
                ClearCardPortraitCache(group.Id);
                MountCardOverlay(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { group.Id });
                Config.Save(ConfigPath);
                LastError = null;
                return true;
            }
            catch (Exception exception)
            {
                if (hadPriority && previousPriority != null)
                {
                    Config.IndividualCardSkinPriorities[key] = previousPriority;
                }
                else
                {
                    Config.IndividualCardSkinPriorities.Remove(key);
                }

                RestoreSelection(key, previousSelection, hadSelection);
                SetActiveCardSkinPreset(group.Id, previousActivePreset);
                ClearCardPortraitCache(group.Id);
                TryRestoreOverlay(group.Id, cardOverlay: true);
                LastError = exception.Message;
                ModLog.Error($"重置单卡 {card.Id} 优先级失败：{exception}");
                return false;
            }
        }
    }

    public static Texture2D? TryLoadCardOptionPreviewTexture(CardModel card, string optionId)
    {
        lock (Sync)
        {
            var lookup = GetCardLookup(card);
            if (lookup.Group == null)
            {
                return null;
            }

            var request = ResolveCardPortraitRequestForSelection(card, lookup, optionId);
            if (request != null)
            {
                var portrait = GetOrLoadCardPortrait(request);
                if (portrait != null)
                {
                    return portrait;
                }
            }

            // Fallback to the card's baseline portrait when a mod only alters frame/layout
            // or uses an external signature renderer without a static portrait override.
            var baselineRequest = ResolveCardPortraitRequestForSelection(card, lookup, SkinCatalog.BaseOptionId);
            return baselineRequest == null ? null : GetOrLoadCardPortrait(baselineRequest);
        }
    }

    public static IReadOnlyList<CardPriorityOptionState> GetCardPriorityCopyTemplateOptions(string groupId)
    {
        lock (Sync)
        {
            var group = Catalog?.CardGroups.FirstOrDefault(candidate =>
                candidate.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                return [];
            }

            var entries = GetCardPriorityCopyTemplateEntriesLocked(group);
            var coverage = GetCardCoverage(group);
            var globalEntries = GetCardPriorityEntriesInternal(group);
            var globalEnabledById = globalEntries
                .ToDictionary(entry => entry.OptionId, entry => entry.Enabled, StringComparer.OrdinalIgnoreCase);
            var colorOrder = globalEntries
                .Select((entry, index) => (entry.OptionId, index))
                .ToDictionary(pair => pair.OptionId, pair => pair.index, StringComparer.OrdinalIgnoreCase);

            return entries.Select((entry, index) =>
                {
                    var option = group.Options.First(candidate =>
                        candidate.Id.Equals(entry.OptionId, StringComparison.OrdinalIgnoreCase));
                    var colorIndex = colorOrder.TryGetValue(entry.OptionId, out var mapped) ? mapped : index;
                    var enabled = globalEnabledById.TryGetValue(entry.OptionId, out var globalEnabled)
                        ? globalEnabled
                        : !option.IsExternalSignature;
                    return new CardPriorityOptionState(
                        option.Id,
                        option.Name,
                        enabled,
                        colorIndex,
                        coverage.ByOption.GetValueOrDefault(entry.OptionId),
                        coverage.TotalCards);
                })
                .ToArray();
        }
    }

    public static bool MoveCardPriorityCopyTemplate(string groupId, string optionId, int offset)
    {
        lock (Sync)
        {
            var group = Catalog?.CardGroups.FirstOrDefault(candidate =>
                candidate.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                LastError = $"未知的卡牌皮肤分类：{groupId}";
                return false;
            }

            var entries = GetCardPriorityCopyTemplateEntriesLocked(group).ToList();
            var index = entries.FindIndex(entry =>
                entry.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            var target = Math.Clamp(index + offset, 0, entries.Count - 1);
            if (index < 0 || target == index)
            {
                return index >= 0;
            }

            var moved = entries[index];
            entries.RemoveAt(index);
            entries.Insert(target, moved);
            return SaveCardPriorityCopyTemplateLocked(group, entries);
        }
    }

    public static CardPriorityBatchCopyResult? CopyCardPriorityTemplateToCards(
        string groupId,
        IEnumerable<CardModel> filteredCards)
    {
        lock (Sync)
        {
            var group = Catalog?.CardGroups.FirstOrDefault(candidate =>
                candidate.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                LastError = $"未知的卡牌皮肤分类：{groupId}";
                return null;
            }

            var templateEntries = GetCardPriorityCopyTemplateEntriesLocked(group);
            var targets = new List<CardPriorityBatchTarget>();
            var touchedGroupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { group.Id };
            foreach (var card in filteredCards)
            {
                if (card == null)
                {
                    continue;
                }

                var lookup = GetCardLookup(card);
                if (lookup.Group == null)
                {
                    continue;
                }

                touchedGroupIds.Add(lookup.Group.Id);
                targets.Add(new CardPriorityBatchTarget(
                    IndividualCardSelectionKey(card),
                    lookup.Options.Select(option => option.Id).ToArray()));
            }

            var previousPriorities = Config.IndividualCardSkinPriorities.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToList(),
                StringComparer.OrdinalIgnoreCase);
            var previousSelections = new Dictionary<string, string>(
                Config.Selections,
                StringComparer.OrdinalIgnoreCase);
            var previousActivePresets = new Dictionary<string, string>(
                Config.ActiveCardSkinPresets,
                StringComparer.OrdinalIgnoreCase);

            try
            {
                var result = CardIndividualPriorityPolicy.CopyPriorityToFilteredCards(
                    templateEntries,
                    targets,
                    Config.IndividualCardSkinPriorities,
                    Config.IndividualCardPriorityLocks,
                    Config.Selections);

                if (result.CopiedCount > 0)
                {
                    foreach (var touchedGroupId in touchedGroupIds)
                    {
                        SetActiveCardSkinPreset(touchedGroupId, null);
                        ClearCardPortraitCache(touchedGroupId);
                    }

                    MountCardOverlay(touchedGroupIds);
                    Config.Save(ConfigPath);
                    Features.Card.CardPortraitPerformanceView.OnSelectionChanged(group.Id, "batch-copy");
                }

                LastError = null;
                return result;
            }
            catch (Exception exception)
            {
                Config.IndividualCardSkinPriorities = previousPriorities;
                Config.Selections = previousSelections;
                Config.ActiveCardSkinPresets = previousActivePresets;
                foreach (var touchedGroupId in touchedGroupIds)
                {
                    ClearCardPortraitCache(touchedGroupId);
                }

                TryRestoreOverlay(group.Id, cardOverlay: true);
                LastError = exception.Message;
                ModLog.Error($"批量复制卡牌皮肤优先级失败：{exception}");
                return null;
            }
        }
    }

    private static HashSet<string> GetGloballyEnabledCardOptionIdsLocked(CardLookup lookup)
    {
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? excluded = null;
        for (var index = 0; index < lookup.PriorityGroups.Count; index++)
        {
            var group = lookup.PriorityGroups[index];
            var entries = GetCardPriorityEntriesInternal(group);
            foreach (var entry in entries)
            {
                if (entry.Enabled && excluded?.Contains(entry.OptionId) != true &&
                    lookup.OptionsById.ContainsKey(entry.OptionId))
                {
                    enabled.Add(entry.OptionId);
                }
            }

            if (IsCategoryExplicitAllOriginalEffectiveLocked(group.Id, entries))
            {
                break;
            }

            if (index + 1 < lookup.PriorityGroups.Count)
            {
                excluded ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                excluded.UnionWith(entries.Where(entry => !entry.Enabled).Select(entry => entry.OptionId));
            }
        }

        return enabled;
    }

    private static List<CardSkinPriorityEntry> GetEffectiveIndividualCardPriorityEntriesLocked(
        CardModel card,
        CardLookup lookup)
    {
        var key = IndividualCardSelectionKey(card);
        List<CardSkinPriorityEntry>? individualEntries = null;
        if (Config.IndividualCardSkinPriorities.TryGetValue(key, out var rawIndividual) && rawIndividual.Count > 0)
        {
            individualEntries = rawIndividual
                .Select(entry => entry with
                {
                    OptionId = Catalog!.ResolveStoredCardSelectionId(lookup.GroupId, entry.OptionId)
                })
                .DistinctBy(entry => entry.OptionId, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var fallbackEntries = lookup.Group == null
            ? []
            : GetCardPriorityEntriesInternal(lookup.Group);
        var availableIds = lookup.Options.Select(option => option.Id).ToArray();
        var globallyEnabled = GetGloballyEnabledCardOptionIdsLocked(lookup);

        return CardIndividualPriorityPolicy.ResolveCardEntries(
                availableIds,
                individualEntries,
                fallbackEntries,
                optionId => globallyEnabled.Contains(optionId))
            .Select(entry => entry with { Enabled = globallyEnabled.Contains(entry.OptionId) })
            .ToList();
    }

    private static bool SaveIndividualCardPriorityLocked(
        CardModel card,
        CardLookup lookup,
        IReadOnlyList<CardSkinPriorityEntry> knownEntries)
    {
        var group = lookup.Group;
        if (group == null)
        {
            LastError = $"没有找到卡牌 {card.Id} 的皮肤分类。";
            return false;
        }

        var key = IndividualCardSelectionKey(card);
        var knownIds = lookup.Options.Select(option => option.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadPreviousPriority = Config.IndividualCardSkinPriorities.TryGetValue(key, out var previousPriority);
        var hadPreviousSelection = Config.Selections.TryGetValue(key, out var previousSelection);
        var previousActivePreset = GetActiveCardSkinPreset(group.Id);
        var merged = CardIndividualPriorityPolicy.MergeKnownEntries(
            previousPriority ?? [],
            knownEntries,
            knownIds);

        try
        {
            Config.IndividualCardSkinPriorities[key] = merged;
            // Clear any legacy single-option override so the card's individual priority takes effect immediately.
            Config.Selections.Remove(key);
            SetActiveCardSkinPreset(group.Id, null);
            ClearCardPortraitCache(group.Id);
            MountCardOverlay(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { group.Id });
            Config.Save(ConfigPath);
            LastError = null;
            Features.Card.CardPortraitPerformanceView.OnSelectionChanged(group.Id, key);
            return true;
        }
        catch (Exception exception)
        {
            if (hadPreviousPriority && previousPriority != null)
            {
                Config.IndividualCardSkinPriorities[key] = previousPriority;
            }
            else
            {
                Config.IndividualCardSkinPriorities.Remove(key);
            }

            RestoreSelection(key, previousSelection, hadPreviousSelection);
            SetActiveCardSkinPreset(group.Id, previousActivePreset);
            ClearCardPortraitCache(group.Id);
            TryRestoreOverlay(group.Id, cardOverlay: true);
            LastError = exception.Message;
            ModLog.Error($"保存单卡 {card.Id} 优先级失败：{exception}");
            return false;
        }
    }

    private static List<CardSkinPriorityEntry> GetCardPriorityCopyTemplateEntriesLocked(CardSkinGroup group)
    {
        var knownIds = group.Options.Select(option => option.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasTemplate = Config.CardPriorityCopyTemplates.TryGetValue(group.Id, out var rawTemplate) &&
                          rawTemplate.Count > 0;
        var source = hasTemplate
            ? rawTemplate!
                .Select(entry => entry with
                {
                    OptionId = Catalog!.ResolveStoredCardSelectionId(group.Id, entry.OptionId)
                })
                .DistinctBy(entry => entry.OptionId, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : GetCardPriorityEntriesInternal(group).ToList();

        var knownEntries = source
            .Where(entry => knownIds.Contains(entry.OptionId))
            .DistinctBy(entry => entry.OptionId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var option in group.Options.Where(option => knownEntries.All(entry =>
                     !entry.OptionId.Equals(option.Id, StringComparison.OrdinalIgnoreCase))))
        {
            knownEntries.Add(new CardSkinPriorityEntry(option.Id, Enabled: !option.IsExternalSignature));
        }

        return knownEntries;
    }

    private static bool SaveCardPriorityCopyTemplateLocked(
        CardSkinGroup group,
        IReadOnlyList<CardSkinPriorityEntry> knownEntries)
    {
        var knownIds = group.Options.Select(option => option.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadPrevious = Config.CardPriorityCopyTemplates.TryGetValue(group.Id, out var previous);
        var merged = CardIndividualPriorityPolicy.MergeKnownEntries(
            previous ?? [],
            knownEntries,
            knownIds);
        try
        {
            Config.CardPriorityCopyTemplates[group.Id] = merged;
            Config.Save(ConfigPath);
            LastError = null;
            return true;
        }
        catch (Exception exception)
        {
            if (hadPrevious && previous != null)
            {
                Config.CardPriorityCopyTemplates[group.Id] = previous;
            }
            else
            {
                Config.CardPriorityCopyTemplates.Remove(group.Id);
            }

            LastError = exception.Message;
            ModLog.Error($"保存 {group.Id} 卡牌优先级复制模板失败：{exception}");
            return false;
        }
    }
}
