using STS2SkinChanger.Core;

internal static class CardIndividualPriorityPolicyTests
{
    public static void Run()
    {
        TestLockTagSemantics();
        TestResolveCardEntriesAndFallback();
        TestTryResolveFromIndividualPriority();
        TestBatchCopySkipsLockedAndClearsLegacySelection();
        TestMergePreservesAbsentModSlots();
        Console.WriteLine("Card individual priority policy tests passed.");
    }

    private static void TestLockTagSemantics()
    {
        var locks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Require(!CardIndividualPriorityPolicy.IsLocked(locks, "cards:item:STRIKE_IRONCLAD"),
            "未设置锁定 tag 的卡牌应默认为未锁定。");

        CardIndividualPriorityPolicy.SetLocked(locks, "cards:item:STRIKE_IRONCLAD", true);
        Require(locks["cards:item:STRIKE_IRONCLAD"] == 1,
            "锁定后的 tag 值必须为 1。");
        Require(CardIndividualPriorityPolicy.IsLocked(locks, "cards:item:STRIKE_IRONCLAD"),
            "tag 为 1 的卡牌必须判定为已锁定。");

        locks["cards:item:BASH"] = 0;
        Require(!CardIndividualPriorityPolicy.IsLocked(locks, "cards:item:BASH"),
            "tag 为 0 的卡牌不能判定为已锁定。");

        var normalized = CardIndividualPriorityPolicy.NormalizeLocks(locks);
        Require(normalized.Count == 1 && normalized["cards:item:STRIKE_IRONCLAD"] == 1,
            "规范化锁定表应只保留 tag == 1 的有效锁定项。");

        CardIndividualPriorityPolicy.SetLocked(locks, "cards:item:STRIKE_IRONCLAD", false);
        Require(!CardIndividualPriorityPolicy.IsLocked(locks, "cards:item:STRIKE_IRONCLAD"),
            "解锁后必须不再判定为已锁定。");
    }

    private static void TestResolveCardEntriesAndFallback()
    {
        var available = new[] { "mod_a", "mod_b", "mod_c" };
        var categoryFallback = new List<CardSkinPriorityEntry>
        {
            new("mod_c", true),
            new("mod_a", false),
            new("mod_other", true)
        };

        var seeded = CardIndividualPriorityPolicy.ResolveCardEntries(
            available,
            individualEntries: null,
            fallbackCategoryEntries: categoryFallback);
        Require(
            seeded.Select(e => (e.OptionId, e.Enabled)).SequenceEqual([
                ("mod_c", true),
                ("mod_a", false),
                ("mod_b", true)
            ]),
            "首次读取无独立优先级的单卡时，应以分类优先级顺序初始化并忽略本卡不支持的 Mod，新增可用 Mod 追加到末尾。");

        var individual = new List<CardSkinPriorityEntry>
        {
            new("mod_b", true),
            new("mod_c", false)
        };
        var resolved = CardIndividualPriorityPolicy.ResolveCardEntries(
            available,
            individualEntries: individual,
            fallbackCategoryEntries: categoryFallback);
        Require(
            resolved.Select(e => e.OptionId).SequenceEqual(["mod_b", "mod_c", "mod_a"]),
            "存在单卡独立优先级时应优先遵循单卡顺序。");
    }

    private static void TestTryResolveFromIndividualPriority()
    {
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mod_a", "mod_b" };
        var globallyEnabledOnlyA = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mod_a" };
        var globallyEnabledBoth = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mod_a", "mod_b" };
        var globallyEnabledNone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var entries = new List<CardSkinPriorityEntry>
        {
            new("mod_missing", true),
            new("mod_b", true),
            new("mod_a", true)
        };
        var handled = CardIndividualPriorityPolicy.TryResolveFromIndividualPriority(
            entries, available, globallyEnabledOnlyA, "__base__", out var winner);
        Require(handled && winner == "mod_a",
            "即使 mod_b 在单卡中排在前面，只要全局未勾选 mod_b，就必须顺延命中全局已勾选的 mod_a。");

        var handledBoth = CardIndividualPriorityPolicy.TryResolveFromIndividualPriority(
            entries, available, globallyEnabledBoth, "__base__", out var winnerBoth);
        Require(handledBoth && winnerBoth == "mod_b",
            "当全局同时勾选 mod_a 与 mod_b 时，必须按单卡排序命中排在前面的 mod_b。");

        var handledDisabled = CardIndividualPriorityPolicy.TryResolveFromIndividualPriority(
            entries, available, globallyEnabledNone, "__base__", out var disabledWinner);
        Require(handledDisabled && disabledWinner == "__base__",
            "当全局勾选项全部关闭时，即使单卡有独立排序也必须回退原版。");

        var onlyAbsent = new List<CardSkinPriorityEntry>
        {
            new("mod_uninstalled", true)
        };
        var handledAbsent = CardIndividualPriorityPolicy.TryResolveFromIndividualPriority(
            onlyAbsent, available, globallyEnabledBoth, "__base__", out _);
        Require(!handledAbsent,
            "单卡独立优先级中无任何当前可用 Mod 时，应允许回退分类优先级。");
    }

    private static void TestBatchCopySkipsLockedAndClearsLegacySelection()
    {
        var template = new List<CardSkinPriorityEntry>
        {
            new("mod_b", true),
            new("mod_a", true),
            new("mod_c", false)
        };

        var filteredTargets = new[]
        {
            new CardPriorityBatchTarget("cards:item:STRIKE", ["mod_a", "mod_b"]),
            new CardPriorityBatchTarget("cards:item:DEFEND", ["mod_a", "mod_b", "mod_c"]),
            new CardPriorityBatchTarget("cards:item:BASH", ["mod_a", "mod_c"])
        };

        var individualPriorities = new Dictionary<string, List<CardSkinPriorityEntry>>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards:item:DEFEND"] = [new("mod_a", true), new("mod_b", false)],
            ["cards:item:UNFILTERED"] = [new("mod_c", true)]
        };
        var locks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards:item:DEFEND"] = 1
        };
        var selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards:item:STRIKE"] = "mod_a",
            ["cards:item:DEFEND"] = "mod_a"
        };

        var result = CardIndividualPriorityPolicy.CopyPriorityToFilteredCards(
            template,
            filteredTargets,
            individualPriorities,
            locks,
            selections);

        Require(result.TotalFilteredCount == 3 && result.CopiedCount == 2 && result.SkippedLockedCount == 1,
            $"批量复制统计异常：total={result.TotalFilteredCount}, copied={result.CopiedCount}, skipped={result.SkippedLockedCount}");

        Require(
            individualPriorities["cards:item:STRIKE"].Select(e => e.OptionId)
                .SequenceEqual(["mod_b", "mod_a"]),
            "未锁定的筛选卡牌应复制模板中的优先级顺序。");
        Require(
            individualPriorities["cards:item:BASH"].Select(e => e.OptionId)
                .SequenceEqual(["mod_a", "mod_c"]),
            "批量复制仅复制排序顺序，不因模板中某项未勾选而丢失顺序槽位。");
        Require(!selections.ContainsKey("cards:item:STRIKE"),
            "被批量复制覆盖的未锁定卡应清除旧的单一选择覆盖，确保新优先级立即生效。");

        Require(
            individualPriorities["cards:item:DEFEND"].Select(e => (e.OptionId, e.Enabled))
                .SequenceEqual([("mod_a", true), ("mod_b", false)]),
            "锁定 tag=1 的卡牌在批量复制时必须被跳过，原有优先级不得改动。");
        Require(selections["cards:item:DEFEND"] == "mod_a",
            "锁定 tag=1 的卡牌原有单一选择覆盖也不得被清除。");

        Require(
            individualPriorities["cards:item:UNFILTERED"].Select(e => (e.OptionId, e.Enabled))
                .SequenceEqual([("mod_c", true)]),
            "不在当前筛选列表中的卡牌不得受到批量复制影响。");
    }

    private static void TestMergePreservesAbsentModSlots()
    {
        var existing = new List<CardSkinPriorityEntry>
        {
            new("mod_absent", true),
            new("mod_a", true),
            new("mod_b", false)
        };
        var updatedKnown = new List<CardSkinPriorityEntry>
        {
            new("mod_b", true),
            new("mod_a", false)
        };
        var knownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mod_a", "mod_b" };

        var merged = CardIndividualPriorityPolicy.MergeKnownEntries(existing, updatedKnown, knownIds);
        Require(
            merged.Select(e => (e.OptionId, e.Enabled)).SequenceEqual([
                ("mod_absent", true),
                ("mod_b", true),
                ("mod_a", false)
            ]),
            "合并单卡优先级时应保留暂时卸载 Mod 的槽位，同时按新顺序写入当前可用 Mod。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
