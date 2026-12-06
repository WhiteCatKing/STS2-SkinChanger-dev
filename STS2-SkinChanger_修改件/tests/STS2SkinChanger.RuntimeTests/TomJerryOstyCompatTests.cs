using System.Collections;
using System.Reflection;
using Godot;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

/// <summary>
/// Regression tests for Fencer Tom (Hcxmmx_TomAndJerry_Skin) Osty compatibility:
/// 1. Follow mode vs standalone selection across local and multiplayer owners.
/// 2. RestSite seat/scale layout math and campfire hook wiring.
/// 3. Select-screen preview bounds framing without stale fallback-calibrated offset.
/// </summary>
internal static class TomJerryOstyCompatTests
{
    private const string Tom = TomJerryOstyCompat.ProviderId;
    private const string TomSource = Tom + "::source:workshop-3845211404";
    private const string Base = SkinCatalog.BaseOptionId;

    internal static void Run()
    {
        VerifySelectionResolution();
        VerifyRestSiteLayout();
        VerifyPreviewFramingWithoutFallbackOffset();
        VerifyHookWiring();
        Console.WriteLine("Tom & Jerry Osty compat tests passed.");
    }

    private static void VerifySelectionResolution()
    {
        // Follow mode (local or teammate with no manual body override): follows local necrobinder.
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Tom, localOwnerSelection: Tom, null, null) == Tom,
            "跟随模式 + 骨妹选猫和老鼠：奥斯提应挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Base, localOwnerSelection: TomSource, null, null) == Tom,
            "跟随模式 + 骨妹选带来源后缀的猫和老鼠：奥斯提应挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Tom, localOwnerSelection: Base, null, null) == null,
            "跟随模式 + 骨妹选原版（即使本地 osty 残留旧值）：不能挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Tom, localOwnerSelection: "OrchisNecrobinderSkinMod", null, null) == null,
            "跟随模式 + 骨妹选其它皮肤：不能挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Tom, localOwnerSelection: Tom, localImpostorSkinId: "OstyDefectImpostor.ground_defect", null) == null,
            "本地选中独立鸡煲随从时不能再挂剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: false,
                localOsty: Tom, localOwnerSelection: Tom, null, localProviderVariantId: "redhood_maid_bot01") == null,
            "本地选中魄罗变体时不能再挂剑客汤姆。");

        // Standalone (decoupled) mode: strictly follows local osty selection for both local and teammates.
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: true,
                localOsty: Tom, localOwnerSelection: Base, null, null) == Tom,
            "单独选剑客汤姆 + 骨妹原版：应挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: true,
                localOsty: TomSource, localOwnerSelection: "BlueWitchNecrobinder", null, null) == TomSource,
            "单独选带来源后缀的剑客汤姆 + 骨妹其它皮肤：应挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: true,
                localOsty: Base, localOwnerSelection: Tom, null, null) == null,
            "解耦并手选游戏默认 + 骨妹猫和老鼠：不能挂载剑客汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: null, decoupled: true,
                localOsty: BlueWitchHandCompat.Provider, localOwnerSelection: Tom, null, null) == null,
            "解耦并手选小魔女手部 + 骨妹猫和老鼠：不能挂载剑客汤姆。");

        // Teammate manual body override + per-creature pet choices.
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: Tom, decoupled: false,
                localOsty: Base, localOwnerSelection: Base, null, null) == Tom,
            "跟随模式下队友手动选猫和老鼠本体：队友奥斯提应跟随该队友本体挂载汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: Base, decoupled: false,
                localOsty: Tom, localOwnerSelection: Tom, null, null) == null,
            "跟随模式下队友手动改为原版本体：队友奥斯提应跟随该队友原版，不挂汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: null, scopedOwner: Base, decoupled: true,
                localOsty: Tom, localOwnerSelection: Base, null, null) == Tom,
            "本机随从已解耦为汤姆时，未逐只覆写的队友奥斯提按本机设置挂载汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: Tom, scopedOwner: Base, decoupled: false,
                localOsty: Base, localOwnerSelection: Base, null, null) == Tom,
            "逐只手选剑客汤姆时，即使本体与本机均为原版也应挂载汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: Base, scopedOwner: Tom, decoupled: false,
                localOsty: Tom, localOwnerSelection: Tom, null, null) == null,
            "逐只显式手选游戏默认（__base__）时，不能给该随从挂载汤姆。");
        Require(
            TomJerryOstyCompat.ResolveSelection(manualPetSkin: OstySkinChoices.FollowOwnerOptionId, scopedOwner: Tom, decoupled: true,
                localOsty: Base, localOwnerSelection: Base, null, localProviderVariantId: "redhood_bot01") == Tom,
            "逐只切回“跟随角色皮肤”时，应跟随该主人有效本体挂载汤姆。");
    }

    private static void VerifyRestSiteLayout()
    {
        var vanillaScale = new Vector2(0.760006f, 0.760006f);
        var seat0 = TomJerryOstyCompat.ComputeRestSiteLayout(0, vanillaScale);
        Require(NearlyEqual(seat0.Facing, 1f), "0 号位朝向应为 +1。");
        Require(NearlyEqual(seat0.ActorScale * vanillaScale.Y, 1.35f), "0 号位补偿后世界缩放应等于 1.35。");
        Require(NearlyEqual(seat0.LocalPosition.X * vanillaScale.X, -200f), "0 号位世界 X 偏移应为 -200。");
        Require(NearlyEqual(seat0.LocalPosition.Y * vanillaScale.Y, 215f), "0 号位世界 Y 偏移应为 215。");
        Require(!seat0.PlaceBehindOwner, "前排座位不应移到骨妹后面。");

        var seat1 = TomJerryOstyCompat.ComputeRestSiteLayout(1, vanillaScale);
        Require(NearlyEqual(seat1.Facing, -1f), "1 号位（右侧）朝向应为 -1。");
        Require(NearlyEqual(seat1.LocalPosition.X * vanillaScale.X, 200f), "1 号位世界 X 偏移应镜像为 +200。");
        Require(!seat1.PlaceBehindOwner, "1 号位仍在前排。");

        var seat2 = TomJerryOstyCompat.ComputeRestSiteLayout(2, Vector2.One);
        Require(NearlyEqual(seat2.Facing, 1f), "2 号位朝向应为 +1。");
        Require(NearlyEqual(seat2.ActorScale, 1.35f), "1.0 缩放父节点下缩放应为 1.35。");
        Require(NearlyEqual(seat2.LocalPosition.X, 185f) && NearlyEqual(seat2.LocalPosition.Y, 110f), "2 号位后排坐标应为 (185, 110)。");
        Require(seat2.PlaceBehindOwner, "后排座位应移到骨妹后面（子索引 0）。");

        var seat3Flipped = TomJerryOstyCompat.ComputeRestSiteLayout(3, new Vector2(-0.760006f, 0.760006f));
        Require(NearlyEqual(seat3Flipped.Facing, 1f), "父节点已负 X 翻转时，3 号位本地朝向应抵消为 +1 使世界朝向保持 -1。");
        Require(NearlyEqual(seat3Flipped.LocalPosition.X * -0.760006f, -185f), "负 X 父节点下世界 X 应仍为 -185。");
        Require(seat3Flipped.PlaceBehindOwner, "3 号位应在后排。");
    }

    private static void VerifyPreviewFramingWithoutFallbackOffset()
    {
        var bySkin = (IDictionary)typeof(SelectPreviewAdjustments)
            .GetField("BySkin", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        Require(!bySkin.Contains("osty|" + Tom),
            "基于 0.4x 默认缩放标定的 osty|Hcxmmx_TomAndJerry_Skin 偏移必须移除，否则真包围盒取景后会被放大到 1.22x 飞出框外。");
        Require(bySkin.Contains("osty|guwang"), "其它皮肤的选人预览校准项必须保持不变。");

        // Exact fencer_tom_idle t=0 bounds from Actor.gd: (-255.0, -374.5, 491.4, 377.2)
        // in the real 306.6x402 Osty preview panel (ModelInset=18).
        var panel = new Rect2(18f, 0f, 306.6f - 18f, 402f);
        var area = FrameworkModelPreview.ExpandSelectPreviewWidth(panel.Grow(-8f));
        var tomBounds = new Rect2(-255.0f, -374.5f, 491.4f, 377.2f);
        var fit = FrameworkModelPreview.FitBounds(tomBounds, area);
        Require(fit.HasValue, "剑客汤姆真包围盒应能完成自动取景。");
        var scale = fit!.Value.Scale;
        Require(scale is > 0.65f and < 0.75f, $"剑客汤姆自动取景缩放应约 0.70，实际={scale:F4}。");
        var pos = area.GetCenter() - tomBounds.GetCenter() * scale;
        var top = pos.Y + tomBounds.Position.Y * scale;
        var bottom = pos.Y + tomBounds.End.Y * scale;
        Require(top >= 0f && bottom <= 402f, $"剑客汤姆取景后应在预览框垂直范围内，实际 Y=[{top:F1}..{bottom:F1}]。");
    }

    private static void VerifyHookWiring()
    {
        const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Require(typeof(TomJerryOstyCompat).GetMethod("BindBattleVisual", AnyStatic) != null,
            "缺少 TomJerryOstyCompat.BindBattleVisual。");
        Require(typeof(TomJerryOstyCompat).GetMethod("BindRestSiteVisual", AnyStatic) != null,
            "缺少 TomJerryOstyCompat.BindRestSiteVisual。");
        Require(typeof(TomJerryOstyCompat).GetMethod("DeduplicateBattleActor", AnyStatic) != null,
            "缺少 TomJerryOstyCompat.DeduplicateBattleActor。");
        Require(typeof(TomJerryOstyCompat).GetMethod("DeduplicateRestSiteRoom", AnyStatic) != null,
            "缺少 TomJerryOstyCompat.DeduplicateRestSiteRoom。");
        Require(typeof(OstyModelPreviewPanel).GetMethod("TryReadNodeBounds", AnyStatic) != null,
            "缺少 OstyModelPreviewPanel.TryReadNodeBounds。");
    }

    private static bool NearlyEqual(float a, float b) => MathF.Abs(a - b) < 0.02f;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
