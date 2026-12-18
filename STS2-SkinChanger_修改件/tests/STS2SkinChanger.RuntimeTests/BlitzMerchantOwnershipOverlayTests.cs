using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

internal static class BlitzMerchantOwnershipOverlayTests
{
    private const string MerchantHandAtlasImport = "res://animations/backgrounds/merchant_room/hand/merchanthand.atlas.import";
    private const string MerchantHandPngImport = "res://animations/backgrounds/merchant_room/hand/merchanthand.png.import";
    private const string MerchantHandSkelImport = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel.import";
    private const string CustomBlitzTres = "res://animations/customs/merchant2cute_ii/blitz_merchant/top/blitz_merchant_top_skel_data.tres";

    private static readonly string[] OrdinaryHandSources =
    [
        "res://animations/backgrounds/merchant_room/hand/merchanthand.atlas",
        "res://animations/backgrounds/merchant_room/hand/merchanthand.png",
        "res://animations/backgrounds/merchant_room/hand/merchanthand.skel"
    ];

    private static readonly string[] PureBlitzImportedPayloads =
    [
        "res://.godot/imported/custom_art-blitz_hero.atlas.spatlas",
        "res://.godot/imported/custom_art-blitz_hero.png_22.ctex",
        "res://.godot/imported/custom_art-blitz_hero.skel.spskel"
    ];

    private static readonly string[] OrdinaryHandImports =
    [
        MerchantHandAtlasImport,
        MerchantHandPngImport,
        MerchantHandSkelImport
    ];

    internal static void Run()
    {
        var silence = AuditLogSilencer.Install();
        var tempDir = Directory.CreateTempSubdirectory("sc-blitz-merchant-ownership-");
        try
        {
            VerifyCompendiumPreviewAlignment();
            VerifySharedMerchantFonts(tempDir.FullName);

            var gamePack = Path.Combine(tempDir.FullName, "game.pck");
            var pureStdPack = Path.Combine(tempDir.FullName, "PureStd.pck");
            var pureBlitzSkelPack = Path.Combine(tempDir.FullName, "PureBlitzSkel.pck");
            var rtDualPack = Path.Combine(tempDir.FullName, "RtDual.pck");

            PckArchive.Write(gamePack, BuildGameBaselinePack());
            PckArchive.Write(pureStdPack, BuildPureOrdinaryMerchantPack(marker: 11));
            PckArchive.Write(pureBlitzSkelPack, BuildPureBlitzSkeletonOnlyPack(marker: 22));
            PckArchive.Write(rtDualPack, BuildRuntimeDualMerchantPack(marker: 33));

            var descriptors = new[]
            {
                new SkinModDescriptor("PureStd", "PureStd", pureStdPack, false, tempDir.FullName, false),
                new SkinModDescriptor("PureBlitzSkel", "PureBlitzSkel", pureBlitzSkelPack, false, tempDir.FullName, false),
                new SkinModDescriptor("RtDual", "RtDual", rtDualPack, false, tempDir.FullName, true)
            };

            using (var catalog = SkinCatalog.Build(gamePack, descriptors))
            {
                if (MerchantVariantScenes.HasBlitz)
                {
                    VerifyBetaOwnershipAndIsolation(catalog, pureStdPack, pureBlitzSkelPack, rtDualPack, gamePack);
                    VerifyBlitzRoomHandRoutingAndIsolation(catalog, rtDualPack, gamePack);
                    VerifyNonRuntimeBlitzSkeletonClosure(gamePack, pureStdPack, pureBlitzSkelPack);
                    VerifyBlitzRefreshMissingTemplateHandLeavesLiveRoomUntouched();
                    VerifyBlitzRefreshMidSwapFailureRestoresButtonHandAndSubscriptions();
                    VerifyColdBlitzEntryEffectiveSelectionAndSamePureStdFallback(catalog, pureStdPack, gamePack);
                    VerifyBlitzInstantiationScopeResolvesSharedHandAndPreservesPrivateAndOrdinaryHands(catalog);
                }
                else
                {
                    VerifyStableUnchanged(catalog, pureStdPack, rtDualPack);
                }
            }

            VerifyRealMerchant2CuteIIPack();

            Console.WriteLine(
                $"Blitz merchant ownership passed ({(MerchantVariantScenes.HasBlitz ? "Beta" : "Stable")}): " +
                "root ownership split, pure-PCK cross-root deps, bidirectional isolation (full + partial) and real pack verified.");
        }
        finally
        {
            silence.UnpatchAll(silence.Id);
            try { Directory.Delete(tempDir.FullName, recursive: true); } catch { }
        }
    }

    private static void VerifyCompendiumPreviewAlignment()
    {
        var screenType = typeof(AncientCompendiumEntry).Assembly.GetType("STS2SkinChanger.Ui.AncientCompendiumScreen", true)!;
        var category = screenType.GetNestedType("OtherCategory", BindingFlags.NonPublic)!;
        var entries = ((Array)HarmonyLib.AccessTools.Method(screenType, "GetOtherEntries")
            .Invoke(null, [Enum.Parse(category, "Merchants")])!).Cast<object>().ToArray();

        if (MerchantVariantScenes.HasBlitz)
        {
            Require(entries.Length == 3, $"测试版商人图鉴预览应为 3 项，实际：{entries.Length}");
            var blitzEntry = entries.Single(e =>
                (string)e.GetType().GetProperty("Id")!.GetValue(e)! == MerchantVariantScenes.BlitzEntryId);
            Require((string?)blitzEntry.GetType().GetProperty("GroupLookupId")!.GetValue(blitzEntry) ==
                    MerchantVariantScenes.BlitzEntryId,
                "图鉴极速商人条目必须查询独立的 blitz_merchant 分组，不能回指 merchant。");
        }
        else
        {
            Require(entries.Length == 2, $"正式版商人图鉴预览应为 2 项，实际：{entries.Length}");
            Require(entries.All(e =>
                (string)e.GetType().GetProperty("Id")!.GetValue(e)! != MerchantVariantScenes.BlitzEntryId),
                "正式版不应出现 blitz_merchant 图鉴条目。");
        }
    }

    private static void VerifyBetaOwnershipAndIsolation(
        SkinCatalog catalog,
        string pureStdPack,
        string pureBlitzSkelPack,
        string rtDualPack,
        string gamePack)
    {
        var merchantGroup = catalog.Groups.Single(g => g.Id == "merchant");
        var blitzGroup = catalog.Groups.Single(g => g.Id == MerchantVariantScenes.BlitzEntryId);

        // 验证候选 ID、能力判定与资产归属划分。
        foreach (var id in new[] { "PureStd", "PureBlitzSkel", "RtDual" })
        {
            Require(merchantGroup.Options.Any(o => o.Id == id), $"merchant 缺少候选：{id}");
            Require(blitzGroup.Options.Any(o => o.Id == id), $"blitz_merchant 缺少候选：{id}");
        }

        // Idempotency check matching MerchantVariantTests pattern without mutating catalog.Groups in place.
        var dict = catalog.Groups.ToDictionary(
            g => g.Id,
            g =>
            {
                var clone = new SkinGroup(g.Id, g.DisplayName);
                clone.Options.AddRange(g.Options);
                return clone;
            },
            StringComparer.OrdinalIgnoreCase);
        SkinCatalog.AddMerchantVariantFallbackOptions(dict);
        SkinCatalog.AddMerchantVariantFallbackOptions(dict);

        var blitzPureSkel = dict[MerchantVariantScenes.BlitzEntryId].Options.Single(o => o.Id == "PureBlitzSkel");
        Require(blitzPureSkel.Assets.ContainsKey(MerchantVariantScenes.NativeBlitzBody) &&
                !catalog.ProviderUsesFullRuntime("PureBlitzSkel") &&
                catalog.SelectedOptionProvidesResource(MerchantVariantScenes.BlitzEntryId, "PureBlitzSkel", MerchantVariantScenes.NativeBlitzBody),
            "仅带骨架 .tres 的纯 PCK 极速皮肤必须继续被 blitz_merchant 保留且通过 NativeBlitzBody 能力判定。");

        var merchantPureBlitzFallback = dict["merchant"].Options.Single(o => o.Id == "PureBlitzSkel");
        Require(merchantPureBlitzFallback.IsMerchantVariantFallback &&
                merchantPureBlitzFallback.Assets.Count == 0,
            "仅含极速资产的包在普通 merchant 分组下必须退为安全原版兜底，不得拥有极速根路径。");

        var blitzRtDual = dict[MerchantVariantScenes.BlitzEntryId].Options.Single(o => o.Id == "RtDual");
        Require(blitzRtDual.IsRuntimeProvider &&
                catalog.ProviderUsesFullRuntime("RtDual") &&
                blitzRtDual.Assets.ContainsKey(MerchantVariantScenes.NativeBlitzBody) &&
                OrdinaryHandSources.All(p => !blitzRtDual.Assets.ContainsKey(p)),
            "blitz_merchant 下的运行时选项应保留极速能力与极速根，且不含普通商人 merchanthand 根。");

        var merchantRtDual = dict["merchant"].Options.Single(o => o.Id == "RtDual");
        Require(merchantRtDual.IsRuntimeProvider &&
                catalog.ProviderUsesFullRuntime("RtDual") &&
                OrdinaryHandSources.All(p => merchantRtDual.Assets.ContainsKey(p)) &&
                !merchantRtDual.Assets.ContainsKey(MerchantVariantScenes.NativeBlitzBody),
            "merchant 下的运行时选项应保留普通商人手部根，且不含极速商店根。");

        // 1. 纯 PCK 骨架 .tres 跨根依赖 + 与 PureStd 并存（全量 + 仅极速重挂）。
        var blitzOnlySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MerchantVariantScenes.BlitzEntryId };
        var stdAndBlitzSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "PureStd",
            [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel"
        };

        var fullStdAndBlitz = catalog.BuildOverlay(stdAndBlitzSelections, onlyGroups: null);
        AssertAllMatchArchive(fullStdAndBlitz, OrdinaryHandImports, pureStdPack, "全量重建(PureStd + PureBlitzSkel) 普通商人手部");
        AssertMatchesArchive(fullStdAndBlitz, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "全量重建(PureStd + PureBlitzSkel) 极速骨架 .tres");
        AssertCrossRootPureBlitzDeps(fullStdAndBlitz, pureBlitzSkelPack, "全量重建(PureStd + PureBlitzSkel)");

        var partialStdAndBlitz = catalog.BuildOverlay(stdAndBlitzSelections, onlyGroups: blitzOnlySet);
        AssertAbsent(partialStdAndBlitz, OrdinaryHandImports, "仅重挂 blitz_merchant(PureStd + PureBlitzSkel)");
        AssertMatchesArchive(partialStdAndBlitz, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "仅重挂 blitz_merchant(PureStd + PureBlitzSkel)");
        AssertCrossRootPureBlitzDeps(partialStdAndBlitz, pureBlitzSkelPack, "仅重挂 blitz_merchant(PureStd + PureBlitzSkel)");

        // 2. 普通选纯 PCK，极速保留原版（全量 + 仅极速重挂）：不得将 merchanthand 写回原版。
        var stdAndVanillaSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "PureStd",
            [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId
        };
        var fullStdAndVanilla = catalog.BuildOverlay(stdAndVanillaSelections, onlyGroups: null);
        AssertAllMatchArchive(fullStdAndVanilla, OrdinaryHandImports, pureStdPack, "全量重建(PureStd + 极速原版) 普通手部不得退回原版");
        AssertMatchesArchive(fullStdAndVanilla, MerchantVariantScenes.NativeBlitzBody, gamePack, "全量重建(PureStd + 极速原版) 极速保持原版");

        var partialStdAndVanilla = catalog.BuildOverlay(stdAndVanillaSelections, onlyGroups: blitzOnlySet);
        AssertAbsent(partialStdAndVanilla, OrdinaryHandImports, "仅重挂 blitz_merchant(PureStd + 极速原版)");
        AssertMatchesArchive(partialStdAndVanilla, MerchantVariantScenes.NativeBlitzBody, gamePack, "仅重挂 blitz_merchant(PureStd + 极速原版)");

        // 3. 普通保持原版，极速选纯 PCK（全量 + 仅极速重挂）：普通手部保持原版。
        var vanillaAndPureBlitzSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = SkinCatalog.BaseOptionId,
            [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel"
        };
        var fullVanillaAndPureBlitz = catalog.BuildOverlay(vanillaAndPureBlitzSelections, onlyGroups: null);
        AssertAllMatchArchive(fullVanillaAndPureBlitz, OrdinaryHandImports, gamePack, "全量重建(普通原版 + PureBlitzSkel) 普通手部应为原版");
        AssertMatchesArchive(fullVanillaAndPureBlitz, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "全量重建(普通原版 + PureBlitzSkel) 极速应为 PureBlitzSkel");
        AssertCrossRootPureBlitzDeps(fullVanillaAndPureBlitz, pureBlitzSkelPack, "全量重建(普通原版 + PureBlitzSkel)");

        var partialVanillaAndPureBlitz = catalog.BuildOverlay(vanillaAndPureBlitzSelections, onlyGroups: blitzOnlySet);
        AssertAbsent(partialVanillaAndPureBlitz, OrdinaryHandImports, "仅重挂 blitz_merchant(普通原版 + PureBlitzSkel)");
        AssertMatchesArchive(partialVanillaAndPureBlitz, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "仅重挂 blitz_merchant(普通原版 + PureBlitzSkel)");

        // 4. 运行时提供者 RtDual 与其他组合交叉矩阵：包含跨根 private 依赖且不互串。
        var matrixCases = new (Dictionary<string, string> Sel, string ExpectedStdPack, string ExpectedBlitzPack, bool ExpectSharedGlow, string Label)[]
        {
            (new(StringComparer.OrdinalIgnoreCase) { ["merchant"] = "RtDual", [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId },
                rtDualPack, gamePack, true, "RtDual普通 + 极速原版"),
            (new(StringComparer.OrdinalIgnoreCase) { ["merchant"] = SkinCatalog.BaseOptionId, [MerchantVariantScenes.BlitzEntryId] = "RtDual" },
                gamePack, rtDualPack, true, "普通原版 + RtDual极速"),
            (new(StringComparer.OrdinalIgnoreCase) { ["merchant"] = "PureStd", [MerchantVariantScenes.BlitzEntryId] = "RtDual" },
                pureStdPack, rtDualPack, true, "PureStd普通 + RtDual极速"),
            (new(StringComparer.OrdinalIgnoreCase) { ["merchant"] = "RtDual", [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel" },
                rtDualPack, pureBlitzSkelPack, true, "RtDual普通 + PureBlitzSkel极速")
        };

        foreach (var testCase in matrixCases)
        {
            var full = catalog.BuildOverlay(testCase.Sel, onlyGroups: null);
            AssertAllMatchArchive(full, OrdinaryHandImports, testCase.ExpectedStdPack, $"{testCase.Label} [全量] merchanthand");
            AssertMatchesArchive(full, MerchantVariantScenes.NativeBlitzBody, testCase.ExpectedBlitzPack, $"{testCase.Label} [全量] blitz_merchant_top_skel_data.tres");
            if (testCase.ExpectSharedGlow)
            {
                AssertMatchesArchive(full, "res://custom_rt/shared_glow.png.import", rtDualPack, $"{testCase.Label} [全量] 运行时跨根依赖");
            }

            var partialBlitz = catalog.BuildOverlay(testCase.Sel, onlyGroups: blitzOnlySet);
            AssertAbsent(partialBlitz, OrdinaryHandImports, $"{testCase.Label} [仅重挂 blitz_merchant]");
            AssertMatchesArchive(partialBlitz, MerchantVariantScenes.NativeBlitzBody, testCase.ExpectedBlitzPack, $"{testCase.Label} [仅重挂 blitz_merchant]");
        }

        // 5. 连续选择切换 A -> B -> __base__（同一目录实例状态验证：原版根与闭包载荷各阶段均归属正确）。
        var seqA = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "PureStd",
            [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel"
        };
        var overlayA = catalog.BuildOverlay(seqA, onlyGroups: null);
        AssertAllMatchArchive(overlayA, OrdinaryHandImports, pureStdPack, "序列切换 Phase A merchanthand");
        AssertMatchesArchive(overlayA, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "序列切换 Phase A 极速根");
        AssertCrossRootPureBlitzDeps(overlayA, pureBlitzSkelPack, "序列切换 Phase A");

        var seqB = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "RtDual",
            [MerchantVariantScenes.BlitzEntryId] = "RtDual"
        };
        var overlayB = catalog.BuildOverlay(seqB, onlyGroups: null);
        AssertAllMatchArchive(overlayB, OrdinaryHandImports, rtDualPack, "序列切换 Phase B merchanthand");
        AssertMatchesArchive(overlayB, MerchantVariantScenes.NativeBlitzBody, rtDualPack, "序列切换 Phase B 极速根");
        AssertMatchesArchive(overlayB, "res://custom_rt/shared_glow.png.import", rtDualPack, "序列切换 Phase B 逻辑依赖");
        AssertMatchesArchive(overlayB, "res://.godot/imported/custom_rt-shared_glow.png_33.ctex", rtDualPack, "序列切换 Phase B 导入载荷");
        AssertAbsent(overlayB, PureBlitzImportedPayloads, "序列切换 Phase B 不应残留 A 的导入载荷");

        var seqRevertBlitz = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "PureStd",
            [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId
        };
        var overlayRevertBlitz = catalog.BuildOverlay(seqRevertBlitz, onlyGroups: null);
        AssertAllMatchArchive(overlayRevertBlitz, OrdinaryHandImports, pureStdPack, "序列切换 Phase C(极速回原版) merchanthand");
        AssertMatchesArchive(overlayRevertBlitz, MerchantVariantScenes.NativeBlitzBody, gamePack, "序列切换 Phase C(极速回原版) 极速根");
        AssertAbsent(overlayRevertBlitz, PureBlitzImportedPayloads, "序列切换 Phase C 不应残留 A 的极速载荷");

        var seqRevertAll = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = SkinCatalog.BaseOptionId,
            [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId
        };
        var overlayBase = catalog.BuildOverlay(seqRevertAll, onlyGroups: null);
        AssertAllMatchArchive(overlayBase, OrdinaryHandImports, gamePack, "序列切换 Phase D(全回原版) merchanthand");
        AssertMatchesArchive(overlayBase, MerchantVariantScenes.NativeBlitzBody, gamePack, "序列切换 Phase D(全回原版) 极速根");
        AssertAbsent(overlayBase, PureBlitzImportedPayloads, "序列切换 Phase D 不应残留 A 的导入载荷");
        Require(!overlayBase.ContainsKey("res://custom_rt/shared_glow.png.import"), "序列切换 Phase D 不应残留 B 的私有依赖。");
    }

    private static void VerifyBlitzRoomHandRoutingAndIsolation(
        SkinCatalog catalog,
        string rtDualPack,
        string gamePack)
    {
        Require(string.Equals(
                catalog.FindGroupIdForResourcePath("res://scenes/rooms/blitz_merchant_room.tscn"),
                MerchantVariantScenes.BlitzEntryId,
                StringComparison.OrdinalIgnoreCase),
            "blitz_merchant_room.tscn 必须路由到 blitz_merchant 分组，不能落在 merchant。");
        Require(string.Equals(
                catalog.FindGroupIdForResourcePath("res://scenes/rooms/blitz_merchant_button.tscn"),
                MerchantVariantScenes.BlitzEntryId,
                StringComparison.OrdinalIgnoreCase),
            "blitz_merchant_button.tscn 必须路由到 blitz_merchant 分组。");
        Require(string.Equals(
                catalog.FindGroupIdForResourcePath("res://scenes/rooms/standard_merchant_room.tscn"),
                "merchant",
                StringComparison.OrdinalIgnoreCase),
            "standard_merchant_room.tscn 必须继续路由到 merchant 分组。");

        const string blitzRoomPath = "res://scenes/rooms/blitz_merchant_room.tscn";
        const string handSkelSource = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel";
        const string handAtlasSource = "res://animations/backgrounds/merchant_room/hand/merchanthand.atlas";

        // 极速选原版时，房间独立别名包内的手部骨架/导入载荷必须取游戏原版，不跟普通商人走。
        var vanillaOverlay = catalog.BuildRuntimeResourceOverlay(
            MerchantVariantScenes.BlitzEntryId,
            SkinCatalog.BaseOptionId,
            [blitzRoomPath],
            "test/blitz-room-vanilla",
            includeProviderDependencies: false);
        byte[]? vanillaSkelImportBytes = null;
        Require(vanillaOverlay.SourceAliases.TryGetValue(handSkelSource, out var vanillaSkelAlias) &&
                vanillaOverlay.Files.TryGetValue(vanillaSkelAlias + ".import", out vanillaSkelImportBytes),
            "极速商店原版别名包缺少手部 .skel.import 解析。");
        AssertAliasedPayloadMatchesArchive(vanillaOverlay, vanillaSkelImportBytes!, gamePack, "res://.godot/imported/animations-backgrounds-merchant_room-hand-merchanthand.skel.spskel",
            "极速选原版时，极速房间手部载荷必须为原版");

        // 极速选 RtDual 时，房间独立别名包内的手部载荷必须取 RtDual。
        var skinnedOverlay = catalog.BuildRuntimeResourceOverlay(
            MerchantVariantScenes.BlitzEntryId,
            "RtDual",
            [blitzRoomPath],
            "test/blitz-room-skinned",
            includeProviderDependencies: true);
        byte[]? skinnedAtlasImportBytes = null;
        byte[]? skinnedSkelImportBytes = null;
        Require(skinnedOverlay.SourceAliases.TryGetValue(handAtlasSource, out var skinnedAtlasAlias) &&
                skinnedOverlay.Files.TryGetValue(skinnedAtlasAlias + ".import", out skinnedAtlasImportBytes) &&
                skinnedOverlay.SourceAliases.TryGetValue(handSkelSource, out var skinnedSkelAlias) &&
                skinnedOverlay.Files.TryGetValue(skinnedSkelAlias + ".import", out skinnedSkelImportBytes),
            "极速商店选中 RtDual 时，别名包缺少手部骨架导入资源。");
        AssertAliasedPayloadMatchesArchive(skinnedOverlay, skinnedSkelImportBytes!, rtDualPack, "res://.godot/imported/animations-backgrounds-merchant_room-hand-merchanthand.skel.spskel",
            "极速选皮肤时，极速房间手部 .skel 载荷必须来自 blitz_merchant 所选皮肤");
        AssertAliasedPayloadMatchesArchive(skinnedOverlay, skinnedAtlasImportBytes!, rtDualPack, "res://.godot/imported/animations-backgrounds-merchant_room-hand-merchanthand.atlas.spatlas",
            "极速选皮肤时，极速房间手部 .atlas 载荷必须来自 blitz_merchant 所选皮肤");

        var refreshBlitzMethod = typeof(MerchantRuntimeAppearance).GetMethod(
            "TryRefreshBlitzMerchant",
            BindingFlags.Static | BindingFlags.NonPublic) ??
            throw new InvalidOperationException("找不到 TryRefreshBlitzMerchant。");
        Require(HarmonyLib.PatchProcessor.GetOriginalInstructions(refreshBlitzMethod)
                .Any(instruction => instruction.operand is MethodBase method && method.Name == "ReplaceMerchantHand"),
            "TryRefreshBlitzMerchant 必须同时替换地毯手部（ReplaceMerchantHand），不能只换 MerchantButton。");
    }

    private static string ExtractImportTargetPath(byte[] importBytes, string context)
    {
        var importText = Encoding.UTF8.GetString(importBytes);
        var marker = "path=\"";
        var start = importText.IndexOf(marker, StringComparison.Ordinal);
        Require(start >= 0, $"{context}: 导入重映射缺少 path=\"...\"。");
        start += marker.Length;
        var end = importText.IndexOf('"', start);
        Require(end > start, $"{context}: 导入重映射 path 未闭合。");
        return importText[start..end];
    }

    private static void AssertAliasedPayloadMatchesArchive(
        RuntimeResourceOverlay overlay,
        byte[] importBytes,
        string expectedArchivePath,
        string expectedSourcePayloadPath,
        string context)
    {
        var aliasedPayloadPath = ExtractImportTargetPath(importBytes, context);
        Require(overlay.Files.TryGetValue(aliasedPayloadPath, out var actualBytes),
            $"{context}: 别名包缺少载荷 {aliasedPayloadPath}。");

        using var archive = PckArchive.Open(expectedArchivePath);
        var expectedBytes = archive.ReadFile(expectedSourcePayloadPath);
        Require(actualBytes.AsSpan().SequenceEqual(expectedBytes),
            $"{context}: {aliasedPayloadPath} 字节内容与 {Path.GetFileName(expectedArchivePath)} 不匹配。");
    }

    private static void AssertAliasedPayloadMatchesArchiveImport(
        RuntimeResourceOverlay overlay,
        byte[] overlayImportBytes,
        string expectedArchivePath,
        string archiveImportPath,
        string context)
    {
        using var archive = PckArchive.Open(expectedArchivePath);
        var expectedImportBytes = archive.ReadFile(archiveImportPath);
        var expectedPayloadPath = ExtractImportTargetPath(expectedImportBytes, $"{context}({archiveImportPath})");
        AssertAliasedPayloadMatchesArchive(overlay, overlayImportBytes, expectedArchivePath, expectedPayloadPath, context);
    }

    private static void VerifyNonRuntimeBlitzSkeletonClosure(string gamePack, string pureStdPack, string pureBlitzSkelPack)
    {
        var dir = Path.GetDirectoryName(pureBlitzSkelPack)!;
        var descriptors = new[]
        {
            new SkinModDescriptor("PureStd", "PureStd", pureStdPack, false, dir, false),
            new SkinModDescriptor("PureBlitzSkel", "PureBlitzSkel", pureBlitzSkelPack, false, dir, false)
        };
        using var catalog = SkinCatalog.Build(gamePack, descriptors);
        var groupsField = typeof(SkinCatalog).GetField("_groups", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var groups = (List<SkinGroup>)groupsField.GetValue(catalog)!;
        var blitzGroup = groups.Single(g => g.Id == MerchantVariantScenes.BlitzEntryId);
        var idx = blitzGroup.Options.FindIndex(o => o.Id == "PureBlitzSkel");
        blitzGroup.Options[idx] = blitzGroup.Options[idx] with { IsRuntimeProvider = false };

        var baseStdSel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = SkinCatalog.BaseOptionId,
            [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel"
        };
        var full = catalog.BuildOverlay(baseStdSel, onlyGroups: null);
        AssertAllMatchArchive(full, OrdinaryHandImports, gamePack, "非运行时 PureBlitz [全量] 普通手部保持原版");
        AssertMatchesArchive(full, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "非运行时 PureBlitz [全量] 极速根");
        AssertCrossRootPureBlitzDeps(full, pureBlitzSkelPack, "非运行时 PureBlitz [全量]");

        var withStdSel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["merchant"] = "PureStd",
            [MerchantVariantScenes.BlitzEntryId] = "PureBlitzSkel"
        };
        var fullWithStd = catalog.BuildOverlay(withStdSel, onlyGroups: null);
        AssertAllMatchArchive(fullWithStd, OrdinaryHandImports, pureStdPack, "非运行时 PureBlitz + PureStd [全量] 普通手部保持 PureStd");
        AssertMatchesArchive(fullWithStd, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "非运行时 PureBlitz + PureStd [全量] 极速根");
        AssertCrossRootPureBlitzDeps(fullWithStd, pureBlitzSkelPack, "非运行时 PureBlitz + PureStd [全量]");

        var blitzOnly = catalog.BuildOverlay(withStdSel,
            onlyGroups: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MerchantVariantScenes.BlitzEntryId });
        AssertAbsent(blitzOnly, OrdinaryHandImports, "非运行时 PureBlitz [仅极速]");
        AssertMatchesArchive(blitzOnly, MerchantVariantScenes.NativeBlitzBody, pureBlitzSkelPack, "非运行时 PureBlitz [仅极速] 极速根");
        AssertCrossRootPureBlitzDeps(blitzOnly, pureBlitzSkelPack, "非运行时 PureBlitz [仅极速]");
    }

    private static void VerifyStableUnchanged(SkinCatalog catalog, string pureStdPack, string rtDualPack)
    {
        Require(catalog.Groups.All(g => !g.Id.Equals(MerchantVariantScenes.BlitzEntryId, StringComparison.OrdinalIgnoreCase)),
            "正式版（HasBlitz == false）绝不应创建 blitz_merchant 分组。");
        var merchant = catalog.Groups.Single(g => g.Id == "merchant");
        Require(merchant.Options.Any(o => o.Id == "PureStd") && merchant.Options.Any(o => o.Id == "RtDual"),
            "正式版 merchant 分组候选不应受极速分组隔离影响。");

        var fullStd = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["merchant"] = "PureStd" });
        AssertAllMatchArchive(fullStd, OrdinaryHandImports, pureStdPack, "正式版 PureStd merchanthand");

        var fullRt = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["merchant"] = "RtDual" });
        AssertAllMatchArchive(fullRt, OrdinaryHandImports, rtDualPack, "正式版 RtDual merchanthand");
    }

    private static void VerifyRealMerchant2CuteIIPack()
    {
        var merchant2CutePck = FindMerchant2CutePck();
        var gamePck = FindRealGamePck(beta: MerchantVariantScenes.HasBlitz);
        if (merchant2CutePck == null || gamePck == null)
        {
            Console.WriteLine("Real Merchant2CuteII check skipped (local workshop or branch game PCK not found).");
            return;
        }

        var modRoot = Path.GetDirectoryName(merchant2CutePck)!;
        var descriptor = new SkinModDescriptor("Merchant2CuteII", "Merchant2CuteII", merchant2CutePck, false, modRoot, HasDll: true);
        using var catalog = SkinCatalog.Build(gamePck, [descriptor]);

        if (MerchantVariantScenes.HasBlitz)
        {
            var roomOverlay = catalog.BuildRuntimeResourceOverlay("merchant", descriptor.Id,
                ["res://scenes/rooms/standard_merchant_room.tscn"], "test/room_shared_ui", true, true);
            Require((roomOverlay.CanReuseExternalDependencies || roomOverlay.CanBindDependencies) &&
                    !roomOverlay.ResourcePaths.Keys.Any(catalog.GlobalWriteProtection.IsExternalUi),
                "The real room must use live fonts before the inventory enters the tree.");
            var merchantOption = catalog.Groups.Single(g => g.Id == "merchant").Options.Single(o => o.Id == "Merchant2CuteII");
            var blitzOption = catalog.Groups.Single(g => g.Id == MerchantVariantScenes.BlitzEntryId).Options.Single(o => o.Id == "Merchant2CuteII");

            Require(merchantOption.IsRuntimeProvider &&
                    catalog.ProviderUsesFullRuntime("Merchant2CuteII") &&
                    OrdinaryHandSources.All(p => merchantOption.Assets.ContainsKey(p)),
                "真实 Merchant2CuteII 在 merchant 分组应持有 merchanthand。");
            Require(blitzOption.IsRuntimeProvider &&
                    catalog.ProviderUsesFullRuntime("Merchant2CuteII") &&
                    OrdinaryHandSources.All(p => !blitzOption.Assets.ContainsKey(p)),
                "真实 Merchant2CuteII 在 blitz_merchant 分组不得持有普通商人 merchanthand 根。");

            var forward = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["merchant"] = "Merchant2CuteII",
                [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId
            }, onlyGroups: null);
            AssertAllMatchArchive(forward, OrdinaryHandImports, merchant2CutePck, "Merchant2CuteII 正向 [全量] merchanthand 不得被极速组写回原版");

            var reverse = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["merchant"] = SkinCatalog.BaseOptionId,
                [MerchantVariantScenes.BlitzEntryId] = "Merchant2CuteII"
            }, onlyGroups: null);
            AssertAllMatchArchive(reverse, OrdinaryHandImports, gamePck, "Merchant2CuteII 反向(普通原版+极速皮肤) [全量] 普通手部必须保持原版");
            var blitzRuntimeOverlay = catalog.BuildRuntimeResourceOverlay(
                MerchantVariantScenes.BlitzEntryId, "Merchant2CuteII", [CustomBlitzTres], "test/blitz-real");
            Require(blitzRuntimeOverlay.ResourcePaths.ContainsKey(CustomBlitzTres) &&
                    blitzRuntimeOverlay.Files.Keys.Any(k => k.Contains("blitz_merchant_top.png", StringComparison.OrdinalIgnoreCase)),
                "Merchant2CuteII 在极速分支下必须能通过隔离运行时覆盖加载私人极速骨骼及其贴图依赖。");

            const string realBlitzRoom = "res://scenes/rooms/blitz_merchant_room.tscn";
            const string realHandSkelSource = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel";
            const string realHandSkelImport = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel.import";
            Require(string.Equals(
                    catalog.FindGroupIdForResourcePath(realBlitzRoom),
                    MerchantVariantScenes.BlitzEntryId,
                    StringComparison.OrdinalIgnoreCase),
                "真实 Beta 游戏包中 blitz_merchant_room.tscn 必须路由到 blitz_merchant 分组。");

            var realBlitzVanilla = catalog.BuildRuntimeResourceOverlay(
                MerchantVariantScenes.BlitzEntryId,
                SkinCatalog.BaseOptionId,
                [realBlitzRoom],
                "test/blitz-real-room-vanilla",
                includeProviderDependencies: false);
            byte[]? realBlitzVanillaImport = null;
            Require(realBlitzVanilla.SourceAliases.TryGetValue(realHandSkelSource, out var realBlitzVanillaAlias) &&
                    realBlitzVanilla.Files.TryGetValue(realBlitzVanillaAlias + ".import", out realBlitzVanillaImport),
                "真实 Beta 包下极速选原版时缺少隔离手部 .skel.import。");
            AssertAliasedPayloadMatchesArchiveImport(
                realBlitzVanilla,
                realBlitzVanillaImport!,
                gamePck,
                realHandSkelImport,
                "真实 Beta 包极速选原版时，极速房间手部必须回落游戏原版");

            var realBlitzSkinned = catalog.BuildRuntimeResourceOverlay(
                MerchantVariantScenes.BlitzEntryId,
                "Merchant2CuteII",
                [realBlitzRoom],
                "test/blitz-real-room-skinned",
                includeProviderDependencies: true);
            byte[]? realBlitzSkinnedImport = null;
            Require(realBlitzSkinned.SourceAliases.TryGetValue(realHandSkelSource, out var realBlitzSkinnedAlias) &&
                    realBlitzSkinned.Files.TryGetValue(realBlitzSkinnedAlias + ".import", out realBlitzSkinnedImport),
                "真实 Beta 包下极速选 Merchant2CuteII 时缺少隔离手部 .skel.import。");
            AssertAliasedPayloadMatchesArchiveImport(
                realBlitzSkinned,
                realBlitzSkinnedImport!,
                merchant2CutePck,
                realHandSkelImport,
                "真实 Beta 包极速选 Merchant2CuteII 时，极速房间手部必须取自 Merchant2CuteII");

            var partial = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["merchant"] = "Merchant2CuteII",
                [MerchantVariantScenes.BlitzEntryId] = SkinCatalog.BaseOptionId
            }, onlyGroups: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MerchantVariantScenes.BlitzEntryId });
            AssertAbsent(partial, OrdinaryHandImports, "Merchant2CuteII 仅重挂 blitz_merchant");
        }
        else
        {
            Require(catalog.Groups.All(g => !g.Id.Equals(MerchantVariantScenes.BlitzEntryId, StringComparison.OrdinalIgnoreCase)),
                "正式版真实包目录下不应生成 blitz_merchant 分组。");
            var stableOverlay = catalog.BuildOverlay(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["merchant"] = "Merchant2CuteII"
            });
            AssertAllMatchArchive(stableOverlay, OrdinaryHandImports, merchant2CutePck, "正式版 Merchant2CuteII merchanthand");
        }
    }

    private static string? FindRealGamePck(bool beta)
    {
        var candidates = new List<string>
        {
            @"D:\mod\游戏版本备份\正式版_v0.111.1_20261117_2249_build26655341\SlayTheSpire2.pck"
        };
        foreach (var drive in new[] { "C", "D", "E", "F", "G" })
        {
            foreach (var rel in new[]
            {
                @"Program Files (x86)\Steam\steamapps\common\Slay the Spire 2\SlayTheSpire2.pck",
                @"Steam\steamapps\common\Slay the Spire 2\SlayTheSpire2.pck",
                @"SteamLibrary\steamapps\common\Slay the Spire 2\SlayTheSpire2.pck"
            })
            {
                candidates.Add(Path.Combine(drive + ":\\", rel));
            }
        }

        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate))
                continue;
            try
            {
                using var archive = PckArchive.Open(candidate);
                var hasBetaScenes = archive.Contains("res://scenes/rooms/standard_merchant_room.tscn") ||
                                    archive.Contains("res://scenes/rooms/standard_merchant_room.tscn.remap");
                if (hasBetaScenes == beta)
                    return candidate;
            }
            catch
            {
                // Ignore unreadable packs.
            }
        }
        return null;
    }

    private static string? FindMerchant2CutePck()
    {
        foreach (var drive in new[] { "C", "D", "E", "F", "G" })
        {
            foreach (var rel in new[]
            {
                @"Program Files (x86)\Steam\steamapps\workshop\content\2868840\3748331824\Merchant2CuteII.pck",
                @"Steam\steamapps\workshop\content\2868840\3748331824\Merchant2CuteII.pck",
                @"SteamLibrary\steamapps\workshop\content\2868840\3748331824\Merchant2CuteII.pck"
            })
            {
                var candidate = Path.Combine(drive + ":\\", rel);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }

    private static void AssertCrossRootPureBlitzDeps(
        IReadOnlyDictionary<string, ResourceFile> overlay,
        string expectedPack,
        string context)
    {
        foreach (var path in new[]
        {
            "res://custom_art/blitz_hero.atlas.import",
            "res://custom_art/blitz_hero.png.import",
            "res://custom_art/blitz_hero.skel.import"
        }.Concat(PureBlitzImportedPayloads))
        {
            AssertMatchesArchive(overlay, path, expectedPack, context + " 纯PCK极速跨根依赖");
        }
    }

    private static void AssertAllMatchArchive(
        IReadOnlyDictionary<string, ResourceFile> overlay,
        IEnumerable<string> paths,
        string expectedArchivePath,
        string context)
    {
        foreach (var path in paths)
            AssertMatchesArchive(overlay, path, expectedArchivePath, context);
    }

    private static void AssertMatchesArchive(
        IReadOnlyDictionary<string, ResourceFile> overlay,
        string path,
        string expectedArchivePath,
        string context)
    {
        Require(overlay.TryGetValue(path, out var file) && file != null, $"{context}: 覆盖包缺少 {path}。");
        Require(string.Equals(file!.Archive.Path, expectedArchivePath, StringComparison.OrdinalIgnoreCase),
            $"{context}: {path} 期望来自 {Path.GetFileName(expectedArchivePath)}，实际来自 {Path.GetFileName(file.Archive.Path)}。");
    }

    private static void AssertAbsent(
        IReadOnlyDictionary<string, ResourceFile> overlay,
        IEnumerable<string> paths,
        string context)
    {
        foreach (var path in paths)
        {
            Require(!overlay.ContainsKey(path), $"{context}: 部分分组重挂不得包含外组根路径 {path}。");
        }
    }

    private static void VerifySharedMerchantFonts(string directory)
    {
        const string font = "res://themes/kreon_regular_shared.tres";
        const string glyph = "res://themes/kreon_regular_glyph_space_one.tres";
        const string material = "res://themes/shop_material.tres";
        const string inventory = "res://scenes/merchant/merchant_inventory.tscn";
        const string room = "res://scenes/rooms/standard_merchant_room.tscn";
        const string hand = "res://animations/backgrounds/merchant_room/hand/merchant_hand_skel_data.tres";
        var game = BuildGameBaselinePack();
        game[font] = "[gd_resource type=\"FontVariation\" format=3]\n[resource]\n"u8.ToArray();
        game[glyph] = Encoding.UTF8.GetBytes(
            $"[gd_resource type=\"FontVariation\" format=3]\n[ext_resource type=\"FontVariation\" path=\"{font}\" id=\"1\"]\n[resource]\n");
        game[material] = "[gd_resource type=\"CanvasItemMaterial\" format=3]\n[resource]\n"u8.ToArray();
        game[inventory] = Encoding.UTF8.GetBytes(
            $"[gd_scene format=3]\n[ext_resource type=\"FontVariation\" path=\"{glyph}\" id=\"1\"]\n" +
            $"[ext_resource type=\"Material\" path=\"{material}\" id=\"2\"]\n" +
            $"[ext_resource type=\"SpineSkeletonDataResource\" path=\"{hand}\" id=\"3\"]\n[node name=\"Inventory\" type=\"Control\"]\n");
        const string title = "res://scenes/backgrounds/main_menu_bg.tscn";
        const string image = "res://images/ui/main_menu/logo.png";
        const string payload = "res://.godot/imported/logo.ctex";
        const string theme = "res://themes/default.tres";
        const string importedFont = "res://.godot/imported/body.ttf-123.fontdata";
        game["res://fonts/body.ttf.import"] = Encoding.UTF8.GetBytes($"[remap]\npath=\"{importedFont}\"\n");
        game[importedFont] = [7, 8, 9];
        const string label = "res://themes/top_bar_gold.tres";
        game[label] = "[gd_resource type=\"LabelSettings\" format=3]\n[resource]\n"u8.ToArray();
        game[title] = "[gd_scene format=3]\n"u8.ToArray();
        game[image + ".import"] = Encoding.UTF8.GetBytes($"[remap]\npath=\"{payload}\"\n");
        game[payload] = [1, 2, 3];
        game[theme] = "[gd_resource type=\"Theme\" format=3]\n[resource]\n"u8.ToArray();
        var gamePath = Path.Combine(directory, "font-game.pck");
        var skinPath = Path.Combine(directory, "FontMerchant.pck");
        PckArchive.Write(gamePath, game);
        var skin = BuildPureOrdinaryMerchantPack(11);
        var mod = new SkinModDescriptor("FontMerchant", "FontMerchant", skinPath, false, directory, false);
        foreach (var custom in new[] { false, true })
        {
            if (custom) skin[glyph] = "[gd_resource type=\"FontVariation\" format=3]\n[resource]\nspacing_glyph = 9\n"u8.ToArray();
            PckArchive.Write(skinPath, skin);
            using var catalog = SkinCatalog.Build(gamePath, [mod]);
            var guard = catalog.GlobalWriteProtection;
            foreach (var path in new[] { font, glyph, theme, label, importedFont, "res://fonts/body.ttf", title, title + ".remap", image, image + ".import", payload })
                Require(guard.Decide(path, false) == ForbiddenGlobalWrite.ExternalUi &&
                        guard.Decide(path, true) == ForbiddenGlobalWrite.ExternalUi &&
                        guard.Decide(path, false, GlobalWriteScope.SafePackFilter) == ForbiddenGlobalWrite.ExternalUi,
                    $"Even a vanilla copy must not replace the active shared UI at {path}.");
            Require(!guard.IsExternalUi(material) && !guard.IsExternalUi(hand) &&
                    !guard.IsExternalUi("res://fonts/private.ttf"), "Private and non-UI assets stay with the provider.");
            foreach (var root in new[] { room, inventory })
            {
                var overlay = catalog.BuildRuntimeResourceOverlay("merchant", mod.Id, [root], "shop/fonts", true, true);
                Require(overlay.ResourcePaths.ContainsKey(hand) && overlay.ResourcePaths.ContainsKey(material),
                    "Merchant hand and non-font theme assets must stay isolated.");
                Require(!overlay.ResourcePaths.ContainsKey(font) && !overlay.LoadOrder.Contains(font) &&
                        !overlay.UnboundDependencies.Contains(glyph), "Shared fonts must not require deep loading or cache takeover.");
                var text = Encoding.UTF8.GetString(overlay.Files[overlay.ResourcePaths[inventory]]);
                Require(overlay.ResourcePaths.ContainsKey(glyph) == custom &&
                        text.Contains(custom ? overlay.ResourcePaths[glyph] : glyph, StringComparison.Ordinal),
                    "Preserve public references to the live font unless the selected pack supplies its own font.");
            }
        }
    }

    private static Dictionary<string, byte[]> BuildGameBaselinePack()
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["res://scenes/rooms/standard_merchant_room.tscn"] =
                Encoding.UTF8.GetBytes(
                    "[gd_scene format=3]\n" +
                    "[ext_resource type=\"PackedScene\" path=\"res://scenes/merchant/merchant_inventory.tscn\" id=\"1\"]\n" +
                    "[node name=\"StandardMerchantRoom\" type=\"Control\"]\n"),
            ["res://scenes/rooms/blitz_merchant_room.tscn"] =
                Encoding.UTF8.GetBytes(
                    "[gd_scene format=3]\n" +
                    "[ext_resource type=\"PackedScene\" path=\"res://scenes/merchant/merchant_inventory.tscn\" id=\"1\"]\n" +
                    "[node name=\"BlitzMerchantRoom\" type=\"Control\"]\n"),
            ["res://scenes/merchant/merchant_inventory.tscn"] =
                Encoding.UTF8.GetBytes(
                    "[gd_scene format=3]\n" +
                    "[ext_resource type=\"SpineSkeletonDataResource\" path=\"res://animations/backgrounds/merchant_room/hand/merchant_hand_skel_data.tres\" id=\"1\"]\n" +
                    "[node name=\"Inventory\" type=\"Control\"]\n"),
            ["res://animations/backgrounds/merchant_room/hand/merchant_hand_skel_data.tres"] =
                Encoding.UTF8.GetBytes(
                    "[gd_resource type=\"SpineSkeletonDataResource\" format=3]\n" +
                    "[ext_resource type=\"SpineAtlasResource\" path=\"res://animations/backgrounds/merchant_room/hand/merchanthand.atlas\" id=\"1\"]\n" +
                    "[ext_resource type=\"SpineSkeletonFileResource\" path=\"res://animations/backgrounds/merchant_room/hand/merchanthand.skel\" id=\"2\"]\n" +
                    "[resource]\n"),
            [MerchantVariantScenes.NativeBlitzBody] =
                Encoding.UTF8.GetBytes("[gd_resource type=\"SpineSkeletonDataResource\" format=3]\n[resource]\n")
        };
        AddSpineTriplet(files, "res://animations/backgrounds/merchant_room/hand/merchanthand", marker: 1);
        AddTexture(files, "res://animations/backgrounds/merchant_room/top/merchantbody.png", marker: 1);
        AddTexture(files, "res://animations/backgrounds/blitz_merchant_room/top/blitz_merchant_top.png", marker: 1);
        return files;
    }

    private static Dictionary<string, byte[]> BuildPureOrdinaryMerchantPack(byte marker)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        AddSpineTriplet(files, "res://animations/backgrounds/merchant_room/hand/merchanthand", marker);
        AddTexture(files, "res://animations/backgrounds/merchant_room/top/merchantbody.png", marker);
        return files;
    }

    private static Dictionary<string, byte[]> BuildPureBlitzSkeletonOnlyPack(byte marker)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            // 测试不含有 "blitz_merchant" 字样的跨根私有依赖（.atlas + 兄弟贴图 + .skel）
            [MerchantVariantScenes.NativeBlitzBody] = Encoding.UTF8.GetBytes(
                "[gd_resource type=\"SpineSkeletonDataResource\" format=3]\n" +
                "[ext_resource type=\"SpineAtlasResource\" path=\"res://custom_art/blitz_hero.atlas\" id=\"1\"]\n" +
                "[ext_resource type=\"SpineSkeletonFileResource\" path=\"res://custom_art/blitz_hero.skel\" id=\"2\"]\n" +
                "[resource]\n")
        };
        AddSpineTriplet(files, "res://custom_art/blitz_hero", marker);
        return files;
    }

    private static Dictionary<string, byte[]> BuildRuntimeDualMerchantPack(byte marker)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [MerchantVariantScenes.NativeBlitzBody] = Encoding.UTF8.GetBytes(
                "[gd_resource type=\"SpineSkeletonDataResource\" format=3]\n" +
                "[ext_resource type=\"Texture2D\" path=\"res://custom_rt/shared_glow.png\" id=\"1\"]\n" +
                "[resource]\n")
        };
        AddSpineTriplet(files, "res://animations/backgrounds/merchant_room/hand/merchanthand", marker);
        AddTexture(files, "res://custom_rt/shared_glow.png", marker);
        return files;
    }

    private static void AddSpineTriplet(Dictionary<string, byte[]> files, string basePath, byte marker)
    {
        AddImportFile(files, basePath + ".atlas", "spatlas", [marker, 1]);
        AddTexture(files, basePath + ".png", marker);
        AddImportFile(files, basePath + ".skel", "spskel", [marker, 2]);
    }

    private static void AddTexture(Dictionary<string, byte[]> files, string path, byte marker)
    {
        var imported = "res://.godot/imported/" + path["res://".Length..].Replace('/', '-') + $"_{marker}.ctex";
        files[path + ".import"] = Encoding.UTF8.GetBytes($"[remap]\npath=\"{imported}\"\n");
        var bytes = new byte[53];
        "GST2"u8.CopyTo(bytes);
        bytes[40] = 1;
        bytes[42] = 1;
        bytes[52] = marker;
        files[imported] = bytes;
    }

    private static void AddImportFile(Dictionary<string, byte[]> files, string path, string ext, byte[] payload)
    {
        var imported = "res://.godot/imported/" + path["res://".Length..].Replace('/', '-') + $".{ext}";
        files[path + ".import"] = Encoding.UTF8.GetBytes($"[remap]\npath=\"{imported}\"\n");
        files[imported] = payload;
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void VerifyBlitzRefreshMissingTemplateHandLeavesLiveRoomUntouched()
    {
        using var harness = new BlitzTransactionHarness();
        var live = harness.CreateLiveRoom();
        var template = harness.CreateTemplateRoom(includeHandContainer: false);
        harness.NextInstantiate = (_, _) => template.Room;

        var ok = harness.InvokeTryRefreshBlitzMerchant(live.Room, out var error);
        Require(!ok && !string.IsNullOrWhiteSpace(error),
            "模板缺少手部容器时，TryRefreshBlitzMerchant 必须返回失败并给出错误信息。");
        Require(harness.BindCalls == 0,
            "模板缺少手部容器时，不得提前执行 BindBlitzInventory。");
        Require(ReferenceEquals(live.Room.MerchantButton, live.Button),
            "模板缺手失败时，房间 MerchantButton 引用必须保持原节点。");
        Require(ReferenceEquals(live.Inventory.MerchantHand, live.Hand),
            "模板缺手失败时，库存 MerchantHand 引用必须保持原节点。");
        Require(ReferenceEquals(harness.GetParent(live.Button), live.SceneContainer) &&
                harness.GetIndex(live.Button) == 0 &&
                harness.GetName(live.Button) == "MerchantButton",
            "模板缺手失败时，原按钮父节点、索引与名字必须原封不动。");
        Require(ReferenceEquals(harness.GetParent(live.HandContainer!), live.Inventory) &&
                harness.GetIndex(live.HandContainer!) == 0 &&
                harness.GetName(live.HandContainer!) == "MerchantHandContainer",
            "模板缺手失败时，原手部容器父节点、索引与名字必须原封不动。");
        Require(harness.HasPurchaseSubscription(live.Button),
            "模板缺手失败时，原按钮的购买监听不得因退出树而丢失。");
        Require(!harness.FreedNodes.Contains(live.Button) &&
                !harness.FreedNodes.Contains(live.HandContainer!) &&
                harness.FreedNodes.Contains(template.Room),
            "模板缺手失败时，不得释放现场节点，且临时模板必须释放。");
    }

    private static void VerifyBlitzRefreshMidSwapFailureRestoresButtonHandAndSubscriptions()
    {
        // Case 1: 按钮已换入且 ReplaceMerchantHand 挂入新手容器后才在树内校验失败（手部 helper 自行回滚 + 外层回滚按钮）。
        using (var harness = new BlitzTransactionHarness())
        {
            var live = harness.CreateLiveRoom();
            var template = harness.CreateTemplateRoom(includeHandContainer: true);
            harness.NotInsideTree.Add(template.Hand);
            harness.NextInstantiate = (_, _) => template.Room;

            var ok = harness.InvokeTryRefreshBlitzMerchant(live.Room, out var error);
            Require(!ok && !string.IsNullOrWhiteSpace(error),
                "手部挂入后校验失败时，TryRefreshBlitzMerchant 必须返回失败。");
            Require(harness.BindCalls == 0,
                "手部校验失败时不得继续执行商品绑定。");
            Require(ReferenceEquals(live.Room.MerchantButton, live.Button) &&
                    ReferenceEquals(live.Inventory.MerchantHand, live.Hand),
                "手部挂入后失败时，按钮与手字段必须全部回到原节点。");
            Require(ReferenceEquals(harness.GetParent(live.Button), live.SceneContainer) &&
                    harness.GetIndex(live.Button) == 0 &&
                    harness.GetName(live.Button) == "MerchantButton",
                "手部挂入后失败时，原按钮父节点、索引与名字必须恢复。");
            Require(ReferenceEquals(harness.GetParent(live.HandContainer!), live.Inventory) &&
                    harness.GetIndex(live.HandContainer!) == 0 &&
                    harness.GetName(live.HandContainer!) == "MerchantHandContainer",
                "手部挂入后失败时，原手容器父节点、索引与名字必须恢复。");
            Require(harness.GetParent(template.Button) == null &&
                    harness.GetParent(template.HandContainer!) == null,
                "手部挂入后失败时，新按钮与新手容器必须从树中摘除。");
            Require(harness.HasPurchaseSubscription(live.Button) &&
                    !harness.HasPurchaseSubscription(template.Button),
                "手部挂入后失败时，原按钮购买监听必须保留且新按钮不留监听。");
            Require(harness.FreedNodes.Contains(template.Button) &&
                    harness.FreedNodes.Contains(template.HandContainer!) &&
                    harness.FreedNodes.Contains(template.Room),
                "手部挂入后失败时，替换用临时节点与模板必须被释放。");
        }

        // Case 2: 按钮和手都已挂入且修改字段后，在 BindBlitzInventory 阶段抛异常（两套都需要回滚）。
        using (var harness = new BlitzTransactionHarness())
        {
            var live = harness.CreateLiveRoom();
            var template = harness.CreateTemplateRoom(includeHandContainer: true);
            harness.NextInstantiate = (_, _) => template.Room;
            harness.ThrowOnBind = new InvalidOperationException("simulated bind failure");

            var ok = harness.InvokeTryRefreshBlitzMerchant(live.Room, out var error);
            Require(!ok && error == "simulated bind failure",
                "BindBlitzInventory 抛错时必须回滚并返回失败。");
            Require(ReferenceEquals(live.Room.MerchantButton, live.Button) &&
                    ReferenceEquals(live.Inventory.MerchantHand, live.Hand),
                "BindBlitzInventory 失败后，按钮与手引用必须恢复为原节点。");
            Require(ReferenceEquals(harness.GetParent(live.Button), live.SceneContainer) &&
                    harness.GetIndex(live.Button) == 0 &&
                    harness.GetName(live.Button) == "MerchantButton",
                "BindBlitzInventory 失败后，原按钮父节点、索引与名字必须恢复。");
            Require(ReferenceEquals(harness.GetParent(live.HandContainer!), live.Inventory) &&
                    harness.GetIndex(live.HandContainer!) == 0 &&
                    harness.GetName(live.HandContainer!) == "MerchantHandContainer",
                "BindBlitzInventory 失败后，原手容器父节点、索引与名字必须恢复。");
            Require(harness.GetParent(template.Button) == null &&
                    harness.GetParent(template.HandContainer!) == null,
                "BindBlitzInventory 失败后，新按钮与新手容器必须摘除。");
            Require(harness.HasPurchaseSubscription(live.Button) &&
                    !harness.HasPurchaseSubscription(template.Button),
                "BindBlitzInventory 失败后，购买监听必须保留在原按钮上。");
            Require(harness.FreedNodes.Contains(template.Button) &&
                    harness.FreedNodes.Contains(template.HandContainer!),
                "BindBlitzInventory 失败后，新节点必须被释放，旧节点不得被释放。");
            Require(!harness.FreedNodes.Contains(live.Button) &&
                    !harness.FreedNodes.Contains(live.HandContainer!),
                "BindBlitzInventory 失败后，原按钮与原手容器绝不能被提前 QueueFree。");
        }

        // Case 3: 成功路径验证提交顺序（BindBlitzInventory 必须在清理旧按钮/旧手之前完成）。
        using (var harness = new BlitzTransactionHarness())
        {
            var live = harness.CreateLiveRoom();
            var template = harness.CreateTemplateRoom(includeHandContainer: true);
            harness.NextInstantiate = (_, _) => template.Room;

            var ok = harness.InvokeTryRefreshBlitzMerchant(live.Room, out var error);
            Require(ok && error == null, $"正常极速换手不应失败：{error}");
            Require(ReferenceEquals(live.Room.MerchantButton, template.Button) &&
                    ReferenceEquals(live.Inventory.MerchantHand, template.Hand),
                "正常换手提交后，房间按钮与库存手部必须切换为新节点。");
            Require(harness.HasPurchaseSubscription(template.Button) &&
                    !harness.HasPurchaseSubscription(live.Button),
                "正常提交后，新按钮必须接管购买监听，旧按钮应已清理退订。");

            var bindIndex = harness.Events.FindIndex(e => e == "bind");
            var cleanupBtnIndex = harness.Events.FindIndex(e => e == "remove:liveButton");
            var cleanupHandIndex = harness.Events.FindIndex(e => e == "remove:liveHandContainer");
            Require(bindIndex >= 0 && cleanupBtnIndex > bindIndex && cleanupHandIndex > bindIndex,
                "旧按钮与旧手容器的清理必须在 BindBlitzInventory 成功提交之后发生。");
        }
    }

    private static void VerifyColdBlitzEntryEffectiveSelectionAndSamePureStdFallback(
        SkinCatalog catalog,
        string pureStdPack,
        string gamePack)
    {
        // 真实目录验证：PureStd（独立纯 PCK，HasDll=false）仅覆盖普通商人手部，在 blitz_merchant 下不含极速资产与运行时提供者。
        const string sharedHandSkel = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel";
        const string sharedHandSkelImport = "res://animations/backgrounds/merchant_room/hand/merchanthand.skel.import";
        var pureOnlyDir = Directory.CreateTempSubdirectory("sc-pure-std-only-");
        try
        {
            var isolatedPureStdPack = Path.Combine(pureOnlyDir.FullName, "PureStd.pck");
            File.Copy(pureStdPack, isolatedPureStdPack);
            using var pureCatalog = SkinCatalog.Build(gamePack, [
                new SkinModDescriptor("PureStd", "PureStd", isolatedPureStdPack, false, pureOnlyDir.FullName, HasDll: false)
            ]);
            Require(pureCatalog.SelectedOptionProvidesResource("merchant", "PureStd", sharedHandSkel),
                "PureStd 在 merchant 分组必须提供共用手部资源。");
            var blitzPureStdOption = pureCatalog.Groups.Single(g => g.Id == MerchantVariantScenes.BlitzEntryId).Options.Single(o => o.Id == "PureStd");
            var providesNativeBlitzBody = pureCatalog.SelectedOptionProvidesResource(MerchantVariantScenes.BlitzEntryId, "PureStd", MerchantVariantScenes.NativeBlitzBody);
            Require(!providesNativeBlitzBody &&
                    blitzPureStdOption.Assets.Count == 0 &&
                    !pureCatalog.ProviderUsesFullRuntime("PureStd"),
                $"PureStd 在 blitz_merchant 分组必须不含极速资产且非完整运行时提供者：provides={providesNativeBlitzBody}, assets={blitzPureStdOption.Assets.Count}, fullRt={pureCatalog.ProviderUsesFullRuntime("PureStd")}");

            var samePureStdSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["merchant"] = "PureStd",
                [MerchantVariantScenes.BlitzEntryId] = "PureStd"
            };
            var samePureStdOverlay = pureCatalog.BuildOverlay(samePureStdSelections, onlyGroups: null);
            AssertAllMatchArchive(samePureStdOverlay, OrdinaryHandImports, isolatedPureStdPack,
                "两组同选 PureStd 时，普通商店手部保持 PureStd");

            var blitzFallbackRoomOverlay = pureCatalog.BuildRuntimeResourceOverlay(
                MerchantVariantScenes.BlitzEntryId,
                SkinCatalog.BaseOptionId,
                ["res://scenes/rooms/blitz_merchant_room.tscn"],
                "test/blitz-purestd-fallback",
                includeProviderDependencies: false);
            byte[]? fallbackImport = null;
            Require(blitzFallbackRoomOverlay.SourceAliases.TryGetValue(sharedHandSkel, out var fallbackAlias) &&
                    blitzFallbackRoomOverlay.Files.TryGetValue(fallbackAlias + ".import", out fallbackImport),
                "两组同选 PureStd 时，极速组回落原版后必须具备手部隔离导入资源。");
            AssertAliasedPayloadMatchesArchiveImport(
                blitzFallbackRoomOverlay,
                fallbackImport!,
                gamePack,
                sharedHandSkelImport,
                "两组同选 PureStd 时，极速地毯手部必须取自游戏原版");
        }
        finally
        {
            try { Directory.Delete(pureOnlyDir.FullName, recursive: true); } catch { }
        }

        // 进房初始化判定矩阵 + 冷进极速商店共用换手链路。
        using var harness = new BlitzTransactionHarness();
        var live = harness.CreateLiveRoom();
        var template = harness.CreateTemplateRoom(includeHandContainer: true);

        // 1. 普通原版 + 极速运行时皮肤 -> 触发重建。
        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null, blitzSupported: true, overridesSharedHand: false);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "RtDual", provider: "RtDual", blitzSupported: true);
        Require(MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "普通原版 + 极速运行时皮肤时，冷进极速商店必须触发初始外观重建。");

        // 2. 普通皮肤 + 极速原版 -> 触发重建。
        harness.SetSelection("merchant", "RtDual", provider: "RtDual", blitzSupported: true, overridesSharedHand: true);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, SkinCatalog.BaseOptionId, provider: null, blitzSupported: true);
        Require(MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "普通皮肤 + 极速原版时，冷进极速商店也必须触发初始外观重建以隔离手部。");

        // 3. 验收 3：两组同选仅支持普通店的纯 PCK（PureStd）-> 显示 ID 相同，但极速折成原版而普通覆盖手部 -> 必须重建！
        harness.SetSelection("merchant", "PureStd", provider: null, overridesSharedHand: true);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "PureStd", provider: null, blitzSupported: false);
        Require(MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "两组同选只支持普通店的纯 PCK（PureStd）时，普通店有手部皮肤而极速实际走原版，必须触发冷进店重建。");

        // 4. 对照：普通原版 + 极速选不支持的纯 PCK（PureStd，即使被标为 runtime provider）-> 两边实际都是原版 -> 不多余重建。
        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null, overridesSharedHand: false);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "PureStd", provider: "PureStd", blitzSupported: false);
        Require(!MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "普通原版 + 极速选不支持极速的纯 PCK 时，两边实际都走原版，不应多余重建。");

        // 5. 普通原版 + 极速纯 PCK 皮肤（PureBlitzSkel）-> 触发重建。
        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null, overridesSharedHand: false);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "PureBlitzSkel", provider: null, blitzSupported: true);
        Require(MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "普通原版 + 极速纯 PCK 皮肤时，冷进极速商店必须触发初始外观重建。");

        // 6. 双原版 & 预览房间不触发重建。
        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null, overridesSharedHand: false);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, SkinCatalog.BaseOptionId, provider: null, blitzSupported: true);
        Require(!MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(live.Room),
            "普通与极速均为原版时，不应做多余的冷进店重建。");

        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null, overridesSharedHand: false);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "RtDual", provider: "RtDual", blitzSupported: true);
        var previewRoom = harness.CreateTemplateRoom(includeHandContainer: true).Room;
        MerchantRuntimeAppearance.MarkMerchantPreviewRoot(previewRoom);
        Require(!MerchantRuntimeAppearance.ShouldRefreshInitialMerchantRoom(previewRoom),
            "图鉴极速商人预览房间不得走实机进房重建链路。");

        // 7. 完整冷进店调用链通过共用 TryRefreshBlitzMerchant / ReplaceMerchantHand 替换按钮与手。
        harness.ActiveRoom = live.Room;
        harness.NextInstantiate = (groupId, scenePath) =>
        {
            Require(groupId == MerchantVariantScenes.BlitzEntryId &&
                    scenePath == MerchantRuntimeAppearance.BlitzMerchantRoomScenePath,
                $"冷进极速商店必须按 {MerchantVariantScenes.BlitzEntryId} 实例化极速场景，实际：{groupId}/{scenePath}");
            return template.Room;
        };

        AccessTools.Method(typeof(MerchantRuntimeAppearance), "CompleteInitialMerchantAppearance")
            .Invoke(null, [live.Room]);

        Require(harness.InvalidatedGroups.Contains(MerchantVariantScenes.BlitzEntryId),
            "冷进极速商店初始化重建时必须先清空 blitz_merchant 运行时缓存。");
        Require(ReferenceEquals(live.Room.MerchantButton, template.Button) &&
                ReferenceEquals(live.Inventory.MerchantHand, template.Hand),
            "冷进极速商店初始化必须通过共用换手 helper 将手部也替换为 blitz_merchant 所选结果。");
    }

    private static void VerifyBlitzInstantiationScopeResolvesSharedHandAndPreservesPrivateAndOrdinaryHands(SkinCatalog catalog)
    {
        const string sharedHandPath = "res://animations/backgrounds/merchant_room/hand/merchant_hand_skel_data.tres";
        const string sharedInventoryPath = "res://scenes/merchant/merchant_inventory.tscn";
        const string fakeHandPath = "res://animations/backgrounds/fake_merchant_room/hand/fake_merchant_hand_skel_data.tres";
        const string privateSameNamePath = "res://custom/test_skin/merchant_hand_skel_data.tres";

        Require(SkinService.IsBlitzSharedMerchantResourcePath(sharedHandPath),
            "共用商人手部规范路径应由极速实例化作用域接管。");
        Require(SkinService.IsBlitzSharedMerchantResourcePath(sharedInventoryPath),
            "共用商人地毯场景应由极速实例化作用域接管。");
        Require(!SkinService.IsBlitzSharedMerchantResourcePath(fakeHandPath),
            "假商人手部路径不得纳入极速共享路径白名单。");
        Require(!SkinService.IsBlitzSharedMerchantResourcePath(privateSameNamePath),
            "作者私有同名 merchant_hand_skel_data.tres 不得纳入共享路径白名单。");

        using var harness = new BlitzTransactionHarness();
        var blitzRoomScene = harness.CreatePackedScene();
        var blitzTemplate = harness.CreateTemplateRoom(includeHandContainer: true);
        var blitzRtDualHand = harness.CreateResource("blitz:RtDual:hand");
        var blitzRtDualInventory = harness.CreatePackedScene();
        var blitzVanillaHand = harness.CreateResource("blitz:__base__:hand");
        var ordinaryVanillaHand = harness.CreateResource("merchant:__base__:hand");
        var ordinaryRtDualHand = harness.CreateResource("merchant:RtDual:hand");
        var fakeProviderHand = harness.CreateResource("blitz:RtDual:fake-hand");
        var privateSameNameHand = harness.CreateResource("blitz:RtDual:private-same-name-hand");

        harness.EnableRealInstantiationScopeTest(
            catalog,
            blitzRoomScene,
            blitzTemplate.Room,
            preparedLookup: (groupId, selection) => (groupId, selection) switch
            {
                (MerchantVariantScenes.BlitzEntryId, "RtDual") => new Dictionary<string, Resource>(StringComparer.OrdinalIgnoreCase)
                {
                    [MerchantRuntimeAppearance.BlitzMerchantRoomScenePath] = blitzRoomScene,
                    [sharedInventoryPath] = blitzRtDualInventory,
                    [sharedHandPath] = blitzRtDualHand
                },
                (MerchantVariantScenes.BlitzEntryId, SkinCatalog.BaseOptionId) => new Dictionary<string, Resource>(StringComparer.OrdinalIgnoreCase)
                {
                    [MerchantRuntimeAppearance.BlitzMerchantRoomScenePath] = blitzRoomScene,
                    [sharedHandPath] = blitzVanillaHand
                },
                _ => throw new InvalidOperationException($"未预期的准备组合：{groupId}/{selection}")
            },
            runtimeLoaderLookup: (groupId, path) => (groupId, path) switch
            {
                ("merchant", sharedHandPath) => harness.GetActiveVisualSelection("merchant") == "RtDual"
                    ? ordinaryRtDualHand
                    : ordinaryVanillaHand,
                (MerchantVariantScenes.BlitzEntryId, fakeHandPath) => fakeProviderHand,
                (MerchantVariantScenes.BlitzEntryId, privateSameNamePath) => privateSameNameHand,
                _ => throw new InvalidOperationException($"未预期的嵌套加载：{groupId}/{path}")
            });

        // 验收 1 & 4：普通原版 + 极速选 RtDual 时，极速实例化作用域内解析到极速资源，同时保留假商人/私有同名请求。
        harness.SetSelection("merchant", SkinCatalog.BaseOptionId, provider: null);
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "RtDual", provider: "RtDual");
        var loadedHandFromBlitzGroup = (Resource?)null;
        var loadedHandFromOrdinaryGroup = (Resource?)null;
        var loadedFakeHand = (Resource?)null;
        var loadedPrivateSameNameHand = (Resource?)null;
        var node1 = SkinService.InstantiateMerchantVariantScene(
            MerchantVariantScenes.BlitzEntryId,
            MerchantRuntimeAppearance.BlitzMerchantRoomScenePath,
            vanilla: false,
            (node, usesSkin) =>
            {
                Require(usesSkin, "极速选中运行时皮肤时，prepare 回调应收到 usesSkin=true。");
                loadedHandFromBlitzGroup = SkinService.GetOrLoadRuntimeResource(
                    MerchantVariantScenes.BlitzEntryId, sharedHandPath, includeProviderDependencies: true);
                loadedHandFromOrdinaryGroup = SkinService.GetOrLoadRuntimeResource(
                    "merchant", sharedHandPath, includeProviderDependencies: true);
                loadedFakeHand = SkinService.GetOrLoadRuntimeResource(
                    MerchantVariantScenes.BlitzEntryId, fakeHandPath, includeProviderDependencies: true);
                loadedPrivateSameNameHand = SkinService.GetOrLoadRuntimeResource(
                    MerchantVariantScenes.BlitzEntryId, privateSameNamePath, includeProviderDependencies: true);
            });
        Require(ReferenceEquals(node1, blitzTemplate.Room), "InstantiateMerchantVariantScene 应返回实例化节点。");
        Require(ReferenceEquals(loadedHandFromBlitzGroup, blitzRtDualHand),
            "验收 1：作者回调以 blitz_merchant 请求共用手部时必须命中本次极速选择资源。");
        Require(ReferenceEquals(loadedHandFromOrdinaryGroup, blitzRtDualHand),
            "验收 1：极速实例化期间以 merchant 请求共用手部也必须局部隔离到本次极速选择资源。");
        Require(ReferenceEquals(loadedFakeHand, fakeProviderHand),
            "极速实例化期间作者主动请求假商人手部路径时，必须保留精确请求。");
        Require(ReferenceEquals(loadedPrivateSameNameHand, privateSameNameHand),
            "验收 4：作者主动请求私有同名 merchant_hand_skel_data.tres 时，不得被共享路径覆写。");
        Require(harness.RuntimeLoadCalls.All(c => !string.Equals(c.Path, sharedHandPath, StringComparison.OrdinalIgnoreCase)),
            "极速实例化期间命中作用域共用手部时，不得触发额外的 LoadRuntimeResources 重加载。");

        // 验收 2 & 5：普通选 RtDual + 极速原版（vanilla=true 不跑 skinner，作用域给极速原版），离开后普通商人仍拿自己的 RtDual 手。
        harness.SetSelection("merchant", "RtDual", provider: "RtDual");
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, SkinCatalog.BaseOptionId, provider: null);
        var loadedVanillaHandInsideBlitz = (Resource?)null;
        SkinService.InstantiateMerchantVariantScene(
            MerchantVariantScenes.BlitzEntryId,
            MerchantRuntimeAppearance.BlitzMerchantRoomScenePath,
            vanilla: true,
            (_, usesSkin) =>
            {
                Require(!usesSkin, "验收 2：极速为原版时 usesSkin 必须为 false，不执行作者 skinner。");
                loadedVanillaHandInsideBlitz = SkinService.GetOrLoadRuntimeResource(
                    MerchantVariantScenes.BlitzEntryId, sharedHandPath, includeProviderDependencies: true);
            });
        Require(ReferenceEquals(loadedVanillaHandInsideBlitz, blitzVanillaHand),
            "验收 2：普通选皮肤而极速选原版时，极速实例化内手部必须取原版而非普通商人的皮肤。");

        var ordinaryHandAfterExit = SkinService.GetOrLoadRuntimeResource(
            "merchant", sharedHandPath, includeProviderDependencies: true);
        Require(ReferenceEquals(ordinaryHandAfterExit, ordinaryRtDualHand),
            "验收 5：离开极速实例化后，普通商人必须继续拿到自己的 RtDual 手部。");

        // 验收 5（异常退出路径）：prepare 抛异常时也必须弹出作用域，绝不污染后续普通商人加载。
        harness.RuntimeLoadCalls.Clear();
        harness.SetSelection(MerchantVariantScenes.BlitzEntryId, "RtDual", provider: "RtDual");
        var threw = false;
        try
        {
            SkinService.InstantiateMerchantVariantScene(
                MerchantVariantScenes.BlitzEntryId,
                MerchantRuntimeAppearance.BlitzMerchantRoomScenePath,
                vanilla: false,
                (_, _) => throw new InvalidOperationException("simulated skinner failure"));
        }
        catch (InvalidOperationException ex) when (ex.Message == "simulated skinner failure")
        {
            threw = true;
        }
        Require(threw, "prepare 抛异常时应向外传播。");
        Require(harness.ActiveScopeDepth == 0, "prepare 异常退出后，实例化作用域栈必须已弹出归零。");
        Require(harness.FreedNodes.Contains(blitzTemplate.Room), "prepare 异常退出后，临时实例节点必须被释放。");
        harness.ClearRuntimeResourceCacheEntries();
        var ordinaryHandAfterException = SkinService.GetOrLoadRuntimeResource(
            "merchant", sharedHandPath, includeProviderDependencies: true);
        Require(ReferenceEquals(ordinaryHandAfterException, ordinaryRtDualHand),
            "验收 5：极速实例化异常退出后，普通商人仍必须拿到自己的 RtDual 手部。");
    }

    private sealed class BlitzTransactionHarness : IDisposable
    {
        private static BlitzTransactionHarness? _current;
        private readonly Harmony _harmony;
        private readonly Dictionary<Node, Node?> _parents = [];
        private readonly Dictionary<Node, List<Node>> _children = [];
        private readonly Dictionary<Node, string> _names = [];
        private readonly Dictionary<string, Node> _namedChildren = [];
        private readonly Dictionary<Node, Dictionary<string, Node>> _uniqueNodes = [];
        private readonly Dictionary<Node2D, Resource?> _skeletons = [];
        private readonly Dictionary<Resource, string> _resourcePaths = [];
        private readonly Dictionary<NClickableControl, bool> _enabledStates = [];
        private readonly ConditionalWeakTable<StringName, string> _stringNames = new();
        private readonly ConditionalWeakTable<NodePath, string> _nodePaths = new();
        private readonly HashSet<NMerchantButton> _purchaseSubscriptions = [];
        private readonly Dictionary<string, string?> _providers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _selections = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _blitzSupported = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _ordinarySharedHandOverride = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<Node> _previewRoots = [];
        private readonly HashSet<Node> _liveTrackedNodes = [];
        private readonly Dictionary<string, Resource>? _savedRuntimeCache;
        private Func<string, string, IReadOnlyDictionary<string, Resource>>? _preparedLookup;
        private Func<string, string, Resource>? _runtimeLoaderLookup;
        private SkinCatalog? _scopeCatalog;
        private PackedScene? _sceneToInstantiate;
        private Node? _instantiatedRoomNode;
        private Node? _liveButton;
        private Node? _liveHandContainer;

        internal HashSet<Node> NotInsideTree { get; } = [];
        internal HashSet<Node> FreedNodes { get; } = [];
        internal List<string> Events { get; } = [];
        internal List<string> InvalidatedGroups { get; } = [];
        internal List<(string GroupId, string Path)> RuntimeLoadCalls { get; } = [];
        internal NMerchantRoom? ActiveRoom { get; set; }
        internal Func<string, string, Node>? NextInstantiate { get; set; }
        internal Exception? ThrowOnBind { get; set; }
        internal int BindCalls { get; private set; }
        internal int ActiveScopeDepth =>
            ((System.Collections.ICollection)AccessTools.Field(typeof(SkinService), "ActiveMerchantVariantInstantiations")!.GetValue(null)!).Count;

        internal sealed record RoomNodes(
            NMerchantRoom Room,
            Node SceneContainer,
            NMerchantButton Button,
            NMerchantInventory Inventory,
            Node2D? HandContainer,
            NMerchantHand Hand);

        internal BlitzTransactionHarness()
        {
            _current = this;
            _harmony = new Harmony("sc.tests.blitz-transaction." + Guid.NewGuid().ToString("N"));
            var cache = (Dictionary<string, Resource>)AccessTools.Field(typeof(SkinService), "RuntimeResourceCache")!.GetValue(null)!;
            _savedRuntimeCache = new Dictionary<string, Resource>(cache, StringComparer.Ordinal);
            cache.Clear();
            PatchAll();
        }

        public void Dispose()
        {
            _harmony.UnpatchAll(_harmony.Id);
            if (_savedRuntimeCache != null)
            {
                var cache = (Dictionary<string, Resource>)AccessTools.Field(typeof(SkinService), "RuntimeResourceCache")!.GetValue(null)!;
                cache.Clear();
                foreach (var pair in _savedRuntimeCache)
                {
                    cache[pair.Key] = pair.Value;
                }
            }

            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }
        }

        internal void ClearRuntimeResourceCacheEntries()
        {
            var cache = (Dictionary<string, Resource>)AccessTools.Field(typeof(SkinService), "RuntimeResourceCache")!.GetValue(null)!;
            cache.Clear();
        }

        internal void SetSelection(
            string groupId,
            string selection,
            string? provider,
            bool blitzSupported = true,
            bool overridesSharedHand = false)
        {
            _selections[groupId] = selection;
            _providers[groupId] = provider;
            _blitzSupported[groupId] = blitzSupported;
            _ordinarySharedHandOverride[groupId] = overridesSharedHand;
        }

        internal string GetActiveVisualSelection(string groupId) =>
            _selections.GetValueOrDefault(groupId, SkinCatalog.BaseOptionId);

        internal PackedScene CreatePackedScene() => Bare<PackedScene>();

        internal void EnableRealInstantiationScopeTest(
            SkinCatalog catalog,
            PackedScene sceneToInstantiate,
            Node instantiatedRoomNode,
            Func<string, string, IReadOnlyDictionary<string, Resource>> preparedLookup,
            Func<string, string, Resource> runtimeLoaderLookup)
        {
            _scopeCatalog = catalog;
            _sceneToInstantiate = sceneToInstantiate;
            _instantiatedRoomNode = instantiatedRoomNode;
            _preparedLookup = preparedLookup;
            _runtimeLoaderLookup = runtimeLoaderLookup;

            void Prefix(MethodBase? target, string name)
            {
                if (target != null)
                    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(BlitzTransactionHarness), name));
            }

            Prefix(AccessTools.PropertyGetter(typeof(SkinService), nameof(SkinService.Catalog)), nameof(MockGetCatalog));
            Prefix(AccessTools.Method(typeof(SkinService), "GetVisualSelection"), nameof(MockGetVisualSelection));
            Prefix(AccessTools.Method(typeof(SkinService), "ResolveUsableVisualSelection"), nameof(MockResolveUsableSelection));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.CaptureCharacterAppearance)), nameof(MockCaptureIdentity));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceIdentity), nameof(CharacterAppearanceIdentity.Bind)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterPackPrefetch), nameof(CharacterPackPrefetch.HoldForeground)), nameof(MockHoldForeground));
            Prefix(AccessTools.Method(typeof(SkinService), "GetOrPrepareRuntimeOverlay"), nameof(MockGetOrPrepareRuntimeOverlay));
            Prefix(AccessTools.Method(typeof(SkinService), "TryGetRuntimeResourceBundle"), nameof(MockTryGetRuntimeResourceBundle));
            Prefix(AccessTools.Method(typeof(SkinService), "GetActiveParentResourceSelections"), nameof(MockGetActiveParentSelections));
            Prefix(AccessTools.Method(typeof(RenderingServer), nameof(RenderingServer.GetRenderingInfo)), nameof(MockRenderingInfo));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.LoadRuntimeResources)), nameof(MockLoadRuntimeResources));
            Prefix(typeof(PackedScene).GetMethod(nameof(PackedScene.Instantiate), 0, [typeof(PackedScene.GenEditState)]), nameof(MockPackedSceneInstantiate));
        }

        internal Resource CreateResource(string path)
        {
            var res = Bare<Resource>();
            _resourcePaths[res] = path;
            return res;
        }

        internal void SetSkeletonData(Node2D sprite, Resource? res) => _skeletons[sprite] = res;
        internal Resource? GetSkeletonData(Node2D sprite) => _skeletons.GetValueOrDefault(sprite);
        internal Node? GetParent(Node node) => _parents.GetValueOrDefault(node);
        internal int GetIndex(Node node) =>
            _parents.TryGetValue(node, out var parent) && parent != null && _children.TryGetValue(parent, out var list)
                ? list.IndexOf(node)
                : -1;
        internal string GetName(Node node) => _names.GetValueOrDefault(node, string.Empty);
        internal bool HasPurchaseSubscription(NMerchantButton button) => _purchaseSubscriptions.Contains(button);

        internal RoomNodes CreateLiveRoom()
        {
            var roomType = typeof(NMerchantRoom).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NBlitzMerchantRoom", true)!;
            var buttonType = typeof(NMerchantRoom).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NBlitzMerchantButton", true)!;
            var room = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
            GC.SuppressFinalize(room);
            var sceneContainer = Bare<Node>();
            var button = (NMerchantButton)RuntimeHelpers.GetUninitializedObject(buttonType);
            GC.SuppressFinalize(button);
            var inventory = Bare<NMerchantInventory>();
            var handContainer = Bare<Node2D>();
            var hand = Bare<NMerchantHand>();
            var model = (MerchantInventory)RuntimeHelpers.GetUninitializedObject(typeof(MerchantInventory));

            RegisterNode(room, null, "BlitzMerchantRoom");
            RegisterNode(sceneContainer, room, "SceneContainer");
            RegisterNode(button, sceneContainer, "MerchantButton");
            RegisterNode(inventory, room, "Inventory");
            RegisterNode(handContainer, inventory, "MerchantHandContainer");
            RegisterNode(hand, handContainer, "MerchantHand");

            _uniqueNodes[button] = new(StringComparer.Ordinal)
            {
                ["MerchantVisual"] = Bare<Node2D>(),
                ["MerchantSelectionReticle"] = Bare<Node2D>()
            };

            MerchantRuntimeAppearance.ResolveMerchantButtonField(room)!.SetValue(room, button);
            AccessTools.Field(typeof(NMerchantRoom), "<Inventory>k__BackingField")!.SetValue(room, inventory);
            AccessTools.Field(typeof(NMerchantInventory), "<Inventory>k__BackingField")!.SetValue(inventory, model);
            AccessTools.Field(typeof(NMerchantInventory), "<MerchantHand>k__BackingField")!.SetValue(inventory, hand);
            _enabledStates[button] = true;

            _purchaseSubscriptions.Add(button);
            _liveButton = button;
            _liveHandContainer = handContainer;
            _liveTrackedNodes.Add(button);
            _liveTrackedNodes.Add(handContainer);

            return new(room, sceneContainer, button, inventory, handContainer, hand);
        }

        internal RoomNodes CreateTemplateRoom(bool includeHandContainer)
        {
            var roomType = typeof(NMerchantRoom).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NBlitzMerchantRoom", true)!;
            var buttonType = typeof(NMerchantRoom).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NBlitzMerchantButton", true)!;
            var room = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
            GC.SuppressFinalize(room);
            var sceneContainer = Bare<Node>();
            var button = (NMerchantButton)RuntimeHelpers.GetUninitializedObject(buttonType);
            GC.SuppressFinalize(button);
            var inventory = Bare<NMerchantInventory>();
            var handContainer = includeHandContainer ? Bare<Node2D>() : null;
            var hand = Bare<NMerchantHand>();

            RegisterNode(room, null, "BlitzMerchantRoomTemplate");
            RegisterNode(sceneContainer, room, "SceneContainer");
            RegisterNode(button, sceneContainer, "MerchantButton");
            RegisterNode(inventory, room, "Inventory");
            if (handContainer != null)
            {
                RegisterNode(handContainer, inventory, "MerchantHandContainer");
                RegisterNode(hand, handContainer, "MerchantHand");
            }

            _uniqueNodes[button] = new(StringComparer.Ordinal)
            {
                ["MerchantVisual"] = Bare<Node2D>(),
                ["MerchantSelectionReticle"] = Bare<Node2D>()
            };

            return new(room, sceneContainer, button, inventory, handContainer, hand);
        }

        internal bool InvokeTryRefreshBlitzMerchant(NMerchantRoom room, out string? error)
        {
            var method = AccessTools.Method(typeof(MerchantRuntimeAppearance), "TryRefreshBlitzMerchant");
            object?[] args = [room, null];
            var result = (bool)method.Invoke(null, args)!;
            error = (string?)args[1];
            return result;
        }

        private void RegisterNode(Node node, Node? parent, string name)
        {
            _names[node] = name;
            _parents[node] = parent;
            if (!_children.ContainsKey(node))
            {
                _children[node] = [];
            }

            if (parent != null)
            {
                if (!_children.TryGetValue(parent, out var list))
                {
                    list = [];
                    _children[parent] = list;
                }

                list.Add(node);
            }
        }

        private static T Bare<T>() where T : class
        {
            var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(obj);
            return obj;
        }

        private void PatchAll()
        {
            void Prefix(MethodBase? target, string name)
            {
                if (target != null)
                    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(BlitzTransactionHarness), name));
            }

            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)), nameof(MockIsInstanceValid));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Free)), nameof(MockFree));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)), nameof(MockQueueFree));
            Prefix(typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0), nameof(MockGetParent));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.AddChild)), nameof(MockAddChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild)), nameof(MockRemoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.MoveChild)), nameof(MockMoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.GetIndex)), nameof(MockGetIndex));
            Prefix(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)), nameof(MockGetName));
            Prefix(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name)), nameof(MockSetName));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.IsInsideTree)), nameof(MockIsInsideTree));
            Prefix(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)]), nameof(MockGetNodeOrNull));
            var genericGetNode = typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetNodeOrNull) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            foreach (var t in new[] { typeof(Node), typeof(NMerchantButton), typeof(NMerchantInventory), typeof(Node2D) })
            {
                Prefix(genericGetNode.MakeGenericMethod(t), nameof(MockGetNodeOrNull));
            }
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.FindChild)), nameof(MockFindChild));
            Prefix(AccessTools.Method(typeof(Control), nameof(Control.HasFocus)), nameof(MockFalse));
            Prefix(AccessTools.Method(typeof(Control), nameof(Control.GrabFocus)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NClickableControl), nameof(NClickableControl.IsEnabled)), nameof(MockButtonIsEnabled));
            Prefix(AccessTools.Method(typeof(NClickableControl), nameof(NClickableControl.SetEnabled)), nameof(MockButtonSetEnabled));
            Prefix(AccessTools.Method(typeof(Callable), nameof(Callable.From), [typeof(Action<NMerchantButton>)], [typeof(NMerchantButton)]), nameof(MockCallableFromButton));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Connect)), nameof(MockConnect));
            Prefix(AccessTools.Constructor(typeof(StringName), [typeof(string)]), nameof(MockStringNameCtor));
            Prefix(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]), nameof(MockStringNameImplicit));
            Prefix(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)), nameof(MockStringNameToString));
            Prefix(AccessTools.Constructor(typeof(NodePath), [typeof(string)]), nameof(MockNodePathCtor));
            Prefix(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]), nameof(MockNodePathImplicit));
            Prefix(AccessTools.PropertyGetter(typeof(Resource), nameof(Resource.ResourcePath)), nameof(MockResourcePath));

            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), "EnumerateNodeTree"), nameof(MockEnumerateNodeTree));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), "SetOwnerRecursive"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), "CopyCanvasItemVisualState"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), nameof(MerchantRuntimeAppearance.MarkMerchantPreviewRoot)), nameof(MockMarkPreviewRoot));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), nameof(MerchantRuntimeAppearance.IsMerchantPreviewRoot)), nameof(MockIsPreviewRoot));
            Prefix(AccessTools.Method(typeof(MerchantVariantScenes), nameof(MerchantVariantScenes.IsSelectionSupported)), nameof(MockIsSelectionSupported));
            Prefix(AccessTools.Method(typeof(MerchantVariantScenes), nameof(MerchantVariantScenes.Instantiate)), nameof(MockInstantiate));
            Prefix(AccessTools.Method(typeof(MerchantVariantScenes), nameof(MerchantVariantScenes.BindBlitzInventory)), nameof(MockBindBlitzInventory));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetSelectedFullRuntimeProvider)), nameof(MockGetFullProvider));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetSelectedRuntimeProvider)), nameof(MockGetProvider));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetDisplayedSelection)), nameof(MockGetVisualSelection));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.SelectedSkinProvidesResource)), nameof(MockSelectedSkinProvidesResource));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.InvalidateRuntimeResourceCache)), nameof(MockInvalidateCache));
            Prefix(AccessTools.PropertyGetter(typeof(NMerchantRoom), nameof(NMerchantRoom.Instance)), nameof(MockMerchantRoomInstance));
        }

        private Node? FindChildRecursive(Node root, string name)
        {
            if (_children.TryGetValue(root, out var list))
            {
                foreach (var child in list)
                {
                    if (_names.TryGetValue(child, out var childName) &&
                        string.Equals(childName, name, StringComparison.Ordinal))
                    {
                        return child;
                    }

                    var nested = FindChildRecursive(child, name);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        private Node? ResolvePath(Node root, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path[0] == '%')
            {
                var key = path[1..];
                return _uniqueNodes.TryGetValue(root, out var map) ? map.GetValueOrDefault(key) : null;
            }

            var current = root;
            foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!_children.TryGetValue(current, out var list)) return null;
                var next = list.FirstOrDefault(c => string.Equals(_names.GetValueOrDefault(c), segment, StringComparison.Ordinal));
                if (next == null) return null;
                current = next;
            }

            return current;
        }

        private IEnumerable<Node> Enumerate(Node root)
        {
            yield return root;
            if (_children.TryGetValue(root, out var list))
            {
                foreach (var child in list.ToArray())
                {
                    foreach (var d in Enumerate(child))
                    {
                        yield return d;
                    }
                }
            }
        }

        private static bool MockVoid() => false;
        private static bool MockFalse(ref bool __result) { __result = false; return false; }
        private static bool MockIsInstanceValid(GodotObject? __0, ref bool __result)
        {
            __result = __0 != null && (_current == null || !(__0 is Node n && _current.FreedNodes.Contains(n)));
            return false;
        }

        private static bool MockFree(GodotObject __instance)
        {
            if (_current != null && __instance is Node n) _current.FreedNodes.Add(n);
            return false;
        }

        private static bool MockQueueFree(Node __instance)
        {
            if (_current != null) _current.FreedNodes.Add(__instance);
            return false;
        }

        private static bool MockGetParent(Node __instance, ref Node? __result)
        {
            __result = _current?._parents.GetValueOrDefault(__instance);
            return false;
        }

        private static bool MockAddChild(Node __instance, Node node)
        {
            var h = _current!;
            if (!h._children.TryGetValue(__instance, out var list))
            {
                list = [];
                h._children[__instance] = list;
            }

            if (!list.Contains(node)) list.Add(node);
            h._parents[node] = __instance;
            return false;
        }

        private static bool MockRemoveChild(Node __instance, Node node)
        {
            var h = _current!;
            if (h._children.TryGetValue(__instance, out var list))
            {
                list.Remove(node);
            }

            h._parents[node] = null;
            if (node is NMerchantButton btn)
            {
                // 模拟原生 NBlitzMerchantButton._ExitTree -> Teardown 退订购买事件。
                h._purchaseSubscriptions.Remove(btn);
            }

            if (ReferenceEquals(node, h._liveButton)) h.Events.Add("remove:liveButton");
            if (ReferenceEquals(node, h._liveHandContainer)) h.Events.Add("remove:liveHandContainer");
            return false;
        }

        private static bool MockMoveChild(Node __instance, Node __0, int __1)
        {
            var h = _current!;
            if (h._children.TryGetValue(__instance, out var list) && list.Remove(__0))
            {
                var clamped = Math.Clamp(__1, 0, list.Count);
                list.Insert(clamped, __0);
            }

            return false;
        }

        private static bool MockGetIndex(Node __instance, ref int __result)
        {
            __result = _current!.GetIndex(__instance);
            return false;
        }

        private static bool MockGetName(Node __instance, ref StringName __result)
        {
            var name = _current!._names.GetValueOrDefault(__instance, string.Empty);
            var sn = Bare<StringName>();
            _current._stringNames.AddOrUpdate(sn, name);
            __result = sn;
            return false;
        }

        private static bool MockSetName(Node __instance, StringName value)
        {
            var h = _current!;
            var text = h._stringNames.TryGetValue(value, out var s) ? s : string.Empty;
            h._names[__instance] = text;
            return false;
        }

        private static bool MockIsInsideTree(Node __instance, ref bool __result)
        {
            __result = _current == null || !_current.NotInsideTree.Contains(__instance);
            return false;
        }

        private static bool MockGetNodeOrNull(Node __instance, NodePath __0, ref Node? __result)
        {
            var h = _current!;
            var raw = h._nodePaths.TryGetValue(__0, out var p) ? p : string.Empty;
            __result = h.ResolvePath(__instance, raw);
            return false;
        }

        private static bool MockFindChild(Node __instance, string __0, ref Node? __result)
        {
            __result = _current!.FindChildRecursive(__instance, __0);
            return false;
        }

        private static bool MockButtonIsEnabled(NClickableControl __instance, ref bool __result)
        {
            __result = _current!._enabledStates.GetValueOrDefault(__instance, true);
            return false;
        }

        private static bool MockButtonSetEnabled(NClickableControl __instance, bool __0)
        {
            _current!._enabledStates[__instance] = __0;
            return false;
        }

        private static bool MockCallableFromButton(ref Callable __result)
        {
            __result = default;
            return false;
        }

        private static bool MockConnect(ref Error __result)
        {
            __result = Error.Ok;
            return false;
        }

        private static bool MockStringNameCtor(StringName __instance, string __0)
        {
            _current?._stringNames.AddOrUpdate(__instance, __0);
            return false;
        }

        private static bool MockStringNameImplicit(string __0, ref StringName __result)
        {
            var sn = Bare<StringName>();
            _current?._stringNames.AddOrUpdate(sn, __0);
            __result = sn;
            return false;
        }

        private static bool MockStringNameToString(StringName __instance, ref string __result)
        {
            __result = _current != null && _current._stringNames.TryGetValue(__instance, out var s) ? s : string.Empty;
            return false;
        }

        private static bool MockNodePathCtor(NodePath __instance, string __0)
        {
            _current?._nodePaths.AddOrUpdate(__instance, __0);
            return false;
        }

        private static bool MockNodePathImplicit(string __0, ref NodePath __result)
        {
            var np = Bare<NodePath>();
            _current?._nodePaths.AddOrUpdate(np, __0);
            __result = np;
            return false;
        }

        private static bool MockResourcePath(Resource __instance, ref string __result)
        {
            __result = _current != null && _current._resourcePaths.TryGetValue(__instance, out var p) ? p : string.Empty;
            return false;
        }

        private static bool MockEnumerateNodeTree(Node root, ref IEnumerable<Node> __result)
        {
            __result = _current!.Enumerate(root);
            return false;
        }

        private static bool MockTryGetSkeletonData(Node2D sprite, ref Resource? __result)
        {
            __result = _current!._skeletons.GetValueOrDefault(sprite);
            return false;
        }

        private static bool MockSetSkeletonData(Node2D sprite, Resource resource)
        {
            _current!._skeletons[sprite] = resource;
            return false;
        }

        private static bool MockInstantiate(string groupId, string scenePath, ref Node __result)
        {
            var h = _current!;
            if (h.NextInstantiate != null)
            {
                __result = h.NextInstantiate(groupId, scenePath);
                return false;
            }

            return true;
        }

        private static bool MockBindBlitzInventory(NMerchantButton button, MerchantInventory inventory)
        {
            var h = _current!;
            h.BindCalls++;
            h.Events.Add("bind");
            h._purchaseSubscriptions.Add(button);
            if (h.ThrowOnBind != null)
            {
                throw h.ThrowOnBind;
            }

            return false;
        }

        private static bool MockGetFullProvider(ref string? __result)
        {
            __result = null;
            return false;
        }

        private static bool MockGetProvider(string groupId, ref string? __result)
        {
            var h = _current!;
            if (h._providers.TryGetValue(groupId, out var provider))
            {
                __result = provider;
                return false;
            }

            __result = null;
            return false;
        }

        private static bool MockGetVisualSelection(string groupId, ref string __result)
        {
            var h = _current!;
            __result = h._selections.GetValueOrDefault(groupId, SkinCatalog.BaseOptionId);
            return false;
        }

        private static bool MockInvalidateCache(string groupId)
        {
            _current?.InvalidatedGroups.Add(groupId);
            return false;
        }

        private static bool MockMerchantRoomInstance(ref NMerchantRoom? __result)
        {
            __result = _current?.ActiveRoom;
            return false;
        }

        private static bool MockMarkPreviewRoot(Node __0)
        {
            _current?._previewRoots.Add(__0);
            return false;
        }

        private static bool MockIsPreviewRoot(Node __0, ref bool __result)
        {
            __result = _current != null && _current._previewRoots.Contains(__0);
            return false;
        }

        private static bool MockIsSelectionSupported(string groupId, bool blitz, out Assembly? providerAssembly, ref bool __result)
        {
            providerAssembly = null;
            var h = _current!;
            __result = !blitz || h._blitzSupported.GetValueOrDefault(groupId, true);
            return false;
        }

        private static bool MockSelectedSkinProvidesResource(string groupId, string resourcePath, ref bool __result)
        {
            __result = _current!._ordinarySharedHandOverride.GetValueOrDefault(groupId, false);
            return false;
        }

        private static bool MockCaptureIdentity(string group, ref CharacterAppearanceIdentity __result)
        {
            var sel = _current!.GetActiveVisualSelection(group);
            __result = new CharacterAppearanceIdentity(group, sel, $"{group}::{sel}");
            return false;
        }

        private sealed class NoopLease : IDisposable
        {
            public void Dispose() { }
        }

        private static bool MockHoldForeground(ref IDisposable __result)
        {
            __result = new NoopLease();
            return false;
        }

        private static bool MockGetCatalog(ref SkinCatalog? __result)
        {
            __result = _current!._scopeCatalog;
            return false;
        }

        private static bool MockResolveUsableSelection(string selection, ref string __result)
        {
            __result = selection;
            return false;
        }

        private static bool MockGetOrPrepareRuntimeOverlay(
            string groupId,
            string selection,
            ref object __result)
        {
            var overlayType = typeof(SkinService).GetNestedType("PreparedRuntimeOverlay", BindingFlags.NonPublic)!;
            var emptyDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var emptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var emptyLongs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            __result = Activator.CreateInstance(
                overlayType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                [
                    $"{groupId}\n{selection}",
                    "test/053",
                    null,
                    emptyDict,
                    emptySet,
                    emptySet,
                    0,
                    0L,
                    0L,
                    false,
                    Array.Empty<string>(),
                    emptyLongs,
                    false
                ],
                null)!;
            return false;
        }

        private static bool MockTryGetRuntimeResourceBundle(
            string key,
            out Dictionary<string, Resource> resources,
            ref bool __result)
        {
            var parts = key.Split('\n');
            resources = new Dictionary<string, Resource>(
                _current!._preparedLookup!(parts[0], parts[1]),
                StringComparer.OrdinalIgnoreCase);
            __result = true;
            return false;
        }

        private static bool MockGetActiveParentSelections(
            out bool hasParentScope,
            ref IReadOnlyDictionary<string, string> __result)
        {
            hasParentScope = false;
            __result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return false;
        }

        private static bool MockRenderingInfo(ref ulong __result)
        {
            __result = 0UL;
            return false;
        }

        private static bool MockLoadRuntimeResources(
            string groupId,
            IReadOnlyCollection<string> resourcePaths,
            bool includeProviderDependencies,
            ref IReadOnlyDictionary<string, Resource> __result)
        {
            var h = _current!;
            var dict = new Dictionary<string, Resource>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in resourcePaths)
            {
                h.RuntimeLoadCalls.Add((groupId, p));
                dict[p] = h._runtimeLoaderLookup!(groupId, p);
            }

            __result = dict;
            return false;
        }

        private static bool MockPackedSceneInstantiate(PackedScene __instance, ref Node __result)
        {
            var h = _current!;
            if (ReferenceEquals(__instance, h._sceneToInstantiate) && h._instantiatedRoomNode != null)
            {
                __result = h._instantiatedRoomNode;
                return false;
            }

            return true;
        }
    }
}
