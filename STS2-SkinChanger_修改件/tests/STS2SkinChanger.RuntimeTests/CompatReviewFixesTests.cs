using System.Reflection;
using HarmonyLib;
using STS2SkinChanger.Core;

internal static class CompatReviewFixesTests
{
    internal static void Run()
    {
        VerifyTyphlosMapMarkerUsesPlayerScope();
        VerifyFakeMerchantBestiaryDecisionAndWiring();
        Console.WriteLine(
            "Compat review fixes passed: Typhlos multiplayer map-marker player scope and FakeMerchant bestiary takeover guard.");
    }

    private static void VerifyTyphlosMapMarkerUsesPlayerScope()
    {
        var postfix = AccessTools.DeclaredMethod(typeof(TyphlosMapMarkerPatch), "Postfix")
            ?? throw new InvalidOperationException("找不到 TyphlosMapMarkerPatch.Postfix。");
        var calls = Calls(postfix);

        var scopeIndex = Array.FindIndex(calls, method =>
            method.DeclaringType == typeof(MultiplayerSkinSync) &&
            method.Name == nameof(MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter));
        var resolveIndex = Array.FindIndex(calls, method =>
            method.DeclaringType == typeof(TyphlosPresentation) &&
            method.Name == nameof(TyphlosPresentation.ResolveMapMarker));
        var disposeIndex = Array.FindIndex(calls, method =>
            method.DeclaringType == typeof(IDisposable) &&
            method.Name == nameof(IDisposable.Dispose));

        Require(scopeIndex >= 0, "TyphlosMapMarkerPatch.Postfix 必须开启 MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter。");
        Require(resolveIndex > scopeIndex, "TyphlosMapMarkerPatch.Postfix 必须在开启玩家作用域后再解析地图标记。");
        Require(disposeIndex > resolveIndex, "TyphlosMapMarkerPatch.Postfix 必须通过 using 释放玩家选择作用域。");

        // Null player must exit cleanly without touching the marker or throwing.
        postfix.Invoke(null, [null, null]);

        var applyBackground = AccessTools.DeclaredMethod(
                typeof(TyphlosPresentation),
                nameof(TyphlosPresentation.ApplyBackground))
            ?? throw new InvalidOperationException("找不到 TyphlosPresentation.ApplyBackground。");
        Require(
            Calls(applyBackground).Any(method =>
                method.DeclaringType == typeof(string) && method.Name == nameof(string.Equals)),
            "TyphlosPresentation.ApplyBackground 应使用忽略大小写的提供者比较。");
    }

    private static void VerifyFakeMerchantBestiaryDecisionAndWiring()
    {
        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: true,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: false), "原版假商人实战不应接管售货模型。");
        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: true,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: true), "原版假商人图鉴不应接管售货模型。");

        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: true,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: false), "自带假商人战斗场景的包在实战不应被售货模型覆盖。");
        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: true,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: true), "自带假商人战斗场景的包在图鉴不应被售货模型覆盖。");

        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: true,
            bestiary: false), "已有其他立绘接管时实战不应叠画售货模型。");
        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: true,
            bestiary: true), "已有其他立绘接管时图鉴不应叠画售货模型。");

        Require(!FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: true,
            hasExistingVisualReplacement: false,
            bestiary: false), "带原生战斗动作的售货骨骼在实战应直接使用原生动作。");
        Require(FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: true,
            hasExistingVisualReplacement: false,
            bestiary: true), "售货变体包在图鉴仍需沿用售货立绘展示所选变体。");

        Require(FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: false), "纯售货商人包在实战应沿用售货模型。");
        Require(FakeMerchantBattleFigure.ShouldUseShopFigure(
            isBaseSelection: false,
            providesNativeMonsterScene: false,
            hasNativeCombatSpine: false,
            hasExistingVisualReplacement: false,
            bestiary: true), "纯售货商人包在图鉴应沿用售货模型。");

        var refreshBestiary = AccessTools.DeclaredMethod(
                typeof(FakeMerchantBattleFigure),
                nameof(FakeMerchantBattleFigure.RefreshBestiaryPreview))
            ?? throw new InvalidOperationException("找不到 FakeMerchantBattleFigure.RefreshBestiaryPreview。");
        Require(
            Calls(refreshBestiary).Any(method =>
                method.DeclaringType == typeof(FakeMerchantBattleFigure) &&
                method.Name == "NeedsShopFigure"),
            "RefreshBestiaryPreview 必须通过 NeedsShopFigure 判断是否接管。");

        var moveNext = typeof(FakeMerchantBattleFigure)
            .GetNestedTypes(BindingFlags.NonPublic)
            .Where(type => type.Name.Contains("RebuildFromShopPreviewAsync", StringComparison.Ordinal))
            .Select(type => AccessTools.DeclaredMethod(type, "MoveNext"))
            .FirstOrDefault(method => method != null)
            ?? throw new InvalidOperationException("找不到 RebuildFromShopPreviewAsync 状态机 MoveNext。");
        Require(
            Calls(moveNext).Any(method =>
                method.DeclaringType == typeof(FakeMerchantBattleFigure) &&
                method.Name == "NeedsShopFigure"),
            "RebuildFromShopPreviewAsync 轮询期间在图鉴分支也必须复查 NeedsShopFigure。");

        var fitAndFloat = AccessTools.DeclaredMethod(typeof(FakeMerchantBattleFigure), "FitAndFloat")
            ?? throw new InvalidOperationException("找不到 FakeMerchantBattleFigure.FitAndFloat。");
        Require(
            Calls(fitAndFloat).Any(method =>
                method.DeclaringType == typeof(FakeMerchantBattleFigure) &&
                method.Name == "HasExistingVisualReplacement"),
            "FitAndFloat 隐藏原模型前必须确认没有已被其他立绘接管。");
    }

    private static MethodBase[] Calls(MethodBase method) =>
        PatchProcessor.GetOriginalInstructions(method)
            .Select(instruction => instruction.operand)
            .OfType<MethodBase>()
            .ToArray();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
