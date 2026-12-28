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

public static partial class SignatureCardCompatTests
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
            TestPairedCardSignature();
            TestNodeIsolationInspectPreviewAndZeroLibWrites();
            TestUnreadyCreationAndPostfixRaceOrdering();
            TestSingleCardDrawFailureLibraryFirstOrder();
            TestSingleCardDrawFailureSkinChangerFirstOrder();
            TestDefaultUncheckedReorderAndPresetRoundTrip();
            TestNoSignatureLibNormalCardRegression();
            TestBuildCardOverlaySkipsVirtualOptions();
            TestTryReplaceCardPortraitTextureByPathAndModelEntry();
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
        var idB = (string)encode.Invoke(null, ["PackB"])!;
        Require(!string.Equals(idUpper, idLower, StringComparison.OrdinalIgnoreCase),
            "UTF-8 十六进制编码必须防止仅大小写不同的外部异画 ID 被冲突合并。");
        object?[] decodeArgs = [idUpper, null];
        Require((bool)decode.Invoke(null, decodeArgs)! && (string)decodeArgs[1]! == "PackA",
            "外部异画选项 ID 必须无损解码回原始字符串。");

        var pkgA = SignatureCardPresentation.EncodePackageOptionId("host_a");
        var pkgB = SignatureCardPresentation.EncodePackageOptionId("host_b");
        var pkgUnknown = SignatureCardPresentation.ExternalUnattributedPackageOptionId;
        Require(pkgUnknown == "extsigpack:unknown" &&
                SignatureCardPresentation.IsExternalSignaturePackageOptionId(pkgA) &&
                SignatureCardPresentation.IsExternalSignaturePackageOptionId(pkgUnknown) &&
                !SignatureCardPresentation.IsConcreteExternalSignatureOptionId(pkgA) &&
                SignatureCardPresentation.IsConcreteExternalSignatureOptionId(idUpper),
            "包选项 ID 与具体单图 ID 的区分及未知包保留键必须正确。");

        var eval = AccessTools.Method(PresentationType, "EvaluateArbitration")!;
        var inputType = Mod.GetType("STS2SkinChanger.Core.CardPriorityCategoryInput", true)!;

        Func<string, string?> defaultFallback = pkgId =>
            pkgId.Equals(pkgA, StringComparison.OrdinalIgnoreCase) ? "PackA"
            : pkgId.Equals(pkgB, StringComparison.OrdinalIgnoreCase) ? "PackB"
            : null;
        Func<string, string?> defaultPkgForRaw = rawId =>
            rawId == "PackA" ? pkgA
            : rawId == "PackB" ? pkgB
            : pkgUnknown;

        object Decision(
            string individual,
            Func<string, bool> individualCovers,
            Func<string, bool> priorityCovers,
            bool libEnabled,
            bool libHasCurrent,
            string? currentRawId,
            string? currentPackageId,
            params (string Group, (string Id, bool Enabled, bool Legacy)[] Entries, bool ExplicitAllOriginal)[] categories)
        {
            var list = Array.CreateInstance(inputType, categories.Length);
            for (var i = 0; i < categories.Length; i++)
            {
                var cat = categories[i];
                var entryList = new List<CardSkinPriorityEntry>(
                    cat.Entries.Select(t => new CardSkinPriorityEntry(t.Id, t.Enabled, t.Legacy)));
                var input = Activator.CreateInstance(inputType, [cat.Group, entryList, cat.ExplicitAllOriginal])!;
                list.SetValue(input, i);
            }

            return eval.Invoke(null,
            [
                individual,
                individualCovers,
                priorityCovers,
                defaultFallback,
                defaultPkgForRaw,
                list,
                libEnabled,
                libHasCurrent,
                currentRawId,
                currentPackageId
            ])!;
        }

        string ModeName(object decision) => AccessTools.Property(decision.GetType(), "Mode")!.GetValue(decision)!.ToString()!;
        bool Suppress(object decision) => (bool)AccessTools.Property(decision.GetType(), "SuppressExternal")!.GetValue(decision)!;
        bool RenderExt(object decision) => (bool)AccessTools.Property(decision.GetType(), "ShouldRenderExternal")!.GetValue(decision)!;
        string EffectiveId(object decision) => (string)AccessTools.Property(decision.GetType(), "EffectiveOptionId")!.GetValue(decision)!;
        string? SelectedRawId(object decision) => (string?)AccessTools.Property(decision.GetType(), "SelectedExternalRawId")!.GetValue(decision);
        string? SourcePkgId(object decision) => (string?)AccessTools.Property(decision.GetType(), "SourcePackageId")!.GetValue(decision);

        // Row 1: Single-card explicit "__base__" wins over enabled SignatureLib.
        var d = Decision("__base__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackA", pkgA,
            ("defect", [("normal:1", true, false)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d) && !RenderExt(d),
            "单卡游戏原版必须压住启用中的异画库。");

        // Row 2: Explicit all-original category stops priority lookup and suppresses external default.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackA", pkgA,
            ("defect", [("normal:1", false, false), (pkgA, false, false)], true),
            ("ancients", [("normal:anc", true, false)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d),
            "显式全关分类必须立即停止于原版，不能掉回下一分类或外部默认。");

        // Row 3: Priority hits normal card pack ahead of external pack -> suppresses SignatureLib even when enabled.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackA", pkgA,
            ("silent", [("normal:s1", true, false), (pkgA, true, false)], false));
        Require(ModeName(d) == "NormalCardPack" && EffectiveId(d) == "normal:s1" && Suppress(d),
            "命中普通卡面包时必须压制排在其后的异画包。");

        // Row 4 (Priority wins for enabled signature packs): A(on), B(on), P(on) with Current=B -> A wins over B!
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgA, true, false), (pkgB, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && SourcePkgId(d) == pkgA && RenderExt(d) && !Suppress(d),
            "A、B 均启用且 A 排在 B 前、Current=B 时必须按优先级顺序由 A 接管。");

        // When B is moved ahead of A (B(on), A(on), P(on)) with Current=B -> FollowExternal (displays B).
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgB, true, false), (pkgA, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "FollowExternal" && EffectiveId(d) == idB && SelectedRawId(d) == null && SourcePkgId(d) == pkgB && RenderExt(d),
            "B 排在 A 前且均启用、Current=B 时必须跟随并保留玩家选中的 B。");

        // Row 5 (Priority order A/P/B, Current=B): A still wins before P -> SelectedExternalSignature = PackA.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgA, true, false), ("normal:s1", true, false), (pkgB, true, false)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && SourcePkgId(d) == pkgA && RenderExt(d) && !Suppress(d),
            "优先级顺序：A、P、B 依次开启且 Current=B 时，必须由排在 P 前的 A 接管。");

        // Row 6 (Close B): A(on), B(off), P(on), Current=B -> A takes over!
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgA, true, false), (pkgB, false, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && SourcePkgId(d) == pkgA && RenderExt(d),
            "优先级顺序：关 B 留 A 时，原 Current=B 的牌必须由前面的 A 接管，不回落普通包。");

        // Row 7: libEnabled == false skips signature packs and drops to normal pack P;
        // libEnabled == true with externalHasCurrent == false still lets enabled ahead signature pack A win.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: false, libHasCurrent: true, "PackA", pkgA,
            ("silent", [(pkgA, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "NormalCardPack" && EffectiveId(d) == "normal:s1" && Suppress(d),
            "异画库总开关关闭时，启用中的异画包不得拦截普通包，应落到普通包。");

        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: false, null, null,
            ("silent", [(pkgA, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && SelectedRawId(d) == "PackA" && SourcePkgId(d) == pkgA && RenderExt(d),
            "异画库总开关开启且该牌无 Current 时，排在前方的已启用异画包 A 仍应按顺序优先接管。");

        // Row 8 (1b New pack explicit disable vs LegacyFollowWhenUnmatched cross-group veto):
        // New user explicitly unchecks sole signature pack -> suppressed ExplicitVanilla.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackA", pkgA,
            ("silent", [(pkgA, false, false)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d),
            "新用户显式关掉覆盖本卡的唯一异画包且无普通包时，必须压住异画库，不能从末尾漏回跟随。");

        // Legacy migrated disabled pack (no normal cover) -> allowed to follow unless another group explicitly disables it.
        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgB, false, true)], false),
            ("ancients", [(pkgB, false, true)], false));
        Require(ModeName(d) == "FollowExternal" && EffectiveId(d) == idB,
            "角色组与先古组均属旧版迁移禁用且无普通包时，兼容位应继续允许末尾跟随异画库。");

        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgB, false, true)], false),
            ("ancients", [(pkgB, false, false)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d),
            "角色组为旧版迁移禁用而先古组明确手动禁用时，必须一票否决末尾兼容跟随并显原版。");

        d = Decision("__inherit__", _ => true, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("ancients", [(pkgB, false, false)], false),
            ("silent", [(pkgB, false, true)], false));
        Require(ModeName(d) == "ExplicitVanilla" && Suppress(d),
            "逆序下只要任一组明确禁用，也必须否决末尾兼容跟随。");

        // Row 9 (1b Step 4): Single-card concrete extsig: retains selection + NeedsExternalEnableHint when lib off.
        d = Decision(idUpper, id => id == idUpper, _ => true, libEnabled: false, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgB, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "SelectedExternalSignature" && EffectiveId(d) == idUpper && Suppress(d) &&
                (bool)AccessTools.Property(d.GetType(), "IsSelectedExternalDisabled")!.GetValue(d)!,
            "单卡具体指定 extsig: 在异画库关闭时应保留选择、显示原版并标出 IsSelectedExternalDisabled 提示条件。");

        d = Decision(idUpper, id => id == idLower, _ => true, libEnabled: true, libHasCurrent: true, "PackB", pkgB,
            ("silent", [(pkgB, true, false), ("normal:s1", true, false)], false));
        Require(ModeName(d) == "FollowExternal" && EffectiveId(d) == idB,
            "单卡保存的旧异画不再覆盖此卡时，应顺延回分类优先级。");

        // Unified SkinService pipeline & config migration test
        using var scope = new ServiceFixtureScope();
        var silentCard = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
        var defectStrike = MakeCard(new StrikeDefect(), new DefectCardPool(), "STRIKE_DEFECT");
        var defectAncient = MakeCard(new BiasedCognition(), new DefectCardPool(), "BIASED_COGNITION");
        var cards = new[] { silentCard, defectStrike, defectAncient };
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

        var silentPkgOptionId = SignatureCardPresentation.EncodePackageOptionId("sig_silent");
        var defectPkgOptionId = SignatureCardPresentation.EncodePackageOptionId("sig_defect");
        var silentSigA = new ExternalSignatureCatalogEntry(
            idUpper,
            "PackA",
            "DaLei Silent",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [silentCard.Id.ToString()] = "DaLei Silent" },
            silentPkgOptionId,
            "Silent Sig Pack");
        var defectSig = new ExternalSignatureCatalogEntry(
            SignatureCardPresentation.EncodeOptionId("defect_sig"),
            "defect_sig",
            "Defect Sig",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defectStrike.Id.ToString()] = "Defect Sig" },
            defectPkgOptionId,
            "Defect Sig Pack");
        catalog.ReplaceExternalCardSignatureOptions([silentSigA, defectSig]);
        scope.ResetCardLookupCache();

        // Fresh category without ExplicitAllOriginal -> new signature pack prepended & enabled by default!
        var silentEntries = SkinService.GetCardPriorityOptions("silent");
        Require(silentEntries.Count == 1 && silentEntries[0].OptionId == silentPkgOptionId && silentEntries[0].Enabled,
            "首次出现异画包的分类必须整批置顶并默认启用。");
        Require(!SkinService.IsCategoryExplicitAllOriginal("silent"),
            "默认启用新异画包不得写入显式全原版意图。");

        // Bind fake manager to verify unified arbitration across ResolveCardVisualDecision / ResolveCardSelection / GetCardSkinSources.
        FakeSignatureLib.Reset();
        FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(silentCard.Id,
            new FakeSignatureLib.FakeSignatureInfo { Id = "PackA", Name = () => "DaLei Silent", Img = "res://sig_silent/n.png" });
        FakeSignatureLib.FakeSignatureManager.SignatureEnable[silentCard.Id] = true;
        FakeSignatureLib.FakeSignatureManager.CurrentSignature[silentCard.Id] =
            FakeSignatureLib.FakeSignatureManager.SignatureInfos[silentCard.Id][0];
        SignatureCardPresentation.ModHostsResolverForTests = () =>
        [
            new ExternalModHostInfo("sig_silent", "Silent Sig Pack", []),
            new ExternalModHostInfo("sig_defect", "Defect Sig Pack", [])
        ];
        Require(SignatureCardPresentation.TryBindAssembly(
            typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
            [
                typeof(FakeSignatureLib.FakeSignatureManager),
                typeof(FakeSignatureLib.FakeNCardHelper),
                typeof(FakeSignatureLib.FakeNCardHolderPatch),
                typeof(FakeSignatureLib.FakeSignatureImgNode)
            ]), "统一仲裁测试绑定失败。");

        Require(SignatureCardPresentation.GetPriorityPreviewPath(silentCard, idUpper) == "res://sig_silent/n.png",
            "单卡缩略图应读取实际异画的图片路径。");
        var unifiedDecision = SkinService.ResolveCardVisualDecision(silentCard);
        var resolvedSel = SkinService.GetEffectiveCardSelection(silentCard);
        var badgeSources = SkinService.GetCardSkinSources(silentCard);
        Require(unifiedDecision.Mode == CardSignatureMode.FollowExternal &&
                unifiedDecision.EffectiveOptionId == idUpper &&
                unifiedDecision.SourcePackageId == silentPkgOptionId &&
                resolvedSel == idUpper &&
                badgeSources.Count == 1 &&
                badgeSources[0].OptionId == silentPkgOptionId,
            "桥接决策、GetEffectiveCardSelection 与图鉴色标 GetCardSkinSources 必须同源指向当前命中包。");

        // Disabling last option -> ExplicitVanilla; re-enabling clears intent.
        SkinService.SetCardPriorityEnabled("silent", silentPkgOptionId, false);
        Require(SkinService.IsCategoryExplicitAllOriginal("silent"),
            "手动关闭唯一启用项后必须记录显式全原版意图。");
        SkinService.SetCardPriorityEnabled("silent", silentPkgOptionId, true);
        Require(!SkinService.IsCategoryExplicitAllOriginal("silent"),
            "重新开启后必须解除显式全原版意图。");

        // ExplicitAllOriginal category stops BiasedCognition on defect from dropping into ancients.
        SkinService.SetCardPriorityEnabled("defect", "normal:defect", true);
        SkinService.SetCardPriorityEnabled("defect", "normal:defect", false);
        SkinService.SetCardPriorityEnabled("defect", defectPkgOptionId, false);
        var biasedStop = SkinService.ResolveCardVisualDecision(defectAncient);
        Require(biasedStop.Mode == CardSignatureMode.ExplicitVanilla && biasedStop.SuppressExternal,
            "显式全关的角色分类必须拦截其专属先古牌回退到先古分类或外部默认。");

        // Bundle transaction clone deep-copies CardExplicitAllOriginalGroups cleanly.
        var cfgObj = scope.GetConfig();
        var cloned = AccessTools.Method(ConfigType, "CloneForBundleTransaction")!.Invoke(cfgObj, null)!;
        var origList = (List<string>)AccessTools.Property(ConfigType, "CardExplicitAllOriginalGroups")!.GetValue(cfgObj)!;
        var clonedList = (List<string>)AccessTools.Property(ConfigType, "CardExplicitAllOriginalGroups")!.GetValue(cloned)!;
        Require(clonedList.Contains("defect", StringComparer.OrdinalIgnoreCase) &&
                !clonedList.Contains("silent", StringComparer.OrdinalIgnoreCase),
            "配置事务克隆必须保留当前的 CardExplicitAllOriginalGroups 快照。");
        clonedList.Add("ironclad");
        Require(!origList.Contains("ironclad", StringComparer.OrdinalIgnoreCase),
            "配置事务克隆必须深拷贝 CardExplicitAllOriginalGroups。");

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
            var alphaAsm = BuildHostAssembly("HostAlpha");
            var betaIntegAsm = BuildHostAssembly("host_beta.SignatureIntegration");
            var lateStackAsm = BuildHostAssembly("HostLateStack");
            var gammaNoAsm = BuildHostAssembly("HostGammaUnused");
            SignatureCardPresentation.ModHostsResolverForTests = () =>
            [
                new ExternalModHostInfo("host_alpha", "Alpha Signatures", [alphaAsm]),
                new ExternalModHostInfo("host_beta", "Beta Signatures", [BuildHostAssembly("host_beta")]),
                new ExternalModHostInfo("host_gamma", "Gamma Signatures", [gammaNoAsm]),
                new ExternalModHostInfo("host_late", "Late Signatures", [lateStackAsm])
            ];

            var pkgAlpha = SignatureCardPresentation.EncodePackageOptionId("host_alpha");
            var pkgBeta = SignatureCardPresentation.EncodePackageOptionId("host_beta");
            var pkgGamma = SignatureCardPresentation.EncodePackageOptionId("host_gamma");
            var pkgLate = SignatureCardPresentation.EncodePackageOptionId("host_late");
            var pkgUnknown = SignatureCardPresentation.ExternalUnattributedPackageOptionId;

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

            var initialGen = SkinService.CardCatalogGeneration;
            Require(!SkinService.RefreshExternalCardSignatures(cards),
                "初始空注册快照不应空转增加目录代次。");
            Require(SkinService.CardCatalogGeneration == initialGen,
                "无变更刷新不得增加 CardCatalogGeneration。");

            // Subclass from alphaAsm + delegate from betaIntegAsm + Img from host_gamma + unattributed fallback.
            var alphaDelegate = BuildStringDelegate(alphaAsm, "Alpha Name");
            var betaDescDelegate = BuildStringDelegate(betaIntegAsm, "Beta Desc");
            SignatureCardPresentation.ExternalRegistryChangedHandler = () => dirtyCalls++;

            // Register 112 concrete raw IDs under host_alpha on cardSameA -> must collapse into ONE pack entry!
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameA.Id,
                BuildSubclassSignatureInfo(alphaAsm, "SharedId", alphaDelegate));
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameA.Id,
                BuildSubclassSignatureInfo(alphaAsm, "SharedId", alphaDelegate)); // Duplicate Add coalesced.
            for (var i = 1; i < 112; i++)
            {
                FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                    cardSameA.Id,
                    new FakeSignatureLib.FakeSignatureInfo
                    {
                        Id = $"AlphaRaw_{i:D3}",
                        Name = alphaDelegate
                    });
            }

            // Two arts on ancientCard from host_alpha ("Alpha Two" added before "Alpha One" -> sorted deterministically by DisplayName).
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "Alpha_z", Name = BuildStringDelegate(alphaAsm, "Alpha Two") });
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "Alpha_a", Name = BuildStringDelegate(alphaAsm, "Alpha One") });

            // Same RawId "SharedId" on cardSameB owned by host_beta via .SignatureIntegration assembly!
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameB.Id,
                new FakeSignatureLib.FakeSignatureInfo
                {
                    Id = "SharedId",
                    Name = () => "Beta Shared",
                    Description = betaDescDelegate
                });

            // Host_gamma via Img res://host_gamma/... + unattributed cardSameB second art.
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameB.Id,
                new FakeSignatureLib.FakeSignatureInfo
                {
                    Id = "GammaRaw",
                    Name = () => "Gamma Art",
                    Img = "res://host_gamma/cards/strike_b.png"
                });
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardSameB.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "UnknownRaw", Name = () => "Unknown Art" });

            // Late AddSignatureByCardId stack-frame fallback capture from HostLateStack dynamic method!
            InvokeLateAddFromAssembly(lateStackAsm, ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "LateRaw", Name = () => "Late Art" });

            SignatureCardPresentation.FlushDirtyNotificationsIfNeeded();
            SignatureCardPresentation.FlushDirtyNotificationsIfNeeded();
            Require(dirtyCalls == 1, "连续重复 Add 应只触发一次合并通知。");

            Require(SkinService.RefreshExternalCardSignatures(cards),
                "异画从空变有后必须允许刷新并提升目录代次。");
            var genAfterAdd = SkinService.CardCatalogGeneration;
            Require(genAfterAdd == initialGen + 1, "真实新增异画条目后必须递增 CardCatalogGeneration。");
            Require(!SkinService.RefreshExternalCardSignatures(cards) && SkinService.CardCatalogGeneration == genAfterAdd,
                "内容未变的重复同步不得变更目录代次。");

            // 112 IDs in host_alpha collapse into 1 defect priority pack; host_beta, host_gamma, late, unknown are separate.
            var defectPacks = SkinService.GetCardPriorityOptions("defect");
            var ancientPacks = SkinService.GetCardPriorityOptions("ancients");
            var defectIds = string.Join(",", defectPacks.Select(p => $"{p.OptionId}({p.Name})"));
            Require(defectPacks.Count(p => p.OptionId == pkgAlpha) == 1 &&
                    defectPacks.Any(p => p.OptionId == pkgBeta) &&
                    defectPacks.Any(p => p.OptionId == pkgGamma) &&
                    defectPacks.Any(p => p.OptionId == pkgLate) &&
                    defectPacks.Any(p => p.OptionId == pkgUnknown) &&
                    defectPacks.All(p => SignatureCardPresentation.IsExternalSignaturePackageOptionId(p.OptionId)),
                $"同宿主 112 个 RawId 必须收拢为 1 个包条目；.SignatureIntegration、res://Img、调用栈捕获与未归属兜底均须正确归包。actual=[{defectIds}], expected=[alpha={pkgAlpha}, beta={pkgBeta}, gamma={pkgGamma}, late={pkgLate}, unknown={pkgUnknown}]");
            Require(defectPacks[^1].OptionId == pkgUnknown,
                "未归属兜底条目必须排在置顶新包末尾。");
            Require(ancientPacks.Any(p => p.OptionId == pkgAlpha) && ancientPacks.Any(p => p.OptionId == pkgLate),
                "角色专属先古异画牌必须同时进入角色分类与 ancients 分类。");

            // Verify cardSameA (SharedId -> pkgAlpha) vs cardSameB (SharedId -> pkgBeta) have zero cross-contamination!
            var lookupA = InvokeStatic(ServiceType, "GetCardLookup", cardSameA)!;
            var lookupB = InvokeStatic(ServiceType, "GetCardLookup", cardSameB)!;
            var pkgMapProp = AccessTools.Property(lookupA.GetType(), "PackageIdByRawId")!;
            var pkgMapA = (IReadOnlyDictionary<string, string>)pkgMapProp.GetValue(lookupA)!;
            var pkgMapB = (IReadOnlyDictionary<string, string>)pkgMapProp.GetValue(lookupB)!;
            Require(pkgMapA["SharedId"] == pkgAlpha && pkgMapB["SharedId"] == pkgBeta,
                "不同卡牌复用相同 RawId 时必须按 (ModelId, RawId) 隔离归属，不能串包。");

            // Same card with 2 arts in host_alpha -> counted ONCE in GetCardCoverage!
            var ancientAlphaState = SkinService.GetCardPriorityOptions("ancients").First(o => o.OptionId == pkgAlpha);
            Require(ancientAlphaState.Coverage == 1,
                "同一个包在同一张牌有 2 张图时，分类统计只能按 ModelId 去重计数为 1。");
            var concreteProp = AccessTools.Property(lookupA.GetType(), "ConcreteExternalByPackage")!;
            var concreteA = (IReadOnlyDictionary<string, IReadOnlyList<CardSkinOption>>)concreteProp.GetValue(lookupA)!;
            Require(concreteA[pkgAlpha].Count > 0 && !string.IsNullOrEmpty(concreteA[pkgAlpha][0].ExternalSignatureRawId),
                "同包多图应能解析稳定兜底 RawId。");
            var ancientLookup = InvokeStatic(ServiceType, "GetCardLookup", ancientCard)!;
            var concreteAncient = (IReadOnlyDictionary<string, IReadOnlyList<CardSkinOption>>)concreteProp.GetValue(ancientLookup)!;
            Require(concreteAncient[pkgAlpha].Count == 2 && concreteAncient[pkgAlpha][0].ExternalSignatureRawId == "Alpha_a",
                "同一包内有多张异画时，接管兜底必须按 (DisplayName, RawId) 稳定取第一张（Alpha One -> Alpha_a）。");

            // Single-card display expands 2 arts from same pack & projects !Enabled dimming state when pack is disabled!
            var optsAncient = SkinService.GetCardOptionsForDisplay(ancientCard);
            Require(optsAncient.Options.Count == 3 &&
                    optsAncient.Options.Any(o => o.ExternalSignatureRawId == "Alpha_a") &&
                    optsAncient.Options.Any(o => o.ExternalSignatureRawId == "Alpha_z"),
                "单卡可选列表必须保留包内每一张具体异画供单独指定。");
            SkinService.SetCardPriorityEnabled("ancients", pkgAlpha, false);
            SkinService.SetCardPriorityEnabled("defect", pkgAlpha, false);
            var dimmedDisplay = SkinService.GetCardOptionsForDisplay(ancientCard);
            var alphaDimmedIdx = dimmedDisplay.Options
                .Select((o, i) => (o, i))
                .First(x => x.o.ExternalSignatureRawId == "Alpha_a").i;
            Require(!dimmedDisplay.States[alphaDimmedIdx].Enabled,
                "关闭宿主异画包后，单卡下拉中属于该包的所有具体异画均须投影置灰（Enabled=false）状态。");

            // Check GetCardSkinSources deduplicates & keeps exact pack names and color indices.
            var ancientSources = SkinService.GetCardSkinSources(ancientCard, "ancients");
            Require(ancientSources.Count(s => s.OptionId == pkgAlpha) == 1,
                "同一张卡在同一个包内有多张异画时，图鉴来源色标只能计数一次。");

            // Adding another art to existing host_alpha bumps CardCatalogGeneration so new single-card choices refresh.
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "Alpha_m", Name = BuildStringDelegate(alphaAsm, "Alpha Mid") });
            Require(SkinService.RefreshExternalCardSignatures(cards) &&
                    SkinService.CardCatalogGeneration == genAfterAdd + 1,
                "同包新增异画图即使包列表未变，也必须递增目录代次。");

            // Save per-card concrete extsig selection -> uninstall -> reinstall restores selection cleanly.
            var alphaOneOptId = SignatureCardPresentation.EncodeOptionId("Alpha_a");
            SkinService.ApplyCardSelection(ancientCard, alphaOneOptId);
            Require(SkinService.GetCardOverrideSelection(ancientCard) == alphaOneOptId,
                "保存外部异画单卡具体选择应生效。");

            FakeSignatureLib.Reset();
            Require(SkinService.RefreshExternalCardSignatures(cards), "卸载后目录应同步刷新为空。");
            Require(SkinService.GetCardOverrideSelection(ancientCard) == SkinService.InheritCardSelectionId,
                "外部异画卸载后显示应暂时回退跟随分类，不得报错。");

            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                ancientCard.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "Alpha_a", Name = BuildStringDelegate(alphaAsm, "Alpha One") });
            Require(SkinService.RefreshExternalCardSignatures(cards), "重装后目录应恢复外部异画。");
            Require(SkinService.GetCardOverrideSelection(ancientCard) == alphaOneOptId,
                "重装同 ID 外部异画后必须自动恢复先前保存的单卡具体选择，未丢失配置。");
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

            // 1. Move normal:silent ahead of prepended external pack -> suppresses external; even when FakeAuthorSignatureHooks.AfterShow
            // forcibly adds a glass layer despite Prefix returning false, our late HideSignature postfix MUST unwind it!
            SkinService.SetCardPriorityEnabled("silent", "normal:silent", true);
            SkinService.MoveCardPriority("silent", "normal:silent", -1);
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
        var cardUncovered = MakeCard(new StrikeSilent(), new SilentCardPool(), "STRIKE_SILENT");
        var cardDefect = MakeCard(new StrikeDefect(), new DefectCardPool(), "STRIKE_DEFECT");
        CardModel[] cards = [card1, cardUncovered, cardDefect];
        scope.SetCards(cards);

        var normalSilent = new CardSkinOption(
            "silent_normal",
            "Silent Normal",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Neutralize"] = "res://n/neutralize.png" },
            new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
        var catalog = scope.CreateEmptyCatalog(cards);
        AddConfiguredGroup(catalog, "silent", normalSilent);
        catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
        scope.SetCatalog(catalog);

        var asmDaLei = BuildHostAssembly("HostDaLeiSilent");
        var asm25D = BuildHostAssembly("Host25DSilent");
        var asmDefect = BuildHostAssembly("HostDefectSig");
        var pkgDaLei = SignatureCardPresentation.EncodePackageOptionId("sig_dalei");
        var pkg25D = SignatureCardPresentation.EncodePackageOptionId("sig_25d");
        var pkgDefect = SignatureCardPresentation.EncodePackageOptionId("sig_defect");

        try
        {
            SignatureCardPresentation.ModHostsResolverForTests = () =>
            [
                new ExternalModHostInfo("sig_dalei", "DaLei Silent", [asmDaLei]),
                new ExternalModHostInfo("sig_25d", "2.5D Silent", [asm25D]),
                new ExternalModHostInfo("sig_defect", "Defect Sig", [asmDefect])
            ];

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "绑定失败。");

            // 1. Fresh install + absent normal pack at slot #0:
            // New signature packs prepend at index 0 Enabled=true ABOVE an absent normal pack at slot #0!
            scope.SetConfig("""
                {
                  "CardPriorityDefaultsVersion": 1,
                  "CardAllOriginalIntentVersion": 1,
                  "CardSkinPriorities": {
                    "silent": [
                      { "OptionId": "absent_normal", "Enabled": true },
                      { "OptionId": "silent_normal", "Enabled": true }
                    ]
                  }
                }
                """);
            var infoA = new FakeSignatureLib.FakeSignatureInfo { Id = "DaLeiSig", Name = BuildStringDelegate(asmDaLei, "DaLei") };
            var infoB = new FakeSignatureLib.FakeSignatureInfo { Id = "25DSig", Name = BuildStringDelegate(asm25D, "2.5D") };
            var infoDefect = new FakeSignatureLib.FakeSignatureInfo { Id = "DefSig", Name = BuildStringDelegate(asmDefect, "DefectSig") };
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(card1.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(card1.Id, infoB);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardUncovered.Id, infoA);
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(cardDefect.Id, infoDefect);
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[card1.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[card1.Id] = infoA;
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[cardUncovered.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[cardUncovered.Id] = infoA;

            SkinService.RefreshExternalCardSignatures(cards);
            _ = SkinService.GetCardPriorityOptions("silent");
            var cfg = (SkinConfig)scope.GetConfig();
            var storedSilentIds = cfg.CardSkinPriorities["silent"].Select(e => e.OptionId).ToArray();
            var firstAbsentIdx = Array.IndexOf(storedSilentIds, "absent_normal");
            var firstPkgIdx = Array.FindIndex(storedSilentIds, SignatureCardPresentation.IsExternalSignaturePackageOptionId);
            Require(firstPkgIdx == 0 && firstAbsentIdx > firstPkgIdx &&
                    cfg.CardSkinPriorities["silent"].Where(e => SignatureCardPresentation.IsExternalSignaturePackageOptionId(e.OptionId)).All(e => e.Enabled),
                "首次出现的异画包必须整批置顶并默认启用，且不得排在首槽缺席普通包之后。");

            // With SignatureLib active the same order must reach package arbitration and the dropdown.
            Require(SkinService.MoveIndividualCardPriority(card1, "silent_normal", -10) &&
                    SkinService.GetEffectiveCardSelection(card1) == "silent_normal" &&
                    SkinService.GetCardSkinSources(card1).First().OptionId == "silent_normal",
                "普通包升到单卡首位后，异画库仲裁与图鉴来源必须同时服从排序。");
            Require(SkinService.MoveIndividualCardPriority(card1, pkg25D, -10) &&
                    SkinService.ResolveCardVisualDecision(card1).SourcePackageId == pkg25D &&
                    SkinService.GetPriorityPreviewId(card1, pkg25D) == SignatureCardPresentation.EncodeOptionId("25DSig") &&
                    SkinService.GetCardOptionsForDisplay(card1).Options.First().Id == SignatureCardPresentation.EncodeOptionId("25DSig"),
                "单卡按异画包排序，预览与下拉框必须解析成实际的异画 ID。");
            Require(SkinService.SetCardPriorityEnabled("silent", pkg25D, false) &&
                    SkinService.GetEffectiveCardSelection(card1) == "silent_normal" &&
                    SkinService.SetCardPriorityEnabled("silent", pkg25D, true),
                "全局关闭异画包后应立即顺延到单卡下一项。");
            Require(SkinService.ResetIndividualCardPriority(card1), "重置单卡异画排序失败。");

            // 2. (b) Migration on Cloud pattern (87/8 split) + legacy disabled external-only does NOT trigger ExplicitAllOriginal!
            var legacyDaLeiId = SignatureCardPresentation.EncodeOptionId("DaLeiSig");
            var legacy25DId = SignatureCardPresentation.EncodeOptionId("25DSig");
            var legacyMixedEnabledId = SignatureCardPresentation.EncodeOptionId("25D_Alt");
            var legacyUninstalledId = SignatureCardPresentation.EncodeOptionId("AbsentLegacySig");
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                card1.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "25D_Alt", Name = BuildStringDelegate(asm25D, "2.5D Alt") });

            scope.SetConfig($$"""
                {
                  "CardPriorityDefaultsVersion": 1,
                  "CardSkinPriorities": {
                    "silent": [
                      { "OptionId": "silent_normal", "Enabled": true },
                      { "OptionId": "{{legacyDaLeiId}}", "Enabled": false },
                      { "OptionId": "{{legacy25DId}}", "Enabled": false }
                    ],
                    "defect": [
                      { "OptionId": "{{SignatureCardPresentation.EncodeOptionId("DefSig")}}", "Enabled": false }
                    ]
                  }
                }
                """);
            SkinService.RefreshExternalCardSignatures(cards);

            Require(!SkinService.IsCategoryExplicitAllOriginal("defect"),
                "旧配置若仅含未勾选的外部异画项，绝不能误推断为 ExplicitAllOriginal。");
            var migratedSilent = ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"];
            Require(migratedSilent.Count == 3 &&
                    migratedSilent[0].OptionId == "silent_normal" && migratedSilent[0].Enabled &&
                    migratedSilent[1].OptionId == pkgDaLei && !migratedSilent[1].Enabled && migratedSilent[1].LegacyFollowWhenUnmatched &&
                    migratedSilent[2].OptionId == pkg25D && !migratedSilent[2].Enabled && migratedSilent[2].LegacyFollowWhenUnmatched,
                "(b) 迁移必须原地把旧 extsig: 换成对应包 ID，保持原有位置与开关，且仅为旧版禁用项打上 LegacyFollowWhenUnmatched=true。");

            // Covered card1 -> silent_normal; uncovered cardUncovered -> FollowExternal (Cloud 277 vs 8 split!).
            Require(SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.NormalCardPack &&
                    SkinService.ResolveCardVisualDecision(card1).EffectiveOptionId == "silent_normal" &&
                    SkinService.ResolveCardVisualDecision(cardUncovered).Mode == CardSignatureMode.FollowExternal &&
                    SkinService.ResolveCardVisualDecision(cardUncovered).ExternalCurrentRawId == "DaLeiSig",
                "按 Cloud 87/8 结构迁移后，被普通包覆盖的卡维持普通包，未被覆盖的卡继续跟随异画库。");

            // Re-running migration is idempotent.
            InvokeStatic(typeof(SkinService), "MigrateAllExternalCardPrioritiesLocked");
            Require(((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].SequenceEqual(migratedSilent),
                "重复迁移必须完全幂等。");

            // LegacyFollowWhenUnmatched preserved across MoveCardPriority & Preset save/apply, omitted when false in JSON, cleared on manual toggle.
            Require(SkinService.MoveCardPriority("silent", pkg25D, -1) &&
                    ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].First(e => e.OptionId == pkg25D).LegacyFollowWhenUnmatched,
                "拖动重排不得清除 LegacyFollowWhenUnmatched 兼容位。");
            Require(SkinService.CreateCardSkinPreset("silent", "silent_legacy_preset") &&
                    SkinService.ApplyCardSkinPreset("silent", "silent_legacy_preset"),
                "保存并重新应用带兼容位的预设应成功。");
            Require(((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].First(e => e.OptionId == pkg25D).LegacyFollowWhenUnmatched,
                "预设保存与重应用必须保留 LegacyFollowWhenUnmatched 兼容位。");

            SkinService.SetCardPriorityEnabled("silent", pkg25D, false);
            var afterManualToggle = ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].First(e => e.OptionId == pkg25D);
            Require(!afterManualToggle.LegacyFollowWhenUnmatched,
                "用户主动操作切换后必须清除该项 LegacyFollowWhenUnmatched。");
            var serialized = JsonSerializer.Serialize((SkinConfig)scope.GetConfig());
            Require(!serialized.Contains("\"LegacyFollowWhenUnmatched\":false", StringComparison.Ordinal),
                "LegacyFollowWhenUnmatched 为 false 时序列化 JSON 必须省略。");

            // 3. Many-to-one mixed disabled+enabled fold + absent legacy slot + late rawId non-overwrite + ExplicitAllOriginal late pack!
            scope.SetConfig($$"""
                {
                  "CardPriorityDefaultsVersion": 1,
                  "CardAllOriginalIntentVersion": 1,
                  "CardSkinPriorities": {
                    "silent": [
                      { "OptionId": "{{legacy25DId}}", "Enabled": false },
                      { "OptionId": "silent_normal", "Enabled": true },
                      { "OptionId": "{{legacyMixedEnabledId}}", "Enabled": true },
                      { "OptionId": "{{legacyUninstalledId}}", "Enabled": true }
                    ]
                  },
                  "CardExplicitAllOriginalGroups": ["defect"]
                }
                """);
            AccessTools.Field(ServiceType, "_lastExternalSignatureFingerprint")!.SetValue(null, string.Empty);
            SkinService.RefreshExternalCardSignatures(cards);
            var mixedSilent = ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"];
            var silentNormalPos = mixedSilent.FindIndex(e => e.OptionId == "silent_normal");
            var pkg25DPos = mixedSilent.FindIndex(e => e.OptionId == pkg25D);
            Require(pkg25DPos > silentNormalPos && mixedSilent[pkg25DPos].Enabled && !mixedSilent[pkg25DPos].LegacyFollowWhenUnmatched &&
                    mixedSilent.Any(e => e.OptionId == legacyUninstalledId),
                "多对一混选折叠必须采用首个启用槽位（排在 silent_normal 后），并原样保留尚未重装的旧 ID。");

            // Late second RawId from sig_25d arrives after user moved pkg25D to top -> must NOT overwrite edited position/toggle!
            SkinService.MoveCardPriority("silent", pkg25D, -pkg25DPos);
            SkinService.SetCardPriorityEnabled("silent", pkg25D, false);
            ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].Add(new CardSkinPriorityEntry(legacy25DId, Enabled: true));
            InvokeStatic(ServiceType, "MigrateAllExternalCardPrioritiesLocked");
            var editedEntry = ((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].First(e => e.OptionId == pkg25D);
            Require(!editedEntry.Enabled,
                "已有新包条目并被手调后，迟到的同包旧 ID 绝不能覆盖用户的当前开关与位置。");

            // ExplicitAllOriginal category ("defect") receiving a brand-new signature pack must add it DISABLED.
            var pkgNewDefect = SignatureCardPresentation.EncodePackageOptionId("sig_defect_new");
            var asmNewDefect = BuildHostAssembly("HostNewDefectSig");
            SignatureCardPresentation.ModHostsResolverForTests = () =>
            [
                new ExternalModHostInfo("sig_dalei", "DaLei Silent", [asmDaLei]),
                new ExternalModHostInfo("sig_25d", "2.5D Silent", [asm25D]),
                new ExternalModHostInfo("sig_defect", "Defect Sig", [asmDefect]),
                new ExternalModHostInfo("sig_defect_new", "Defect New Sig", [asmNewDefect])
            ];
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(
                cardDefect.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "DefSigNew", Name = BuildStringDelegate(asmNewDefect, "DefSigNew") });
            SkinService.RefreshExternalCardSignatures(cards);
            var defectNewEntry = SkinService.GetCardPriorityOptions("defect").First(e => e.OptionId == pkgNewDefect);
            Require(!defectNewEntry.Enabled && SkinService.IsCategoryExplicitAllOriginal("defect"),
                "显式全原版分类下新出现的异画包必须默认关闭且不得破坏全原版状态。");

            // Category ApplyCardSelection clears LegacyFollowWhenUnmatched; AllOriginal category remains Vanilla!
            SkinService.ApplyCardSelection("silent", pkgDaLei);
            Require(((SkinConfig)scope.GetConfig()).CardSkinPriorities["silent"].All(e => !e.LegacyFollowWhenUnmatched),
                "分类主动选择后应清除 LegacyFollowWhenUnmatched。");
            SkinService.ApplyCardSelection("silent", SkinCatalog.BaseOptionId);
            Require(SkinService.IsCategoryExplicitAllOriginal("silent") &&
                    SkinService.ResolveCardVisualDecision(card1).Mode == CardSignatureMode.ExplicitVanilla,
                "分类切换回原版后应置 ExplicitAllOriginal 并停止于原版。");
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

        TestIndividualPriorityRoundTrip(scope, strike, zap);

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
        var pkgId = SignatureCardPresentation.EncodePackageOptionId("sig_overlay_host");
        catalog.ReplaceExternalCardSignatureOptions([
            new ExternalSignatureCatalogEntry(
                sigId,
                "SigOverlayTest",
                "Sig Overlay",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [card.Id.ToString()] = "Sig Overlay" },
                pkgId,
                "Sig Overlay Host")
        ]);

        Require(catalog.ResolveStoredCardSelectionId("silent", sigId) == sigId &&
                catalog.ResolveStoredCardSelectionId("silent", pkgId) == pkgId &&
                catalog.ResolveStoredCardSelectionId("silent", SignatureCardPresentation.ExternalUnattributedPackageOptionId) == SignatureCardPresentation.ExternalUnattributedPackageOptionId,
            "ResolveStoredCardSelectionId 必须跳过外部包/单图虚拟选项别名匹配并原样返回其选择键。");

        var selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards:silent"] = pkgId,
            ["cards:item:neutralize"] = sigId
        };
        var priorityStacks = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["silent"] = [pkgId, SignatureCardPresentation.ExternalUnattributedPackageOptionId, sigId]
        };
        var files = catalog.BuildCardOverlay(selections, priorityStacks);
        Require(files.Count == 0,
            "两类虚拟外部异画选项都绝对不能进入 BuildCardOverlay 或 PCK 资源挂载清单。");
    }

    private static int _coldRasterLoadCount;
    private static string? _lastColdRasterPath;
    private static ImageTexture? _mockColdImageTexture;

    private static bool MockIsInstanceValidPrefix(GodotObject __0, ref bool __result)
    {
        if (__0 != null)
        {
            __result = true;
            return false;
        }

        return true;
    }

    private static bool MockLoadRasterImagePrefix(string __1, ref Image __result)
    {
        _coldRasterLoadCount++;
        _lastColdRasterPath = __1;
        var img = (Image)RuntimeHelpers.GetUninitializedObject(typeof(Image));
        GC.SuppressFinalize(img);
        __result = img;
        return false;
    }

    private static bool MockCreateFromImagePrefix(ref ImageTexture __result)
    {
        __result = _mockColdImageTexture!;
        return false;
    }

    private static bool MockGetInstanceIdPrefix(GodotObject __instance, ref ulong __result)
    {
        __result = (ulong)RuntimeHelpers.GetHashCode(__instance);
        return false;
    }

    private static bool MockTextureDimensionPrefix(ref int __result)
    {
        __result = 64;
        return false;
    }

    private static bool MockDisposeNoOpPrefix() => false;

    private static ResourceAsset MakeInlineAsset(string resourcePath)
    {
        var asset = new ResourceAsset(resourcePath);
        asset.AddInlineFile(resourcePath, [1, 2, 3, 4]);
        return asset;
    }

    private static void TestTryReplaceCardPortraitTextureByPathAndModelEntry()
    {
        using var scope = new ServiceFixtureScope();
        FakeSignatureLib.Reset();
        var harmony = new Harmony("SkinChanger.Tests.PathPortrait." + Guid.NewGuid().ToString("N"));
        var nativeBoundary = new Harmony("SkinChanger.Tests.PathPortraitNative");
        try
        {
            nativeBoundary.Patch(typeof(NCard).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipStaticInit)));

            harmony.Patch(
                AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid))!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockIsInstanceValidPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId))!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockGetInstanceIdPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetWidth))!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockTextureDimensionPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetHeight))!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockTextureDimensionPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Dispose), Type.EmptyTypes)!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockDisposeNoOpPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(SkinService), "LoadRasterImageFromBuffer")!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockLoadRasterImagePrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(ImageTexture), nameof(ImageTexture.CreateFromImage))!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(MockCreateFromImagePrefix)));
            harmony.Patch(
                AccessTools.Method(Mod.GetType("STS2SkinChanger.Core.CardPortraitSessionCache", true)!, "EnsureReleasePump")!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipStaticInit)));

            var neutralize = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            var strike = MakeCard(new StrikeSilent(), new SilentCardPool(), "STRIKE_SILENT");
            const string neutralizePath = "res://images/packed/card_portraits/silent/neutralize.png";
            const string strikePath = "res://images/packed/card_portraits/silent/strike_silent.png";
            const string customFullPath = "res://p2/custom_neutralize.png";
            const string assetOnlyPath = "res://custom_pck/card_portraits/silent/neutralize.png";
            AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath")?.SetValue(neutralize, neutralizePath);
            AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath")?.SetValue(strike, strikePath);
            CardModel[] cards = [neutralize, strike];
            scope.SetCards(cards);

            var catalog = scope.CreateEmptyCatalog(cards);
            // 1) Layout-only pack (CardPresentations only, no portraits/assets) -> MUST be skipped.
            var layoutOnlyPack = new CardSkinOption(
                "normal:layout_only",
                "Layout Only",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase),
                Presentations: new Dictionary<string, CardPresentationDefinition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Neutralize"] = new(UseAncientLayout: true)
                });
            // 2) Portrait path declared but missing resolvable asset -> MUST be skipped.
            var missingAssetPack = new CardSkinOption(
                "normal:missing_asset",
                "Missing Asset",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Neutralize"] = "res://p1/missing.png" },
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
            // 3) Strike-only pack -> does not cover Neutralize.
            var strikeOnlyPack = new CardSkinOption(
                "normal:strike_only",
                "Strike Only",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["StrikeSilent"] = "res://p1/strike.png" },
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase),
                PckAssets: new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)
                {
                    ["res://p1/strike.png"] = MakeInlineAsset("res://p1/strike.png")
                });
            // 4) Configured NormalPortraits with non-canonical custom path + real inline asset.
            var fullPack = new CardSkinOption(
                "normal:full_silent",
                "Full Silent",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Neutralize"] = customFullPath,
                    ["StrikeSilent"] = "res://p2/strike.png"
                },
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase),
                PckAssets: new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)
                {
                    [customFullPath] = MakeInlineAsset(customFullPath),
                    ["res://p2/strike.png"] = MakeInlineAsset("res://p2/strike.png")
                });
            // 5) Asset-only different-path pack (stem match under Assets without NormalPortraits).
            var assetOnlyPack = new CardSkinOption(
                "normal:asset_only",
                "Asset Only",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase),
                PckAssets: new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)
                {
                    [assetOnlyPath] = MakeInlineAsset(assetOnlyPath)
                });

            AddConfiguredGroup(catalog, "silent", layoutOnlyPack);
            AddConfiguredGroup(catalog, "silent", missingAssetPack);
            AddConfiguredGroup(catalog, "silent", strikeOnlyPack);
            AddConfiguredGroup(catalog, "silent", fullPack);
            AddConfiguredGroup(catalog, "silent", assetOnlyPack);
            catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
            scope.SetCatalog(catalog);

            var pkgSilent = SignatureCardPresentation.EncodePackageOptionId("sig_silent");
            SignatureCardPresentation.ModHostsResolverForTests = () =>
                [new ExternalModHostInfo("sig_silent", "Silent Sig", [])];
            FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId(neutralize.Id,
                new FakeSignatureLib.FakeSignatureInfo { Id = "SigS", Name = () => "Sig S", Img = "res://sig_silent/n.png" });
            FakeSignatureLib.FakeSignatureManager.SignatureEnable[neutralize.Id] = true;
            FakeSignatureLib.FakeSignatureManager.CurrentSignature[neutralize.Id] =
                FakeSignatureLib.FakeSignatureManager.SignatureInfos[neutralize.Id][0];
            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSignatureLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSignatureLib.FakeSignatureManager),
                    typeof(FakeSignatureLib.FakeNCardHelper),
                    typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)
                ]), "路径测试绑定失败。");

            // Priority: [pkgSilent, layout_only, missing_asset, strike_only, full_silent, asset_only] (cold cache!)
            scope.SetConfig($$"""
                {
                  "CardPriorityDefaultsVersion": 1,
                  "CardAllOriginalIntentVersion": 1,
                  "CardSkinPriorities": {
                    "silent": [
                      { "OptionId": "{{pkgSilent}}", "Enabled": true },
                      { "OptionId": "normal:layout_only", "Enabled": true },
                      { "OptionId": "normal:missing_asset", "Enabled": true },
                      { "OptionId": "normal:strike_only", "Enabled": true },
                      { "OptionId": "normal:full_silent", "Enabled": true },
                      { "OptionId": "normal:asset_only", "Enabled": false }
                    ]
                  }
                }
                """);
            SkinService.RefreshExternalCardSignatures(cards);

            var expectedTex = (ImageTexture)RuntimeHelpers.GetUninitializedObject(typeof(ImageTexture));
            GC.SuppressFinalize(expectedTex);
            _mockColdImageTexture = expectedTex;
            _coldRasterLoadCount = 0;
            _lastColdRasterPath = null;

            // Cold-cache path lookup: skips external, layout-only, missing-asset, strike-only, hits customFullPath on full_silent!
            Texture2D result = null!;
            Require(SkinService.TryReplaceCardPortraitTextureByPath(neutralizePath, ref result) &&
                    ReferenceEquals(result, expectedTex) &&
                    _coldRasterLoadCount == 1 &&
                    _lastColdRasterPath == customFullPath,
                "冷缓存路径查找必须跳过外部异画包、仅布局项与缺资产项，并用解析出的实际异路径 customFullPath 真实加载。");

            // Second lookup hits CardPortraitCache under resolved customFullPath without reloading raster buffer.
            Require(SkinService.TryReplaceCardPortraitTextureByPath(neutralizePath, ref result) &&
                    ReferenceEquals(result, expectedTex) &&
                    _coldRasterLoadCount == 1,
                "二次调用应命中以实际贴图路径为键的 CardPortraitCache。");

            // Enable asset_only ahead of full_silent -> cold-cache resolves & loads stem-matched assetOnlyPath!
            SkinService.SetCardPriorityEnabled("silent", "normal:asset_only", true);
            SkinService.MoveCardPriority("silent", "normal:asset_only", -1);
            _lastColdRasterPath = null;
            Require(SkinService.TryReplaceCardPortraitTextureByPath(neutralizePath, ref result) &&
                    ReferenceEquals(result, expectedTex) &&
                    _coldRasterLoadCount == 2 &&
                    _lastColdRasterPath == assetOnlyPath,
                "前置按 Asset stem 匹配不同路径的普通包后，冷缓存必须解析并使用实际资产路径 assetOnlyPath。");

            // Model-based entrypoint: pkgSilent at #0 follows external for neutralize, so ResolveCardPortraitRequest returns null!
            var modelReqMethod = AccessTools.Method(typeof(SkinService), "ResolveCardPortraitRequest")!;
            Require(modelReqMethod.Invoke(null, [neutralize]) == null,
                "带模型入口 ResolveCardPortraitRequest 在异画包排前时仍走统一仲裁并让出普通贴图请求。");

            // Only external pack (+ unresolvable layout_only / missing_asset) enabled -> path entrypoint returns false.
            SkinService.SetCardPriorityEnabled("silent", "normal:strike_only", false);
            SkinService.SetCardPriorityEnabled("silent", "normal:full_silent", false);
            SkinService.SetCardPriorityEnabled("silent", "normal:asset_only", false);
            Require(!SkinService.TryReplaceCardPortraitTextureByPath(neutralizePath, ref result),
                "只有外部包或仅布局/缺资产包启用时，TryReplaceCardPortraitTextureByPath 必须返回 false。");

            // ExplicitAllOriginal -> returns false.
            SkinService.SetCardPriorityEnabled("silent", "normal:layout_only", false);
            SkinService.SetCardPriorityEnabled("silent", "normal:missing_asset", false);
            SkinService.SetCardPriorityEnabled("silent", pkgSilent, false);
            Require(!SkinService.TryReplaceCardPortraitTextureByPath(neutralizePath, ref result),
                "显式全原版时 TryReplaceCardPortraitTextureByPath 必须返回 false。");
            GC.KeepAlive(expectedTex);
        }
        finally
        {
            _mockColdImageTexture = null;
            _lastColdRasterPath = null;
            _coldRasterLoadCount = 0;
            AccessTools.Field(typeof(SkinService), "CardPortraitCache")?.GetValue(null)?.GetType().GetMethod("Clear")?.Invoke(
                AccessTools.Field(typeof(SkinService), "CardPortraitCache")?.GetValue(null), null);
            foreach (var sessionFieldName in new[] { "SessionCardPortraits", "PrivateCardPortraits" })
            {
                var sessionObj = AccessTools.Field(typeof(SkinService), sessionFieldName)?.GetValue(null);
                sessionObj?.GetType().GetMethod("Clear")?.Invoke(sessionObj, null);
            }

            SignatureCardPresentation.ResetForTests();
            harmony.UnpatchAll(harmony.Id);
            nativeBoundary.UnpatchAll(nativeBoundary.Id);
        }
    }

    private static bool SkipStaticInit() => false;

    private static readonly Dictionary<Assembly, ModuleBuilder> DynamicHostModules = [];

    private static Assembly BuildHostAssembly(string assemblyName)
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var module = ab.DefineDynamicModule("Main");
        var marker = module.DefineType("HostMarker", TypeAttributes.Public | TypeAttributes.Sealed).CreateType();
        DynamicHostModules[marker.Assembly] = module;
        return marker.Assembly;
    }

    private static Func<string> BuildStringDelegate(Assembly dynamicAsm, string returnValue)
    {
        var module = DynamicHostModules[dynamicAsm];
        var tb = module.DefineType("HostStrings_" + Guid.NewGuid().ToString("N"), TypeAttributes.Public | TypeAttributes.Sealed);
        var mb = tb.DefineMethod("GetText", MethodAttributes.Public | MethodAttributes.Static, typeof(string), Type.EmptyTypes);
        var il = mb.GetILGenerator();
        il.Emit(OpCodes.Ldstr, returnValue);
        il.Emit(OpCodes.Ret);
        var created = tb.CreateType();
        return created.GetMethod("GetText")!.CreateDelegate<Func<string>>();
    }

    private static FakeSignatureLib.FakeSignatureInfo BuildSubclassSignatureInfo(
        Assembly dynamicAsm,
        string rawId,
        Func<string> nameDelegate)
    {
        var module = DynamicHostModules[dynamicAsm];
        var tb = module.DefineType("SubSigInfo_" + Guid.NewGuid().ToString("N"), TypeAttributes.Public, typeof(FakeSignatureLib.FakeSignatureInfo));
        var created = tb.CreateType();
        var info = (FakeSignatureLib.FakeSignatureInfo)Activator.CreateInstance(created)!;
        info.Id = rawId;
        info.Name = nameDelegate;
        return info;
    }

    private static void InvokeLateAddFromAssembly(Assembly dynamicAsm, ModelId cardId, FakeSignatureLib.FakeSignatureInfo info)
    {
        var module = DynamicHostModules[dynamicAsm];
        var tb = module.DefineType("LateCaller_" + Guid.NewGuid().ToString("N"), TypeAttributes.Public | TypeAttributes.Sealed);
        var mb = tb.DefineMethod(
            "RegisterLate",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            [typeof(ModelId), typeof(FakeSignatureLib.FakeSignatureInfo)]);
        var il = mb.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(FakeSignatureLib.FakeSignatureManager).GetMethod(nameof(FakeSignatureLib.FakeSignatureManager.AddSignatureByCardId))!);
        il.Emit(OpCodes.Ret);
        var created = tb.CreateType();
        created.GetMethod("RegisterLate")!.Invoke(null, [cardId, info]);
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
            AccessTools.Field(CatalogType, "_externalCardSignatureOptionsByModel")!.SetValue(catalog, new Dictionary<string, List<CardSkinOption>>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(CatalogType, "_externalCardSignatureOptionsById")!.SetValue(catalog, new Dictionary<string, CardSkinOption>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(CatalogType, "_externalLegacyRawIdToPackagesByGroup")!.SetValue(catalog, new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase));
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

    public static class FakeSignatureLib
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

        public class FakeSignatureInfo
        {
            public Vector2 Scale;
            public string Id = string.Empty;
            public Func<string>? Name;
            public Func<string>? Description;
            public string? Img;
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
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void LoadSignatureSetting() { }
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
