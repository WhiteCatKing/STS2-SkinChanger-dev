using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class InspectSignatureSwitchClickTests
{
    private static readonly Assembly Mod = typeof(Entry).Assembly;
    private static readonly Type ServiceType = Mod.GetType("STS2SkinChanger.Core.SkinService", true)!;
    private static readonly Type ConfigType = Mod.GetType("STS2SkinChanger.Core.SkinConfig", true)!;
    private static readonly Type CatalogType = Mod.GetType("STS2SkinChanger.Catalog.SkinCatalog", true)!;
    private static readonly Type ExternalBridgeType = Mod.GetType("STS2SkinChanger.Core.ExternalCardVisualBridge", true)!;
    private static readonly Type DisplayPatchType = Mod.GetType("STS2SkinChanger.Ui.CardInspectSkinDisplayPatch", true)!;
    private static readonly Type SetCardSyncPatchType = Mod.GetType("STS2SkinChanger.Ui.CardInspectSkinSetCardPatch", true)!;

    private static readonly MethodInfo DisplayPostfix = AccessTools.Method(DisplayPatchType, "Postfix")!;
    private static readonly MethodInfo SetCardSyncPostfix = AccessTools.Method(SetCardSyncPatchType, "Postfix")!;

    private static readonly ConditionalWeakTable<GodotObject, MockNodeState> MockNodes = new();
    private static readonly ConditionalWeakTable<StringName, string> MockStringNames = new();
    private static readonly ConditionalWeakTable<NodePath, string> MockNodePaths = new();
    private static readonly Dictionary<long, string> MockVariantStrings = new();
    private static long _nextVariantStringId = 20000L;

    private static readonly Dictionary<CardModel, Texture2D> CardPortraits = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<TextureRect, Texture2D?> RectTextures = new(ReferenceEqualityComparer.Instance);
    private static int _refreshCardSkinCalls;

    internal static void Run()
    {
        TestS1PureFollowExternalInspectOpenAndArrowClicks();
        TestS1CategoryEnabledExternalSignaturesWithInheritDropdown();
        TestS2SingleCardOverrideAndHoverPreviewHideAndRestoreArrow();
        TestS3CategoryNormalPackHidesArrowImmediatelyOnOpen();
        TestS4FlipToCardWithoutSignatureAndNoSignatureLibRegression();
        TestS5InspectEnableSignatureTickboxReHidesSwitch();
        Console.WriteLine("Inspect signature switch click tests passed.");
    }

    private static void TestS1PureFollowExternalInspectOpenAndArrowClicks()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var vanillaPortrait = Bare<Texture2D>();
        var externalSigPortrait = Bare<Texture2D>();
        CardPortraits[neutralize] = vanillaPortrait;

        env.SetupCatalog(
            [neutralize],
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":false}]}}""");

        var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
        var sigB = new FakeSigLib.FakeSignatureInfo { Id = "SigB", Name = () => "Sig B" };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigA);
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigB);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sigA;

        env.BindFakeSignatureLib([neutralize]);

        var gridCard = MakeFakeNCard(neutralize, out _);
        FakeSigLib.ReadyCards.Add(gridCard);
        FakeSigLib.ActiveSceneCards.Add(gridCard);
        SignatureCardPresentation.SynchronizeCardNode(gridCard);
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(gridCard)?.RenderedId == "SigA",
            "S1a: 牌库卡片初始 FollowExternal 应渲染 SigA。");

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out var portraitRect);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);

        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        RectTextures[portraitRect] = externalSigPortrait;
        CardSkinControls.ApplySelectedPortraitToNode(inspectCard, default);

        Require(!State(switchControl.Node).Visible,
            "S1a: 接入异画库后，即使处于 FollowExternal，SetCard 后 %SignatureSwitch 也必须全局隐藏。");
        Require(!State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S1a: 全局隐藏不得再写入 sc_hidden_signature_switch 标记。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigA" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible == true,
            "S1a: 打开大图后应渲染 SigA。");
        Require(ReferenceEquals(RectTextures[portraitRect], externalSigPortrait),
            "S1a: FollowExternal 下 ApplySelectedPortraitToNode 必须让路 %Portrait。");

        // 1st external change: SigA -> SigB (exercises BatchSignatureNodeChangedPostfix -> RefreshInspectScreenAfterExternalCatalogChange)
        _refreshCardSkinCalls = 0;
        env.CatalogRefreshedCalls = 0;
        switchControl.ClickRightArrow();
        Require(env.CatalogRefreshedCalls > 0,
            "S1a: 外部切换后 BatchSignatureNodeChangedPostfix 应触发目录刷新回调并同步检视大图。");
        Require(_refreshCardSkinCalls == 0,
            $"S1a: FollowExternal 下检视大图同步不得触发整卡 RefreshCardSkin（实际={_refreshCardSkinCalls}）。");
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S1a: 第 1 次切换后 %SignatureSwitch 仍保持全局隐藏且无 Meta。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigB" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(gridCard)?.RenderedId == "SigB",
            "S1a: 第 1 次切换后检视大图和牌库卡片都必须即时切到 SigB。");

        // 2nd external change: SigB -> SigA
        switchControl.ClickRightArrow();
        Require(!State(switchControl.Node).Visible,
            "S1a: 第 2 次切换后 %SignatureSwitch 必须仍保持全局隐藏。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigA" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(gridCard)?.RenderedId == "SigA",
            "S1a: 第 2 次切换后检视大图和牌库卡片都必须切回 SigA。");
    }

    private static void TestS1CategoryEnabledExternalSignaturesWithInheritDropdown()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var pack25D = SignatureCardPresentation.EncodePackageOptionId("sig_25d");
        var packDaLei = SignatureCardPresentation.EncodePackageOptionId("sig_dalei");
        SignatureCardPresentation.ModHostsResolverForTests = () =>
        [
            new ExternalModHostInfo("sig_25d", "Silent 2.5D", []),
            new ExternalModHostInfo("sig_dalei", "Silent DaLei", [])
        ];

        env.SetupCatalog(
            [neutralize],
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: $$"""
                {
                  "CardPriorityDefaultsVersion": 1,
                  "CardAllOriginalIntentVersion": 1,
                  "CardSkinPriorities": {
                    "silent": [
                      { "OptionId": "{{pack25D}}", "Enabled": true },
                      { "OptionId": "silent_normal_pack", "Enabled": true },
                      { "OptionId": "{{packDaLei}}", "Enabled": true }
                    ]
                  }
                }
                """);

        // Sig25D uses Img res://sig_25d/ attribution; SigDaLei uses Img res://sig_dalei/ attribution.
        var sig25D = new FakeSigLib.FakeSignatureInfo
        {
            Id = "Sig25D",
            Name = () => "2.5D",
            Description = () => "2.5D desc",
            Img = "res://sig_25d/neutralize.png"
        };
        var sigDaLei = new FakeSigLib.FakeSignatureInfo
        {
            Id = "SigDaLei",
            Name = () => "DaLei",
            Img = "res://sig_dalei/neutralize.png"
        };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sig25D);
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigDaLei);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sigDaLei;

        env.BindFakeSignatureLib([neutralize]);

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out _);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);

        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        // Open inspect screen: pack25D > normal > packDaLei with Current=SigDaLei (pushed behind normal) => pack25D takes over (Sig25D), arrow hidden!
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S1b: 接入异画库后打开大图 %SignatureSwitch 必须全局隐藏且不写入隐藏 Meta。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "Sig25D" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible == true,
            "S1b: Current 所属包排在普通包之后且前方有包 sig_25d 时，应由 sig_25d 接管并渲染 Sig25D。");

        // Reorder packDaLei from #2 to #1 ([pack25D, packDaLei, normal]): pack25D is still ahead so it MUST keep winning!
        Require(SkinService.MoveCardPriority("silent", packDaLei, -1), "将 sig_dalei 上移到 normal 前应成功。");
        var decisionStill25D = SkinService.ResolveCardVisualDecision(neutralize, inspectCard);
        var orderAfterFirstMove = string.Join(", ", SkinService.GetCardPriorityOptions("silent").Select(o => $"{o.OptionId}:{o.Enabled}"));
        Require(decisionStill25D.Mode == CardSignatureMode.SelectedExternalSignature &&
                decisionStill25D.SelectedExternalRawId == "Sig25D" &&
                decisionStill25D.SourcePackageId == pack25D,
            $"S1b: sig_25d 仍排在 sig_dalei 前时，即使 Current=SigDaLei 也必须按优先级显示 sig_25d（actual={decisionStill25D}; order=[{orderAfterFirstMove}]）。");

        // Reorder packDaLei to #0 ([packDaLei, pack25D, normal]) -> FollowExternal restores SigDaLei cleanly while arrow remains globally hidden.
        Require(SkinService.MoveCardPriority("silent", packDaLei, -1), "将 sig_dalei 移到最前应成功。");
        var decisionMoved = SkinService.ResolveCardVisualDecision(neutralize, inspectCard);
        Require(decisionMoved.Mode == CardSignatureMode.FollowExternal &&
                decisionMoved.ExternalCurrentRawId == "SigDaLei" &&
                decisionMoved.SourcePackageId == packDaLei,
            "S1b: 将 Current 所属包移到 sig_25d 前应恢复 FollowExternal 并显示 SigDaLei。");
        Require(!State(switchControl.Node).Visible,
            "S1b: 回到 FollowExternal 后 %SignatureSwitch 仍必须保持全局隐藏。");
    }

    private static void TestS2SingleCardOverrideAndHoverPreviewHideAndRestoreArrow()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var idDaLei = SignatureCardPresentation.EncodeOptionId("SigDaLei");

        env.SetupCatalog(
            [neutralize],
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":false}]}}""");

        var sig25D = new FakeSigLib.FakeSignatureInfo { Id = "Sig25D", Name = () => "2.5D" };
        var sigDaLei = new FakeSigLib.FakeSignatureInfo { Id = "SigDaLei", Name = () => "DaLei" };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sig25D);
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigDaLei);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sig25D;

        env.BindFakeSignatureLib([neutralize]);

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out _);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);

        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 接入异画库时，初始 FollowExternal 打开大图后 %SignatureSwitch 应全局隐藏且不写 Meta。");

        // 1) Hover preview single-card "__base__" and clear preview -> %SignatureSwitch remains globally hidden without Meta.
        SkinService.SetInspectNodePreview(inspectCard, neutralize.Id.ToString(), SkinCatalog.BaseOptionId);
        CardInspectSkinControls.SyncSignatureSwitchVisibility(screen);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 悬停预览游戏原版必须保持箭头隐藏且不写 Meta。");

        SkinService.ClearInspectNodePreview(inspectCard);
        CardInspectSkinControls.SyncSignatureSwitchVisibility(screen);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 退出悬停预览回到 FollowExternal 后 %SignatureSwitch 仍必须保持全局隐藏。");

        // 2) Single-card normal pack & returning to "__inherit__" both keep arrow globally hidden; visual switches cleanly.
        Require(SkinService.ApplyCardSelection(neutralize, "silent_normal_pack"), "单卡指定普通卡包失败。");
        CardInspectSkinControls.Sync(screen);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 单卡指定普通卡包时必须收起箭头且无 Meta。");

        Require(SkinService.ApplyCardSelection(neutralize, SkinService.InheritCardSelectionId), "恢复跟随分类失败。");
        CardInspectSkinControls.Sync(screen);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 单卡由普通卡包改回跟随分类后 %SignatureSwitch 仍必须保持全局隐藏。");

        // 3) Single-card explicit external signature -> renders SigDaLei, keeps arrow globally hidden; returning to inherit renders Sig25D.
        Require(SkinService.ApplyCardSelection(neutralize, idDaLei), "单卡指定异画失败。");
        SignatureCardPresentation.SynchronizeCardNode(inspectCard);
        CardInspectSkinControls.Sync(screen);
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigDaLei",
            "S2: 单卡指定 SigDaLei 后应立即渲染 SigDaLei。");
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 单卡显式指定一套异画时必须保持箭头隐藏且无 Meta。");

        Require(SkinService.ApplyCardSelection(neutralize, SkinService.InheritCardSelectionId), "恢复跟随分类失败。");
        SignatureCardPresentation.SynchronizeCardNode(inspectCard);
        CardInspectSkinControls.Sync(screen);
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "Sig25D" &&
                !State(switchControl.Node).Visible,
            "S2: 单卡由指定异画改回跟随分类后应恢复 Current(Sig25D) 且箭头保持隐藏。");

        // 4) SignatureLib disable + reopen with SetCard Postfix keeps arrow hidden cleanly.
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = false;
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S2: 异画库关闭状态下重开大图，%SignatureSwitch 保持隐藏且无残留 Meta。");
    }

    private static void TestS3CategoryNormalPackHidesArrowImmediatelyOnOpen()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        env.SetupCatalog(
            [neutralize],
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":true},{"OptionId":"extsigpack:unknown","Enabled":true}]}}""");

        var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
        var sigB = new FakeSigLib.FakeSignatureInfo { Id = "SigB", Name = () => "Sig B" };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigA);
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigB);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sigA;

        env.BindFakeSignatureLib([neutralize]);

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out _);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);

        // Start with Visible=false just like NInspectCardScreen._Ready / Close before opening!
        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        // Real SetCard sequence: UpdateCardDisplay Postfix runs while Visible==false,
        // then SignatureLib SetCard Postfix sets Visible=true, then our SetCard Priority.Last Postfix runs!
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);

        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S3: 分类启用普通卡包时，打开大图结束（SetCard 后）%SignatureSwitch 必须立即收起且不写 Meta。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible != true,
            "S3: 分类普通卡包接管时外部异画覆盖层必须保持隐藏。");
    }

    private static void TestS4FlipToCardWithoutSignatureAndNoSignatureLibRegression()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var strikeSilent = MakeCard(new StrikeSilent(), new SilentCardPool(), "STRIKE_SILENT");
        CardModel[] cards = [neutralize, strikeSilent];

        env.SetupCatalog(
            cards,
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":true},{"OptionId":"extsigpack:unknown","Enabled":true}]}}""");

        var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigA);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sigA;

        env.BindFakeSignatureLib(cards);

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out _);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);

        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        // 1) Under S3 (normal pack enabled for Neutralize ahead of external packs):
        // Open Neutralize -> hidden, no Meta; flip to StrikeSilent (no signature) -> stays hidden; flip back -> stays hidden.
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S3): Neutralize 被普通卡包接管时应隐藏 %SignatureSwitch 且不写 Meta。");

        SimulateInspectSetCard(screen, inspectCard, strikeSilent, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S3): 翻到无异画卡不得冒出箭头。");

        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S3): 翻回仍被普通卡包接管的 Neutralize 后箭头应继续保持收起。");

        // 2) Under S1a (pure FollowExternal):
        // %SignatureSwitch stays globally hidden whenever bridge is active (even on FollowExternal), no Meta.
        env.SetupCatalog(
            cards,
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":false}]}}""");
        SkinService.RefreshExternalCardSignatures(cards);

        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S1a): 接入异画库后，即使切回 FollowExternal 打开 Neutralize，%SignatureSwitch 也必须全局隐藏。");

        SimulateInspectSetCard(screen, inspectCard, strikeSilent, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S1a): 翻到无异画卡保持隐藏。");

        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S4(S1a): 翻回 Neutralize 仍保持全局隐藏。");

        // 3) No-SignatureLib / degraded bridge regression: unbind bridge -> SetCard postfix MUST leave %SignatureSwitch.Visible untouched!
        SignatureCardPresentation.ResetForTests();
        State(switchControl.Node).Visible = true;
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: false);
        Require(!SignatureCardPresentation.IsActive, "未装异画库回归前提下桥接必须保持关闭。");
        Require(State(switchControl.Node).Visible, "桥接关闭或降级时，SetCard 后置绝对不能隐藏或修改 %SignatureSwitch.Visible。");
        State(screen).NamedChildren.Remove("%SignatureSwitch");
        SimulateInspectSetCard(screen, inspectCard, strikeSilent, switchControl, runExternalSetCardPatch: false);
    }

    private static void TestS5InspectEnableSignatureTickboxReHidesSwitch()
    {
        using var env = new InspectSignatureTestEnvironment();

        var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var vanillaPortrait = Bare<Texture2D>();
        CardPortraits[neutralize] = vanillaPortrait;

        env.SetupCatalog(
            [neutralize],
            normalPack: MakeNormalPack("silent_normal_pack", "SilentNormalPack", ["Neutralize"]),
            configJson: """{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":false}]}}""");

        var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
        var sigB = new FakeSigLib.FakeSignatureInfo { Id = "SigB", Name = () => "Sig B" };
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigA);
        FakeSigLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id, sigB);
        FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = false;
        FakeSigLib.FakeSignatureManager.CurrentSignature[neutralize.Id] = sigA;

        env.BindFakeSignatureLib([neutralize]);

        var screen = Bare<NInspectCardScreen>();
        env.ActiveInspectScreen = screen;
        var inspectCard = MakeFakeNCard(neutralize, out _);
        State(inspectCard).Parent = screen;
        FakeSigLib.ReadyCards.Add(inspectCard);
        FakeSigLib.ActiveSceneCards.Add(inspectCard);
        FakeSigLib.FakeNCardHelper.AfterReload(inspectCard);

        var switchControl = CreateSwitchControl(screen, initialVisible: false);
        State(screen).NamedChildren["Card"] = inspectCard;

        // Open inspect screen with SignatureLib disabled for this card: %SignatureSwitch starts hidden.
        SimulateInspectSetCard(screen, inspectCard, neutralize, switchControl, runExternalSetCardPatch: true);
        Require(!State(switchControl.Node).Visible,
            "S5: 异画库单卡未勾选时打开大图 %SignatureSwitch 应为隐藏。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible != true,
            "S5: 初始未启用异画时外部异画层不应显示。");

        // Simulate SignatureLib's inspect-screen EnableSignatureTickbox toggle ON:
        // signatureSwitch.Visible = true -> SetSignatureEnable(true) -> switch.SetCard(card) -> NodeHelper.SwitchCardNodeSignature(...)
        void SimulateTickboxToggle(bool ticked)
        {
            State(switchControl.Node).Visible = ticked;
            FakeSigLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = ticked;
            switchControl.SetCard(neutralize);
            FakeSigLib.FakeNodeHelper.SwitchCardNodeSignature(
                c => c.Model != null && c.Model.Id == neutralize.Id,
                ticked,
                screen);
        }

        env.CatalogRefreshedCalls = 0;
        SimulateTickboxToggle(true);
        Require(env.CatalogRefreshedCalls > 0,
            "S5: 勾选「启用异画」调用 SwitchCardNodeSignature 后应触发目录/检视屏刷新链。");
        Require(!State(switchControl.Node).Visible && !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch"),
            "S5: 勾选「启用异画」后即使 SignatureLib 设回 Visible=true，也必须在同一轮内立即重新隐藏 %SignatureSwitch。");
        Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigA" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible == true,
            "S5: 勾选「启用异画」后当前大图应立即切换并显示 SigA。");

        // Toggle OFF then ON again -> stays hidden across repeated toggles without switching cards.
        SimulateTickboxToggle(false);
        Require(!State(switchControl.Node).Visible && FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible != true,
            "S5: 取消勾选后 %SignatureSwitch 保持隐藏且关闭外部异画显示。");

        SimulateTickboxToggle(true);
        Require(!State(switchControl.Node).Visible &&
                !State(switchControl.Node).Meta.ContainsKey("sc_hidden_signature_switch") &&
                FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigA" &&
                FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible == true,
            "S5: 再次勾选「启用异画」后 %SignatureSwitch 仍必须立即收起且显示 SigA。");
    }

    private static void SimulateInspectSetCard(
        NInspectCardScreen screen,
        NCard inspectCard,
        CardModel originalCard,
        FakeSignatureSwitch switchControl,
        bool runExternalSetCardPatch)
    {
        // Mirrors vanilla NInspectCardScreen.UpdateCardDisplay (sts2.dll RVA=0x1d31fc):
        // binds a distinct CardModel instance (MutableClone) with identical ModelId onto _card.
        var clonedCard = CloneModelWithSameId(originalCard);
        AccessTools.Field(typeof(NCard), "_model")!.SetValue(inspectCard, clonedCard);
        if (CardPortraits.TryGetValue(originalCard, out var tex))
        {
            CardPortraits[clonedCard] = tex;
        }

        // 1. Inside SetCard -> UpdateCardDisplay -> CardInspectSkinDisplayPatch.Postfix
        DisplayPostfix.Invoke(null, [screen]);

        // 2. SignatureLib NInspectCardScreenSetCardPatch.Postfix (Priority.Normal)
        if (runExternalSetCardPatch)
        {
            var hasSig = FakeSigLib.FakeSignatureManager.HasSignature(originalCard);
            var isEnabled = hasSig && FakeSigLib.FakeSignatureManager.IsEnableSignature(originalCard);
            State(switchControl.Node).Visible = isEnabled;
            switchControl.SetCard(originalCard);
        }

        // 3. Postfix Priority.Last (CardInspectSkinSetCardPatch)
        SetCardSyncPostfix.Invoke(null, [screen]);
    }

    private static FakeSignatureSwitch CreateSwitchControl(NInspectCardScreen screen, bool initialVisible)
    {
        var node = Bare<Control>();
        State(node).Visible = initialVisible;
        State(screen).NamedChildren["%SignatureSwitch"] = node;
        return new FakeSignatureSwitch(node);
    }

    private static CardSkinOption MakeNormalPack(string id, string name, IEnumerable<string> cardTypeNames)
    {
        var portraits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cardName in cardTypeNames)
        {
            portraits[cardName] = $"res://{id}/{cardName.ToLowerInvariant()}.png";
        }

        return new CardSkinOption(
            id,
            name,
            portraits,
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
    }

    private static CardModel MakeCard(CardModel instance, CardPoolModel pool, string entryName)
    {
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(instance, new ModelId("CARD", entryName));
        var prop = AccessTools.Property(instance.GetType(), "CanonicalPortraitPath");
        var portrait = prop?.GetValue(instance) as string ?? $"res://images/packed/card_portraits/{entryName.ToLowerInvariant()}.png";
        AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath")?.SetValue(instance, portrait);
        AccessTools.Field(typeof(CardModel), "_pool")?.SetValue(instance, pool);
        return instance;
    }

    private static CardModel CloneModelWithSameId(CardModel source)
    {
        var clone = (CardModel)RuntimeHelpers.GetUninitializedObject(source.GetType());
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(clone, source.Id);
        var portraitField = AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath");
        portraitField?.SetValue(clone, portraitField.GetValue(source));
        var poolField = AccessTools.Field(typeof(CardModel), "_pool");
        poolField?.SetValue(clone, poolField.GetValue(source));
        return clone;
    }

    private static NCard MakeFakeNCard(CardModel model, out TextureRect portraitRect)
    {
        var card = Bare<NCard>();
        AccessTools.Field(typeof(NCard), "_model")!.SetValue(card, model);
        portraitRect = Bare<TextureRect>();
        RectTextures[portraitRect] = null;
        State(card).NamedChildren["%Portrait"] = portraitRect;
        return card;
    }

    private static T Bare<T>() where T : GodotObject
    {
        var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static MockNodeState State(GodotObject obj) =>
        MockNodes.GetValue(obj, static _ => new MockNodeState());

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class FakeSignatureSwitch(Control node)
    {
        public Control Node { get; } = node;
        public CardModel? Card { get; private set; }
        public List<FakeSigLib.FakeSignatureInfo>? Infos { get; private set; }
        public FakeSigLib.FakeSignatureInfo? CurrentInfo { get; private set; }

        public void SetCard(CardModel card)
        {
            Card = card;
            Infos = [.. FakeSigLib.FakeSignatureManager.GetSignatureInfos(card)];
            CurrentInfo = FakeSigLib.FakeSignatureManager.GetCurrentSignature(card);
        }

        public void ClickRightArrow()
        {
            if (Card == null || Infos == null || CurrentInfo == null || Infos.Count == 0)
            {
                return;
            }

            var currentIndex = Infos.IndexOf(CurrentInfo);
            if (currentIndex < 0)
            {
                return;
            }

            var nextInfo = Infos[(currentIndex + 1) % Infos.Count];
            CurrentInfo = nextInfo;
            FakeSigLib.FakeSignatureManager.SetCurrentSignature(Card, nextInfo, save: true);
            FakeSigLib.FakeNodeHelper.ApplyCardNodeSignature(c => c.Model != null && c.Model.Id == Card.Id, Node);
        }
    }

    private sealed class MockNodeState
    {
        public Node? Parent;
        public bool Visible = true;
        public readonly Dictionary<string, Node> NamedChildren = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Variant> Meta = new(StringComparer.Ordinal);
    }

    private sealed class InspectSignatureTestEnvironment : IDisposable
    {
        [ThreadStatic]
        private static SkinChangerStorage? _activeStorage;

        private readonly PropertyInfo _configProp = AccessTools.Property(ServiceType, "Config")!;
        private readonly PropertyInfo _catalogProp = AccessTools.Property(ServiceType, "Catalog")!;
        private readonly FieldInfo _cacheField = AccessTools.Field(ServiceType, "_cardLookupCache")!;
        private readonly FieldInfo _coverageField = AccessTools.Field(ServiceType, "CardCoverageCache")!;
        private readonly FieldInfo _cardsField = AccessTools.Field(typeof(ModelDb), "_allCards")!;
        private readonly FieldInfo _lastFingerprintField = AccessTools.Field(ServiceType, "_lastExternalSignatureFingerprint")!;
        private readonly PropertyInfo _genProp = AccessTools.Property(ServiceType, "CardCatalogGeneration")!;

        private readonly object? _oldConfig;
        private readonly object? _oldCatalog;
        private readonly object? _oldCache;
        private readonly DictionaryEntry[] _oldCoverage;
        private readonly object? _oldCards;
        private readonly object? _oldFingerprint;
        private readonly object? _oldGen;

        private readonly Action? _oldRegistryChanged;
        private readonly Action<NCard>? _oldNodeStateChanged;
        private readonly Action<NCard>? _oldReleaseNormal;
        private readonly Action<NCard>? _oldRestoreBaseline;
        private readonly Func<NCard?, CardModel, CardVisualDecision>? _oldDecisionResolver;
        private readonly Action<IReadOnlySet<string>?>? _oldCatalogRefreshed;

        private readonly string _tempDir;
        private readonly SkinChangerStorage _storage;
        private readonly SkinChangerStorage? _prevStorage;
        private readonly Harmony _harmony;

        public NInspectCardScreen? ActiveInspectScreen { get; set; }
        public int CatalogRefreshedCalls { get; set; }

        public InspectSignatureTestEnvironment()
        {
            CardPortraits.Clear();
            RectTextures.Clear();
            MockVariantStrings.Clear();
            _nextVariantStringId = 20000L;
            _refreshCardSkinCalls = 0;
            FakeSigLib.Reset();
            // Ensure CardSkinControls' explicit static constructor runs before we snapshot
            // production callbacks and install test spies, so standalone runs do not trigger
            // CardSkinControls..cctor() lazily during SimulateInspectSetCard and overwrite
            // SkinService.CardCatalogRefreshedHandler.
            RuntimeHelpers.RunClassConstructor(typeof(CardSkinControls).TypeHandle);

            _oldConfig = _configProp.GetValue(null);
            _oldCatalog = _catalogProp.GetValue(null);
            _oldCache = _cacheField.GetValue(null);
            var coverage = (IDictionary)_coverageField.GetValue(null)!;
            _oldCoverage = coverage.Cast<DictionaryEntry>().ToArray();
            coverage.Clear();
            _oldCards = _cardsField.GetValue(null);
            _oldFingerprint = _lastFingerprintField.GetValue(null);
            _oldGen = _genProp.GetValue(null);

            _oldRegistryChanged = SignatureCardPresentation.ExternalRegistryChangedHandler;
            _oldNodeStateChanged = SignatureCardPresentation.ExternalNodeStateChangedHandler;
            _oldReleaseNormal = SignatureCardPresentation.ReleaseNormalPresentationHandler;
            _oldRestoreBaseline = SignatureCardPresentation.RestoreBaselineHandler;
            _oldDecisionResolver = SignatureCardPresentation.DecisionResolver;
            _oldCatalogRefreshed = SkinService.CardCatalogRefreshedHandler;

            SignatureCardPresentation.ResetForTests();

            _tempDir = Path.Combine(Path.GetTempPath(), "sts2_inspect_sig_click_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _storage = new SkinChangerStorage(_tempDir, _tempDir, "test");
            _prevStorage = _activeStorage;
            _activeStorage = _storage;

            _harmony = new Harmony("SkinChanger.Tests.InspectSigClick_" + Guid.NewGuid().ToString("N"));
            PatchBoundary(_harmony);
            _lastFingerprintField.SetValue(null, string.Empty);
        }

        public void SetupCatalog(CardModel[] cards, CardSkinOption? normalPack, string configJson)
        {
            _cardsField.SetValue(null, cards);
            var catalog = CreateEmptyCatalog();
            if (normalPack != null)
            {
                AddConfiguredGroup(catalog, "silent", normalPack);
            }

            catalog.FinalizeCardGroups(EntriesFromCards(cards));
            _catalogProp.SetValue(null, catalog);
            var cfg = AccessTools.Method(ConfigType, "Deserialize")!.Invoke(null, [configJson])!;
            _configProp.SetValue(null, cfg);
            _cacheField.SetValue(null, Activator.CreateInstance(_cacheField.FieldType));
            ((IDictionary)_coverageField.GetValue(null)!).Clear();
            _lastFingerprintField.SetValue(null, string.Empty);
        }

        public void BindFakeSignatureLib(CardModel[] cards)
        {
            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSigLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSigLib.FakeSignatureManager),
                    typeof(FakeSigLib.FakeNCardHelper),
                    typeof(FakeSigLib.FakeNCardHolderPatch),
                    typeof(FakeSigLib.FakeSignatureImgNode),
                    typeof(FakeSigLib.FakeNodeHelper)
                ]), "Mock SignatureLib 绑定失败。");

            SkinService.RefreshExternalCardSignatures(cards);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSigLib.ReadyCards.Contains;

            // Wire real production CardSkinControls callbacks (static ctor only runs once per process).
            SignatureCardPresentation.ReleaseNormalPresentationHandler = (Action<NCard>)Delegate.CreateDelegate(
                typeof(Action<NCard>),
                AccessTools.Method(typeof(CardSkinControls), "ReleaseNormalPresentationForExternal")!);
            SignatureCardPresentation.RestoreBaselineHandler = (Action<NCard>)Delegate.CreateDelegate(
                typeof(Action<NCard>),
                AccessTools.Method(typeof(CardSkinControls), "RestoreCapturedBaselineForExternalRecovery")!);
            SignatureCardPresentation.ExternalNodeStateChangedHandler = (Action<NCard>)Delegate.CreateDelegate(
                typeof(Action<NCard>),
                AccessTools.Method(typeof(CardSkinControls), "RefreshExternallyChangedCardNode")!);
            SkinService.CardCatalogRefreshedHandler = changedGroups =>
            {
                CatalogRefreshedCalls++;
                if (ActiveInspectScreen != null)
                {
                    CardSkinControls.RefreshInspectScreenAfterExternalCatalogChange(ActiveInspectScreen, changedGroups);
                }
            };
        }

        private static SkinCatalog CreateEmptyCatalog()
        {
            var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(CatalogType);
            foreach (var name in new[] { "_cardGroups", "_configuredCardGroups", "_pckCardOptions", "_providerInstanceIdentities", "_baselineIndexes", "_cosmeticIndexes", "_groups" })
            {
                var field = AccessTools.Field(CatalogType, name)!;
                field.SetValue(catalog, Activator.CreateInstance(typeof(List<>).MakeGenericType(field.FieldType.GenericTypeArguments[0])));
            }

            AccessTools.Field(CatalogType, "_artPackCardGroups")!.SetValue(catalog, new Dictionary<string, CardSkinGroup>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(CatalogType, "_externalCardSignatureOptionsByModel")!.SetValue(catalog, new Dictionary<string, List<CardSkinOption>>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(CatalogType, "_externalCardSignatureOptionsById")!.SetValue(catalog, new Dictionary<string, CardSkinOption>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(CatalogType, "_externalLegacyRawIdToPackagesByGroup")!.SetValue(catalog, new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase));
            return catalog;
        }

        private static void AddConfiguredGroup(SkinCatalog catalog, string groupId, CardSkinOption option)
        {
            var list = (List<CardSkinGroup>)AccessTools.Field(CatalogType, "_configuredCardGroups")!.GetValue(catalog)!;
            var group = list.FirstOrDefault(g => g.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                group = new CardSkinGroup(groupId, groupId);
                list.Add(group);
            }

            group.Options.Add(option);
        }

        private static IEnumerable<CardCatalogEntry> EntriesFromCards(CardModel[] cards) =>
            cards.Select(card =>
            {
                var poolId = (card.Pool?.Title ?? string.Empty).ToLowerInvariant();
                var filterGroup = card.Rarity.ToString().Equals("Ancient", StringComparison.OrdinalIgnoreCase)
                    ? "ancients"
                    : poolId;
                return new CardCatalogEntry(
                    card.GetType().Name,
                    $"res://images/packed/card_portraits/{card.Id.Entry.ToLowerInvariant()}.png",
                    poolId,
                    poolId,
                    filterGroup)
                {
                    IsCharacterPool = card.Pool != null && !card.Pool.IsColorless,
                    IsGameCard = true,
                    ModelId = card.Id.ToString()
                };
            }).ToArray();

        private static void PatchBoundary(Harmony harmony)
        {
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Warn" or "Error"))
            {
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(SkipVoid)));
            }

            harmony.Patch(
                AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Storage))!,
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(GetTestStoragePrefix)));
            harmony.Patch(AccessTools.Method(typeof(Godot.Engine), nameof(Godot.Engine.GetMainLoop)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockNullMainLoop)));
            if (AccessTools.Method(ExternalBridgeType, "GetScriptedManager") is { } scriptedMethod)
            {
                harmony.Patch(scriptedMethod,
                    prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockNullScriptedManager)));
            }

            harmony.Patch(typeof(NCard).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(SkipVoid)));
            harmony.Patch(AccessTools.Method(typeof(CardSkinControls), nameof(CardSkinControls.RefreshCardSkin)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(CountRefreshCardSkin)));
            harmony.Patch(AccessTools.Method(typeof(CardSkinControls), nameof(CardSkinControls.UpdateLibrarySourceIndicators)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(SkipVoid)));

            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockIsInstanceValid)));
            harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.IsNodeReady)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockTrue)));
            harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.IsInsideTree)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockFalse)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetInstanceId)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsQueuedForDeletion)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockFalse)));
            harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockStringNameCtor)));
            harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockStringNameImplicit)));
            harmony.Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockStringNameToString)));
            harmony.Patch(AccessTools.Constructor(typeof(NodePath), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockNodePathCtor)));
            harmony.Patch(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockNodePathImplicit)));
            harmony.Patch(AccessTools.Method(typeof(Variant), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockVariantFromString)));
            harmony.Patch(AccessTools.Method(typeof(Variant), nameof(Variant.AsString)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockVariantAsString)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.HasMeta)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockHasMeta)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetMeta)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetMeta)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.SetMeta)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockSetMeta)));
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.RemoveMeta)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockRemoveMeta)));
            harmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetParent)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockCanvasGetVisible)));
            harmony.Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockCanvasSetVisible)));
            harmony.Patch(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)])!,
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetNodeOrNullNode)));
            var genericGetNode = typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetNodeOrNull) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            harmony.Patch(genericGetNode.MakeGenericMethod(typeof(Node)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetNodeOrNullNode)));

            harmony.Patch(AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Portrait)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockCardModelPortrait)));
            harmony.Patch(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetCardPresentation)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockGetCardPresentationNull)));
            harmony.Patch(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.Texture)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(MockSetTextureRectTexture)));
            harmony.Patch(AccessTools.Method(typeof(CardSurfaceView), nameof(CardSurfaceView.Release)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(SkipVoid)));
            harmony.Patch(AccessTools.Method(typeof(CardSurfaceView), nameof(CardSurfaceView.ApplyPortrait)),
                prefix: new HarmonyMethod(typeof(InspectSignatureTestEnvironment), nameof(SkipVoid)));
        }

        private static bool GetTestStoragePrefix(ref SkinChangerStorage __result)
        {
            if (_activeStorage == null) return true;
            __result = _activeStorage;
            return false;
        }

        private static bool SkipVoid() => false;
        private static bool MockNullMainLoop(ref Godot.MainLoop? __result) { __result = null; return false; }
        private static bool MockNullScriptedManager(ref Node? __result) { __result = null; return false; }
        private static bool MockTrue(ref bool __result) { __result = true; return false; }
        private static bool MockFalse(ref bool __result) { __result = false; return false; }
        private static bool CountRefreshCardSkin() { _refreshCardSkinCalls++; return false; }
        private static bool MockIsInstanceValid(GodotObject? __0, ref bool __result) { __result = __0 != null; return false; }
        private static bool MockGetInstanceId(GodotObject __instance, ref ulong __result) { __result = (ulong)RuntimeHelpers.GetHashCode(__instance); return false; }
        private static bool MockStringNameCtor(StringName __instance, string? __0) { MockStringNames.AddOrUpdate(__instance, __0 ?? string.Empty); return false; }
        private static bool MockStringNameImplicit(string? __0, ref StringName __result)
        {
            var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
            GC.SuppressFinalize(sn);
            MockStringNames.AddOrUpdate(sn, __0 ?? string.Empty);
            __result = sn;
            return false;
        }
        private static bool MockStringNameToString(StringName __instance, ref string __result)
        {
            if (MockStringNames.TryGetValue(__instance, out var value)) { __result = value; return false; }
            return true;
        }
        private static bool MockNodePathCtor(NodePath __instance, string? __0) { MockNodePaths.AddOrUpdate(__instance, __0 ?? string.Empty); return false; }
        private static bool MockNodePathImplicit(string? __0, ref NodePath __result)
        {
            var np = (NodePath)RuntimeHelpers.GetUninitializedObject(typeof(NodePath));
            GC.SuppressFinalize(np);
            MockNodePaths.AddOrUpdate(np, __0 ?? string.Empty);
            __result = np;
            return false;
        }
        private static bool MockVariantFromString(string? __0, ref Variant __result)
        {
            var id = ++_nextVariantStringId;
            MockVariantStrings[id] = __0 ?? string.Empty;
            __result = Variant.From(id);
            return false;
        }
        private static bool MockVariantAsString(Variant __instance, ref string __result)
        {
            if (__instance.VariantType == Variant.Type.Int &&
                MockVariantStrings.TryGetValue(__instance.AsInt64(), out var str))
            {
                __result = str;
                return false;
            }

            return true;
        }
        private static bool MockHasMeta(GodotObject __instance, StringName __0, ref bool __result)
        {
            if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
            {
                __result = st.Meta.ContainsKey(key);
                return false;
            }
            return true;
        }
        private static bool MockGetMeta(GodotObject __instance, StringName __0, Variant __1, ref Variant __result)
        {
            if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
            {
                __result = st.Meta.TryGetValue(key, out var val) ? val : __1;
                return false;
            }
            return true;
        }
        private static bool MockSetMeta(GodotObject __instance, StringName __0, Variant __1)
        {
            if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
            {
                st.Meta[key] = __1;
                return false;
            }
            return true;
        }
        private static bool MockRemoveMeta(GodotObject __instance, StringName __0)
        {
            if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
            {
                st.Meta.Remove(key);
                return false;
            }
            return true;
        }
        private static bool MockGetParent(Node __instance, ref Node? __result)
        {
            if (MockNodes.TryGetValue(__instance, out var st)) { __result = st.Parent; return false; }
            return true;
        }
        private static bool MockCanvasGetVisible(CanvasItem __instance, ref bool __result)
        {
            if (MockNodes.TryGetValue(__instance, out var st)) { __result = st.Visible; return false; }
            return true;
        }
        private static bool MockCanvasSetVisible(CanvasItem __instance, bool __0)
        {
            if (MockNodes.TryGetValue(__instance, out var st)) { st.Visible = __0; return false; }
            return true;
        }
        private static bool MockGetNodeOrNullNode(Node __instance, NodePath? __0, ref Node? __result)
        {
            if (!MockNodes.TryGetValue(__instance, out var st) || __0 == null || !MockNodePaths.TryGetValue(__0, out var path))
            {
                return true;
            }

            __result = st.NamedChildren.TryGetValue(path, out var child) ? child : null;
            return false;
        }
        private static bool MockCardModelPortrait(CardModel __instance, ref Texture2D __result)
        {
            __result = CardPortraits.TryGetValue(__instance, out var tex) ? tex : null!;
            return false;
        }
        private static bool MockGetCardPresentationNull(ref CardPresentationDefinition? __result) { __result = null; return false; }
        private static bool MockSetTextureRectTexture(TextureRect __instance, Texture2D? __0) { RectTextures[__instance] = __0; return false; }

        public void Dispose()
        {
            SignatureCardPresentation.ResetForTests();
            SignatureCardPresentation.ExternalRegistryChangedHandler = _oldRegistryChanged;
            SignatureCardPresentation.ExternalNodeStateChangedHandler = _oldNodeStateChanged;
            SignatureCardPresentation.ReleaseNormalPresentationHandler = _oldReleaseNormal;
            SignatureCardPresentation.RestoreBaselineHandler = _oldRestoreBaseline;
            SignatureCardPresentation.DecisionResolver = _oldDecisionResolver;
            SkinService.CardCatalogRefreshedHandler = _oldCatalogRefreshed;

            FakeSigLib.Reset();
            _harmony.UnpatchAll(_harmony.Id);
            _activeStorage = _prevStorage;
            _storage.Dispose();
            _configProp.SetValue(null, _oldConfig);
            _catalogProp.SetValue(null, _oldCatalog);
            _cacheField.SetValue(null, _oldCache);
            var coverage = (IDictionary)_coverageField.GetValue(null)!;
            coverage.Clear();
            foreach (var entry in _oldCoverage)
            {
                coverage.Add(entry.Key, entry.Value);
            }

            _cardsField.SetValue(null, _oldCards);
            _lastFingerprintField.SetValue(null, _oldFingerprint);
            _genProp.SetValue(null, _oldGen);
            CardPortraits.Clear();
            RectTextures.Clear();
            MockVariantStrings.Clear();
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    private static class FakeSigLib
    {
        public static readonly HashSet<NCard> ReadyCards = [];
        public static readonly List<NCard> ActiveSceneCards = [];

        public static void Reset()
        {
            ReadyCards.Clear();
            ActiveSceneCards.Clear();
            FakeSignatureManager.SignatureInfos.Clear();
            FakeSignatureManager.CurrentSignature.Clear();
            FakeSignatureManager.SignatureEnable.Clear();
            FakeNCardHelper.Reset();
        }

        public sealed class FakeSignatureInfo
        {
            public string Id = string.Empty;
            public Func<string>? Name;
            public Func<string>? Description;
            public string? Img;
            public bool AutoHideDescriptionWhenUnhover(NCardHolder _) => false;
        }

        public sealed class FakeSignatureImgNode
        {
            public bool Visible { get; set; }
            public string? RenderedId { get; set; }
        }

        public static class FakeSignatureManager
        {
            public static readonly Dictionary<ModelId, List<FakeSignatureInfo>> SignatureInfos = [];
            public static readonly Dictionary<ModelId, FakeSignatureInfo> CurrentSignature = [];
            public static readonly Dictionary<ModelId, bool> SignatureEnable = [];

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool HasSignature(CardModel card) =>
                SignatureInfos.TryGetValue(card.Id, out var list) && list.Count > 0;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool IsEnableSignature(CardModel card) =>
                SignatureEnable.TryGetValue(card.Id, out var enabled) && enabled;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static FakeSignatureInfo? GetCurrentSignature(CardModel card) =>
                CurrentSignature.TryGetValue(card.Id, out var info) ? info : null;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static List<FakeSignatureInfo> GetSignatureInfos(CardModel card) =>
                SignatureInfos.TryGetValue(card.Id, out var list) ? list : [];

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void AddSignatureByCardId(ModelId cardId, FakeSignatureInfo signatureInfo)
            {
                if (!SignatureInfos.TryGetValue(cardId, out var list))
                {
                    list = [];
                    SignatureInfos[cardId] = list;
                }

                if (list.All(existing => existing.Id != signatureInfo.Id))
                {
                    list.Add(signatureInfo);
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void SetCurrentSignature(CardModel card, FakeSignatureInfo info, bool save) =>
                CurrentSignature[card.Id] = info;
        }

        public static class FakeNCardHelper
        {
            private static ConditionalWeakTable<NCard, FakeSignatureImgNode> _nodes = new();

            public static void Reset() => _nodes = new ConditionalWeakTable<NCard, FakeSignatureImgNode>();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static FakeSignatureImgNode? SignatureImg(NCard nCard) =>
                _nodes.TryGetValue(nCard, out var node) ? node : null;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool AfterReload(NCard nCard)
            {
                if (!ReadyCards.Contains(nCard) || nCard.Model == null || !FakeSignatureManager.HasSignature(nCard.Model))
                {
                    return false;
                }

                if (!_nodes.TryGetValue(nCard, out _))
                {
                    _nodes.Add(nCard, new FakeSignatureImgNode());
                }

                if (FakeSignatureManager.IsEnableSignature(nCard.Model))
                {
                    ShowSignature(nCard);
                }

                return true;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void ApplySignature(NCard nCard)
            {
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                var info = nCard.Model == null ? null : FakeSignatureManager.GetCurrentSignature(nCard.Model);
                img.RenderedId = info?.Id;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void ShowSignature(NCard nCard)
            {
                ApplySignature(nCard);
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                img.Visible = true;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void HideSignature(NCard nCard)
            {
                if (_nodes.TryGetValue(nCard, out var img))
                {
                    img.Visible = false;
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void FadeDescription(NCard nCard, float targetAlpha, float? duration, bool ignoreVerify)
            {
            }
        }

        public static class FakeNCardHolderPatch
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool Verify(NCardHolder holder, out bool shouldHide)
            {
                shouldHide = false;
                return false;
            }
        }

        public static class FakeNodeHelper
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void SwitchCardNodeSignature(Func<NCard, bool> predicate, bool enable, Node? context)
            {
                foreach (var card in ActiveSceneCards.ToArray())
                {
                    if (card.Model != null && predicate(card))
                    {
                        if (enable)
                        {
                            FakeNCardHelper.ShowSignature(card);
                        }
                        else
                        {
                            FakeNCardHelper.HideSignature(card);
                        }
                    }
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void ApplyCardNodeSignature(Func<NCard, bool> predicate, Node? context)
            {
                foreach (var card in ActiveSceneCards.ToArray())
                {
                    if (card.Model != null && predicate(card))
                    {
                        FakeNCardHelper.ApplySignature(card);
                    }
                }
            }
        }
    }
}
