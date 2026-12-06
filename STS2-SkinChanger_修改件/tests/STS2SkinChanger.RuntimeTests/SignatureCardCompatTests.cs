using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;

internal static class SignatureCardCompatTests
{
    private static readonly Assembly Mod = typeof(Entry).Assembly;
    private static readonly Type ServiceType = Mod.GetType("STS2SkinChanger.Core.SkinService", true)!;
    private static readonly Type ConfigType = Mod.GetType("STS2SkinChanger.Core.SkinConfig", true)!;
    private static readonly Type CatalogType = Mod.GetType("STS2SkinChanger.Catalog.SkinCatalog", true)!;
    private static readonly Type PresentationType = Mod.GetType("STS2SkinChanger.Core.SignatureCardPresentation", true)!;
    private static readonly Type ExternalBridgeType = Mod.GetType("STS2SkinChanger.Core.ExternalCardVisualBridge", true)!;

    private static readonly List<string> CapturedWarns = [];

    internal static void Run()
    {
        CapturedWarns.Clear();
        var logAndEngineBoundary = new Harmony("SkinChanger.Tests.SignatureLogAndEngineBoundary");
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Error"))
        {
            logAndEngineBoundary.Patch(method, prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SuppressLog)));
        }

        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name == "Warn"))
        {
            logAndEngineBoundary.Patch(method, prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(CaptureWarn)));
        }

        if (AccessTools.Method(typeof(Godot.Engine), nameof(Godot.Engine.GetMainLoop)) is { } mainLoopMethod)
        {
            logAndEngineBoundary.Patch(mainLoopMethod, prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(ReturnNullMainLoop)));
        }

        if (AccessTools.Method(ExternalBridgeType, "GetScriptedManager") is { } scriptedMethod)
        {
            logAndEngineBoundary.Patch(scriptedMethod, prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(ReturnNullScriptedManager)));
        }

        try
        {
            TestArbitrationMatrixAndMigration();
            TestDiscoveryDeferredSyncAndDegrade();
            TestAuthorHookChainAndBaselineCleanup();
            TestNodeIsolationInspectPreviewAndZeroLibWrites();
            TestUnreadyCreationAndPostfixRaceOrdering();
            TestSingleCardDrawFailureLibraryFirstOrder();
            TestSingleCardDrawFailureSkinChangerFirstOrder();
            TestDefaultUncheckedReorderAndPresetRoundTrip();
            TestNoSignatureLibNormalCardRegression();
            TestBuildCardOverlaySkipsVirtualOptions();
            Console.WriteLine("SignatureLib card compat tests passed.");
        }
        finally
        {
            logAndEngineBoundary.UnpatchAll(logAndEngineBoundary.Id);
            CapturedWarns.Clear();
        }
    }

    private static bool SuppressLog() => false;

    private static bool CaptureWarn(string message)
    {
        CapturedWarns.Add(message);
        return false;
    }

    private static bool ReturnNullMainLoop(ref Godot.MainLoop? __result)
    {
        __result = null;
        return false;
    }

    private static bool ReturnNullScriptedManager(ref Node? __result)
    {
        __result = null;
        return false;
    }

    private static void TestArbitrationMatrixAndMigration()
    {
        var encode = AccessTools.Method(PresentationType, "EncodeOptionId")!;
        var decode = AccessTools.Method(PresentationType, "TryDecodeOptionId")!;
        var idUpper = (string)encode.Invoke(null, ["PackA"])!;
        var idLower = (string)encode.Invoke(null, ["packa"])!;
        Require(!string.Equals(idUpper, idLower, StringComparison.OrdinalIgnoreCase),
            "UTF-8 十六进制编码必须防止仅大小写不同的外部异画 ID 被冲突合并。");
        object?[] decodeArgs = [idUpper, null];
        Require((bool)decode.Invoke(null, decodeArgs)! && (string)decodeArgs[1]! == "PackA",
            "外部异画选项 ID 必须无损解码回原始字符串。");

        // All rows of the Section 2 arbitration matrix.
        var eval = AccessTools.Method(PresentationType, "EvaluateArbitration")!;
        var modeType = Mod.GetType("STS2SkinChanger.Core.CardSignatureMode", true)!;
        var inputType = Mod.GetType("STS2SkinChanger.Core.CardPriorityCategoryInput", true)!;

        object Decision(
            string individual,
            Func<string, bool> covers,
            bool libEnabled,
            bool libHasCurrent,
            params (string Group, (string Id, bool Enabled)[] Entries, bool ExplicitAllOriginal)[] categories)
        {
            var list = Array.CreateInstance(inputType, categories.Length);
            for (var i = 0; i < categories.Length; i++)
            {
                var cat = categories[i];
                var entryList = new List<CardSkinPriorityEntry>(
                    cat.Entries.Select(pair => new CardSkinPriorityEntry(pair.Id, pair.Enabled)));
                var input = Activator.CreateInstance(inputType, [cat.Group, entryList, cat.ExplicitAllOriginal])!;
                list.SetValue(input, i);
            }

            return eval.Invoke(null, [individual, covers, list, libEnabled, libHasCurrent])!;
        }

        string ModeName(object decision) => AccessTools.Property(decision.GetType(), "Mode")!.GetValue(decision)!.ToString()!;
        bool Suppress(object decision) => (bool)AccessTools.Property(decision.GetType(), "SuppressExternal")!.GetValue(decision)!;
        bool RenderExt(object decision) => (bool)AccessTools.Property(decision.GetType(), "ShouldRenderExternal")!.GetValue(decision)!;
        string EffectiveId(object decision) => (string)AccessTools.Property(decision.GetType(), "EffectiveOptionId")!.GetValue(decision)!;
        string? SelectedRawId(object decision) => (string?)AccessTools.Property(decision.GetType(), "SelectedExternalRawId")!.GetValue(decision);

        // Row 1: Single-card explicit "__base__" wins over enabled SignatureLib.
        var d = Decision("__base__", _ => true, libEnabled: true, libHasCurrent: true, ("defect", [("normal:1", true)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d) && !RenderExt(d),
            "单卡游戏原版必须压住启用中的异画库。");

        // Row 2: Explicit all-original category stops priority lookup and suppresses external default.
        d = Decision("__inherit__", _ => true, libEnabled: true, libHasCurrent: true,
            ("defect", [("normal:1", false), (idUpper, false)], true),
            ("ancients", [("normal:anc", true)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d),
            "显式全关分类必须立即停止于原版，不能掉回下一分类或外部默认。");

        // Row 3: Priority hits normal card pack -> suppresses SignatureLib even when enabled.
        d = Decision("__inherit__", _ => true, libEnabled: true, libHasCurrent: true,
            ("silent", [("normal:s1", true), (idUpper, true)], false));
        Require(ModeName(d) == "NormalCardPack" && EffectiveId(d) == "normal:s1" && Suppress(d),
            "命中普通卡面包时必须压制异画库。");

        // Row 4: Priority hits external signature A while lib enabled -> renders A even if lib's Current was B.
        d = Decision("__inherit__", _ => true, libEnabled: true, libHasCurrent: true,
            ("silent", [(idUpper, true), ("normal:s1", true)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && RenderExt(d) && !Suppress(d),
            "优先级选中外部异画 A 且库开启时必须指定渲染 A。");

        // Row 5: Priority hits external signature A while lib disabled -> retains A as EffectiveOptionId, suppresses overlay (vanilla).
        d = Decision("__inherit__", _ => true, libEnabled: false, libHasCurrent: true,
            ("silent", [(idUpper, true), ("normal:s1", true)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && EffectiveId(d) == idUpper && Suppress(d) && !RenderExt(d),
            "异画库关闭时应保留已选外部异画 ID 并暂时显示原版，不改落为普通包或删除选择。");

        // Row 6: Unmanaged category (all imported external entries default false, ExplicitAllOriginal == false) follows external when enabled.
        d = Decision("__inherit__", _ => true, libEnabled: true, libHasCurrent: true,
            ("silent", [(idUpper, false), (idLower, false)], false));
        Require(ModeName(d) == "FollowExternal" && RenderExt(d) && !Suppress(d),
            "从未显式设原版的默认未勾选异画分类，未手动干预时应跟随异画库自身状态。");

        // Row 7: Unmanaged category when lib is disabled -> shows vanilla cleanly.
        d = Decision("__inherit__", _ => true, libEnabled: false, libHasCurrent: true,
            ("silent", [(idUpper, false)], false));
        Require(ModeName(d) == "FollowExternal" && !RenderExt(d),
            "无有效启用项且库关闭时应保持原版。");

        // Row 8: Uninstalled/non-covering individual override falls through to priority without losing saved config.
        d = Decision(idUpper, id => id == idLower, libEnabled: true, libHasCurrent: true,
            ("silent", [(idLower, true)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "packa",
            "已保存的外部异画不再覆盖此卡或被卸载时，应顺延回分类优先级。");

        // Row 9: Explicit category all-original vs single-card override.
        d = Decision(idUpper, id => id == idUpper, libEnabled: true, libHasCurrent: true,
            ("silent", [(idUpper, false)], true));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && RenderExt(d),
            "单卡显式覆盖必须高于分类全关。");

        // Config migration & AllOriginal preset clone round-trip.
        using var scope = new ServiceFixtureScope();
        var silentCard = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var defectStrike = MakeCard(new StrikeDefect(), new DefectCardPool(), "STRIKE_DEFECT");
        var defectAncient = MakeCard(new BiasedCognition(), new DefectCardPool(), "BIASED_COGNITION");
        var sharedStrikeA = MakeCard(new StrikeDefect(), new DefectCardPool(), "CUSTOM_STRIKE_A");
        var sharedStrikeB = MakeCard(new StrikeDefect(), new DefectCardPool(), "CUSTOM_STRIKE_B");
        var cards = new[] { silentCard, defectStrike, defectAncient, sharedStrikeA, sharedStrikeB };
        scope.SetCards(cards);

        var catalog = scope.CreateEmptyCatalog(cards);
        var normalDefect = new CardSkinOption(
            "normal:defect",
            "Normal Defect",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["StrikeDefect"] = "res://normal/strike.png" },
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
        var normalAncient = new CardSkinOption(
            "normal:ancient",
            "Normal Ancient",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase)
            {
                ["BiasedCognition"] = new("res://normal/biased.png", "res://normal/biased.png")
            });
        AddConfiguredGroup(catalog, "defect", normalDefect);
        AddConfiguredGroup(catalog, "ancients", normalAncient);
        catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
        scope.SetCatalog(catalog);

        // Simulate legacy config where defect had explicit disabled normal packs + AllOriginal preset in bundle.
        var configJson = """
            {
              "CardPriorityDefaultsVersion": 1,
              "CardSkinPriorities": {
                "defect": [{ "OptionId": "normal:defect", "Enabled": false }]
              },
              "Selections": {
                "cards:defect": "__base__",
                "cards:ancients": "normal:ancient"
              },
              "CardSkinPresets": [
                { "Name": "vanilla_preset", "CategoryId": "defect", "AllOriginal": true }
              ],
              "ActiveCardSkinPresets": {
                "defect": "vanilla_preset"
              }
            }
            """;
        scope.SetConfig(configJson);
        InvokeStatic(ServiceType, "SanitizeCardSelections");
        InvokeStatic(ServiceType, "MigrateCardAllOriginalIntentLocked");

        Require(SkinService.IsCategoryExplicitAllOriginal("defect"),
            "迁移必须在外部异画导入前识别原本全关普通卡面包的分类并置显式原版意图。");
        Require(!SkinService.IsCategoryExplicitAllOriginal("ancients"),
            "仍有启用的分类不得被误判为显式全原版。");

        // Now import external signatures into catalog.
        var silentSigA = new ExternalSignatureCatalogEntry(
            idUpper,
            "PackA",
            "DaLei Silent",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [silentCard.Id.ToString()] = "DaLei Silent" });
        var defectSig = new ExternalSignatureCatalogEntry(
            SignatureCardPresentation.EncodeOptionId("defect_sig"),
            "defect_sig",
            "Defect Sig",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defectStrike.Id.ToString()] = "Defect Sig",
                [sharedStrikeA.Id.ToString()] = "Defect Sig"
            });
        catalog.ReplaceExternalCardSignatureOptions([silentSigA, defectSig]);
        scope.ResetCardLookupCache();

        var silentEntries = SkinService.GetCardPriorityOptions("silent");
        Require(silentEntries.Count == 1 && !silentEntries[0].Enabled,
            "新导入且无普通卡面的异画分类条目必须默认不勾选。");
        Require(!SkinService.IsCategoryExplicitAllOriginal("silent"),
            "读取仅含默认未勾选异画项的分类列表时，不得写入显式全关意图。");

        // Disabling last normal/external option vs enabling updates explicit intent cleanly.
        SkinService.SetCardPriorityEnabled("silent", idUpper, true);
        Require(!SkinService.IsCategoryExplicitAllOriginal("silent"),
            "启用任一异画项后显式全关意图必须关闭。");
        SkinService.SetCardPriorityEnabled("silent", idUpper, false);
        Require(SkinService.IsCategoryExplicitAllOriginal("silent"),
            "手动关闭最后一个选项后必须记录显式全关意图。");
        SkinService.SetCardPriorityEnabled("silent", idUpper, true);
        Require(!SkinService.IsCategoryExplicitAllOriginal("silent"),
            "重新开启后必须解除显式全关意图。");

        // Partial coverage fallback on defect: normal:defect covers StrikeDefect, doesn't cover BiasedCognition (which falls through if defect isn't all-original).
        SkinService.SetCardPriorityEnabled("defect", "normal:defect", true);
        SkinService.SetCardPriorityEnabled("defect", "normal:defect", false);
        // Disable all options on defect -> BiasedCognition must ALSO stop at defect ExplicitAllOriginal instead of dropping into ancients.
        var biasedStop = SkinService.ResolveCardVisualDecision(defectAncient);
        Require(biasedStop.Mode == CardSignatureMode.ExplicitVanilla && biasedStop.SuppressExternal,
            "显式全关的角色分类必须拦截其专属先古牌回退到先古分类或外部默认。");

        // Bundle transaction clone & preset round-trip deep-copies CardExplicitAllOriginalGroups cleanly.
        var cfgObj = scope.GetConfig();
        var cloned = AccessTools.Method(ConfigType, "CloneForBundleTransaction")!.Invoke(cfgObj, null)!;
        var origList = (List<string>)AccessTools.Property(ConfigType, "CardExplicitAllOriginalGroups")!.GetValue(cfgObj)!;
        var clonedList = (List<string>)AccessTools.Property(ConfigType, "CardExplicitAllOriginalGroups")!.GetValue(cloned)!;
        Require(clonedList.Contains("defect", StringComparer.OrdinalIgnoreCase) &&
                !clonedList.Contains("silent", StringComparer.OrdinalIgnoreCase),
            "配置事务克隆必须保留当前的 CardExplicitAllOriginalGroups 快照。");
        clonedList.Add("ironclad");
        Require(!origList.Contains("ironclad", StringComparer.OrdinalIgnoreCase),
            "配置事务克隆必须深拷贝 CardExplicitAllOriginalGroups，不能与原配置共用同一个列表实例。");

        // When no external library is bound, new fields keep legacy behavior intact.
        SignatureCardPresentation.ResetForTests();
        var noLibDecision = SkinService.ResolveCardVisualDecision(defectStrike);
        Require(!noLibDecision.ShouldRenderExternal && !noLibDecision.ExternalEnabled,
            "未安装异画库时不得激活任何外部异画渲染路径。");
    }

    private static void TestDiscoveryDeferredSyncAndDegrade()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();
        var cardSameA = MakeCard(new StrikeDefect(), new DefectCardPool(), "MODEL_STRIKE_A");
        var cardSameB = MakeCard(new StrikeDefect(), new DefectCardPool(), "MODEL_STRIKE_B");
        var ancientCard = MakeCard(new BiasedCognition(), new DefectCardPool(), "BIASED_COGNITION");
        var cards = new[] { cardSameA, cardSameB, ancientCard };
        scope.SetCards(cards);
        var catalog = scope.CreateEmptyCatalog(cards);
        catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
        scope.SetCatalog(catalog);
        scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

        try
        {
            var dirtyCalls = 0;
            var bound = SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]);
            Require(bound, "完整能力的异画库契约必须绑定成功。");
            SkinService.WireExternalSignatureBridge();

            // Initially registered nothing -> snapshot empty, generation 0.
            var initialGen = SkinService.CardCatalogGeneration;
            Require(!SkinService.RefreshExternalCardSignatures(cards),
                "初始空注册快照不应空转增加目录代次。");
            Require(SkinService.CardCatalogGeneration == initialGen,
                "无变更刷新不得增加 CardCatalogGeneration。");

            // Simulate delayed registrations via AddSignatureByCardId (including two cards with SAME CLR class Name!).
            SignatureCardPresentation.ExternalRegistryChangedHandler = () => dirtyCalls++;
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameA.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "PackA", Name = () => "Pack A" });
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameA.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "PackA", Name = () => "Pack A" }); // Duplicate Add triggers coalesced dirty only once.
            SignatureCardPresentation.FlushDirtyNotificationsIfNeeded();
            SignatureCardPresentation.FlushDirtyNotificationsIfNeeded();
            Require(dirtyCalls == 1, "连续重复 Add 应只触发一次合并通知。");

            // Now add PackA on Ancient and Packa (different case!) on cardSameB.
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "PackA", Name = () => "Pack A" });
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameB.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "packa", Name = () => "Pack a" });

            Require(SkinService.RefreshExternalCardSignatures(cards),
                "异画从空变有后必须允许刷新并提升目录代次。");
            var genAfterAdd = SkinService.CardCatalogGeneration;
            Require(genAfterAdd == initialGen + 1, "真实新增异画条目后必须递增 CardCatalogGeneration。");

            // Second identical refresh must be a no-op on generation.
            Require(!SkinService.RefreshExternalCardSignatures(cards),
                "内容未变的重复同步不应变更目录代次。");
            Require(SkinService.CardCatalogGeneration == genAfterAdd,
                "内容未变时目录代次不得递增。");

            // Verify MODEL_STRIKE_A ONLY sees PackA, MODEL_STRIKE_B ONLY sees packa (same CLR class StrikeDefect!), and ancient appears in both defect and ancients.
            var optsA = SkinService.GetCardOptionsForDisplay(cardSameA).Options;
            var optsB = SkinService.GetCardOptionsForDisplay(cardSameB).Options;
            Require(optsA.Count == 1 && optsA[0].ExternalSignatureRawId == "PackA",
                "同 CLR 类名但不同 ModelId 的卡牌必须按完整 ModelId 隔离异画来源（A 不得看到 packa）。");
            Require(optsB.Count == 1 && optsB[0].ExternalSignatureRawId == "packa",
                "同 CLR 类名但不同 ModelId 的卡牌必须按完整 ModelId 隔离异画来源（B 不得看到 PackA）。");

            var ancientDefectOpts = SkinService.GetCardPriorityOptions("defect");
            var ancientGroupOpts = SkinService.GetCardPriorityOptions("ancients");
            Require(ancientDefectOpts.Any(o => o.OptionId == SignatureCardPresentation.EncodeOptionId("PackA")) &&
                    ancientGroupOpts.Any(o => o.OptionId == SignatureCardPresentation.EncodeOptionId("PackA")),
                "角色专属先古异画牌必须同时进入角色分类与 ancients 分类。");

            // Save per-card selection -> uninstall (empty catalog) -> reinstall restores selection.
            var packAOptionId = SignatureCardPresentation.EncodeOptionId("PackA");
            SkinService.ApplyCardSelection(cardSameA, packAOptionId);
            Require(SkinService.GetCardOverrideSelection(cardSameA) == packAOptionId,
                "保存外部异画单卡选择应生效。");

            FakeSignatureLib.Reset();
            Require(SkinService.RefreshExternalCardSignatures(cards), "卸载后目录应同步刷新为空。");
            Require(SkinService.GetCardOverrideSelection(cardSameA) == SkinService.InheritCardSelectionId,
                "外部异画卸载后显示应暂时回退跟随分类，不得报错。");

            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameA.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "PackA", Name = () => "Pack A" });
            Require(SkinService.RefreshExternalCardSignatures(cards), "重装后目录应恢复外部异画。");
            Require(SkinService.GetCardOverrideSelection(cardSameA) == packAOptionId,
                "重装同 ID 外部异画后必须自动恢复先前保存的单卡选择，未丢失配置。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
        }

        // Now verify fail-closed behavior with a genuinely incomplete PersistedAssemblyBuilder assembly.
        CapturedWarns.Clear();
        var brokenAsm = BuildBrokenSignatureLibAssembly();
        var brokenBind = SignatureCardPresentation.TryBindAssembly(brokenAsm, brokenAsm.GetTypes());
        var brokenBindRepeat = SignatureCardPresentation.TryBindAssembly(brokenAsm, brokenAsm.GetTypes());
        Require(!brokenBind && !brokenBindRepeat && !SignatureCardPresentation.IsActive && SignatureCardPresentation.HasDegradedContract,
            "缺少必需成员的异画库必须整体停用并降级，不得留下半挂状态。");
        Require(CapturedWarns.Count == 1,
            $"不兼容异画库降级必须只输出一条汇总告警（当前={CapturedWarns.Count}）。");
        Require(Harmony.GetAllPatchedMethods().All(method =>
                Harmony.GetPatchInfo(method)?.Owners.Contains("Gurio.SkinChanger.ExternalSignatureCompat") != true),
            "降级时专用 Harmony owner 上必须零残留补丁。");
        SignatureCardPresentation.ResetForTests();
    }

    private static void TestAuthorHookChainAndBaselineCleanup()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();
        FakeAuthorSignatureHooks.Reset();

        var nativeBoundary = new Harmony("SkinChanger.Tests.SignatureNCardBoundary");
        nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
            prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        if (typeof(NCardHolder).TypeInitializer != null)
        {
            nativeBoundary.Patch(typeof(NCardHolder).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        }

        var authorHarmony = new Harmony("Test.Author.SignatureHooks");
        try
        {
            FakeAuthorSignatureHooks.Install(authorHarmony);

            var cardModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            scope.SetCards([cardModel]);
            var catalog = scope.CreateEmptyCatalog([cardModel]);
            var normalOpt = new CardSkinOption(
                "normal:silent",
                "Normal Silent",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Neutralize"] = "res://normal/n.png" },
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
            AddConfiguredGroup(catalog, "silent", normalOpt);
            catalog.FinalizeCardGroups(scope.EntriesFromCards([cardModel]));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var infoA = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigA",
                Name = () => "Sig A",
                AutoHideUnhover = true
            };
            var infoB = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigB",
                Name = () => "Sig B",
                AutoHideUnhover = false
            };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, infoB);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[cardModel.Id] = infoB;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "测试异画契约绑定失败。");
            SkinService.RefreshExternalCardSignatures([cardModel]);

            var nCard = MakeFakeNCard(cardModel, ready: true);
            var holder = MakeFakeHolder(nCard);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;

            // Initialize %Signature* layers cleanly as real Reload does when the card enters tree.
            FakeSignatureLib.FakeNCardHelper.AfterReload(nCard);

            // 1. Select NormalCardPack -> suppresses external; even when FakeAuthorSignatureHooks.AfterShow
            // forcibly adds a glass layer despite Prefix returning false, our late HideSignature postfix MUST unwind it!
            SkinService.SetCardPriorityEnabled("silent", "normal:silent", true);
            FakeSignatureLib.FakeNCardHelper.ShowSignature(nCard);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(nCard)?.Visible != true,
                "选普通卡面包时 ShowSignature 的异画层必须被压制隐藏。");
            Require(!FakeAuthorSignatureHooks.HasGlassOverlay(nCard),
                "即使 Author Postfix 在 Prefix 返回 false 后仍执行并插层，晚 Hide 清理必须将毛玻璃还原干净。");
            Require(FakeSignatureLib.FakeNCardHelper.LastHideInternalFadePassed,
                "HideSignature 内部复原调用 FadeDescription 时必须放行，不得阻断恢复动画。");

            // Hover fade on suppressed card must be blocked, and Verify must output false.
            var fadeCallsBefore = FakeSignatureLib.FakeNCardHelper.HoverFadeCount;
            FakeSignatureLib.FakeNCardHelper.FadeDescription(nCard, 0f, 0.2f, false);
            Require(FakeSignatureLib.FakeNCardHelper.HoverFadeCount == fadeCallsBefore,
                "压制状态下外部 hover FadeDescription 必须被拦住。");
            Require(!FakeSignatureLib.FakeNCardHolderPatch.Verify(holder, out var shouldHideHover) && !shouldHideHover,
                "压制状态下 NCardHolderPatch.Verify 必须读到禁用并输出 false。");

            // 2. Select SigA -> ShowSignature -> ApplySignature runs once cleanly, and both author hooks & hover Verify see SigA (NOT lib's CurrentSignature SigB!).
            var sigAOptionId = SignatureCardPresentation.EncodeOptionId("SigA");
            SkinService.ApplyCardSelection(cardModel, sigAOptionId);
            FakeAuthorSignatureHooks.ResetCounters();
            FakeSignatureLib.FakeNCardHelper.ApplyCount = 0;

            SignatureCardPresentation.SynchronizeCardNode(nCard);
            Require(FakeSignatureLib.FakeNCardHelper.ApplyCount == 1,
                "选中外部异画后 ShowSignature -> ApplySignature 只能运行一遍，不能重复 Apply。");
            Require(FakeAuthorSignatureHooks.LastSeenSignatureId == "SigA",
                "作者钩子 Must 见到切换器指定的 SigA，而不是异画库字典里的 SigB。");
            Require(FakeAuthorSignatureHooks.HasGlassOverlay(nCard),
                "选中外部异画 SigA 时必须保留作者毛玻璃边框特效。");
            Require(FakeSignatureLib.FakeNCardHolderPatch.Verify(holder, out var hideSigA) && hideSigA &&
                    FakeSignatureLib.FakeNCardHelper.LastVerifySeenSignatureId == "SigA",
                "hover Verify 必须按节点实际选中的 SigA 决定 AutoHideDescriptionWhenUnhover（SigA=true, SigB=false）。");

            // 3. Switching back to explicit "__base__" cleans up via PrepareForBaselineOrReuse / SynchronizeCardNode before baseline capture.
            SkinService.ApplyCardSelection(cardModel, SkinCatalog.BaseOptionId);
            SignatureCardPresentation.PrepareForBaselineOrReuse(nCard, isReuse: false);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(nCard)?.Visible != true &&
                    !FakeAuthorSignatureHooks.HasGlassOverlay(nCard),
                "切回游戏原版或基线捕获前必须已把异画层及作者毛玻璃清理完毕。");

            // 4. Pool rebind cleanup + exception unwind safety.
            SkinService.ApplyCardSelection(cardModel, sigAOptionId);
            SignatureCardPresentation.SynchronizeCardNode(nCard);
            var anotherModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE_2");
            AccessTools.Field(typeof(NCard), "_model")!.SetValue(nCard, anotherModel);
            SignatureCardPresentation.PrepareForBaselineOrReuse(nCard, isReuse: true);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(nCard)?.Visible != true &&
                    !FakeAuthorSignatureHooks.HasGlassOverlay(nCard),
                "对象池复用换绑新模型前必须彻底清除上一张牌的异画残留。");

            // Verify Verify() exception never leaks scope on thread-local stack.
            FakeSignatureLib.FakeNCardHolderPatch.ThrowOnceInVerify = true;
            try { FakeSignatureLib.FakeNCardHolderPatch.Verify(holder, out _); } catch { /* expected */ }
            Require(FakeSignatureLib.FakeSignatureManager.GetCurrentSignature(cardModel) == infoB,
                "Verify 抛出异常后 Finalizer 必须无条件弹栈，不能污染后续作用域查询。");
        }
        finally
        {
            authorHarmony.UnpatchAll(authorHarmony.Id);
            SignatureCardPresentation.ResetForTests();
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static void TestNodeIsolationInspectPreviewAndZeroLibWrites()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();

        var nativeBoundary = new Harmony("SkinChanger.Tests.SignatureNodeIsolationBoundary");
        nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
            prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        try
        {
            var cardModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            scope.SetCards([cardModel]);
            var catalog = scope.CreateEmptyCatalog([cardModel]);
            catalog.FinalizeCardGroups(scope.EntriesFromCards([cardModel]));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var infoA = new FakeSignatureLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
            var infoB = new FakeSignatureLib.FakeSignatureInfo { Id = "SigB", Name = () => "Sig B" };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, infoB);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[cardModel.Id] = infoB;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "绑定失败。");
            SkinService.RefreshExternalCardSignatures([cardModel]);

            var inspectNode = MakeFakeNCard(cardModel, ready: true);
            var gridNode = MakeFakeNCard(cardModel, ready: true);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;

            var sigAOption = SignatureCardPresentation.EncodeOptionId("SigA");
            var sigBOption = SignatureCardPresentation.EncodeOptionId("SigB");
            SkinService.ApplyCardSelection(cardModel, sigBOption);

            // Grid node keeps SigB while Inspect node hovers SigA.
            SignatureCardPresentation.SynchronizeCardNode(gridNode);
            SkinService.SetInspectNodePreview(inspectNode, cardModel.Id.ToString(), sigAOption);
            SignatureCardPresentation.SynchronizeCardNode(inspectNode);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(inspectNode)?.RenderedId == "SigA" &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(gridNode)?.RenderedId == "SigB",
                "检视页预览 SigA 必须只作用于检视节点，同模型的牌库格子节点必须保持 SigB。");

            // Rapid preview A -> B -> vanilla -> clear restore.
            SkinService.SetInspectNodePreview(inspectNode, cardModel.Id.ToString(), SkinCatalog.BaseOptionId);
            SignatureCardPresentation.SynchronizeCardNode(inspectNode);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(inspectNode)?.Visible != true &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(gridNode)?.RenderedId == "SigB",
                "检视页悬停预览原版时，只有检视节点退出异画，同名牌库格子仍保持 SigB。");

            SkinService.ClearInspectNodePreview(inspectNode);
            SignatureCardPresentation.SynchronizeCardNode(inspectNode);
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(inspectNode)?.RenderedId == "SigB",
                "撤销检视预览后检视节点必须恢复为实际保存的 SigB。");

            // RefreshKey changes between FollowExternal ("__base__") and ExplicitVanilla ("__base__") and when lib Enable flips!
            SkinService.ApplyCardSelection(cardModel, SkinService.InheritCardSelectionId);
            var followEnabledKey = SkinService.GetCardRenderRefreshKey(cardModel, gridNode);
            SkinService.ApplyCardSelection(cardModel, SkinCatalog.BaseOptionId);
            var vanillaKey = SkinService.GetCardRenderRefreshKey(cardModel, gridNode);
            Require(!string.Equals(followEnabledKey, vanillaKey, StringComparison.Ordinal),
                "跟随模式(__base__)与显式原版(__base__)尽管有效选项 ID 字符串相同，刷新键必须不同。");

            SkinService.ApplyCardSelection(cardModel, sigAOption);
            var selEnabledKey = SkinService.GetCardRenderRefreshKey(cardModel, gridNode);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = false;
            var selDisabledKey = SkinService.GetCardRenderRefreshKey(cardModel, gridNode);
            Require(!string.Equals(selEnabledKey, selDisabledKey, StringComparison.Ordinal),
                "异画库开关状态改变时，即使已选外部异画 ID 相同，刷新键也必须触发更新。");

            // Verify bridge NEVER mutated SignatureEnable or CurrentSignature dictionaries!
            Require(ReferenceEquals(FakeSignatureLib.FakeSignatureManager.CurrentSignature[cardModel.Id], infoB) &&
                    FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardModel.Id] == false,
                "桥接层绝对不能改写异画库自身的 CurrentSignature 或 SignatureEnable 共享字典。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static void TestUnreadyCreationAndPostfixRaceOrdering()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();

        var nativeBoundary = new Harmony("SkinChanger.Tests.SignatureCreationBoundary");
        nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
            prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        try
        {
            var cardModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            scope.SetCards([cardModel]);
            var catalog = scope.CreateEmptyCatalog([cardModel]);
            catalog.FinalizeCardGroups(scope.EntriesFromCards([cardModel]));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var infoA = new FakeSignatureLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[cardModel.Id] = infoA;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "绑定失败。");
            SkinService.RefreshExternalCardSignatures([cardModel]);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;

            var sigAOption = SignatureCardPresentation.EncodeOptionId("SigA");
            SkinService.ApplyCardSelection(cardModel, sigAOption);

            // Case A: Real NCard.Create -> set_Model -> Reload runs BEFORE the card enters tree (_Ready).
            // Must NOT create layers, Show, Apply, Hide, throw NullReferenceException, or degrade bridge!
            var unreadyCard = MakeFakeNCard(cardModel, ready: false);
            SignatureCardPresentation.PrepareForBaselineOrReuse(unreadyCard, isReuse: true);
            FakeSignatureLib.FakeNCardHelper.AfterReload(unreadyCard);
            SignatureCardPresentation.SynchronizeCardNode(unreadyCard);
            Require(SignatureCardPresentation.IsActive,
                "未 Ready 卡牌首次 Reload 不得引发桥接异常退化。");
            Require(FakeSignatureLib.FakeNCardHelper.CreateCount == 0 &&
                    FakeSignatureLib.FakeNCardHelper.ShowCount == 0 &&
                    FakeSignatureLib.FakeNCardHelper.ApplyCount == 0 &&
                    FakeSignatureLib.FakeNCardHelper.HideCount == 0,
                "未 Ready 且未建层的卡牌不得被提前触发建层、Show、Apply 或 Hide。");
            Require(ExternalCardVisualBridge.GetOwnership(unreadyCard) == default,
                "未 Ready 卡牌没有显示异画，不能交出卡面所有权。");

            // Card now enters tree (_Ready = true) -> AfterReload runs FIRST, then SynchronizeCardNode SECOND.
            FakeSignatureLib.MarkReady(unreadyCard);
            SignatureCardPresentation.PrepareForBaselineOrReuse(unreadyCard, isReuse: false);
            FakeSignatureLib.FakeNCardHelper.AfterReload(unreadyCard);
            SignatureCardPresentation.SynchronizeCardNode(unreadyCard);
            Require(FakeSignatureLib.FakeNCardHelper.CreateCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.ShowCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.ApplyCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(unreadyCard)?.RenderedId == "SigA",
                "入树 Ready 后首次 Reload 必须单次建层并单次 Show/Apply。");
            Require(ExternalCardVisualBridge.GetOwnership(unreadyCard) == new ExternalCardVisualOwnership(true, true, true),
                "异画层确实可见后，GetOwnership 才能交出卡面所有权。");

            // Case B: Fresh Ready card where SkinChanger's Reload postfix runs BEFORE SignatureLib's ReloadPatch.Postfix!
            FakeSignatureLib.FakeNCardHelper.CreateCount = 0;
            FakeSignatureLib.FakeNCardHelper.ShowCount = 0;
            FakeSignatureLib.FakeNCardHelper.ApplyCount = 0;
            FakeSignatureLib.FakeNCardHelper.HideCount = 0;

            var raceCard = MakeFakeNCard(cardModel, ready: true);
            // SynchronizeCardNode arrives BEFORE FakeNCardHelper.AfterReload has created %SignatureImg!
            SignatureCardPresentation.SynchronizeCardNode(raceCard);
            FakeSignatureLib.FakeNCardHelper.AfterReload(raceCard);
            Require(SignatureCardPresentation.IsActive,
                "同级 Reload Postfix 切换器先到时不得抛出异常或撤掉兼容桥。");
            Require(FakeSignatureLib.FakeNCardHelper.CreateCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.ShowCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.ApplyCount == 1 &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(raceCard)?.RenderedId == "SigA",
                "切换器先到建层并 Show 后，同次 Reload 紧随其后的库 AfterReload 不得再次重复 Show/Apply。");
            Require(ExternalCardVisualBridge.GetOwnership(raceCard) == new ExternalCardVisualOwnership(true, true, true),
                "竞态后最终所有权必须一致交出。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static void TestSingleCardDrawFailureLibraryFirstOrder()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();
        FakeAuthorSignatureHooks.Reset();
        CapturedWarns.Clear();

        var nativeBoundary = new Harmony("SkinChanger.Tests.SignatureLibFirstFailureBoundary");
        nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
            prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        if (typeof(NCardHolder).TypeInitializer != null)
        {
            nativeBoundary.Patch(typeof(NCardHolder).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
        }

        var authorHarmony = new Harmony("Test.Author.SignatureLibFirstFailureHooks");
        try
        {
            FakeAuthorSignatureHooks.Install(authorHarmony);

            var brokenModel = MakeCard(new StrikeDefect(), new DefectCardPool(), "BROKEN_STRIKE");
            var healthyModel = MakeCard(new Neutralize(), new SilentCardPool(), "HEALTHY_NEUTRALIZE");
            CardModel[] cards = [brokenModel, healthyModel];
            scope.SetCards(cards);
            var catalog = scope.CreateEmptyCatalog(cards);
            catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var brokenInfo = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigBroken",
                Name = () => "Sig Broken",
                AutoHideUnhover = true,
                ThrowOnApply = new NullReferenceException("Simulated GetSignatureSize null texture")
            };
            var goodInfo = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigGood",
                Name = () => "Sig Good",
                AutoHideUnhover = false
            };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(brokenModel.Id, brokenInfo);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(healthyModel.Id, goodInfo);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[brokenModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[brokenModel.Id] = brokenInfo;
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[healthyModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[healthyModel.Id] = goodInfo;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "库先到异常隔离测试绑定失败。");
            SkinService.RefreshExternalCardSignatures(cards);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;

            var baselineRestores = 0;
            var nodeStateRefreshes = 0;
            SignatureCardPresentation.RestoreBaselineHandler = _ => baselineRestores++;
            SignatureCardPresentation.ExternalNodeStateChangedHandler = _ => nodeStateRefreshes++;

            var brokenCard = MakeFakeNCard(brokenModel, ready: true);
            var brokenHolder = MakeFakeHolder(brokenCard);
            var healthyCard = MakeFakeNCard(healthyModel, ready: true);

            // Library-first order on brokenCard: ReloadPatch.Postfix -> AfterReload FIRST, CardLayoutFinalPatch.Postfix -> SynchronizeCardNode SECOND.
            SignatureCardPresentation.PrepareForBaselineOrReuse(brokenCard, isReuse: false);
            var afterReloadResult = FakeSignatureLib.FakeNCardHelper.AfterReload(brokenCard);
            SignatureCardPresentation.SynchronizeCardNode(brokenCard);

            Require(!afterReloadResult, "库先到单卡绘制异常时 AfterReload 必须收住并返回 false。");
            Require(SignatureCardPresentation.IsActive, "单卡贴图缺失异常不得触发整套异画桥降级。");
            Require(FakeSignatureLib.FakeNCardHelper.ShowCount == 1,
                $"库先到异常后同次 Reload 的 SynchronizeCardNode 不得再次重调 ShowSignature（当前={FakeSignatureLib.FakeNCardHelper.ShowCount}）。");
            Require(FakeSignatureLib.FakeNCardHelper.IsOriginVanillaVisible(brokenCard),
                "库先到异常后必须经 HideSignature 恢复该卡被隐藏的原版层。");
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(brokenCard)?.Visible != true,
                "库先到异常后该卡的异画覆盖层必须保持隐藏。");
            Require(!FakeAuthorSignatureHooks.HasGlassOverlay(brokenCard),
                "库先到异常后恢复流程必须清理掉异常前挂上的作者特效层。");
            Require(baselineRestores >= 1 && nodeStateRefreshes >= 1,
                "库先到异常恢复必须触发基线恢复与节点呈现刷新回调。");
            Require(ExternalCardVisualBridge.GetOwnership(brokenCard) == default,
                "库先到异常回退原版后不得继续交出卡面所有权。");

            var fadeCallsBefore = FakeSignatureLib.FakeNCardHelper.HoverFadeCount;
            FakeSignatureLib.FakeNCardHelper.FadeDescription(brokenCard, 0f, 0.2f, false);
            Require(FakeSignatureLib.FakeNCardHelper.HoverFadeCount == fadeCallsBefore &&
                    !FakeSignatureLib.FakeNCardHolderPatch.Verify(brokenHolder, out _),
                "回退原版的单卡在悬停/移出时不得被异画库把原版文字淡成透明。");
            Require(CapturedWarns.Count == 1 &&
                    CapturedWarns[0].Contains(brokenModel.Id.ToString(), StringComparison.Ordinal) &&
                    CapturedWarns[0].Contains("NullReferenceException", StringComparison.Ordinal) &&
                    CapturedWarns[0].Contains("GetSignatureSize", StringComparison.Ordinal),
                $"单卡异常必须记录一条含卡牌 ID 与异常信息的 Warn（实际={string.Join(" | ", CapturedWarns)}）。");

            // Healthy card in the same session MUST still draw its signature normally.
            SignatureCardPresentation.PrepareForBaselineOrReuse(healthyCard, isReuse: false);
            var healthyResult = FakeSignatureLib.FakeNCardHelper.AfterReload(healthyCard);
            SignatureCardPresentation.SynchronizeCardNode(healthyCard);
            Require(healthyResult &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(healthyCard)?.Visible == true &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(healthyCard)?.RenderedId == "SigGood" &&
                    !FakeSignatureLib.FakeNCardHelper.IsOriginVanillaVisible(healthyCard),
                "单卡异常后另一张正常卡仍必须照常绘制异画。");
            Require(ExternalCardVisualBridge.GetOwnership(healthyCard) == new ExternalCardVisualOwnership(true, true, true),
                "正常卡绘制异画成功后所有权必须保持一致。");
        }
        finally
        {
            authorHarmony.UnpatchAll(authorHarmony.Id);
            SignatureCardPresentation.ResetForTests();
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static void TestSingleCardDrawFailureSkinChangerFirstOrder()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();
        FakeAuthorSignatureHooks.Reset();
        CapturedWarns.Clear();

        var nativeBoundary = new Harmony("SkinChanger.Tests.SignatureSkinChangerFirstFailureBoundary");
        nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
            prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));

        var authorHarmony = new Harmony("Test.Author.SignatureSkinChangerFirstFailureHooks");
        try
        {
            FakeAuthorSignatureHooks.Install(authorHarmony);

            var brokenModel = MakeCard(new StrikeDefect(), new DefectCardPool(), "BROKEN_DEFEND");
            var healthyModel = MakeCard(new Neutralize(), new SilentCardPool(), "HEALTHY_STRIKE");
            CardModel[] cards = [brokenModel, healthyModel];
            scope.SetCards(cards);
            var catalog = scope.CreateEmptyCatalog(cards);
            catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var brokenInfo = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigBroken",
                Name = () => "Sig Broken",
                ThrowOnApply = new NullReferenceException("Simulated GetSignatureSize null texture")
            };
            var goodInfo = new FakeSignatureLib.FakeSignatureInfo
            {
                Id = "SigGood",
                Name = () => "Sig Good"
            };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(brokenModel.Id, brokenInfo);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(healthyModel.Id, goodInfo);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[brokenModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[brokenModel.Id] = brokenInfo;
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[healthyModel.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[healthyModel.Id] = goodInfo;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "我们先到异常隔离测试绑定失败。");
            SkinService.RefreshExternalCardSignatures(cards);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;

            SkinService.ApplyCardSelection(brokenModel, SignatureCardPresentation.EncodeOptionId("SigBroken"));
            SkinService.ApplyCardSelection(healthyModel, SignatureCardPresentation.EncodeOptionId("SigGood"));

            var brokenCard = MakeFakeNCard(brokenModel, ready: true);
            var healthyCard = MakeFakeNCard(healthyModel, ready: true);

            // SkinChanger-first order on brokenCard: CardLayoutFinalPatch.Postfix -> SynchronizeCardNode FIRST, ReloadPatch.Postfix -> AfterReload SECOND.
            SignatureCardPresentation.PrepareForBaselineOrReuse(brokenCard, isReuse: false);
            SignatureCardPresentation.SynchronizeCardNode(brokenCard);
            var trailingAfterReload = FakeSignatureLib.FakeNCardHelper.AfterReload(brokenCard);

            Require(!trailingAfterReload, "我们先到异常恢复后，后到的库 AfterReload 必须直接跳过并返回 false。");
            Require(SignatureCardPresentation.IsActive, "我们先到顺序下的单卡异常不得撤掉整套异画桥。");
            Require(FakeSignatureLib.FakeNCardHelper.ShowCount == 1,
                $"我们先到异常后，后到的库回调不得再调一次 ShowSignature（当前={FakeSignatureLib.FakeNCardHelper.ShowCount}）。");
            Require(FakeSignatureLib.FakeNCardHelper.IsOriginVanillaVisible(brokenCard),
                "我们先到顺序发生单卡异常后必须恢复被隐藏的原版层。");
            Require(FakeSignatureLib.FakeNCardHelper.SignatureImg(brokenCard)?.Visible != true,
                "我们先到异常后异画覆盖层必须保持隐藏。");
            Require(!FakeAuthorSignatureHooks.HasGlassOverlay(brokenCard),
                "我们先到异常后作者挂层必须已被清理。");
            Require(ExternalCardVisualBridge.GetOwnership(brokenCard) == default,
                "我们先到异常回退后不得交出卡面所有权。");
            Require(CapturedWarns.Count == 1 &&
                    CapturedWarns[0].Contains(brokenModel.Id.ToString(), StringComparison.Ordinal) &&
                    CapturedWarns[0].Contains("NullReferenceException", StringComparison.Ordinal) &&
                    CapturedWarns[0].Contains("GetSignatureSize", StringComparison.Ordinal),
                $"我们先到单卡异常必须只打一条含卡牌 ID 与异常信息的 Warn（实际={string.Join(" | ", CapturedWarns)}）。");

            // Healthy card in SkinChanger-first order MUST draw normally.
            SignatureCardPresentation.PrepareForBaselineOrReuse(healthyCard, isReuse: false);
            SignatureCardPresentation.SynchronizeCardNode(healthyCard);
            FakeSignatureLib.FakeNCardHelper.AfterReload(healthyCard);
            Require(FakeSignatureLib.FakeNCardHelper.ShowCount == 2 &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(healthyCard)?.Visible == true &&
                    FakeSignatureLib.FakeNCardHelper.SignatureImg(healthyCard)?.RenderedId == "SigGood" &&
                    !FakeSignatureLib.FakeNCardHelper.IsOriginVanillaVisible(healthyCard),
                "我们先到单卡异常后，另一张正常卡仍必须单次绘制异画成功。");
            Require(ExternalCardVisualBridge.GetOwnership(healthyCard) == new ExternalCardVisualOwnership(true, true, true),
                "正常卡绘制异画后所有权必须一致交出。");

            // Genuine contract failure (e.g. MissingMethodException) MUST still propagate & trigger whole-bridge degrade.
            brokenInfo.ThrowOnApply = new MissingMethodException("Simulated missing contract member");
            SignatureCardPresentation.PrepareForBaselineOrReuse(brokenCard, isReuse: false);
            var caughtMissingMember = false;
            try
            {
                FakeSignatureLib.FakeNCardHelper.AfterReload(brokenCard);
            }
            catch (MissingMethodException)
            {
                caughtMissingMember = true;
            }

            Require(caughtMissingMember &&
                    !SignatureCardPresentation.IsActive &&
                    SignatureCardPresentation.HasDegradedContract,
                "真正的契约缺失异常（如 MissingMethodException）不得被当成单卡绘制失败吞掉，仍须走整体降级。");
        }
        finally
        {
            authorHarmony.UnpatchAll(authorHarmony.Id);
            SignatureCardPresentation.ResetForTests();
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static void TestDefaultUncheckedReorderAndPresetRoundTrip()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();

        var card1 = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var card2 = MakeCard(new StrikeDefect(), new DefectCardPool(), "STRIKE_DEFECT");
        CardModel[] cards = [card1, card2];
        scope.SetCards(cards);
        var catalog = scope.CreateEmptyCatalog(cards);
        catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
        scope.SetCatalog(catalog);
        scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

        try
        {
            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "绑定失败。");

            var infoA = new FakeSignatureLib.FakeSignatureInfo { Id = "DaLeiSig", Name = () => "DaLei" };
            var infoB = new FakeSignatureLib.FakeSignatureInfo { Id = "25DSig", Name = () => "2.5D" };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(card1.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(card1.Id, infoB);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[card1.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[card1.Id] = infoA;

            SkinService.RefreshExternalCardSignatures(cards);
            var idA = SignatureCardPresentation.EncodeOptionId("DaLeiSig");
            var idB = SignatureCardPresentation.EncodeOptionId("25DSig");

            var silentOptions = SkinService.GetCardPriorityOptions("silent");
            Require(silentOptions.Count == 2 && silentOptions.All(o => !o.Enabled),
                "猎人仅含两套异画时初始应全部默认不勾选。");
            Require(!SkinService.IsCategoryExplicitAllOriginal("silent") &&
                    SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.FollowExternal,
                "初始默认未勾选猎人分类应跟随异画库。");

            // 1. Reorder disabled items ONLY -> MUST NOT flip into explicit all-original!
            var secondBeforeMove = silentOptions[1].OptionId;
            Require(SkinService.MoveCardPriority("silent", secondBeforeMove, -1),
                "调整未勾选项顺序应成功。");
            Require(SkinService.GetCardPriorityOptions("silent")[0].OptionId == secondBeforeMove,
                "重排顺序必须保存生效。");
            Require(!SkinService.IsCategoryExplicitAllOriginal("silent") &&
                    SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.FollowExternal,
                "单纯重排全未勾选分类绝不能把跟随异画库改写成明确全原版。");

            // 2. Save current untouched-follow preset -> switch category to explicit all-original -> reapply saved preset -> restores FollowExternal!
            Require(SkinService.CreateCardSkinPreset("silent", "silent_follow"), "保存预设应成功。");
            SkinService.SetCardPriorityEnabled("silent", idA, true);
            SkinService.SetCardPriorityEnabled("silent", idA, false);
            Require(SkinService.IsCategoryExplicitAllOriginal("silent") &&
                    SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.ExplicitVanilla,
                "手动开启并关闭最后一项后必须成为明确全原版。");

            Require(SkinService.ApplyCardSkinPreset("silent", "silent_follow"), "重新应用预设应成功。");
            Require(!SkinService.IsCategoryExplicitAllOriginal("silent") &&
                    SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.FollowExternal,
                "保存并重新应用全未勾选跟随预设后，必须恢复跟随异画库而非误判成明确全原版。");

            // 3. Explicit all-original category PLUS a per-card override -> save preset -> enable category -> reapply -> keeps BOTH ExplicitCategoryAllOriginal AND per-card override!
            SkinService.SetCardPriorityEnabled("silent", idA, true);
            SkinService.SetCardPriorityEnabled("silent", idA, false);
            SkinService.ApplyCardSelection(card1, idB);
            Require(SkinService.CreateCardSkinPreset("silent", "silent_orig_plus_one"), "保存混搭预设应成功。");
            SkinService.SetCardPriorityEnabled("silent", idA, true);
            SkinService.ApplyCardSelection(card1, SkinService.InheritCardSelectionId);
            Require(!SkinService.IsCategoryExplicitAllOriginal("silent"), "启用分类后应清零全原版意图。");

            Require(SkinService.ApplyCardSkinPreset("silent", "silent_orig_plus_one"), "重新应用混搭预设应成功。");
            Require(SkinService.IsCategoryExplicitAllOriginal("silent"),
                "应用“分类明确全原版+单卡覆盖”预设后必须保留分类全原版意图。");
            var card1Decision = SkinService.ResolveCardVisualDecision(card1);
            Require(card1Decision.Mode == CardSignatureMode.SelectedExternalSignature &&
                    card1Decision.SelectedExternalRawId == "25DSig",
                "应用预设后单卡覆盖不得被 AllOriginal 抹掉，仍应优先于分类全原版。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
        }
    }

    private static void TestNoSignatureLibNormalCardRegression()
    {
        using var scope = new ServiceFixtureScope();
        SignatureCardPresentation.ResetForTests();
        Require(!SignatureCardPresentation.IsActive, "无异画库回归前提必须未激活兼容桥。");

        var strike = MakeCard(new StrikeDefect(), new DefectCardPool(), "STRIKE_DEFECT");
        var zap = MakeCard(new Zap(), new DefectCardPool(), "ZAP");
        CardModel[] cards = [strike, zap];
        scope.SetCards(cards);

        var catalog = scope.CreateEmptyCatalog(cards);
        var pack1 = new CardSkinOption(
            "normal:pack1",
            "Pack 1",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["StrikeDefect"] = "res://p1/s.png" },
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
        var pack2 = new CardSkinOption(
            "normal:pack2",
            "Pack 2",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["StrikeDefect"] = "res://p2/s.png", ["Zap"] = "res://p2/z.png" },
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
        AddConfiguredGroup(catalog, "defect", pack1);
        AddConfiguredGroup(catalog, "defect", pack2);
        catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
        scope.SetCatalog(catalog);
        scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

        // Reorder enabled packs -> pack2 wins for strike.
        SkinService.SetCardPriorityEnabled("defect", "normal:pack1", true);
        SkinService.SetCardPriorityEnabled("defect", "normal:pack2", true);
        SkinService.MoveCardPriority("defect", "normal:pack2", -1);
        Require(SkinService.GetEffectiveCardSelection(strike) == "normal:pack2",
            "无异画库时重排普通卡面包优先级必须生效。");

        // Disable both -> explicit vanilla; reorder disabled normal packs -> stays vanilla.
        SkinService.SetCardPriorityEnabled("defect", "normal:pack2", false);
        SkinService.SetCardPriorityEnabled("defect", "normal:pack1", false);
        Require(SkinService.GetEffectiveCardSelection(strike) == SkinCatalog.BaseOptionId &&
                SkinService.IsCategoryExplicitAllOriginal("defect"),
            "关闭全部普通卡面包后必须回到游戏原版并置显式全原版意图。");

        SkinService.MoveCardPriority("defect", "normal:pack1", -1);
        Require(SkinService.GetEffectiveCardSelection(strike) == SkinCatalog.BaseOptionId,
            "全关普通卡面包重排后仍须保持原版。");

        // Per-card override on an explicitly all-original normal category + preset round-trip.
        SkinService.ApplyCardSelection(zap, "normal:pack2");
        Require(SkinService.CreateCardSkinPreset("defect", "defect_mixed"), "保存普通卡面预设应成功。");
        SkinService.SetCardPriorityEnabled("defect", "normal:pack1", true);
        SkinService.ApplyCardSelection(zap, SkinService.InheritCardSelectionId);
        Require(SkinService.ApplyCardSkinPreset("defect", "defect_mixed"), "应用普通卡面预设应成功。");
        Require(SkinService.GetEffectiveCardSelection(strike) == SkinCatalog.BaseOptionId &&
                SkinService.GetEffectiveCardSelection(zap) == "normal:pack2",
            "无异画库时普通卡面预设必须同时保留全关分类和单卡覆盖。");

        // Legacy AllOriginal preset still disables all normal packs cleanly.
        var cfg = (SkinConfig)scope.GetConfig();
        cfg.CardSkinPresets.Add(new CardSkinPreset { Name = "legacy_all_orig", CategoryId = "defect", AllOriginal = true });
        Require(SkinService.ApplyCardSkinPreset("defect", "legacy_all_orig"), "应用旧版 AllOriginal 预设应成功。");
        Require(SkinService.GetEffectiveCardSelection(strike) == SkinCatalog.BaseOptionId &&
                SkinService.GetEffectiveCardSelection(zap) == SkinCatalog.BaseOptionId,
            "旧版 AllOriginal=true 预设仍须让分类及单卡全部退回原版。");
    }

    private static void TestBuildCardOverlaySkipsVirtualOptions()
    {
        using var scope = new ServiceFixtureScope();
        var card = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var catalog = scope.CreateEmptyCatalog([card]);
        catalog.FinalizeCardGroups(scope.EntriesFromCards([card]));
        var sigId = SignatureCardPresentation.EncodeOptionId("SigOverlayTest");
        catalog.ReplaceExternalCardSignatureOptions([
            new ExternalSignatureCatalogEntry(
                sigId,
                "SigOverlayTest",
                "Sig Overlay",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [card.Id.ToString()] = "Sig Overlay" })
        ]);

        var selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards:silent"] = sigId,
            ["cards:item:neutralize"] = sigId
        };
        var priorityStacks = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["silent"] = [sigId]
        };
        var files = catalog.BuildCardOverlay(selections, priorityStacks);
        Require(files.Count == 0,
            "虚拟外部异画选项绝对不能进入 BuildCardOverlay 或 PCK 资源挂载清单。");
    }

    private static Assembly BuildBrokenSignatureLibAssembly()
    {
        var name = new AssemblyName("BrokenFakeSignatureLib_" + Guid.NewGuid().ToString("N"));
        var asm = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        var module = asm.DefineDynamicModule("Main");
        var mgr = module.DefineType("BrokenLib.SignatureManager", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var hasSig = mgr.DefineMethod("HasSignature", MethodAttributes.Public | MethodAttributes.Static, typeof(bool), [typeof(CardModel)]);
        var il = hasSig.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        mgr.CreateType();

        // Missing NCardHelper.HideSignature, IsEnableSignature, etc.
        var tempDir = Directory.CreateTempSubdirectory("sts2_sig_broken_");
        var dllPath = Path.Combine(tempDir.FullName, name.Name + ".dll");
        asm.Save(dllPath);
        return Assembly.Load(File.ReadAllBytes(dllPath));
    }

    private static bool SkipNativeInit() => false;

    private static CardModel MakeCard(CardModel instance, CardPoolModel pool, string entryName)
    {
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(instance, new ModelId("CARD", entryName));
        var prop = AccessTools.Property(instance.GetType(), "CanonicalPortraitPath");
        var portrait = prop?.GetValue(instance) as string ?? $"res://images/packed/card_portraits/{entryName.ToLowerInvariant()}.png";
        var field = AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath");
        field?.SetValue(instance, portrait);
        AccessTools.Field(typeof(CardModel), "_pool")?.SetValue(instance, pool);
        return instance;
    }

    private static NCard MakeFakeNCard(CardModel model, bool ready = true)
    {
        var card = (NCard)RuntimeHelpers.GetUninitializedObject(typeof(NCard));
        AccessTools.Field(typeof(NCard), "_model")!.SetValue(card, model);
        if (ready)
        {
            FakeSignatureLib.MarkReady(card);
        }

        return card;
    }

    private static NCardHolder MakeFakeHolder(NCard card)
    {
        var holder = (FakeCardHolder)RuntimeHelpers.GetUninitializedObject(typeof(FakeCardHolder));
        var field = AccessTools.Field(typeof(NCardHolder), "_cardNode") ??
                    AccessTools.Field(typeof(NCardHolder), "<CardNode>k__BackingField");
        field?.SetValue(holder, card);
        return holder;
    }

    private sealed class FakeCardHolder : NCardHolder
    {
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

    private static object? InvokeStatic(Type type, string methodName, params object[] args) =>
        AccessTools.Method(type, methodName)!.Invoke(null, args);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class ServiceFixtureScope : IDisposable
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
        private readonly string _tempDir;
        private readonly SkinChangerStorage _storage;
        private readonly SkinChangerStorage? _prevStorage;
        private readonly Harmony _pathsHarmony;

        public ServiceFixtureScope()
        {
            _oldConfig = _configProp.GetValue(null);
            _oldCatalog = _catalogProp.GetValue(null);
            _oldCache = _cacheField.GetValue(null);
            var coverage = (IDictionary)_coverageField.GetValue(null)!;
            _oldCoverage = coverage.Cast<DictionaryEntry>().ToArray();
            coverage.Clear();
            _oldCards = _cardsField.GetValue(null);
            _oldFingerprint = _lastFingerprintField.GetValue(null);
            _oldGen = _genProp.GetValue(null);

            _tempDir = Path.Combine(Path.GetTempPath(), "sts2_sig_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _storage = new SkinChangerStorage(_tempDir, _tempDir, "test");
            _prevStorage = _activeStorage;
            _activeStorage = _storage;
            _pathsHarmony = new Harmony("SkinChanger.Tests.SignaturePaths_" + Guid.NewGuid().ToString("N"));
            _pathsHarmony.Patch(
                AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Storage))!,
                prefix: new HarmonyMethod(typeof(ServiceFixtureScope), nameof(GetTestStoragePrefix)));
            _lastFingerprintField.SetValue(null, string.Empty);
        }

        private static bool GetTestStoragePrefix(ref SkinChangerStorage __result)
        {
            if (_activeStorage == null)
            {
                return true;
            }

            __result = _activeStorage;
            return false;
        }

        public void SetCards(CardModel[] cards) => _cardsField.SetValue(null, cards);

        public void SetCatalog(SkinCatalog catalog) => _catalogProp.SetValue(null, catalog);

        public object GetConfig() => _configProp.GetValue(null)!;

        public void SetConfig(string json)
        {
            var cfg = AccessTools.Method(ConfigType, "Deserialize")!.Invoke(null, [json])!;
            _configProp.SetValue(null, cfg);
            ResetCardLookupCache();
        }

        public void ResetCardLookupCache()
        {
            _cacheField.SetValue(null, Activator.CreateInstance(_cacheField.FieldType));
            ((IDictionary)_coverageField.GetValue(null)!).Clear();
        }

        public SkinCatalog CreateEmptyCatalog(CardModel[] cards)
        {
            var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(CatalogType);
            foreach (var name in new[] { "_cardGroups", "_configuredCardGroups", "_pckCardOptions", "_providerInstanceIdentities", "_baselineIndexes", "_cosmeticIndexes", "_groups" })
            {
                var field = AccessTools.Field(CatalogType, name)!;
                field.SetValue(catalog, Activator.CreateInstance(typeof(List<>).MakeGenericType(field.FieldType.GenericTypeArguments[0])));
            }
            AccessTools.Field(CatalogType, "_artPackCardGroups")!.SetValue(catalog, new Dictionary<string, CardSkinGroup>(StringComparer.OrdinalIgnoreCase));
            return catalog;
        }

        public IEnumerable<CardCatalogEntry> EntriesFromCards(CardModel[] cards) =>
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

        public void Dispose()
        {
            _pathsHarmony.UnpatchAll(_pathsHarmony.Id);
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
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    private static class FakeSignatureLib
    {
        public static readonly HashSet<NCard> ReadyCards = [];

        public static void MarkReady(NCard card) => ReadyCards.Add(card);

        public static void Reset()
        {
            ReadyCards.Clear();
            FakeSignatureManager.SignatureInfos.Clear();
            FakeSignatureManager.CurrentSignature.Clear();
            FakeSignatureManager.SignatureEnable.Clear();
            FakeNCardHelper.Reset();
            FakeNCardHolderPatch.ThrowOnceInVerify = false;
        }

        public sealed class FakeSignatureInfo
        {
            public string Id = string.Empty;
            public Func<string>? Name;
            public bool AutoHideUnhover;
            public Exception? ThrowOnApply;
            public bool AutoHideDescriptionWhenUnhover(NCardHolder _) => AutoHideUnhover;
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

            public static bool HasSignature(CardModel card) =>
                SignatureInfos.TryGetValue(card.Id, out var list) && list.Count > 0;

            public static bool IsEnableSignature(CardModel card) =>
                SignatureEnable.TryGetValue(card.Id, out var enabled) && enabled;

            public static FakeSignatureInfo? GetCurrentSignature(CardModel card) =>
                CurrentSignature.TryGetValue(card.Id, out var info) ? info : null;

            public static List<FakeSignatureInfo> GetSignatureInfos(CardModel card) =>
                SignatureInfos.TryGetValue(card.Id, out var list) ? list : [];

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
        }

        public static class FakeNCardHelper
        {
            private static ConditionalWeakTable<NCard, FakeSignatureImgNode> _nodes = new();
            private static ConditionalWeakTable<NCard, BoxState> _originVanillaVisible = new();
            public static int CreateCount { get; set; }
            public static int ShowCount { get; set; }
            public static int ApplyCount { get; set; }
            public static int HideCount { get; set; }
            public static int HoverFadeCount { get; private set; }
            public static bool LastHideInternalFadePassed { get; private set; }
            public static string? LastVerifySeenSignatureId { get; set; }

            public static void Reset()
            {
                _nodes = new ConditionalWeakTable<NCard, FakeSignatureImgNode>();
                _originVanillaVisible = new ConditionalWeakTable<NCard, BoxState>();
                CreateCount = 0;
                ShowCount = 0;
                ApplyCount = 0;
                HideCount = 0;
                HoverFadeCount = 0;
                LastHideInternalFadePassed = false;
                LastVerifySeenSignatureId = null;
            }

            public static bool IsOriginVanillaVisible(NCard nCard) =>
                !_originVanillaVisible.TryGetValue(nCard, out var state) || state.Value;

            private static void SetOriginVanillaVisible(NCard nCard, bool visible) =>
                _originVanillaVisible.GetValue(nCard, static _ => new BoxState { Value = true }).Value = visible;

            public static FakeSignatureImgNode? SignatureImg(NCard nCard) =>
                _nodes.TryGetValue(nCard, out var node) ? node : null;

            public static bool AfterReload(NCard nCard)
            {
                if (!ReadyCards.Contains(nCard) || nCard.Model == null || !FakeSignatureManager.HasSignature(nCard.Model))
                {
                    return false;
                }

                if (!_nodes.TryGetValue(nCard, out _))
                {
                    _nodes.Add(nCard, new FakeSignatureImgNode());
                    CreateCount++;
                }

                if (FakeSignatureManager.IsEnableSignature(nCard.Model))
                {
                    ShowSignature(nCard);
                }

                return true;
            }

            public static void ApplySignature(NCard nCard)
            {
                ApplyCount++;
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                var info = nCard.Model == null ? null : FakeSignatureManager.GetCurrentSignature(nCard.Model);
                if (info?.ThrowOnApply != null)
                {
                    throw info.ThrowOnApply;
                }

                img.RenderedId = info?.Id;
            }

            public static void ShowSignature(NCard nCard)
            {
                ShowCount++;
                // Mirrors real SignatureLib NCardHelper.ShowSignature (IL_0014..0047): hides vanilla
                // layers BEFORE calling ApplySignature (IL_004F) and BEFORE setting SignatureImg.Visible.
                SetOriginVanillaVisible(nCard, false);
                ApplySignature(nCard);
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                img.Visible = true;
            }

            public static void HideSignature(NCard nCard)
            {
                HideCount++;
                SetOriginVanillaVisible(nCard, true);
                FadeDescription(nCard, 1f, null, true);
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                img.Visible = false;
                img.RenderedId = null;
            }

            private sealed class BoxState
            {
                public bool Value;
            }

            public static void FadeDescription(NCard nCard, float targetAlpha, float? duration, bool ignoreVerify)
            {
                if (ignoreVerify)
                {
                    LastHideInternalFadePassed = true;
                }
                else
                {
                    HoverFadeCount++;
                }
            }
        }

        public static class FakeNCardHolderPatch
        {
            public static bool ThrowOnceInVerify { get; set; }

            public static bool Verify(NCardHolder holder, out bool result)
            {
                result = false;
                if (ThrowOnceInVerify)
                {
                    ThrowOnceInVerify = false;
                    throw new InvalidOperationException("Simulated verify exception");
                }

                var card = AccessTools.Property(typeof(NCardHolder), "CardNode")?.GetValue(holder) as NCard ??
                           AccessTools.Field(typeof(NCardHolder), "_cardNode")?.GetValue(holder) as NCard;
                if (card?.Model == null || !FakeSignatureManager.IsEnableSignature(card.Model))
                {
                    return false;
                }

                var current = FakeSignatureManager.GetCurrentSignature(card.Model);
                FakeNCardHelper.LastVerifySeenSignatureId = current?.Id;
                result = current?.AutoHideDescriptionWhenUnhover(holder) ?? false;
                return true;
            }
        }
    }

    private static class FakeAuthorSignatureHooks
    {
        private static readonly ConditionalWeakTable<NCard, BoxBool> GlassOverlays = new();
        public static string? LastSeenSignatureId { get; private set; }

        public static void Reset() => ResetCounters();

        public static void ResetCounters() => LastSeenSignatureId = null;

        public static bool HasGlassOverlay(NCard card) =>
            GlassOverlays.TryGetValue(card, out var flag) && flag.Value;

        public static void Install(Harmony harmony)
        {
            harmony.Patch(
                AccessTools.Method(typeof(FakeSignatureLib.FakeNCardHelper), nameof(FakeSignatureLib.FakeNCardHelper.ShowSignature)),
                prefix: new HarmonyMethod(typeof(FakeAuthorSignatureHooks), nameof(BeforeShow)),
                postfix: new HarmonyMethod(typeof(FakeAuthorSignatureHooks), nameof(AfterShow)));
            harmony.Patch(
                AccessTools.Method(typeof(FakeSignatureLib.FakeNCardHelper), nameof(FakeSignatureLib.FakeNCardHelper.HideSignature)),
                prefix: new HarmonyMethod(typeof(FakeAuthorSignatureHooks), nameof(BeforeHide)));
        }

        private static void BeforeShow(NCard __0)
        {
            GlassOverlays.GetValue(__0, static _ => new BoxBool()).Value = true;
        }

        private static void AfterShow(NCard __0)
        {
            // Deliberately simulate an aggressive author postfix that records GetCurrentSignature and
            // attaches a glass overlay even when ShowSignature's Prefix returned false!
            LastSeenSignatureId = __0.Model == null
                ? null
                : FakeSignatureLib.FakeSignatureManager.GetCurrentSignature(__0.Model)?.Id;
            GlassOverlays.GetValue(__0, static _ => new BoxBool()).Value = true;
        }

        private static void BeforeHide(NCard __0)
        {
            if (GlassOverlays.TryGetValue(__0, out var flag))
            {
                flag.Value = false;
            }
        }

        private sealed class BoxBool
        {
            public bool Value;
        }
    }
}
