using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

public static partial class SignatureCardCompatTests
{
    private static void TestIndividualPriorityRoundTrip(ServiceFixtureScope scope, CardModel strike, CardModel zap)
    {
        const string group = "defect";
        const string first = "normal:pack1";
        const string second = "normal:pack2";
        Require(SkinService.MoveIndividualCardPriority(strike, first, -1) &&
                SkinService.GetEffectiveCardSelection(strike) == first &&
                SkinService.GetCardPriorityOptions(group)[0].OptionId == second,
            "调整单卡不能改写分类顺序。");
        Require(SkinService.SetCardPriorityEnabled(group, first, false) &&
                SkinService.GetEffectiveCardSelection(strike) == second &&
                SkinService.SetCardPriorityEnabled(group, first, true) &&
                SkinService.GetEffectiveCardSelection(strike) == first,
            "单卡应实时跟随分类开关，重新启用后应恢复原顺序。");
        Require(SkinService.SetCardPriorityLocked(strike, true) &&
                SkinService.ApplyCardSelection(zap, SkinCatalog.BaseOptionId) &&
                SkinService.CreateCardSkinPreset(group, "individual"),
            "无法保存单卡排序和锁定。");
        var result = SkinService.CopyCardPriorityTemplateToCards(group, [strike, strike, zap]);
        Require(result is { CopiedCount: 0, SkippedLockedCount: 1 } &&
                SkinService.GetEffectiveCardSelection(zap) == SkinCatalog.BaseOptionId &&
                !SkinService.HasIndividualCardPriority(zap),
            "批量复制必须排除手动指定原版的卡、锁定卡，并按卡牌去重。");
        Require(SkinService.SetCardPriorityLocked(strike, false) &&
                SkinService.CopyCardPriorityTemplateToCards(group, [strike, strike])?.CopiedCount == 1 &&
                SkinService.GetEffectiveCardSelection(strike) == second,
            "解除锁定后应能应用分类初始模板。");
        Require(SkinService.MoveCardPriorityCopyTemplate(group, first, -1) &&
                SkinService.GetEffectiveCardSelection(strike) == second &&
                SkinService.GetCardPriorityOptions(group)[0].OptionId == second,
            "编辑模板不得改动分类或单卡的生效顺序。");
        Require(SkinService.CopyCardPriorityTemplateToCards(group, [strike])?.CopiedCount == 1 &&
                SkinService.GetEffectiveCardSelection(strike) == first &&
                SkinService.ResetIndividualCardPriority(strike) &&
                SkinService.GetEffectiveCardSelection(strike) == second,
            "单卡复制、恢复分类默认失败。");
        scope.SetConfig(System.Text.Json.JsonSerializer.Serialize((SkinConfig)scope.GetConfig()));
        Require(SkinService.ApplyCardSkinPreset(group, "individual") &&
                SkinService.IsCardPriorityLocked(strike) &&
                SkinService.GetEffectiveCardSelection(strike) == first &&
                SkinService.GetEffectiveCardSelection(zap) == SkinCatalog.BaseOptionId &&
                SkinService.GetCardPriorityCopyTemplateOptions(group)[0].OptionId == first,
            "配置重载后预设必须还原单卡排序、锁定、指定原版，保留独立模板。");
        Require(SkinService.SetCardPriorityLocked(strike, false) &&
                SkinService.ResetIndividualCardPriority(strike) &&
                SkinService.ApplyCardSelection(zap, SkinService.InheritCardSelectionId),
            "恢复原分类失败。");
    }
}
