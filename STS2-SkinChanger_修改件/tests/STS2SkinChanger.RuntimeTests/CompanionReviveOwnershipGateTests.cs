using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class CompanionReviveOwnershipGateTests
{
    private const ulong HostNetId = 1001UL;
    private const ulong TeammateNetId = 2002UL;
    private const string WitchProviderId = "SyntheticWitchReviveProvider";
    private const string OrchisProviderId = "SyntheticOrchisReviveProvider";

    private static readonly Assembly TestAssembly = typeof(CompanionReviveOwnershipGateTests).Assembly;
    private static readonly Type LoaderType = typeof(ManagedSkinModLoader);
    private static readonly Type ServiceType = typeof(SkinService);

    private static int _witchVoidReviveCalls;
    private static int _witchBoolReviveCalls;
    private static int _witchDeathCalls;
    private static int _orchisRevealPrefixCalls;
    private static bool _ostyBodyVisible;
    private static GodotObject? _fakeBoundSpriteNode;

    internal static void Run()
    {
        var harmony = new Harmony("SkinChanger.Tests.CompanionReviveOwnership." + Guid.NewGuid().ToString("N"));
        var oldCatalog = SkinService.Catalog;
        var oldConfig = SkinService.Config;
        var providerMap = (Dictionary<Assembly, HashSet<string>>)AccessTools.Field(LoaderType, "ProviderIdsByAssembly")!.GetValue(null)!;
        var hadAssembly = providerMap.TryGetValue(TestAssembly, out var prevProviders);
        var prevProvidersCopy = hadAssembly && prevProviders != null
            ? new HashSet<string>(prevProviders, StringComparer.OrdinalIgnoreCase)
            : null;
        var activeRuntimes = (IDictionary)AccessTools.Field(LoaderType, "ActiveProviderRuntimes")!.GetValue(null)!;
        var hadOrchisRuntime = activeRuntimes.Contains(OrchisProviderId);
        var prevOrchisRuntime = hadOrchisRuntime ? activeRuntimes[OrchisProviderId] : null;
        var gateOwners = (ConcurrentDictionary<MethodBase, Assembly>)AccessTools.Field(LoaderType, "CombatVisualOwnershipGateOwners")!.GetValue(null)!;

        var startReviveTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.StartReviveAnim))!;
        var startDeathTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.StartDeathAnim))!;
        var voidReviveCallback = AccessTools.DeclaredMethod(typeof(CompanionReviveOwnershipGateTests), nameof(SyntheticWitchRevivePostfix))!;
        var boolReviveCallback = AccessTools.DeclaredMethod(typeof(CompanionReviveOwnershipGateTests), nameof(SyntheticWitchReviveBoolPrefix))!;
        var deathCallback = AccessTools.DeclaredMethod(typeof(CompanionReviveOwnershipGateTests), nameof(SyntheticWitchDeathPrefix))!;
        var orchisRevealCallback = AccessTools.DeclaredMethod(typeof(CompanionReviveOwnershipGateTests), nameof(SyntheticOrchisRevealPrefix))!;

        try
        {
            PatchTestStubs(harmony);

            var patchType = LoaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
            var kindType = LoaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
            var runtimeType = LoaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
            var prefixKind = Enum.Parse(kindType, "Prefix");
            var postfixKind = Enum.Parse(kindType, "Postfix");

            var patches = Array.CreateInstance(patchType, 3);
            patches.SetValue(Activator.CreateInstance(patchType, startReviveTarget, voidReviveCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 0);
            patches.SetValue(Activator.CreateInstance(patchType, startReviveTarget, boolReviveCallback, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 1);
            patches.SetValue(Activator.CreateInstance(patchType, startDeathTarget, deathCallback, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 2);

            providerMap[TestAssembly] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { WitchProviderId };

            var ensureGates = AccessTools.Method(LoaderType, "EnsureCombatVisualOwnershipGates")!;
            var installed = (int)ensureGates.Invoke(null, [TestAssembly, patches])!;
            Require(installed == 2, $"EnsureCombatVisualOwnershipGates 必须仅接入 StartReviveAnim 的 2 个回调，实际={installed}。");
            Require(gateOwners.ContainsKey(voidReviveCallback) && gateOwners.ContainsKey(boolReviveCallback),
                "NCreature.StartReviveAnim 的 void Postfix 与 bool Prefix 必须已登记归属门控。");
            Require(!gateOwners.ContainsKey(deathCallback),
                "NCreature.StartDeathAnim 不得被战斗视觉归属门控拦截。");

            var catalog = CreateCatalog();
            var config = new SkinConfig();
            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, catalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, config);

            ResetSync();
            var netServiceField = AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!;
            var inRunField = AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!;
            netServiceField.SetValue(null, CreateNetService(HostNetId, NetGameType.Host));
            inRunField.SetValue(null, true);

            var hostPlayer = CreateNecroPlayer(HostNetId, out var hostCreature, out var hostNode);
            var teammatePlayer = CreateNecroPlayer(TeammateNetId, out var teammateCreature, out var teammateNode);
            var hostOsty = CreateOstyFor(hostPlayer, out var hostOstyNode);
            var teammateOsty = CreateOstyFor(teammatePlayer, out var teammateOstyNode);
            var ownerlessEnemy = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            var ownerlessNode = CreateCreatureNode(ownerlessEnemy);

            // Scenario 1 (reported O1): MP teammate body = Witch, teammate Osty = independent Orchis.
            config.Selections["necrobinder"] = SkinCatalog.BaseOptionId;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            config.CompanionSelectionDecoupled = false;
            SetTeammateManualSelection(TeammateNetId, "NECROBINDER", "necrobinder", WitchProviderId);
            SetTeammateManualCompanionSelection(TeammateNetId, "osty", OrchisProviderId);

            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(teammateOstyNode);
            var boolContinue = SyntheticWitchReviveBoolPrefix(teammateOstyNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible &&
                    boolContinue && _witchBoolReviveCalls == 0,
                $"联机队友本体魔女+队友奥斯提独立奥契丝复活时，魔女回调必须被拦、奥斯提身体保持可见且 bool 前置放行原方法（void={_witchVoidReviveCalls}, bool={_witchBoolReviveCalls}, visible={_ostyBodyVisible}, cont={boolContinue}）。");

            // Teammate Osty explicitly set to game default (__base__) is also independent -> blocked.
            SetTeammateManualCompanionSelection(TeammateNetId, "osty", SkinCatalog.BaseOptionId);
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(teammateOstyNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible,
                "联机队友奥斯提显式设为原版（__base__）时，队友魔女复活回调也必须被拦截。");

            // Scenario 2: Teammate body = Witch + teammate Osty = FollowOwner -> ALLOWED!
            ClearTeammateManualCompanionSelection(TeammateNetId, "osty");
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(teammateOstyNode);
            boolContinue = SyntheticWitchReviveBoolPrefix(teammateOstyNode);
            Require(_witchVoidReviveCalls == 1 && !_ostyBodyVisible &&
                    !boolContinue && _witchBoolReviveCalls == 1,
                $"队友奥斯提跟随主人魔女复活时，魔女复活回调必须照常执行（void={_witchVoidReviveCalls}, bool={_witchBoolReviveCalls}）。");

            // Scenario 3: Teammate player body node (node == witchNode) revive -> ALLOWED; non-owner host -> BLOCKED!
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(teammateNode);
            Require(_witchVoidReviveCalls == 1 && !_ostyBodyVisible,
                $"拥有魔女的玩家本体节点复活时，魔女复活回调必须照常执行（calls={_witchVoidReviveCalls}）。");

            config.Selections["necrobinder"] = OrchisProviderId;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible,
                "联机本机玩家本体选用非魔女皮肤时，魔女复活回调必须在本机玩家节点被拦截。");

            // Scenario 4 (requirement #5): MP host local body = Witch + local Osty = independent Orchis / __base__ -> BLOCKED!
            config.Selections["necrobinder"] = WitchProviderId;
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = OrchisProviderId;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostOstyNode);
            boolContinue = SyntheticWitchReviveBoolPrefix(hostOstyNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible &&
                    boolContinue && _witchBoolReviveCalls == 0,
                $"联机主机本机本体魔女+本机奥斯提独立奥契丝复活时，魔女回调必须被拦且奥斯提保持可见（void={_witchVoidReviveCalls}, visible={_ostyBodyVisible}）。");

            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostOstyNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible,
                "联机主机本机本体魔女+本机奥斯提解耦原版时，魔女复活回调也必须被拦截。");

            // Host follow-owner Osty & host Witch player body -> ALLOWED!
            config.CompanionSelectionDecoupled = false;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostOstyNode);
            Require(_witchVoidReviveCalls == 1,
                "联机主机本机奥斯提跟随主人魔女复活时，魔女回调必须照常执行。");

            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostNode);
            Require(_witchVoidReviveCalls == 1,
                "联机主机本机玩家本体魔女节点复活时，魔女回调必须照常执行。");

            // Scenario 5: Ownerless enemy -> always ALLOWED!
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(ownerlessNode);
            Require(_witchVoidReviveCalls == 1,
                "无主生物（敌怪）不得被战斗视觉归属门控拦截。");

            // Scenario 6: Singleplayer (_netService == null).
            netServiceField.SetValue(null, null);
            inRunField.SetValue(null, false);

            // 6a: Singleplayer decoupled host: body = Witch, Osty = independent Orchis -> BLOCKED on Osty, ALLOWED on Witch body!
            config.Selections["necrobinder"] = WitchProviderId;
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = OrchisProviderId;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostOstyNode);
            Require(_witchVoidReviveCalls == 0 && _ostyBodyVisible,
                "单机本体魔女+奥斯提独立奥契丝复活时，魔女随从复活回调必须被拦截、奥斯提保持可见。");
            SyntheticWitchRevivePostfix(hostNode);
            Require(_witchVoidReviveCalls == 1,
                "单机本体魔女+奥斯提独立时，玩家本体节点复活仍必须照常执行。");

            // 6b: Normal singleplayer (follow-owner Osty, even if selections point elsewhere) -> ZERO IMPACT!
            config.CompanionSelectionDecoupled = false;
            config.Selections["necrobinder"] = WitchProviderId;
            ResetCounters(ostyVisible: true);
            SyntheticWitchRevivePostfix(hostOstyNode);
            SyntheticWitchRevivePostfix(teammateOstyNode);
            SyntheticWitchRevivePostfix(teammateNode);
            Require(_witchVoidReviveCalls == 3,
                $"单机正常（未解耦）路径必须零影响放行所有复活回调，实际执行={_witchVoidReviveCalls}/3。");

            // Scenario 7: IsCompanionRevealPresentationPatch + ReplaySelectedCompanionReveal non-regression.
            var isRevealMethod = AccessTools.Method(LoaderType, "IsCompanionRevealPresentationPatch")!;
            var revealPatch = Activator.CreateInstance(
                patchType, startReviveTarget, orchisRevealCallback, prefixKind, Priority.Normal,
                Array.Empty<string>(), Array.Empty<string>(), false)!;
            Require((bool)isRevealMethod.Invoke(null, [revealPatch, true, false, true])!,
                "IsCompanionRevealPresentationPatch 对 StartReviveAnim 前置的识别绝不能被破坏。");

            // Also ensure even if revealCallback is gated under COMBAT ownership while an owner mismatch
            // would otherwise happen, explicit ReplaySelectedCompanionReveal bypasses the gate for that callback.
            var revealList = Array.CreateInstance(patchType, 1);
            revealList.SetValue(revealPatch, 0);
            var installedReveal = (int)ensureGates.Invoke(null, [TestAssembly, revealList])!;
            Require(installedReveal == 1, "测试重放回调应成功接入外层门控以验证旁路保护。");

            var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
            var emptyArr = Array.CreateInstance(patchType, 0);
            AccessTools.Field(runtimeType, "<Patches>k__BackingField")!.SetValue(rt, revealList);
            AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField")!.SetValue(rt, emptyArr);
            AccessTools.Field(runtimeType, "<CreatureVisualFactoryPatches>k__BackingField")!.SetValue(rt, emptyArr);
            AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!
                .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!.FieldType));
            activeRuntimes[OrchisProviderId] = rt;

            netServiceField.SetValue(null, CreateNetService(HostNetId, NetGameType.Host));
            inRunField.SetValue(null, true);
            config.CompanionSelectionDecoupled = false;
            _orchisRevealPrefixCalls = 0;
            ManagedSkinModLoader.ReplaySelectedCompanionReveal(OrchisProviderId, teammateOstyNode);
            Require(_orchisRevealPrefixCalls == 1,
                $"ReplaySelectedCompanionReveal 显式重放 StartReviveAnim 前置时绝不能被外层归属门控拦掉（calls={_orchisRevealPrefixCalls}）。");

            // Verify dead companion still does not trigger reveal replay.
            AccessTools.Field(typeof(Creature), "_currentHp")!.SetValue(teammateOsty, 0);
            _orchisRevealPrefixCalls = 0;
            ManagedSkinModLoader.ReplaySelectedCompanionReveal(OrchisProviderId, teammateOstyNode);
            Require(_orchisRevealPrefixCalls == 0,
                "已死亡的随从调用 ReplaySelectedCompanionReveal 仍必须被拒绝。");

            // Verify StartDeathAnim callback executes untouched.
            _witchDeathCalls = 0;
            SyntheticWitchDeathPrefix(teammateOstyNode);
            Require(_witchDeathCalls == 1, "未受门控的 StartDeathAnim 回调必须保持原样可执行。");

            Console.WriteLine("Companion revive ownership gate tests passed.");
        }
        finally
        {
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(voidReviveCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(boolReviveCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(orchisRevealCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(deathCallback);

            if (hadAssembly && prevProvidersCopy != null)
            {
                providerMap[TestAssembly] = prevProvidersCopy;
            }
            else
            {
                providerMap.Remove(TestAssembly);
            }

            if (hadOrchisRuntime && prevOrchisRuntime != null)
            {
                activeRuntimes[OrchisProviderId] = prevOrchisRuntime;
            }
            else
            {
                activeRuntimes.Remove(OrchisProviderId);
            }

            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldCatalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldConfig);
            ResetSync();
            harmony.UnpatchAll(harmony.Id);
            _fakeBoundSpriteNode = null;
            ResetCounters(ostyVisible: true);
        }
    }

    private static void ResetCounters(bool ostyVisible)
    {
        _witchVoidReviveCalls = 0;
        _witchBoolReviveCalls = 0;
        _witchDeathCalls = 0;
        _ostyBodyVisible = ostyVisible;
    }

    private static SkinCatalog CreateCatalog()
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var necro = new SkinGroup("necrobinder", "necrobinder");
        necro.Options.Add(new SkinOption(WitchProviderId, "BlueWitch", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption(OrchisProviderId, "Orchis", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var osty = new SkinGroup("osty", "osty");
        osty.Options.Add(new SkinOption(WitchProviderId, "BlueWitchOsty", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        osty.Options.Add(new SkinOption(OrchisProviderId, "OrchisOsty", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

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
        AccessTools.Field(typeof(SkinCatalog), "_characterAppearanceGroupIds")!.SetValue(catalog,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "necrobinder" });
        AccessTools.Field(typeof(SkinCatalog), "_scopedMonsterRuntimeProviderGroups")?.SetValue(catalog,
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_resourceGroupIds")?.SetValue(catalog,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders")!.SetValue(catalog,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { WitchProviderId, OrchisProviderId });
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups")!.SetValue(catalog,
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [WitchProviderId] = ["necrobinder", "osty"],
                [OrchisProviderId] = ["necrobinder", "osty"]
            });
        return catalog;
    }

    private static Player CreateNecroPlayer(ulong netId, out Creature creature, out NCreature node)
    {
        var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, necro);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);

        creature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(creature, player);
        AccessTools.Field(typeof(Creature), "_currentHp")!.SetValue(creature, 50);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField")!.SetValue(player, creature);

        node = CreateCreatureNode(creature);
        return player;
    }

    private static Creature CreateOstyFor(Player owner, out NCreature node)
    {
        var ostyMonster = (Osty)RuntimeHelpers.GetUninitializedObject(typeof(Osty));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(ostyMonster, new ModelId("MONSTER", "OSTY"));
        var ostyCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Monster>k__BackingField")!.SetValue(ostyCreature, ostyMonster);
        AccessTools.Field(typeof(Creature), "_petOwner")!.SetValue(ostyCreature, owner);
        AccessTools.Field(typeof(Creature), "_currentHp")!.SetValue(ostyCreature, 20);
        node = CreateCreatureNode(ostyCreature);
        return ostyCreature;
    }

    private static NCreature CreateCreatureNode(Creature creature)
    {
        var node = FakeGodot<NCreature>();
        AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField")!.SetValue(node, creature);
        var visuals = FakeGodot<NCreatureVisuals>();
        var spineBody = (MegaSprite)RuntimeHelpers.GetUninitializedObject(typeof(MegaSprite));
        AccessTools.Field(typeof(NCreatureVisuals), "<SpineBody>k__BackingField")!.SetValue(visuals, spineBody);
        AccessTools.Field(typeof(NCreature), "<Visuals>k__BackingField")!.SetValue(node, visuals);
        return node;
    }

    private static INetGameService CreateNetService(ulong netId, NetGameType gameType)
    {
        var proxy = DispatchProxy.Create<INetGameService, ReviveTestNetServiceProxy>();
        var wrapper = (ReviveTestNetServiceProxy)(object)proxy;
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

    private static void SetTeammateManualCompanionSelection(ulong playerId, string groupId, string optionId)
    {
        var syncObj = AccessTools.Field(typeof(MultiplayerSkinSync), "Sync")!.GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualCompanionSelections")!.GetValue(null)!;
        lock (syncObj)
        {
            manual[(playerId, groupId)] = optionId;
        }
    }

    private static void ClearTeammateManualCompanionSelection(ulong playerId, string groupId)
    {
        var syncObj = AccessTools.Field(typeof(MultiplayerSkinSync), "Sync")!.GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualCompanionSelections")!.GetValue(null)!;
        lock (syncObj)
        {
            manual.Remove((playerId, groupId));
        }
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

    private static void PatchTestStubs(Harmony harmony)
    {
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Warn" or "Error"))
        {
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(SuppressLog)));
        }

        _fakeBoundSpriteNode = FakeGodot<Node2D>();
        harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(MockStringNameCtor)));
        harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.HasSpineAnimation)),
            prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(MockTrue)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(MegaSpineBinding), nameof(MegaSpineBinding.BoundObject)),
            prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(MockBoundObject)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
            prefix: new HarmonyMethod(typeof(CompanionReviveOwnershipGateTests), nameof(MockCanvasHidden)));
    }

    private static bool SuppressLog() => false;
    private static bool MockStringNameCtor() => false;
    private static bool MockStringNameImplicit(ref StringName __result)
    {
        var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        GC.SuppressFinalize(sn);
        __result = sn;
        return false;
    }
    private static bool MockTrue(ref bool __result) { __result = true; return false; }
    private static bool MockBoundObject(ref GodotObject? __result) { __result = _fakeBoundSpriteNode; return false; }
    private static bool MockCanvasHidden(ref bool __result) { __result = false; return false; }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public class ReviveTestNetServiceProxy : DispatchProxy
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

    public static void SyntheticWitchRevivePostfix(NCreature __instance)
    {
        _witchVoidReviveCalls++;
        // Mirrors BlueWitchNecrobinder.BattleAppearance.Revived -> HideOriginal(node).
        _ostyBodyVisible = false;
    }

    public static bool SyntheticWitchReviveBoolPrefix(NCreature __instance)
    {
        _witchBoolReviveCalls++;
        return false;
    }

    public static void SyntheticWitchDeathPrefix(NCreature __instance)
    {
        _witchDeathCalls++;
    }

    public static void SyntheticOrchisRevealPrefix(NCreature __instance)
    {
        _orchisRevealPrefixCalls++;
    }
}
