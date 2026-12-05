using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

internal static class SingleplayerCompanionPreviewAndRestTests
{
    internal static void Run()
    {
        VerifyCharSelectFollowOwnerPckCompanionPreview();
        VerifyRestSitePoroResolutionLayoutAndWiring();
        VerifyRestSiteTomPoroHandoff();
        Console.WriteLine(
            "Singleplayer companion preview & rest-site tests passed: PCK follow-owner preview (base/variant/decoupled guard), RestSite Poro binding/layout/wiring, and Tom<->Poro handoff visibility.");
    }

    private static void VerifyCharSelectFollowOwnerPckCompanionPreview()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sts2sc-follow-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        PckArchive? pckArchive = null;
        try
        {
            var pckPath = Path.Combine(tempDir, "MockHeroPack.pck");
            PckArchive.Write(pckPath, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://MockHeroPack/scripts/spine_factory.gd"] = Encoding.UTF8.GetBytes("extends RefCounted\nfunc data_for(id): return null\n"),
                ["res://MockHeroPack/spine42/mock_hero/mock_hero.spine-json"] = Encoding.UTF8.GetBytes("{}"),
                ["res://MockHeroPack/spine42/mock_bot01/mock_bot01.spine-json"] = Encoding.UTF8.GetBytes("{}"),
                ["res://MockHeroPack/spine42/mock_maid_bot01/mock_maid_bot01.spine-json"] = Encoding.UTF8.GetBytes("{}")
            });

            pckArchive = PckArchive.Open(pckPath);
            var mod = new SkinModDescriptor(
                Id: "MockHeroPack::source:workshop-1",
                Name: "Mock Hero Pack",
                PckPath: pckPath,
                AffectsGameplay: false,
                RootPath: tempDir, // Intentionally contains NO loose spine42 folder on disk.
                HasDll: true,
                ManifestId: "MockHeroPack");
            var index = PckResourceIndex.Build(mod, pckArchive, new(StringComparer.OrdinalIgnoreCase), _ => false);

            var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
            var necroGroup = new SkinGroup("necrobinder", "necrobinder");
            necroGroup.Options.Add(new SkinOption(
                Id: mod.Id,
                Name: "Mock Hero",
                Assets: new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                IsRuntimeProvider: true,
                ProviderId: mod.Id)
            {
                ProviderRootPath = tempDir
            });
            necroGroup.Options.Add(new SkinOption(
                Id: mod.Id + "::manual:MockHeroPack.Mod%3A%3CMaid%3Ek__BackingField:1",
                Name: "Mock Hero Maid",
                Assets: new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                IsRuntimeProvider: true,
                ProviderId: mod.Id)
            {
                ProviderRootPath = tempDir
            });
            var ostyGroup = new SkinGroup("osty", "osty");

            AccessTools.Field(typeof(SkinCatalog), "_groups").SetValue(catalog, new List<SkinGroup> { necroGroup, ostyGroup });
            AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes").SetValue(catalog, new List<PckResourceIndex> { index });
            AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups").SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
            AccessTools.Field(typeof(SkinCatalog), "_characterAppearanceGroupIds").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "necrobinder" });

            // 1. Follow mode + base hero -> resolves PCK-archived base companion (without needing loose disk spine42/).
            Require(
                PoroVariantBridge.TryResolveOwnerFollowCompanion(
                    catalog,
                    ownerGroupId: "necrobinder",
                    ownerSelection: mod.Id,
                    companionGroupId: "osty",
                    companionAutoFollow: true,
                    out var baseProvider,
                    out var baseSkinId,
                    out var basePackPath,
                    out var baseScriptPath,
                    out var allSkins) &&
                baseProvider == mod.Id &&
                baseSkinId == "mock_bot01" &&
                basePackPath == pckPath &&
                baseScriptPath == "res://MockHeroPack/scripts/spine_factory.gd" &&
                allSkins.Count == 2,
                "选人小预览“跟随角色皮肤”必须能从 PCK 归档解析作者自绘随从骨架，不能因磁盘无散装 spine42 目录而退回原版骨手。");

            // 2. Follow mode + Maid manual variant -> resolves matching maid companion skeleton.
            Require(
                PoroVariantBridge.TryResolveOwnerFollowCompanion(
                    catalog,
                    ownerGroupId: "necrobinder",
                    ownerSelection: mod.Id + "::manual:MockHeroPack.Mod%3A%3CMaid%3Ek__BackingField:1",
                    companionGroupId: "osty",
                    companionAutoFollow: true,
                    out _,
                    out var maidSkinId,
                    out _,
                    out _,
                    out _) &&
                maidSkinId == "mock_maid_bot01",
                "选人小预览“跟随角色皮肤”在主人选女仆等变体时，应优先匹配对应的随从变体骨架。");

            // 3. Follow mode + disabled manual flag (:0) -> stays on base companion.
            Require(
                PoroVariantBridge.SelectFollowCompanionSkinId(
                    ["mock_bot01", "mock_maid_bot01"],
                    mod.Id + "::manual:MockHeroPack.Mod%3A%3CMaid%3Ek__BackingField:0") == "mock_bot01",
                "手动变体标志为 0 时不得误选女仆随从变体。");

            // 4. Decoupled mode (e.g., player manually chose Game Default __base__) -> MUST NOT override with owner's companion.
            Require(
                !PoroVariantBridge.TryResolveOwnerFollowCompanion(
                    catalog,
                    ownerGroupId: "necrobinder",
                    ownerSelection: mod.Id,
                    companionGroupId: "osty",
                    companionAutoFollow: false,
                    out _,
                    out _,
                    out _,
                    out _,
                    out _),
                "奥斯提已解耦（如手动选原版骨手）时，跟随解析必须返回 false，不得强行覆盖为作者随从。");

            // 5. Vanilla owner -> returns false cleanly.
            Require(
                !PoroVariantBridge.TryResolveOwnerFollowCompanion(
                    catalog,
                    ownerGroupId: "necrobinder",
                    ownerSelection: SkinCatalog.BaseOptionId,
                    companionGroupId: "osty",
                    companionAutoFollow: true,
                    out _,
                    out _,
                    out _,
                    out _,
                    out _),
                "主人选原版时不应匹配自绘随从骨架。");

            // 6. Verify OstyModelPreviewControls.TryCreateProviderCompanionSkeleton wires into PoroVariantBridge.TryLoadOwnerFollowSkeleton.
            var previewHelper = AccessTools.DeclaredMethod(
                typeof(OstyModelPreviewControls),
                "TryCreateProviderCompanionSkeleton")
                ?? throw new InvalidOperationException("找不到 OstyModelPreviewControls.TryCreateProviderCompanionSkeleton。");
            var previewCalls = Calls(previewHelper);
            Require(
                previewCalls.Any(m => m.DeclaringType == typeof(SkinService) && m.Name == "get_CompanionAutoFollow") &&
                previewCalls.Any(m => m.DeclaringType == typeof(SkinService) && m.Name == nameof(SkinService.GetDisplayedSelection)) &&
                previewCalls.Any(m => m.DeclaringType == typeof(PoroVariantBridge) && m.Name == nameof(PoroVariantBridge.TryLoadOwnerFollowSkeleton)),
                "OstyModelPreviewControls.TryCreateProviderCompanionSkeleton 必须检查 CompanionAutoFollow、读 GetDisplayedSelection 并委托 PoroVariantBridge.TryLoadOwnerFollowSkeleton。");
        }
        finally
        {
            pckArchive?.Dispose();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static void VerifyRestSitePoroResolutionLayoutAndWiring()
    {
        // 1. Necrobinder = Jerry (or any non-RedHood skin), Osty = independent Poro -> resolves Poro skin ID at RestSite.
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(
                localOwner: true,
                isNecrobinder: true,
                decoupled: true,
                localProviderVariantId: "redhood_bot01",
                localImpostorSkinId: null) == "redhood_bot01",
            "本地亡灵契约师单独选魄罗（本体选杰瑞或其它皮肤）时，火堆必须解析出魄罗骨架 ID。");

        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(
                localOwner: true,
                isNecrobinder: true,
                decoupled: true,
                localProviderVariantId: "redhood_maid_bot01",
                localImpostorSkinId: null) == "redhood_maid_bot01",
            "本地亡灵契约师单独选女仆魄罗时，火堆必须解析出女仆魄罗骨架 ID。");

        // 2. TomAndJerry companion compat must yield cleanly when Poro is selected (both combat and RestSite).
        Require(
            TomJerryOstyCompat.ResolveSelection(
                scopedOsty: null,
                scopedOwner: null,
                localOwner: true,
                decoupled: true,
                localOsty: SkinCatalog.BaseOptionId,
                localOwnerSelection: TomJerryOstyCompat.ProviderId,
                localImpostorSkinId: null,
                localProviderVariantId: "redhood_bot01") == null,
            "本体选杰瑞、奥斯提单独选魄罗时，剑客汤姆随从兼容层必须让位，由魄罗桥接接管。");

        // 3. Follow-owner / vanilla / impostor / remote / non-Necrobinder must return null so other owners keep control.
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(true, true, decoupled: false, "redhood_bot01", null) == null,
            "跟随模式下火堆不应触发独立魄罗覆盖。");
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(true, true, decoupled: true, null, null) == null,
            "奥斯提选原版时火堆应保持原版骨手。");
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(true, true, decoupled: true, "redhood_bot01", "ground_defect") == null,
            "已选独立冒充者皮肤时火堆不应被魄罗覆盖。");
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(localOwner: false, true, decoupled: true, "redhood_bot01", null) == null,
            "远端联机玩家不走本机火堆魄罗分支。");
        Require(
            PoroVariantBridge.ResolveRestSiteSkinId(true, isNecrobinder: false, decoupled: true, "redhood_bot01", null) == null,
            "非亡灵契约师角色在火堆不得挂载魄罗。");

        // 4. Layout symmetry for unflipped vs already-flipped (odd seat) RestSite characters.
        var normal = PoroVariantBridge.ComputeRestSiteLayout(flippedX: false);
        var flipped = PoroVariantBridge.ComputeRestSiteLayout(flippedX: true);
        Require(normal.Position == new Vector2(180f, 10f) && normal.Scale == new Vector2(0.45f, 0.45f),
            "火堆魄罗默认布局应匹配作者篝火锚点 (180, 10) 与 0.45 缩放。");
        Require(flipped.Position == new Vector2(-180f, 10f) && flipped.Scale == new Vector2(-0.45f, 0.45f),
            "火堆已水平翻转座位热切时，魄罗位置 X 与缩放 X 应同步取反。");

        // 5. Verify RestSite _Ready postfix and in-run companion refresh route through the unified coordinator.
        var restReadyPostfix = AccessTools.DeclaredMethod(
            typeof(MultiplayerRestSiteReadyScopePatch),
            "Postfix",
            [typeof(NRestSiteCharacter)])
            ?? throw new InvalidOperationException("找不到 MultiplayerRestSiteReadyScopePatch.Postfix。");
        var restCalls = Calls(restReadyPostfix);
        Require(
            restCalls.Any(m => m.DeclaringType == typeof(RestSiteCompanionCoordinator) &&
                               m.Name == nameof(RestSiteCompanionCoordinator.BindCharacter)),
            "MultiplayerRestSiteReadyScopePatch.Postfix 必须走统一的 RestSiteCompanionCoordinator.BindCharacter 入口。");
        Require(
            !restCalls.Any(m => m.DeclaringType == typeof(TomJerryOstyCompat) || m.DeclaringType == typeof(PoroVariantBridge)),
            "MultiplayerRestSiteReadyScopePatch.Postfix 不应再分别直调汤姆与魄罗的独立火堆入口。");

        var refreshCompanion = AccessTools.DeclaredMethod(
            typeof(CharacterAppearanceRuntime),
            nameof(CharacterAppearanceRuntime.RefreshCompanionGroup),
            [typeof(string)])
            ?? throw new InvalidOperationException("找不到 CharacterAppearanceRuntime.RefreshCompanionGroup。");
        var refreshCalls = Calls(refreshCompanion);
        Require(
            refreshCalls.Count(m => m.DeclaringType == typeof(RestSiteCompanionCoordinator) &&
                                    m.Name == nameof(RestSiteCompanionCoordinator.RefreshActiveRestSite)) >= 2,
            "CharacterAppearanceRuntime.RefreshCompanionGroup 的两条返回路径都必须调用统一的 RestSiteCompanionCoordinator.RefreshActiveRestSite。");
        Require(
            AccessTools.DeclaredMethod(typeof(TomJerryOstyCompat), "RefreshActiveRestSite") == null &&
            AccessTools.DeclaredMethod(typeof(PoroVariantBridge), "RefreshActiveRestSite") == null,
            "汤姆与魄罗挂载器应移除各自的火堆房间遍历入口，改由 RestSiteCompanionCoordinator 单次遍历。");
        var tomRemove = AccessTools.DeclaredMethod(typeof(TomJerryOstyCompat), nameof(TomJerryOstyCompat.RemoveRestSiteActor))
            ?? throw new InvalidOperationException("找不到 TomJerryOstyCompat.RemoveRestSiteActor。");
        var poroRemove = AccessTools.DeclaredMethod(typeof(PoroVariantBridge), nameof(PoroVariantBridge.RemoveRestSiteActor))
            ?? throw new InvalidOperationException("找不到 PoroVariantBridge.RemoveRestSiteActor。");
        Require(
            !Calls(tomRemove).Any(m => m.DeclaringType == typeof(CanvasItem) && m.Name == nameof(CanvasItem.Show)) &&
            !Calls(poroRemove).Any(m => m.DeclaringType == typeof(CanvasItem) && m.Name == nameof(CanvasItem.Show)),
            "汤姆与魄罗的旧挂载清理不得再独立无条件调用 CanvasItem.Show()，原版骨手显隐必须由 RestSiteCompanionCoordinator 统一维护。");
    }

    private static void VerifyRestSiteTomPoroHandoff()
    {
        // 1. Target resolution priority and author-Tom handoff.
        Require(
            RestSiteCompanionCoordinator.ResolveTarget("redhood_bot01", TomJerryOstyCompat.ProviderId, hasAuthorRestTom: false) ==
            RestSiteCompanionTarget.Poro("redhood_bot01"),
            "选定独立魄罗时火堆目标应解析为 Poro。");
        Require(
            RestSiteCompanionCoordinator.ResolveTarget(null, TomJerryOstyCompat.ProviderId, hasAuthorRestTom: false) ==
            RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId),
            "选定独立汤姆且无作者火堆汤姆时，目标应解析为 Tom。");
        Require(
            RestSiteCompanionCoordinator.ResolveTarget(null, TomJerryOstyCompat.ProviderId, hasAuthorRestTom: true) ==
            RestSiteCompanionTarget.AuthorOwned,
            "已有作者火堆汤姆时，切换器不得重复挂载，目标应解析为 AuthorOwned。");
        Require(
            RestSiteCompanionCoordinator.ResolveTarget(null, null, hasAuthorRestTom: false) ==
            RestSiteCompanionTarget.GameDefault,
            "未选汤姆或魄罗时目标应为 GameDefault。");

        // 2. Same RestSite node: Poro -> Tom -> Poro (repeat) -> Maid Poro -> Tom (repeat) -> Vanilla.
        var host = new FakeRestSiteHost(initialOstyVisible: true);

        // First enter with Poro.
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "首次进火堆挂载魄罗应成功。");
        Require(host.ActiveActorCount == 1 && host.MountedPoroSkinId == "redhood_bot01" && !host.HasTomActor,
            "首次挂载魄罗后应仅存在一个魄罗演员。");
        Require(!host.OriginalOstyVisible && host.SavedOstyVisibility == true,
            "首次挂载魄罗后原版奥斯提必须隐藏，并记住接管前显隐为 true。");

        // Poro -> Tom on the SAME node (the exact overlap bug from #530/#533).
        host.ClearTransientHistory();
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId)),
            "同一节点从魄罗切到汤姆应成功。");
        Require(host.ActiveActorCount == 1 && host.HasTomActor && host.MountedPoroSkinId == null,
            "魄罗 -> 汤姆后应只剩汤姆一个演员，旧魄罗已卸载。");
        Require(!host.OriginalOstyVisible && !host.OstyWasShownDuringTransition && host.SavedOstyVisibility == true,
            "魄罗 -> 汤姆交接过程中原版奥斯提必须全程保持隐藏，不能被旧魄罗清理 Show 回来。");
        Require(host.Events.SequenceEqual(["remove_poro", "attach_tom"]),
            $"魄罗 -> 汤姆应先清旧魄罗再挂新汤姆，实际顺序：{string.Join(" -> ", host.Events)}。");

        // Repeat refresh on Tom keeps the exact same actor instance.
        var tomGeneration = host.TomAttachCount;
        host.ClearTransientHistory();
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId)),
            "重复刷新同一汤姆选项应保持成功。");
        Require(host.TomAttachCount == tomGeneration && host.ActiveActorCount == 1 && !host.OriginalOstyVisible,
            "同一汤姆选项重复刷新必须保留原演员实例，不重复销毁重建，且原版奥斯提维持隐藏。");

        // Tom -> Poro on the SAME node.
        host.ClearTransientHistory();
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "同一节点从汤姆切回魄罗应成功。");
        Require(host.ActiveActorCount == 1 && host.MountedPoroSkinId == "redhood_bot01" && !host.HasTomActor,
            "汤姆 -> 魄罗后应只剩魄罗一个演员，旧汤姆已卸载。");
        Require(!host.OriginalOstyVisible && !host.OstyWasShownDuringTransition && host.SavedOstyVisibility == true,
            "汤姆 -> 魄罗交接过程中原版奥斯提必须全程保持隐藏，不能被旧汤姆清理 Show 回来。");
        Require(host.Events.SequenceEqual(["remove_tom", "remove_poro", "attach_poro:redhood_bot01"]),
            $"汤姆 -> 魄罗应先清旧挂载再挂新魄罗，实际顺序：{string.Join(" -> ", host.Events)}。");

        // Repeat refresh on the SAME Poro keeps the exact same actor instance.
        var poroGeneration = host.PoroAttachCount;
        host.ClearTransientHistory();
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "重复刷新同一魄罗选项应保持成功。");
        Require(host.PoroAttachCount == poroGeneration && host.ActiveActorCount == 1 && !host.OriginalOstyVisible,
            "同一魄罗选项重复刷新必须保留原演员实例，且原版奥斯提维持隐藏。");

        // Poro base -> Poro maid swaps cleanly while keeping Osty hidden.
        host.ClearTransientHistory();
        Require(RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.Poro("redhood_maid_bot01")),
            "切换不同魄罗变体应成功。");
        Require(host.ActiveActorCount == 1 && host.MountedPoroSkinId == "redhood_maid_bot01" &&
                !host.OriginalOstyVisible && !host.OstyWasShownDuringTransition,
            "魄罗变体间切换应保持仅一个演员且原版奥斯提全程隐藏。");

        // Poro -> GameDefault restores original Osty visibility.
        host.ClearTransientHistory();
        Require(!RestSiteCompanionCoordinator.Apply(host, RestSiteCompanionTarget.GameDefault),
            "切回游戏默认后不应再持有切换器演员。");
        Require(host.ActiveActorCount == 0 && host.OriginalOstyVisible && host.SavedOstyVisibility == null,
            "切回原版后应清空演员、恢复接管前显隐 true 并清除保存标记。");

        // 3. Pre-hidden Osty (e.g. hidden by author skin) must NOT be forced visible on restore.
        var preHiddenHost = new FakeRestSiteHost(initialOstyVisible: false);
        Require(RestSiteCompanionCoordinator.Apply(preHiddenHost, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "接管原本隐藏的 Osty 挂载魄罗应成功。");
        Require(preHiddenHost.SavedOstyVisibility == false && !preHiddenHost.OriginalOstyVisible,
            "应忠实记录接管前 Osty 的隐藏状态 false。");
        Require(RestSiteCompanionCoordinator.Apply(preHiddenHost, RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId)),
            "接管原本隐藏的 Osty 从魄罗切到汤姆应成功。");
        Require(!preHiddenHost.OriginalOstyVisible && preHiddenHost.SavedOstyVisibility == false,
            "交接后保存的接管前状态仍应保持 false。");
        RestSiteCompanionCoordinator.Apply(preHiddenHost, RestSiteCompanionTarget.GameDefault);
        Require(preHiddenHost.ActiveActorCount == 0 && !preHiddenHost.OriginalOstyVisible &&
                preHiddenHost.SavedOstyVisibility == null,
            "让回游戏/作者时应恢复原保存的 false，不能无条件把作者已隐藏的 Osty 显示出来。");

        // 4. Failed attach must NOT leave original Osty hidden.
        var failHost = new FakeRestSiteHost(initialOstyVisible: true) { FailNextAttach = true };
        Require(!RestSiteCompanionCoordinator.Apply(failHost, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "挂载失败时应返回 false。");
        Require(failHost.ActiveActorCount == 0 && failHost.OriginalOstyVisible && failHost.SavedOstyVisibility == null,
            "首次挂载失败不得隐藏原版奥斯提。");

        // Handoff Poro -> failed Tom restores original Osty instead of leaving nothing visible.
        Require(RestSiteCompanionCoordinator.Apply(failHost, RestSiteCompanionTarget.Poro("redhood_bot01")),
            "正常挂载魄罗应成功。");
        failHost.FailNextAttach = true;
        Require(!RestSiteCompanionCoordinator.Apply(failHost, RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId)),
            "交接时新演员挂载失败应返回 false。");
        Require(failHost.ActiveActorCount == 0 && failHost.OriginalOstyVisible && failHost.SavedOstyVisibility == null,
            "交接新演员挂载失败时应已清掉旧演员并恢复原版奥斯提。");

        // 5. AuthorOwned deduplication drops switcher actor without forcing Osty visible behind author Tom.
        var authorHost = new FakeRestSiteHost(initialOstyVisible: true);
        Require(RestSiteCompanionCoordinator.Apply(authorHost, RestSiteCompanionTarget.Tom(TomJerryOstyCompat.ProviderId)),
            "挂载切换器汤姆应成功。");
        RestSiteCompanionCoordinator.Apply(authorHost, RestSiteCompanionTarget.AuthorOwned);
        Require(authorHost.ActiveActorCount == 0 && !authorHost.OriginalOstyVisible &&
                authorHost.SavedOstyVisibility == null,
            "让位给作者火堆汤姆时应移除切换器节点、清除保存标记且保持原版奥斯提隐藏。");
    }

    private sealed class FakeRestSiteHost(bool initialOstyVisible) : IRestSiteCompanionHost
    {
        private bool _ostyVisible = initialOstyVisible;

        public bool HasTomActor { get; private set; }
        public string? MountedPoroSkinId { get; private set; }
        public bool HasOriginalOsty => true;
        public bool? SavedOstyVisibility { get; set; }
        public bool FailNextAttach { get; set; }
        public int TomAttachCount { get; private set; }
        public int PoroAttachCount { get; private set; }
        public bool OstyWasShownDuringTransition { get; private set; }
        public List<string> Events { get; } = [];
        public int ActiveActorCount => (HasTomActor ? 1 : 0) + (MountedPoroSkinId != null ? 1 : 0);

        public bool OriginalOstyVisible
        {
            get => _ostyVisible;
            set
            {
                if (value && !_ostyVisible)
                {
                    OstyWasShownDuringTransition = true;
                }
                _ostyVisible = value;
            }
        }

        public void ClearTransientHistory()
        {
            OstyWasShownDuringTransition = false;
            Events.Clear();
        }

        public void RemoveTomActor()
        {
            Events.Add("remove_tom");
            HasTomActor = false;
        }

        public void RemovePoroActor()
        {
            Events.Add("remove_poro");
            MountedPoroSkinId = null;
        }

        public bool TryAttachTomActor()
        {
            Events.Add("attach_tom");
            if (FailNextAttach)
            {
                FailNextAttach = false;
                return false;
            }

            HasTomActor = true;
            TomAttachCount++;
            return true;
        }

        public bool TryAttachPoroActor(string skinId)
        {
            Events.Add("attach_poro:" + skinId);
            if (FailNextAttach)
            {
                FailNextAttach = false;
                return false;
            }

            MountedPoroSkinId = skinId;
            PoroAttachCount++;
            return true;
        }
    }

    private static MethodBase[] Calls(MethodBase method) =>
        PatchProcessor.GetCurrentInstructions(method)
            .Select(instruction => instruction.operand as MethodBase)
            .Where(target => target != null)
            .Select(target => target!)
            .ToArray();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
