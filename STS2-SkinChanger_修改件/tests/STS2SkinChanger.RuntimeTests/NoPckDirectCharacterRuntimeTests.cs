using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

public static class NoPckDirectCharacterRuntimeTests
{
    private const string DeclaredDualId = "SyntheticDualNoPck";
    private const string UndeclaredId = "SyntheticUndeclaredNoPck";
    private const string DispatchLiteralId = "SyntheticDispatchLiteralNoPck";
    private const string DepDllOnlyId = "SyntheticDepDllOnlyNoPck";
    private const string StaticAssignOnlyId = "SyntheticStaticAssignNoPck";
    private const string SidecarExplicitId = "SyntheticSidecarExplicitNoPck";
    private const string GameplayFlagId = "SyntheticGameplayFlagNoPck";
    private const string ContentModelId = "SyntheticContentModelNoPck";
    private const string AssetToolId = "SyntheticAssetToolNoPck";
    private const string PckDirectId = "SyntheticPckDirect";
    private const string PckCanonicalId = "SyntheticPckCanonical";
    private const string FullShopId = "SyntheticFullShopPack";
    private const string LegacyRoomHandlerId = "SyntheticLegacyRoomHandler";

    private static readonly List<(NMerchantCharacter[] Visuals, Player[] Players)> MerchantCallbackSnapshots = [];
    private static readonly List<(string ProviderId, int VisualCount, int PlayerCount)> LegacyCallbackSnapshots = [];
    private static Player? _stubLocalPlayer;

    internal static void Run()
    {
        var silence = AuditLogSilencer.Install();
        var root = Directory.CreateTempSubdirectory("sc-nopck-direct-runtime-");
        try
        {
            var gamePack = Path.Combine(root.FullName, "game.pck");
            PckArchive.Write(gamePack, BuildBaselineGamePack());

            var declaredMod = EmitSyntheticDllMod(root.FullName, DeclaredDualId, declareDualTargets: true);
            var undeclaredMod = EmitSyntheticDllMod(
                root.FullName,
                UndeclaredId,
                declareDualTargets: false,
                addLooseTexture: true);
            var dispatchLiteralMod = EmitSyntheticDllMod(
                root.FullName,
                DispatchLiteralId,
                declareDualTargets: false,
                addLooseTexture: true,
                addSkinPathDispatcherLiterals: true);
            var depDllOnlyMod = EmitSyntheticDllMod(
                root.FullName,
                DepDllOnlyId,
                declareDualTargets: false,
                addLooseTexture: true,
                addSidecarDependencyDllWithConstants: true);
            var staticAssignOnlyMod = EmitSyntheticDllMod(
                root.FullName,
                StaticAssignOnlyId,
                declareDualTargets: false,
                addLooseTexture: true,
                addStaticAssignedCharacterField: true);
            var sidecarExplicitMod = EmitSyntheticDllMod(
                root.FullName,
                SidecarExplicitId,
                declareDualTargets: true,
                addSidecarCardArtBundle: true);
            var gameplayMod = EmitSyntheticDllMod(
                root.FullName,
                GameplayFlagId,
                declareDualTargets: true,
                affectsGameplay: true);
            var contentMod = EmitSyntheticDllMod(
                root.FullName,
                ContentModelId,
                declareDualTargets: true,
                defineContentModel: true);
            var assetToolMod = EmitSyntheticDllMod(
                root.FullName,
                AssetToolId,
                declareDualTargets: true,
                patchAssetCache: true);
            var pckDirectMod = EmitSyntheticDllMod(
                root.FullName,
                PckDirectId,
                declareDualTargets: true,
                pckFiles: new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
                {
                    ["res://custom_skins/private_actor.tscn"] =
                        Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Actor\" type=\"Node2D\"]\n")
                });
            var pckCanonicalMod = EmitSyntheticDllMod(
                root.FullName,
                PckCanonicalId,
                declareDualTargets: false,
                patchRestSite: true,
                pckFiles: new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
                {
                    ["res://scenes/creature_visuals/defect.tscn"] =
                        Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"DefectSkin\" type=\"Node2D\"]\n")
                });
            var fullShopMod = EmitSyntheticDllMod(
                root.FullName,
                FullShopId,
                declareDualTargets: false,
                pckFiles: new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
                {
                    ["res://scenes/creature_visuals/ironclad.tscn"] =
                        Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"IroncladFullShop\" type=\"Node2D\"]\n")
                });

            var mods = new[]
            {
                declaredMod,
                undeclaredMod,
                dispatchLiteralMod,
                depDllOnlyMod,
                staticAssignOnlyMod,
                sidecarExplicitMod,
                gameplayMod,
                contentMod,
                assetToolMod,
                pckDirectMod,
                pckCanonicalMod,
                fullShopMod
            };

            VerifyProbeAndCatalog(gamePack, mods);

            using var catalog = SkinCatalog.Build(gamePack, mods);
            VerifyDirectCharacterMerchantSlotReplay(catalog);
            VerifyStrictPlayerRuntimeQueryAndSaveLoadPersistence(catalog, root.FullName);
            VerifyControlledReplayAndSharedEntryIsolation(catalog);
            VerifyLobbyAndSnapshotPortraitParity(catalog);
            VerifyActiveLegacyResolveRunPortraitPriority(catalog);
        }
        finally
        {
            try { root.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        Console.WriteLine("No-PCK direct character runtime, strict player query, persistence & merchant slot replay tests passed.");
    }

    private static void VerifyProbeAndCatalog(string gamePack, IReadOnlyList<SkinModDescriptor> mods)
    {
        var probes = SkinCatalog.ProbeSkinProviders(mods, gamePack);

        var declaredProbe = probes.SingleOrDefault(p => p.Id == DeclaredDualId);
        Require(declaredProbe != null &&
                declaredProbe.VisualGroupCount == 2 &&
                declaredProbe.ServedGroupIds != null &&
                declaredProbe.ServedGroupIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
                    .SetEquals(["ironclad", "silent"]),
            $"声明了双角色常量的新无 PCK 外观包必须探测为 VisualGroupCount=2 且 ServedGroupIds={{ironclad,silent}}，实际：{declaredProbe}");

        var sidecarProbe = probes.SingleOrDefault(p => p.Id == SidecarExplicitId);
        Require(sidecarProbe != null &&
                sidecarProbe.VisualGroupCount == 2 &&
                sidecarProbe.CardAssetCount >= 1 &&
                sidecarProbe.ServedGroupIds != null &&
                sidecarProbe.ServedGroupIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
                    .SetEquals(["ironclad", "silent"]),
            $"带侧车 *.cardartpack.json 与显式角色常量的无 PCK 包仍必须合并识别两个角色组，实际：{sidecarProbe}");

        foreach (var fallbackId in new[] { UndeclaredId, DispatchLiteralId, DepDllOnlyId, StaticAssignOnlyId })
        {
            var fallbackProbe = probes.SingleOrDefault(p => p.Id == fallbackId);
            Require(fallbackProbe != null &&
                    fallbackProbe.VisualGroupCount == 1 &&
                    (fallbackProbe.ServedGroupIds?.Count ?? 0) == 0,
                $"仅靠兜底启发且无主 DLL 显式字符串常量的无 PCK 包（{fallbackId}）必须保留 :1152 隔离兜底（VisualGroupCount=1, ServedGroupIds=[]），实际：{fallbackProbe}");
        }

        Require(probes.All(p => p.Id != GameplayFlagId && p.Id != ContentModelId && p.Id != AssetToolId),
            "Gameplay 标记、内容扩展包、资产管线工具包即便带有双角色常量也不得被按皮肤探测接管。");

        // 带 PCK 且声明双角色的直连包走 CountProbeVisualGroups -> AddDirectCharacterRuntimeProviderOptions，保持 HEAD 原输出。
        var pckDirectProbe = probes.SingleOrDefault(p => p.Id == PckDirectId);
        Require(pckDirectProbe != null &&
                pckDirectProbe.VisualGroupCount == 2 &&
                pckDirectProbe.ServedGroupIds != null &&
                pckDirectProbe.ServedGroupIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
                    .SetEquals(["ironclad", "silent"]),
            $"带 PCK 且声明双角色的直连包探测必须保持 HEAD 基线输出，实际：{pckDirectProbe}");

        var pckCanonicalProbe = probes.SingleOrDefault(p => p.Id == PckCanonicalId);
        Require(pckCanonicalProbe != null &&
                pckCanonicalProbe.ServedGroupIds != null &&
                pckCanonicalProbe.ServedGroupIds.Contains("defect", StringComparer.OrdinalIgnoreCase),
            "带 PCK 的常规角色包探测行为不得改变。");

        using var catalog = SkinCatalog.Build(gamePack, mods);
        var ironcladGroup = catalog.Groups.Single(g => g.Id == "ironclad");
        var silentGroup = catalog.Groups.Single(g => g.Id == "silent");
        var defectGroup = catalog.Groups.Single(g => g.Id == "defect");

        foreach (var expectedDirectNoPckId in new[] { DeclaredDualId, SidecarExplicitId })
        {
            var ironOpt = ironcladGroup.Options.SingleOrDefault(o => o.Id == expectedDirectNoPckId);
            var silentOpt = silentGroup.Options.SingleOrDefault(o => o.Id == expectedDirectNoPckId);
            Require(ironOpt != null &&
                    silentOpt != null &&
                    ironOpt.Assets.Count == 0 &&
                    silentOpt.Assets.Count == 0 &&
                    ironOpt.IsRuntimeProvider &&
                    silentOpt.IsRuntimeProvider &&
                    ironOpt.IsDirectCharacterRuntimeProvider &&
                    silentOpt.IsDirectCharacterRuntimeProvider,
                $"声明双角色常量的无 PCK 包（{expectedDirectNoPckId}）必须在 ironclad 和 silent 各自登记零资源直连运行时选项。");
            Require(defectGroup.Options.All(o => o.Id != expectedDirectNoPckId),
                $"未声明的角色组（defect）不得混入 {expectedDirectNoPckId}。");
            Require(catalog.ProviderUsesDirectCharacterRuntime(expectedDirectNoPckId) &&
                    catalog.ProviderUsesNoPckDirectCharacterRuntime(expectedDirectNoPckId) &&
                    !catalog.ProviderUsesFullRuntime(expectedDirectNoPckId),
                $"{expectedDirectNoPckId} 必须同时标记为 DirectCharacterRuntime 与 NoPckDirectCharacterRuntime，且不得混为 FullRuntime。");
            Require(catalog.GetRuntimeProviderGroups(expectedDirectNoPckId)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                        .SetEquals(["ironclad", "silent"]),
                $"GetRuntimeProviderGroups({expectedDirectNoPckId}) 必须精确返回两个声明角色组。");
        }

        Require(catalog.Groups.SelectMany(g => g.Options).All(o =>
                o.Id != UndeclaredId &&
                o.Id != DispatchLiteralId &&
                o.Id != DepDllOnlyId &&
                o.Id != StaticAssignOnlyId &&
                o.Id != GameplayFlagId &&
                o.Id != ContentModelId &&
                o.Id != AssetToolId),
            "只有分派字面量、仅依赖 DLL 声明、仅有静态赋值、无声明与排除项均不得进入下拉选项。");

        var pckDirectIron = ironcladGroup.Options.SingleOrDefault(o => o.Id == PckDirectId);
        var pckDirectSilent = silentGroup.Options.SingleOrDefault(o => o.Id == PckDirectId);
        Require(pckDirectIron != null && pckDirectSilent != null &&
                pckDirectIron.IsDirectCharacterRuntimeProvider &&
                pckDirectSilent.IsDirectCharacterRuntimeProvider &&
                catalog.ProviderUsesDirectCharacterRuntime(PckDirectId) &&
                !catalog.ProviderUsesNoPckDirectCharacterRuntime(PckDirectId),
            "带 PCK 的直连角色包仍应在声明组登记为 DirectCharacterRuntime，且不得混入无 PCK 直连排除集合。");

        var pckCanonicalDefect = defectGroup.Options.SingleOrDefault(o => o.Id == PckCanonicalId);
        Require(pckCanonicalDefect != null &&
                !pckCanonicalDefect.IsDirectCharacterRuntimeProvider &&
                pckCanonicalDefect.Assets.ContainsKey("res://scenes/creature_visuals/defect.tscn") &&
                !catalog.ProviderUsesDirectCharacterRuntime(PckCanonicalId),
            "带 PCK 的常规皮肤包必须保持原分组与非直连运行时语义。");
    }

    private static void VerifyDirectCharacterMerchantSlotReplay(SkinCatalog catalog)
    {
        var loaderType = typeof(ManagedSkinModLoader);
        var serviceType = typeof(SkinService);
        var syncType = typeof(MultiplayerSkinSync);

        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(serviceType, "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);

        var syncFieldNames = new[]
        {
            "_netService", "_inRun", "_hasActiveRunAppearanceState"
        };
        var previousSyncFields = syncFieldNames.ToDictionary(
            name => name,
            name => AccessTools.Field(syncType, name).GetValue(null));

        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections").GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes").GetValue(null)!;
        var savedRuntimes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in new[] { DeclaredDualId, PckDirectId, FullShopId, LegacyRoomHandlerId })
        {
            if (activeRuntimes.Contains(id))
            {
                savedRuntimes[id] = activeRuntimes[id];
            }
        }

        var runtimeType = loaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
        var patchType = loaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
        var kindType = loaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
        var postfixKind = Enum.Parse(kindType, "Postfix");

        object BuildRoomReadyRuntime(MethodInfo callback)
        {
            var mPatch = Activator.CreateInstance(
                patchType,
                AccessTools.Method(typeof(NMerchantRoom), nameof(NMerchantRoom._Ready))!,
                callback,
                postfixKind,
                400,
                Array.Empty<string>(),
                Array.Empty<string>(),
                false)!;
            var nodeReadyArr = Array.CreateInstance(patchType, 1);
            nodeReadyArr.SetValue(mPatch, 0);
            var emptyArr = Array.CreateInstance(patchType, 0);
            var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
            AccessTools.Field(runtimeType, "<Patches>k__BackingField")!.SetValue(rt, emptyArr);
            AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField")!.SetValue(rt, nodeReadyArr);
            AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!
                .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!.FieldType));
            return rt;
        }

        var harmony = new Harmony("sc.tests.nopck-merchant-slot-replay");
        try
        {
            foreach (var method in typeof(STS2SkinChanger.Entry).Assembly
                         .GetType("STS2SkinChanger.Core.ModLog", true)!
                         .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(m => m.Name is "Info" or "Warn" or "Error"))
            {
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(SkipLog)));
            }

            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubIsInstanceValidTrue)));
            harmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubGetParentNull)));
            harmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.BeginSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));
            harmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.EndSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));
            harmony.Patch(AccessTools.Method(loaderType, "GetTrackedNodeReadyAdditions"),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubEmptyTracked)));
            harmony.Patch(AccessTools.Method(typeof(MerchantRuntimeAppearance), "TrackProviderRoots"),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));
            harmony.Patch(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.GetLocalPlayer)),
                prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubLocalPlayerMethod)));

            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
            var config = new SkinConfig();
            config.Selections["ironclad"] = DeclaredDualId;
            config.Selections["silent"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config]);
            configLoadedField.SetValue(null, true);

            var host = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
            AccessTools.Field(syncType, "_netService").SetValue(null, host);
            AccessTools.Field(syncType, "_inRun").SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState").SetValue(null, true);
            manual.Clear();

            activeRuntimes[DeclaredDualId] = BuildRoomReadyRuntime(
                AccessTools.Method(typeof(NoPckDirectCharacterRuntimeTests), nameof(RecordMerchantRoomReadyPostfix))!);
            activeRuntimes[PckDirectId] = BuildRoomReadyRuntime(
                AccessTools.Method(typeof(NoPckDirectCharacterRuntimeTests), nameof(RecordPckDirectReadyPostfix))!);
            activeRuntimes[FullShopId] = BuildRoomReadyRuntime(
                AccessTools.Method(typeof(NoPckDirectCharacterRuntimeTests), nameof(RecordFullShopReadyPostfix))!);
            activeRuntimes[LegacyRoomHandlerId] = BuildRoomReadyRuntime(
                AccessTools.Method(typeof(NoPckDirectCharacterRuntimeTests), nameof(RecordLegacyRoomHandlerReadyPostfix))!);

            var playerA = CreateSyntheticPlayer<Ironclad>(1001UL, "IRONCLAD");
            var playerB = CreateSyntheticPlayer<Ironclad>(2002UL, "IRONCLAD");
            var playerC = CreateSyntheticPlayer<Silent>(3003UL, "SILENT");
            _stubLocalPlayer = playerA;

            manual[(playerA.NetId, "IRONCLAD")] = ("ironclad", DeclaredDualId);
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
            manual[(playerC.NetId, "SILENT")] = ("silent", SkinCatalog.BaseOptionId);

            var merchantRoomType = typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom);
            var merchantRoom = (NMerchantRoom)FakeGodot(merchantRoomType);
            var visualA = FakeGodot<NMerchantCharacter>();
            var visualB = FakeGodot<NMerchantCharacter>();
            var visualC = FakeGodot<NMerchantCharacter>();
            var merchantVisuals = new List<NMerchantCharacter> { visualA, visualB, visualC };
            var merchantPlayers = new List<Player> { playerA, playerB, playerC };
            AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals")!.SetValue(merchantRoom, merchantVisuals);
            AccessTools.Field(typeof(NMerchantRoom), "_players")!.SetValue(merchantRoom, merchantPlayers);

            Require(MerchantRuntimeAppearance.GetSelectedLocalCharacterProvider() == null,
                "直连角色提供者不得进入 GetSelectedLocalCharacterProvider()，避免误影响假商人与无槽位回退。");

            // 1. Replay only Player A (Ironclad with DeclaredDualId): sees strictly [visualA] + [playerA], then restores lists.
            MerchantCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerA, visualA, "ironclad", [], slotIndex: 0);
            Require(MerchantCallbackSnapshots.Count == 1 &&
                    MerchantCallbackSnapshots[0].Visuals.Length == 1 &&
                    ReferenceEquals(MerchantCallbackSnapshots[0].Visuals[0], visualA) &&
                    MerchantCallbackSnapshots[0].Players.Length == 1 &&
                    ReferenceEquals(MerchantCallbackSnapshots[0].Players[0], playerA),
                "对已选直连皮肤的玩家 A 重放商店行为时，必须传入严格隔离后的单槽视觉与玩家列表。");
            Require(merchantVisuals.SequenceEqual([visualA, visualB, visualC]) &&
                    merchantPlayers.SequenceEqual([playerA, playerB, playerC]),
                "商店重放结束后必须恢复完整 PlayerVisuals 与 _players 列表。");

            // 2. Replay Player B (same Ironclad, selected vanilla __base__): 0 callbacks.
            MerchantCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerB, visualB, "ironclad", [], slotIndex: 1);
            Require(MerchantCallbackSnapshots.Count == 0,
                "同职业队友 B 选原版时，商店槽位重放绝不能触发玩家 A 的直连皮肤。");

            // 3. Replay Player C (Silent __base__ -> DeclaredDualId): 0 before switch, 1 strictly isolated after switch.
            MerchantCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerC, visualC, "silent", [], slotIndex: 2);
            Require(MerchantCallbackSnapshots.Count == 0,
                "盗贼尚未选中直连皮肤时，商店槽位重放不得提前触发。");

            manual[(playerC.NetId, "SILENT")] = ("silent", DeclaredDualId);
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerC, visualC, "silent", [], slotIndex: 2);
            Require(MerchantCallbackSnapshots.Count == 1 &&
                    MerchantCallbackSnapshots[0].Visuals.Length == 1 &&
                    ReferenceEquals(MerchantCallbackSnapshots[0].Visuals[0], visualC) &&
                    MerchantCallbackSnapshots[0].Players.Length == 1 &&
                    ReferenceEquals(MerchantCallbackSnapshots[0].Players[0], playerC),
                "队友 C 选中盗贼时，商店重放必须只作用于 C 的槽位。");

            // 4. Initial room replay: equal counts replay ONLY A & C (not B).
            MerchantCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayInitialMerchantRoomPlayerBehaviors(merchantRoom);
            Require(MerchantCallbackSnapshots.Count == 2 &&
                    ReferenceEquals(MerchantCallbackSnapshots[0].Players[0], playerA) &&
                    ReferenceEquals(MerchantCallbackSnapshots[1].Players[0], playerC),
                "冷进商店初始化重放（双表等长时）必须只对选了直连皮肤的槽位执行。");

            // 5. Unequal tables WITH a local full-runtime provider: common prefix preserves FullShopId slot replay,
            //    does not fall through to whole-room wildcard replay, and filters out direct character runtime (DeclaredDualId).
            config.Selections["ironclad"] = FullShopId;
            manual[(playerA.NetId, "IRONCLAD")] = ("ironclad", FullShopId);
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
            manual[(playerC.NetId, "SILENT")] = ("silent", DeclaredDualId);
            merchantPlayers.Clear();
            merchantPlayers.AddRange([playerA, playerC, playerB]); // 3 players
            merchantVisuals.Clear();
            merchantVisuals.AddRange([visualA, visualC]); // 2 visuals (unequal length!)

            MerchantCallbackSnapshots.Clear();
            LegacyCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayInitialMerchantRoomPlayerBehaviors(merchantRoom);
            Require(LegacyCallbackSnapshots.Count == 1 &&
                    LegacyCallbackSnapshots[0] == (FullShopId, 1, 1),
                $"有本机整包且 _players/PlayerVisuals 不等长时，必须按旧版共同前缀仅重放本机整包槽位，实际次数={LegacyCallbackSnapshots.Count}。");
            Require(MerchantCallbackSnapshots.Count == 0,
                "双表不等长时不可信任槽位，不得为新增直连皮肤触发回调。");

            // 6. Hot-refresh unequal-table & mismatched-slot protection (matching TryRefreshLocalPlayer :1674 and TryRefreshPlayer :1991):
            //    Calling ReplayMerchantRoomBehaviorForPlayer with default allowDirectCharacterRuntime=true must preserve FullShopId
            //    when FullShopId is selected, and reject DeclaredDualId when _players / PlayerVisuals counts differ or slot visual mismatches.
            MerchantCallbackSnapshots.Clear();
            LegacyCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerA, visualA, "ironclad", [], slotIndex: 0);
            Require(LegacyCallbackSnapshots.Count == 1 &&
                    LegacyCallbackSnapshots[0] == (FullShopId, 1, 1),
                $"两表不等长时热刷本机整包必须继续走 FullRuntime，实际={LegacyCallbackSnapshots.Count}。");
            Require(MerchantCallbackSnapshots.Count == 0,
                "两表不等长时热刷本机整包不得触发无 PCK 直连回调。");

            config.Selections["ironclad"] = DeclaredDualId;
            manual[(playerA.NetId, "IRONCLAD")] = ("ironclad", DeclaredDualId);
            MerchantCallbackSnapshots.Clear();
            LegacyCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerA, visualA, "ironclad", [], slotIndex: 0);
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerC, visualC, "silent", [], slotIndex: 1);
            Require(MerchantCallbackSnapshots.Count == 0,
                "两表不等长时（TryRefreshLocalPlayer / TryRefreshPlayer 默认参数调用）绝不得放行新增直连运行时重放。");

            merchantPlayers.Clear();
            merchantPlayers.AddRange([playerA, playerC]);
            merchantVisuals.Clear();
            merchantVisuals.AddRange([visualA, visualC]);
            MerchantCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, playerA, visualC, "ironclad", [], slotIndex: 0);
            Require(MerchantCallbackSnapshots.Count == 0,
                "槽位视觉引用与 _players 下标不匹配时，热刷入口也不得放行直连运行时重放。");

            // 7. Empty-list fallback WITHOUT local full-runtime provider + WITH existing PckDirect & LegacyRoomHandler:
            //    Both LegacyRoomHandler and existing PCK-backed direct character runtime (PckDirectId) still run via HEAD fallback,
            //    while ONLY the newly added no-PCK direct character runtime (DeclaredDualId) is filtered out!
            activeRuntimes.Remove(FullShopId);
            config.Selections["ironclad"] = SkinCatalog.BaseOptionId;
            config.Selections["silent"] = SkinCatalog.BaseOptionId;
            manual.Clear();
            merchantPlayers.Clear();
            merchantVisuals.Clear();
            merchantVisuals.Add(visualA);

            MerchantCallbackSnapshots.Clear();
            LegacyCallbackSnapshots.Clear();
            MerchantRuntimeAppearance.ReplayInitialMerchantRoomPlayerBehaviors(merchantRoom);
            Require(LegacyCallbackSnapshots.Count == 2 &&
                    LegacyCallbackSnapshots.Contains((LegacyRoomHandlerId, 1, 0)) &&
                    LegacyCallbackSnapshots.Contains((PckDirectId, 1, 0)),
                $"无本机整包且 _players 为空时，既有活跃房间处理器（{LegacyRoomHandlerId}）与既有带 PCK 直连包（{PckDirectId}）必须同时保留，实际={string.Join(", ", LegacyCallbackSnapshots)}。");
            Require(MerchantCallbackSnapshots.Count == 0,
                "无本机整包空表兜底重放绝不能放行新增的无 PCK 直连角色提供者。");
        }
        finally
        {
            _stubLocalPlayer = null;
            MerchantCallbackSnapshots.Clear();
            LegacyCallbackSnapshots.Clear();
            harmony.UnpatchAll(harmony.Id);
            manual.Clear();
            foreach (DictionaryEntry entry in oldManual)
            {
                manual[entry.Key] = entry.Value;
            }

            foreach (var id in new[] { DeclaredDualId, PckDirectId, FullShopId, LegacyRoomHandlerId })
            {
                if (savedRuntimes.TryGetValue(id, out var existing))
                {
                    activeRuntimes[id] = existing;
                }
                else
                {
                    activeRuntimes.Remove(id);
                }
            }

            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(syncType, name).SetValue(null, value);
            }

            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
        }
    }

    private static void VerifyStrictPlayerRuntimeQueryAndSaveLoadPersistence(
        SkinCatalog catalog,
        string tempRoot)
    {
        var serviceType = typeof(SkinService);
        var syncType = typeof(MultiplayerSkinSync);

        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(serviceType, "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var behaviorScopeField = AccessTools.Field(serviceType, "_runtimeProviderBehaviorScope")!;
        var previousBehaviorScope = behaviorScopeField.GetValue(null);

        var previousResolver = MultiplayerRunAppearanceStore.RecordPathResolverForTests;
        var previousSyncFields = new[]
        {
            "_netService", "_inRun", "_hasActiveRunAppearanceState", "_activeRunIdentity"
        }.ToDictionary(
            name => name,
            name => AccessTools.Field(syncType, name)!.GetValue(null));

        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(syncType, "TeammateBodySnapshots")!.GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var baseline = (IDictionary)AccessTools.Field(syncType, "BaselineSelections")!.GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var sessionChars = (IDictionary)AccessTools.Field(syncType, "SessionPlayerCharacters")!.GetValue(null)!;
        var oldSessionChars = sessionChars.Cast<DictionaryEntry>().ToArray();

        try
        {
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
            var config = new SkinConfig();
            config.Selections["ironclad"] = DeclaredDualId;
            config.Selections["silent"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config]);
            configLoadedField.SetValue(null, true);

            var host = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
            AccessTools.Field(syncType, "_netService")!.SetValue(null, host);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, false);
            AccessTools.Field(syncType, "_activeRunIdentity")!.SetValue(null, "test-run-680");
            manual.Clear();
            snapshots.Clear();
            baseline.Clear();
            sessionChars.Clear();

            var playerA = CreateSyntheticPlayer<Ironclad>(1001UL, "IRONCLAD"); // local
            var playerB = CreateSyntheticPlayer<Ironclad>(2002UL, "IRONCLAD"); // teammate vanilla
            var playerC = CreateSyntheticPlayer<Silent>(3003UL, "SILENT");     // teammate manual thief
            var playerD = CreateSyntheticPlayer<Ironclad>(4004UL, "IRONCLAD"); // unresolved teammate
            var playerE = CreateSyntheticPlayer<Ironclad>(5005UL, "IRONCLAD"); // verified live teammate without manual override

            sessionChars[playerA.NetId] = playerA.Character;
            sessionChars[playerB.NetId] = playerB.Character;
            sessionChars[playerC.NetId] = playerC.Character;

            // 1. Local selects Knight + Teammate C manually assigned Thief (both resolved via strict contract + reflection).
            manual[(playerC.NetId, "SILENT")] = ("silent", DeclaredDualId);
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);

            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerA, "ironclad", out var pA) &&
                    string.Equals(pA, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                $"本机玩家 A 选姬骑士时，TryGetPlayerSelectedRuntimeProvider 必须返回 true + {DeclaredDualId}，实际={pA}。");
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerC, "silent", out var pC) &&
                    string.Equals(pC, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                $"本机给队友 C 手选盗贼时，TryGetPlayerSelectedRuntimeProvider 必须返回 true + {DeclaredDualId}，实际={pC}。");

            var reflectedTryQuery = syncType.GetMethod(
                nameof(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: [typeof(Player), typeof(string), typeof(string).MakeByRefType()],
                modifiers: null)!;
            object?[] rArgs = [playerC, "silent", null];
            Require((bool)reflectedTryQuery.Invoke(null, rArgs)! &&
                    string.Equals(rArgs[2] as string, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                "§5.8 反射调用 TryGetPlayerSelectedRuntimeProvider 必须完整返回队友手选盗贼。");

            // 1b. Task B: GetActiveRuntimeProviders uses HEAD GetRuntimeProviderGroups; acceptance is that
            // selected local/teammate player draws its selection while unselected player is never overwritten.
            config.Selections["ironclad"] = SkinCatalog.BaseOptionId;
            config.Selections["silent"] = DeclaredDualId;
            manual.Clear();
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
            manual[(playerC.NetId, "SILENT")] = ("silent", DeclaredDualId);
            behaviorScopeField.SetValue(null, new RuntimeProviderScope(["ironclad", "silent"], []));
            var getActive = AccessTools.Method(serviceType, "GetActiveRuntimeProviders", [typeof(SkinCatalog)])!;
            var activeProviders = (IReadOnlySet<string>)getActive.Invoke(null, [catalog])!;
            Require(activeProviders.Contains(DeclaredDualId),
                "存在选中盗贼时，HEAD 策略下 DeclaredDualId 必须进入激活候选。");
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerA, "ironclad", out var pABase) &&
                    pABase == null,
                "本地选原版铁甲时，盗贼激活绝不得覆盖本机铁甲（须返回 true + null）。");
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pBBase) &&
                    pBBase == null,
                "队友 B 铁甲选原版时，绝不得被盗贼或本机选择覆盖。");
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerC, "silent", out var pCSilent) &&
                    string.Equals(pCSilent, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                "队友 C 手选盗贼时，必须命中 DeclaredDualId。");

            // Restore local selection & baseline for scenarios 2-4.
            config.Selections["ironclad"] = DeclaredDualId;
            config.Selections["silent"] = SkinCatalog.BaseOptionId;
            behaviorScopeField.SetValue(null, previousBehaviorScope);
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);

            // 2. Teammate B manually assigned Vanilla or FullShopId + groupId mismatch guard.
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pBVanilla) &&
                    pBVanilla == null,
                $"队友 B 手选原版时，TryGetPlayerSelectedRuntimeProvider 必须返回 true 且 providerId == null，实际={pBVanilla}。");

            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", FullShopId);
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pBOther) &&
                    string.Equals(pBOther, FullShopId, StringComparison.OrdinalIgnoreCase),
                $"队友 B 手选整包 {FullShopId} 时，TryGetPlayerSelectedRuntimeProvider 必须返回 {FullShopId}，实际={pBOther}。");

            Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerC, "ironclad", out var pWrongGroup) &&
                    pWrongGroup == null,
                "传入与玩家角色不匹配的 groupId 时，必须返回 false 且 providerId == null。");

            // 3. Task A: Unresolved teammate D must still return false even when active baseline exists,
            //    without creating TeammateBodySnapshots; wrong character on an existing NetId must return false;
            //    unattached _netService == null with unconfirmed identity must return false;
            //    verified live teammate E inherits active baseline read-only without mutating snapshots.
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);
            baseline["ironclad"] = DeclaredDualId;
            baseline["silent"] = DeclaredDualId;
            var snapshotCountBefore = snapshots.Count;

            Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerD, "ironclad", out var pDTop) &&
                    pDTop == null && snapshots.Count == snapshotCountBefore,
                "已有活动基线且本机选本包时，未知 ID 队友 D 仍必须返回 false 且不得新增快照记录。");

            var wrongSeatPlayer = CreateSyntheticPlayer<Ironclad>(playerC.NetId, "IRONCLAD");
            Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(wrongSeatPlayer, "ironclad", out var pWrongSeat) &&
                    pWrongSeat == null && snapshots.Count == snapshotCountBefore,
                "已知 NetId 但角色与登记席位不匹配时，严格查询必须返回 false 且不改快照。");

            using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(playerC.NetId, playerC.Character))
            {
                Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerD, "ironclad", out var pDNested) &&
                        pDNested == null && snapshots.Count == snapshotCountBefore,
                    "外层已套队友 C 作用域时，未建立投影的队友 D 仍必须返回 false（禁止泄漏外层或本机选择）。");
                Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerA, "ironclad", out var pLocalNested) &&
                        string.Equals(pLocalNested, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                    "外层已套队友作用域时，查询本机玩家 A 仍须遮蔽外层并返回本机选中皮肤。");
            }

            sessionChars[playerE.NetId] = playerE.Character;
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerE, "ironclad", out var pEBaseline) &&
                    string.Equals(pEBaseline, DeclaredDualId, StringComparison.OrdinalIgnoreCase) &&
                    snapshots.Count == snapshotCountBefore,
                "真实在场且尚未手选的队友 E 在活动基线下可继承开局基线（纯只读不写快照表）。");
            sessionChars.Remove(playerE.NetId);

            // Service unattached (_netService == null) with unconfirmed identity must NOT classify teammate as local.
            AccessTools.Field(syncType, "_netService")!.SetValue(null, null);
            try
            {
                Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pBDetached) &&
                        pBDetached == null,
                    "_netService 为空且身份无法确认时，传入队友不得被误判为本机玩家。");
            }
            finally
            {
                AccessTools.Field(syncType, "_netService")!.SetValue(null, host);
                AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, false);
                baseline.Clear();
            }

            // Task A (#688): Authoritative roster exclusion & stale player.RunState must NEVER self-attest.
            var prevRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;
            var staleRunState = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
            AccessTools.Field(typeof(RunState), "_players")?.SetValue(staleRunState, new List<Player> { playerA, playerB });
            AccessTools.Field(typeof(RunState), "<Players>k__BackingField")?.SetValue(staleRunState, new List<Player> { playerA, playerB });
            var playerRunStateField = AccessTools.Field(typeof(Player), "<RunState>k__BackingField") ??
                                      AccessTools.Field(typeof(Player), "_runState");
            playerRunStateField?.SetValue(playerB, staleRunState);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);
            baseline["ironclad"] = DeclaredDualId;
            sessionChars[playerB.NetId] = playerB.Character;
            try
            {
                var snapBeforeStale = snapshots.Count;
                // Authoritative live NRun roster only contains playerA & playerC (playerB removed/replaced).
                MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () =>
                    [(playerA.NetId, playerA.Character), (playerC.NetId, playerC.Character)];
                Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pStaleExclude) &&
                        pStaleExclude == null && snapshots.Count == snapBeforeStale,
                    "当前权威名单不含 B 但旧 B.RunState 仍含 B 时，严格查询必须返回 false/null 且不得新增快照。");

                // Unattached _netService == null + stale single-player RunState claiming only playerB, while live roster is empty -> false/null.
                AccessTools.Field(syncType, "_netService")!.SetValue(null, null);
                var staleSolo = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
                AccessTools.Field(typeof(RunState), "_players")?.SetValue(staleSolo, new List<Player> { playerB });
                AccessTools.Field(typeof(RunState), "<Players>k__BackingField")?.SetValue(staleSolo, new List<Player> { playerB });
                playerRunStateField?.SetValue(playerB, staleSolo);
                MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => [];
                Require(!MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pStaleSolo) &&
                        pStaleSolo == null,
                    "服务未挂接且当前局无席位时，旧对象的单人旧 RunState 绝不能自证为本机。");
            }
            finally
            {
                playerRunStateField?.SetValue(playerB, null);
                MultiplayerSkinSync.ActiveRunPlayersResolverForTests = prevRosterResolver;
                AccessTools.Field(syncType, "_netService")!.SetValue(null, host);
                AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, false);
                baseline.Clear();
            }

            // 4. Save/Load persistence of teammate manual assignment for zero-asset DirectCharacterRuntime option.
            var savePath = Path.Combine(tempRoot, "mp_appearance_test.json");
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = _ => savePath;
            baseline["ironclad"] = DeclaredDualId;
            baseline["silent"] = SkinCatalog.BaseOptionId;
            manual[(playerB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
            manual[(playerC.NetId, "SILENT")] = ("silent", DeclaredDualId);

            var buildRecord = AccessTools.Method(syncType, "BuildAppearanceRecordLocked", [typeof(string), typeof(ulong)])!;
            var record = (MultiplayerRunAppearanceState)buildRecord.Invoke(null, ["test-run-680", playerA.NetId])!;
            MultiplayerRunAppearanceStore.Save(savePath, record);
            Require(File.Exists(savePath), "联机外观状态文件必须成功落盘。");

            manual.Clear();
            snapshots.Clear();
            baseline.Clear();

            var loaded = MultiplayerRunAppearanceStore.LoadMatching(savePath, "test-run-680");
            Require(loaded != null, "LoadMatching 必须读回同 runIdentity 的联机外观记录。");

            var validateMethod = AccessTools.Method(syncType, "ValidateRestoredRecord")!;
            object?[] vArgs =
            [
                loaded!,
                new (ulong PlayerId, CharacterModel Character)[]
                {
                    (playerA.NetId, playerA.Character),
                    (playerB.NetId, playerB.Character),
                    (playerC.NetId, playerC.Character)
                },
                playerA.NetId,
                null,
                null,
                null,
                null,
                0
            ];
            validateMethod.Invoke(null, vArgs);

            var degradedCount = (int)vArgs[7]!;
            Require(degradedCount == 0,
                $"零资源直连运行时选项（{DeclaredDualId}）读档恢复不得被降级，实际 degraded={degradedCount}。");

            var restoredBaseline = (Dictionary<string, string>)vArgs[3]!;
            var restoredManualBodies = (Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>)vArgs[5]!;
            foreach (var pair in restoredBaseline)
            {
                baseline[pair.Key] = pair.Value;
            }
            foreach (var pair in restoredManualBodies)
            {
                manual[pair.Key] = pair.Value;
            }
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);

            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerC, "silent", out var pCRestored) &&
                    string.Equals(pCRestored, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                $"读档恢复后队友 C 的手选盗贼必须继续生效，实际={pCRestored}。");
            Require(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(playerB, "ironclad", out var pBRestored) &&
                    pBRestored == null,
                $"读档恢复后队友 B 的手选原版必须继续生效，实际={pBRestored}。");
        }
        finally
        {
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = previousResolver;
            behaviorScopeField.SetValue(null, previousBehaviorScope);

            void RestoreDictionary(IDictionary dict, DictionaryEntry[] saved)
            {
                dict.Clear();
                foreach (var entry in saved)
                {
                    dict[entry.Key] = entry.Value;
                }
            }

            RestoreDictionary(manual, oldManual);
            RestoreDictionary(snapshots, oldSnapshots);
            RestoreDictionary(baseline, oldBaseline);
            RestoreDictionary(sessionChars, oldSessionChars);

            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(syncType, name)!.SetValue(null, value);
            }

            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
        }
    }

    private static Texture2D? _replayCustomIconTex;
    private static Texture2D? _legacyOldIconTex;
    private static Texture2D? _prioritySceneIconTex;
    private static Texture2D? _priorityGetterIconTex;
    private static int _priorityIconGetterCalls;
    private static int _priorityIconTextureCalls;
    private static int _priorityLegacyCallbackCalls;
    private static Assembly? _activeLegacyTestAssembly;
    private static SkinChangerStorage? _replayStorage;
    private static int _replayVoiceCalls;
    private static Action<string, object, NCreatureVisuals>? _controlledVisualSpy;
    private static readonly HashSet<ulong> VoiceOwnedPlayers = [];

    private static bool ThrowHeadlessRuntimeResourceStub() =>
        throw new InvalidOperationException("headless runtime resources skipped");

    private static bool StubStorage(ref SkinChangerStorage __result)
    {
        __result = _replayStorage!;
        return false;
    }

    private static bool StubBeginRuntimeResourceScopeNull(ref IDisposable? __result)
    {
        __result = null;
        return false;
    }

    private static bool StubBoolFalse(ref bool __result) { __result = false; return false; }

    private static bool StubBoolTrue(ref bool __result) { __result = true; return false; }

    private static bool StubResolveVariantNull(ref string? __result) { __result = null; return false; }

    private static bool StubFinishVisualPassThrough(NCreatureVisuals original, NCreatureVisuals replacement, ref NCreatureVisuals __result)
    {
        __result = replacement ?? original;
        return false;
    }

    private static bool InterceptControlledVisualPostfix(string providerId, object model, ref NCreatureVisuals visuals)
    {
        if (_controlledVisualSpy != null &&
            string.Equals(providerId, DeclaredDualId, StringComparison.OrdinalIgnoreCase))
        {
            _controlledVisualSpy(providerId, model, visuals);
            return false;
        }

        return true;
    }

    private static bool StubGetActiveProviderAssembly(string providerId, ref Assembly? __result)
    {
        if (_activeLegacyTestAssembly != null &&
            string.Equals(providerId, DeclaredDualId, StringComparison.OrdinalIgnoreCase))
        {
            __result = _activeLegacyTestAssembly;
            return false;
        }

        return true;
    }

    private static bool StubCharacterIconScene(ref Control? __result)
    {
        _priorityIconGetterCalls++;
        __result = FakeGodot<TextureRect>();
        return false;
    }

    private static bool StubCharacterIconTextureGetter(ref Texture2D? __result)
    {
        _priorityIconTextureCalls++;
        __result = _priorityGetterIconTex;
        return false;
    }

    private static bool StubEnumerateTextureRects(Node root, ref IEnumerable<TextureRect> __result)
    {
        __result = root is TextureRect rect ? [rect] : [];
        return false;
    }

    private static bool StubTextureRectVisibleTrue(ref bool __result) { __result = true; return false; }
    private static bool StubTextureRectGetTexturePriority(ref Texture2D? __result) { __result = _prioritySceneIconTex; return false; }

    public static void SyntheticControlledIconPostfix(CharacterModel __instance, ref Texture2D __result)
    {
        var groupId = __instance.Id.Entry.ToLowerInvariant();
        if (SkinService.TryGetControlledReplayRuntimeProvider(groupId, out var providerId) &&
            string.Equals(providerId, DeclaredDualId, StringComparison.OrdinalIgnoreCase) &&
            _replayCustomIconTex != null)
        {
            __result = _replayCustomIconTex;
        }
    }

    public static void SyntheticLegacyIconPostfix(CharacterModel __instance, ref Texture2D __result)
    {
        _priorityLegacyCallbackCalls++;
        if (_legacyOldIconTex != null)
        {
            __result = _legacyOldIconTex;
        }
    }

    private static Assembly BuildDynamicIconPostfixAssembly(string assemblyName, MethodInfo targetMethod)
    {
        var asm = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var mod = asm.DefineDynamicModule(assemblyName);
        var patchAttrCtor = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string), typeof(MethodType)])!;
        var postfixAttrCtor = typeof(HarmonyPostfix).GetConstructor(Type.EmptyTypes)!;
        var patchType = mod.DefineType($"{assemblyName}.IconPatch",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        patchType.SetCustomAttribute(new CustomAttributeBuilder(
            patchAttrCtor, [typeof(CharacterModel), nameof(CharacterModel.IconTexture), MethodType.Getter]));
        var mb = patchType.DefineMethod("Postfix", MethodAttributes.Public | MethodAttributes.Static, typeof(void),
            [typeof(CharacterModel), typeof(Texture2D).MakeByRefType()]);
        mb.DefineParameter(1, ParameterAttributes.None, "__instance");
        mb.DefineParameter(2, ParameterAttributes.None, "__result");
        mb.SetCustomAttribute(new CustomAttributeBuilder(postfixAttrCtor, []));
        var il = mb.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, targetMethod);
        il.Emit(OpCodes.Ret);
        patchType.CreateType();
        return asm;
    }

    private static Creature CreateSyntheticCreatureForPlayer(Player player)
    {
        var creature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")?.SetValue(creature, player);
        AccessTools.Field(typeof(Creature), "<ModelId>k__BackingField")?.SetValue(creature, player.Character.Id);
        return creature;
    }

    private static void VerifyControlledReplayAndSharedEntryIsolation(SkinCatalog catalog)
    {
        var serviceType = typeof(SkinService);
        var syncType = typeof(MultiplayerSkinSync);

        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(serviceType, "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var previousBaseIconLoader = SkinService.TryLoadBaseCharacterIconResourceForTests;
        var previousPortraitAsmResolver = ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests;
        var previousRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;

        var previousSyncFields = new[]
        {
            "_netService", "_inRun", "_hasActiveRunAppearanceState", "_activeRunIdentity"
        }.ToDictionary(
            name => name,
            name => AccessTools.Field(syncType, name)!.GetValue(null));

        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(syncType, "TeammateBodySnapshots")!.GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var baseline = (IDictionary)AccessTools.Field(syncType, "BaselineSelections")!.GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var sessionChars = (IDictionary)AccessTools.Field(syncType, "SessionPlayerCharacters")!.GetValue(null)!;
        var oldSessionChars = sessionChars.Cast<DictionaryEntry>().ToArray();

        var harmony = new Harmony("sc.test.nopck.controlled.replay");
        var prefetchType = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.CharacterPackPrefetch")!;
        var boundaryType = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.CombatAppearanceBoundary")!;
        var charVisualPatchType = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Ui.CharacterVisualResultPatch")!;
        var creatureScopePatchType = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.MultiplayerCreatureVisualScopePatch")!;

        var storageTemp = Directory.CreateTempSubdirectory("sc-c1-storage-");
        _replayStorage = new SkinChangerStorage(storageTemp.FullName, storageTemp.FullName, "test");

        harmony.Patch(
            AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Storage)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubStorage)));
        harmony.Patch(
            AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginCharacterRuntimeResourceScope)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBeginRuntimeResourceScopeNull)));
        harmony.Patch(
            AccessTools.Method(typeof(SkinService), "BeginRuntimeResourceScopeCore"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBeginRuntimeResourceScopeNull)));
        harmony.Patch(
            AccessTools.Method(prefetchType, "HoldForeground"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(ThrowHeadlessRuntimeResourceStub)));
        harmony.Patch(
            AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubIsInstanceValidTrue)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "ReplaceCreatedVisuals"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "HasCustomVisualsPath"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBoolFalse)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "ResolveVariantCombatPath"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubResolveVariantNull)));
        harmony.Patch(
            AccessTools.Method(typeof(SkinService), "TryApplyModCharacterVisualPostfix"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBoolFalse)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "ReplaceCreatedCreatureVisuals"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "IsManagedCombatVisualValidForCreature"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBoolTrue)));
        harmony.Patch(
            AccessTools.Method(boundaryType, "FinishVisual"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubFinishVisualPassThrough)));
        harmony.Patch(
            AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBoolFalse)));
        harmony.Patch(
            AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ApplySelectedVisualPostfix)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(InterceptControlledVisualPostfix)));

        var charVisualPostfix = AccessTools.Method(charVisualPatchType, "Postfix")!;
        var creaturePrefix = AccessTools.Method(creatureScopePatchType, "Prefix")!;
        var creaturePostfix = AccessTools.Method(creatureScopePatchType, "Postfix")!;
        var creatureFinalizer = AccessTools.Method(creatureScopePatchType, "Finalizer")!;

        var vanillaTex = FakeGodot<Texture2D>();
        var customTex = FakeGodot<Texture2D>();
        _replayCustomIconTex = customTex;

        var dynAsm = BuildDynamicIconPostfixAssembly(
            "SyntheticControlledReplayPortraitMod",
            typeof(NoPckDirectCharacterRuntimeTests).GetMethod(nameof(SyntheticControlledIconPostfix), BindingFlags.Static | BindingFlags.Public)!);

        try
        {
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
            configLoadedField.SetValue(null, true);
            SkinService.TryLoadBaseCharacterIconResourceForTests = (_, _) => vanillaTex;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = providerId =>
                string.Equals(providerId, DeclaredDualId, StringComparison.OrdinalIgnoreCase) ? dynAsm : null;

            var host = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
            AccessTools.Field(syncType, "_netService")!.SetValue(null, host);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, false);
            AccessTools.Field(syncType, "_activeRunIdentity")!.SetValue(null, "test-run-688-c1");
            manual.Clear();
            snapshots.Clear();
            baseline.Clear();
            sessionChars.Clear();

            var localA = CreateSyntheticPlayer<Ironclad>(1001UL, "IRONCLAD");
            var mateB = CreateSyntheticPlayer<Ironclad>(2002UL, "IRONCLAD");
            var mateC = CreateSyntheticPlayer<Silent>(3003UL, "SILENT");
            var unknownD = CreateSyntheticPlayer<Ironclad>(4004UL, "IRONCLAD");
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () =>
            [
                (localA.NetId, localA.Character),
                (mateB.NetId, mateB.Character),
                (mateC.NetId, mateC.Character)
            ];
            manual[(mateC.NetId, "SILENT")] = ("silent", DeclaredDualId);

            var creatureA = CreateSyntheticCreatureForPlayer(localA);
            var creatureB = CreateSyntheticCreatureForPlayer(mateB);
            var creatureD = CreateSyntheticCreatureForPlayer(unknownD);
            var attachedActors = new Dictionary<NCreatureVisuals, string>(ReferenceEqualityComparer.Instance);

            _controlledVisualSpy = (_, _, visuals) =>
            {
                if (SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out var replayPid) &&
                    string.Equals(replayPid, DeclaredDualId, StringComparison.OrdinalIgnoreCase))
                {
                    attachedActors[visuals] = replayPid!;
                }
            };

            NCreatureVisuals RunRealBareCreateVisualsPostfix(CharacterModel model)
            {
                var visuals = FakeGodot<NCreatureVisuals>();
                object?[] args = [model, visuals];
                charVisualPostfix.Invoke(null, args);
                return (NCreatureVisuals)args[1]!;
            }

            NCreatureVisuals RunRealVerifiedCreatureCreateVisuals(Creature creature)
            {
                var visuals = FakeGodot<NCreatureVisuals>();
                object?[] preArgs = [creature, visuals, null];
                creaturePrefix.Invoke(null, preArgs);
                var state = preArgs[2];
                try
                {
                    if (creature.Player != null)
                    {
                        object?[] modelArgs = [creature.Player.Character, visuals];
                        charVisualPostfix.Invoke(null, modelArgs);
                        visuals = (NCreatureVisuals)modelArgs[1]!;
                    }

                    object?[] postArgs = [creature, visuals, state];
                    creaturePostfix.Invoke(null, postArgs);
                    visuals = (NCreatureVisuals)postArgs[1]!;
                    return visuals;
                }
                finally
                {
                    creatureFinalizer.Invoke(null, [null, state]);
                }
            }

            void RunVoiceFor(Player player)
            {
                if (MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(player, "ironclad", out var pid) &&
                    string.Equals(pid, DeclaredDualId, StringComparison.OrdinalIgnoreCase))
                {
                    _replayVoiceCalls++;
                    VoiceOwnedPlayers.Add(player.NetId);
                }
            }

            void RunSharedEntryAssertions(bool localSelectsDeclared, bool mateSelectsDeclared)
            {
                attachedActors.Clear();
                VoiceOwnedPlayers.Clear();
                _replayVoiceCalls = 0;

                // 1) Task C-1 (#688): Real bare CharacterModel.CreateVisuals postfix chain (NO Player, NO Creature)
                //    must NEVER grant controlled replay even when local Ironclad selects DeclaredDualId.
                var bareVisual = RunRealBareCreateVisualsPostfix(mateB.Character);
                Require(!attachedActors.ContainsKey(bareVisual),
                    "裸走 CharacterVisualResultPatch.Postfix（无 Player/无受控作用域）绝不能获得受控重放授权并挂上演员节点。");

                // 2) Bare IconTexture with no scope & under an ordinary outer teammate scope must stay vanilla.
                Texture2D bareIcon = vanillaTex;
                SyntheticControlledIconPostfix(localA.Character, ref bareIcon);
                Require(ReferenceEquals(bareIcon, vanillaTex), "无作用域裸读 IconTexture 必须保持原版贴图。");

                using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(mateC.NetId, mateC.Character))
                {
                    Texture2D outerScopedBareIcon = vanillaTex;
                    SyntheticControlledIconPostfix(localA.Character, ref outerScopedBareIcon);
                    SyntheticControlledIconPostfix(mateC.Character, ref outerScopedBareIcon);
                    Require(ReferenceEquals(outerScopedBareIcon, vanillaTex),
                        "仅有普通外层队友作用域时，裸读 IconTexture 仍必须保持原版贴图。");
                    var outerBareVisual = RunRealBareCreateVisualsPostfix(localA.Character);
                    Require(!attachedActors.ContainsKey(outerBareVisual),
                        "仅有普通外层队友作用域时，裸走 CharacterModel.CreateVisuals 绝不得进入受控重放绘制。");
                }

                // 3) Controlled portrait replay for Local A vs same-class Teammate B vs unresolved Teammate D.
                var resA = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    localA.NetId, localA.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
                var resB = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
                var resD = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    unknownD.NetId, unknownD.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);

                Require(ReferenceEquals(resA.Texture, localSelectsDeclared ? customTex : vanillaTex),
                    $"本机玩家 A 头像归属错误：expected={(localSelectsDeclared ? "custom" : "vanilla")} actualSource={resA.Source}");
                Require(ReferenceEquals(resB.Texture, mateSelectsDeclared ? customTex : vanillaTex),
                    $"同职业队友 B 头像归属错误：expected={(mateSelectsDeclared ? "custom" : "vanilla")} actualSource={resB.Source}");
                Require(ReferenceEquals(resD.Texture, vanillaTex) &&
                        (!localSelectsDeclared || (!resD.ConfirmedOwnership && resD.Source == "verified_vanilla")),
                    $"未建投影队友 D 不得借用本机头像配置，actualSource={resD.Source} confirmed={resD.ConfirmedOwnership}。");

                // 4) Task C-1 (#688): Real verified Creature.CreateVisuals chain (MultiplayerCreatureVisualScopePatch + CharacterVisualResultPatch).
                var visA = RunRealVerifiedCreatureCreateVisuals(creatureA);
                var visB = RunRealVerifiedCreatureCreateVisuals(creatureB);
                var visD = RunRealVerifiedCreatureCreateVisuals(creatureD);
                Require(attachedActors.ContainsKey(visA) == localSelectsDeclared,
                    $"真实 Creature.CreateVisuals 链路：本机 A 演员节点归属不匹配 expected={localSelectsDeclared}");
                Require(attachedActors.ContainsKey(visB) == mateSelectsDeclared,
                    $"真实 Creature.CreateVisuals 链路：队友 B 演员节点归属不匹配 expected={mateSelectsDeclared}");
                Require(!attachedActors.ContainsKey(visD),
                    "真实 Creature.CreateVisuals 链路：未建投影队友 D 绝不得挂载演员节点。");
                Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                    "所有受控重放作用域退出后，栈必须彻底清空。");

                // 5) Nested exception finally-restore check.
                using (SkinService.BeginControlledReplayScope("ironclad", DeclaredDualId))
                {
                    try
                    {
                        using (SkinService.BeginControlledReplayScope("ironclad", FullShopId))
                        {
                            Require(SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out var innerPid) &&
                                    string.Equals(innerPid, FullShopId, StringComparison.OrdinalIgnoreCase),
                                "嵌套受控重放作用域必须以栈顶为准。");
                            throw new InvalidOperationException("synthetic abort");
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    Require(SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out var restoredPid) &&
                            string.Equals(restoredPid, DeclaredDualId, StringComparison.OrdinalIgnoreCase),
                        "内层受控重放异常退出后，外层状态必须完整恢复。");
                }
                Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                    "外层受控重放退出后，栈必须彻底清空。");

                RunVoiceFor(localA);
                RunVoiceFor(mateB);
                RunVoiceFor(unknownD);
                Require(VoiceOwnedPlayers.Contains(localA.NetId) == localSelectsDeclared &&
                        VoiceOwnedPlayers.Contains(mateB.NetId) == mateSelectsDeclared &&
                        !VoiceOwnedPlayers.Contains(unknownD.NetId),
                    "语音归属与目标选中组合不一致。");
            }

            // Combo 1: Local Ironclad = DeclaredDualId, Teammate B Ironclad = Base (__base__)
            var config1 = new SkinConfig();
            config1.Selections["ironclad"] = DeclaredDualId;
            config1.Selections["silent"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config1]);
            manual[(mateB.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
            RunSharedEntryAssertions(localSelectsDeclared: true, mateSelectsDeclared: false);

            // Combo 2 (reverse): Local Ironclad = Base (__base__), Teammate B Ironclad = DeclaredDualId
            var config2 = new SkinConfig();
            config2.Selections["ironclad"] = SkinCatalog.BaseOptionId;
            config2.Selections["silent"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config2]);
            manual[(mateB.NetId, "IRONCLAD")] = ("ironclad", DeclaredDualId);
            RunSharedEntryAssertions(localSelectsDeclared: false, mateSelectsDeclared: true);
        }
        finally
        {
            try { storageTemp.Delete(recursive: true); } catch { }
            _replayStorage = null;
            _controlledVisualSpy = null;
            _replayCustomIconTex = null;
            VoiceOwnedPlayers.Clear();
            harmony.UnpatchAll(harmony.Id);
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = previousRosterResolver;
            SkinService.TryLoadBaseCharacterIconResourceForTests = previousBaseIconLoader;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = previousPortraitAsmResolver;

            void RestoreDictionary(IDictionary dict, DictionaryEntry[] saved)
            {
                dict.Clear();
                foreach (var entry in saved)
                {
                    dict[entry.Key] = entry.Value;
                }
            }

            RestoreDictionary(manual, oldManual);
            RestoreDictionary(snapshots, oldSnapshots);
            RestoreDictionary(baseline, oldBaseline);
            RestoreDictionary(sessionChars, oldSessionChars);

            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(syncType, name)!.SetValue(null, value);
            }

            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
        }
    }

    private static void VerifyLobbyAndSnapshotPortraitParity(SkinCatalog catalog)
    {
        var serviceType = typeof(SkinService);
        var syncType = typeof(MultiplayerSkinSync);

        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(serviceType, "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var previousBaseIconLoader = SkinService.TryLoadBaseCharacterIconResourceForTests;
        var previousPortraitAsmResolver = ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests;
        var previousResolver = MultiplayerRunAppearanceStore.RecordPathResolverForTests;
        var previousRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;

        var previousSyncFields = new[]
        {
            "_netService", "_lobby", "_hasLobbySession", "_inRun", "_hasActiveRunAppearanceState", "_activeRunIdentity"
        }.ToDictionary(
            name => name,
            name => AccessTools.Field(syncType, name)!.GetValue(null));

        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(syncType, "TeammateBodySnapshots")!.GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var baseline = (IDictionary)AccessTools.Field(syncType, "BaselineSelections")!.GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var sessionChars = (IDictionary)AccessTools.Field(syncType, "SessionPlayerCharacters")!.GetValue(null)!;
        var oldSessionChars = sessionChars.Cast<DictionaryEntry>().ToArray();

        var harmony = new Harmony("sc.test.nopck.c2.lobby.portrait");
        var prefetchType = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.CharacterPackPrefetch")!;
        var storageTemp = Directory.CreateTempSubdirectory("sc-c1-storage-");
        _replayStorage = new SkinChangerStorage(storageTemp.FullName, storageTemp.FullName, "test");

        harmony.Patch(
            AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Storage)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubStorage)));
        harmony.Patch(
            AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginCharacterRuntimeResourceScope)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBeginRuntimeResourceScopeNull)));
        harmony.Patch(
            AccessTools.Method(typeof(SkinService), "BeginRuntimeResourceScopeCore"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubBeginRuntimeResourceScopeNull)));
        harmony.Patch(
            AccessTools.Method(prefetchType, "HoldForeground"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(ThrowHeadlessRuntimeResourceStub)));

        var vanillaTex = FakeGodot<Texture2D>();
        var oldTex = FakeGodot<Texture2D>();
        var newTex = FakeGodot<Texture2D>();
        _legacyOldIconTex = oldTex;
        _replayCustomIconTex = newTex;

        var oldAsm = BuildDynamicIconPostfixAssembly(
            "SyntheticLegacyPortraitMod",
            typeof(NoPckDirectCharacterRuntimeTests).GetMethod(nameof(SyntheticLegacyIconPostfix), BindingFlags.Static | BindingFlags.Public)!);
        var newAsm = BuildDynamicIconPostfixAssembly(
            "SyntheticNewControlledPortraitMod",
            typeof(NoPckDirectCharacterRuntimeTests).GetMethod(nameof(SyntheticControlledIconPostfix), BindingFlags.Static | BindingFlags.Public)!);

        var tempDir = Directory.CreateTempSubdirectory("sc-c2-save-");
        try
        {
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
            configLoadedField.SetValue(null, true);
            SkinService.TryLoadBaseCharacterIconResourceForTests = (_, _) => vanillaTex;

            var config = new SkinConfig();
            config.Selections["ironclad"] = DeclaredDualId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config]);

            var host = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
            AccessTools.Field(syncType, "_netService")!.SetValue(null, host);
            AccessTools.Field(syncType, "_hasLobbySession")!.SetValue(null, true);
            manual.Clear();
            snapshots.Clear();
            baseline.Clear();
            sessionChars.Clear();

            var localA = CreateSyntheticPlayer<Ironclad>(1001UL, "IRONCLAD");
            var mateB = CreateSyntheticPlayer<Ironclad>(2002UL, "IRONCLAD");
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () =>
                [(localA.NetId, localA.Character), (mateB.NetId, mateB.Character)];

            // 1. New lobby (_inRun=false), NO manual selection, NO snapshot yet:
            //    Old pack MUST keep HEAD path (oldTex via local fallback); new pack MUST stay vanilla (no local leak).
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, false);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, false);

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => oldAsm;
            var resOldLobby = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.LobbyIcon);
            Require(ReferenceEquals(resOldLobby.Texture, oldTex),
                $"旧包新大厅无手选/无快照时应沿用 HEAD 取图结果 oldTex，actualSource={resOldLobby.Source}");

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => newAsm;
            var resNewLobby = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.LobbyIcon);
            Require(ReferenceEquals(resNewLobby.Texture, vanillaTex) && !resNewLobby.ConfirmedOwnership,
                $"新包新大厅无投影队友不得继承本机皮肤，actualSource={resNewLobby.Source}");

            // 2. Active run with run-start snapshot (_inRun=true, TeammateBodySnapshots populated): both resolve cleanly.
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);
            AccessTools.Field(syncType, "_activeRunIdentity")!.SetValue(null, "test-run-c2");
            snapshots[(mateB.NetId, "IRONCLAD")] = ("ironclad", DeclaredDualId);

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => oldAsm;
            var resOldSnap = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resOldSnap.Texture, oldTex), "旧包在已有开局快照下应返回 oldTex。");

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => newAsm;
            var resNewSnap = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resNewSnap.Texture, newTex), "新包在已有开局快照下应返回 newTex。");

            // 3. Resumed saved run first refresh (ValidateRestoredRecord -> restored snapshots): both resolve cleanly.
            var savePath = Path.Combine(tempDir.FullName, "c2_resume.json");
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = _ => savePath;
            baseline["ironclad"] = DeclaredDualId;
            var buildRecord = AccessTools.Method(syncType, "BuildAppearanceRecordLocked", [typeof(string), typeof(ulong)])!;
            var record = (MultiplayerRunAppearanceState)buildRecord.Invoke(null, ["test-run-c2", localA.NetId])!;
            MultiplayerRunAppearanceStore.Save(savePath, record);
            snapshots.Clear();
            baseline.Clear();

            var loaded = MultiplayerRunAppearanceStore.LoadMatching(savePath, "test-run-c2")!;
            object?[] vArgs =
            [
                loaded,
                new (ulong PlayerId, CharacterModel Character)[] { (localA.NetId, localA.Character), (mateB.NetId, mateB.Character) },
                localA.NetId,
                null, null, null, null, 0
            ];
            AccessTools.Method(syncType, "ValidateRestoredRecord")!.Invoke(null, vArgs);
            var restoredSnaps = (Dictionary<(ulong PlayerId, string CharacterId), (string GroupId, string OptionId)>)vArgs[4]!;
            foreach (var kv in restoredSnaps) snapshots[kv.Key] = kv.Value;

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => oldAsm;
            var resOldResume = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resOldResume.Texture, oldTex), "旧包继续存档首刷应返回 oldTex。");

            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = _ => newAsm;
            var resNewResume = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                mateB.NetId, mateB.Character, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resNewResume.Texture, newTex), "新包继续存档首刷应返回 newTex。");
        }
        finally
        {
            try { tempDir.Delete(recursive: true); } catch { }
            _legacyOldIconTex = null;
            _replayCustomIconTex = null;
            harmony.UnpatchAll(harmony.Id);
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = previousRosterResolver;
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = previousResolver;
            SkinService.TryLoadBaseCharacterIconResourceForTests = previousBaseIconLoader;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = previousPortraitAsmResolver;

            void RestoreDictionary(IDictionary dict, DictionaryEntry[] saved)
            {
                dict.Clear();
                foreach (var entry in saved) dict[entry.Key] = entry.Value;
            }
            RestoreDictionary(manual, oldManual);
            RestoreDictionary(snapshots, oldSnapshots);
            RestoreDictionary(baseline, oldBaseline);
            RestoreDictionary(sessionChars, oldSessionChars);

            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(syncType, name)!.SetValue(null, value);
            }

            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
        }
    }

    private static void VerifyActiveLegacyResolveRunPortraitPriority(SkinCatalog catalog)
    {
        var serviceType = typeof(SkinService);
        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(serviceType, "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);

        var oldAsm = BuildDynamicIconPostfixAssembly(
            "SyntheticActiveLegacyPortraitMod",
            typeof(NoPckDirectCharacterRuntimeTests).GetMethod(nameof(SyntheticLegacyIconPostfix), BindingFlags.Static | BindingFlags.Public)!);

        _prioritySceneIconTex = FakeGodot<Texture2D>();
        _priorityGetterIconTex = FakeGodot<Texture2D>();
        _legacyOldIconTex = _priorityGetterIconTex;
        _priorityIconGetterCalls = 0;
        _priorityIconTextureCalls = 0;
        _priorityLegacyCallbackCalls = 0;
        _activeLegacyTestAssembly = oldAsm;

        var harmony = new Harmony("sc.test.nopck.c3.resolverunportrait");
        harmony.Patch(
            AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.GetActiveProviderAssembly)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubGetActiveProviderAssembly)));
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.Icon)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubCharacterIconScene)));
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconTexture)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubCharacterIconTextureGetter)));
        harmony.Patch(
            AccessTools.Method(typeof(ContextualSkinControls), "EnumerateTextureRects"),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubEnumerateTextureRects)));
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubTextureRectVisibleTrue)));
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.Texture)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubTextureRectGetTexturePriority)));
        harmony.Patch(
            AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubIsInstanceValidTrue)));
        harmony.Patch(
            typeof(Node).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubGetParentNull)));
        harmony.Patch(
            AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Free)),
            prefix: new HarmonyMethod(typeof(NoPckDirectCharacterRuntimeTests), nameof(StubVoidFalse)));

        try
        {
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
            var config = new SkinConfig();
            config.Selections["ironclad"] = DeclaredDualId;
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [config]);
            configLoadedField.SetValue(null, true);

            var ironclad = (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(Ironclad));
            AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!
                .SetValue(ironclad, new ModelId("CHARACTER", "IRONCLAD"));

            var resolved = ContextualSkinControls.ResolveRunPortrait(ironclad);
            Require(ReferenceEquals(resolved, _prioritySceneIconTex),
                "已激活旧包调用 ResolveRunPortrait 时，必须保持 HEAD 的 character.Icon 场景优先顺序（不应被 IconTexture 手动重放覆盖）。");
            Require(_priorityIconGetterCalls == 1 && _priorityIconTextureCalls == 0 && _priorityLegacyCallbackCalls == 0,
                $"已激活旧包调用次数与 HEAD 不一致：Icon={_priorityIconGetterCalls}, IconTexture={_priorityIconTextureCalls}, ReplayCallback={_priorityLegacyCallbackCalls}。");
        }
        finally
        {
            _activeLegacyTestAssembly = null;
            _legacyOldIconTex = null;
            _prioritySceneIconTex = null;
            _priorityGetterIconTex = null;
            harmony.UnpatchAll(harmony.Id);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(serviceType, nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
        }
    }

    private static void RecordMerchantRoomReadyPostfix(NMerchantRoom __instance)
    {
        var players = (AccessTools.Field(typeof(NMerchantRoom), "_players")?.GetValue(__instance) as IEnumerable<Player> ?? [])
            .ToArray();
        var visuals = __instance.PlayerVisuals?.ToArray() ?? [];
        MerchantCallbackSnapshots.Add((visuals, players));
    }

    private static void RecordPckDirectReadyPostfix(NMerchantRoom __instance)
    {
        var players = (AccessTools.Field(typeof(NMerchantRoom), "_players")?.GetValue(__instance) as IEnumerable<Player> ?? [])
            .ToArray();
        var visuals = __instance.PlayerVisuals?.ToArray() ?? [];
        LegacyCallbackSnapshots.Add((PckDirectId, visuals.Length, players.Length));
    }

    private static void RecordFullShopReadyPostfix(NMerchantRoom __instance)
    {
        var players = (AccessTools.Field(typeof(NMerchantRoom), "_players")?.GetValue(__instance) as IEnumerable<Player> ?? [])
            .ToArray();
        var visuals = __instance.PlayerVisuals?.ToArray() ?? [];
        LegacyCallbackSnapshots.Add((FullShopId, visuals.Length, players.Length));
    }

    private static void RecordLegacyRoomHandlerReadyPostfix(NMerchantRoom __instance)
    {
        var players = (AccessTools.Field(typeof(NMerchantRoom), "_players")?.GetValue(__instance) as IEnumerable<Player> ?? [])
            .ToArray();
        var visuals = __instance.PlayerVisuals?.ToArray() ?? [];
        LegacyCallbackSnapshots.Add((LegacyRoomHandlerId, visuals.Length, players.Length));
    }

    private static SkinModDescriptor EmitSyntheticDllMod(
        string root,
        string id,
        bool declareDualTargets,
        bool affectsGameplay = false,
        bool defineContentModel = false,
        bool patchAssetCache = false,
        bool patchRestSite = false,
        bool addLooseTexture = false,
        bool addSkinPathDispatcherLiterals = false,
        bool addSidecarDependencyDllWithConstants = false,
        bool addStaticAssignedCharacterField = false,
        bool addSidecarCardArtBundle = false,
        IReadOnlyDictionary<string, byte[]>? pckFiles = null)
    {
        var directory = Path.Combine(root, id);
        Directory.CreateDirectory(directory);
        if (addLooseTexture)
        {
            File.WriteAllBytes(Path.Combine(directory, "skin_preview.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        }

        if (addSidecarCardArtBundle)
        {
            File.WriteAllText(
                Path.Combine(directory, id + CardArtPackScanPolicy.PackSuffix),
                "{\n  \"format\": \"" + CardArtPackScanPolicy.BundleFormat + "\",\n  \"overrides\": []\n}\n");
        }

        string? pckPath = null;
        if (pckFiles != null)
        {
            pckPath = Path.Combine(directory, id + ".pck");
            PckArchive.Write(pckPath, pckFiles);
        }

        if (addSidecarDependencyDllWithConstants)
        {
            var depAsm = new PersistedAssemblyBuilder(new AssemblyName(id + ".Helper"), typeof(object).Assembly);
            var depMod = depAsm.DefineDynamicModule(id + ".Helper");
            var depType = depMod.DefineType(id + ".HelperTargets", TypeAttributes.Public | TypeAttributes.Class);
            var fIron = depType.DefineField("TargetCharacterIronclad", typeof(string),
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
            fIron.SetConstant("ironclad");
            var fSilent = depType.DefineField("TargetCharacterSilent", typeof(string),
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
            fSilent.SetConstant("silent");
            depType.CreateType();
            depAsm.Save(Path.Combine(directory, id + ".Helper.dll"));
        }

        var assembly = new PersistedAssemblyBuilder(new AssemblyName(id), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(id);
        var harmonyTypeAndName = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string)])!;

        var patchType = module.DefineType(id + ".CreateVisualsPatch", TypeAttributes.Public | TypeAttributes.Class);
        patchType.SetCustomAttribute(new CustomAttributeBuilder(
            harmonyTypeAndName, [typeof(CharacterModel), nameof(CharacterModel.CreateVisuals)]));
        if (declareDualTargets)
        {
            var ironField = patchType.DefineField(
                "TargetCharacterIronclad",
                typeof(string),
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
            ironField.SetConstant("ironclad");
            var silentField = patchType.DefineField(
                "TargetCharacterSilent",
                typeof(string),
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
            silentField.SetConstant("silent");
        }

        if (addSkinPathDispatcherLiterals)
        {
            var getSkinPath = patchType.DefineMethod(
                "GetSkinPath",
                MethodAttributes.Public | MethodAttributes.Static,
                typeof(string),
                [typeof(string)]);
            var il = getSkinPath.GetILGenerator();
            il.Emit(OpCodes.Ldstr, "ironclad");
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldstr, "silent");
            il.Emit(OpCodes.Ret);
        }

        if (addStaticAssignedCharacterField)
        {
            var nonConstField = patchType.DefineField(
                "TargetCharacterIronclad",
                typeof(string),
                FieldAttributes.Public | FieldAttributes.Static);
            var cctor = patchType.DefineTypeInitializer();
            var il = cctor.GetILGenerator();
            il.Emit(OpCodes.Ldstr, "ironclad");
            il.Emit(OpCodes.Stsfld, nonConstField);
            il.Emit(OpCodes.Ret);
        }

        patchType.CreateType();

        if (patchRestSite)
        {
            var restPatch = module.DefineType(id + ".RestSitePatch", TypeAttributes.Public | TypeAttributes.Class);
            restPatch.SetCustomAttribute(new CustomAttributeBuilder(
                harmonyTypeAndName, [typeof(MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteCharacter), "_Ready"]));
            restPatch.CreateType();
        }

        if (patchAssetCache)
        {
            var cachePatch = module.DefineType(id + ".AssetPipelinePatch", TypeAttributes.Public | TypeAttributes.Class);
            cachePatch.SetCustomAttribute(new CustomAttributeBuilder(
                harmonyTypeAndName, [typeof(AssetCache), "LoadAsset"]));
            cachePatch.CreateType();
        }

        if (defineContentModel)
        {
            var customCharacter = module.DefineType(
                id + ".CustomCharacter",
                TypeAttributes.Public | TypeAttributes.Class,
                typeof(CharacterModel));
            customCharacter.CreateType();
        }

        assembly.Save(Path.Combine(directory, id + ".dll"));
        return new SkinModDescriptor(id, id, pckPath, affectsGameplay, directory, HasDll: true);
    }

    private static Dictionary<string, byte[]> BuildBaselineGamePack()
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var character in new[] { "ironclad", "silent", "defect" })
        {
            files[$"res://scenes/creature_visuals/{character}.tscn"] =
                Encoding.UTF8.GetBytes($"[gd_scene format=3]\n[node name=\"{character}\" type=\"Node2D\"]\n");
            files[$"res://scenes/screens/char_select/char_select_bg_{character}.tscn"] =
                Encoding.UTF8.GetBytes($"[gd_scene format=3]\n[node name=\"bg_{character}\" type=\"Control\"]\n");
        }

        return files;
    }

    private static Player CreateSyntheticPlayer<TCharacter>(ulong netId, string entryId)
        where TCharacter : CharacterModel
    {
        var character = (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(TCharacter));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!
            .SetValue(character, new ModelId("CHARACTER", entryId));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, character);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        return player;
    }

    private static T FakeGodot<T>() where T : GodotObject => (T)FakeGodot(typeof(T));

    private static GodotObject FakeGodot(Type type)
    {
        var obj = (GodotObject)RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static bool SkipLog() => false;
    private static bool StubIsInstanceValidTrue(ref bool __result) { __result = true; return false; }
    private static bool StubGetParentNull(ref Node? __result) { __result = null; return false; }
    private static bool StubVoidFalse() => false;
    private static bool StubEmptyTracked(ref IReadOnlyList<Node> __result) { __result = []; return false; }
    private static bool StubLocalPlayerMethod(ref Player? __result) { __result = _stubLocalPlayer; return false; }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public class StubHostNetService : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                "get_Type" => NetGameType.Host,
                "get_NetId" => 1001UL,
                "get_IsConnected" => true,
                _ => targetMethod?.ReturnType.IsValueType == true && targetMethod.ReturnType != typeof(void)
                    ? Activator.CreateInstance(targetMethod.ReturnType)
                    : null
            };
    }
}
