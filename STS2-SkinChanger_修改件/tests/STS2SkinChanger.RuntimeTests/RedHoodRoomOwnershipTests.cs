using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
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
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

internal static class RedHoodRoomOwnershipTests
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type LoaderType = typeof(ManagedSkinModLoader);
    private static readonly Type ServiceType = typeof(SkinService);

    private static readonly List<(string Provider, bool Maid, Node? Node)> DecorateCalls = [];
    private static readonly List<string> AttachCombatCalls = [];
    private static readonly List<string> VisualPrefixCalls = [];
    private static readonly List<string> Logs = [];
    private static string? _throwOnDecorateProvider;
    private static bool _crusaderGlobalEnabled;
    private static IRunState? _activeRunState;

    private static bool MockPlayerRunState(ref IRunState? __result) { __result = _activeRunState; return false; }

    public static void OnSyntheticDecorate(string provider, bool maid, Node? node)
    {
        DecorateCalls.Add((provider, maid, node));
        if (_throwOnDecorateProvider == provider)
            throw new InvalidOperationException("synthetic decorate failure");
    }

    public static void OnSyntheticAttachCombat(string provider) => AttachCombatCalls.Add(provider);

    public static bool OnSyntheticVisualsPrefix(string provider)
    {
        VisualPrefixCalls.Add(provider);
        return false;
    }

    public static bool OnCrusaderAnimPathCustom(CharacterModel __instance, ref string __result)
    {
        if (!_crusaderGlobalEnabled) return true;
        __result = "res://crusader_override.tscn";
        return false;
    }

    internal static void Run()
    {
        var godotStubHarmony = new Harmony("SkinChanger.Tests.RedHoodGodotStubs." + Guid.NewGuid().ToString("N"));
        PatchGodotStubs(godotStubHarmony);
        try
        {
            TestSignatureValidation();
            TestMultiAssemblyOwnershipVariantScopeAndRoomWindow();
            Console.WriteLine("RedHood room ownership and RoomAnimPathWindow tests passed.");
        }
        finally
        {
            godotStubHarmony.UnpatchAll(godotStubHarmony.Id);
        }
    }

    private static void PatchGodotStubs(Harmony harmony)
    {
        harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockVoid)));
        harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockStringNameToString)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.SceneFilePath)),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockStringNull)));
        harmony.Patch(typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockVoid)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
            prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockIsInstanceValidTrue)));
    }

    private static bool MockStringNameToString(ref string __result) { __result = "node"; return false; }
    private static bool MockStringNull(ref string? __result) { __result = null; return false; }

    private static bool MockStringNameImplicit(ref StringName __result)
    {
        var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        GC.SuppressFinalize(sn);
        __result = sn;
        return false;
    }

    private static bool MockIsInstanceValidTrue(GodotObject? __0, ref bool __result)
    {
        __result = __0 != null;
        return false;
    }

    private static void TestSignatureValidation()
    {
        var validAsm = BuildSyntheticRedHoodAssembly("RedHoodValidSynth", includeDecorate: true, wrongDecorateSig: false, includeAttach: true, includeVisuals: true);
        var wrongSigAsm = BuildSyntheticRedHoodAssembly("RedHoodWrongSigSynth", includeDecorate: true, wrongDecorateSig: true, includeAttach: true, includeVisuals: true);
        var missingAttachAsm = BuildSyntheticRedHoodAssembly("RedHoodMissingAttachSynth", includeDecorate: true, wrongDecorateSig: false, includeAttach: false, includeVisuals: true);
        var regByAsm = (IDictionary)AccessTools.Field(typeof(RedHoodCompanionCompat), "RegisteredByAssembly")!.GetValue(null)!;
        var regByProv = (IDictionary)AccessTools.Field(typeof(RedHoodCompanionCompat), "RegisteredByProvider")!.GetValue(null)!;

        try
        {
            RedHoodCompanionCompat.Prepare("RedHoodValidSynth", "ironclad", validAsm);
            Require(regByAsm.Contains(validAsm) && regByProv.Contains("RedHoodValidSynth"),
                "满足精确静态签名的同命名空间程序集必须注册成功。");
            var validDecorate = validAsm.GetType("RedHoodNecrobinder.Mod")!.GetMethod("Decorate", Static)!;
            Require(Harmony.GetPatchInfo(validDecorate)?.Prefixes.Any(p => p.owner == Entry.ModId + ".redhood-companion") == true,
                "有效红帽程序集必须在 Mod.Decorate 安装归属前缀补丁。");

            RedHoodCompanionCompat.Prepare("RedHoodWrongSigSynth", "ironclad", wrongSigAsm);
            RedHoodCompanionCompat.Prepare("RedHoodMissingAttachSynth", "ironclad", missingAttachAsm);
            Require(!regByAsm.Contains(wrongSigAsm) && !regByProv.Contains("RedHoodWrongSigSynth"),
                "签名不匹配的同命名空间程序集必须被拒绝注册。");
            Require(!regByAsm.Contains(missingAttachAsm) && !regByProv.Contains("RedHoodMissingAttachSynth"),
                "缺少必要静态成员的程序集必须被拒绝注册。");
        }
        finally
        {
            RedHoodCompanionCompat.UnregisterForTests(validAsm);
            RedHoodCompanionCompat.UnregisterForTests(wrongSigAsm);
            RedHoodCompanionCompat.UnregisterForTests(missingAttachAsm);
        }
    }

    private static void TestMultiAssemblyOwnershipVariantScopeAndRoomWindow()
    {
        var ironcladAsm = BuildSyntheticRedHoodAssembly("RedHoodIronclad", true, false, true, true);
        var necroAsm = BuildSyntheticRedHoodAssembly("RedHoodNecrobinder", true, false, true, true);
        var crusaderAsm = BuildSyntheticCrusaderAssembly("CrusaderMock");

        var oldCatalog = ServiceType.GetProperty("Catalog", Static)!.GetValue(null);
        var oldConfig = ServiceType.GetProperty("Config", Static)!.GetValue(null);
        var loadedField = AccessTools.Field(ServiceType, "_configLoaded")!;
        var oldLoaded = loadedField.GetValue(null);
        var providerMap = (Dictionary<Assembly, HashSet<string>>)AccessTools.Field(LoaderType, "ProviderIdsByAssembly")!.GetValue(null)!;
        var activeRuntimes = (IDictionary)AccessTools.Field(LoaderType, "ActiveProviderRuntimes")!.GetValue(null)!;
        var prevNecroRuntime = activeRuntimes.Contains("RedHoodNecrobinder") ? activeRuntimes["RedHoodNecrobinder"] : null;
        var prevIroncladRuntime = activeRuntimes.Contains("RedHoodIronclad") ? activeRuntimes["RedHoodIronclad"] : null;
        var prevCrusaderRuntime = activeRuntimes.Contains("CrusaderMock") ? activeRuntimes["CrusaderMock"] : null;
        var netServiceField = AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!;
        var prevNetService = netServiceField.GetValue(null);
        var inRunField = AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!;
        var prevInRun = inRunField.GetValue(null);

        var harmony = new Harmony("SkinChanger.Tests.RedHoodRoom." + Guid.NewGuid().ToString("N"));
        MethodInfo? crusaderMerchantCustom = null;
        MethodInfo? crusaderRestCustom = null;

        try
        {
            Logs.Clear();
            harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info)), prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockLog)));
            harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)), prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockVoid)));
            harmony.Patch(AccessTools.Method(typeof(RestSiteCompanionCoordinator), nameof(RestSiteCompanionCoordinator.BindCharacter)), prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockVoid)));

            var catalog = CreateCatalog();
            var config = new SkinConfig();
            config.Selections["ironclad"] = "RedHoodIronclad";
            config.Selections["necrobinder"] = "RedHoodNecrobinder";
            ServiceType.GetProperty("Catalog", Static)!.SetValue(null, catalog);
            ServiceType.GetProperty("Config", Static)!.SetValue(null, config);
            loadedField.SetValue(null, true);

            providerMap[ironcladAsm] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RedHoodIronclad" };
            providerMap[necroAsm] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RedHoodNecrobinder" };
            providerMap[crusaderAsm] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CrusaderMock" };

            var runtimeType = LoaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
            var patchType = LoaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
            var emptyPatches = Array.CreateInstance(patchType, 0);
            object BuildRuntime(Assembly asm)
            {
                var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
                AccessTools.Field(runtimeType, "<Assembly>k__BackingField")!.SetValue(rt, asm);
                AccessTools.Field(runtimeType, "<Patches>k__BackingField")!.SetValue(rt, emptyPatches);
                AccessTools.Field(runtimeType, "<CharacterPresentationPatches>k__BackingField")!.SetValue(rt, emptyPatches);
                AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField")!.SetValue(rt, emptyPatches);
                AccessTools.Field(runtimeType, "<RunEnvironmentPatches>k__BackingField")!.SetValue(rt, emptyPatches);
                AccessTools.Field(runtimeType, "<RunEnvironmentControllers>k__BackingField")!.SetValue(rt, Array.Empty<object>());
                AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!
                    .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!.FieldType));
                return rt;
            }
            activeRuntimes["RedHoodIronclad"] = BuildRuntime(ironcladAsm);
            activeRuntimes["RedHoodNecrobinder"] = BuildRuntime(necroAsm);
            activeRuntimes["CrusaderMock"] = BuildRuntime(crusaderAsm);

            RedHoodCompanionCompat.Prepare("RedHoodIronclad", "ironclad", ironcladAsm);
            RedHoodCompanionCompat.Prepare("RedHoodNecrobinder", "necrobinder", necroAsm);

            // 1. Disambiguation across same-namespace assemblies
            var hostIron = CreatePlayer(1001UL, CreateModel<Ironclad>("IRONCLAD"));
            var mateIronOther = CreatePlayer(2002UL, CreateModel<Ironclad>("IRONCLAD"));
            var mateIronMaid = CreatePlayer(3003UL, CreateModel<Ironclad>("IRONCLAD"));
            var hostNecro = CreatePlayer(4004UL, CreateModel<Necrobinder>("NECROBINDER"));
            var mateNecroOther = CreatePlayer(5005UL, CreateModel<Necrobinder>("NECROBINDER"));
            var runState = CreateRunState([hostIron, mateIronOther, mateIronMaid, hostNecro, mateNecroOther]);
            _activeRunState = runState;
            harmony.Patch(AccessTools.PropertyGetter(typeof(Player), nameof(Player.RunState)), prefix: new HarmonyMethod(typeof(RedHoodRoomOwnershipTests), nameof(MockPlayerRunState)));
            AccessTools.Field(typeof(Player), "<RunState>k__BackingField")?.SetValue(hostIron, runState);
            AccessTools.Field(typeof(Player), "_runState")?.SetValue(hostIron, runState);

            var mpService = CreateNetService(1001UL, NetGameType.Host);
            netServiceField.SetValue(null, mpService);
            inRunField.SetValue(null, true);
            SetManualSelection(2002UL, "IRONCLAD", "ironclad", "CrusaderMock");
            SetManualSelection(3003UL, "IRONCLAD", "ironclad", "RedHoodIronclad::Maid:1");
            SetManualSelection(5005UL, "NECROBINDER", "necrobinder", "OtherNecro");

            Require(!RedHoodCompanionCompat.ShouldSuppressAuthorRestPoroForOwner(hostIron),
                "战士小红帽席位不得误触发亡灵巫师 Osty/Poro 抑制。");

            var ironDecorate = ironcladAsm.GetType("RedHoodNecrobinder.Mod")!.GetMethod("Decorate", Static)!;
            var ironMaidField = ironcladAsm.GetType("RedHoodNecrobinder.Mod")!.GetField("<Maid>k__BackingField", Static)!;
            var necroDecorate = necroAsm.GetType("RedHoodNecrobinder.Mod")!.GetMethod("Decorate", Static)!;
            var ironVisualPrefix = ironcladAsm.GetType("RedHoodNecrobinder.NativeCreatureVisuals")!.GetMethod("Prefix", Static)!;
            var necroVisualPrefix = necroAsm.GetType("RedHoodNecrobinder.NativeCreatureVisuals")!.GetMethod("Prefix", Static)!;

            // Merchant non-combat ownership + variant scope
            var merchantHost = (NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantCharacter));
            var merchantMate = (NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantCharacter));
            var merchantMaid = (NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantCharacter));
            var merchantNecroHost = (NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantCharacter));
            var merchantNecroMate = (NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantCharacter));
            GC.SuppressFinalize(merchantHost);
            GC.SuppressFinalize(merchantMate);
            GC.SuppressFinalize(merchantMaid);
            GC.SuppressFinalize(merchantNecroHost);
            GC.SuppressFinalize(merchantNecroMate);
            RedHoodCompanionCompat.BindMerchantOwner(merchantHost, hostIron);
            RedHoodCompanionCompat.BindMerchantOwner(merchantMate, mateIronOther);
            RedHoodCompanionCompat.BindMerchantOwner(merchantMaid, mateIronMaid);
            RedHoodCompanionCompat.BindMerchantOwner(merchantNecroHost, hostNecro);
            RedHoodCompanionCompat.BindMerchantOwner(merchantNecroMate, mateNecroOther);

            ironMaidField.SetValue(null, false);
            DecorateCalls.Clear();
            ironDecorate.Invoke(null, [merchantMate, "res://scenes/merchant/characters/ironclad_merchant.tscn"]);
            Require(DecorateCalls.Count == 0, "商店内非小红帽战士队友（CrusaderMock）必须跳过 RedHoodIronclad.Mod.Decorate。");

            ironDecorate.Invoke(null, [merchantMaid, "res://scenes/merchant/characters/ironclad_merchant.tscn"]);
            Require(DecorateCalls.Count == 1 && DecorateCalls[0] == ("RedHoodIronclad", true, merchantMaid),
                $"商店内选女仆态小红帽队友时，Decorate 期间静态 Maid 字段必须切换为 true（count={DecorateCalls.Count}）。");
            Require(!(bool)ironMaidField.GetValue(null)!,
                "Decorate 返回后，静态 Maid 字段必须恢复到先前的 false 状态。");

            // RestSite + Exception cleanup
            var restHost = CreateRestChar(hostIron);
            var restMate = CreateRestChar(mateIronOther);
            var restMaid = CreateRestChar(mateIronMaid);
            DecorateCalls.Clear();
            ironDecorate.Invoke(null, [restMate, "res://scenes/rest_site/characters/ironclad_rest_site.tscn"]);
            Require(DecorateCalls.Count == 0, "火堆内非小红帽战士队友必须跳过 RedHoodIronclad.Mod.Decorate。");

            ironDecorate.Invoke(null, [restHost, "res://scenes/rest_site/characters/ironclad_rest_site.tscn"]);
            Require(DecorateCalls.Count == 1 && DecorateCalls[0] == ("RedHoodIronclad", false, restHost),
                "火堆内本机战士小红帽必须放行，且读到 Maid=false。");

            _throwOnDecorateProvider = "RedHoodIronclad";
            var threw = false;
            try { ironDecorate.Invoke(null, [restMaid, "res://scenes/rest_site/characters/ironclad_rest_site.tscn"]); }
            catch (TargetInvocationException) { threw = true; }
            finally { _throwOnDecorateProvider = null; }
            Require(threw && !(bool)ironMaidField.GetValue(null)!,
                "即使 Decorate 抛异常，CleanupDecorateScope Finalizer 也必须恢复 Maid 与选人作用域。");

            // Simultaneous Necrobinder Decorate still works independently
            DecorateCalls.Clear();
            necroDecorate.Invoke(null, [merchantNecroMate, "res://scenes/merchant/characters/necrobinder_merchant.tscn"]);
            necroDecorate.Invoke(null, [merchantNecroHost, "res://scenes/merchant/characters/necrobinder_merchant.tscn"]);
            Require(DecorateCalls.Count == 1 && DecorateCalls[0].Provider == "RedHoodNecrobinder",
                "同命名空间双红帽并存时，Necrobinder 门控必须按自身程序集独立判定。");

            // Visuals prefix disambiguation by Assembly
            VisualPrefixCalls.Clear();
            var cHostIron = CreateCreature(hostIron);
            var cMateIron = CreateCreature(mateIronOther);
            var cHostNecro = CreateCreature(hostNecro);
            object?[] visualArgsAllowed = [cHostIron, null];
            object?[] visualArgsBlocked = [cMateIron, null];
            object?[] necroVisualArgsOnIron = [cHostIron, null];
            var allowedRes = (bool)ironVisualPrefix.Invoke(null, visualArgsAllowed)!;
            var blockedRes = (bool)ironVisualPrefix.Invoke(null, visualArgsBlocked)!;
            var necroBlockedRes = (bool)necroVisualPrefix.Invoke(null, necroVisualArgsOnIron)!;
            Require(VisualPrefixCalls.Count == 1 && VisualPrefixCalls[0] == "RedHoodIronclad" &&
                    !allowedRes && blockedRes && necroBlockedRes,
                "同命名空间 NativeCreatureVisuals.Prefix 必须按 Assembly 精确区分所属红帽提供者。");

            // 2. RoomAnimPathWindow + EnsureRoomAnimPathWindowGates
            var merchantGetter = AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.MerchantAnimPath))!;
            var restGetter = AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.RestSiteAnimPath))!;
            var crusaderClass = crusaderAsm.GetType("CrusaderMock.Patch")!;
            crusaderMerchantCustom = crusaderClass.GetMethod("MerchantCustom", Static)!;
            crusaderRestCustom = crusaderClass.GetMethod("RestCustom", Static)!;
            harmony.Patch(merchantGetter, prefix: new HarmonyMethod(crusaderMerchantCustom));
            harmony.Patch(restGetter, prefix: new HarmonyMethod(crusaderRestCustom));

            var kindType = LoaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
            var prefixKind = Enum.Parse(kindType, "Prefix");
            var patches = Array.CreateInstance(patchType, 2);
            patches.SetValue(Activator.CreateInstance(patchType, merchantGetter, crusaderMerchantCustom, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 0);
            patches.SetValue(Activator.CreateInstance(patchType, restGetter, crusaderRestCustom, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 1);
            var installed = (int)AccessTools.Method(LoaderType, "EnsureRoomAnimPathWindowGates")!.Invoke(null, [crusaderAsm, patches])!;
            Require(installed == 2, $"EnsureRoomAnimPathWindowGates 必须接入 MerchantAnimPath 与 RestSiteAnimPath 共 2 个回调（实际={installed}）。");

            _crusaderGlobalEnabled = true;
            // Outside window -> untouched (crusader global override still applies)
            Require(hostIron.Character.MerchantAnimPath == "res://crusader_override.tscn" &&
                    hostIron.Character.RestSiteAnimPath == "res://crusader_override.tscn",
                "非多人房间路径窗口外，全局 MerchantAnimPath/RestSiteAnimPath 回调必须保持完全原样透传。");

            // Inside window for RedHood host -> CrusaderMock bypassed -> canonical ironclad path
            var redHoodMerchant = RoomAnimPathWindow.ResolveMerchantAnimPath(hostIron);
            string redHoodRest;
            using (RoomAnimPathWindow.Begin(hostIron))
                redHoodRest = hostIron.Character.RestSiteAnimPath;
            Require(redHoodMerchant != "res://crusader_override.tscn" && redHoodRest != "res://crusader_override.tscn",
                "在多人房间路径窗口内读取小红帽席位路径时，非归属 Crusader 补丁必须被旁路。");

            // Inside window for CrusaderMock teammate -> allowed!
            var mateMerchant = RoomAnimPathWindow.ResolveMerchantAnimPath(mateIronOther);
            string mateRest;
            using (RoomAnimPathWindow.Begin(mateIronOther))
                mateRest = mateIronOther.Character.RestSiteAnimPath;
            Require(mateMerchant == "res://crusader_override.tscn" && mateRest == "res://crusader_override.tscn",
                "在多人房间路径窗口内读取 Crusader 自己席位时，Crusader 补丁必须照常放行。");

            // Exception inside window restores ActiveOwner == null
            try { using (RoomAnimPathWindow.Begin(hostIron)) throw new InvalidOperationException("boom"); }
            catch (InvalidOperationException) { }
            Require(RoomAnimPathWindow.ActiveOwner == null, "RoomAnimPathWindow 发生异常时必须在 Dispose 后清空 ActiveOwner。");

            // Mixed custom-character & singleplayer boundary
            var customCharType = typeof(AnimatorPatchDiscoveryTests).GetNestedType("AnimatorFixtureCharacter", BindingFlags.NonPublic)!;
            var customChar = (CharacterModel)RuntimeHelpers.GetUninitializedObject(customCharType);
            var customPlayer = CreatePlayer(6006UL, customChar);
            Require(!RoomAnimPathWindow.ShouldUseMultiplayerRoomPathWindow([hostIron]), "单人局不得开启多人房间路径窗口。");
            Require(!RoomAnimPathWindow.ShouldUseMultiplayerRoomPathWindow([hostIron, customPlayer]), "含自定义角色混编的多人局不得开启房间路径窗口。");
            Require(RoomAnimPathWindow.ShouldUseMultiplayerRoomPathWindow([hostIron, mateIronOther]), "纯原生职业多人局必须开启房间路径窗口。");
        }
        finally
        {
            if (crusaderMerchantCustom != null) ManagedSkinModLoader.ClearRoomAnimPathWindowGateForTests(crusaderMerchantCustom);
            if (crusaderRestCustom != null) ManagedSkinModLoader.ClearRoomAnimPathWindowGateForTests(crusaderRestCustom);
            RedHoodCompanionCompat.UnregisterForTests(ironcladAsm);
            RedHoodCompanionCompat.UnregisterForTests(necroAsm);
            providerMap.Remove(ironcladAsm);
            providerMap.Remove(necroAsm);
            providerMap.Remove(crusaderAsm);
            if (prevIroncladRuntime != null) activeRuntimes["RedHoodIronclad"] = prevIroncladRuntime; else activeRuntimes.Remove("RedHoodIronclad");
            if (prevNecroRuntime != null) activeRuntimes["RedHoodNecrobinder"] = prevNecroRuntime; else activeRuntimes.Remove("RedHoodNecrobinder");
            if (prevCrusaderRuntime != null) activeRuntimes["CrusaderMock"] = prevCrusaderRuntime; else activeRuntimes.Remove("CrusaderMock");
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true);
            MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: false);
            ServiceType.GetProperty("Catalog", Static)!.SetValue(null, oldCatalog);
            ServiceType.GetProperty("Config", Static)!.SetValue(null, oldConfig);
            loadedField.SetValue(null, oldLoaded);
            netServiceField.SetValue(null, prevNetService);
            inRunField.SetValue(null, prevInRun);
            _crusaderGlobalEnabled = false;
            _activeRunState = null;
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static Assembly BuildSyntheticRedHoodAssembly(string asmName, bool includeDecorate, bool wrongDecorateSig, bool includeAttach, bool includeVisuals)
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(asmName), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule(asmName + ".dll");
        var modType = mb.DefineType("RedHoodNecrobinder.Mod", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var maidField = modType.DefineField("<Maid>k__BackingField", typeof(bool), FieldAttributes.Public | FieldAttributes.Static);

        if (includeDecorate)
        {
            var dec = wrongDecorateSig
                ? modType.DefineMethod("Decorate", MethodAttributes.Public | MethodAttributes.Static, typeof(bool), [typeof(Node)])
                : modType.DefineMethod("Decorate", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(Node), typeof(string)]);
            var il = dec.GetILGenerator();
            if (wrongDecorateSig) { il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret); }
            else
            {
                il.Emit(OpCodes.Ldstr, asmName);
                il.Emit(OpCodes.Ldsfld, maidField);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, typeof(RedHoodRoomOwnershipTests).GetMethod(nameof(OnSyntheticDecorate), Static)!);
                il.Emit(OpCodes.Ret);
            }
        }
        if (includeAttach)
        {
            var att = modType.DefineMethod("AttachCombat", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(NCreature)]);
            var il = att.GetILGenerator();
            il.Emit(OpCodes.Ldstr, asmName);
            il.Emit(OpCodes.Call, typeof(RedHoodRoomOwnershipTests).GetMethod(nameof(OnSyntheticAttachCombat), Static)!);
            il.Emit(OpCodes.Ret);
        }
        var createdMod = modType.CreateType()!;

        if (includeVisuals)
        {
            var visType = mb.DefineType("RedHoodNecrobinder.NativeCreatureVisuals", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            var pre = visType.DefineMethod("Prefix", MethodAttributes.Public | MethodAttributes.Static, typeof(bool), [typeof(Creature), typeof(NCreatureVisuals).MakeByRefType()]);
            var il = pre.GetILGenerator();
            il.Emit(OpCodes.Ldstr, asmName);
            il.Emit(OpCodes.Call, typeof(RedHoodRoomOwnershipTests).GetMethod(nameof(OnSyntheticVisualsPrefix), Static)!);
            il.Emit(OpCodes.Ret);
            visType.CreateType();
        }
        return createdMod.Assembly;
    }

    private static Assembly BuildSyntheticCrusaderAssembly(string asmName)
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(asmName), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule(asmName + ".dll");
        var t = mb.DefineType("CrusaderMock.Patch", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        foreach (var mName in new[] { "MerchantCustom", "RestCustom" })
        {
            var m = t.DefineMethod(mName, MethodAttributes.Public | MethodAttributes.Static, typeof(bool), [typeof(CharacterModel), typeof(string).MakeByRefType()]);
            m.DefineParameter(1, ParameterAttributes.None, "__instance");
            m.DefineParameter(2, ParameterAttributes.None, "__result");
            var il = m.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, typeof(RedHoodRoomOwnershipTests).GetMethod(nameof(OnCrusaderAnimPathCustom), Static)!);
            il.Emit(OpCodes.Ret);
        }
        return t.CreateType()!.Assembly;
    }

    private static SkinCatalog CreateCatalog()
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var maidState = new ManualCharacterState("RedHoodNecrobinder.Mod", "<Maid>k__BackingField", true, "RedHoodNecrobinder.Mod", "set_Maid", null, []);
        var iron = new SkinGroup("ironclad", "ironclad");
        var redHoodOpt = new SkinOption("RedHoodIronclad", "RedHood", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true)
        {
            ManualCharacterVariant = new ManualCharacterVariant(maidState, false)
        };
        var redHoodMaidOpt = new SkinOption("RedHoodIronclad::Maid:1", "RedHoodMaid", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true, ProviderId: "RedHoodIronclad")
        {
            ManualCharacterVariant = new ManualCharacterVariant(maidState, true)
        };
        iron.Options.Add(redHoodOpt);
        iron.Options.Add(redHoodMaidOpt);
        iron.Options.Add(new SkinOption("CrusaderMock", "Crusader", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var necro = new SkinGroup("necrobinder", "necrobinder");
        necro.Options.Add(new SkinOption("RedHoodNecrobinder", "RedHoodN", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption("OtherNecro", "Other", new Dictionary<string, ResourceAsset>()));

        var emptyGame = (PckArchive)RuntimeHelpers.GetUninitializedObject(typeof(PckArchive));
        AccessTools.Field(typeof(PckArchive), "<Path>k__BackingField")!.SetValue(emptyGame, "GameBaseline.pck");
        var entriesField = AccessTools.Field(typeof(PckArchive), "_entries")!;
        entriesField.SetValue(emptyGame, Activator.CreateInstance(entriesField.FieldType, [StringComparer.OrdinalIgnoreCase]));
        AccessTools.Field(typeof(SkinCatalog), "_gameArchive")!.SetValue(catalog, emptyGame);
        AccessTools.Field(typeof(SkinCatalog), "_globalWriteProtection")!.SetValue(catalog, new Lazy<GlobalWriteProtection>(() => new GlobalWriteProtection(emptyGame, static _ => [])));
        AccessTools.Field(typeof(SkinCatalog), "_groups")!.SetValue(catalog, new List<SkinGroup> { iron, necro });
        foreach (var listField in new[] { "_baselineIndexes", "_cosmeticIndexes" })
            AccessTools.Field(typeof(SkinCatalog), listField)?.SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_configuredCardGroups")?.SetValue(catalog, Array.Empty<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_pckCardOptions")?.SetValue(catalog, Array.Empty<CardSkinOption>());
        AccessTools.Field(typeof(SkinCatalog), "_cardGroups")?.SetValue(catalog, new List<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_passthroughLocalizationFiles")?.SetValue(catalog, new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase));
        foreach (var setField in new[] { "_managedGodotScriptProviders", "_cosmeticLocalizationProviders", "_cosmeticLocalizationPaths", "_directCharacterRuntimeProviders", "_noPckDirectCharacterRuntimeProviders", "_scopedMonsterRuntimeProviders", "_interactiveRuntimeProviders", "_instanceAnimationProviders" })
            AccessTools.Field(typeof(SkinCatalog), setField)?.SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_characterAppearanceGroupIds")!.SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ironclad", "necrobinder" });
        AccessTools.Field(typeof(SkinCatalog), "_resourceGroupIds")!.SetValue(catalog, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_scopedMonsterRuntimeProviderGroups")!.SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders")!.SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RedHoodIronclad", "RedHoodNecrobinder", "CrusaderMock" });
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups")!.SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["RedHoodIronclad"] = ["ironclad"],
            ["RedHoodNecrobinder"] = ["necrobinder"],
            ["CrusaderMock"] = ["ironclad"]
        });
        return catalog;
    }

    private static T CreateModel<T>(string entry) where T : CharacterModel
    {
        var model = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(model, new ModelId("CHARACTER", entry));
        return model;
    }

    private static Player CreatePlayer(ulong netId, CharacterModel character)
    {
        var p = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(p, netId);
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(p, character);
        return p;
    }

    private static RunState CreateRunState(List<Player> players)
    {
        var state = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
        AccessTools.Field(typeof(RunState), "<Players>k__BackingField")?.SetValue(state, players);
        AccessTools.Field(typeof(RunState), "_players")?.SetValue(state, players);
        return state;
    }

    private static Creature CreateCreature(Player owner)
    {
        var c = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(c, owner);
        return c;
    }

    private static NRestSiteCharacter CreateRestChar(Player owner)
    {
        var r = (NRestSiteCharacter)RuntimeHelpers.GetUninitializedObject(typeof(NRestSiteCharacter));
        GC.SuppressFinalize(r);
        AccessTools.Field(typeof(NRestSiteCharacter), "<Player>k__BackingField")?.SetValue(r, owner);
        AccessTools.Field(typeof(NRestSiteCharacter), "_player")?.SetValue(r, owner);
        return r;
    }

    private static INetGameService CreateNetService(ulong netId, NetGameType type)
    {
        var svc = DispatchProxy.Create<INetGameService, GateTestNetServiceProxy>();
        var proxy = (GateTestNetServiceProxy)(object)svc;
        proxy.NetId = netId;
        proxy.GameType = type;
        return svc;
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

    private static void SetManualSelection(ulong netId, string charEntry, string groupId, string optionId)
    {
        var syncObj = AccessTools.Field(typeof(MultiplayerSkinSync), "Sync")!.GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        lock (syncObj) { manual[(netId, charEntry)] = (groupId, optionId); }
        AccessTools.Method(typeof(MultiplayerSkinSync), "BumpSelectionVersion")!.Invoke(null, [netId]);
    }

    private static bool MockVoid() => false;
    private static bool MockLog(string __0) { Logs.Add(__0); return false; }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
