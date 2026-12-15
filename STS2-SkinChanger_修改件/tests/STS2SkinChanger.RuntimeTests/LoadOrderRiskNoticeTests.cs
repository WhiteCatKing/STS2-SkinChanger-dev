using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Core.Features.Card;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui.EmperorCrabCompat;
using STS2SkinChanger.Ui.LoadOrderWarning;

internal static class LoadOrderRiskNoticeTests
{
    internal static void Run()
    {
        CheckCardPatchRiskDetection();
        CheckModAssemblyFieldFallback();
        CheckSharedGameAssetRiskDetection();
        CheckExternalLoadOrderManagerDetection();
        CheckPromptPlanMatrix();
        CheckLocalizationCoverage();
        Console.WriteLine("Load order risk notice passed: card patch & shared asset risk detection, LoadOrderManager handling and 15-language texts.");
    }

    private static void CheckCardPatchRiskDetection()
    {
        var ncardEnterTree = AccessTools.Method(typeof(NCard), nameof(NCard._EnterTree)) ??
                             throw new InvalidOperationException("找不到 NCard._EnterTree。");
        var ncardUpdateVisuals = AccessTools.Method(typeof(NCard), "UpdateVisuals") ??
                                 throw new InvalidOperationException("找不到 NCard.UpdateVisuals。");
        var cardPortraitPath = AccessTools.PropertyGetter(typeof(CardModel), "PortraitPath") ??
                               throw new InvalidOperationException("找不到 CardModel.PortraitPath getter。");
        var unrelatedMethod = AccessTools.Method(typeof(LoadOrderRiskNoticeTests), nameof(UnrelatedTarget))!;

        Require(LoadOrderRiskDetector.IsRiskyCardPatchTarget(ncardEnterTree) &&
                LoadOrderRiskDetector.IsRiskyCardPatchTarget(ncardUpdateVisuals) &&
                LoadOrderRiskDetector.IsRiskyCardPatchTarget(cardPortraitPath) &&
                !LoadOrderRiskDetector.IsRiskyCardPatchTarget(unrelatedMethod),
            "危险补丁目标判定应命中 NCard 卡面方法与 CardModel 卡图 getter，不误判无关方法。");

        const string harmonyOwner = "Tests.RiskyCardMod";
        var harmony = new Harmony(harmonyOwner);
        try
        {
            harmony.Patch(
                ncardEnterTree,
                postfix: new HarmonyMethod(typeof(LoadOrderRiskNoticeTests), nameof(NoopNCardPostfix)));
            var patched = Harmony.GetAllPatchedMethods()
                .Select(target => (target, (Patches?)Harmony.GetPatchInfo(target)))
                .ToArray();

            Require(LoadOrderRiskDetector.HasCardPatchRisk(typeof(LoadOrderRiskNoticeTests).Assembly, "OtherId", patched),
                "按程序集应检测到 NCard._EnterTree 的危险补丁（原因 a）。");
            Require(LoadOrderRiskDetector.HasCardPatchRisk(null, harmonyOwner, patched),
                "按 Harmony owner 应检测到 NCard._EnterTree 的危险补丁（原因 a）。");
            Require(!LoadOrderRiskDetector.HasCardPatchRisk(typeof(string).Assembly, "Tests.SafeMod", patched),
                "未给 NCard/CardModel 打补丁的提供者不应触发原因 a。");

            harmony.UnpatchAll(harmonyOwner);
            harmony.Patch(
                cardPortraitPath,
                postfix: new HarmonyMethod(typeof(LoadOrderRiskNoticeTests), nameof(NoopPortraitPathPostfix)));
            patched = Harmony.GetAllPatchedMethods()
                .Select(target => (target, (Patches?)Harmony.GetPatchInfo(target)))
                .ToArray();
            Require(LoadOrderRiskDetector.HasCardPatchRisk(null, harmonyOwner, patched),
                "给 CardModel.PortraitPath 打补丁也必须触发原因 a。");
        }
        finally
        {
            harmony.UnpatchAll(harmonyOwner);
        }
    }

    private sealed class StubBetaModShape
    {
        public List<Assembly> assemblies = [];
    }

    private sealed class StubFormalModShape
    {
        public Assembly? assembly;
    }

    private sealed class StubEmptyAssembliesFallbackShape
    {
        public List<Assembly> assemblies = [];
        public Assembly? assembly;
    }

    private static void CheckModAssemblyFieldFallback()
    {
        var selfAssembly = typeof(LoadOrderRiskNoticeTests).Assembly;
        var extraAssembly = typeof(string).Assembly;

        // 1. 两种 Mod 字段形态必须在同一进程内都被覆盖：测试版 assemblies 多元素、正式版 assembly 单元素、空列表回退单元素。
        var betaStub = new StubBetaModShape { assemblies = [extraAssembly, selfAssembly] };
        var betaResolved = ModAssemblyLookup.GetAssembliesFromObject(betaStub);
        Require(betaResolved.Count == 2 &&
                ReferenceEquals(betaResolved[0], extraAssembly) &&
                ReferenceEquals(betaResolved[1], selfAssembly),
            "测试版 Mod.assemblies 多程序集形态必须完整保留全部已加载程序集。");

        var formalStub = new StubFormalModShape { assembly = selfAssembly };
        var formalResolved = ModAssemblyLookup.GetAssembliesFromObject(formalStub);
        Require(formalResolved.Count == 1 && ReferenceEquals(formalResolved[0], selfAssembly),
            "正式版 Mod.assembly 单字段形态必须成功返回目标程序集。");

        var fallbackStub = new StubEmptyAssembliesFallbackShape { assemblies = [], assembly = selfAssembly };
        var fallbackResolved = ModAssemblyLookup.GetAssembliesFromObject(fallbackStub);
        Require(fallbackResolved.Count == 1 && ReferenceEquals(fallbackResolved[0], selfAssembly),
            "Mod.assemblies 为空时必须自动回退到 Mod.assembly。");

        // 2. 真实 MegaCrit.Sts2.Core.Modding.Mod 实例对三处调用方做端到端验证。
        var mod = MakeMod("MultiAssemblyTestMod", "多程序集测试显示名");
        var assembliesField = AccessTools.Field(typeof(Mod), "assemblies");
        var assemblyField = AccessTools.Field(typeof(Mod), "assembly");
        var expectedCount = 0;

        if (assembliesField != null)
        {
            var listObj = assembliesField.GetValue(mod);
            if (listObj is System.Collections.IList rawList)
            {
                rawList.Add(extraAssembly);
                rawList.Add(selfAssembly);
            }
            else
            {
                assembliesField.SetValue(mod, new List<Assembly> { extraAssembly, selfAssembly });
            }
            expectedCount = 2;
        }
        else if (assemblyField != null)
        {
            assemblyField.SetValue(mod, selfAssembly);
            expectedCount = 1;
        }
        else
        {
            throw new InvalidOperationException("MegaCrit.Sts2.Core.Modding.Mod 既无 assemblies 也无 assembly 字段。");
        }

        var directAssemblies = LoadOrderRiskDetector.ResolveLoadedModAssemblies(mod, []);
        Require(directAssemblies.Count == expectedCount &&
                directAssemblies.Any(candidate => ReferenceEquals(candidate, selfAssembly)),
            $"LoadOrderRiskDetector.ResolveLoadedModAssemblies 应检出第 2/唯一位程序集，实际数量={directAssemblies.Count}。");

        const string detachedOwner = "Tests.DetachedHarmonyOwner";
        var ncardEnterTree = AccessTools.Method(typeof(NCard), nameof(NCard._EnterTree)) ??
                             throw new InvalidOperationException("找不到 NCard._EnterTree。");
        var harmony = new Harmony(detachedOwner);
        try
        {
            harmony.Patch(
                ncardEnterTree,
                postfix: new HarmonyMethod(typeof(LoadOrderRiskNoticeTests), nameof(NoopNCardPostfix)));
            var detected = LoadOrderRiskDetector.DetectDangerousProviders([mod], catalog: null);
            Require(detected.Count == 1 &&
                    ReferenceEquals(detected[0].Mod, mod) &&
                    (detected[0].Reasons & LoadOrderRiskReasons.CardPatch) != 0,
                "Harmony owner 与 manifest.id 不同名时，LoadOrderRiskDetector 必须通过 Mod 程序集字段识别出 CardPatch 风险。");
        }
        finally
        {
            harmony.UnpatchAll(detachedOwner);
        }

        var displayName = CardPipelineExceptionBoundary.ResolveDisplayName(selfAssembly, [mod]);
        Require(displayName == "多程序集测试显示名",
            $"CardPipelineExceptionBoundary.ResolveDisplayName 必须从 Mod.assemblies/assembly 解析清单显示名，实际={displayName}");

        var selfAsmName = selfAssembly.GetName().Name!;
        Require(HalfHpCrabSkinPatch.MatchesLoadedMod(
                    mod,
                    token => string.Equals(token, selfAsmName, StringComparison.Ordinal)),
            "HalfHpCrabSkinPatch.MatchesLoadedMod 必须识别 Mod.assemblies/assembly 中的程序集名。");

        mod.state = ModLoadState.Disabled;
        Require(!HalfHpCrabSkinPatch.MatchesLoadedMod(
                    mod,
                    token => string.Equals(token, selfAsmName, StringComparison.Ordinal)),
            "已禁用的 Mod 不得被 HalfHpCrabSkinPatch.MatchesLoadedMod 命中。");
    }

    private static void CheckSharedGameAssetRiskDetection()
    {
        var log = AuditLogSilencer.Install();
        var root = Directory.CreateTempSubdirectory("sc-load-order-risk-");
        var previousWriter = PckArchive.WriteOutput;
        try
        {
            PckArchive.WriteOutput = null;
            const string atlasImport = "res://images/atlases/card_atlas_0.png.import";
            const string atlasPayload = "res://.godot/imported/card_atlas_0.png-testhash.bptc.ctex";
            const string cardImport = "res://images/packed/card_portraits/fool/beta/all_is_well.png.import";
            const string cardPayload = "res://.godot/imported/all_is_well.png-testhash.ctex";
            const string privateAsset = "res://risk_mod/art/private.png";
            static byte[] Import(string payload) => Encoding.UTF8.GetBytes($"[remap]\npath=\"{payload}\"\n");

            var gamePck = Path.Combine(root.FullName, "game.pck");
            PckArchive.Write(gamePck, new Dictionary<string, byte[]>
            {
                [atlasImport] = Import(atlasPayload),
                [atlasPayload] = [1, 2, 3],
                [cardImport] = Import(cardPayload),
                [cardPayload] = [4, 5, 6]
            });

            var riskyDir = Directory.CreateDirectory(Path.Combine(root.FullName, "risky_atlas_mod")).FullName;
            var riskyPck = Path.Combine(riskyDir, "risky_atlas_mod.pck");
            PckArchive.Write(riskyPck, new Dictionary<string, byte[]>
            {
                [atlasPayload] = [9, 9, 9],
                [privateAsset] = [7]
            });

            var safeDir = Directory.CreateDirectory(Path.Combine(root.FullName, "safe_mod")).FullName;
            var safePck = Path.Combine(safeDir, "safe_mod.pck");
            PckArchive.Write(safePck, new Dictionary<string, byte[]>
            {
                [privateAsset] = [7]
            });

            using var catalog = SkinCatalog.Build(gamePck, []);
            Require(LoadOrderRiskDetector.HasSharedGameAssetRisk([atlasPayload, privateAsset], catalog) &&
                    LoadOrderRiskDetector.HasSharedGameAssetRisk([cardPayload], catalog) &&
                    !LoadOrderRiskDetector.HasSharedGameAssetRisk([privateAsset], catalog),
                "含共享图集或原版卡图导入载荷的 PCK 必须命中原因 b，纯私有路径不得误报。");
            Require(LoadOrderRiskDetector.HasSharedGameAssetRisk(["res://images/atlases/card_atlas_0.png"], catalog: null) &&
                    !LoadOrderRiskDetector.HasSharedGameAssetRisk([privateAsset], catalog: null),
                "即使 catalog 为空，显式共享图集路径也应命中原因 b。");

            var riskyMod = MakeMod("risky_atlas_mod", "共享图集包", riskyDir);
            var safeMod = MakeMod("safe_mod", "安全皮肤包", safeDir);
            var detected = LoadOrderRiskDetector.DetectDangerousProviders([riskyMod, safeMod], catalog);
            Require(detected.Count == 1 &&
                    ReferenceEquals(detected[0].Mod, riskyMod) &&
                    detected[0].Reasons == LoadOrderRiskReasons.SharedGameAsset,
                "DetectDangerousProviders 应仅检出含共享游戏导入产物的提前加载提供者。");

            var both = new DangerousLoadOrderProvider(
                riskyMod, "共享图集包", LoadOrderRiskReasons.CardPatch | LoadOrderRiskReasons.SharedGameAsset);
            var logLine = LoadOrderRiskDetector.FormatRiskLogLine([detected[0], both]);
            Require(logLine == "[加载顺序] 提前加载的危险提供者: 共享图集包(原因b)、共享图集包(原因a/b)",
                "结构化风险日志格式不符：" + logLine);
        }
        finally
        {
            PckArchive.WriteOutput = previousWriter;
            log.UnpatchAll(log.Id);
            try { root.Delete(recursive: true); } catch { }
        }
    }

    private static void CheckExternalLoadOrderManagerDetection()
    {
        var loadedManager = MakeMod("LoadOrderManager", "模组加载顺序管理", state: ModLoadState.Loaded);
        var unloadedManager = MakeMod("LoadOrderManager", "模组加载顺序管理", state: ModLoadState.None);
        var lookalikeByName = MakeMod("OtherModId", "LoadOrderManager", state: ModLoadState.Loaded);
        var normalSkin = MakeMod("SomeSkin", "SomeSkin", state: ModLoadState.Loaded);

        Require(LoadOrderRiskDetector.IsExternalLoadOrderManagerLoaded([normalSkin, loadedManager]),
            "已加载 manifest id 为 LoadOrderManager 的 Mod 时必须识别。");
        Require(!LoadOrderRiskDetector.IsExternalLoadOrderManagerLoaded([normalSkin, unloadedManager]),
            "未加载的 LoadOrderManager 不应判定为生效。");
        Require(!LoadOrderRiskDetector.IsExternalLoadOrderManagerLoaded([normalSkin, lookalikeByName]),
            "必须严格按 manifest id 识别，不得按显示名猜测 LoadOrderManager。");
    }

    private static void CheckPromptPlanMatrix()
    {
        var log = AuditLogSilencer.Install();
        try
        {
            var riskyMod = MakeMod("AI_silent_NSFW_MOD", "AI_silent_NSFW_MOD");
            var safeMod = MakeMod("Merchant2CuteII", "Merchant2CuteII");
            var secondMod = MakeMod("AnotherSkin", "又一个皮肤包");
            var dangerous = new[]
            {
                new DangerousLoadOrderProvider(riskyMod, "AI_silent_NSFW_MOD", LoadOrderRiskReasons.CardPatch)
            };

            // 1. 仅有一个非危险皮肤包排在前面：装/不装 Load Order Manager 都要弹；装了时不给重启按钮、不自动挪。
            var nonRiskWithoutManager = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: false,
                isFirstInstall: false,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: false,
                shouldShowWarning: true,
                providersAboveSelf: [safeMod],
                dangerousProviders: []);
            Require(nonRiskWithoutManager.Kind == LoadOrderPromptKind.OrderChoice &&
                    nonRiskWithoutManager.MessageKey == ModText.LoadOrderChoiceMessage &&
                    nonRiskWithoutManager.ProviderCount == 1 &&
                    nonRiskWithoutManager.ShowRestartButton &&
                    !nonRiskWithoutManager.ShouldAutoMove,
                "前面只有一个非危险皮肤包且未装 Load Order Manager 时，必须弹出「重启并自动排序 / 先不了」。");

            var nonRiskWithManager = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: true,
                isFirstInstall: false,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: false,
                shouldShowWarning: true,
                providersAboveSelf: [safeMod],
                dangerousProviders: []);
            Require(nonRiskWithManager.Kind == LoadOrderPromptKind.ManualWithExternalManager &&
                    nonRiskWithManager.MessageKey == ModText.LoadOrderWithManagerMessage &&
                    nonRiskWithManager.ProviderCount == 1 &&
                    !nonRiskWithManager.ShowRestartButton &&
                    !nonRiskWithManager.ShouldAutoMove,
                "前面只有一个非危险皮肤包且装了 Load Order Manager 时，必须弹出仅「知道了」的手动调整提示，不给重启按钮、不自动挪。");

            // 2. 升级基线、旧格式快照、已有快照且顺序未变，以及旧版 SuppressLoadOrderWarning(=shouldShowWarning:false)：全部仍要弹。
            foreach (var (label, isUpgradeOrLegacy, orderChanged, shouldShow) in new[]
            {
                ("升级基线/旧格式快照", true, false, true),
                ("已有快照且顺序未变", false, false, true),
                ("旧版不再提示状态", false, false, false),
                ("排序变更", false, true, true)
            })
            {
                var plan = LoadOrderRiskDetector.ResolvePromptPlan(
                    hasExternalLoadOrderManager: false,
                    isFirstInstall: false,
                    isUpgradeBaselineOrLegacySnapshot: isUpgradeOrLegacy,
                    orderChanged: orderChanged,
                    shouldShowWarning: shouldShow,
                    providersAboveSelf: [safeMod, secondMod],
                    dangerousProviders: []);
                Require(plan.Kind == LoadOrderPromptKind.OrderChoice &&
                        plan.MessageKey == ModText.LoadOrderChoiceMessage &&
                        plan.ProviderCount == 2 &&
                        plan.ShowRestartButton &&
                        !plan.ShouldAutoMove,
                    $"{label}下只要有皮肤 Mod 排在前面就必须弹出提示。");
            }

            // 3. 同一顺序连续两次启动（第一次选「先不了」后）：第二次仍然弹。
            var launch1 = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: false,
                isFirstInstall: false,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: true,
                shouldShowWarning: true,
                providersAboveSelf: [safeMod],
                dangerousProviders: []);
            var (_, launch1Snapshot) = LoadOrderWarningController.PreparePlanForDisplay(
                launch1,
                [safeMod],
                ["Merchant2CuteII"],
                static (IReadOnlyList<Mod> _, out string? err) => { err = null; return true; });
            Require(launch1.Kind == LoadOrderPromptKind.OrderChoice &&
                    launch1Snapshot != null &&
                    launch1Snapshot.SequenceEqual(["Merchant2CuteII"]),
                "第一次启动应弹出询问并正常记录快照供日志/后续比对。");

            var launch2 = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: false,
                isFirstInstall: false,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: false,
                shouldShowWarning: true,
                providersAboveSelf: [safeMod],
                dangerousProviders: []);
            Require(launch2.Kind == LoadOrderPromptKind.OrderChoice &&
                    launch2.MessageKey == ModText.LoadOrderChoiceMessage &&
                    launch2.ShowRestartButton,
                "点过「先不了」且顺序不变时，下一次启动仍必须继续弹出提醒。");

            // 4. 前面没有皮肤 Mod：不弹。
            var orderedClean = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: false,
                isFirstInstall: false,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: true,
                shouldShowWarning: true,
                providersAboveSelf: [],
                dangerousProviders: []);
            Require(orderedClean.Kind == LoadOrderPromptKind.None &&
                    orderedClean.MessageKey == null &&
                    orderedClean.ProviderCount == 0 &&
                    !orderedClean.ShowRestartButton &&
                    !orderedClean.ShouldAutoMove &&
                    orderedClean.SaveSnapshotOnSchedule,
                "前面没有皮肤 Mod 时不得弹出提示。");

            // 5. 首次安装：没装 Load Order Manager 时自动挪；装了时不挪，只给手动提示。
            var firstInstallNoManager = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: false,
                isFirstInstall: true,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: false,
                shouldShowWarning: true,
                providersAboveSelf: [riskyMod, safeMod],
                dangerousProviders: dangerous);
            var autoMoveCalled = false;
            var (firstInstallPrepared, firstInstallSnapshot) = LoadOrderWarningController.PreparePlanForDisplay(
                firstInstallNoManager,
                [riskyMod, safeMod],
                ["AI_silent_NSFW_MOD", "Merchant2CuteII"],
                (IReadOnlyList<Mod> _, out string? err) =>
                {
                    autoMoveCalled = true;
                    err = null;
                    return true;
                });
            Require(firstInstallNoManager.Kind == LoadOrderPromptKind.FirstInstallAutoMoved &&
                    firstInstallNoManager.MessageKey == ModText.LoadOrderMessage &&
                    firstInstallNoManager.ShowRestartButton &&
                    firstInstallNoManager.ShouldAutoMove &&
                    autoMoveCalled &&
                    firstInstallPrepared.Kind == LoadOrderPromptKind.FirstInstallAutoMoved &&
                    firstInstallSnapshot != null &&
                    firstInstallSnapshot.Length == 0,
                "未装 Load Order Manager 的首次安装必须自动移动并显示不列名单的重启提示。");

            var firstInstallWithManager = LoadOrderRiskDetector.ResolvePromptPlan(
                hasExternalLoadOrderManager: true,
                isFirstInstall: true,
                isUpgradeBaselineOrLegacySnapshot: false,
                orderChanged: false,
                shouldShowWarning: true,
                providersAboveSelf: [safeMod],
                dangerousProviders: []);
            var autoMoveCalledWithManager = false;
            var (managerPrepared, _) = LoadOrderWarningController.PreparePlanForDisplay(
                firstInstallWithManager,
                [safeMod],
                ["Merchant2CuteII"],
                (IReadOnlyList<Mod> _, out string? err) =>
                {
                    autoMoveCalledWithManager = true;
                    err = null;
                    return true;
                });
            Require(firstInstallWithManager.Kind == LoadOrderPromptKind.ManualWithExternalManager &&
                    firstInstallWithManager.MessageKey == ModText.LoadOrderWithManagerMessage &&
                    !firstInstallWithManager.ShowRestartButton &&
                    !firstInstallWithManager.ShouldAutoMove &&
                    !autoMoveCalledWithManager &&
                    managerPrepared.Kind == LoadOrderPromptKind.ManualWithExternalManager,
                "检测到 Load Order Manager 时，首次安装也不能自动移动或显示重启按钮。");

            // 6. 自动排序失败：首次与非首次都必须退回单个「知道了」的手动调整提示，不重启。
            var (firstInstallFailedPlan, failedSnapshot) = LoadOrderWarningController.PreparePlanForDisplay(
                firstInstallNoManager,
                [safeMod],
                ["Merchant2CuteII"],
                static (IReadOnlyList<Mod> _, out string? err) =>
                {
                    err = "simulated write error";
                    return false;
                });
            Require(firstInstallFailedPlan.Kind == LoadOrderPromptKind.AutoMoveFailedManual &&
                    firstInstallFailedPlan.MessageKey == ModText.LoadOrderFailure &&
                    !firstInstallFailedPlan.ShowRestartButton &&
                    !firstInstallFailedPlan.ShouldAutoMove &&
                    failedSnapshot != null &&
                    failedSnapshot.SequenceEqual(["Merchant2CuteII"]),
                "首次自动排序失败时必须退回单个「知道了」的手动调整提示，不得静默返回。");

            var savedEmptyOnSuccess = false;
            var reorderFailedPlan = LoadOrderWarningController.TryApplyPlayerRequestedReorder(
                [safeMod],
                static _ => throw new IOException("disk locked"),
                () => savedEmptyOnSuccess = true);
            Require(!savedEmptyOnSuccess &&
                    reorderFailedPlan != null &&
                    reorderFailedPlan.Kind == LoadOrderPromptKind.AutoMoveFailedManual &&
                    reorderFailedPlan.MessageKey == ModText.LoadOrderFailure &&
                    !reorderFailedPlan.ShowRestartButton &&
                    !reorderFailedPlan.ShouldAutoMove &&
                    reorderFailedPlan.FailureDetail == "disk locked",
                "玩家点击「重启并自动排序」失败时必须退回单个「知道了」的手动调整提示，且不得清空快照或重启。");

            // 7. 弹窗正文只写数量不列 Mod 名、无多余空行；完整名单只写入 godot.log。
            var renderedChoice = LoadOrderWarningController.BuildPromptMessage(nonRiskWithoutManager);
            var renderedFirstInstall = LoadOrderWarningController.BuildPromptMessage(firstInstallPrepared);
            var renderedManager = LoadOrderWarningController.BuildPromptMessage(nonRiskWithManager);
            var renderedFailure = LoadOrderWarningController.BuildPromptMessage(reorderFailedPlan!);
            foreach (var rendered in new[] { renderedChoice, renderedFirstInstall, renderedManager, renderedFailure })
            {
                Require(!rendered.Contains("Merchant2CuteII", StringComparison.Ordinal) &&
                        !rendered.Contains("AI_silent_NSFW_MOD", StringComparison.Ordinal) &&
                        !rendered.Contains("•", StringComparison.Ordinal) &&
                        !rendered.Contains("\n\n\n", StringComparison.Ordinal) &&
                        !rendered.StartsWith('\n') &&
                        !rendered.EndsWith('\n'),
                    "弹窗正文不得列出具体 Mod 名、列表符号或多余空行：" + rendered);
            }

            Require(renderedChoice.Contains("1", StringComparison.Ordinal) &&
                    renderedFirstInstall.Contains("2", StringComparison.Ordinal) &&
                    renderedManager.Contains("1", StringComparison.Ordinal) &&
                    renderedManager.Contains("Load Order Manager", StringComparison.Ordinal) &&
                    renderedFailure.Contains("disk locked", StringComparison.Ordinal),
                "弹窗正文必须包含前置皮肤 Mod 数量，LoadOrderManager 文案需含 Load Order Manager，失败退回需含失败原因。");

            var fullLogLine = LoadOrderRiskDetector.FormatProvidersAboveSelfLogLine([safeMod, secondMod]);
            Require(fullLogLine.Contains("共 2 个", StringComparison.Ordinal) &&
                    fullLogLine.Contains("Merchant2CuteII", StringComparison.Ordinal) &&
                    fullLogLine.Contains("又一个皮肤包 (AnotherSkin)", StringComparison.Ordinal),
                "godot.log 必须输出排在前面的全部皮肤 Mod 完整名单：" + fullLogLine);

            // 8. 重启调度失败回滚：必须清 _restartRequested、撤销 OS.SetRestartOnExit(false)，且关掉退回框后不得拦住混放目录提示。
            var restartOnExitCalls = new List<bool>();
            var restartFailed = !LoadOrderWarningController.TryRequestRestart(
                restartOnExitCalls.Add,
                static () => throw new InvalidOperationException("quit scheduling failed"),
                out var restartError);
            Require(restartFailed &&
                    !LoadOrderWarningController.IsRestartRequested &&
                    restartError == "quit scheduling failed" &&
                    restartOnExitCalls.SequenceEqual([true, false]),
                "重启调度异常时必须清除 IsRestartRequested 并撤销 OS.SetRestartOnExit(false)。");

            var mixedNoticeState = new MixedCardArtDirectoryNoticeState();
            mixedNoticeState.Report([
                new MixedCardArtDirectoryConflict("unused", "mixed_pack", ["Active"], ["Disabled"])
            ]);
            mixedNoticeState.MarkMainMenuReached();
            var mixedShownAfterFallbackClose = mixedNoticeState.TryTakeForMainMenu(
                out var mixedConflicts,
                deferDisplay: false,
                suppressDisplay: LoadOrderWarningController.IsRestartRequested);
            Require(mixedShownAfterFallbackClose && mixedConflicts.Count == 1,
                "重启失败退回框关闭后，不得继续拦截 MixedCardArtDirectoryNotice。");

            var revertThrowCalls = new List<bool>();
            var revertThrowResult = LoadOrderWarningController.TryRequestRestart(
                value =>
                {
                    revertThrowCalls.Add(value);
                    if (!value)
                    {
                        throw new InvalidOperationException("cannot revert");
                    }
                },
                static () => throw new InvalidOperationException("quit failed"),
                out var revertThrowError);
            Require(!revertThrowResult &&
                    !LoadOrderWarningController.IsRestartRequested &&
                    revertThrowError == "quit failed" &&
                    revertThrowCalls.SequenceEqual([true, false]),
                "撤销 SetRestartOnExit(false) 自身抛错时必须吞掉并仍清标记返回 false。");
        }
        finally
        {
            log.UnpatchAll(log.Id);
        }
    }

    private static void CheckLocalizationCoverage()
    {
        string[] languages =
        [
            "eng", "zhs", "zht", "deu", "esp", "spa", "fra", "ita",
            "jpn", "kor", "pol", "ptb", "rus", "tha", "tur"
        ];
        ModText[] countTemplateKeys =
        [
            ModText.LoadOrderChoiceMessage,
            ModText.LoadOrderMessage,
            ModText.LoadOrderWithManagerMessage
        ];
        ModText[] requiredButtonAndTitleKeys =
        [
            ModText.LoadOrderTitle,
            ModText.PrioritizeAndRestart,
            ModText.LoadOrderDecline,
            ModText.Acknowledge,
            ModText.LoadOrderFailure
        ];

        foreach (var removedName in new[]
                 {
                     "LoadOrderRiskMessage",
                     "LoadOrderRiskWithManagerMessage",
                     "LoadOrderRiskFirstInstallMessage"
                 })
        {
            Require(!Enum.GetNames<ModText>().Contains(removedName, StringComparer.Ordinal),
                $"已弃用的风险文案键 {removedName} 应清理，不得留作死键。");
        }

        var currentLanguageGetter = AccessTools.PropertyGetter(typeof(ModLocalization), nameof(ModLocalization.CurrentLanguage)) ??
                                    throw new InvalidOperationException("找不到 ModLocalization.CurrentLanguage getter。");
        var harmony = new Harmony("Tests.LoadOrderRiskNotice.Localization");
        try
        {
            harmony.Patch(
                currentLanguageGetter,
                prefix: new HarmonyMethod(typeof(LoadOrderRiskNoticeTests), nameof(StubCurrentLanguage)));
            foreach (var lang in languages)
            {
                _stubLanguage = lang;

                foreach (var key in countTemplateKeys)
                {
                    var text = ModLocalization.Get(key);
                    Require(!string.IsNullOrWhiteSpace(text) &&
                            text.Contains("{0}", StringComparison.Ordinal) &&
                            !text.Contains("\n{0}", StringComparison.Ordinal) &&
                            !text.Contains("•", StringComparison.Ordinal) &&
                            !text.Contains("\n\n\n", StringComparison.Ordinal) &&
                            !text.StartsWith('\n') &&
                            !text.EndsWith('\n'),
                        $"语言 {lang} 的 {key} 必须带 {{0}} 数量占位符且不含名单格式或多余空行。");
                }

                var managerText = ModLocalization.Get(ModText.LoadOrderWithManagerMessage);
                Require(managerText.Contains("Load Order Manager", StringComparison.Ordinal),
                    $"语言 {lang} 的 LoadOrderWithManagerMessage 必须保留 Load Order Manager 名称。");

                foreach (var key in requiredButtonAndTitleKeys)
                {
                    Require(!string.IsNullOrWhiteSpace(ModLocalization.Get(key)),
                        $"语言 {lang} 的 {key} 不能为空。");
                }

                if (lang == "zhs")
                {
                    Require(ModLocalization.Get(ModText.PrioritizeAndRestart) == "重启并自动排序",
                        "简中按钮 PrioritizeAndRestart 必须为「重启并自动排序」。");
                    Require(ModLocalization.Get(ModText.LoadOrderChoiceMessage) ==
                            "检测到 {0} 个皮肤 Mod 排在皮肤切换器前面。皮肤切换器需要排在所有皮肤 Mod 前面才能正常接管，否则可能出现卡图、商人或角色外观错乱，联机时手牌消失等问题。\n\n点「重启并自动排序」会自动调整顺序并重启游戏。排好之前，每次启动都会提醒。",
                        "简中 LoadOrderChoiceMessage 与定稿不一致。");
                    Require(ModLocalization.Get(ModText.LoadOrderMessage) ==
                            "检测到 {0} 个皮肤 Mod 排在皮肤切换器前面，已自动把皮肤切换器调到它们前面，重启游戏后生效。",
                        "简中 LoadOrderMessage 与定稿不一致。");
                    Require(ModLocalization.Get(ModText.LoadOrderWithManagerMessage) ==
                            "检测到 {0} 个皮肤 Mod 排在皮肤切换器前面。皮肤切换器需要排在所有皮肤 Mod 前面才能正常接管，否则可能出现卡图、商人或角色外观错乱，联机时手牌消失等问题。\n\n检测到已加载 Load Order Manager，请在 Load Order Manager 里把皮肤切换器拖到所有皮肤 Mod 前面（拖到列表靠上最省事），然后重启游戏。排好之前，每次启动都会提醒。",
                        "简中 LoadOrderWithManagerMessage 与定稿不一致。");
                }
            }
        }
        finally
        {
            _stubLanguage = "eng";
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static string _stubLanguage = "eng";

    private static bool StubCurrentLanguage(ref string __result)
    {
        __result = _stubLanguage;
        return false;
    }

    private static Mod MakeMod(
        string id,
        string name,
        string path = "unused-risk-test",
        ModLoadState state = ModLoadState.Loaded) => new()
    {
        path = path,
        manifest = new ModManifest { id = id, name = name, affectsGameplay = false },
        modSource = ModSource.SteamWorkshop,
        state = state
    };

    private static void UnrelatedTarget() { }
    private static void NoopNCardPostfix() { }
    private static void NoopPortraitPathPostfix() { }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
