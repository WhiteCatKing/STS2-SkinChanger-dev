using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using STS2SkinChanger;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

internal static class SettingsScreenEntryTogglesTests
{
    private static readonly Dictionary<Node, Node?> Parents = new();
    private static readonly Dictionary<Node, List<Node>> Children = new();
    private static readonly Dictionary<Node, string> Names = new();
    private static readonly Dictionary<Node, Node?> Owners = new();
    private static readonly Dictionary<Node, bool> UniqueInOwner = new();
    private static readonly Dictionary<Node, bool> InsideTree = new();
    private static readonly Dictionary<CanvasItem, bool> Visibilities = new();
    private static readonly Dictionary<CanvasItem, Material?> Materials = new();
    private static readonly Dictionary<Control, Vector2> MinSizes = new();
    private static readonly Dictionary<Control, Control.SizeFlags> SizeFlagsH = new();
    private static readonly Dictionary<Control, Control.SizeFlags> SizeFlagsV = new();
    private static readonly Dictionary<Control, Theme?> Themes = new();
    private static readonly Dictionary<Control, Control.MouseFilterEnum> MouseFilters = new();
    private static readonly Dictionary<Control, Control.FocusModeEnum> FocusModes = new();
    private static readonly Dictionary<Node, Node.ProcessModeEnum> ProcessModes = new();
    private static readonly Dictionary<(Control, string), int> ThemeConstants = new();
    private static readonly Dictionary<RichTextLabel, string> LabelTexts = new();
    private static readonly Dictionary<Node, Dictionary<string, Node>> SpecialNodePaths = new();
    private static readonly ConditionalWeakTable<NodePath, string> NodePaths = new();
    private static readonly ConditionalWeakTable<StringName, string> StringNames = new();

    private static readonly List<string> WarnLogs = [];
    private static readonly List<string> ErrorLogs = [];
    private static readonly List<string> PauseSyncCalls = [];

    private static string _testConfigDir = string.Empty;
    private static string _testConfigPath = string.Empty;
    private static string _testLanguage = "zhs";
    private static int _updateNavigationCalls;
    private static int _refreshSizeCalls;
    private static bool _throwOnGetNode;

    private static readonly FieldInfo TickedImageField =
        AccessTools.Field(typeof(NTickbox), "_tickedImage")
        ?? throw new InvalidOperationException("找不到 NTickbox._tickedImage。");

    private static readonly FieldInfo NotTickedImageField =
        AccessTools.Field(typeof(NTickbox), "_notTickedImage")
        ?? throw new InvalidOperationException("找不到 NTickbox._notTickedImage。");

    private static readonly FieldInfo ConfigLoadedField =
        AccessTools.Field(typeof(SkinService), "_configLoaded")
        ?? throw new InvalidOperationException("找不到 SkinService._configLoaded。");

    private static readonly PropertyInfo ConfigProperty =
        AccessTools.Property(typeof(SkinService), nameof(SkinService.Config))
        ?? throw new InvalidOperationException("找不到 SkinService.Config。");

    private static readonly MethodInfo PanelContentSetter =
        AccessTools.PropertySetter(typeof(NSettingsPanel), nameof(NSettingsPanel.Content))
        ?? throw new InvalidOperationException("找不到 NSettingsPanel.Content setter。");

    internal static void Run()
    {
        VerifyPatchTargetsAndCompendiumSync();

        var tempDir = Directory.CreateTempSubdirectory("sts2-settings-entry-toggles-");
        var harmony = new Harmony("Gurio.SkinChanger.Tests.SettingsScreenEntryToggles");
        var previousConfigLoaded = (bool)ConfigLoadedField.GetValue(null)!;
        var previousConfig = ConfigProperty.GetValue(null);
        try
        {
            _testConfigDir = tempDir.FullName;
            _testConfigPath = Path.Combine(tempDir.FullName, "skin_changer.json");
            ResetSkinServiceConfig();
            InstallStubs(harmony);

            VerifyLocalizationAndFallback();
            VerifyAttachSyncAndNoDuplicates();
            VerifyFallbackToBottomWhenCreditsMissing();
            VerifyMissingTemplateSkipsCleanly();
            VerifyExceptionIsolation();
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            ResetState();
            ConfigLoadedField.SetValue(null, previousConfigLoaded);
            ConfigProperty.SetValue(null, previousConfig);
            try { tempDir.Delete(recursive: true); } catch { }
        }

        Console.WriteLine(
            "Settings screen entry toggles passed: insert before Credits, missing-Credits fallback, native template clone, bidirectional SkinService sync, pause-menu sync, no duplicate rows, missing-template guard, localization fallback.");
    }

    private static void VerifyPatchTargetsAndCompendiumSync()
    {
        var patchHarmony = new Harmony("Gurio.SkinChanger.Tests.SettingsScreenEntryToggles.PatchTargets");
        try
        {
            patchHarmony.CreateClassProcessor(typeof(SettingsScreenEntryTogglesPatch)).Patch();
            foreach (var methodName in new[] { nameof(NSettingsScreen._Ready), nameof(NSettingsScreen.OnSubmenuOpened) })
            {
                var target = AccessTools.Method(typeof(NSettingsScreen), methodName)
                    ?? throw new InvalidOperationException("游戏缺少 NSettingsScreen." + methodName);
                Require(Harmony.GetPatchInfo(target)?.Owners.Contains(patchHarmony.Id) == true,
                    "SettingsScreenEntryTogglesPatch 未挂上 NSettingsScreen." + methodName);
            }
        }
        finally
        {
            patchHarmony.UnpatchAll(patchHarmony.Id);
        }

        var compendiumScreen = typeof(Entry).Assembly.GetType("STS2SkinChanger.Ui.AncientCompendiumScreen", true)!;
        var onOpened = AccessTools.Method(compendiumScreen, "OnSubmenuOpened")
            ?? throw new InvalidOperationException("找不到 AncientCompendiumScreen.OnSubmenuOpened。");
        var calls = PatchProcessor.GetOriginalInstructions(onOpened)
            .Select(instruction => instruction.operand)
            .OfType<MethodInfo>()
            .ToArray();
        Require(calls.Any(m => m.DeclaringType == typeof(SkinService) &&
                               m.Name == nameof(SkinService.ShouldShowInRunAppearanceEntry)),
            "图鉴「其他」页打开时必须从 SkinService 同步局内外观入口开关状态。");
        Require(calls.Any(m => m.DeclaringType == typeof(BaseButton) &&
                               m.Name == nameof(BaseButton.SetPressedNoSignal)),
            "图鉴「其他」页打开时必须无信号同步 _inRunEntryToggle 勾选状态。");
    }

    private static void VerifyLocalizationAndFallback()
    {
        _testLanguage = "zhs";
        Require(ModLocalization.Get(ModText.SettingsShowPauseAppearanceEntry) == "暂停菜单显示『外观』入口",
            "简体中文外观设置文案不匹配。");
        Require(ModLocalization.Get(ModText.SettingsShowPauseBackgroundEntry) == "暂停菜单显示『背景』入口",
            "简体中文背景设置文案不匹配。");

        _testLanguage = "eng";
        var engAppearance = ModLocalization.Get(ModText.SettingsShowPauseAppearanceEntry);
        var engBackground = ModLocalization.Get(ModText.SettingsShowPauseBackgroundEntry);
        Require(!string.IsNullOrWhiteSpace(engAppearance) && engAppearance.Contains("Appearance", StringComparison.Ordinal),
            "英文外观设置文案缺失。");
        Require(!string.IsNullOrWhiteSpace(engBackground) && engBackground.Contains("Background", StringComparison.Ordinal),
            "英文背景设置文案缺失。");

        _testLanguage = "fra";
        Require(ModLocalization.Get(ModText.SettingsShowPauseAppearanceEntry) == engAppearance &&
                ModLocalization.Get(ModText.SettingsShowPauseBackgroundEntry) == engBackground,
            "未列出语言应回落英文。");

        _testLanguage = "zhs";
    }

    private static void VerifyAttachSyncAndNoDuplicates()
    {
        ResetState();
        ResetSkinServiceConfig();
        _testLanguage = "zhs";

        var stack = Bare<Control>();
        var pauseMenu = Bare<NPauseMenu>();
        AttachChild(stack, pauseMenu);

        var (screen, panel, content, templateRow) = BuildSettingsScreenWithTemplate(stack, includeCredits: true);
        var baselineChildCount = ChildList(content).Count;

        // First open: injects two dividers + two rows immediately before CreditsDivider / Credits.
        SettingsScreenEntryToggles.Attach(screen);

        Require(ErrorLogs.Count == 0 && WarnLogs.Count == 0,
            $"正常注入不应记错误或警告：errors={ErrorLogs.Count}, warns={WarnLogs.Count}");
        Require(ChildList(content).Count == baselineChildCount + 4,
            $"首次注入应插入 2 条分隔线与 2 行设置项，实际总子节点数={ChildList(content).Count}（基线 {baselineChildCount}）。");

        var appearanceRow = FindChildByName(content, SettingsScreenEntryToggles.AppearanceRowName) as MarginContainer;
        var backgroundRow = FindChildByName(content, SettingsScreenEntryToggles.BackgroundRowName) as MarginContainer;
        Require(appearanceRow != null && backgroundRow != null, "找不到新注入的外观或背景设置行。");
        Require(appearanceRow!.GetType() == typeof(MarginContainer) && backgroundRow!.GetType() == typeof(MarginContainer),
            "新注入行容器必须为干净的 MarginContainer，不能附带原版 HoverTip 脚本。");
        Require(MinSizes[appearanceRow] == MinSizes[templateRow] &&
                ThemeConstants[(appearanceRow, "margin_left")] == 12 &&
                ThemeConstants[(appearanceRow, "margin_right")] == 12,
            "新注入行必须继承模板行的尺寸与边距布局。");

        // Verify exact order before CreditsDivider / Credits with native divider-row rhythm.
        string[] expectedOrder =
        [
            "FastModeDivider",
            "FastMode",
            SettingsScreenEntryToggles.AppearanceDividerName,
            SettingsScreenEntryToggles.AppearanceRowName,
            SettingsScreenEntryToggles.BackgroundDividerName,
            SettingsScreenEntryToggles.BackgroundRowName,
            "CreditsDivider",
            "Credits",
            "ResetGameplayDivider",
            "ResetGameplay"
        ];
        RequireChildOrder(content, expectedOrder, "首次注入应位于制作者名单（CreditsDivider / Credits）之前并保持分隔线节奏");
        RequireAlternatingDividerRowCadence(content, "首次注入后分隔线与行交替节奏");

        var appearanceLabel = FindChildByName(appearanceRow!, SettingsScreenEntryToggles.LabelNodeName) as RichTextLabel;
        var backgroundLabel = FindChildByName(backgroundRow!, SettingsScreenEntryToggles.LabelNodeName) as RichTextLabel;
        Require(appearanceLabel != null && LabelTexts.GetValueOrDefault(appearanceLabel) == "暂停菜单显示『外观』入口",
            "外观行标签文案未绑定。");
        Require(backgroundLabel != null && LabelTexts.GetValueOrDefault(backgroundLabel) == "暂停菜单显示『背景』入口",
            "背景行标签文案未绑定。");

        var appearanceTickbox = FindChildByName(appearanceRow!, SettingsScreenEntryToggles.TickboxNodeName) as SettingsScreenEntryTickbox;
        var backgroundTickbox = FindChildByName(backgroundRow!, SettingsScreenEntryToggles.TickboxNodeName) as SettingsScreenEntryTickbox;
        Require(appearanceTickbox != null && backgroundTickbox != null, "新注入行缺少原生 NSettingsTickbox 子类控件。");
        Require(FocusModes[appearanceTickbox!] == Control.FocusModeEnum.All &&
                FocusModes[backgroundTickbox!] == Control.FocusModeEnum.All,
            "新注入勾选框必须启用 FocusMode.All 以支持键盘和手柄焦点导航。");

        var appearanceVisuals = FindChildByName(appearanceTickbox!, SettingsScreenEntryToggles.TickboxVisualsNodeName);
        var appearanceReticle = FindChildByName(appearanceTickbox!, SettingsScreenEntryToggles.SelectionReticleNodeName);
        Require(appearanceVisuals != null && ReferenceEquals(Owners.GetValueOrDefault(appearanceVisuals), appearanceTickbox) &&
                UniqueInOwner.GetValueOrDefault(appearanceVisuals) && appearanceReticle != null,
            "勾选框必须挂好唯一名子节点 %TickboxVisuals 与 SelectionReticle。");

        Require(_updateNavigationCalls >= 1 && _refreshSizeCalls >= 1,
            $"首次注入后必须刷新面板焦点导航与尺寸：nav={_updateNavigationCalls}, size={_refreshSizeCalls}。");

        // Initial state matches SkinService defaults (both true).
        Require(appearanceTickbox!.IsTicked && backgroundTickbox!.IsTicked,
            "默认配置下两项勾选框初始均应为勾选状态。");
        Require(Visibilities[(Control)TickedImageField.GetValue(appearanceTickbox)!] &&
                !Visibilities[(Control)NotTickedImageField.GetValue(appearanceTickbox)!],
            "勾选状态应同步反映到原生 Ticked/NotTicked 视觉节点。");

        // Repeated Attach calls (re-opening settings screen) must not duplicate rows or dividers.
        var navBeforeRepeat = _updateNavigationCalls;
        SettingsScreenEntryToggles.Attach(screen);
        SettingsScreenEntryToggles.Attach(screen);
        SettingsScreenEntryToggles.Attach(screen);
        Require(ChildList(content).Count == baselineChildCount + 4,
            $"重复注入不应多出行，实际子节点数={ChildList(content).Count}。");
        RequireChildOrder(content, expectedOrder, "重复打开设置页后顺序必须保持不变");
        Require(_updateNavigationCalls == navBeforeRepeat,
            "行已存在且顺序正确时只应刷新状态，不应重复重建布局。");

        // If existing rows/dividers were displaced, re-opening must restore exact order via MoveChild without duplicating rows.
        var bgDivider = FindChildByName(content, SettingsScreenEntryToggles.BackgroundDividerName)!;
        var creditsRow = FindChildByName(content, "Credits")!;
        var list = ChildList(content);
        list.Remove(appearanceRow!);
        list.Add(appearanceRow!);
        list.Remove(bgDivider);
        list.Insert(list.IndexOf(creditsRow), bgDivider);
        var navBeforeRepair = _updateNavigationCalls;
        var sizeBeforeRepair = _refreshSizeCalls;
        SettingsScreenEntryToggles.Attach(screen);
        Require(ChildList(content).Count == baselineChildCount + 4,
            $"重排修复后不应多出行，实际子节点数={ChildList(content).Count}。");
        RequireChildOrder(content, expectedOrder, "已存在行顺序错位时重复打开必须通过 MoveChild 恢复至 Credits 之前");
        RequireAlternatingDividerRowCadence(content, "重排修复后分隔线与行交替节奏");
        Require(_updateNavigationCalls > navBeforeRepair && _refreshSizeCalls > sizeBeforeRepair,
            "重排修复后必须刷新焦点导航与面板高度。");

        // Direction A: external config change (e.g. pause-menu corner or compendium) -> settings screen syncs on reopen.
        SkinService.SetShowInRunAppearanceEntry(false);
        SkinService.SetShowInRunBackgroundEntry(false);
        SettingsScreenEntryToggles.Attach(screen);
        Require(!appearanceTickbox!.IsTicked && !backgroundTickbox!.IsTicked,
            "外部关闭两个入口后，再次打开设置页时两项勾选框必须同步为未勾选。");
        Require(!Visibilities[(Control)TickedImageField.GetValue(appearanceTickbox)!] &&
                Visibilities[(Control)NotTickedImageField.GetValue(appearanceTickbox)!],
            "未勾选状态应同步更新原生 Ticked/NotTicked 视觉。");
        Require(ChildList(content).Count == baselineChildCount + 4,
            "同步状态后子节点总数必须保持不变。");

        // Direction B: user ticks both back on in settings screen -> SkinService & persisted config & sibling pause menu update.
        PauseSyncCalls.Clear();
        InvokeProtected(appearanceTickbox!, "OnTick");
        InvokeProtected(backgroundTickbox!, "OnTick");
        Require(SkinService.ShouldShowInRunAppearanceEntry() && SkinService.ShouldShowInRunBackgroundEntry(),
            "在设置页勾回两项后，SkinService 接口必须立即返回 true。");
        var reloadedOn = SkinConfig.Load(_testConfigPath);
        Require(reloadedOn.ShowInRunAppearanceEntry && reloadedOn.ShowInRunBackgroundEntry,
            "在设置页勾回两项后，落盘配置必须持久化为 true。");
        Require(PauseSyncCalls.Contains("Appearance") &&
                PauseSyncCalls.Contains("Background") &&
                PauseSyncCalls.Contains("CornerToggles"),
            $"在局内设置页切换开关应同步同级暂停菜单按钮与角落开关，实际记录：[{string.Join(", ", PauseSyncCalls)}]。");

        // Toggle back off via OnUntick and re-verify persistence + reopen sync.
        InvokeProtected(appearanceTickbox!, "OnUntick");
        InvokeProtected(backgroundTickbox!, "OnUntick");
        Require(!SkinService.ShouldShowInRunAppearanceEntry() && !SkinService.ShouldShowInRunBackgroundEntry(),
            "取消勾选后 SkinService 必须立即返回 false。");
        var reloadedOff = SkinConfig.Load(_testConfigPath);
        Require(!reloadedOff.ShowInRunAppearanceEntry && !reloadedOff.ShowInRunBackgroundEntry,
            "取消勾选后落盘配置必须持久化为 false。");

        // Re-sync after external flip back on one item only (asymmetric state).
        SkinService.SetShowInRunBackgroundEntry(true);
        SettingsScreenEntryToggles.Attach(screen);
        Require(!appearanceTickbox!.IsTicked && backgroundTickbox!.IsTicked,
            "两项开关状态必须相互独立并准确同步。");
        Require(ChildList(content).Count == baselineChildCount + 4,
            "多次往返同步后不得产生重复行。");
    }

    private static void VerifyFallbackToBottomWhenCreditsMissing()
    {
        ResetState();
        ResetSkinServiceConfig();
        _testLanguage = "zhs";

        var stack = Bare<Control>();
        var (screen, _, content, _) = BuildSettingsScreenWithTemplate(stack, includeCredits: false);
        var baselineChildCount = ChildList(content).Count;

        SettingsScreenEntryToggles.Attach(screen);

        Require(ErrorLogs.Count == 0 && WarnLogs.Count == 1,
            $"找不到制作者名单行时应记一条警告日志且不报错：warns={WarnLogs.Count}, errors={ErrorLogs.Count}。");
        Require(ChildList(content).Count == baselineChildCount + 4,
            $"回落追加到末尾时应插入 2 条分隔线与 2 行设置项，实际子节点数={ChildList(content).Count}。");

        string[] expectedFallbackOrder =
        [
            "FastModeDivider",
            "FastMode",
            "ResetGameplayDivider",
            "ResetGameplay",
            SettingsScreenEntryToggles.AppearanceDividerName,
            SettingsScreenEntryToggles.AppearanceRowName,
            SettingsScreenEntryToggles.BackgroundDividerName,
            SettingsScreenEntryToggles.BackgroundRowName
        ];
        RequireChildOrder(content, expectedFallbackOrder, "找不到 Credits 行时应回落追加到末尾并保持分隔线节奏");
        RequireAlternatingDividerRowCadence(content, "回落追加到末尾后分隔线与行交替节奏");
        Require(_updateNavigationCalls >= 1 && _refreshSizeCalls >= 1,
            "回落追加后仍须刷新焦点导航与面板高度。");

        // Repeat attach in fallback mode must keep order without duplicating rows or spamming logs.
        var warnsBeforeRepeat = WarnLogs.Count;
        SettingsScreenEntryToggles.Attach(screen);
        Require(ChildList(content).Count == baselineChildCount + 4,
            "回落模式下重复打开不得多出行。");
        RequireChildOrder(content, expectedFallbackOrder, "回落模式下重复打开顺序必须保持在末尾");
        Require(WarnLogs.Count == warnsBeforeRepeat,
            "回落模式下行已存在且顺序不变时不应重复刷屏警告日志。");
    }

    private static void VerifyMissingTemplateSkipsCleanly()
    {
        ResetState();
        var screen = Bare<NSettingsScreen>();
        var panel = Bare<NSettingsPanel>();
        var content = Bare<VBoxContainer>();
        PanelContentSetter.Invoke(panel, [content]);
        SpecialNodePaths[screen] = new Dictionary<string, Node>(StringComparer.Ordinal)
        {
            ["%GeneralSettings"] = panel
        };
        var onlyButtonRow = Bare<MarginContainer>();
        Names[onlyButtonRow] = "ResetGameplay";
        AttachChild(content, onlyButtonRow);

        SettingsScreenEntryToggles.Attach(screen);

        Require(ChildList(content).Count == 1,
            $"找不到可用模板时不得注入任何行，实际子节点数={ChildList(content).Count}。");
        Require(WarnLogs.Count >= 1 && ErrorLogs.Count == 0,
            $"找不到可用模板时应记一条警告日志且不报错：warns={WarnLogs.Count}, errors={ErrorLogs.Count}。");
    }

    private static void VerifyExceptionIsolation()
    {
        ResetState();
        var screen = Bare<NSettingsScreen>();
        _throwOnGetNode = true;
        try
        {
            var postfix = AccessTools.Method(typeof(SettingsScreenEntryTogglesPatch), "Postfix")
                ?? throw new InvalidOperationException("找不到 SettingsScreenEntryTogglesPatch.Postfix。");
            postfix.Invoke(null, [screen]);
        }
        finally
        {
            _throwOnGetNode = false;
        }

        Require(ErrorLogs.Count >= 1, "注入抛异常时必须捕获并记录日志，不能让设置页崩溃。");
    }

    private static (NSettingsScreen Screen, NSettingsPanel Panel, VBoxContainer Content, Control TemplateRow)
        BuildSettingsScreenWithTemplate(Control parentStack, bool includeCredits)
    {
        var screen = Bare<NSettingsScreen>();
        AttachChild(parentStack, screen);

        var panel = Bare<NSettingsPanel>();
        var content = Bare<VBoxContainer>();
        PanelContentSetter.Invoke(panel, [content]);
        InsideTree[panel] = false;
        InsideTree[content] = true;
        SpecialNodePaths[screen] = new Dictionary<string, Node>(StringComparer.Ordinal)
        {
            ["%GeneralSettings"] = panel
        };

        var divider = Bare<ColorRect>();
        Names[divider] = "FastModeDivider";
        UniqueInOwner[divider] = true;
        Visibilities[divider] = true;
        AttachChild(content, divider);

        // Vanilla row carries a hover-tip MarginContainer subclass and NFastModeTickbox.
        var templateRow = Bare<NFastModeHoverTip>();
        Names[templateRow] = "FastMode";
        MinSizes[templateRow] = new Vector2(0f, 64f);
        SizeFlagsH[templateRow] = Control.SizeFlags.Fill;
        SizeFlagsV[templateRow] = Control.SizeFlags.Fill;
        MouseFilters[templateRow] = Control.MouseFilterEnum.Pass;
        ThemeConstants[(templateRow, "margin_left")] = 12;
        ThemeConstants[(templateRow, "margin_top")] = 0;
        ThemeConstants[(templateRow, "margin_right")] = 12;
        ThemeConstants[(templateRow, "margin_bottom")] = 0;
        AttachChild(content, templateRow);

        var templateLabel = Bare<MegaRichTextLabel>();
        Names[templateLabel] = "Label";
        LabelTexts[templateLabel] = "Fast Mode";
        AttachChild(templateRow, templateLabel);

        var templateTickbox = Bare<NFastModeTickbox>();
        Names[templateTickbox] = "FastModeTickbox";
        MinSizes[templateTickbox] = new Vector2(320f, 64f);
        SizeFlagsH[templateTickbox] = Control.SizeFlags.ShrinkEnd;
        SizeFlagsV[templateTickbox] = Control.SizeFlags.Fill;
        FocusModes[templateTickbox] = Control.FocusModeEnum.All;
        MouseFilters[templateTickbox] = Control.MouseFilterEnum.Pass;
        ProcessModes[templateTickbox] = Node.ProcessModeEnum.Inherit;
        AttachChild(templateRow, templateTickbox);

        var templateVisuals = Bare<Control>();
        Names[templateVisuals] = "TickboxVisuals";
        UniqueInOwner[templateVisuals] = true;
        Owners[templateVisuals] = templateTickbox;
        AttachChild(templateTickbox, templateVisuals);

        var ticked = Bare<TextureRect>();
        Names[ticked] = "Ticked";
        Visibilities[ticked] = true;
        AttachChild(templateVisuals, ticked);

        var notTicked = Bare<TextureRect>();
        Names[notTicked] = "NotTicked";
        Visibilities[notTicked] = false;
        AttachChild(templateVisuals, notTicked);

        var templateReticle = Bare<Control>();
        Names[templateReticle] = "SelectionReticle";
        AttachChild(templateTickbox, templateReticle);

        if (includeCredits)
        {
            var creditsDivider = Bare<ColorRect>();
            Names[creditsDivider] = "CreditsDivider";
            UniqueInOwner[creditsDivider] = true;
            Visibilities[creditsDivider] = true;
            AttachChild(content, creditsDivider);

            var creditsRow = Bare<MarginContainer>();
            Names[creditsRow] = "Credits";
            UniqueInOwner[creditsRow] = true;
            Visibilities[creditsRow] = true;
            AttachChild(content, creditsRow);

            var creditsLabel = Bare<MegaRichTextLabel>();
            Names[creditsLabel] = "Label";
            LabelTexts[creditsLabel] = "Credits";
            AttachChild(creditsRow, creditsLabel);

            var creditsButton = Bare<NCreditsButton>();
            Names[creditsButton] = "CreditsButton";
            FocusModes[creditsButton] = Control.FocusModeEnum.All;
            AttachChild(creditsRow, creditsButton);
        }

        var resetDivider = Bare<ColorRect>();
        Names[resetDivider] = "ResetGameplayDivider";
        UniqueInOwner[resetDivider] = true;
        Visibilities[resetDivider] = true;
        AttachChild(content, resetDivider);

        var resetRow = Bare<MarginContainer>();
        Names[resetRow] = "ResetGameplay";
        Visibilities[resetRow] = true;
        AttachChild(content, resetRow);

        var resetLabel = Bare<MegaRichTextLabel>();
        Names[resetLabel] = "Label";
        LabelTexts[resetLabel] = "Reset Gameplay";
        AttachChild(resetRow, resetLabel);

        var resetButton = Bare<NResetGameplayButton>();
        Names[resetButton] = "ResetGameplayButton";
        FocusModes[resetButton] = Control.FocusModeEnum.All;
        AttachChild(resetRow, resetButton);

        return (screen, panel, content, templateRow);
    }

    private static void InstallStubs(Harmony harmony)
    {
        void Patch(MethodBase target, string prefix) =>
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(SettingsScreenEntryTogglesTests), prefix));

        Patch(AccessTools.Method(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Configuration), [typeof(string)])!, nameof(StubConfigurationPath));
        Patch(AccessTools.PropertyGetter(typeof(ModLocalization), nameof(ModLocalization.CurrentLanguage))!, nameof(StubCurrentLanguage));

        Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info), [typeof(string)])!, nameof(Skip));
        Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn), [typeof(string)])!, nameof(CaptureWarn));
        Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Error), [typeof(string)])!, nameof(CaptureError));

        Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)])!, nameof(StubValid));
        Patch(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)])!, nameof(StubNodePath));
        Patch(AccessTools.Constructor(typeof(NodePath), [typeof(string)])!, nameof(StubNodePathCtor));
        Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)])!, nameof(StubStringName));
        Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)])!, nameof(StubStringNameCtor));
        Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString), Type.EmptyTypes)!, nameof(StubStringNameToString));

        Patch(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)])!, nameof(StubGetNodeOrNull));
        Patch(typeof(Node).GetMethod(nameof(Node.GetParent), 0, Type.EmptyTypes)!, nameof(StubGetParent));
        Patch(AccessTools.Method(typeof(Node), nameof(Node.GetChildCount))!, nameof(StubGetChildCount));
        Patch(typeof(Node).GetMethod(nameof(Node.GetChild), 0, [typeof(int), typeof(bool)])!, nameof(StubGetChild));
        Patch(AccessTools.Method(typeof(Node), nameof(Node.AddChild))!, nameof(StubAddChild));
        Patch(AccessTools.Method(typeof(Node), nameof(Node.MoveChild), [typeof(Node), typeof(int)])!, nameof(StubMoveChild));
        Patch(AccessTools.Method(typeof(Node), nameof(Node.IsInsideTree))!, nameof(StubIsInsideTree));
        Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name))!, nameof(StubGetName));
        Patch(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name))!, nameof(StubSetName));
        Patch(AccessTools.PropertySetter(typeof(Node), nameof(Node.Owner))!, nameof(StubSetOwner));
        Patch(AccessTools.PropertySetter(typeof(Node), nameof(Node.UniqueNameInOwner))!, nameof(StubSetUniqueInOwner));
        Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.ProcessMode))!, nameof(StubGetProcessMode));
        Patch(AccessTools.PropertySetter(typeof(Node), nameof(Node.ProcessMode))!, nameof(StubSetProcessMode));
        Patch(AccessTools.Method(typeof(Node), "add_TreeExited")!, nameof(Skip));

        Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible))!, nameof(StubSetVisible));
        Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Modulate))!, nameof(Skip));
        Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Material))!, nameof(StubGetMaterial));
        Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Material))!, nameof(StubSetMaterial));

        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.Scale))!, nameof(Skip));
        Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.CustomMinimumSize))!, nameof(StubGetMinSize));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.CustomMinimumSize))!, nameof(StubSetMinSize));
        Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.SizeFlagsHorizontal))!, nameof(StubGetSizeFlagsH));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.SizeFlagsHorizontal))!, nameof(StubSetSizeFlagsH));
        Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.SizeFlagsVertical))!, nameof(StubGetSizeFlagsV));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.SizeFlagsVertical))!, nameof(StubSetSizeFlagsV));
        Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Theme))!, nameof(StubGetTheme));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.Theme))!, nameof(StubSetTheme));
        Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.MouseFilter))!, nameof(StubGetMouseFilter));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.MouseFilter))!, nameof(StubSetMouseFilter));
        Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.FocusMode))!, nameof(StubSetFocusMode));
        Patch(AccessTools.Method(typeof(Control), nameof(Control.HasThemeConstantOverride))!, nameof(StubHasThemeConstant));
        Patch(AccessTools.Method(typeof(Control), nameof(Control.GetThemeConstant))!, nameof(StubGetThemeConstant));
        Patch(AccessTools.Method(typeof(Control), nameof(Control.AddThemeConstantOverride))!, nameof(StubAddThemeConstant));

        Patch(AccessTools.PropertySetter(typeof(RichTextLabel), nameof(RichTextLabel.Text))!, nameof(StubSetLabelText));

        Patch(AccessTools.Method(typeof(NSettingsPanel), "UpdateNavigation")!, nameof(StubUpdateNavigation));
        Patch(AccessTools.Method(typeof(NSettingsPanel), "RefreshSize")!, nameof(StubRefreshSize));
        Patch(AccessTools.Method(typeof(NSettingsTickbox), "ConnectSignals")!, nameof(StubTickboxConnectSignals));

        Patch(AccessTools.Method(typeof(SettingsScreenEntryToggles), "CreateRowContainer")!, nameof(StubCreateRowContainer));
        Patch(AccessTools.Method(typeof(SettingsScreenEntryToggles), "CreateTickboxInstance")!, nameof(StubCreateTickboxInstance));
        Patch(AccessTools.Method(typeof(SettingsScreenEntryToggles), "DuplicateControl")!, nameof(StubDuplicateControl));
        Patch(AccessTools.Method(typeof(SettingsScreenEntryToggles), "DuplicateLabel")!, nameof(StubDuplicateLabel));

        Patch(AccessTools.Method(typeof(CharacterAppearancePauseMenu), nameof(CharacterAppearancePauseMenu.Attach))!, nameof(CaptureAppearancePauseSync));
        Patch(AccessTools.Method(typeof(BackgroundAppearancePauseMenu), nameof(BackgroundAppearancePauseMenu.Attach))!, nameof(CaptureBackgroundPauseSync));
        Patch(AccessTools.Method(typeof(PauseMenuEntryToggles), nameof(PauseMenuEntryToggles.Attach))!, nameof(CaptureCornerTogglesSync));
    }

    private static void ResetSkinServiceConfig()
    {
        ConfigLoadedField.SetValue(null, false);
        ConfigProperty.SetValue(null, new SkinConfig());
    }

    private static void ResetState()
    {
        Parents.Clear();
        Children.Clear();
        Names.Clear();
        Owners.Clear();
        UniqueInOwner.Clear();
        InsideTree.Clear();
        Visibilities.Clear();
        Materials.Clear();
        MinSizes.Clear();
        SizeFlagsH.Clear();
        SizeFlagsV.Clear();
        Themes.Clear();
        MouseFilters.Clear();
        FocusModes.Clear();
        ProcessModes.Clear();
        ThemeConstants.Clear();
        LabelTexts.Clear();
        SpecialNodePaths.Clear();
        NodePaths.Clear();
        StringNames.Clear();
        WarnLogs.Clear();
        ErrorLogs.Clear();
        PauseSyncCalls.Clear();
        _updateNavigationCalls = 0;
        _refreshSizeCalls = 0;
        _throwOnGetNode = false;
    }

    private static T Bare<T>() where T : class
    {
        var value = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }

    private static List<Node> ChildList(Node parent) =>
        Children.TryGetValue(parent, out var list) ? list : Children[parent] = [];

    private static void AttachChild(Node parent, Node child)
    {
        ChildList(parent).Add(child);
        Parents[child] = parent;
    }

    private static Node? FindChildByName(Node parent, string name) =>
        Children.TryGetValue(parent, out var list)
            ? list.FirstOrDefault(child => Names.GetValueOrDefault(child) == name)
            : null;

    private static void InvokeProtected(object instance, string methodName)
    {
        var method = AccessTools.Method(instance.GetType(), methodName)
            ?? throw new InvalidOperationException($"找不到 {instance.GetType().Name}.{methodName}");
        method.Invoke(instance, null);
    }

    private static void SimulateReadyRecursive(Node node)
    {
        foreach (var child in ChildList(node).ToArray())
        {
            SimulateReadyRecursive(child);
        }

        if (node is SettingsScreenEntryTickbox tickbox)
        {
            tickbox._Ready();
        }
    }

    private static bool Skip() => false;
    private static bool StubConfigurationPath(string name, ref string __result)
    {
        __result = Path.Combine(_testConfigDir, name);
        return false;
    }
    private static bool StubCurrentLanguage(ref string __result) { __result = _testLanguage; return false; }
    private static bool CaptureWarn(string message) { WarnLogs.Add(message); return false; }
    private static bool CaptureError(string message) { ErrorLogs.Add(message); return false; }
    private static bool CaptureAppearancePauseSync() { PauseSyncCalls.Add("Appearance"); return false; }
    private static bool CaptureBackgroundPauseSync() { PauseSyncCalls.Add("Background"); return false; }
    private static bool CaptureCornerTogglesSync() { PauseSyncCalls.Add("CornerToggles"); return false; }
    private static bool StubValid(GodotObject? instance, ref bool __result) { __result = instance != null; return false; }

    private static bool StubNodePath(string from, ref NodePath __result)
    {
        var path = Bare<NodePath>();
        NodePaths.AddOrUpdate(path, from ?? string.Empty);
        __result = path;
        return false;
    }

    private static bool StubNodePathCtor(NodePath __instance, string path)
    {
        GC.SuppressFinalize(__instance);
        NodePaths.AddOrUpdate(__instance, path ?? string.Empty);
        return false;
    }

    private static bool StubStringName(string from, ref StringName __result)
    {
        var name = Bare<StringName>();
        StringNames.AddOrUpdate(name, from ?? string.Empty);
        __result = name;
        return false;
    }

    private static bool StubStringNameCtor(StringName __instance, string name)
    {
        GC.SuppressFinalize(__instance);
        StringNames.AddOrUpdate(__instance, name ?? string.Empty);
        return false;
    }

    private static bool StubStringNameToString(StringName __instance, ref string __result)
    {
        __result = StringNames.TryGetValue(__instance, out var text) ? text : string.Empty;
        return false;
    }

    private static bool StubGetNodeOrNull(Node __instance, NodePath? path, ref Node? __result)
    {
        if (_throwOnGetNode)
        {
            throw new InvalidOperationException("simulated GetNodeOrNull failure");
        }

        var key = path != null && NodePaths.TryGetValue(path, out var text) ? text : null;
        if (key == null)
        {
            __result = null;
            return false;
        }

        if (SpecialNodePaths.TryGetValue(__instance, out var specials) && specials.TryGetValue(key, out var mapped))
        {
            __result = mapped;
            return false;
        }

        var normalized = key.StartsWith('%') ? key[1..] : key;
        var current = __instance;
        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = FindChildByName(current, segment);
            if (current == null)
            {
                break;
            }
        }

        __result = current;
        return false;
    }

    private static bool StubGetParent(Node __instance, ref Node? __result)
    {
        __result = Parents.GetValueOrDefault(__instance);
        return false;
    }

    private static bool StubGetChildCount(Node __instance, ref int __result)
    {
        __result = Children.TryGetValue(__instance, out var list) ? list.Count : 0;
        return false;
    }

    private static bool StubGetChild(Node __instance, int idx, ref Node __result)
    {
        __result = ChildList(__instance)[idx];
        return false;
    }

    private static bool StubAddChild(Node __instance, Node node)
    {
        AttachChild(__instance, node);
        if (InsideTree.GetValueOrDefault(__instance))
        {
            SimulateReadyRecursive(node);
        }

        return false;
    }

    private static bool StubMoveChild(Node __instance, Node childNode, int toIndex)
    {
        var list = ChildList(__instance);
        var oldIndex = list.FindIndex(item => ReferenceEquals(item, childNode));
        if (oldIndex < 0)
        {
            throw new InvalidOperationException("MoveChild 目标不是当前节点的子节点。");
        }

        if (toIndex < 0)
        {
            toIndex += list.Count;
        }

        if (toIndex < 0 || toIndex >= list.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(toIndex), $"MoveChild 索引越界：{toIndex}（count={list.Count}）");
        }

        list.RemoveAt(oldIndex);
        list.Insert(toIndex, childNode);
        return false;
    }

    private static bool StubIsInsideTree(Node __instance, ref bool __result)
    {
        __result = InsideTree.GetValueOrDefault(__instance);
        return false;
    }

    private static bool StubGetName(Node __instance, ref StringName __result)
    {
        var name = Bare<StringName>();
        StringNames.AddOrUpdate(name, Names.GetValueOrDefault(__instance, string.Empty));
        __result = name;
        return false;
    }

    private static bool StubSetName(Node __instance, StringName? value)
    {
        Names[__instance] = value != null && StringNames.TryGetValue(value, out var text) ? text : string.Empty;
        return false;
    }

    private static bool StubSetOwner(Node __instance, Node? value) { Owners[__instance] = value; return false; }
    private static bool StubSetUniqueInOwner(Node __instance, bool value) { UniqueInOwner[__instance] = value; return false; }
    private static bool StubGetProcessMode(Node __instance, ref Node.ProcessModeEnum __result) { __result = ProcessModes.GetValueOrDefault(__instance); return false; }
    private static bool StubSetProcessMode(Node __instance, Node.ProcessModeEnum value) { ProcessModes[__instance] = value; return false; }
    private static bool StubSetVisible(CanvasItem __instance, bool value) { Visibilities[__instance] = value; return false; }
    private static bool StubGetMaterial(CanvasItem __instance, ref Material? __result) { __result = Materials.GetValueOrDefault(__instance); return false; }
    private static bool StubSetMaterial(CanvasItem __instance, Material? value) { Materials[__instance] = value; return false; }
    private static bool StubGetMinSize(Control __instance, ref Vector2 __result) { __result = MinSizes.GetValueOrDefault(__instance); return false; }
    private static bool StubSetMinSize(Control __instance, Vector2 value) { MinSizes[__instance] = value; return false; }
    private static bool StubGetSizeFlagsH(Control __instance, ref Control.SizeFlags __result) { __result = SizeFlagsH.GetValueOrDefault(__instance); return false; }
    private static bool StubSetSizeFlagsH(Control __instance, Control.SizeFlags value) { SizeFlagsH[__instance] = value; return false; }
    private static bool StubGetSizeFlagsV(Control __instance, ref Control.SizeFlags __result) { __result = SizeFlagsV.GetValueOrDefault(__instance); return false; }
    private static bool StubSetSizeFlagsV(Control __instance, Control.SizeFlags value) { SizeFlagsV[__instance] = value; return false; }
    private static bool StubGetTheme(Control __instance, ref Theme? __result) { __result = Themes.GetValueOrDefault(__instance); return false; }
    private static bool StubSetTheme(Control __instance, Theme? value) { Themes[__instance] = value; return false; }
    private static bool StubGetMouseFilter(Control __instance, ref Control.MouseFilterEnum __result) { __result = MouseFilters.GetValueOrDefault(__instance); return false; }
    private static bool StubSetMouseFilter(Control __instance, Control.MouseFilterEnum value) { MouseFilters[__instance] = value; return false; }
    private static bool StubSetFocusMode(Control __instance, Control.FocusModeEnum value) { FocusModes[__instance] = value; return false; }

    private static bool StubHasThemeConstant(Control __instance, StringName name, ref bool __result)
    {
        var key = StringNames.TryGetValue(name, out var text) ? text : string.Empty;
        __result = ThemeConstants.ContainsKey((__instance, key));
        return false;
    }

    private static bool StubGetThemeConstant(Control __instance, StringName name, ref int __result)
    {
        var key = StringNames.TryGetValue(name, out var text) ? text : string.Empty;
        __result = ThemeConstants.GetValueOrDefault((__instance, key));
        return false;
    }

    private static bool StubAddThemeConstant(Control __instance, StringName name, int constant)
    {
        var key = StringNames.TryGetValue(name, out var text) ? text : string.Empty;
        ThemeConstants[(__instance, key)] = constant;
        return false;
    }

    private static bool StubSetLabelText(RichTextLabel __instance, string value)
    {
        LabelTexts[__instance] = value;
        return false;
    }

    private static bool StubUpdateNavigation() { _updateNavigationCalls++; return false; }
    private static bool StubRefreshSize() { _refreshSizeCalls++; return false; }

    private static bool StubTickboxConnectSignals(NSettingsTickbox __instance)
    {
        var visuals = FindChildByName(__instance, SettingsScreenEntryToggles.TickboxVisualsNodeName)
            ?? throw new InvalidOperationException("模拟 ConnectSignals 找不到 TickboxVisuals。");
        var ticked = FindChildByName(visuals, "Ticked") as Control
            ?? throw new InvalidOperationException("模拟 ConnectSignals 找不到 TickboxVisuals/Ticked。");
        var notTicked = FindChildByName(visuals, "NotTicked") as Control
            ?? throw new InvalidOperationException("模拟 ConnectSignals 找不到 TickboxVisuals/NotTicked。");
        TickedImageField.SetValue(__instance, ticked);
        NotTickedImageField.SetValue(__instance, notTicked);
        return false;
    }

    private static bool StubCreateRowContainer(ref MarginContainer __result)
    {
        __result = Bare<MarginContainer>();
        return false;
    }

    private static bool StubCreateTickboxInstance(ref SettingsScreenEntryTickbox __result)
    {
        __result = Bare<SettingsScreenEntryTickbox>();
        return false;
    }

    private static bool StubDuplicateControl(Control template, ref Control __result)
    {
        __result = CloneSubtree(template);
        return false;
    }

    private static bool StubDuplicateLabel(RichTextLabel template, ref RichTextLabel __result)
    {
        __result = (RichTextLabel)CloneSubtree(template);
        return false;
    }

    private static Control CloneSubtree(Control source)
    {
        var clone = (Control)RuntimeHelpers.GetUninitializedObject(source.GetType());
        GC.SuppressFinalize(clone);
        Names[clone] = Names.GetValueOrDefault(source, string.Empty);
        if (Visibilities.TryGetValue(source, out var visible)) Visibilities[clone] = visible;
        if (MinSizes.TryGetValue(source, out var minSize)) MinSizes[clone] = minSize;
        if (SizeFlagsH.TryGetValue(source, out var sh)) SizeFlagsH[clone] = sh;
        if (SizeFlagsV.TryGetValue(source, out var sv)) SizeFlagsV[clone] = sv;
        if (MouseFilters.TryGetValue(source, out var mf)) MouseFilters[clone] = mf;
        foreach (var child in ChildList(source))
        {
            if (child is Control childControl)
            {
                AttachChild(clone, CloneSubtree(childControl));
            }
        }

        return clone;
    }

    private static void RequireChildOrder(Node parent, string[] expectedNames, string context)
    {
        var actualNames = ChildList(parent).Select(child => Names.GetValueOrDefault(child, string.Empty)).ToArray();
        Require(actualNames.SequenceEqual(expectedNames),
            $"{context}：期望 [{string.Join(", ", expectedNames)}]，实际 [{string.Join(", ", actualNames)}]。");
    }

    private static void RequireAlternatingDividerRowCadence(Node parent, string context)
    {
        var children = ChildList(parent);
        for (var index = 1; index < children.Count; index++)
        {
            var prevIsDivider = children[index - 1] is ColorRect;
            var currIsDivider = children[index] is ColorRect;
            Require(prevIsDivider != currIsDivider,
                $"{context}：索引 {index - 1}({Names.GetValueOrDefault(children[index - 1])}) 与 {index}({Names.GetValueOrDefault(children[index])}) 违反分隔线/行交替节奏。");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
