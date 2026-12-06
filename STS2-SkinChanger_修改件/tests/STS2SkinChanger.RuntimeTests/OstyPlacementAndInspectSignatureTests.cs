using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class OstyPlacementAndInspectSignatureTests
{
    private const ulong LocalNetId = 1001UL;
    private const ulong TeammateNetId = 2002UL;
    private static readonly Assembly ModAssembly = typeof(Entry).Assembly;
    private static readonly Type RuntimeType = ModAssembly.GetType("STS2SkinChanger.Ui.CharacterAppearanceRuntime", true)!;
    private static readonly Type CardControlsType = ModAssembly.GetType("STS2SkinChanger.Ui.CardSkinControls", true)!;
    private static readonly Type InspectControlsType = ModAssembly.GetType("STS2SkinChanger.Ui.CardInspectSkinControls", true)!;
    private static readonly Type ServiceType = ModAssembly.GetType("STS2SkinChanger.Core.SkinService", true)!;
    private static readonly Type ConfigType = ModAssembly.GetType("STS2SkinChanger.Core.SkinConfig", true)!;
    private static readonly Type CatalogType = ModAssembly.GetType("STS2SkinChanger.Catalog.SkinCatalog", true)!;
    private static readonly Type PresentationType = ModAssembly.GetType("STS2SkinChanger.Core.SignatureCardPresentation", true)!;
    private static readonly Type ExternalBridgeType = ModAssembly.GetType("STS2SkinChanger.Core.ExternalCardVisualBridge", true)!;

    // Shared mock state for a single test method execution (always cleared in finally).
    private static readonly ConditionalWeakTable<GodotObject, MockNodeState> MockNodes = new();
    private static readonly ConditionalWeakTable<StringName, string> MockStringNames = new();
    private static readonly ConditionalWeakTable<NodePath, string> MockNodePaths = new();
    private static readonly Dictionary<long, string> MockVariantStrings = new();
    private static long _nextVariantStringId = 10000L;

    private static NCombatRoom? _activeCombatRoom;
    private static IReadOnlyList<NCreature> _activeRoomCreatures = Array.Empty<NCreature>();
    private static readonly Dictionary<Creature, NCreature> CreatureNodeMap = new();
    private static readonly Dictionary<NCreature, Vector2> PositionPlayersSlotTargets = new();
    private static readonly List<NCreature> LastPositionPlayersAndPetsInput = [];
    private static readonly List<Creature> GetOstyOffsetCalls = [];
    private static readonly List<(Node Parent, Node Child, int ToIndex)> MoveChildCalls = [];
    private static readonly Dictionary<CardModel, Texture2D> CardPortraits = new();
    private static readonly Dictionary<TextureRect, Texture2D?> RectTextures = new();
    private static readonly Dictionary<string, bool> ReadyCards = new(StringComparer.Ordinal);
    private static int _refreshCardSkinCalls;
    private static int _suppressLogs;

    internal static void Run()
    {
        TestTeammateOstyPlacement();
        TestInspectScreenWithoutSignatureLib();
        TestFollowExternalInspectArrowSwitch();
        TestInspectSignatureSwitchHidingAndRestoration();
        Console.WriteLine("Teammate Osty placement and inspect SignatureLib arrow tests passed.");
    }

    private sealed class MockNodeState
    {
        public bool Visible = true;
        public Vector2 Position;
        public Node? Parent;
        public readonly List<Node> Children = [];
        public readonly Dictionary<string, Variant> Meta = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Node?> NamedChildren = new(StringComparer.Ordinal);
    }

    private static T Bare<T>() where T : class
    {
        var value = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        if (value is GodotObject go)
        {
            MockNodes.GetOrCreateValue(go);
        }

        return value;
    }

    private static MockNodeState State(GodotObject obj) => MockNodes.GetOrCreateValue(obj);

    private static void TestTeammateOstyPlacement()
    {
        ResetMockGlobals();
        var layoutRoomField = AccessTools.Field(RuntimeType, "_playerLayoutRoom")!;
        var layoutScalingField = AccessTools.Field(RuntimeType, "_playerLayoutScaling")!;
        var centerField = AccessTools.Field(RuntimeType, "_fullyCenterPlayers")!;
        var oldLayoutRoom = layoutRoomField.GetValue(null);
        var oldScaling = layoutScalingField.GetValue(null);
        var oldCenter = centerField.GetValue(null);

        var harmony = new Harmony("SkinChanger.Tests.TeammateOstyPlacement." + Guid.NewGuid().ToString("N"));
        try
        {
            PatchLogBoundary(harmony);
            PatchCoreGodotStubs(harmony);
            harmony.Patch(
                AccessTools.Method(typeof(LocalContext), nameof(LocalContext.IsMe), [typeof(Player)]),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockLocalContextIsMe)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(NCombatRoom), nameof(NCombatRoom.CreatureNodes)),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockRoomCreatureNodes)));
            harmony.Patch(
                AccessTools.Method(typeof(NCombatRoom), nameof(NCombatRoom.GetCreatureNode)),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockRoomGetCreatureNode)));
            harmony.Patch(
                AccessTools.Method(typeof(NCombatRoom), nameof(NCombatRoom.PositionPlayersAndPets)),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockPositionPlayersAndPets)));
            harmony.Patch(
                AccessTools.Method(typeof(NCreature), nameof(NCreature.GetOstyOffsetFromPlayer)),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetOstyOffsetFromPlayer)));
            harmony.Patch(
                AccessTools.Method(RuntimeType, "RefreshCreatureAnchors"),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SkipRefreshAnchors)));

            var container = Bare<Control>();
            var room = Bare<NCombatRoom>();
            _activeCombatRoom = room;

            var localPlayer = CreateNecroPlayer(LocalNetId);
            var teammatePlayer = CreateNecroPlayer(TeammateNetId);
            var localOstyEntity = CreateOstyCreature(localPlayer);
            var teammateOstyEntity = CreateOstyCreature(teammatePlayer);

            var localOwnerNode = CreateCreatureNode(localPlayer.Creature, container, new Vector2(100f, 300f));
            var localOstyNode = CreateCreatureNode(localOstyEntity, container, new Vector2(999f, 999f));
            var teammateOwnerNode = CreateCreatureNode(teammatePlayer.Creature, container, new Vector2(380f, 260f));
            var teammateOstyNode = CreateCreatureNode(teammateOstyEntity, container, new Vector2(999f, 999f));

            // Intentionally put teammate Osty AFTER teammate owner in parent children list so
            // EnsureOstyBehindOwner must move it behind teammateOwnerNode.
            State(container).Children.Clear();
            State(container).Children.AddRange([localOwnerNode, localOstyNode, teammateOwnerNode, teammateOstyNode]);

            PositionPlayersSlotTargets[localOwnerNode] = new Vector2(120f, 280f);
            PositionPlayersSlotTargets[teammateOwnerNode] = new Vector2(410f, 240f);
            PositionPlayersSlotTargets[teammateOstyNode] = new Vector2(515f, 210f);

            var roomCreatures = new List<NCreature> { localOwnerNode, localOstyNode, teammateOwnerNode, teammateOstyNode };
            _activeRoomCreatures = roomCreatures;
            AccessTools.Field(typeof(NCombatRoom), "_creatureNodes")!.SetValue(room, roomCreatures);

            layoutRoomField.SetValue(null, new WeakReference<NCombatRoom>(room));
            layoutScalingField.SetValue(null, 0.9f);
            centerField.SetValue(null, false);

            AccessTools.Method(RuntimeType, "RefreshPlayerAndPetLayout")!.Invoke(null, [room]);

            Require(LastPositionPlayersAndPetsInput.Contains(teammateOstyNode),
                $"队友奥斯提必须保留在 PositionPlayersAndPets 的布局列表中以沿用原版紧凑站位（count={LastPositionPlayersAndPetsInput.Count}, logs={_suppressLogs}）。");
            Require(!LastPositionPlayersAndPetsInput.Contains(localOstyNode),
                "本机奥斯提必须继续从 PositionPlayersAndPets 剔除以保持大号召唤偏移。");
            Require(State(localOstyNode).Position == new Vector2(120f, 280f) + new Vector2(210f, -35f),
                $"本机奥斯提必须按 owner + GetOstyOffsetFromPlayer 定位，实际={State(localOstyNode).Position}。");
            Require(State(teammateOstyNode).Position == new Vector2(515f, 210f),
                $"队友奥斯提必须保持原版 PositionPlayersAndPets 给出的紧凑站位 (515, 210)，实际={State(teammateOstyNode).Position}。");
            Require(GetOstyOffsetCalls.Count == 1 && ReferenceEquals(GetOstyOffsetCalls[0], localOstyEntity),
                $"GetOstyOffsetFromPlayer 只能对本机奥斯提调用（实际次数={GetOstyOffsetCalls.Count}）。");
            Require(MoveChildCalls.Any(call => ReferenceEquals(call.Child, teammateOstyNode)),
                "保留原版紧凑站位的同时，必须继续维护队友奥斯提在 Owner 之后的层序。");

            // Also test direct call to RestoreOstyPlacement(room, teammateOstyNode):
            GetOstyOffsetCalls.Clear();
            MoveChildCalls.Clear();
            State(container).Children.Clear();
            State(container).Children.AddRange([localOwnerNode, teammateOwnerNode, teammateOstyNode]);
            State(teammateOstyNode).Position = new Vector2(515f, 210f);

            AccessTools.Method(RuntimeType, "RestoreOstyPlacement")!.Invoke(null, [room, teammateOstyNode]);
            Require(State(teammateOstyNode).Position == new Vector2(515f, 210f),
                $"直接调用 RestoreOstyPlacement 时也不得改写队友奥斯提坐标（实际={State(teammateOstyNode).Position}）。");
            Require(GetOstyOffsetCalls.Count == 0,
                "对队友奥斯提调用 RestoreOstyPlacement 不得触发 GetOstyOffsetFromPlayer。");
            Require(MoveChildCalls.Any(call => ReferenceEquals(call.Child, teammateOstyNode)),
                "对队友奥斯提调用 RestoreOstyPlacement 仍应校验其在 Owner 之后的层序。");
        }
        finally
        {
            layoutRoomField.SetValue(null, oldLayoutRoom);
            layoutScalingField.SetValue(null, oldScaling);
            centerField.SetValue(null, oldCenter);
            harmony.UnpatchAll(harmony.Id);
            ResetMockGlobals();
        }
    }

    private static void TestInspectScreenWithoutSignatureLib()
    {
        ResetMockGlobals();
        var harmony = new Harmony("SkinChanger.Tests.NoSignatureLibInspect." + Guid.NewGuid().ToString("N"));
        try
        {
            PatchLogBoundary(harmony);
            PatchCoreGodotStubs(harmony);
            PatchCardPortraitStubs(harmony);
            SignatureCardPresentation.ResetForTests();

            var cardModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            var vanillaPortrait = Bare<Texture2D>();
            CardPortraits[cardModel] = vanillaPortrait;

            var cardNode = MakeFakeNCard(cardModel, out var portraitRect);
            var screen = Bare<NInspectCardScreen>();
            State(screen).NamedChildren["Card"] = cardNode;
            // %SignatureSwitch is NOT present because SignatureLib is not installed.

            Require(!SignatureCardPresentation.ShouldYieldPortraitToExternalSignature(cardNode),
                "未安装异画库时 ShouldYieldPortraitToExternalSignature 必须为 false。");

            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardNode, cardModel);
            CardSkinControls.ApplySelectedPortraitToNode(cardNode, default);

            Require(ReferenceEquals(RectTextures[portraitRect], vanillaPortrait),
                "未安装异画库时 ApplySelectedPortraitToNode 必须照常设置卡面贴图。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            harmony.UnpatchAll(harmony.Id);
            ResetMockGlobals();
        }
    }

    private static void TestFollowExternalInspectArrowSwitch()
    {
        ResetMockGlobals();
        using var scope = new InspectServiceFixtureScope();
        FakeSigLib.Reset();
        var harmony = new Harmony("SkinChanger.Tests.FollowExternalInspectArrow." + Guid.NewGuid().ToString("N"));
        try
        {
            PatchLogBoundary(harmony);
            PatchCoreGodotStubs(harmony);
            PatchCardPortraitStubs(harmony);
            harmony.Patch(typeof(NCard).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SkipStaticInit)));
            harmony.Patch(
                AccessTools.Method(CardControlsType, nameof(CardSkinControls.RefreshCardSkin)),
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(CountRefreshCardSkin)));

            var cardModel = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            var vanillaPortrait = Bare<Texture2D>();
            var externalSigPortrait = Bare<Texture2D>();
            CardPortraits[cardModel] = vanillaPortrait;

            CardModel[] cards = [cardModel];
            scope.SetCards(cards);
            var catalog = scope.CreateEmptyCatalog(cards);
            catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");

            var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
            var sigB = new FakeSigLib.FakeSignatureInfo { Id = "SigB", Name = () => "Sig B" };
            FakeSigLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, sigA);
            FakeSigLib.FakeSignatureManager.AddSignatureByCardId(cardModel.Id, sigB);
            FakeSigLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = true;
            FakeSigLib.FakeSignatureManager.CurrentSignature[cardModel.Id] = sigA;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSigLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSigLib.FakeSignatureManager),
                    typeof(FakeSigLib.FakeNCardHelper),
                    typeof(FakeSigLib.FakeNCardHolderPatch),
                    typeof(FakeSigLib.FakeSignatureImgNode)
                ]), "Mock SignatureLib 绑定失败。");
            SkinService.RefreshExternalCardSignatures(cards);
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSigLib.ReadyCards.Contains;

            var inspectCard = MakeFakeNCard(cardModel, out var portraitRect);
            FakeSigLib.ReadyCards.Add(inspectCard);
            var inspectScreen = Bare<NInspectCardScreen>();
            var signatureSwitch = Bare<Control>();
            State(signatureSwitch).Visible = true;
            State(inspectScreen).NamedChildren["Card"] = inspectCard;
            State(inspectScreen).NamedChildren["%SignatureSwitch"] = signatureSwitch;

            // Initial display of SigA (create layers & show SigA), plus simulate SignatureLib setting %Portrait.
            SignatureCardPresentation.SynchronizeCardNode(inspectCard);
            Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigA",
                "初始 FollowExternal 应渲染 SigA。");
            RectTextures[portraitRect] = externalSigPortrait;

            // 1) ApplySelectedPortraitToNode must yield %Portrait to SignatureLib in FollowExternal mode.
            Require(SignatureCardPresentation.ShouldYieldPortraitToExternalSignature(inspectCard),
                "FollowExternal 且正在呈现外部异画时 ShouldYieldPortraitToExternalSignature 必须为 true。");
            CardSkinControls.ApplySelectedPortraitToNode(inspectCard, default);
            Require(ReferenceEquals(RectTextures[portraitRect], externalSigPortrait),
                "FollowExternal 模式下 ApplySelectedPortraitToNode 不得用原版小图覆盖异画库设置的 %Portrait。");

            // 2) Simulate clicking arrow to switch SigA -> SigB and notifying SkinChanger.
            FakeSigLib.FakeSignatureManager.CurrentSignature[cardModel.Id] = sigB;
            _refreshCardSkinCalls = 0;
            CardSkinControls.RefreshInspectScreenAfterExternalCatalogChange(inspectScreen, null);

            Require(_refreshCardSkinCalls == 0,
                $"FollowExternal 下外部异画变更刷新检视大图不应整卡 Reload/RefreshCardSkin（实际={_refreshCardSkinCalls}）。");
            Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.RenderedId == "SigB" &&
                    FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible == true,
                "FollowExternal 下切到 SigB 后，SynchronizeCardNode 必须把大卡切到 SigB。");
            Require(State(signatureSwitch).Visible,
                "FollowExternal 切换异画期间 %SignatureSwitch 必须保持可见。");

            // 3) Switching SignatureLib off for this card restores normal portrait fallback.
            FakeSigLib.FakeSignatureManager.SignatureEnable[cardModel.Id] = false;
            SignatureCardPresentation.SynchronizeCardNode(inspectCard);
            Require(!SignatureCardPresentation.ShouldYieldPortraitToExternalSignature(inspectCard),
                "异画库关闭当前卡牌异画后，ShouldYieldPortraitToExternalSignature 必须恢复 false。");
            Require(FakeSigLib.FakeNCardHelper.SignatureImg(inspectCard)?.Visible != true,
                "异画库关闭后外部异画覆盖层应隐藏。");
            CardSkinControls.ApplySelectedPortraitToNode(inspectCard, default);
            Require(ReferenceEquals(RectTextures[portraitRect], vanillaPortrait),
                "异画库关闭后 ApplySelectedPortraitToNode 应正常恢复原版 %Portrait。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            FakeSigLib.Reset();
            harmony.UnpatchAll(harmony.Id);
            ResetMockGlobals();
        }
    }

    private static void TestInspectSignatureSwitchHidingAndRestoration()
    {
        ResetMockGlobals();
        using var scope = new InspectServiceFixtureScope();
        FakeSigLib.Reset();
        var harmony = new Harmony("SkinChanger.Tests.InspectSignatureSwitchHideRestore." + Guid.NewGuid().ToString("N"));
        try
        {
            PatchLogBoundary(harmony);
            PatchCoreGodotStubs(harmony);
            PatchCardPortraitStubs(harmony);
            harmony.Patch(typeof(NCard).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SkipStaticInit)));

            var cardA = MakeCard(new Neutralize(), new SilentCardPool(), "NEUTRALIZE");
            var cardB = MakeCard(new StrikeSilent(), new SilentCardPool(), "STRIKE_SILENT");
            CardModel[] cards = [cardA, cardB];
            scope.SetCards(cards);

            var catalog = scope.CreateEmptyCatalog(cards);
            var normalPack = new CardSkinOption(
                "silent_normal_pack",
                "SilentNormalPack",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Neutralize"] = "res://normal/neutralize.png",
                    ["StrikeSilent"] = "res://normal/strike_silent.png"
                },
                new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase));
            AddConfiguredGroup(catalog, "silent", normalPack);
            catalog.FinalizeCardGroups(scope.EntriesFromCards(cards));
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1,"CardSkinPriorities":{"silent":[{"OptionId":"silent_normal_pack","Enabled":false}]}}""");

            var sigA = new FakeSigLib.FakeSignatureInfo { Id = "SigA", Name = () => "Sig A" };
            FakeSigLib.FakeSignatureManager.AddSignatureByCardId(cardA.Id, sigA);
            FakeSigLib.FakeSignatureManager.SignatureEnable[cardA.Id] = true;
            FakeSigLib.FakeSignatureManager.CurrentSignature[cardA.Id] = sigA;

            Require(SignatureCardPresentation.TryBindAssembly(
                typeof(FakeSigLib.FakeSignatureManager).Assembly,
                [
                    typeof(FakeSigLib.FakeSignatureManager),
                    typeof(FakeSigLib.FakeNCardHelper),
                    typeof(FakeSigLib.FakeNCardHolderPatch),
                    typeof(FakeSigLib.FakeSignatureImgNode)
                ]), "Mock SignatureLib 绑定失败。");
            SkinService.RefreshExternalCardSignatures(cards);

            var screen = Bare<NInspectCardScreen>();
            var signatureSwitch = Bare<Control>();
            State(screen).NamedChildren["%SignatureSwitch"] = signatureSwitch;

            var cardANode = MakeFakeNCard(cardA, out _);
            var cardBNode = MakeFakeNCard(cardB, out _);

            // (a) FollowExternal on cardA: arrow visible, no Meta marker.
            State(signatureSwitch).Visible = true;
            State(screen).NamedChildren["Card"] = cardANode;
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(State(signatureSwitch).Visible && !State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "FollowExternal 时不应隐藏 %SignatureSwitch 或写入隐藏标记。");

            // (b) Hover preview of a non-FollowExternal option hides arrow and marks Meta; clearing preview restores it.
            SkinService.SetInspectNodePreview(cardANode, cardA.Id.ToString(), SkinCatalog.BaseOptionId);
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(!State(signatureSwitch).Visible && State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "悬停预览切换到非 FollowExternal 选项时必须立即隐藏 %SignatureSwitch 并记录 Meta。");

            SkinService.ClearInspectNodePreview(cardANode);
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(State(signatureSwitch).Visible && !State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "退出悬停预览回到 FollowExternal 后必须恢复 %SignatureSwitch 并清理 Meta。");

            // (c) Taking over cardA via normal card pack hides %SignatureSwitch; switching back to inherit restores it.
            Require(SkinService.ApplyCardSelection(cardA, "silent_normal_pack"), "应用单卡普通卡面失败。");
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(!State(signatureSwitch).Visible && State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "单卡被普通卡面或原版接管时必须隐藏 %SignatureSwitch。");

            Require(SkinService.ApplyCardSelection(cardA, SkinService.InheritCardSelectionId), "单卡恢复跟随分类失败。");
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(State(signatureSwitch).Visible && !State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "恢复 FollowExternal 且同一张卡时必须恢复显示 %SignatureSwitch。");

            // (d) Card-switch isolation: hide arrow on cardA, switch to cardB (no signature, SignatureLib hid arrow).
            Require(SkinService.ApplyCardSelection(cardA, SkinCatalog.BaseOptionId), "单卡设原版失败。");
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardANode, cardA);
            Require(!State(signatureSwitch).Visible, "设原版后 %SignatureSwitch 应隐藏。");

            // Simulate user flipping inspect page to cardB (which has no signatures so SignatureLib set Visible = false).
            State(screen).NamedChildren["Card"] = cardBNode;
            State(signatureSwitch).Visible = false;
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardBNode, cardB);
            Require(!State(signatureSwitch).Visible && !State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "切到原本无异画的 cardB 时，不得误把上一张卡的隐藏 Meta 当成要为 cardB 显示箭头，且应清理旧 Meta。");

            // (e) Originally-hidden arrow on cardB stays hidden when taken over and returned to FollowExternal.
            Require(SkinService.ApplyCardSelection(cardB, "silent_normal_pack"), "cardB 应用普通卡面失败。");
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardBNode, cardB);
            Require(!State(signatureSwitch).Visible && !State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "原本就隐藏的 %SignatureSwitch 被接管时不该打上“由切换器隐藏”的标记。");

            Require(SkinService.ApplyCardSelection(cardB, SkinService.InheritCardSelectionId), "cardB 恢复跟随失败。");
            CardInspectSkinControls.SyncSignatureSwitchVisibility(screen, cardBNode, cardB);
            Require(!State(signatureSwitch).Visible,
                "原本隐藏的 %SignatureSwitch 回到 FollowExternal 后仍必须保持隐藏。");

            // (f) Also verify CardInspectSkinControls.Sync(screen) null-selector early-return path still syncs %SignatureSwitch.
            State(screen).NamedChildren["Card"] = cardANode;
            State(signatureSwitch).Visible = true;
            Require(SkinService.ApplyCardSelection(cardA, SkinCatalog.BaseOptionId), "cardA 设原版失败。");
            CardInspectSkinControls.Sync(screen);
            Require(!State(signatureSwitch).Visible && State(signatureSwitch).Meta.ContainsKey("sc_hidden_signature_switch"),
                "CardInspectSkinControls.Sync 在 selector 缺失/未挂载时也必须同步隐藏 %SignatureSwitch。");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            FakeSigLib.Reset();
            harmony.UnpatchAll(harmony.Id);
            ResetMockGlobals();
        }
    }

    private static void ResetMockGlobals()
    {
        _activeCombatRoom = null;
        _activeRoomCreatures = Array.Empty<NCreature>();
        CreatureNodeMap.Clear();
        PositionPlayersSlotTargets.Clear();
        LastPositionPlayersAndPetsInput.Clear();
        GetOstyOffsetCalls.Clear();
        MoveChildCalls.Clear();
        CardPortraits.Clear();
        RectTextures.Clear();
        ReadyCards.Clear();
        MockVariantStrings.Clear();
        _nextVariantStringId = 10000L;
        _refreshCardSkinCalls = 0;
        _suppressLogs = 0;
    }

    private static Player CreateNecroPlayer(ulong netId)
    {
        var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, necro);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        var ownerCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(ownerCreature, player);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField")!.SetValue(player, ownerCreature);
        return player;
    }

    private static Creature CreateOstyCreature(Player petOwner)
    {
        var ostyModel = (Osty)RuntimeHelpers.GetUninitializedObject(typeof(Osty));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(ostyModel, new ModelId("MONSTER", "OSTY"));
        var ostyCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "_petOwner")!.SetValue(ostyCreature, petOwner);
        AccessTools.Field(typeof(Creature), "<Monster>k__BackingField")!.SetValue(ostyCreature, ostyModel);
        return ostyCreature;
    }

    private static NCreature CreateCreatureNode(Creature entity, Node parent, Vector2 position)
    {
        var node = Bare<NCreature>();
        AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField")!.SetValue(node, entity);
        State(node).Parent = parent;
        State(node).Position = position;
        CreatureNodeMap[entity] = node;
        return node;
    }

    private static CardModel MakeCard(CardModel instance, CardPoolModel pool, string entryName)
    {
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(instance, new ModelId("CARD", entryName));
        var prop = AccessTools.Property(instance.GetType(), "CanonicalPortraitPath");
        var portrait = prop?.GetValue(instance) as string ?? $"res://images/packed/card_portraits/{entryName.ToLowerInvariant()}.png";
        AccessTools.Field(typeof(CardModel), "_canonicalPortraitPath")?.SetValue(instance, portrait);
        AccessTools.Field(typeof(CardModel), "_pool")?.SetValue(instance, pool);
        return instance;
    }

    private static NCard MakeFakeNCard(CardModel model, out TextureRect portraitRect)
    {
        var card = Bare<NCard>();
        AccessTools.Field(typeof(NCard), "_model")!.SetValue(card, model);
        portraitRect = Bare<TextureRect>();
        RectTextures[portraitRect] = null;
        State(card).NamedChildren["%Portrait"] = portraitRect;
        return card;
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

    private static void PatchLogBoundary(Harmony harmony)
    {
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in typeof(ModLog).GetMethods(staticFlags).Where(m => m.Name is "Info" or "Warn" or "Error"))
        {
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SuppressLogPrefix)));
        }
    }

    private static void PatchCoreGodotStubs(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(Godot.Engine), nameof(Godot.Engine.GetMainLoop)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockNullMainLoop)));
        if (AccessTools.Method(ExternalBridgeType, "GetScriptedManager") is { } scriptedMethod)
        {
            harmony.Patch(scriptedMethod,
                prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockNullScriptedManager)));
        }

        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockIsInstanceValid)));
        harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.IsNodeReady)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockTrue)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetInstanceId)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsQueuedForDeletion)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockNotQueued)));
        harmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockStringNameCtor)));
        harmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockStringNameImplicit)));
        harmony.Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockStringNameToString)));
        harmony.Patch(AccessTools.Constructor(typeof(NodePath), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockNodePathCtor)));
        harmony.Patch(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockNodePathImplicit)));
        harmony.Patch(AccessTools.Method(typeof(Variant), "op_Implicit", [typeof(string)]),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockVariantFromString)));
        harmony.Patch(AccessTools.Method(typeof(Variant), nameof(Variant.AsString)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockVariantAsString)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.HasMeta)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockHasMeta)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetMeta)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetMeta)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.SetMeta)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockSetMeta)));
        harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.RemoveMeta)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockRemoveMeta)));
        harmony.Patch(
            typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetParent)));
        harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.GetIndex)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetIndex)));
        harmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.MoveChild)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockMoveChild)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Position)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockControlGetPosition)));
        harmony.Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.Position)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockControlSetPosition)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockCanvasGetVisible)));
        harmony.Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockCanvasSetVisible)));

        harmony.Patch(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)])!,
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetNodeOrNullNode)));
        var genericGetNode = typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(m => m.Name == nameof(Node.GetNodeOrNull) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
        harmony.Patch(genericGetNode.MakeGenericMethod(typeof(Node)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetNodeOrNullNode)));
    }

    private static void PatchCardPortraitStubs(Harmony harmony)
    {
        harmony.Patch(AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Portrait)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockCardModelPortrait)));
        harmony.Patch(AccessTools.Method(typeof(SkinService), nameof(SkinService.GetCardPresentation)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockGetCardPresentationNull)));
        harmony.Patch(AccessTools.PropertySetter(typeof(TextureRect), nameof(TextureRect.Texture)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(MockSetTextureRectTexture)));
        harmony.Patch(AccessTools.Method(typeof(CardSurfaceView), nameof(CardSurfaceView.Release)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SkipVoid)));
        harmony.Patch(AccessTools.Method(typeof(CardSurfaceView), nameof(CardSurfaceView.ApplyPortrait)),
            prefix: new HarmonyMethod(typeof(OstyPlacementAndInspectSignatureTests), nameof(SkipVoid)));
    }

    private static bool SuppressLogPrefix()
    {
        _suppressLogs++;
        return false;
    }

    private static bool SkipStaticInit() => false;
    private static bool MockNullMainLoop(ref Godot.MainLoop? __result) { __result = null; return false; }
    private static bool MockNullScriptedManager(ref Node? __result) { __result = null; return false; }
    private static bool MockTrue(ref bool __result) { __result = true; return false; }
    private static bool SkipRefreshAnchors() => false;
    private static bool SkipVoid() => false;

    private static bool CountRefreshCardSkin()
    {
        _refreshCardSkinCalls++;
        return false;
    }

    private static bool MockIsInstanceValid(GodotObject? __0, ref bool __result)
    {
        __result = __0 != null;
        return false;
    }

    private static bool MockGetInstanceId(GodotObject __instance, ref ulong __result)
    {
        __result = (ulong)RuntimeHelpers.GetHashCode(__instance);
        return false;
    }

    private static bool MockNotQueued(ref bool __result)
    {
        __result = false;
        return false;
    }

    private static bool MockStringNameCtor(StringName __instance, string? __0)
    {
        MockStringNames.AddOrUpdate(__instance, __0 ?? string.Empty);
        return false;
    }

    private static bool MockStringNameImplicit(string? __0, ref StringName __result)
    {
        var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        GC.SuppressFinalize(sn);
        MockStringNames.AddOrUpdate(sn, __0 ?? string.Empty);
        __result = sn;
        return false;
    }

    private static bool MockStringNameToString(StringName __instance, ref string __result)
    {
        if (MockStringNames.TryGetValue(__instance, out var value))
        {
            __result = value;
            return false;
        }

        return true;
    }

    private static bool MockNodePathCtor(NodePath __instance, string? __0)
    {
        MockNodePaths.AddOrUpdate(__instance, __0 ?? string.Empty);
        return false;
    }

    private static bool MockNodePathImplicit(string? __0, ref NodePath __result)
    {
        var np = (NodePath)RuntimeHelpers.GetUninitializedObject(typeof(NodePath));
        GC.SuppressFinalize(np);
        MockNodePaths.AddOrUpdate(np, __0 ?? string.Empty);
        __result = np;
        return false;
    }

    private static bool MockVariantFromString(string? __0, ref Variant __result)
    {
        var id = ++_nextVariantStringId;
        MockVariantStrings[id] = __0 ?? string.Empty;
        __result = Variant.From(id);
        return false;
    }

    private static bool MockVariantAsString(Variant __instance, ref string __result)
    {
        if (__instance.VariantType == Variant.Type.Int &&
            MockVariantStrings.TryGetValue(__instance.AsInt64(), out var str))
        {
            __result = str;
            return false;
        }

        return true;
    }

    private static bool MockHasMeta(GodotObject __instance, StringName __0, ref bool __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
        {
            __result = st.Meta.ContainsKey(key);
            return false;
        }

        return true;
    }

    private static bool MockGetMeta(GodotObject __instance, StringName __0, Variant __1, ref Variant __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
        {
            __result = st.Meta.TryGetValue(key, out var val) ? val : __1;
            return false;
        }

        return true;
    }

    private static bool MockSetMeta(GodotObject __instance, StringName __0, Variant __1)
    {
        if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
        {
            st.Meta[key] = __1;
            return false;
        }

        return true;
    }

    private static bool MockRemoveMeta(GodotObject __instance, StringName __0)
    {
        if (MockNodes.TryGetValue(__instance, out var st) && MockStringNames.TryGetValue(__0, out var key))
        {
            st.Meta.Remove(key);
            return false;
        }

        return true;
    }

    private static bool MockGetParent(Node __instance, ref Node? __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Parent;
            return false;
        }

        return true;
    }

    private static bool MockGetIndex(Node __instance, bool __0, ref int __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st) &&
            st.Parent != null &&
            MockNodes.TryGetValue(st.Parent, out var parentState))
        {
            __result = parentState.Children.IndexOf(__instance);
            return false;
        }

        return true;
    }

    private static bool MockMoveChild(Node __instance, Node __0, int __1)
    {
        if (MockNodes.TryGetValue(__instance, out var parentState))
        {
            MoveChildCalls.Add((__instance, __0, __1));
            parentState.Children.Remove(__0);
            var clamped = Math.Clamp(__1, 0, parentState.Children.Count);
            parentState.Children.Insert(clamped, __0);
            return false;
        }

        return true;
    }

    private static bool MockControlGetPosition(Control __instance, ref Vector2 __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Position;
            return false;
        }

        return true;
    }

    private static bool MockControlSetPosition(Control __instance, Vector2 __0)
    {
        if (MockNodes.TryGetValue(__instance, out var st))
        {
            st.Position = __0;
            return false;
        }

        return true;
    }

    private static bool MockCanvasGetVisible(CanvasItem __instance, ref bool __result)
    {
        if (MockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Visible;
            return false;
        }

        return true;
    }

    private static bool MockCanvasSetVisible(CanvasItem __instance, bool __0)
    {
        if (MockNodes.TryGetValue(__instance, out var st))
        {
            st.Visible = __0;
            return false;
        }

        return true;
    }

    private static bool MockGetNodeOrNullNode(Node __instance, NodePath? __0, ref Node? __result)
    {
        if (!MockNodes.TryGetValue(__instance, out var st) || __0 == null || !MockNodePaths.TryGetValue(__0, out var path))
        {
            return true;
        }

        __result = st.NamedChildren.TryGetValue(path, out var child) ? child : null;
        return false;
    }

    private static bool MockLocalContextIsMe(Player? __0, ref bool __result)
    {
        __result = __0 != null && __0.NetId == LocalNetId;
        return false;
    }

    private static bool MockRoomCreatureNodes(NCombatRoom __instance, ref IEnumerable<NCreature> __result)
    {
        if (ReferenceEquals(__instance, _activeCombatRoom))
        {
            __result = _activeRoomCreatures;
            return false;
        }

        return true;
    }

    private static bool MockRoomGetCreatureNode(NCombatRoom __instance, Creature? __0, ref NCreature? __result)
    {
        if (ReferenceEquals(__instance, _activeCombatRoom))
        {
            __result = __0 != null && CreatureNodeMap.TryGetValue(__0, out var node) ? node : null;
            return false;
        }

        return true;
    }

    private static bool MockPositionPlayersAndPets(List<NCreature> __0, float __1, bool __2)
    {
        LastPositionPlayersAndPetsInput.Clear();
        LastPositionPlayersAndPetsInput.AddRange(__0);
        foreach (var node in __0)
        {
            if (PositionPlayersSlotTargets.TryGetValue(node, out var pos))
            {
                State(node).Position = pos;
            }
        }

        return false;
    }

    private static bool MockGetOstyOffsetFromPlayer(Creature __0, ref Vector2 __result)
    {
        GetOstyOffsetCalls.Add(__0);
        __result = new Vector2(210f, -35f);
        return false;
    }

    private static bool MockCardModelPortrait(CardModel __instance, ref Texture2D __result)
    {
        if (CardPortraits.TryGetValue(__instance, out var tex))
        {
            __result = tex;
            return false;
        }

        return true;
    }

    private static bool MockGetCardPresentationNull(ref CardPresentationDefinition? __result)
    {
        __result = null;
        return false;
    }

    private static bool MockSetTextureRectTexture(TextureRect __instance, Texture2D? __0)
    {
        RectTextures[__instance] = __0;
        return false;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class InspectServiceFixtureScope : IDisposable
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

        public InspectServiceFixtureScope()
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

            _tempDir = Path.Combine(Path.GetTempPath(), "sts2_inspect_sig_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _storage = new SkinChangerStorage(_tempDir, _tempDir, "test");
            _prevStorage = _activeStorage;
            _activeStorage = _storage;
            _pathsHarmony = new Harmony("SkinChanger.Tests.InspectSigPaths_" + Guid.NewGuid().ToString("N"));
            _pathsHarmony.Patch(
                AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.Storage))!,
                prefix: new HarmonyMethod(typeof(InspectServiceFixtureScope), nameof(GetTestStoragePrefix)));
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

        public SkinCatalog CreateEmptyCatalog(CardModel[] cards)
        {
            var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(CatalogType);
            foreach (var name in new[] { "_cardGroups", "_configuredCardGroups", "_pckCardOptions", "_providerInstanceIdentities", "_baselineIndexes", "_cosmeticIndexes", "_groups" })
            {
                var field = AccessTools.Field(CatalogType, name)!;
                field.SetValue(catalog, Activator.CreateInstance(typeof(List<>).MakeGenericType(field.FieldType.GenericTypeArguments[0])));
            }

            AccessTools.Field(CatalogType, "_artPackCardGroups")!.SetValue(catalog, new Dictionary<string, CardSkinGroup>(StringComparer.OrdinalIgnoreCase));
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

        public void SetCatalog(SkinCatalog catalog)
        {
            _catalogProp.SetValue(null, catalog);
            _cacheField.SetValue(null, Activator.CreateInstance(_cacheField.FieldType));
            ((IDictionary)_coverageField.GetValue(null)!).Clear();
        }

        public void SetConfig(string json)
        {
            var config = AccessTools.Method(ConfigType, "Deserialize")!.Invoke(null, [json])!;
            _configProp.SetValue(null, config);
            _cacheField.SetValue(null, Activator.CreateInstance(_cacheField.FieldType));
            ((IDictionary)_coverageField.GetValue(null)!).Clear();
        }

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
                coverage[entry.Key] = entry.Value;
            }

            _cardsField.SetValue(null, _oldCards);
            _lastFingerprintField.SetValue(null, _oldFingerprint);
            _genProp.SetValue(null, _oldGen);
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
            catch { }
        }
    }

    private static class FakeSigLib
    {
        public static readonly HashSet<NCard> ReadyCards = [];

        public static void Reset()
        {
            ReadyCards.Clear();
            FakeSignatureManager.SignatureInfos.Clear();
            FakeSignatureManager.CurrentSignature.Clear();
            FakeSignatureManager.SignatureEnable.Clear();
            FakeNCardHelper.Reset();
        }

        public sealed class FakeSignatureInfo
        {
            public string Id = string.Empty;
            public Func<string>? Name;
            public bool AutoHideDescriptionWhenUnhover(NCardHolder _) => false;
        }

        public sealed class FakeSignatureImgNode
        {
            public bool Visible { get; set; }
            public string? RenderedId { get; set; }
        }

        public static class FakeSignatureManager
        {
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

            public static void Reset() => _nodes = new ConditionalWeakTable<NCard, FakeSignatureImgNode>();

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
                }

                if (FakeSignatureManager.IsEnableSignature(nCard.Model))
                {
                    ShowSignature(nCard);
                }

                return true;
            }

            public static void ApplySignature(NCard nCard)
            {
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                var info = nCard.Model == null ? null : FakeSignatureManager.GetCurrentSignature(nCard.Model);
                img.RenderedId = info?.Id;
            }

            public static void ShowSignature(NCard nCard)
            {
                ApplySignature(nCard);
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                img.Visible = true;
            }

            public static void HideSignature(NCard nCard)
            {
                FadeDescription(nCard, 1f, null, true);
                var img = SignatureImg(nCard) ?? throw new NullReferenceException("SignatureImg layer not created yet.");
                img.Visible = false;
                img.RenderedId = null;
            }

            public static void FadeDescription(NCard nCard, float targetAlpha, float? duration, bool ignoreVerify)
            {
            }
        }

        public static class FakeNCardHolderPatch
        {
            public static bool Verify(NCardHolder holder, out bool result)
            {
                result = false;
                return false;
            }
        }
    }
}
