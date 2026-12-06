using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class MerchantRoomLocalSlotOwnershipGateTests
{
    private const ulong HostNetId = 1001UL;
    private const ulong TeammateNetId = 2002UL;
    private const string WitchProviderId = "SyntheticWitchProvider";
    private const string WitchVariantId = "SyntheticWitchVariant";
    private const string RedHoodProviderId = "RedHoodNecrobinder";

    private static readonly Assembly TestAssembly = typeof(MerchantRoomLocalSlotOwnershipGateTests).Assembly;
    private static readonly Type LoaderType = typeof(ManagedSkinModLoader);
    private static readonly Type ServiceType = typeof(SkinService);

    private static int _witchMerchantCalls;
    private static int _witchRestCalls;
    private static int _witchFakeMerchantCalls;
    private static int _unrelatedCalls;
    private static int _multiplayerLoopCalls;
    private static int _nodeHiddenCalls;
    private static int _nodeAddChildCalls;
    private static Player? _currentMePlayer;
    private static readonly ConditionalWeakTable<NEventRoom, MegaCrit.Sts2.Core.Nodes.Events.ICustomEventNode> FakeCustomEventNodes = new();

    internal static void Run()
    {
        TestClassifierPositiveAndNegativeCases();
        TestRuntimeGateMatrix();
        Console.WriteLine("Merchant room local-slot ownership gate tests passed.");
    }

    private static void TestClassifierPositiveAndNegativeCases()
    {
        var harmony = new Harmony("SkinChanger.Tests.MerchantClassifier." + Guid.NewGuid().ToString("N"));
        try
        {
            PatchLogBoundary(harmony);
            var setRoomTarget = AccessTools.Method(typeof(NRun), nameof(NRun.SetCurrentRoom))!;
            var patchType = LoaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
            var kindType = LoaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
            var postfixKind = Enum.Parse(kindType, "Postfix");

            var positiveCallback = AccessTools.Method(typeof(SyntheticWitchRoomHooks), nameof(SyntheticWitchRoomHooks.Postfix))!;
            var unrelatedCallback = AccessTools.Method(typeof(SyntheticUnrelatedRoomHooks), nameof(SyntheticUnrelatedRoomHooks.Postfix))!;
            var multiAwareCallback = AccessTools.Method(typeof(SyntheticMultiplayerAwareRoomHooks), nameof(SyntheticMultiplayerAwareRoomHooks.Postfix))!;

            Require(ManagedSkinModLoader.TargetsLocalMerchantPlayerVisualOnly(positiveCallback),
                "命中 LocalContext.GetMe + NMerchantRoom.PlayerVisuals.FirstOrDefault() + AddChild/Hide 的回调必须被识别为本机商店表现后置。");
            Require(!ManagedSkinModLoader.TargetsLocalMerchantPlayerVisualOnly(unrelatedCallback),
                "不访问 NMerchantRoom.PlayerVisuals 的 SetCurrentRoom 回调绝不能被误纳入商店门控。");
            Require(!ManagedSkinModLoader.TargetsLocalMerchantPlayerVisualOnly(multiAwareCallback),
                "已遍历全部 NMerchantRoom.PlayerVisuals 的多玩家回调绝不能被门控误拦。");

            var patches = Array.CreateInstance(patchType, 3);
            patches.SetValue(Activator.CreateInstance(patchType, setRoomTarget, positiveCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 0);
            patches.SetValue(Activator.CreateInstance(patchType, setRoomTarget, unrelatedCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 1);
            patches.SetValue(Activator.CreateInstance(patchType, setRoomTarget, multiAwareCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 2);

            var installed = (int)AccessTools.Method(LoaderType, "EnsureMerchantRoomLocalSlotOwnershipGates")!
                .Invoke(null, [TestAssembly, patches])!;
            Require(installed == 1, $"只应给 1 个经确认的本机商店表现回调安装归属门控（实际={installed}）。");

            var ownersDict = (IDictionary)AccessTools.Field(LoaderType, "MerchantRoomOwnershipGateOwners")!.GetValue(null)!;
            Require(ownersDict.Contains(positiveCallback), "已确认回调必须登记到 MerchantRoomOwnershipGateOwners。");
            Require(!ownersDict.Contains(unrelatedCallback) && !ownersDict.Contains(multiAwareCallback),
                "未确认或已适配多人的回调不得被登记到商店归属门控表。");
        }
        finally
        {
            ManagedSkinModLoader.ClearMerchantRoomOwnershipGateForTests(
                AccessTools.Method(typeof(SyntheticWitchRoomHooks), nameof(SyntheticWitchRoomHooks.Postfix))!);
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static void TestRuntimeGateMatrix()
    {
        ResetSync();
        var oldCatalog = ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null);
        var oldConfig = ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null);
        var providerMap = (Dictionary<Assembly, HashSet<string>>)AccessTools.Field(LoaderType, "ProviderIdsByAssembly")!.GetValue(null)!;
        var aliases = (Dictionary<string, string>)AccessTools.Field(LoaderType, "BehaviorProviderAliases")!.GetValue(null)!;
        var hadAssembly = providerMap.TryGetValue(TestAssembly, out var oldAssemblyProviders);
        var oldAssemblySnapshot = oldAssemblyProviders?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadAlias = aliases.TryGetValue(WitchVariantId, out var oldAliasTarget);

        var harmony = new Harmony("SkinChanger.Tests.MerchantRoomGate." + Guid.NewGuid().ToString("N"));
        var positiveCallback = AccessTools.Method(typeof(SyntheticWitchRoomHooks), nameof(SyntheticWitchRoomHooks.Postfix))!;
        var unrelatedCallback = AccessTools.Method(typeof(SyntheticUnrelatedRoomHooks), nameof(SyntheticUnrelatedRoomHooks.Postfix))!;
        try
        {
            PatchLogBoundary(harmony);
            PatchRoomGodotStubs(harmony);

            var catalog = CreateCatalog();
            var config = new SkinConfig();
            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, catalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, config);
            providerMap[TestAssembly] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { WitchProviderId };
            aliases[WitchVariantId] = WitchProviderId;

            var setRoomTarget = AccessTools.Method(typeof(NRun), nameof(NRun.SetCurrentRoom))!;
            var patchType = LoaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
            var kindType = LoaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
            var patches = Array.CreateInstance(patchType, 1);
            patches.SetValue(Activator.CreateInstance(patchType, setRoomTarget, positiveCallback, Enum.Parse(kindType, "Postfix"), Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 0);
            var installed = (int)AccessTools.Method(LoaderType, "EnsureMerchantRoomLocalSlotOwnershipGates")!
                .Invoke(null, [TestAssembly, patches])!;
            Require(installed == 1, $"RuntimeGateMatrix 安装门控数量应为 1（实际={installed}）。");

            var host = CreateNecroPlayer(HostNetId);
            var teammate = CreateNecroPlayer(TeammateNetId);
            var runState = CreateRunState([host, teammate]);
            var merchantRoom = CreateConcreteMerchantRoom([host, teammate], out var hostVisual, out var teammateVisual);
            var restRoom = (NRestSiteRoom)FakeGodot<NRestSiteRoom>();
            var eventRoom = (NEventRoom)FakeGodot<NEventRoom>();
            var fakeMerchant = (NFakeMerchant)FakeGodot<NFakeMerchant>();
            FakeCustomEventNodes.AddOrUpdate(eventRoom, fakeMerchant);

            // Multiplayer session active (Host = 1001).
            var netServiceField = AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!;
            var mpService = CreateNetService(HostNetId, NetGameType.Host);
            netServiceField.SetValue(null, mpService);
            AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
            _currentMePlayer = host;

            // Case 1: Host = RedHoodNecrobinder, Teammate = manual WitchProvider ->
            // Witch room callback targeting hostVisual MUST be BLOCKED!
            config.Selections["necrobinder"] = RedHoodProviderId;
            SetTeammateManualSelection(TeammateNetId, "NECROBINDER", "necrobinder", WitchProviderId);
            ResetCallCounters();

            SyntheticWitchRoomHooks.Postfix(merchantRoom, runState);
            Require(_witchMerchantCalls == 0 && _nodeHiddenCalls == 0 && _nodeAddChildCalls == 0,
                $"联机主机选小红帽+队友手动选魔女时，仅画主机槽位的魔女商店回调必须被拦截（calls={_witchMerchantCalls}）。");

            // Case 2a: Host = direct WitchProvider -> ALLOWED!
            config.Selections["necrobinder"] = WitchProviderId;
            ResetCallCounters();
            SyntheticWitchRoomHooks.Postfix(merchantRoom, runState);
            Require(_witchMerchantCalls == 1 && _nodeHiddenCalls == 1 && _nodeAddChildCalls == 1,
                $"主机自己选魔女时，商店回调必须照常放行（calls={_witchMerchantCalls}）。");

            // Case 2b: Host = delegated sibling/variant WitchVariantId (runs in same assembly via alias) -> ALLOWED!
            config.Selections["necrobinder"] = WitchVariantId;
            ResetCallCounters();
            SyntheticWitchRoomHooks.Postfix(merchantRoom, runState);
            Require(_witchMerchantCalls == 1,
                $"主机选同程序集变体/姊妹包时，归属门控必须解析行为提供者与程序集并放行（calls={_witchMerchantCalls}）。");

            // Case 3: Multi-role pack check: Host body = RedHoodNecrobinder, Host companion (osty) = WitchProvider ->
            // Must still BLOCK on the player's NMerchantCharacter body slot!
            config.Selections["necrobinder"] = RedHoodProviderId;
            config.Selections["osty"] = WitchProviderId;
            config.CompanionSelectionDecoupled = true;
            ResetCallCounters();
            SyntheticWitchRoomHooks.Postfix(merchantRoom, runState);
            Require(_witchMerchantCalls == 0,
                $"多职责包仅被选中用于随从/其他部位、未用于角色本体时，仍必须在主机商店形象槽位被拦截（calls={_witchMerchantCalls}）。");

            // Case 4: Multiplayer RestSiteRoom and FakeMerchant NEventRoom -> NOT blocked (same as .45)!
            ResetCallCounters();
            SyntheticWitchRoomHooks.Postfix(restRoom, runState);
            SyntheticWitchRoomHooks.Postfix(eventRoom, runState);
            Require(_witchRestCalls == 1 && _witchFakeMerchantCalls == 1,
                $"火堆与假商人事件路径必须保持与 .45 一致、不受真商店门控拦截（rest={_witchRestCalls}, fake={_witchFakeMerchantCalls}）。");

            // Case 5: Singleplayer merchant room -> zero impact (ALLOWED even if host is RedHoodNecrobinder)!
            var spService = CreateNetService(HostNetId, NetGameType.Singleplayer);
            netServiceField.SetValue(null, spService);
            AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
            ResetCallCounters();
            SyntheticWitchRoomHooks.Postfix(merchantRoom, runState);
            Require(_witchMerchantCalls == 1,
                $"单机真商店不受联机商店归属门控影响，必须放行（calls={_witchMerchantCalls}）。");

            // Case 6: Unclassified callback on multiplayer NMerchantRoom -> untouched (ALLOWED)!
            netServiceField.SetValue(null, mpService);
            AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
            ResetCallCounters();
            SyntheticUnrelatedRoomHooks.Postfix(merchantRoom, runState);
            Require(_unrelatedCalls == 1,
                $"未登记到商店门控表的普通 SetCurrentRoom 回调必须照常执行（calls={_unrelatedCalls}）。");
        }
        finally
        {
            ManagedSkinModLoader.ClearMerchantRoomOwnershipGateForTests(positiveCallback);
            if (hadAssembly && oldAssemblySnapshot != null)
            {
                providerMap[TestAssembly] = oldAssemblySnapshot;
            }
            else
            {
                providerMap.Remove(TestAssembly);
            }

            if (hadAlias && oldAliasTarget != null)
            {
                aliases[WitchVariantId] = oldAliasTarget;
            }
            else
            {
                aliases.Remove(WitchVariantId);
            }

            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldCatalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldConfig);
            ResetSync();
            harmony.UnpatchAll(harmony.Id);
            _currentMePlayer = null;
            ResetCallCounters();
        }
    }

    private static void ResetCallCounters()
    {
        _witchMerchantCalls = 0;
        _witchRestCalls = 0;
        _witchFakeMerchantCalls = 0;
        _unrelatedCalls = 0;
        _multiplayerLoopCalls = 0;
        _nodeHiddenCalls = 0;
        _nodeAddChildCalls = 0;
    }

    private static SkinCatalog CreateCatalog()
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var necro = new SkinGroup("necrobinder", "necrobinder");
        necro.Options.Add(new SkinOption(RedHoodProviderId, "RedHood", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption(WitchProviderId, "BlueWitch", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption(WitchVariantId, "BlueWitchVariant", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var osty = new SkinGroup("osty", "osty");
        osty.Options.Add(new SkinOption(WitchProviderId, "BlueWitchOsty", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var emptyGame = (PckArchive)RuntimeHelpers.GetUninitializedObject(typeof(PckArchive));
        AccessTools.Field(typeof(PckArchive), "<Path>k__BackingField")!.SetValue(emptyGame, "GameBaseline.pck");
        var entriesField = AccessTools.Field(typeof(PckArchive), "_entries")!;
        entriesField.SetValue(emptyGame, Activator.CreateInstance(entriesField.FieldType, [StringComparer.OrdinalIgnoreCase]));
        AccessTools.Field(typeof(SkinCatalog), "_gameArchive")!.SetValue(catalog, emptyGame);
        AccessTools.Field(typeof(SkinCatalog), "_globalWriteProtection")!.SetValue(catalog,
            new Lazy<GlobalWriteProtection>(() => new GlobalWriteProtection(emptyGame, static _ => [])));
        AccessTools.Field(typeof(SkinCatalog), "_groups")!.SetValue(catalog, new List<SkinGroup> { necro, osty });
        AccessTools.Field(typeof(SkinCatalog), "_baselineIndexes")?.SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes")?.SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_configuredCardGroups")?.SetValue(catalog, Array.Empty<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_pckCardOptions")?.SetValue(catalog, Array.Empty<CardSkinOption>());
        AccessTools.Field(typeof(SkinCatalog), "_cardGroups")?.SetValue(catalog, new List<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_passthroughLocalizationFiles")?.SetValue(catalog, new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase));
        foreach (var setField in new[]
                 {
                     "_managedGodotScriptProviders", "_cosmeticLocalizationProviders", "_cosmeticLocalizationPaths",
                     "_directCharacterRuntimeProviders", "_scopedMonsterRuntimeProviders", "_interactiveRuntimeProviders",
                     "_instanceAnimationProviders"
                 })
        {
            AccessTools.Field(typeof(SkinCatalog), setField)?.SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders")!.SetValue(catalog,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { RedHoodProviderId, WitchProviderId, WitchVariantId });
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups")!.SetValue(catalog,
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [RedHoodProviderId] = ["necrobinder"],
                [WitchProviderId] = ["necrobinder", "osty"],
                [WitchVariantId] = ["necrobinder"]
            });
        return catalog;
    }

    private static Player CreateNecroPlayer(ulong netId)
    {
        var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, necro);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        return player;
    }

    private static RunState CreateRunState(List<Player> players)
    {
        var state = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
        AccessTools.Field(typeof(RunState), "<Players>k__BackingField")?.SetValue(state, players);
        AccessTools.Field(typeof(RunState), "_players")?.SetValue(state, players);
        return state;
    }

    private static NMerchantRoom CreateConcreteMerchantRoom(
        List<Player> players,
        out NMerchantCharacter hostVisual,
        out NMerchantCharacter teammateVisual)
    {
        var roomType = typeof(NMerchantRoom).IsAbstract
            ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
            : typeof(NMerchantRoom);
        var room = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
        GC.SuppressFinalize(room);
        hostVisual = FakeGodot<NMerchantCharacter>();
        teammateVisual = FakeGodot<NMerchantCharacter>();
        AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals")!.SetValue(room, new List<NMerchantCharacter> { hostVisual, teammateVisual });
        AccessTools.Field(typeof(NMerchantRoom), "_players")!.SetValue(room, new List<Player>(players));
        return room;
    }

    private static INetGameService CreateNetService(ulong netId, NetGameType gameType)
    {
        var proxy = DispatchProxy.Create<INetGameService, GateTestNetServiceProxy>();
        var wrapper = (GateTestNetServiceProxy)(object)proxy;
        wrapper.NetId = netId;
        wrapper.GameType = gameType;
        return proxy;
    }

    private static void SetTeammateManualSelection(ulong playerId, string characterId, string groupId, string optionId)
    {
        var syncObj = AccessTools.Field(typeof(MultiplayerSkinSync), "Sync")!.GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        var bump = AccessTools.Method(typeof(MultiplayerSkinSync), "BumpSelectionVersion")!;
        lock (syncObj)
        {
            manual[(playerId, characterId)] = (groupId, optionId);
        }

        bump.Invoke(null, [playerId]);
    }

    private static void ResetSync()
    {
        MultiplayerSkinSync.DetachFromRun(clearManualSelections: true);
        MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: false);
    }

    private static T FakeGodot<T>() where T : GodotObject
    {
        var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static void PatchLogBoundary(Harmony harmony)
    {
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Warn" or "Error"))
        {
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(SuppressLog)));
        }
    }

    private static void PatchRoomGodotStubs(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockIsInstanceValid)));
        harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockStringNameCtor)));
        harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.HasMeta)),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockFalse)));
        harmony.Patch(
            typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockGetParentNull)));
        harmony.Patch(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.Hide)),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockHide)));
        harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.AddChild)),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockAddChild)));
        harmony.Patch(
            AccessTools.Method(typeof(LocalContext), nameof(LocalContext.GetMe), [typeof(IRunState)]),
            prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockGetMeFromRunState)));
        var customEventFieldGetter = AccessTools.PropertyGetter(typeof(NEventRoom), nameof(NEventRoom.CustomEventNode));
        if (customEventFieldGetter != null)
        {
            harmony.Patch(customEventFieldGetter,
                prefix: new HarmonyMethod(typeof(MerchantRoomLocalSlotOwnershipGateTests), nameof(MockCustomEventNode)));
        }
    }

    private static bool SuppressLog() => false;
    private static bool MockIsInstanceValid(GodotObject? __0, ref bool __result) { __result = __0 != null; return false; }
    private static bool MockStringNameCtor() => false;
    private static bool MockStringNameImplicit(ref StringName __result)
    {
        var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        GC.SuppressFinalize(sn);
        __result = sn;
        return false;
    }
    private static bool MockFalse(ref bool __result) { __result = false; return false; }
    private static bool MockGetParentNull(ref Node? __result) { __result = null; return false; }
    private static bool MockHide() { _nodeHiddenCalls++; return false; }
    private static bool MockAddChild() { _nodeAddChildCalls++; return false; }
    private static bool MockGetMeFromRunState(ref Player? __result) { __result = _currentMePlayer; return false; }

    private static bool MockCustomEventNode(NEventRoom __instance, ref MegaCrit.Sts2.Core.Nodes.Events.ICustomEventNode? __result)
    {
        if (FakeCustomEventNodes.TryGetValue(__instance, out var custom))
        {
            __result = custom;
            return false;
        }

        return true;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public class GateTestNetServiceProxy : DispatchProxy
    {
        public ulong NetId { get; set; }
        public NetGameType GameType { get; set; } = NetGameType.Host;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name switch
            {
                "get_Type" => GameType,
                "get_NetId" => NetId,
                "get_IsConnected" => true,
                _ => method?.ReturnType == typeof(void)
                    ? null
                    : method?.ReturnType.IsValueType == true
                        ? Activator.CreateInstance(method.ReturnType)
                        : null
            };
    }

    // Mirrors BlueWitchNecrobinder.RoomPatch -> RoomAppearance.Enter structure for static IL + runtime gate tests.
    private static class SyntheticWitchRoomHooks
    {
        public static void Postfix(Control room, IRunState state) => Enter(room, state);

        private static void Enter(Control room, IRunState state)
        {
            var me = LocalContext.GetMe(state);
            if (me?.Character == null)
            {
                return;
            }

            if (room is NMerchantRoom merchantRoom)
            {
                var visual = merchantRoom.PlayerVisuals.FirstOrDefault();
                if (visual == null)
                {
                    return;
                }

                _witchMerchantCalls++;
                visual.Hide();
                visual.AddChild(FakeGodot<Node2D>());
                return;
            }

            if (room is NRestSiteRoom)
            {
                _witchRestCalls++;
                return;
            }

            if (room is NEventRoom eventRoom && eventRoom.CustomEventNode is NFakeMerchant)
            {
                _witchFakeMerchantCalls++;
            }
        }
    }

    private static class SyntheticUnrelatedRoomHooks
    {
        public static void Postfix(Control room, IRunState state)
        {
            _ = LocalContext.GetMe(state);
            _unrelatedCalls++;
        }
    }

    private static class SyntheticMultiplayerAwareRoomHooks
    {
        public static void Postfix(Control room, IRunState state)
        {
            _ = LocalContext.GetMe(state);
            if (room is NMerchantRoom merchantRoom)
            {
                foreach (var visual in merchantRoom.PlayerVisuals)
                {
                    _multiplayerLoopCalls++;
                    visual.Hide();
                    visual.AddChild(FakeGodot<Node2D>());
                }
            }
        }
    }
}
