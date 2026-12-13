using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Pooling;
using MegaCrit.Sts2.Core.Nodes.Screens;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

internal static class ProviderCardDeactivationCleanupTests
{
    private sealed class CardMockNodeSet
    {
        public required NCard Card { get; init; }
        public required Control Body { get; init; }
        public required TextureRect Portrait { get; init; }
        public required TextureRect Frame { get; init; }
        public required TextureRect Banner { get; init; }
        public required TextureRect EnergyIcon { get; init; }
        public required TextureRect PortraitBorder { get; init; }
        public required NinePatchRect TypePlaque { get; init; }
        public required NCardHighlight Highlight { get; init; }
        public List<Node> Children { get; } = [];
    }

    private sealed class SimNodeState
    {
        public ulong InstanceId { get; init; }
        public string NativeClass { get; init; } = "Control";
        public Node? Parent { get; set; }
        public bool QueuedForDeletion { get; set; }
        public bool Visible { get; set; } = true;
        public Material? Material { get; set; }
        public Color Modulate { get; set; } = Colors.White;
        public Color SelfModulate { get; set; } = Colors.White;
        public Texture2D? Texture { get; set; }
        public int ZIndex { get; set; }
        public bool InsideTree { get; set; }
        public bool NodeReady { get; set; } = true;
    }

    private static readonly Dictionary<object, SimNodeState> NodeStates = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<NCard, CardMockNodeSet> CardNodeSets = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<NCard> FreedIdlePoolCards = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<Node> FreedChildNodes = new(ReferenceEqualityComparer.Instance);
    private static readonly List<string> RefreshLog = [];
    private static readonly HashSet<NCard> ActiveBVisualApplied = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<NCard> EditorApplied = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<NCard> SignatureApplied = new(ReferenceEqualityComparer.Instance);
    private static readonly List<NCard> ReachableCards = [];
    private static readonly List<NCard> MockPoolFreeList = [];
    private static readonly HashSet<NCard> MockPoolUsedSet = new(ReferenceEqualityComparer.Instance);

    private static NInspectCardScreen? _currentInspectScreen;
    private static ulong _nextId = 100;
    private static int _descendantWalkCount;
    private static bool _simulateProviderAActive;
    private static bool _simulateProviderBActive = true;
    private static bool _simulateEditorActive;
    private static bool _simulateSignatureActive;
    private static Type? _simControlTypeA;
    private static Type? _simControlTypeB;
    private static Material? _customVioletMaterial;
    private static Material? _customFilletMaterial;
    private static Material? _customProviderBMaterial;
    private static Texture2D? _vanillaPortraitTexture;
    private static Texture2D? _vanillaBigPortraitTexture;
    private static Texture2D? _editorPortraitTexture;
    private static readonly Color SignatureTintColor = new(0.95f, 0.85f, 1.0f, 1.0f);
    private static MethodBase? _ncardUpdateVisualsMethod;
    private static MethodBase? _handHolderUpdateCardMethod;
    private static MethodBase? _creatureReadyMethod;

    internal static void Run()
    {
        RuntimeHelpers.RunClassConstructor(typeof(CardSkinControls).TypeHandle);
        RuntimeHelpers.RunClassConstructor(typeof(NodePool).TypeHandle);

        _ncardUpdateVisualsMethod = AccessTools.Method(typeof(NCard), nameof(NCard.UpdateVisuals));
        _handHolderUpdateCardMethod = AccessTools.Method(typeof(NHandCardHolder), "UpdateCard");
        _creatureReadyMethod = AccessTools.Method(typeof(NCreature), "_Ready");

        var (asmA, typeA, callbackA, holderCallbackA, _) = BuildDynamicProvider("SimProviderA");
        var (asmB, typeB, callbackB, _, _) = BuildDynamicProvider("SimProviderB");
        var (asmNonCard, _, _, _, callbackNonCard) = BuildDynamicProvider("SimNonCardProvider");
        _simControlTypeA = typeA;
        _simControlTypeB = typeB;

        var harmony = new Harmony("SkinChanger.Tests.ProviderCardDeactivationCleanup");
        try
        {
            InstallGodotHarnessMocks(harmony);
            ConfigureCardSkinTestSeams();

            _customVioletMaterial = Bare<ShaderMaterial>();
            _customFilletMaterial = Bare<ShaderMaterial>();
            _customProviderBMaterial = Bare<ShaderMaterial>();
            _vanillaPortraitTexture = Bare<ImageTexture>();
            _vanillaBigPortraitTexture = Bare<ImageTexture>();
            _editorPortraitTexture = Bare<ImageTexture>();

            VerifyZeroHotPathCaptureAndCallbackDetection(asmA, callbackA, holderCallbackA, asmNonCard, callbackNonCard);
            VerifyReadyBeforeInternalReloadBaselineCapture(asmA, callbackA);
            VerifyEndToEndCleanupAndMultiProviderRefresh(asmA, callbackA, asmB, callbackB, asmNonCard, callbackNonCard);
            VerifyOffTreeInUseCardReuseAndReentry(asmA, callbackA, asmB);
            VerifyEpochShortCircuitAvoidsRepeatedTraversal(asmA, callbackA, asmB, callbackB);
            VerifyInspectBoundsGuard(asmA, callbackA);
            VerifyIdlePoolDiscardBenchmark();
        }
        finally
        {
            CardSkinControls.ResetProviderCardCleanupStateForTests();
            SignatureCardPresentation.NodeReadyCheckForTests = null;
            MockPoolFreeList.Clear();
            MockPoolUsedSet.Clear();
            NodeStates.Clear();
            CardNodeSets.Clear();
            FreedIdlePoolCards.Clear();
            FreedChildNodes.Clear();
            RefreshLog.Clear();
            ActiveBVisualApplied.Clear();
            EditorApplied.Clear();
            SignatureApplied.Clear();
            ReachableCards.Clear();
            _currentInspectScreen = null;
            _descendantWalkCount = 0;
            _simulateProviderAActive = false;
            _simulateProviderBActive = true;
            _simulateEditorActive = false;
            _simulateSignatureActive = false;
            harmony.UnpatchAll(harmony.Id);
        }

        Console.WriteLine("Provider card deactivation cleanup passed: _Ready-before-Reload baseline capture, idle pool discard, real inspect/in-tree refresh chain, epoch short-circuit, off-tree sanitize.");
    }

    private static (Assembly Assembly, Type ControlType, MethodInfo CardCallback, MethodInfo HolderCallback, MethodInfo NonCardCallback) BuildDynamicProvider(string assemblyName)
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule(assemblyName);
        var controlTb = mb.DefineType(
            $"{assemblyName}.OverlayControl",
            TypeAttributes.Public | TypeAttributes.Class,
            typeof(Control));
        var controlType = controlTb.CreateType()!;

        var patchTb = mb.DefineType($"{assemblyName}.PatchCallback", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var cbCard = patchTb.DefineMethod(
            "PostfixCard",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            [typeof(NCard)]);
        cbCard.GetILGenerator().Emit(OpCodes.Ret);
        var cbHolder = patchTb.DefineMethod(
            "PostfixHolder",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            [typeof(NHandCardHolder)]);
        cbHolder.GetILGenerator().Emit(OpCodes.Ret);
        var cbNonCard = patchTb.DefineMethod(
            "PostfixCreature",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            [typeof(NCreature)]);
        cbNonCard.GetILGenerator().Emit(OpCodes.Ret);
        var patchType = patchTb.CreateType()!;
        return (
            patchType.Assembly,
            controlType,
            patchType.GetMethod("PostfixCard", BindingFlags.Public | BindingFlags.Static)!,
            patchType.GetMethod("PostfixHolder", BindingFlags.Public | BindingFlags.Static)!,
            patchType.GetMethod("PostfixCreature", BindingFlags.Public | BindingFlags.Static)!);
    }

    private static void VerifyZeroHotPathCaptureAndCallbackDetection(
        Assembly asmA,
        MethodInfo callbackA,
        MethodInfo holderCallbackA,
        Assembly asmNonCard,
        MethodInfo callbackNonCard)
    {
        var readyPatch = typeof(CardSkinControls).Assembly.GetType("STS2SkinChanger.Ui.CardReadyBaselineCapturePatch")
                         ?? throw new InvalidOperationException("找不到 CardReadyBaselineCapturePatch。");
        var attr = readyPatch.GetCustomAttribute<HarmonyPatch>()!;
        Require(attr.info.declaringType == typeof(NCard) && attr.info.methodName == nameof(NCard._Ready),
            "干净基线捕获必须挂在 NCard._Ready 上，不得挂在 UpdateVisuals 热路径。");
        var readyPrefix = AccessTools.Method(readyPatch, "Prefix")
                          ?? throw new InvalidOperationException("找不到 CardReadyBaselineCapturePatch.Prefix。");
        Require(readyPrefix.GetCustomAttribute<HarmonyPriority>()?.info.priority == Priority.First,
            "CardReadyBaselineCapturePatch.Prefix 必须使用 Priority.First。");
        Require(AccessTools.Method(readyPatch, "Postfix") == null,
            "CardReadyBaselineCapturePatch 不得再使用 Postfix（NCard._Ready 内部会先调用 Reload）。");

        var finalPatch = typeof(CardSkinControls).Assembly.GetType("STS2SkinChanger.Ui.CardLayoutFinalPatch")!;
        var calledInFinal = PatchProcessor.GetOriginalInstructions(AccessTools.Method(finalPatch, "Postfix")!)
            .Select(i => i.operand)
            .OfType<MethodInfo>()
            .Select(m => m.Name)
            .ToArray();
        Require(!calledInFinal.Contains(nameof(CardSkinControls.CaptureInitialCardBaseline)),
            "NCard.UpdateVisuals 热路径不得调用 CaptureInitialCardBaseline。");

        Require(ManagedSkinModLoader.HasCardVisualBehaviorPatchesForTests(
                asmA,
                [(_ncardUpdateVisualsMethod!, callbackA)]),
            "直接修改 NCard 的提供者回调必须触发卡牌清理判定。");
        Require(ManagedSkinModLoader.HasCardVisualBehaviorPatchesForTests(
                asmA,
                [(_handHolderUpdateCardMethod!, holderCallbackA)]),
            "通过 NHandCardHolder 修改卡牌的提供者回调也必须触发卡牌清理判定。");
        Require(!ManagedSkinModLoader.HasCardVisualBehaviorPatchesForTests(
                asmNonCard,
                [(_creatureReadyMethod!, callbackNonCard)]),
            "从未注册卡牌相关回调的非卡牌提供者不得触发卡牌清理或丢池。");

        // Verify sts2.dll NodePool reflection targets without triggering NodePool<T>..cctor native Variant strings.
        var poolsField = typeof(NodePool).GetField("_pools", BindingFlags.Static | BindingFlags.NonPublic);
        var freeField = typeof(NodePool<NCard>).GetField("_freeObjects", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var usedField = typeof(NodePool<NCard>).GetField("_usedObjects", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Require(poolsField != null && freeField != null && usedField != null,
            "sts2.dll NodePool._pools / NodePool<NCard>._freeObjects / _usedObjects 反射目标字段必须存在。");
    }

    private static void VerifyReadyBeforeInternalReloadBaselineCapture(Assembly asmA, MethodInfo callbackA)
    {
        ResetSimulationData();
        _simulateProviderAActive = true;

        // Fresh card before first NCard._Ready(): Body / CardHighlight backing fields are null, NodeReady = false.
        var freshCard = CreateMockCard(
            new StrikeIronclad(),
            insideTree: true,
            visible: true,
            captureReady: false,
            assignBackingFields: false,
            nodeReady: false);

        // Execute real CardReadyBaselineCapturePatch.Prefix -> simulated NCard._Ready -> internal NCard.Reload -> SimProviderA Postfix.
        freshCard._Ready();

        var set = CardNodeSets[freshCard];
        Require(set.Children.Any(c => c.GetType().Assembly == asmA) &&
                GetState(set.Banner).SelfModulate == Colors.Transparent &&
                GetState(set.EnergyIcon).Material == _customVioletMaterial &&
                GetState(set.PortraitBorder).Material == _customFilletMaterial,
            "断言前提：首次 _Ready 内部调用 Reload 后，提供者 A 后置污染了卡片宿主与子节点。");

        ReachableCards.Clear();
        ReachableCards.Add(freshCard);

        // Deactivate A: must restore clean vanilla captured BEFORE _Ready's internal Reload, NOT the polluted Reload values.
        _simulateProviderAActive = false;
        var triggered = ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmA, [(_ncardUpdateVisualsMethod!, callbackA)]);
        Require(triggered, "首次 _Ready 就注入的提供者 A 停用时必须触发清理。");
        CardSkinControls.FlushPendingDeactivationCardRefreshes();

        Require(!set.Children.Any(c => c.GetType().Assembly == asmA) &&
                GetState(set.Banner).SelfModulate == Colors.White &&
                GetState(set.EnergyIcon).Material == null &&
                GetState(set.PortraitBorder).Material == null,
            "停用提供者后，必须按 _Ready Prefix 捕获的干净基线还原，而非被 _Ready 内部 Reload 污染后的值。");
    }

    private static void VerifyEndToEndCleanupAndMultiProviderRefresh(
        Assembly asmA,
        MethodInfo callbackA,
        Assembly asmB,
        MethodInfo callbackB,
        Assembly asmNonCard,
        MethodInfo callbackNonCard)
    {
        ResetSimulationData();
        _simulateProviderBActive = true;
        _simulateEditorActive = true;
        _simulateSignatureActive = true;

        // 1) Setup NodePool<NCard> mock lists with 2 idle cards + 1 active used card.
        var idleCard1 = CreateMockCard(new StrikeIronclad(), insideTree: false, visible: false);
        var idleCard2 = CreateMockCard(new DefendIronclad(), insideTree: false, visible: false);
        var usedOffTreeCard = CreateMockCard(new StrikeIronclad(), insideTree: false, visible: false);
        MockPoolFreeList.AddRange([idleCard1, idleCard2]);
        MockPoolUsedSet.Add(usedOffTreeCard);

        // 2) Setup in-tree card with BOTH SimProviderA and SimProviderB overlays + host mutations.
        var inTreeCard = CreateMockCard(new StrikeIronclad(), insideTree: true, visible: true);
        AttachProviderOverlay(inTreeCard, _simControlTypeA!, "SimASkin");
        AttachProviderOverlay(inTreeCard, _simControlTypeB!, "SimBSkin");
        MutateHostByProviderA(inTreeCard);

        // 3) Setup closed inspect screen singleton card + verify clean sanitize without calling UpdateCardDisplay while closed.
        var closedInspect = CreateMockInspectScreen(visible: false, insideTree: true, [new Anger()], index: 0);
        _currentInspectScreen = closedInspect;
        var inspectCard = AccessTools.FieldRefAccess<NInspectCardScreen, NCard>("_card")(closedInspect);
        AttachProviderOverlay(inspectCard, _simControlTypeA!, "SimAInspectSkin");
        MutateHostByProviderA(inspectCard);

        ReachableCards.Clear();
        ReachableCards.Add(inTreeCard);

        // First test: non-card provider deactivation does NOT touch pool or cards.
        var triggeredNonCard = ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(
            asmNonCard,
            [(_creatureReadyMethod!, callbackNonCard)]);
        Require(!triggeredNonCard &&
                MockPoolFreeList.Count == 2 &&
                FreedIdlePoolCards.Count == 0 &&
                CardNodeSets[inTreeCard].Children.Any(c => c.GetType().Assembly == asmA),
            "停用从未碰过卡牌的提供者时，既不得丢弃 NodePool<NCard> 空闲池，也不得触发卡牌清理。");

        // Second test: deactivate SimProviderA, then flush refreshes.
        var triggeredA = ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(
            asmA,
            [(_ncardUpdateVisualsMethod!, callbackA)]);
        Require(triggeredA, "停用碰过卡牌的提供者 A 必须执行卡牌清理。");

        // Before flush: idle pool discarded cleanly, _usedObjects untouched, A nodes removed, B nodes kept, host restored to vanilla.
        Require(MockPoolFreeList.Count == 0 &&
                FreedIdlePoolCards.SetEquals([idleCard1, idleCard2]),
            "NodePool<NCard> 空闲池节点必须全部丢弃。");
        Require(MockPoolUsedSet.Count == 1 &&
                MockPoolUsedSet.Contains(usedOffTreeCard) &&
                !FreedIdlePoolCards.Contains(usedOffTreeCard),
            "NodePool<NCard>._usedObjects 中的在用节点不得被清理阶段直接销毁。");

        Require(!CardNodeSets[inTreeCard].Children.Any(c => c.GetType().Assembly == asmA) &&
                CardNodeSets[inTreeCard].Children.Any(c => c.GetType().Assembly == asmB),
            "树上卡必须摘除停用方 A 的子节点并保留仍在用方 B 的子节点。");
        Require(GetState(CardNodeSets[inTreeCard].Banner).SelfModulate == Colors.White &&
                GetState(CardNodeSets[inTreeCard].EnergyIcon).Material == null &&
                GetState(CardNodeSets[inTreeCard].PortraitBorder).Material == null,
            "树上卡的宿主 SelfModulate 与 Material 必须按 _Ready 干净基线复原。");

        Require(!CardNodeSets[inspectCard].Children.Any(c => c.GetType().Assembly == asmA) &&
                GetState(CardNodeSets[inspectCard].Banner).SelfModulate == Colors.White &&
                GetState(CardNodeSets[inspectCard].EnergyIcon).Material == null &&
                GetState(CardNodeSets[inspectCard].PortraitBorder).Material == null,
            "关闭态检视屏单例 _card 同样必须摘除子节点并恢复基线。");
        Require(RefreshLog.Count == 0,
            "在 FlushPendingDeactivationCardRefreshes 前及关闭态检视屏上不得提前触发重绘。");

        // Now simulate SkinService batch end flush: visible in-tree card runs REAL RefreshCardSkin -> CardLayoutFinalPatch.Postfix; closed inspect stays unrefreshed until open.
        CardSkinControls.FlushPendingDeactivationCardRefreshes();
        var inTreeSet = CardNodeSets[inTreeCard];
        Require(RefreshLog.Contains("Reload:" + inTreeCard.Model!.GetType().Name) &&
                RefreshLog.Contains("UpdateVisuals:" + inTreeCard.Model!.GetType().Name) &&
                ActiveBVisualApplied.Contains(inTreeCard) &&
                EditorApplied.Contains(inTreeCard) &&
                SignatureApplied.Contains(inTreeCard) &&
                GetState(inTreeSet.EnergyIcon).Material == _customProviderBMaterial &&
                GetState(inTreeSet.Portrait).Texture == _editorPortraitTexture &&
                GetState(inTreeSet.Banner).Modulate == SignatureTintColor &&
                GetState(inTreeSet.Banner).SelfModulate == Colors.White &&
                GetState(inTreeSet.PortraitBorder).Material == null,
            "主线程经真实 RefreshCardSkin -> CardLayoutFinalPatch.Postfix 刷新后，仍在用的提供者 B、编辑器与异画最终图层状态必须全部保留并生效。");
        Require(!RefreshLog.Contains("InspectUpdateCardDisplay"),
            "关闭态检视屏（Visible=false）不应调用 UpdateCardDisplay。");

        // Now test open inspect screen sanitization & REAL CardInspectSkinDisplayPatch.Postfix refresh.
        RefreshLog.Clear();
        ActiveBVisualApplied.Clear();
        EditorApplied.Clear();
        SignatureApplied.Clear();
        GetState(closedInspect).Visible = true;
        GetState(inspectCard).Visible = true;
        AttachProviderOverlay(inspectCard, _simControlTypeA!, "SimAOpenInspectSkin");
        AttachProviderOverlay(inspectCard, _simControlTypeB!, "SimBOpenInspectSkin");
        MutateHostByProviderA(inspectCard);

        ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmA, [(_ncardUpdateVisualsMethod!, callbackA)]);
        CardSkinControls.FlushPendingDeactivationCardRefreshes();
        var inspectSet = CardNodeSets[inspectCard];
        Require(!inspectSet.Children.Any(c => c.GetType().Assembly == asmA) &&
                inspectSet.Children.Any(c => c.GetType().Assembly == asmB) &&
                RefreshLog.Contains("InspectUpdateCardDisplay") &&
                ActiveBVisualApplied.Contains(inspectCard) &&
                EditorApplied.Contains(inspectCard) &&
                SignatureApplied.Contains(inspectCard) &&
                GetState(inspectSet.EnergyIcon).Material == _customProviderBMaterial &&
                GetState(inspectSet.Portrait).Texture == _editorPortraitTexture &&
                GetState(inspectSet.Banner).Modulate == SignatureTintColor &&
                GetState(inspectSet.Banner).SelfModulate == Colors.White &&
                GetState(inspectSet.PortraitBorder).Material == null,
            "打开中且边界合法的检视屏在停用清理并经真实 CardInspectSkinDisplayPatch.Postfix 刷新后，必须覆盖 vanilla BigPortrait 恢复编辑器与异画并保留 B。");
    }

    private static void VerifyOffTreeInUseCardReuseAndReentry(
        Assembly asmA,
        MethodInfo callbackA,
        Assembly asmB)
    {
        ResetSimulationData();
        _simulateProviderBActive = true;

        var offTreeReentryCard = CreateMockCard(new StrikeIronclad(), insideTree: false, visible: false);
        var offTreeReusedCard = CreateMockCard(new Bash(), insideTree: false, visible: false);
        AttachProviderOverlay(offTreeReentryCard, _simControlTypeA!, "SimAOffTreeReentry");
        AttachProviderOverlay(offTreeReentryCard, _simControlTypeB!, "SimBOffTreeReentry");
        MutateHostByProviderA(offTreeReentryCard);

        AttachProviderOverlay(offTreeReusedCard, _simControlTypeA!, "SimAOffTreeReuse");
        MutateHostByProviderA(offTreeReusedCard);

        ReachableCards.Clear(); // neither off-tree card is reachable from SceneTree.Root
        MockPoolUsedSet.UnionWith([offTreeReentryCard, offTreeReusedCard]);

        ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmA, [(_ncardUpdateVisualsMethod!, callbackA)]);
        CardSkinControls.FlushPendingDeactivationCardRefreshes();

        // Still dirty off-tree before next tree-entry / pool-return (since they were off-tree in use).
        Require(CardNodeSets[offTreeReentryCard].Children.Any(c => c.GetType().Assembly == asmA),
            "断言前提：离树在用卡在重新入树或复用前尚未被树遍历触及。");

        // 1) Simulate tree re-entry (NCard._EnterTree -> ReapplyCardAfterTreeEntry).
        GetState(offTreeReentryCard).InsideTree = true;
        GetState(offTreeReentryCard).Visible = true;
        CardSkinControls.ReapplyCardAfterTreeEntry(offTreeReentryCard);

        Require(!CardNodeSets[offTreeReentryCard].Children.Any(c => c.GetType().Assembly == asmA) &&
                CardNodeSets[offTreeReentryCard].Children.Any(c => c.GetType().Assembly == asmB) &&
                GetState(CardNodeSets[offTreeReentryCard].Banner).SelfModulate == Colors.White &&
                ActiveBVisualApplied.Contains(offTreeReentryCard),
            "离树在用卡重新入树时必须清除已停用 A 的子节点、恢复基线并重新触发仍在用 B 的刷新。");

        // 2) Simulate return to pool / model rebind (ReleasePresentationForReuse).
        CardSkinControls.ReleasePresentationForReuse(offTreeReusedCard);
        Require(!CardNodeSets[offTreeReusedCard].Children.Any(c => c.GetType().Assembly == asmA) &&
                GetState(CardNodeSets[offTreeReusedCard].Banner).SelfModulate == Colors.White &&
                GetState(CardNodeSets[offTreeReusedCard].EnergyIcon).Material == null &&
                GetState(CardNodeSets[offTreeReusedCard].PortraitBorder).Material == null,
            "离树卡回池或换绑模型时（ReleasePresentationForReuse）必须清除待清理程序集子节点并恢复基线。");
    }

    private static void VerifyEpochShortCircuitAvoidsRepeatedTraversal(
        Assembly asmA,
        MethodInfo callbackA,
        Assembly asmB,
        MethodInfo callbackB)
    {
        ResetSimulationData();
        _simulateProviderBActive = false;

        var cardWithBaseline = CreateMockCard(new StrikeIronclad(), insideTree: false, visible: false, captureReady: true);
        AttachProviderOverlay(cardWithBaseline, _simControlTypeA!, "SimAWithBaseline");
        AttachProviderOverlay(cardWithBaseline, _simControlTypeB!, "SimBWithBaseline");
        MutateHostByProviderA(cardWithBaseline);

        var cardWithoutBaseline = CreateMockCard(new Bash(), insideTree: false, visible: false, captureReady: false);
        AttachProviderOverlay(cardWithoutBaseline, _simControlTypeA!, "SimANoBaseline");

        ReachableCards.Clear();
        ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmA, [(_ncardUpdateVisualsMethod!, callbackA)]);
        CardSkinControls.FlushPendingDeactivationCardRefreshes();

        _descendantWalkCount = 0;

        // First re-entry on cardWithBaseline in epoch 1 -> cleans A and walks once.
        GetState(cardWithBaseline).InsideTree = true;
        GetState(cardWithBaseline).Visible = true;
        CardSkinControls.ReapplyCardAfterTreeEntry(cardWithBaseline);
        Require(_descendantWalkCount == 1 && !CardNodeSets[cardWithBaseline].Children.Any(c => c.GetType().Assembly == asmA),
            $"Epoch 1 首次入树应遍历 1 次：actual={_descendantWalkCount}");

        // Subsequent re-entry and pool-reuse calls in same epoch -> 0 descendant walks.
        CardSkinControls.ReapplyCardAfterTreeEntry(cardWithBaseline);
        CardSkinControls.ReleasePresentationForReuse(cardWithBaseline);
        CardSkinControls.ReleasePresentationForReuse(cardWithBaseline);
        Require(_descendantWalkCount == 1,
            $"同一 epoch 下已净卡重复入树与回池复用的子树遍历次数必须为 0：actual={_descendantWalkCount}");

        // Baseline-less off-tree card -> 1st ReleasePresentationForReuse walks once, 2nd & Reapply do 0 walks.
        CardSkinControls.ReleasePresentationForReuse(cardWithoutBaseline);
        Require(_descendantWalkCount == 2 && !CardNodeSets[cardWithoutBaseline].Children.Any(c => c.GetType().Assembly == asmA),
            $"无基线卡首次复用应遍历 1 次：actual={_descendantWalkCount}");
        CardSkinControls.ReleasePresentationForReuse(cardWithoutBaseline);
        GetState(cardWithoutBaseline).InsideTree = true;
        CardSkinControls.ReapplyCardAfterTreeEntry(cardWithoutBaseline);
        Require(_descendantWalkCount == 2,
            $"同一 epoch 下无基线卡回退 epoch 表生效后也不得重复遍历：actual={_descendantWalkCount}");

        // Newly created card in epoch 1 (captured baseline in _Ready) -> 0 walks on reuse & tree entry.
        var freshInEpochOne = CreateMockCard(
            new DefendIronclad(),
            insideTree: false,
            visible: false,
            captureReady: false,
            assignBackingFields: false,
            nodeReady: false);
        freshInEpochOne._Ready();
        CardSkinControls.ReleasePresentationForReuse(freshInEpochOne);
        GetState(freshInEpochOne).InsideTree = true;
        CardSkinControls.ReapplyCardAfterTreeEntry(freshInEpochOne);
        Require(_descendantWalkCount == 2,
            $"Epoch 1 内新实例化并捕获 _Ready 基线的卡不得触发兜底子树遍历：actual={_descendantWalkCount}");

        // Now bump epoch by deactivating a second card-touching provider B while cardWithBaseline is off-tree again.
        GetState(cardWithBaseline).InsideTree = false;
        ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmB, [(_ncardUpdateVisualsMethod!, callbackB)]);
        CardSkinControls.FlushPendingDeactivationCardRefreshes();

        _descendantWalkCount = 0;
        CardSkinControls.ReleasePresentationForReuse(cardWithBaseline);
        Require(_descendantWalkCount == 1 && !CardNodeSets[cardWithBaseline].Children.Any(c => c.GetType().Assembly == asmB),
            $"停用新提供者 B 递增 epoch 后，离树卡下次复用须重新清理 1 次：actual={_descendantWalkCount}");
        CardSkinControls.ReleasePresentationForReuse(cardWithBaseline);
        Require(_descendantWalkCount == 1,
            $"新 epoch 清理完成后再次复用必须回落为 0 次遍历：actual={_descendantWalkCount}");
    }

    private static void VerifyInspectBoundsGuard(Assembly asmA, MethodInfo callbackA)
    {
        ResetSimulationData();
        // Open inspect screen with empty _cards list or out-of-range _index must NOT crash on UpdateCardDisplay.
        var badInspect = CreateMockInspectScreen(visible: true, insideTree: true, [], index: 0);
        _currentInspectScreen = badInspect;
        var card = AccessTools.FieldRefAccess<NInspectCardScreen, NCard>("_card")(badInspect);
        AttachProviderOverlay(card, _simControlTypeA!, "SimABadInspect");
        MutateHostByProviderA(card);
        ReachableCards.Clear();

        ManagedSkinModLoader.DeactivateProviderCardInjectionForTests(asmA, [(_ncardUpdateVisualsMethod!, callbackA)]);
        CardSkinControls.FlushPendingDeactivationCardRefreshes();

        Require(!CardNodeSets[card].Children.Any(c => c.GetType().Assembly == asmA) &&
                !RefreshLog.Contains("InspectUpdateCardDisplay"),
            "_cards 为空或 _index 越界时仍须清理 _card 残留，并跳过 UpdateCardDisplay 调用避免越界异常。");
    }

    private static void VerifyIdlePoolDiscardBenchmark()
    {
        ResetSimulationData();
        const int poolCount = 25;
        for (var i = 0; i < poolCount; i++)
        {
            MockPoolFreeList.Add(CreateMockCard(new StrikeIronclad(), insideTree: false, visible: false, captureReady: false));
        }

        var sw = Stopwatch.StartNew();
        // Simulate clearing 25 idle pooled nodes and allocating 25 fresh CardMockNodeSets.
        var discarded = CardSkinControls.CleanupDeactivatedProviderCards(typeof(ProviderCardDeactivationCleanupTests).Assembly).DiscardedIdlePoolCount;
        var recreated = new List<NCard>(poolCount);
        for (var i = 0; i < poolCount; i++)
        {
            recreated.Add(CreateMockCard(new StrikeIronclad(), insideTree: true, visible: true, captureReady: true));
        }
        sw.Stop();

        Require(discarded == poolCount && recreated.Count == poolCount,
            $"丢弃 {poolCount} 张空闲卡与模拟重实例化验证异常：discarded={discarded}, recreated={recreated.Count}");
        Console.WriteLine($"[CardCleanupPerf] discarded_idle={discarded}, recreated_mock={recreated.Count}, elapsed_ms={sw.Elapsed.TotalMilliseconds:F3}");
    }

    private static void ConfigureCardSkinTestSeams()
    {
        CardSkinControls.ActiveTreeCardsProviderForTests = () => ReachableCards;
        CardSkinControls.InspectCardScreenProviderForTests = () => _currentInspectScreen;
        CardSkinControls.InspectCardLookupForTests = screen => AccessTools.FieldRefAccess<NInspectCardScreen, NCard>("_card")(screen);
        CardSkinControls.CardDescendantsProviderForTests = EnumerateMockDescendants;
        CardSkinControls.FreeIdlePoolCardActionForTests = card => FreedIdlePoolCards.Add(card);
        CardSkinControls.UpdateInspectDisplayForTests = null;
        CardSkinControls.CardNodeReadyCheckForTests = card => GetState(card).NodeReady;
        CardSkinControls.NodeInsideTreeCheckForTests = node => GetState(node).InsideTree;
        CardSkinControls.CanvasItemVisibleInTreeCheckForTests = item => GetState(item).Visible && GetState(item).InsideTree;
        CardSkinControls.CardNodePathLookupForTests = LookupMockCardNode;
        CardSkinControls.NodeClassNameProviderForTests = node => GetState(node).NativeClass;
        CardSkinControls.IdleCardPoolListProviderForTests = () => MockPoolFreeList;
        SignatureCardPresentation.NodeReadyCheckForTests = card => GetState(card).NodeReady;
    }

    private static void ResetSimulationData()
    {
        CardSkinControls.ResetProviderCardCleanupStateForTests();
        ConfigureCardSkinTestSeams();

        MockPoolFreeList.Clear();
        MockPoolUsedSet.Clear();
        NodeStates.Clear();
        CardNodeSets.Clear();
        FreedIdlePoolCards.Clear();
        FreedChildNodes.Clear();
        RefreshLog.Clear();
        ActiveBVisualApplied.Clear();
        EditorApplied.Clear();
        SignatureApplied.Clear();
        ReachableCards.Clear();
        _currentInspectScreen = null;
        _descendantWalkCount = 0;
        _simulateProviderAActive = false;
        _simulateProviderBActive = false;
        _simulateEditorActive = false;
        _simulateSignatureActive = false;
    }

    private static NCard CreateMockCard(
        CardModel model,
        bool insideTree,
        bool visible,
        bool captureReady = true,
        bool assignBackingFields = true,
        bool nodeReady = true)
    {
        var card = Bare<NCard>();
        var body = Bare<Control>();
        var portrait = Bare<TextureRect>();
        var frame = Bare<TextureRect>();
        var banner = Bare<TextureRect>();
        var energyIcon = Bare<TextureRect>();
        var portraitBorder = Bare<TextureRect>();
        var typePlaque = Bare<NinePatchRect>();
        var highlight = Bare<NCardHighlight>();

        RegisterNode(card, "NCard", insideTree, visible, nodeReady: nodeReady);
        RegisterNode(body, "Control", insideTree, true, parent: card);
        RegisterNode(portrait, "TextureRect", insideTree, true, parent: body);
        RegisterNode(frame, "TextureRect", insideTree, true, parent: body);
        RegisterNode(banner, "TextureRect", insideTree, true, parent: body);
        RegisterNode(energyIcon, "TextureRect", insideTree, true, parent: body);
        RegisterNode(portraitBorder, "TextureRect", insideTree, true, parent: body);
        RegisterNode(typePlaque, "NinePatchRect", insideTree, true, parent: body);
        RegisterNode(highlight, "NCardHighlight", insideTree, true, parent: body);
        GetState(portrait).Texture = _vanillaPortraitTexture;

        AccessTools.FieldRefAccess<NCard, CardModel?>("_model")(card) = model;
        if (assignBackingFields)
        {
            AccessTools.FieldRefAccess<NCard, Control>("<Body>k__BackingField")(card) = body;
            AccessTools.FieldRefAccess<NCard, NCardHighlight>("<CardHighlight>k__BackingField")(card) = highlight;
        }
        AccessTools.FieldRefAccess<NCard, TextureRect>("_frame")(card) = frame;
        AccessTools.FieldRefAccess<NCard, TextureRect>("_banner")(card) = banner;
        AccessTools.FieldRefAccess<NCard, TextureRect>("_energyIcon")(card) = energyIcon;
        AccessTools.FieldRefAccess<NCard, TextureRect>("_portraitBorder")(card) = portraitBorder;
        AccessTools.FieldRefAccess<NCard, NinePatchRect>("_typePlaque")(card) = typePlaque;

        CardNodeSets[card] = new CardMockNodeSet
        {
            Card = card,
            Body = body,
            Portrait = portrait,
            Frame = frame,
            Banner = banner,
            EnergyIcon = energyIcon,
            PortraitBorder = portraitBorder,
            TypePlaque = typePlaque,
            Highlight = highlight
        };

        if (captureReady)
        {
            CardSkinControls.CaptureInitialCardBaseline(card);
        }

        return card;
    }

    private static NInspectCardScreen CreateMockInspectScreen(
        bool visible,
        bool insideTree,
        List<CardModel> cards,
        int index)
    {
        var screen = Bare<NInspectCardScreen>();
        RegisterNode(screen, "NInspectCardScreen", insideTree, visible);
        var model = index >= 0 && index < cards.Count ? cards[index] : new Anger();
        var inspectCard = CreateMockCard(model, insideTree, visible);
        GetState(inspectCard).Parent = screen;
        AccessTools.FieldRefAccess<NInspectCardScreen, NCard>("_card")(screen) = inspectCard;
        AccessTools.FieldRefAccess<NInspectCardScreen, List<CardModel>>("_cards")(screen) = cards;
        AccessTools.FieldRefAccess<NInspectCardScreen, int>("_index")(screen) = index;
        return screen;
    }

    private static void AttachProviderOverlay(NCard card, Type controlType, string suffix)
    {
        var set = CardNodeSets[card];
        var overlay = (Control)RuntimeHelpers.GetUninitializedObject(controlType);
        GC.SuppressFinalize(overlay);
        RegisterNode(overlay, suffix, GetState(card).InsideTree, true, parent: set.Body);
        set.Children.Add(overlay);
    }

    private static void MutateHostByProviderA(NCard card)
    {
        var set = CardNodeSets[card];
        GetState(set.Banner).SelfModulate = Colors.Transparent;
        GetState(set.EnergyIcon).Material = _customVioletMaterial;
        GetState(set.PortraitBorder).Material = _customFilletMaterial;
    }

    private static void RegisterNode(
        object node,
        string nativeClass,
        bool insideTree,
        bool visible,
        Node? parent = null,
        bool nodeReady = true)
    {
        NodeStates[node] = new SimNodeState
        {
            InstanceId = _nextId++,
            NativeClass = nativeClass,
            InsideTree = insideTree,
            Visible = visible,
            Parent = parent,
            NodeReady = nodeReady
        };
    }

    private static SimNodeState GetState(object node)
    {
        if (!NodeStates.TryGetValue(node, out var state))
        {
            state = new SimNodeState { InstanceId = _nextId++ };
            NodeStates[node] = state;
        }

        return state;
    }

    private static IEnumerable<Node> EnumerateMockDescendants(NCard card)
    {
        _descendantWalkCount++;
        if (!CardNodeSets.TryGetValue(card, out var set))
        {
            return Array.Empty<Node>();
        }

        return [set.Body, set.Portrait, set.Frame, set.Banner, set.EnergyIcon, set.PortraitBorder, set.TypePlaque, set.Highlight, .. set.Children];
    }

    private static void InstallGodotHarnessMocks(Harmony harmony)
    {
        void Prefix(MethodInfo? target, string patchName)
        {
            if (target != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(ProviderCardDeactivationCleanupTests), patchName));
            }
        }

        void Postfix(MethodInfo? target, string patchName)
        {
            if (target != null)
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(ProviderCardDeactivationCleanupTests), patchName));
            }
        }

        void PatchProduction(string nestedPatchTypeName, MethodBase? target, string? prefixName = null, string? postfixName = null)
        {
            var type = typeof(CardSkinControls).Assembly.GetType($"STS2SkinChanger.Ui.{nestedPatchTypeName}")
                       ?? throw new InvalidOperationException($"Missing patch type {nestedPatchTypeName}.");
            harmony.Patch(
                target ?? throw new InvalidOperationException($"Missing target for {nestedPatchTypeName}."),
                prefix: prefixName == null ? null : new HarmonyMethod(AccessTools.Method(type, prefixName)!),
                postfix: postfixName == null ? null : new HarmonyMethod(AccessTools.Method(type, postfixName)!));
        }

        Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)), nameof(MockIsInstanceValid));
        Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsQueuedForDeletion)), nameof(MockIsQueuedForDeletion));
        Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)), nameof(MockGetInstanceId));
        Prefix(typeof(Node).GetMethods().Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod), nameof(MockGetParent));
        Prefix(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild)), nameof(MockRemoveChild));
        Prefix(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)), nameof(MockQueueFree));
        Prefix(AccessTools.Method(typeof(Node), nameof(Node.IsNodeReady)), nameof(MockIsNodeReady));
        Prefix(AccessTools.Method(typeof(Node), nameof(Node.IsInsideTree)), nameof(MockIsInsideTree));
        Prefix(AccessTools.Method(typeof(Engine), nameof(Engine.GetMainLoop)), nameof(MockNullMainLoop));
        Prefix(AccessTools.Method(typeof(ExternalCardVisualBridge), "GetScriptedManager"), nameof(MockNullNode));

        Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), "Visible"), nameof(MockGetVisible));
        Prefix(AccessTools.PropertySetter(typeof(CanvasItem), "Visible"), nameof(MockSetVisible));
        Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), "Material"), nameof(MockGetMaterial));
        Prefix(AccessTools.PropertySetter(typeof(CanvasItem), "Material"), nameof(MockSetMaterial));
        Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), "Modulate"), nameof(MockGetModulate));
        Prefix(AccessTools.PropertySetter(typeof(CanvasItem), "Modulate"), nameof(MockSetModulate));
        Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), "SelfModulate"), nameof(MockGetSelfModulate));
        Prefix(AccessTools.PropertySetter(typeof(CanvasItem), "SelfModulate"), nameof(MockSetSelfModulate));
        Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), "ZIndex"), nameof(MockGetZIndex));
        Prefix(AccessTools.PropertySetter(typeof(CanvasItem), "ZIndex"), nameof(MockSetZIndex));
        Prefix(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.IsVisibleInTree)), nameof(MockIsVisibleInTree));

        Prefix(AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.Texture)), nameof(MockGetTexture));
        Prefix(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.Texture)), nameof(MockSetTexture));
        Prefix(AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.ExpandMode)), nameof(MockGetExpandMode));
        Prefix(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.ExpandMode)), nameof(MockSkip));
        Prefix(AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.StretchMode)), nameof(MockGetStretchMode));
        Prefix(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.StretchMode)), nameof(MockSkip));
        Prefix(AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.FlipH)), nameof(MockReturnFalse));
        Prefix(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.FlipH)), nameof(MockSkip));
        Prefix(AccessTools.PropertyGetter(typeof(TextureRect), nameof(TextureRect.FlipV)), nameof(MockReturnFalse));
        Prefix(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.FlipV)), nameof(MockSkip));

        var ncardReady = AccessTools.Method(typeof(NCard), nameof(NCard._Ready));
        var ncardReload = AccessTools.Method(typeof(NCard), "Reload");
        var ncardUpdateVisuals = AccessTools.Method(typeof(NCard), nameof(NCard.UpdateVisuals));
        var inspectUpdateDisplay = AccessTools.Method(typeof(NInspectCardScreen), "UpdateCardDisplay");

        // Wire real SkinChanger card patches in exact production priority order over headless C++ body stubs.
        PatchProduction("CardReadyBaselineCapturePatch", ncardReady, prefixName: "Prefix");
        Prefix(ncardReady, nameof(MockNCardReadyBody));

        PatchProduction("CardLayoutResetPatch", ncardReload, prefixName: "Prefix");
        Prefix(ncardReload, nameof(MockNCardReloadBody));
        PatchProduction("CardLayoutBaselineCapturePatch", ncardReload, postfixName: "Postfix");
        Postfix(ncardReload, nameof(SimProviderReloadPostfix));
        PatchProduction("CardLayoutFinalPatch", ncardReload, postfixName: "Postfix");

        PatchProduction("CardPreviewModeCapturePatch", ncardUpdateVisuals, prefixName: "Prefix");
        Prefix(ncardUpdateVisuals, nameof(MockNCardUpdateVisualsBody));
        PatchProduction("CardLayoutFinalPatch", ncardUpdateVisuals, postfixName: "Postfix");

        Prefix(inspectUpdateDisplay, nameof(MockNInspectUpdateCardDisplayBody));
        PatchProduction("CardInspectSkinDisplayPatch", inspectUpdateDisplay, postfixName: "Postfix");

        Prefix(AccessTools.Method(typeof(CardSkinControls), "Descendants"), nameof(MockDescendants));
        Prefix(AccessTools.Method(typeof(CardSkinControls), nameof(CardSkinControls.ApplySelectedPortraitToNode)), nameof(MockHeadlessPortraitFallback));
        Prefix(AccessTools.Method(typeof(CardSkinControls), nameof(CardSkinControls.UpdateLibrarySourceIndicators)), nameof(MockSkip));
        Prefix(AccessTools.Method(typeof(CardInspectSkinControls), nameof(CardInspectSkinControls.Sync)), nameof(MockSkip));
        Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetCardPresentation)), nameof(MockNullPresentation));
        Prefix(AccessTools.Method(typeof(SkinService), "GetSelectedCardOption"), nameof(MockNullCardOption));
        Postfix(AccessTools.Method(typeof(ExternalCardVisualBridge), nameof(ExternalCardVisualBridge.GetOwnership), [typeof(NCard)]), nameof(PostfixExternalOwnership));
        Postfix(AccessTools.Method(typeof(ExternalCardVisualBridge), nameof(ExternalCardVisualBridge.SynchronizeProvider)), nameof(PostfixExternalSynchronizeProvider));
        Prefix(AccessTools.Method(typeof(SignatureCardPresentation), nameof(SignatureCardPresentation.ShouldYieldPortraitToExternalSignature)), nameof(PrefixSignatureYieldPortrait));
        Postfix(AccessTools.Method(typeof(SignatureCardPresentation), nameof(SignatureCardPresentation.SynchronizeCardNode)), nameof(PostfixSignatureSynchronize));

        Prefix(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info)), nameof(MockSkip));
        Prefix(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)), nameof(MockSkip));
        Prefix(AccessTools.Method(typeof(ModLog), nameof(ModLog.Error)), nameof(MockSkip));
    }

    private static CanvasItem? LookupMockCardNode(NCard card, string path) =>
        CardNodeSets.TryGetValue(card, out var set)
            ? path switch
            {
                "%CardContainer" => set.Body,
                "%Portrait" => set.Portrait,
                "%Frame" => set.Frame,
                "%TitleBanner" => set.Banner,
                "%EnergyIcon" => set.EnergyIcon,
                "%PortraitBorder" => set.PortraitBorder,
                "%TypePlaque" => set.TypePlaque,
                "%Highlight" => set.Highlight,
                _ => null
            }
            : null;

    private static bool MockSkip() => false;
    private static bool MockNullMainLoop(ref Godot.MainLoop? __result) { __result = null; return false; }
    private static bool MockNullNode(ref Node? __result) { __result = null; return false; }
    private static bool MockNullPresentation(ref CardPresentationDefinition? __result) { __result = null; return false; }
    private static bool MockNullCardOption(ref CardSkinOption? __result) { __result = null; return false; }
    private static bool MockDescendants(ref IEnumerable<Node> __result)
    {
        __result = Array.Empty<Node>();
        return false;
    }
    private static bool MockReturnFalse(ref bool __result) { __result = false; return false; }
    private static bool MockGetTexture(TextureRect __instance, ref Texture2D? __result) { __result = GetState(__instance).Texture; return false; }
    private static bool MockSetTexture(TextureRect __instance, Texture2D? value) { GetState(__instance).Texture = value; return false; }
    private static bool MockGetExpandMode(ref TextureRect.ExpandModeEnum __result) { __result = default; return false; }
    private static bool MockGetStretchMode(ref TextureRect.StretchModeEnum __result) { __result = default; return false; }
    private static bool MockIsInstanceValid(GodotObject instance, ref bool __result) { __result = instance != null; return false; }
    private static bool MockIsQueuedForDeletion(GodotObject __instance, ref bool __result) { __result = GetState(__instance).QueuedForDeletion; return false; }
    private static bool MockGetInstanceId(GodotObject __instance, ref ulong __result) { __result = GetState(__instance).InstanceId; return false; }
    private static bool MockGetParent(Node __instance, ref Node? __result) { __result = GetState(__instance).Parent; return false; }
    private static bool MockRemoveChild(Node __instance, Node node)
    {
        if (__instance is Control && CardNodeSets.Values.FirstOrDefault(s => ReferenceEquals(s.Body, __instance) || ReferenceEquals(s.Card, __instance)) is { } set)
        {
            set.Children.Remove(node);
        }
        GetState(node).Parent = null;
        return false;
    }
    private static bool MockQueueFree(Node __instance)
    {
        GetState(__instance).QueuedForDeletion = true;
        FreedChildNodes.Add(__instance);
        return false;
    }
    private static bool MockIsNodeReady(Node __instance, ref bool __result) { __result = GetState(__instance).NodeReady; return false; }
    private static bool MockIsInsideTree(Node __instance, ref bool __result) { __result = GetState(__instance).InsideTree; return false; }
    private static bool MockGetVisible(CanvasItem __instance, ref bool __result) { __result = GetState(__instance).Visible; return false; }
    private static bool MockSetVisible(CanvasItem __instance, bool value) { GetState(__instance).Visible = value; return false; }
    private static bool MockGetMaterial(CanvasItem __instance, ref Material? __result) { __result = GetState(__instance).Material; return false; }
    private static bool MockSetMaterial(CanvasItem __instance, Material? value) { GetState(__instance).Material = value; return false; }
    private static bool MockGetModulate(CanvasItem __instance, ref Color __result) { __result = GetState(__instance).Modulate; return false; }
    private static bool MockSetModulate(CanvasItem __instance, Color value) { GetState(__instance).Modulate = value; return false; }
    private static bool MockGetSelfModulate(CanvasItem __instance, ref Color __result) { __result = GetState(__instance).SelfModulate; return false; }
    private static bool MockSetSelfModulate(CanvasItem __instance, Color value) { GetState(__instance).SelfModulate = value; return false; }
    private static bool MockGetZIndex(CanvasItem __instance, ref int __result) { __result = GetState(__instance).ZIndex; return false; }
    private static bool MockSetZIndex(CanvasItem __instance, int value) { GetState(__instance).ZIndex = value; return false; }
    private static bool MockIsVisibleInTree(CanvasItem __instance, ref bool __result) { __result = GetState(__instance).Visible && GetState(__instance).InsideTree; return false; }

    private static bool MockNCardReadyBody(NCard __instance)
    {
        if (CardNodeSets.TryGetValue(__instance, out var set))
        {
            AccessTools.FieldRefAccess<NCard, Control>("<Body>k__BackingField")(__instance) = set.Body;
            AccessTools.FieldRefAccess<NCard, NCardHighlight>("<CardHighlight>k__BackingField")(__instance) = set.Highlight;
            GetState(__instance).NodeReady = true;
            AccessTools.Method(typeof(NCard), "Reload")?.Invoke(__instance, null);
        }

        return false;
    }

    private static bool MockNCardReloadBody(NCard __instance)
    {
        if (__instance.Model != null)
        {
            RefreshLog.Add("Reload:" + __instance.Model.GetType().Name);
        }

        if (CardNodeSets.TryGetValue(__instance, out var set))
        {
            GetState(set.Portrait).Texture = _vanillaPortraitTexture;
            GetState(set.Frame).Material = null;
            GetState(set.TypePlaque).Material = null;
            GetState(set.Highlight).Material = null;
        }

        return false;
    }

    private static void SimProviderReloadPostfix(NCard __instance)
    {
        if (_simulateProviderAActive)
        {
            if (_simControlTypeA != null &&
                CardNodeSets.TryGetValue(__instance, out var setA) &&
                !setA.Children.Any(c => c.GetType() == _simControlTypeA))
            {
                AttachProviderOverlay(__instance, _simControlTypeA, "SimASkinOnReady");
            }

            MutateHostByProviderA(__instance);
        }

        if (_simulateProviderBActive &&
            CardNodeSets.TryGetValue(__instance, out var setB) &&
            setB.Children.Any(c => c.GetType() == _simControlTypeB))
        {
            GetState(setB.EnergyIcon).Material = _customProviderBMaterial;
            ActiveBVisualApplied.Add(__instance);
        }
    }

    private static bool MockNCardUpdateVisualsBody(NCard __instance)
    {
        if (__instance.Model != null)
        {
            RefreshLog.Add("UpdateVisuals:" + __instance.Model.GetType().Name);
        }

        return false;
    }

    private static bool MockNInspectUpdateCardDisplayBody(NInspectCardScreen __instance)
    {
        RefreshLog.Add("InspectUpdateCardDisplay");
        var card = AccessTools.FieldRefAccess<NInspectCardScreen, NCard>("_card")(__instance);
        CardSkinControls.RefreshCardSkin(card);
        if (CardNodeSets.TryGetValue(card, out var set))
        {
            // Simulate vanilla UpdateCardDisplay overwriting Portrait with BigPortrait after NCard.UpdateVisuals.
            GetState(set.Portrait).Texture = _vanillaBigPortraitTexture;
        }

        return false;
    }

    private static bool MockHeadlessPortraitFallback(NCard card, ExternalCardVisualOwnership externalOwnership)
    {
        if (externalOwnership.Portrait || SignatureCardPresentation.ShouldYieldPortraitToExternalSignature(card))
        {
            // Let REAL ApplySelectedPortraitToNode execute and verify it yields properly.
            return true;
        }

        if (CardNodeSets.TryGetValue(card, out var set))
        {
            GetState(set.Portrait).Texture = _vanillaPortraitTexture;
        }

        return false;
    }

    private static void PostfixExternalOwnership(ref ExternalCardVisualOwnership __result)
    {
        if (_simulateEditorActive)
        {
            __result = __result.Merge(new ExternalCardVisualOwnership(Portrait: true, Frame: false, Text: false));
        }
    }

    private static void PostfixExternalSynchronizeProvider(NCard card)
    {
        if (_simulateEditorActive && CardNodeSets.TryGetValue(card, out var set))
        {
            GetState(set.Portrait).Texture = _editorPortraitTexture;
            EditorApplied.Add(card);
        }
    }

    private static bool PrefixSignatureYieldPortrait(ref bool __result)
    {
        if (_simulateSignatureActive)
        {
            __result = true;
            return false;
        }

        return true;
    }

    private static void PostfixSignatureSynchronize(NCard card)
    {
        if (_simulateSignatureActive && CardNodeSets.TryGetValue(card, out var set))
        {
            GetState(set.Banner).Modulate = SignatureTintColor;
            SignatureApplied.Add(card);
        }
    }

    private static T Bare<T>() where T : GodotObject
    {
        var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
