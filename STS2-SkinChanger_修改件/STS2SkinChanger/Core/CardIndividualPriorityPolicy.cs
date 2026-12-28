namespace STS2SkinChanger.Core;

internal sealed record CardSkinPriorityEntry(
    string OptionId,
    bool Enabled,
    [property: System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool LegacyFollowWhenUnmatched = false);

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

    public static IReadOnlyList<CardSkinPriorityEntry> OrderCategory(
        IReadOnlyList<CardSkinPriorityEntry> entries, IEnumerable<string> order)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in order)
            rank.TryAdd(id, rank.Count);
        return entries.OrderBy(entry => rank.GetValueOrDefault(entry.OptionId, int.MaxValue)).ToArray();
    }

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
    /// Copies the template priority order (order only; global enabled flags remain governed by
    /// the category toggle) to every unlocked card in <paramref name="filteredTargets"/>. Cards
    /// whose lock tag equals <see cref="LockedTag"/> (1) are skipped without modification.
    /// </summary>
    public static CardPriorityBatchCopyResult CopyPriorityToFilteredCards(
        IReadOnlyList<CardSkinPriorityEntry> templateEntries,
        IEnumerable<CardPriorityBatchTarget> filteredTargets,
        IDictionary<string, List<CardSkinPriorityEntry>> individualPriorities,
        IReadOnlyDictionary<string, int>? individualLocks,
        IReadOnlyDictionary<string, string>? individualSelections = null)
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

            // A fixed choice (including the base portrait) is not a candidate for batch ordering.
            if (individualSelections?.ContainsKey(target.CardKey) == true) continue;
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
            copied++;
        }

        return new CardPriorityBatchCopyResult(copied, skippedLocked, total);
    }
}
