using System.Reflection;
using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

/// <summary>
/// Regression tests for the in-run companion skin dropdown follow-owner support (godot.log:L3224):
/// <list type="bullet">
///   <item>Accents <see cref="OstySkinChoices.FollowOwnerOptionId"/> in <see cref="SkinOptionStylePolicy"/>.</item>
///   <item>Places "Follow character skin" ahead of "Game default" for companion groups only.</item>
///   <item>Resolves companion display selection consistently with <see cref="OstySkinChoices.Current"/>.</item>
///   <item>Ensures <see cref="CharacterAppearanceRuntime.RefreshCompanionGroup"/> only short-circuits
///         after vanilla summon rebuild for decoupled <c>__base__</c>, never for follow-owner mode.</item>
///   <item>Verifies <see cref="CharacterAppearanceScreen"/> invokes <see cref="SkinService.RestoreCompanionFollow"/>,
///         yields independent summon mods before refreshing live companion visuals, and resets companions
///         back to follow-owner.</item>
/// </list>
/// </summary>
internal static class InRunCompanionFollowDropdownTests
{
    internal static void Run()
    {
        VerifyAccentStylePolicy();
        VerifyLeadingDropdownOptionOrder();
        VerifyResolveCompanionDisplaySelection();
        VerifyRefreshCompanionGroupShortCircuitPolicy();
        VerifyInRunApplyAndResetWiring();
        Console.WriteLine("In-run companion follow-owner dropdown tests passed.");
    }

    private static void VerifyAccentStylePolicy()
    {
        Require(SkinOptionStylePolicy.IsAccented(OstySkinChoices.FollowOwnerOptionId),
            "跟随角色皮肤选项应与游戏默认一致使用强调色（godot.log:L3224）。");
        Require(SkinOptionStylePolicy.IsAccented(OstySkinChoices.FollowOwnerOptionId.ToUpperInvariant()),
            "跟随角色皮肤强调色判断应大小写不敏感。");
        Require(!SkinOptionStylePolicy.IsAccented("SomeCompanionSkinPack"),
            "普通随从皮肤包选项不应被误标为强调色。");
    }

    private static void VerifyLeadingDropdownOptionOrder()
    {
        var companionLeading = CharacterAppearanceScreen.BuildLeadingSkinDropdownOptionIds(
            hasMonsterPriorityContext: false,
            isCompanionGroup: true);
        Require(companionLeading.Count == 2 &&
                companionLeading[0] == OstySkinChoices.FollowOwnerOptionId &&
                companionLeading[1] == SkinCatalog.BaseOptionId,
            "战斗内随从下拉必须把「跟随角色皮肤」排在「游戏默认」之前（godot.log:L3224）。");

        var characterLeading = CharacterAppearanceScreen.BuildLeadingSkinDropdownOptionIds(
            hasMonsterPriorityContext: false,
            isCompanionGroup: false);
        Require(characterLeading.Count == 1 &&
                characterLeading[0] == SkinCatalog.BaseOptionId &&
                !characterLeading.Contains(OstySkinChoices.FollowOwnerOptionId),
            "非随从角色下拉不能插入「跟随角色皮肤」。");

        var monsterLeading = CharacterAppearanceScreen.BuildLeadingSkinDropdownOptionIds(
            hasMonsterPriorityContext: true,
            isCompanionGroup: false);
        Require(monsterLeading.Count == 2 &&
                monsterLeading[0] == SkinService.InheritMonsterSelectionId &&
                monsterLeading[1] == SkinCatalog.BaseOptionId &&
                !monsterLeading.Contains(OstySkinChoices.FollowOwnerOptionId),
            "带分类优先级的非随从怪物下拉应保持「跟随分类 -> 游戏默认」且不含随从跟随项。");
    }

    private static void VerifyResolveCompanionDisplaySelection()
    {
        var configLoadedField = typeof(SkinService).GetField(
                                    "_configLoaded",
                                    BindingFlags.NonPublic | BindingFlags.Static)
                                ?? throw new InvalidOperationException("缺少 SkinService._configLoaded。");
        var oldConfigLoaded = (bool)configLoadedField.GetValue(null)!;
        var config = SkinService.Config;
        var oldDecoupled = config.CompanionSelectionDecoupled;
        var oldRandom = config.CompanionRandomEnabled;
        var oldImpostor = config.CompanionImpostorSkinId;
        var oldVariant = config.CompanionProviderVariantId;
        var hadSelection = config.Selections.TryGetValue("osty", out var oldSelection);

        try
        {
            // Prevent GetCompanionRandomEnabled -> EnsureConfigLoaded from touching Godot OS.GetUserDataDir().
            configLoadedField.SetValue(null, true);

            void Set(bool decoupled, bool random, string? impostor, string? variant, string selection)
            {
                config.CompanionSelectionDecoupled = decoupled;
                config.CompanionRandomEnabled = random;
                config.CompanionImpostorSkinId = impostor;
                config.CompanionProviderVariantId = variant;
                config.Selections["osty"] = selection;
            }

            Set(decoupled: false, random: false, impostor: null, variant: null, SkinCatalog.BaseOptionId);
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == OstySkinChoices.FollowOwnerOptionId,
                "未解耦且随从配置为 __base__ 时，战斗内下拉应显示「跟随角色皮肤」（godot.log:L3224）。");
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == OstySkinChoices.Current("osty"),
                "战斗内随从显示选择必须与选人界面 OstySkinChoices.Current 一致。");

            Set(decoupled: false, random: false, impostor: null, variant: null, "OwnerDerivedPack");
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == OstySkinChoices.FollowOwnerOptionId,
                "未解耦状态下即使随从组已推导到具体皮肤包，下拉仍应显示「跟随角色皮肤」。");

            Set(decoupled: true, random: false, impostor: null, variant: null, SkinCatalog.BaseOptionId);
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == SkinCatalog.BaseOptionId,
                "已解耦且随从配置为 __base__ 时，战斗内下拉应显示「游戏默认」。");

            Set(decoupled: true, random: false, impostor: null, variant: null, "ManualCompanionPack");
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == "ManualCompanionPack",
                "已解耦且手动选中具体随从皮肤包时，战斗内下拉应显示对应皮肤包。");

            const string sampleImpostorSkinId = "OstyDefectImpostor.ground_defect";
            Set(decoupled: true, random: false, impostor: sampleImpostorSkinId, variant: null, SkinCatalog.BaseOptionId);
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") ==
                    OstyImpostorBridge.CreateOptionId(sampleImpostorSkinId),
                "已解耦且设置了独立随从 Mod 皮肤时，战斗内下拉应显示对应独立随从选项。");

            Set(decoupled: false, random: true, impostor: sampleImpostorSkinId, variant: null, "ManualCompanionPack");
            Require(CharacterAppearanceScreen.ResolveCompanionDisplaySelection("osty") == RandomCharacterSkinPolicy.OptionId,
                "随从随机皮肤开启时，优先级必须高于跟随角色皮肤与独立随从选项。");
        }
        finally
        {
            config.CompanionSelectionDecoupled = oldDecoupled;
            config.CompanionRandomEnabled = oldRandom;
            config.CompanionImpostorSkinId = oldImpostor;
            config.CompanionProviderVariantId = oldVariant;
            if (hadSelection)
            {
                config.Selections["osty"] = oldSelection!;
            }
            else
            {
                config.Selections.Remove("osty");
            }

            configLoadedField.SetValue(null, oldConfigLoaded);
        }
    }

    private static void VerifyRefreshCompanionGroupShortCircuitPolicy()
    {
        Require(CharacterAppearanceRuntime.ShouldReturnAfterVanillaSummonReset(
                    SkinCatalog.BaseOptionId,
                    companionSelectionDecoupled: true),
            "已解耦的「游戏默认」还原原版骨架后应提前返回，不重复触发主人运行时回放。");
        Require(!CharacterAppearanceRuntime.ShouldReturnAfterVanillaSummonReset(
                    SkinCatalog.BaseOptionId,
                    companionSelectionDecoupled: false),
            "「跟随角色皮肤」即使随从分组配置为 __base__ 也不能提前返回，必须继续回放主人运行时外观与布局（godot.log:L3224）。");
        Require(!CharacterAppearanceRuntime.ShouldReturnAfterVanillaSummonReset(
                    "ManualCompanionPack",
                    companionSelectionDecoupled: true),
            "选中具体随从皮肤包时不应按原版骨架还原短路。");
        Require(!CharacterAppearanceRuntime.ShouldReturnAfterVanillaSummonReset(
                    "OwnerDerivedPack",
                    companionSelectionDecoupled: false),
            "跟随模式推导出具体随从皮肤包时不应短路。");
        Require(!CharacterAppearanceRuntime.ShouldReturnAfterVanillaSummonReset(
                    null,
                    companionSelectionDecoupled: true),
            "空选择不应误判为 __base__ 原版短路。");
    }

    private static void VerifyInRunApplyAndResetWiring()
    {
        var applyMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "ApplyCompanionSkinSelection")
                          ?? throw new InvalidOperationException("缺少 CharacterAppearanceScreen.ApplyCompanionSkinSelection。");
        var applyCalls = PatchProcessor.GetOriginalInstructions(applyMethod)
            .Select(instruction => instruction.operand)
            .OfType<MethodInfo>()
            .Select(method => method.Name)
            .ToList();
        Require(applyCalls.Contains(nameof(SkinService.RestoreCompanionFollow)),
            "ApplyCompanionSkinSelection 必须处理跟随角色皮肤并调用 SkinService.RestoreCompanionFollow（godot.log:L3224）。");

        var lastReapplyIndex = applyCalls.LastIndexOf(nameof(SkinService.ReapplyCompanionImpostorSkin));
        var lastRefreshIndex = applyCalls.LastIndexOf(nameof(CharacterAppearanceRuntime.RefreshCompanionGroup));
        Require(lastReapplyIndex >= 0 && lastRefreshIndex > lastReapplyIndex,
            "切离独立随从 Mod（含切回跟随角色皮肤）时，必须先让独立 Mod 让出身体（ReapplyCompanionImpostorSkin），再刷新随从外观（RefreshCompanionGroup）（godot.log:L3224）。");

        var resetMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "ResetSkin")
                          ?? throw new InvalidOperationException("缺少 CharacterAppearanceScreen.ResetSkin。");
        var resetCalls = PatchProcessor.GetOriginalInstructions(resetMethod)
            .Select(instruction => instruction.operand)
            .OfType<MethodInfo>()
            .Select(method => method.Name)
            .ToList();
        Require(resetCalls.Contains("ApplyCompanionSkinSelection"),
            "ResetSkin 重置随从外观时必须走 ApplyCompanionSkinSelection 恢复跟随角色皮肤，而不是强制写死 __base__（godot.log:L3224）。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
