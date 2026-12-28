using STS2SkinChanger.Core;

internal static class CardIndividualPriorityPolicyTests
{
    public static void Run()
    {
        TestLockTagSemantics();
        TestOrderPreservesCategoryState();
        TestBatchCopyProtectsLockedAndManualSelections();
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

    private static void TestOrderPreservesCategoryState()
    {
        CardSkinPriorityEntry[] category = [new("a", true), new("b", false, true), new("c", true)];
        var ordered = CardIndividualPriorityPolicy.OrderCategory(category, ["absent", "B", "b", "a"]);
        Require(ordered.SequenceEqual([category[1], category[0], category[2]]),
            "单卡排序应保留分类开关及异画兼容标志，忽略缺失和重复选项，并顺延未排序的选项。");
        Require(CardIndividualPriorityPolicy.OrderCategory(category, ["absent"]).SequenceEqual(category),
            "单卡记录中没有已安装的包时，应沿用分类顺序。");
        Require(category[0].OptionId == "a" && category[1].LegacyFollowWhenUnmatched && !category[1].Enabled,
            "单卡排序不得原地更改分类。");
    }

    private static void TestBatchCopyProtectsLockedAndManualSelections()
    {
        var template = new List<CardSkinPriorityEntry>
        {
            new("mod_b", true),
            new("mod_a", true),
            new("mod_c", false)
        };

        var filteredTargets = new[]
        {
            new CardPriorityBatchTarget("cards:item:FIXED", ["mod_a", "mod_b"]),
            new CardPriorityBatchTarget("cards:item:ORIGINAL", ["mod_a", "mod_b"]),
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
            ["cards:item:FIXED"] = "mod_a",
            ["cards:item:ORIGINAL"] = "__base__"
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
        Require(selections["cards:item:FIXED"] == "mod_a" && selections["cards:item:ORIGINAL"] == "__base__" &&
            !individualPriorities.ContainsKey("cards:item:FIXED") && !individualPriorities.ContainsKey("cards:item:ORIGINAL"),
            "批量复制不得覆盖手动指定的卡包或原版卡面。");

        Require(
            individualPriorities["cards:item:DEFEND"].Select(e => (e.OptionId, e.Enabled))
                .SequenceEqual([("mod_a", true), ("mod_b", false)]),
            "锁定 tag=1 的卡牌在批量复制时必须被跳过，原有优先级不得改动。");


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
