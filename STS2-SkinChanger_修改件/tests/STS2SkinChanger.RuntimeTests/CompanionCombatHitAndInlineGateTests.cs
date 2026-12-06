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
using STS2SkinChanger.Ui;
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class CompanionCombatHitAndInlineGateTests
{
    private const ulong HostNetId = 1001UL;
    private const ulong TeammateNetId = 2002UL;
    private const string WitchProviderId = "SyntheticWitchHitProvider";
    private const string OrchisProviderId = "SyntheticOrchisHitProvider";

    private static readonly Assembly TestAssembly = typeof(CompanionCombatHitAndInlineGateTests).Assembly;
    private static readonly Type LoaderType = typeof(ManagedSkinModLoader);
    private static readonly Type ServiceType = typeof(SkinService);

    private static int _witchReviveCalls;
    private static int _witchHitCalls;
    private static int _witchShakeCalls;
    private static int _witchOffsetCalls;
    private static int _nativeAnimShakePreservedCalls;
    private static bool _ostyBodyVisible;
    private static int _merchantDetourGateCalls;
    private static int _merchantRawCalls;
    private static GodotObject? _fakeBoundSpriteNode;

    internal static void Run()
    {
        TestCombatVisualOwnershipAndInlineRebuild();
        TestMerchantRebuildPatchedTargetWrappers();
        TestCrossNodeIndependentCompanionGuard();
        Console.WriteLine("Companion combat hit and inline gate tests passed.");
    }

    private static void TestCombatVisualOwnershipAndInlineRebuild()
    {
        var stubHarmony = new Harmony("SkinChanger.Tests.HitInlineStubs." + Guid.NewGuid().ToString("N"));
        var authorHarmony = new Harmony("SkinChanger.Tests.HitInlineAuthor." + Guid.NewGuid().ToString("N"));
        var oldCatalog = SkinService.Catalog;
        var oldConfig = SkinService.Config;
        var providerMap = (Dictionary<Assembly, HashSet<string>>)AccessTools.Field(LoaderType, "ProviderIdsByAssembly")!.GetValue(null)!;
        var hadAssembly = providerMap.TryGetValue(TestAssembly, out var prevProviders);
        var prevProvidersCopy = hadAssembly && prevProviders != null
            ? new HashSet<string>(prevProviders, StringComparer.OrdinalIgnoreCase)
            : null;
        var gateOwners = (ConcurrentDictionary<MethodBase, Assembly>)AccessTools.Field(LoaderType, "CombatVisualOwnershipGateOwners")!.GetValue(null)!;

        var startReviveTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.StartReviveAnim))!;
        var animShakeTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.AnimShake))!;
        var setTriggerTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))!;
        var ostyOffsetTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature.GetOstyOffsetFromPlayer))!;

        var reviveCallback = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SmallInlineRevivePostfix))!;
        var shakeCallback = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SmallInlineShakeBoolPrefix))!;
        var hitCallback = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SmallInlineHitPostfix))!;
        var offsetCallback = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SmallInlineOffsetPostfix))!;

        try
        {
            PatchCombatTestStubs(stubHarmony, startReviveTarget, animShakeTarget, setTriggerTarget, ostyOffsetTarget);

            // Simulate author mod patching ALL 4 targets FIRST (before EnsureCombatVisualOwnershipGates runs).
            authorHarmony.Patch(startReviveTarget, postfix: new HarmonyMethod(reviveCallback));
            authorHarmony.Patch(animShakeTarget, prefix: new HarmonyMethod(shakeCallback));
            authorHarmony.Patch(setTriggerTarget, postfix: new HarmonyMethod(hitCallback));
            authorHarmony.Patch(ostyOffsetTarget, postfix: new HarmonyMethod(offsetCallback));

            var catalog = CreateCatalog();
            var config = new SkinConfig();
            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, catalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, config);
            providerMap[TestAssembly] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { WitchProviderId };

            ResetSync();
            var netServiceField = AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!;
            var inRunField = AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!;
            netServiceField.SetValue(null, CreateNetService(HostNetId, NetGameType.Host));
            inRunField.SetValue(null, true);

            var hostPlayer = CreateNecroPlayer(HostNetId, out var hostCreature, out var hostNode);
            var hostOsty = CreateOstyFor(hostPlayer, out var hostOstyNode);
            var teammatePlayer = CreateNecroPlayer(TeammateNetId, out var teammateCreature, out var teammateNode);
            var teammateOsty = CreateOstyFor(teammatePlayer, out var teammateOstyNode);
            var ownerlessEnemy = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            var ownerlessEnemyNode = CreateCreatureNode(ownerlessEnemy);

            // Hot warmup loop BEFORE EnsureCombatVisualOwnershipGates so CoreCLR compiles the target DMD
            // wrappers while callbacks are tiny and inlineable (mirroring startup Witch PatchAll before gate install).
            config.Selections["necrobinder"] = WitchProviderId;
            config.CompanionSelectionDecoupled = false;
            WarmupAllTargets(hostOstyNode, hostOsty);

            var patchType = LoaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
            var kindType = LoaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
            var prefixKind = Enum.Parse(kindType, "Prefix");
            var postfixKind = Enum.Parse(kindType, "Postfix");

            var patches = Array.CreateInstance(patchType, 4);
            patches.SetValue(Activator.CreateInstance(patchType, startReviveTarget, reviveCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 0);
            patches.SetValue(Activator.CreateInstance(patchType, animShakeTarget, shakeCallback, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 1);
            patches.SetValue(Activator.CreateInstance(patchType, setTriggerTarget, hitCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 2);
            patches.SetValue(Activator.CreateInstance(patchType, ostyOffsetTarget, offsetCallback, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!, 3);

            var ensureGates = AccessTools.Method(LoaderType, "EnsureCombatVisualOwnershipGates")!;
            var installed = (int)ensureGates.Invoke(null, [TestAssembly, patches])!;
            Require(installed == 4, $"EnsureCombatVisualOwnershipGates 必须为 StartReviveAnim / AnimShake / SetAnimationTrigger / GetOstyOffsetFromPlayer 安装 4 个门控，实际={installed}。");
            Require(gateOwners.ContainsKey(reviveCallback) &&
                    gateOwners.ContainsKey(shakeCallback) &&
                    gateOwners.ContainsKey(hitCallback) &&
                    gateOwners.ContainsKey(offsetCallback),
                "4 个战斗视觉门控回调必须全部登记到 CombatVisualOwnershipGateOwners。");

            // Case 1 (reported host SL bug): MP Host body = Witch, local Osty = independent Orchis.
            // Invoking real Harmony target methods 200 times (beyond Tier1 threshold) must NEVER bypass via inlining!
            config.Selections["necrobinder"] = WitchProviderId;
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = OrchisProviderId;
            ResetCounters(ostyVisible: true);
            for (var i = 0; i < 200; i++)
            {
                hostOstyNode.StartReviveAnim();
                hostOstyNode.AnimShake();
                hostOstyNode.SetAnimationTrigger("Hit");
                _ = NCreature.GetOstyOffsetFromPlayer(hostOsty);
            }
            Require(_witchReviveCalls == 0 && _witchShakeCalls == 0 && _witchHitCalls == 0 && _witchOffsetCalls == 0 &&
                    _ostyBodyVisible && _nativeAnimShakePreservedCalls == 200,
                $"联机主机本机魔女+独立奥契丝连续调用真实 Harmony 目标包装时绝不能因 JIT 内联漏过：" +
                $"revive={_witchReviveCalls}, shake={_witchShakeCalls}, hit={_witchHitCalls}, offset={_witchOffsetCalls}, " +
                $"visible={_ostyBodyVisible}, nativeShake={_nativeAnimShakePreservedCalls}/200。");

            // Case 2: MP Host body = Witch, local Osty = independent __base__.
            config.Selections["osty"] = "__base__";
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostOstyNode, hostOsty);
            Require(_witchReviveCalls == 0 && _witchShakeCalls == 0 && _witchHitCalls == 0 && _witchOffsetCalls == 0 &&
                    _ostyBodyVisible && _nativeAnimShakePreservedCalls == 1,
                "联机主机本机魔女+原皮 __base__ 奥斯提也必须拦截全部 4 类魔女回调并保持原版震动与可见性。");

            // Case 3: MP Teammate body = Witch, teammate Osty = independent Orchis.
            SetTeammateManualSelection(TeammateNetId, "necrobinder", "necrobinder", WitchProviderId);
            SetTeammateManualCompanionSelection(TeammateNetId, "osty", OrchisProviderId);
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(teammateOstyNode, teammateOsty);
            Require(_witchReviveCalls == 0 && _witchShakeCalls == 0 && _witchHitCalls == 0 && _witchOffsetCalls == 0 &&
                    _ostyBodyVisible && _nativeAnimShakePreservedCalls == 1,
                "联机队友本体魔女+奥斯提独立奥契丝时必须拦截全部 4 类魔女回调并保持可见与原版震动。");

            // Case 4: Host & Teammate Witch player bodies -> ALL 4 ALLOWED!
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostNode, hostCreature);
            InvokeAllOnce(teammateNode, teammateCreature);
            Require(_witchReviveCalls == 2 && _witchShakeCalls == 2 && _witchHitCalls == 2 && _witchOffsetCalls == 2 &&
                    _nativeAnimShakePreservedCalls == 0,
                $"归属魔女的玩家本体调用 4 类目标时必须全数放行（revive={_witchReviveCalls}, shake={_witchShakeCalls}, hit={_witchHitCalls}, offset={_witchOffsetCalls}）。");

            // Case 5: MP FollowOwner mode -> Host & Teammate Osty ALLOWED!
            config.CompanionSelectionDecoupled = false;
            ClearTeammateManualCompanionSelection(TeammateNetId, "osty");
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostOstyNode, hostOsty);
            InvokeAllOnce(teammateOstyNode, teammateOsty);
            Require(_witchReviveCalls == 2 && _witchShakeCalls == 2 && _witchHitCalls == 2 && _witchOffsetCalls == 2 &&
                    _nativeAnimShakePreservedCalls == 0,
                "联机 FollowOwner 模式下，随从应完整放行魔女复活/震动/受击/偏移回调。");

            // Case 6: Singleplayer (_netService == null).
            netServiceField.SetValue(null, null);
            inRunField.SetValue(null, false);

            // 6a: Singleplayer decoupled Osty = independent Orchis -> BLOCKED on Osty, ALLOWED on Witch body!
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = OrchisProviderId;
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostOstyNode, hostOsty);
            Require(_witchReviveCalls == 0 && _witchShakeCalls == 0 && _witchHitCalls == 0 && _witchOffsetCalls == 0 &&
                    _ostyBodyVisible && _nativeAnimShakePreservedCalls == 1,
                "单机独立奥斯提模式下，魔女 4 类回调在奥斯提上必须全部被拦且保留原版震动与可见性。");
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostNode, hostCreature);
            Require(_witchReviveCalls == 1 && _witchShakeCalls == 1 && _witchHitCalls == 1 && _witchOffsetCalls == 1,
                "单机独立奥斯提模式下，玩家本体仍必须照常放行魔女 4 类回调。");

            // 6b: Singleplayer normal (FollowOwner) -> ZERO IMPACT!
            config.CompanionSelectionDecoupled = false;
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(hostOstyNode, hostOsty);
            InvokeAllOnce(hostNode, hostCreature);
            Require(_witchReviveCalls == 2 && _witchShakeCalls == 2 && _witchHitCalls == 2 && _witchOffsetCalls == 2 &&
                    _nativeAnimShakePreservedCalls == 0,
                "单机正常（未解耦）路径必须零影响放行所有随从与本体回调。");

            // Case 7: Ownerless monster/enemy node -> NEVER blocked!
            ResetCounters(ostyVisible: true);
            InvokeAllOnce(ownerlessEnemyNode, ownerlessEnemy);
            Require(_witchReviveCalls == 1 && _witchShakeCalls == 1 && _witchHitCalls == 1 && _witchOffsetCalls == 1,
                "无归属玩家/宠主的普通敌怪节点绝不能被门控拦截。");
        }
        finally
        {
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(reviveCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(shakeCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(hitCallback);
            ManagedSkinModLoader.ClearCombatVisualOwnershipGateForTests(offsetCallback);

            if (hadAssembly && prevProvidersCopy != null)
            {
                providerMap[TestAssembly] = prevProvidersCopy;
            }
            else
            {
                providerMap.Remove(TestAssembly);
            }

            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldCatalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldConfig);
            ResetSync();
            authorHarmony.UnpatchAll(authorHarmony.Id);
            stubHarmony.UnpatchAll(stubHarmony.Id);
            _fakeBoundSpriteNode = null;
            ResetCounters(ostyVisible: true);
        }
    }

    private static void TestMerchantRebuildPatchedTargetWrappers()
    {
        var harmony = new Harmony("SkinChanger.Tests.MerchantWrapperRebuild." + Guid.NewGuid().ToString("N"));
        var target = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SyntheticMerchantRoomTarget))!;
        var callback = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SyntheticMerchantInlinePostfix))!;
        var gatePrefix = AccessTools.DeclaredMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SyntheticMerchantDetourGate))!;
        var rebuildMethod = AccessTools.Method(LoaderType, "RebuildPatchedTargetWrappers")!;
        var isInstalledMethod = AccessTools.Method(LoaderType, "IsCallbackInstalledOnTarget")!;

        try
        {
            _merchantDetourGateCalls = 0;
            _merchantRawCalls = 0;

            harmony.Patch(target, postfix: new HarmonyMethod(callback));
            Require((bool)isInstalledMethod.Invoke(null, [target, callback])!,
                "IsCallbackInstalledOnTarget 必须能识别目标方法上已挂载的 Postfix 回调。");

            // Warm up target DMD wrapper so CoreCLR can inline SyntheticMerchantInlinePostfix before detour.
            for (var i = 0; i < 2000; i++)
            {
                SyntheticMerchantRoomTarget();
            }

            // Now detour the callback and verify RebuildPatchedTargetWrappers restores 100% gate execution.
            harmony.Patch(callback, prefix: new HarmonyMethod(gatePrefix));
            _merchantDetourGateCalls = 0;
            _merchantRawCalls = 0;

            rebuildMethod.Invoke(null, [harmony, new MethodBase[] { target }, "测试目标"]);
            for (var i = 0; i < 1000; i++)
            {
                SyntheticMerchantRoomTarget();
            }

            Require(_merchantDetourGateCalls == 1000 && _merchantRawCalls == 0,
                $"RebuildPatchedTargetWrappers 重建目标包装后，商店模式外层拦截门控必须 100% 生效：" +
                $"gateCalls={_merchantDetourGateCalls}/1000, rawCalls={_merchantRawCalls}。");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static void TestCrossNodeIndependentCompanionGuard()
    {
        var oldCatalog = SkinService.Catalog;
        var oldConfig = SkinService.Config;
        try
        {
            var catalog = CreateCatalog();
            var config = new SkinConfig();
            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, catalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, config);

            ResetSync();
            AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, CreateNetService(HostNetId, NetGameType.Host));
            AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);

            config.Selections["necrobinder"] = WitchProviderId;
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = OrchisProviderId;

            var hostPlayer = CreateNecroPlayer(HostNetId, out _, out var hostNode);
            var independentOsty = CreateOstyFor(hostPlayer, out var independentOstyNode);
            _ = independentOsty;

            var followPlayer = CreateNecroPlayer(TeammateNetId, out _, out _);
            _ = CreateOstyFor(followPlayer, out var followOstyNode);
            SetTeammateManualSelection(TeammateNetId, "necrobinder", "necrobinder", WitchProviderId);
            ClearTeammateManualCompanionSelection(TeammateNetId, "osty");

            // Give the second test companion hostPlayer ownership only for FollowOwner contrast by toggling mode cleanly:
            var indepSurface = new InMemoryCompanionSurface(["OrchisBody"], bodyVisible: true, visualsVisible: true);
            var foreignOwnerOtherNode = CreateOstyFor(followPlayer, out var untouchedTeammateOstyNode);
            _ = foreignOwnerOtherNode;
            var otherSurface = new InMemoryCompanionSurface(["OtherOstyBody"], bodyVisible: true, visualsVisible: true);

            // Second owner-owned FollowOwner companion tested separately so one player cannot double-config at once.
            var surfaces = new Dictionary<NCreature, InMemoryCompanionSurface>
            {
                [independentOstyNode] = indepSurface,
                [untouchedTeammateOstyNode] = otherSurface
            };

            var guards = CharacterAppearanceRuntime.CaptureIndependentCompanionGuards(
                hostNode,
                [WitchProviderId],
                [hostNode, independentOstyNode, untouchedTeammateOstyNode],
                node => surfaces.TryGetValue(node, out var s) ? s : null);

            Require(guards != null && guards.Count == 1,
                $"CaptureIndependentCompanionGuards 必须只保护同主人的独立随从节点（guarded={guards?.Count ?? 0}）。");

            // Simulate host Witch _Ready replay reaching across to hide independent Osty and inject a foreign child.
            indepSurface.Children.Add("ForeignWitchMotherVisual");
            indepSurface.BodyVisible = false;
            indepSurface.VisualsVisible = false;

            otherSurface.Children.Add("UnrelatedChild");
            otherSurface.BodyVisible = false;

            CharacterAppearanceRuntime.RestoreIndependentCompanionGuards(guards);

            Require(indepSurface.Children.Count == 1 && Equals(indepSurface.Children[0], "OrchisBody"),
                "RestoreIndependentCompanionGuards 必须移除主人 _Ready 重放注入的跨节点异包子节点。");
            Require(indepSurface.RemovedAndFreed.Count == 1 && Equals(indepSurface.RemovedAndFreed[0], "ForeignWitchMotherVisual"),
                "RestoreIndependentCompanionGuards 必须移除并释放新加的异包子节点。");
            Require(indepSurface.BodyVisible && indepSurface.VisualsVisible,
                "RestoreIndependentCompanionGuards 必须恢复独立随从本体与 Visuals 的可见性。");
            Require(otherSurface.Children.Count == 2 && !otherSurface.BodyVisible,
                "未纳入保护的他主节点表面不得被错误改写。");

            // Also verify FollowOwner mode companion belonging to owner is NOT guarded.
            config.CompanionSelectionDecoupled = false;
            var followModeGuards = CharacterAppearanceRuntime.CaptureIndependentCompanionGuards(
                hostNode,
                [WitchProviderId],
                [hostNode, independentOstyNode],
                node => surfaces.TryGetValue(node, out var s) ? s : null);
            Require(followModeGuards == null || followModeGuards.Count == 0,
                "FollowOwner 模式下同主随从不得被独立随从护栏纳入，以免干扰正常随主外观逻辑。");
            _ = followOstyNode;
        }
        finally
        {
            ServiceType.GetProperty("Catalog", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldCatalog);
            ServiceType.GetProperty("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, oldConfig);
            ResetSync();
        }
    }

    private static void WarmupAllTargets(NCreature node, Creature creature)
    {
        for (var i = 0; i < 2000; i++)
        {
            InvokeAllOnce(node, creature);
        }
        ResetCounters(ostyVisible: true);
    }

    private static void InvokeAllOnce(NCreature node, Creature creature)
    {
        node.StartReviveAnim();
        node.AnimShake();
        node.SetAnimationTrigger("Hit");
        _ = NCreature.GetOstyOffsetFromPlayer(creature);
    }

    private static void ResetCounters(bool ostyVisible)
    {
        _witchReviveCalls = 0;
        _witchHitCalls = 0;
        _witchShakeCalls = 0;
        _witchOffsetCalls = 0;
        _nativeAnimShakePreservedCalls = 0;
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
        var proxy = DispatchProxy.Create<INetGameService, HitInlineNetServiceProxy>();
        var wrapper = (HitInlineNetServiceProxy)(object)proxy;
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

    private static void PatchCombatTestStubs(
        Harmony harmony,
        MethodInfo startReviveTarget,
        MethodInfo animShakeTarget,
        MethodInfo setTriggerTarget,
        MethodInfo ostyOffsetTarget)
    {
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Warn" or "Error"))
        {
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SuppressLog)));
        }

        _fakeBoundSpriteNode = FakeGodot<Node2D>();
        harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(MockStringNameCtor)));
        harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.HasSpineAnimation)),
            prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(MockTrue)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(MegaSpineBinding), nameof(MegaSpineBinding.BoundObject)),
            prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(MockBoundObject)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
            prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(MockCanvasHidden)));

        // Skip real Godot engine calls inside the 4 NCreature targets when invoked in headless tests.
        harmony.Patch(startReviveTarget, prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SkipNativeVoid)) { priority = Priority.Last });
        harmony.Patch(animShakeTarget, prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SkipNativeAnimShake)) { priority = Priority.Last });
        harmony.Patch(setTriggerTarget, prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SkipNativeVoid)) { priority = Priority.Last });
        harmony.Patch(ostyOffsetTarget, prefix: new HarmonyMethod(typeof(CompanionCombatHitAndInlineGateTests), nameof(SkipNativeOstyOffset)) { priority = Priority.Last });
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

    private static bool MockTrue(ref bool __result)
    {
        __result = true;
        return false;
    }

    private static bool MockBoundObject(ref GodotObject __result)
    {
        __result = _fakeBoundSpriteNode!;
        return false;
    }

    private static bool MockCanvasHidden(ref bool __result)
    {
        __result = false;
        return false;
    }

    private static bool SkipNativeVoid() => false;

    private static bool SkipNativeAnimShake()
    {
        _nativeAnimShakePreservedCalls++;
        return false;
    }

    private static bool SkipNativeOstyOffset(ref Vector2 __result)
    {
        __result = new Vector2(-120f, 0f);
        return false;
    }

    // Small, deliberately inlineable callbacks matching real pack IL profiles.
    private static void SmallInlineRevivePostfix(NCreature __instance)
    {
        _ = __instance;
        _witchReviveCalls++;
        _ostyBodyVisible = false;
    }

    private static bool SmallInlineShakeBoolPrefix(NCreature __instance)
    {
        _ = __instance;
        _witchShakeCalls++;
        return false;
    }

    private static void SmallInlineHitPostfix(NCreature __instance, string trigger)
    {
        _ = __instance;
        _ = trigger;
        _witchHitCalls++;
        _ostyBodyVisible = false;
    }

    private static void SmallInlineOffsetPostfix(Creature osty, ref Vector2 __result)
    {
        _ = osty;
        _witchOffsetCalls++;
        __result = Vector2.Zero;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SyntheticMerchantRoomTarget()
    {
    }

    private static void SyntheticMerchantInlinePostfix()
    {
        _merchantRawCalls++;
    }

    private static bool SyntheticMerchantDetourGate()
    {
        _merchantDetourGateCalls++;
        return false;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class InMemoryCompanionSurface : CharacterAppearanceRuntime.IIndependentCompanionVisualSurface
    {
        public InMemoryCompanionSurface(IEnumerable<object> initialChildren, bool bodyVisible, bool visualsVisible)
        {
            Children.AddRange(initialChildren);
            BodyVisible = bodyVisible;
            VisualsVisible = visualsVisible;
        }

        public List<object> Children { get; } = new();
        public List<object> RemovedAndFreed { get; } = new();
        public bool BodyVisible { get; set; }
        public bool VisualsVisible { get; set; }

        public IEnumerable<object> GetChildren() => Children.ToArray();

        public void RemoveAndFreeChild(object child)
        {
            if (Children.Remove(child))
            {
                RemovedAndFreed.Add(child);
            }
        }
    }

    private class HitInlineNetServiceProxy : DispatchProxy
    {
        public ulong NetId { get; set; }
        public NetGameType GameType { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null)
            {
                return null;
            }

            if (targetMethod.Name == "get_NetId")
            {
                return NetId;
            }

            if (targetMethod.Name == "get_Type")
            {
                return GameType;
            }

            var returnType = targetMethod.ReturnType;
            return returnType == typeof(void) || !returnType.IsValueType
                ? null
                : Activator.CreateInstance(returnType);
        }
    }
}
