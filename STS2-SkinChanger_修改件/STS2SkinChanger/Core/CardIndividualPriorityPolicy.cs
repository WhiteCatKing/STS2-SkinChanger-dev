namespace STS2SkinChanger.Core;

internal sealed record CardSkinPriorityEntry(
    string OptionId,
    bool Enabled);

internal sealed record CardPriorityBatchTarget(
    string CardKey,
    IReadOnlyList<string> AvailableOptionIds);

internal sealed record CardPriorityBatchCopyResult(
    int CopiedCount,
    int SkippedLockedCount,
    int TotalFilteredCount);

/// <summary>
/// Pure policy for per-card skin priority lists, priority lock tags (tag == 1 skips batch copy),
/// and copying the current priority template to the filtered cards in the card library.
/// </summary>
internal static class CardIndividualPriorityPolicy
{
    public const int LockedTag = 1;

    public static bool IsLocked(IReadOnlyDictionary<string, int>? locks, string cardKey) =>
        locks != null &&
        !string.IsNullOrWhiteSpace(cardKey) &&
        locks.TryGetValue(cardKey, out var tag) &&
        tag == LockedTag;

    public static void SetLocked(IDictionary<string, int> locks, string cardKey, bool locked)
    {
        if (string.IsNullOrWhiteSpace(cardKey))
        {
            return;
        }

        if (locked)
        {
            locks[cardKey] = LockedTag;
        }
        else
        {
            locks.Remove(cardKey);
        }
    }

    public static Dictionary<string, int> NormalizeLocks(IReadOnlyDictionary<string, int>? rawLocks)
    {
        var normalized = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (rawLocks == null)
        {
            return normalized;
        }

        foreach (var pair in rawLocks)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value == LockedTag)
            {
                normalized[pair.Key.Trim()] = LockedTag;
            }
        }

        return normalized;
    }

    public static Dictionary<string, List<CardSkinPriorityEntry>> NormalizePriorityMap(
        IReadOnlyDictionary<string, List<CardSkinPriorityEntry>>? rawMap)
    {
        var normalized = new Dictionary<string, List<CardSkinPriorityEntry>>(StringComparer.OrdinalIgnoreCase);
        if (rawMap == null)
        {
            return normalized;
        }

        foreach (var pair in rawMap)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                continue;
            }

            var entries = (pair.Value ?? [])
                .Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.OptionId))
                .DistinctBy(entry => entry.OptionId, StringComparer.OrdinalIgnoreCase)
                .ToList();
            normalized[pair.Key.Trim()] = entries;
        }

        return normalized;
    }

    /// <summary>
    /// Builds the visible priority rows for a single card. Uses the card's own saved priority list
    /// when present, otherwise seeds from the category's fallback priority entries.
    /// </summary>
    public static List<CardSkinPriorityEntry> ResolveCardEntries(
        IReadOnlyList<string> availableOptionIds,
        IReadOnlyList<CardSkinPriorityEntry>? individualEntries,
        IReadOnlyList<CardSkinPriorityEntry>? fallbackCategoryEntries,
        Func<string, bool>? isDefaultEnabled = null)
    {
        if (availableOptionIds.Count == 0)
        {
            return [];
        }

        var availableSet = new HashSet<string>(availableOptionIds, StringComparer.OrdinalIgnoreCase);
        var source = individualEntries is { Count: > 0 }
            ? individualEntries
            : fallbackCategoryEntries ?? [];
        var result = new List<CardSkinPriorityEntry>(availableOptionIds.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in source)
        {
            if (entry == null ||
                string.IsNullOrWhiteSpace(entry.OptionId) ||
                !availableSet.Contains(entry.OptionId) ||
                !seen.Add(entry.OptionId))
            {
                continue;
            }

            result.Add(entry);
        }

        var hasAnyEnabled = source.Any(entry => entry != null && entry.Enabled);
        var hasSavedIndividual = individualEntries is { Count: > 0 };
        foreach (var optionId in availableOptionIds)
        {
            if (!seen.Add(optionId))
            {
                continue;
            }

            var defaultEnabled = isDefaultEnabled?.Invoke(optionId) ?? (!hasSavedIndividual || hasAnyEnabled);
            result.Add(new CardSkinPriorityEntry(optionId, defaultEnabled));
        }

        return result;
    }

    /// <summary>
    /// Merges updated known entries back into an existing saved list so temporarily absent mods
    /// keep their relative slot until re-enabled.
    /// </summary>
    public static List<CardSkinPriorityEntry> MergeKnownEntries(
        IReadOnlyList<CardSkinPriorityEntry> existingEntries,
        IReadOnlyList<CardSkinPriorityEntry> knownEntries,
        IReadOnlySet<string> knownIds)
    {
        var pendingKnown = new Queue<CardSkinPriorityEntry>(knownEntries);
        var result = new List<CardSkinPriorityEntry>(
            Math.Max(existingEntries.Count, knownEntries.Count));
        var preservedUnknownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var existing in existingEntries)
        {
            if (knownIds.Contains(existing.OptionId))
            {
                if (pendingKnown.Count > 0)
                {
                    result.Add(pendingKnown.Dequeue());
                }

                continue;
            }

            if (preservedUnknownIds.Add(existing.OptionId))
            {
                result.Add(existing);
            }
        }

        while (pendingKnown.Count > 0)
        {
            result.Add(pendingKnown.Dequeue());
        }

        return result;
    }

    /// <summary>
    /// Resolves the winning option from a card's individual priority order, respecting global
    /// enabled flags (from the top-left category toggle). Per-card priority controls order only;
    /// whether a mod is active is governed strictly by <paramref name="globallyEnabledOptionIds"/>.
    /// Returns true if the card has an individual order matching at least one available option.
    /// </summary>
    public static bool TryResolveFromIndividualPriority(
        IReadOnlyList<CardSkinPriorityEntry>? individualEntries,
        IReadOnlySet<string> availableOptionIds,
        IReadOnlySet<string> globallyEnabledOptionIds,
        string baseOptionId,
        out string winningOptionId)
    {
        winningOptionId = baseOptionId;
        if (individualEntries == null || individualEntries.Count == 0 || availableOptionIds.Count == 0)
        {
            return false;
        }

        var matchedAnyAvailable = false;
        foreach (var entry in individualEntries)
        {
            if (entry == null || !availableOptionIds.Contains(entry.OptionId))
            {
                continue;
            }

            matchedAnyAvailable = true;
            if (globallyEnabledOptionIds.Contains(entry.OptionId))
            {
                winningOptionId = entry.OptionId;
                return true;
            }
        }

        if (!matchedAnyAvailable)
        {
            return false;
        }

        winningOptionId = baseOptionId;
        return true;
    }

    /// <summary>
    /// Copies the template priority order (order only; global enabled flags remain governed by
    /// the category toggle) to every unlocked card in <paramref name="filteredTargets"/>. Cards
    /// whose lock tag equals <see cref="LockedTag"/> (1) are skipped without modification.
    /// </summary>
    public static CardPriorityBatchCopyResult CopyPriorityToFilteredCards(
        IReadOnlyList<CardSkinPriorityEntry> templateEntries,
        IEnumerable<CardPriorityBatchTarget> filteredTargets,
        IDictionary<string, List<CardSkinPriorityEntry>> individualPriorities,
        IReadOnlyDictionary<string, int>? individualLocks,
        IDictionary<string, string>? individualSelections = null)
    {
        var copied = 0;
        var skippedLocked = 0;
        var total = 0;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in filteredTargets)
        {
            if (string.IsNullOrWhiteSpace(target.CardKey) || !visited.Add(target.CardKey))
            {
                continue;
            }

            total++;
            if (IsLocked(individualLocks, target.CardKey))
            {
                skippedLocked++;
                continue;
            }

            var availableIds = target.AvailableOptionIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var availableSet = new HashSet<string>(availableIds, StringComparer.OrdinalIgnoreCase);

            var nextKnown = new List<CardSkinPriorityEntry>(availableIds.Length);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in templateEntries)
            {
                if (entry == null ||
                    !availableSet.Contains(entry.OptionId) ||
                    !seen.Add(entry.OptionId))
                {
                    continue;
                }

                // Store order only; enabled state is always governed by the global category toggle.
                nextKnown.Add(new CardSkinPriorityEntry(entry.OptionId, Enabled: true));
            }

            foreach (var optionId in availableIds)
            {
                if (seen.Add(optionId))
                {
                    nextKnown.Add(new CardSkinPriorityEntry(optionId, Enabled: true));
                }
            }

            var existing = individualPriorities.TryGetValue(target.CardKey, out var current)
                ? current
                : [];
            individualPriorities[target.CardKey] = MergeKnownEntries(existing, nextKnown, availableSet);
            individualSelections?.Remove(target.CardKey);
            copied++;
        }

        return new CardPriorityBatchCopyResult(copied, skippedLocked, total);
    }
}
