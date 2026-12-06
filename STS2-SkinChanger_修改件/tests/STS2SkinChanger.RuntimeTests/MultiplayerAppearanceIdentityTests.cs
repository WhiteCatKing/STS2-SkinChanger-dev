using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

internal static class MultiplayerAppearanceIdentityTests
{
    private static Player? _localPlayer;
    private static readonly List<(ulong PlayerId, CharacterModel Character)> RunPlayers = [];
    private static readonly List<ulong> RefreshedIcons = [];
    private static readonly List<ulong> RefreshedBodies = [];
    private static readonly List<ulong> RefreshedNonCombat = [];
    private static bool NoSave(ref SaveManager? __result) { __result = null; return false; }
    private static bool LocalPlayer(ref Player? __result) { __result = _localPlayer; return false; }
    private static bool GetRunPlayers(ref IReadOnlyList<(ulong PlayerId, CharacterModel Character)> __result)
    {
        __result = RunPlayers.ToArray();
        return false;
    }
    private static bool SkipEngine() => false;
    private static int _mountCalls;
    private static int _iconFailures;
    private static bool _appearanceReady;
    private static bool AllowApply(ref bool __result) { __result = true; return false; }
    private static bool Mount()
    {
        if (++_mountCalls == 1) throw new IOException("fixture: resource temporarily unavailable");
        return false;
    }
    private static bool Icons(ulong playerNetId, ref bool __result)
    {
        RefreshedIcons.Add(playerNetId);
        if (_iconFailures-- > 0) throw new InvalidOperationException("fixture: avatar not ready");
        __result = _appearanceReady;
        return false;
    }
    private static Action? _refreshProviderCounter;
    private static bool CountRefreshProviders()
    {
        _refreshProviderCounter?.Invoke();
        return false;
    }
    private static PlayerRoomRefreshStatus _nonCombatStatus = PlayerRoomRefreshStatus.NotApplicable;
    private static bool AppearanceStatus(ulong playerNetId, ref PlayerRoomRefreshStatus __result)
    {
        RefreshedBodies.Add(playerNetId);
        __result = _appearanceReady
            ? PlayerRoomRefreshStatus.Succeeded
            : PlayerRoomRefreshStatus.FailedOrPending;
        return false;
    }
    private static bool NonCombatAppearanceStatus(ulong playerNetId, ref PlayerRoomRefreshStatus __result)
    {
        RefreshedNonCombat.Add(playerNetId);
        __result = _nonCombatStatus;
        return false;
    }
    private static NCombatRoom? _combatRoom;
    private static NCreature? _failedCreature;
    private static readonly List<NCreature> RebuiltCreatures = [];
    private static bool _ownsOstySummonBody;
    private static bool CombatRoom(ref NCombatRoom? __result) { __result = _combatRoom; return false; }
    private static bool OwnsSummonBodyStub(string groupId, ref bool __result)
    {
        __result = _ownsOstySummonBody && groupId.Equals("osty", StringComparison.OrdinalIgnoreCase);
        return false;
    }
    private static bool Rebuild(NCreature creature, ref string? error, ref bool __result)
    {
        RebuiltCreatures.Add(creature);
        __result = !ReferenceEquals(creature, _failedCreature);
        error = __result ? null : "fixture: skeleton not ready";
        return false;
    }
    private static readonly List<string> HandRequests = [];
    private static bool HandTexture(MethodBase __originalMethod, ref Texture2D __result)
    {
        HandRequests.Add(__originalMethod.Name + ":" +
            (MultiplayerSkinSync.GetScopedSelection("defect") ?? SkinService.Config.GetSelection("defect")));
        __result = null!;
        return false;
    }

    internal static void Run(bool testRetries = false, bool testHands = false)
    {
        var assembly = typeof(Entry).Assembly;
        Type Type(string name) => assembly.GetType("STS2SkinChanger." + name, true)!;
        var sync = Type("Core.MultiplayerSkinSync");
        var service = Type("Core.SkinService");
        var preview = Type("Core.FrameworkModelPreview");
        var configType = Type("Core.SkinConfig");
        var configProperty = AccessTools.Property(service, "Config");
        var catalogProperty = AccessTools.Property(service, "Catalog");
        var previousConfig = configProperty.GetValue(null);
        var previousCatalog = catalogProperty.GetValue(null);
        var fields = new[]
        {
            "_netService", "_lobby", "_inRun", "_hasLobbySession", "_hasActiveRunAppearanceState",
            "_needsLobbyRoundReset", "_runtimeProvidersDirty", "_appearanceRetryCooldown",
            "_activeRunIdentity", "_activeLocalPlayerId", "_activeRecordPath",
            "_suspendedRunIdentity", "_suspendedLocalPlayerId", "_activeRunEnded", "_pendingSavedRun"
        };
        var previous = fields.ToDictionary(name => name, name => AccessTools.Field(sync, name).GetValue(null));
        var previousRecordPathResolver = MultiplayerRunAppearanceStore.RecordPathResolverForTests;
        var tempRecordDir = Path.Combine(Path.GetTempPath(), "sts2sc-mp-identity-" + Guid.NewGuid().ToString("N"));
        var configLoaded = AccessTools.Field(service, "_configLoaded");
        var wasLoaded = configLoaded.GetValue(null);
        var runNetService = RunManager.Instance.NetService;
        var harmony = new Harmony("tests.multiplayer-appearance-identity");
        var stateCollections = new[]
        {
            "SessionPlayerCharacters",
            "BaselineSelections", "SuspendedBaselineSelections",
            "TeammateBodySnapshots", "SuspendedTeammateBodySnapshots",
            "ManualSelections", "SuspendedManualSelections",
            "ManualCompanionSelections", "SuspendedManualCompanionSelections",
            "LocalFallbackTransforms",
            "PendingRefreshes", "PendingRefreshParts", "PendingIconRefreshes", "SelectionVersions"
        }.Select(name => AccessTools.Field(sync, name).GetValue(null)!).ToArray();
        var oldCollectionItems = stateCollections.Select(collection => ((IEnumerable)collection).Cast<object>().ToArray()).ToArray();
        try
        {
            Directory.CreateDirectory(tempRecordDir);
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = seatId =>
                Path.Combine(tempRecordDir, MultiplayerRunAppearanceStore.BuildSeatFileName("profile-1/skin-changer", seatId));
            harmony.Patch(AccessTools.PropertyGetter(typeof(SaveManager), "Instance"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(NoSave)));
            harmony.Patch(AccessTools.Method(Type("Ui.CharacterAppearanceRuntime"), "GetLocalPlayer"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(LocalPlayer)));
            harmony.Patch(AccessTools.Method(Type("Ui.CharacterAppearanceRuntime"), "GetRunPlayers"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(GetRunPlayers)));
            foreach (var method in Type("Core.ModLog").GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(m => m.Name is "Info" or "Warn" or "Error"))
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(SkipEngine)));

            var config = JsonSerializer.Deserialize("""
                {"Selections":{"necrobinder":"knight","defect":"pea","ironclad":"__base__"}}
                """, configType)!;
            configProperty.SetValue(null, config);
            configLoaded.SetValue(null, true);
            catalogProperty.SetValue(null, null);

            var host = DispatchProxy.Create<INetHostGameService, AppearanceHostProxy>();
            var transport = (AppearanceHostProxy)(object)host;
            AccessTools.Field(sync, "_netService").SetValue(null, host);
            foreach (var collection in stateCollections)
                collection.GetType().GetMethod("Clear")!.Invoke(collection, null);

            var knightCharacter = Character<Necrobinder>("NECROBINDER");
            var previewPlayer = (Player)AccessTools.Method(preview, "CreatePreviewPlayer")
                .Invoke(null, [knightCharacter, null])!;
            var resolve = AccessTools.Method(sync, "GetSelectionForCreature");
            Require((string)resolve.Invoke(null, [previewPlayer.Creature, "necrobinder"])! == "knight",
                "联机选人小预览应使用本机配置。");
            using (var scope = (IDisposable?)AccessTools.Method(sync, "BeginCreatureSelectionScope")
                       .Invoke(null, [previewPlayer.Creature]))
                Require(scope == null, "菜单临时角色无外层作用域时不应建立覆盖作用域。");

            // Before run start (character-select lobby), teammates have no frozen run snapshot yet.
            var remote = PlayerWithId(previewPlayer, 202UL, knightCharacter);
            Require((string)resolve.Invoke(null, [remote.Creature, "necrobinder"])! == "knight",
                "进入对局前（选角大厅），未冻结快照的队友默认按本机配置显示。");

            catalogProperty.SetValue(null, CreateCatalog(assembly, catalogProperty.PropertyType));
            var lobby = (StartRunLobby)RuntimeHelpers.GetUninitializedObject(typeof(StartRunLobby));
            AccessTools.Field(typeof(StartRunLobby), "<NetService>k__BackingField").SetValue(lobby, host);
            var playerListProperty = AccessTools.Property(typeof(StartRunLobby), "Players");
            var players = (IList)Activator.CreateInstance(playerListProperty.PropertyType)!;
            AccessTools.Field(typeof(StartRunLobby), "<Players>k__BackingField").SetValue(lobby, players);
            var listener = DispatchProxy.Create<IStartRunLobbyListener, AppearanceHostProxy>();
            AccessTools.Field(typeof(StartRunLobby), "<LobbyListener>k__BackingField").SetValue(lobby, listener);
            var lobbyPlayer = Activator.CreateInstance(playerListProperty.PropertyType.GenericTypeArguments[0])!;
            AccessTools.Field(lobbyPlayer.GetType(), "id").SetValue(lobbyPlayer, 101UL);
            AccessTools.Field(lobbyPlayer.GetType(), "character").SetValue(lobbyPlayer, Character<Ironclad>("IRONCLAD"));
            players.Add(lobbyPlayer);
            var peerRow = Activator.CreateInstance(lobbyPlayer.GetType())!;
            AccessTools.Field(peerRow.GetType(), "id").SetValue(peerRow, 202UL);
            AccessTools.Field(peerRow.GetType(), "character").SetValue(peerRow, Character<RandomCharacter>("RANDOM_CHARACTER"));
            players.Add(peerRow);
            AccessTools.Field(sync, "_lobby").SetValue(null, lobby);

            // StartRunLobby.ChangeCharacter must refresh BOTH local and teammate lobby icons and send ZERO packets.
            var patch = assembly.GetType("STS2SkinChanger.Core.MultiplayerLobbyCharacterChangedPatch");
            if (patch != null) harmony.CreateClassProcessor(patch).Patch();
            var change = AccessTools.Method(typeof(StartRunLobby), "ChangeCharacter");
            var pendingIcons = (HashSet<ulong>)AccessTools.Field(sync, "PendingIconRefreshes").GetValue(null)!;
            var robot = Character<Defect>("DEFECT");
            transport.Messages.Clear();
            pendingIcons.Clear();
            change.Invoke(lobby, [101UL, robot, true]);
            Require(pendingIcons.Contains(101UL) && transport.Messages.Count == 0,
                "本机在大厅换角应排队刷新头像且不发送任何皮肤同步包。");
            pendingIcons.Clear();
            change.Invoke(lobby, [202UL, robot, true]);
            Require(pendingIcons.Contains(202UL) && transport.Messages.Count == 0,
                "队友在大厅换角应改用事件携带的 playerId 排队刷新队友头像且不发送任何网络包。");

            // New run snapshot rule (2.1): freeze teammate body snapshots at run start (ignoring previews & scopes).
            var localRobot = PlayerWithId(previewPlayer, 101UL, robot);
            var remoteRobot = PlayerWithId(previewPlayer, 202UL, robot);
            var otherRemoteRobot = PlayerWithId(previewPlayer, 303UL, robot);
            RunPlayers.Clear();
            RunPlayers.Add((101UL, robot));
            RunPlayers.Add((202UL, robot));
            RunPlayers.Add((303UL, robot));
            var initialRunId = MultiplayerSkinSync.TryBuildRunIdentity(1700000010L, "SEED-INIT", 101UL, [101UL, 202UL, 303UL])!;
            var previewSelections = (IDictionary)AccessTools.Field(service, "CharacterPreviewSelections").GetValue(null)!;
            previewSelections["defect"] = "skinB"; // Temporary preview must be ignored by run-entry snapshot!
            try
            {
                var refreshProvidersCountInit = 0;
                harmony.Patch(AccessTools.Method(service, "RefreshSessionRuntimeProviders"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(CountRefreshProviders)));
                _refreshProviderCounter = () => refreshProvidersCountInit++;
                MultiplayerSkinSync.OnMultiplayerRunStarting(
                    initialRunId, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: false);
                _refreshProviderCounter = null;
                harmony.Unpatch(AccessTools.Method(service, "RefreshSessionRuntimeProviders"), HarmonyPatchType.Prefix, harmony.Id);
            }
            finally
            {
                previewSelections.Remove("defect");
            }

            // Local switches defect from "pea" -> "skinB" mid-run: teammates 202 & 303 MUST remain frozen at "pea"!
            var liveConfig = (SkinConfig)config;
            liveConfig.Selections["defect"] = "skinB";
            Require((string)resolve.Invoke(null, [localRobot.Creature, "defect"])! == "skinB" &&
                    (string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "pea" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea",
                "规则 2.1：以 pea 开局后本机热切为 skinB，本机应变为 skinB，未手选的同职业队友 202 与 303 必须保持入局快照 pea。");
            var activeProvidersMethod = AccessTools.Method(service, "GetActiveRuntimeProviders");
            var activeProviders = (HashSet<string>)activeProvidersMethod.Invoke(null, [catalogProperty.GetValue(null)])!;
            Require(activeProviders.Contains("skinB") && activeProviders.Contains("pea"),
                "本机切到 skinB 后，队友入局快照 pea 与本机 skinB 两个所需提供者必须同时保持激活。");

            var firstPet = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            var secondPet = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            var petOwner = AccessTools.Field(typeof(Creature), "_petOwner");
            petOwner.SetValue(firstPet, remoteRobot);
            petOwner.SetValue(secondPet, remoteRobot);
            var petTransform = new CharacterCombatTransform(1.25f, 90f, -30f)
            {
                HealthBarScale = 0.75f,
                HealthBarOffsetX = 15f
            };
            var remoteTransform = new CharacterCombatTransform(0.8f, -40f, 20f);
            var bodyTransform = MultiplayerSkinSync.SetIndividualTransform(
                remoteRobot.Creature, "defect", remoteTransform);
            var firstPetTransform = MultiplayerSkinSync.SetIndividualTransform(
                firstPet, "osty", petTransform);
            Require(MultiplayerSkinSync.TryGetIndividualTransform(
                        remoteRobot.Creature, "defect", out var renderedBody) && renderedBody == bodyTransform &&
                    MultiplayerSkinSync.TryGetIndividualTransform(
                        firstPet, "osty", out var renderedPet) && renderedPet == firstPetTransform &&
                    !MultiplayerSkinSync.TryGetIndividualTransform(secondPet, "osty", out _),
                "应读回队友和指定随从的独立变换，逐只变换仍按实体保存。");

            // Local single pet in multiplayer edits local config (not per-creature PetTransforms).
            var localPet = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            petOwner.SetValue(localPet, localRobot);
            Require(MultiplayerSkinSync.CanEditPetIndividually(firstPet) &&
                    !MultiplayerSkinSync.CanEditPetIndividually(localPet),
                "队友随从应走独立编辑入口，本机单只随从应回走本机默认配置入口。");

            // Manual override for teammate 202 -> __base__ while teammate 303 keeps frozen snapshot ("pea") and local keeps "skinB".
            Require(AccessTools.Method(sync, "TrySetLocalFallbackSkin")
                    .Invoke(null, [remoteRobot.Creature, "defect", "__base__", null]) is true &&
                    (string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    (string)resolve.Invoke(null, [localRobot.Creature, "defect"])! == "skinB",
                "局内手动给队友 202 换原版必须只覆盖 202，不影响同职业队友 303 的快照 pea 与本机 skinB。");
            Require(MultiplayerSkinSync.GetAvailableSelectionMaps().Any(map =>
                    map.TryGetValue("defect", out var v) && v == "__base__") &&
                    MultiplayerSkinSync.GetAvailableSelectionMaps().Any(map =>
                    map.TryGetValue("defect", out var v) && v == "pea"),
                "队友有效选择（手选与入局快照）均必须通过 GetAvailableSelectionMaps 暴露给运行时。");

            // Nested scope masking:
            // - Teammate 202 (__base__) -> nested Local 101 (null mask -> reads live local "skinB") -> restore 202
            // - Teammate 202 (__base__) -> nested Teammate 303 (reads 303's frozen snapshot "pea") -> restore 202
            using (var outer = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(202UL, robot))
            {
                Require(outer != null && SkinService.GetDisplayedSelection("defect") == "__base__",
                    "外层进入手选覆盖队友 202 时应读到 202 的手选 __base__。");
                using (var innerLocal = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(101UL, robot))
                {
                    Require(innerLocal != null &&
                            MultiplayerSkinSync.GetScopedSelection("defect") == null &&
                            SkinService.GetDisplayedSelection("defect") == "skinB",
                        "在队友 202 作用域内嵌套进入本机 101 时，必须遮住 202 的手选并读回本机活配置 skinB。");
                }
                using (var innerMate = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(303UL, robot))
                {
                    Require(innerMate != null &&
                            MultiplayerSkinSync.GetScopedSelection("defect") == "pea" &&
                            SkinService.GetDisplayedSelection("defect") == "pea",
                        "在队友 202 作用域内嵌套进入队友 303 时，必须读到 303 的入局快照 pea。");
                }

                Require(SkinService.GetDisplayedSelection("defect") == "__base__",
                    "退出嵌套作用域后，必须恢复外层 202 的手选 __base__。");
            }

            // Rule 2.1: Local default change in-run refreshes ONLY the local player 101, NEVER teammates 202 or 303!
            var runtime = Type("Ui.CharacterAppearanceRuntime");
            harmony.Patch(AccessTools.Method(runtime, "CanApplySelectionImmediately"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(AllowApply)));
            harmony.Patch(AccessTools.Method(Type("Ui.ContextualSkinControls"), "RefreshMultiplayerPlayerIcons"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(Icons)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(NCombatRoom), "Instance"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(CombatRoom)));
            var refreshMethod = AccessTools.Method(runtime, "RefreshPlayerAppearance", [typeof(ulong)]);
            var refreshStatusMethod = AccessTools.Method(runtime, "RefreshPlayerAppearanceWithStatus");
            var nonCombatStatusMethod = AccessTools.Method(runtime, "RefreshNonCombatPlayerAppearanceWithStatus");
            harmony.Patch(refreshStatusMethod,
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(AppearanceStatus)));
            harmony.Patch(nonCombatStatusMethod,
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(NonCombatAppearanceStatus)));
            _iconFailures = 0;
            _appearanceReady = true;
            _nonCombatStatus = PlayerRoomRefreshStatus.NotApplicable;
            _combatRoom = FakeGodot<NCombatRoom>();
            RefreshedIcons.Clear();
            RefreshedBodies.Clear();
            RefreshedNonCombat.Clear();
            MultiplayerSkinSync.OnLocalCharacterSelectionChanged("defect");
            Require(RefreshedIcons.SequenceEqual([101UL]),
                $"规则 2.1：局内本机换皮必须只刷新本机 101 头像，绝不触碰队友 202/303；实际={string.Join(",", RefreshedIcons)}。");
            Require(!RefreshedBodies.Contains(202UL) && !RefreshedBodies.Contains(303UL) &&
                    !RefreshedNonCombat.Contains(202UL) && !RefreshedNonCombat.Contains(303UL),
                $"规则 2.1：局内本机换皮绝不能刷新队友本体或非战斗房间形象；bodies={string.Join(",", RefreshedBodies)}, nonCombat={string.Join(",", RefreshedNonCombat)}。");
            Require(transport.Messages.Count == 0, "本机换肤全程不得发送任何网络消息。");
            _combatRoom = null;

            if (testHands)
            {
                var handReady = AccessTools.Method(Type("Core.MultiplayerTreasureHandReadyScopePatch"), "Postfix");
                Require(handReady != null, "宝箱手部创建后未登记，玩家外观变更无法刷新已有手部。");
                foreach (var name in new[] { "ArmPointingTexture", "ArmRockTexture", "ArmPaperTexture", "ArmScissorsTexture" })
                    harmony.Patch(AccessTools.PropertyGetter(typeof(CharacterModel), name),
                        prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(HandTexture)));
                harmony.Patch(AccessTools.PropertySetter(typeof(TextureRect), "Texture"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(SkipEngine)));
                harmony.Patch(AccessTools.Method(typeof(GodotObject), "IsInstanceValid"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(AllowApply)));
                harmony.Patch(AccessTools.Method(typeof(Node), "IsInsideTree"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(AllowApply)));
                harmony.CreateClassProcessor(Type("Core.MultiplayerTreasureHandMoveScopePatch")).Patch();
                var hand = FakeGodot<NHandImage>();
                var other = FakeGodot<NHandImage>();
                foreach (var (node, player) in new[] { (hand, remoteRobot), (other, otherRemoteRobot) })
                {
                    AccessTools.Field(typeof(NHandImage), "<Player>k__BackingField").SetValue(node, player);
                    AccessTools.Field(typeof(NHandImage), "_textureRect").SetValue(node,
                        FakeGodot<TextureRect>());
                    handReady!.Invoke(null, [node]);
                }
                var refresh = AccessTools.Method(Type("Core.MultiplayerTreasureHandAppearance"), "RefreshPlayer");
                var move = AccessTools.Method(typeof(NHandImage), "SetTextureToFightMove");
                try
                {
                    HandRequests.Clear();
                    Require(refresh.Invoke(null, [202UL]) is true && HandRequests.SequenceEqual(["get_ArmPointingTexture:__base__"]),
                        "手动覆盖为原皮的队友 202 宝箱手应按手选 __base__ 刷新。");
                    foreach (var (pose, getter) in new[] { (RelicPickingFightMove.Rock, "ArmRockTexture"),
                                 (RelicPickingFightMove.Paper, "ArmPaperTexture"), (RelicPickingFightMove.Scissors, "ArmScissorsTexture") })
                    {
                        move.Invoke(hand, [pose]);
                        HandRequests.Clear();
                        refresh.Invoke(null, [202UL]);
                        Require(HandRequests.SequenceEqual([$"get_{getter}:__base__"]),
                            "刷新皮肤必须保留猜拳/抓遗物当前姿势，不能回到指向状态。");
                    }
                    HandRequests.Clear();
                    Require(refresh.Invoke(null, [303UL]) is true && HandRequests.SequenceEqual(["get_ArmPointingTexture:pea"]),
                        "未手选覆盖的队友 303 宝箱手必须保持入局快照 pea（不随本机改成 skinB 漂移）。");
                }
                finally
                {
                    var remove = AccessTools.Method(Type("Core.MultiplayerTreasureHandExitPatch"), "Postfix");
                    remove.Invoke(null, [hand]); remove.Invoke(null, [other]);
                }
                HandRequests.Clear();
                Require(refresh.Invoke(null, [202UL]) is false && HandRequests.Count == 0,
                    "退出宝箱后不能刷新已退出的手部节点。");
                return;
            }

            if (testRetries)
            {
                harmony.Patch(AccessTools.Method(service, "RefreshSessionRuntimeProviders"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(Mount)));
                _mountCalls = 0; _iconFailures = 1; _appearanceReady = false;
                AccessTools.Field(sync, "_appearanceRetryCooldown").SetValue(null, 0d);
                AccessTools.Field(sync, "_runtimeProvidersDirty").SetValue(null, true);
                var pending = (HashSet<ulong>)AccessTools.Field(sync, "PendingRefreshes").GetValue(null)!;
                pending.Clear(); pending.Add(202UL);
                pendingIcons.Clear(); pendingIcons.Add(202UL);
                harmony.Patch(AccessTools.Method(sync.Assembly.GetType("STS2SkinChanger.Ui.CreatureIntentDepth", true), "Tick"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(SkipEngine)));
                var tick = AccessTools.Method(sync, "Tick");
                tick.Invoke(null, [0.01d]);
                Require(AccessTools.Field(sync, "_runtimeProvidersDirty").GetValue(null) is true && pending.Contains(202UL),
                    "资源挂载失败后不得丢弃 dirty 标志或玩家刷新请求。");
                tick.Invoke(null, [0.01d]);
                Require(_mountCalls == 1, "失败重试不能每帧重建资源，造成卡顿。");
                tick.Invoke(null, [2.1d]);
                Require(_mountCalls == 2 && pending.Contains(202UL) && pendingIcons.Contains(202UL),
                    "模型未就绪/头像异常时不能把刷新请求误报完成。");
                _appearanceReady = true;
                tick.Invoke(null, [2.1d]);
                Require(!pending.Contains(202UL) && !pendingIcons.Contains(202UL) && _mountCalls == 2,
                    "重试成功应清除对应请求，不能反复重建已挂载资源。");

                // Verify RefreshPlayerAppearance real completion decision.
                harmony.Unpatch(refreshStatusMethod, HarmonyPatchType.Prefix, harmony.Id);
                harmony.Unpatch(nonCombatStatusMethod, HarmonyPatchType.Prefix, harmony.Id);
                harmony.Patch(AccessTools.Method(runtime, "TryRebuildCreatureVisuals"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(Rebuild)));
                harmony.Patch(AccessTools.Method(runtime, "RefreshPlayerAndPetLayout"),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(SkipEngine)));
                _combatRoom = null;
                Require(refreshMethod.Invoke(null, [202UL]) is false, "战斗与非战斗房间均未就绪时不能标记模型刷新成功。");
                _combatRoom = FakeGodot<NCombatRoom>();
                var creatures = new List<NCreature>();
                AccessTools.Field(typeof(NCombatRoom), "_creatureNodes").SetValue(_combatRoom, creatures);
                Require(refreshMethod.Invoke(null, [202UL]) is false, "房间存在但玩家尚未加入也不能消费请求。");
                for (var i = 0; i < 2; i++)
                {
                    var node = FakeGodot<NCreature>();
                    AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField").SetValue(node, remoteRobot.Creature);
                    creatures.Add(node);
                }
                _failedCreature = creatures[1];
                RebuiltCreatures.Clear();
                Require(refreshMethod.Invoke(null, [202UL]) is false, "同一玩家部分模型失败时不能标记全部成功。");
                Require(RebuiltCreatures.Count == 2, "首轮全量刷新应尝试重建该玩家全部生物。");
                _failedCreature = null;
                RebuiltCreatures.Clear();
                Require(refreshMethod.Invoke(null, [202UL]) is true, "全部模型成功刷新后应允许移除请求。");
                Require(RebuiltCreatures.Count == 1 && ReferenceEquals(RebuiltCreatures[0], creatures[1]),
                    "部分模型失败后，二轮重试必须仅重建先前失败的生物，不得重复重建已成功的本体。");

                // Destroyed/gone failed target must resolve as NotApplicable instead of looping forever.
                _failedCreature = creatures[1];
                Require(refreshMethod.Invoke(null, [202UL]) is false, "预置单只生物失败。");
                creatures.RemoveAt(1);
                _failedCreature = null;
                RebuiltCreatures.Clear();
                Require(CharacterAppearanceRuntime.RefreshPlayerAppearanceWithStatus(202UL) == PlayerRoomRefreshStatus.NotApplicable &&
                        RebuiltCreatures.Count == 0,
                    "先前失败的目标离开房间/销毁后，重试必须按 NotApplicable 结清且不得重刷已成功本体。");

                // Third-party independent Osty mod owns summon body -> applies ONLY to local player 101
                // (clears PendingRefreshes with no 1s loop); teammates are NOT blocked by local impostor config!
                harmony.Patch(AccessTools.Method(typeof(OstyImpostorCompat), nameof(OstyImpostorCompat.OwnsSummonBody)),
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(OwnsSummonBodyStub)));
                var ostyModel = (MegaCrit.Sts2.Core.Models.Monsters.Osty)RuntimeHelpers.GetUninitializedObject(typeof(MegaCrit.Sts2.Core.Models.Monsters.Osty));
                AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(ostyModel, new ModelId("MONSTER", "OSTY"));
                var localOwnedPetEntity = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
                AccessTools.Field(typeof(Creature), "_petOwner").SetValue(localOwnedPetEntity, localRobot);
                AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(localOwnedPetEntity, ostyModel);
                var teammatePetEntity = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
                AccessTools.Field(typeof(Creature), "_petOwner").SetValue(teammatePetEntity, remote);
                AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(teammatePetEntity, ostyModel);
                var localOwnerNode = FakeGodot<NCreature>();
                AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField").SetValue(localOwnerNode, localRobot.Creature);
                var ownedPetNode = FakeGodot<NCreature>();
                AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField").SetValue(ownedPetNode, localOwnedPetEntity);
                creatures.Clear();
                creatures.Add(localOwnerNode);
                creatures.Add(ownedPetNode);
                _ownsOstySummonBody = true;
                Require(CharacterAppearanceRuntime.IsCreatureOwnedByIndependentSummonMod(localOwnedPetEntity) &&
                        !CharacterAppearanceRuntime.IsCreatureOwnedByIndependentSummonMod(teammatePetEntity),
                    "规则 2.2：本机独立随从 Mod 占有标志只应用于本机随从，不得拦截队友随从。");
                RebuiltCreatures.Clear();
                pending.Clear();
                pending.Add(101UL);
                var ownedVersions = new Dictionary<ulong, long>((Dictionary<ulong, long>)AccessTools.Field(sync, "SelectionVersions").GetValue(null)!);
                Require(MultiplayerSkinSync.TryDrainPendingRefreshTarget(101UL, ownedVersions,
                            CharacterAppearanceRuntime.RefreshPlayerAppearanceWithStatus) &&
                        !pending.Contains(101UL) &&
                        RebuiltCreatures.Count == 1 && ReferenceEquals(RebuiltCreatures[0], localOwnerNode),
                    "第三方独立随从 Mod 接管本机随从身体时，本机本体刷新成功必须结清 PendingRefreshes，不得每 1 秒循环重建主人。");
                // Owned pet alone (no owner node) resolves as NotApplicable and also clears PendingRefreshes.
                creatures.Clear();
                creatures.Add(ownedPetNode);
                RebuiltCreatures.Clear();
                pending.Add(101UL);
                Require(MultiplayerSkinSync.TryDrainPendingRefreshTarget(101UL, ownedVersions,
                            CharacterAppearanceRuntime.RefreshPlayerAppearanceWithStatus) &&
                        !pending.Contains(101UL) && RebuiltCreatures.Count == 0,
                    "仅剩第三方接管本机随从时，刷新应按 NotApplicable 结清队列而不重复重试。");
                _ownsOstySummonBody = false;
                _combatRoom = null;

                // Issue 4 regressions:
                // (a) Local default change with immediate combat rebuild failure on same-character teammate 303
                // must enqueue teammate 303 instead of skipping, then clear once retry succeeds (and retain on version bump).
                var versions = (Dictionary<ulong, long>)AccessTools.Field(sync, "SelectionVersions").GetValue(null)!;
                pending.Clear();
                var combatFailOutcome = new CombatRefreshOutcome(
                    SucceededPlayers: new HashSet<ulong> { 101UL },
                    FailedPlayers: new HashSet<ulong> { 303UL });
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(101UL, false), (303UL, true)],
                    combatOutcome: combatFailOutcome,
                    inRun: true,
                    inCombatRoom: true,
                    canApply: true,
                    refreshIcon: _ => true,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => PlayerRoomRefreshStatus.NotApplicable,
                    refreshCombat: _ => PlayerRoomRefreshStatus.FailedOrPending);
                Require(pending.Contains(303UL) && !pending.Contains(101UL),
                    "本机改默认时，同职业队友 303 首轮战斗重建失败必须入队重试，不能直接跳过。");
                var snapshotFail = new Dictionary<ulong, long>(versions);
                Require(!MultiplayerSkinSync.TryDrainPendingRefreshTarget(303UL, snapshotFail, _ => PlayerRoomRefreshStatus.FailedOrPending) &&
                        pending.Contains(303UL),
                    "重试仍失败时队友 303 必须留在 PendingRefreshes 中。");
                var staleSnapshot = new Dictionary<ulong, long> { [303UL] = versions[303UL] - 1 };
                Require(!MultiplayerSkinSync.TryDrainPendingRefreshTarget(303UL, staleSnapshot, _ => PlayerRoomRefreshStatus.Succeeded) &&
                        pending.Contains(303UL),
                    "旧版本重试完成不得清除更新后的玩家刷新请求。");
                Require(MultiplayerSkinSync.TryDrainPendingRefreshTarget(303UL, snapshotFail, _ => PlayerRoomRefreshStatus.Succeeded) &&
                        !pending.Contains(303UL),
                    "队友 303 恢复可用后，当前版本重试成功必须清出队列。");

                // (b) RestSite missing animation slot returns the old node -> must be classified as FailedOrPending and retried.
                var oldRestNode = FakeGodot<Node>();
                var newRestNode = FakeGodot<Node>();
                Require(CharacterAppearanceRuntime.ClassifyRestSiteRefreshResult(oldRestNode, oldRestNode) == PlayerRoomRefreshStatus.FailedOrPending,
                    "火堆找不到动画槽返回旧节点时必须判为 FailedOrPending，不得报成功。");
                Require(CharacterAppearanceRuntime.ClassifyRestSiteRefreshResult(oldRestNode, newRestNode) == PlayerRoomRefreshStatus.Succeeded,
                    "火堆替换出新节点后必须判为 Succeeded。");
                pending.Clear();
                var restAttempt = 0;
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(303UL, true)],
                    combatOutcome: CombatRefreshOutcome.Empty,
                    inRun: true,
                    inCombatRoom: false,
                    canApply: true,
                    refreshIcon: _ => true,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => ++restAttempt == 1
                        ? CharacterAppearanceRuntime.ClassifyRestSiteRefreshResult(oldRestNode, oldRestNode)
                        : CharacterAppearanceRuntime.ClassifyRestSiteRefreshResult(oldRestNode, newRestNode),
                    refreshCombat: _ => PlayerRoomRefreshStatus.NotApplicable);
                Require(pending.Contains(303UL) && restAttempt == 1,
                    "火堆动画槽暂缺导致首轮返回旧节点时，队友 303 必须进入重试队列。");
                Require(MultiplayerSkinSync.TryDrainPendingRefreshTarget(303UL, new Dictionary<ulong, long>(versions),
                            _ => CharacterAppearanceRuntime.ClassifyRestSiteRefreshResult(oldRestNode, newRestNode)) &&
                        !pending.Contains(303UL),
                    "火堆动画槽恢复后，重试替换新节点应完成并移出队列。");

                // (c) Shop first-round failure -> enqueued and drained on round 2 success; Map NotApplicable does not enqueue.
                pending.Clear();
                var shopAttempt = 0;
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(303UL, true)],
                    combatOutcome: CombatRefreshOutcome.Empty,
                    inRun: true,
                    inCombatRoom: false,
                    canApply: true,
                    refreshIcon: _ => true,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => ++shopAttempt == 1
                        ? PlayerRoomRefreshStatus.FailedOrPending
                        : PlayerRoomRefreshStatus.Succeeded,
                    refreshCombat: _ => PlayerRoomRefreshStatus.NotApplicable);
                Require(pending.Contains(303UL) && shopAttempt == 1,
                    "商店首轮刷新失败时，队友 303 必须进入重试队列。");
                Require(MultiplayerSkinSync.TryDrainPendingRefreshTarget(303UL, new Dictionary<ulong, long>(versions),
                            _ => PlayerRoomRefreshStatus.Succeeded) &&
                        !pending.Contains(303UL),
                    "商店二轮重试成功应完成并移出队列。");
                pending.Clear();
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(303UL, true)],
                    combatOutcome: CombatRefreshOutcome.Empty,
                    inRun: true,
                    inCombatRoom: false,
                    canApply: true,
                    refreshIcon: _ => true,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => PlayerRoomRefreshStatus.NotApplicable,
                    refreshCombat: _ => PlayerRoomRefreshStatus.NotApplicable);
                Require(!pending.Contains(303UL), "无战斗/火堆/商店可视节点的地图界面不应空转入队重试。");

                // Regression (#550 Fix 2): Switch A fails (enqueues PendingRefreshes + PendingIconRefreshes),
                // then Switch B succeeds immediately -> both queues are cancelled so next Tick does ZERO rebuilds/icon refreshes.
                pending.Clear();
                pendingIcons.Clear();
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(303UL, true)],
                    combatOutcome: CombatRefreshOutcome.Empty,
                    inRun: true,
                    inCombatRoom: false,
                    canApply: true,
                    refreshIcon: _ => false,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => PlayerRoomRefreshStatus.FailedOrPending,
                    refreshCombat: _ => PlayerRoomRefreshStatus.FailedOrPending);
                Require(pending.Contains(303UL) && pendingIcons.Contains(303UL),
                    "首次换皮 A 失败时应同时将玩家 303 入队到 PendingRefreshes 与 PendingIconRefreshes。");
                MultiplayerSkinSync.ApplyLocalSelectionRefreshTargets(
                    targets: [(303UL, true)],
                    combatOutcome: CombatRefreshOutcome.Empty,
                    inRun: true,
                    inCombatRoom: false,
                    canApply: true,
                    refreshIcon: _ => true,
                    refreshHand: _ => false,
                    refreshNonCombat: _ => PlayerRoomRefreshStatus.Succeeded,
                    refreshCombat: _ => PlayerRoomRefreshStatus.NotApplicable);
                Require(!pending.Contains(303UL) && !pendingIcons.Contains(303UL),
                    "二次换皮 B 即时成功后必须按当前版本立即撤销 A 遗留的 PendingRefreshes 与 PendingIconRefreshes。");
                RefreshedBodies.Clear();
                RefreshedIcons.Clear();
                harmony.Patch(refreshStatusMethod,
                    prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(AppearanceStatus)));
                AccessTools.Field(sync, "_appearanceRetryCooldown").SetValue(null, 0d);
                AccessTools.Field(sync, "_runtimeProvidersDirty").SetValue(null, false);
                tick.Invoke(null, [2.1d]);
                Require(RefreshedBodies.Count == 0 && RefreshedIcons.Count == 0,
                    "换皮 B 已即时成功结清后，下一轮 Tick 不得再多余重建本体或重刷头像。");
                return;
            }

            // Full lifecycle + persistence regressions (rules 2.1, 2.2, 2.3):
            var saveIdentity = MultiplayerSkinSync.TryBuildRunIdentity(1700000123L, "SEED-A", 101UL, [101UL, 202UL, 303UL])!;
            var newRunIdentity = MultiplayerSkinSync.TryBuildRunIdentity(1700000999L, "SEED-B", 101UL, [101UL, 202UL, 303UL])!;
            var diffStartTimeIdentity = MultiplayerSkinSync.TryBuildRunIdentity(1700000777L, "SEED-A", 101UL, [101UL, 202UL, 303UL])!;
            var refreshProvidersCount = 0;
            harmony.Patch(AccessTools.Method(service, "RefreshSessionRuntimeProviders"),
                prefix: new HarmonyMethod(typeof(MultiplayerAppearanceIdentityTests), nameof(CountRefreshProviders)));
            _refreshProviderCounter = () => refreshProvidersCount++;

            // (1) Start run A with local defect="pea" -> snapshots for 202 & 303 freeze at "pea";
            //     then local switches to "skinB", manual body 202 -> __base__, manual companion 303/osty -> other_osty.
            liveConfig.Selections["defect"] = "pea";
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: false);
            liveConfig.Selections["defect"] = "skinB";
            Require(MultiplayerSkinSync.TrySetLocalFallbackSkin(remoteRobot.Creature, "defect", "__base__", out _),
                "应可给队友 202 设置手选原版。");
            var manualCompanions = (IDictionary)AccessTools.Field(sync, "ManualCompanionSelections").GetValue(null)!;
            manualCompanions[(303UL, "osty")] = "other_osty";
            MultiplayerSkinSync.OnSaveRun(); // Persists to disk (.tmp atomic move + .bak backup)

            var seat101Path = MultiplayerRunAppearanceStore.TryResolveRecordPath(101UL)!;
            var seat202Path = MultiplayerRunAppearanceStore.TryResolveRecordPath(202UL)!;
            Require(File.Exists(seat101Path) && File.Exists(seat101Path + ".bak"),
                "游戏存档时必须原子落盘本席位联机外观记录并生成 .bak 备份。");

            // Dual-seat isolation on the same profile: seat 202 saves its own distinct record without clobbering seat 101.
            var seat202Record = new MultiplayerRunAppearanceState
            {
                Version = 1,
                RunIdentity = MultiplayerSkinSync.TryBuildRunIdentity(1700000123L, "SEED-A", 202UL, [101UL, 202UL, 303UL])!,
                LocalPlayerId = 202UL,
                BaselineSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["defect"] = "skinB" },
                TeammateBodySnapshots = [new TeammateBodySnapshotRecord { PlayerId = 101UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "skinB" }]
            };
            MultiplayerRunAppearanceStore.Save(seat202Path, seat202Record);
            Require(!string.Equals(seat101Path, seat202Path, StringComparison.OrdinalIgnoreCase) &&
                    MultiplayerRunAppearanceStore.LoadMatching(seat101Path, saveIdentity) != null &&
                    MultiplayerRunAppearanceStore.LoadMatching(seat202Path, seat202Record.RunIdentity) != null,
                "同一 profile 下两个本地视角（主机 101 与客机 202）必须各自隔离落盘，互不覆盖。");

            // Corrupt primary file -> .bak fallback must still recover cleanly.
            File.WriteAllText(seat101Path, "{corrupted-json");
            Require(MultiplayerRunAppearanceStore.LoadMatching(seat101Path, saveIdentity) is { TeammateManualBodies.Count: 1, TeammateCompanions.Count: 1 },
                "主文件损坏时必须能从 .bak 备份恢复同局联机外观记录。");
            File.Copy(seat101Path + ".bak", seat101Path, overwrite: true);

            // (2) Save & Quit cleanup preserves all 3 tables (in-memory suspended + disk sidecar);
            //     transport reset, LoadRunLobby exit, and stale pending load into singleplayer must NOT consume them!
            var fakeManager = (RunManager)RuntimeHelpers.GetUninitializedObject(typeof(RunManager));
            AccessTools.Field(typeof(RunManager), "<IsAbandoned>k__BackingField").SetValue(fakeManager, false);
            MultiplayerSkinSync.OnRunCleanUp(fakeManager);
            Require(!MultiplayerSkinSync.GetAvailableSelectionMaps().Any(),
                "保存退出回到主菜单时，活跃联机映射必须暂时解除挂接，不留在主菜单。");

            // Failed LoadRunLobby / reconnect / stale pending load entering singleplayer must NOT consume suspended or disk state!
            MultiplayerSkinSync.PreparePendingSavedRun(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)]);
            MultiplayerSkinSync.ClearPendingSavedRun("LoadRunLobbyCleanUp");
            MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: false);
            MultiplayerSkinSync.PreparePendingSavedRun(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)]);
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(RunManager.Instance, [null]);
            MultiplayerSkinSync.OnLoadRunEntering(state: null); // Singleplayer LoadRun must ignore stale multiplayer pending context!
            Require(AccessTools.Field(sync, "_inRun").GetValue(null) is false &&
                    AccessTools.Field(sync, "_suspendedRunIdentity").GetValue(null) as string == saveIdentity,
                "异步读档失败后残留的待恢复上下文绝不能污染后续单机开局，也不得误消费联机挂起表。");

            // (3) Continue SAME saved run via NGame.LoadRun (same identity even if floor/map changed):
            //     restores all 3 tables (snapshot 303="pea", manual body 202="__base__", manual companion 303="other_osty")
            //     even though local config is now "skinB"!
            var countBeforeResume = refreshProvidersCount;
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(RunManager.Instance, [host]);
            MultiplayerSkinSync.PreparePendingSavedRun(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)]);
            MultiplayerSkinSync.OnLoadRunEntering(state: null);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == "other_osty" &&
                    refreshProvidersCount > countBeforeResume,
                "同档继续（即使本机已改成 skinB）必须一次性恢复快照(303=pea)、本体手选(202=__base__)与随从手选(303=other_osty)并刷新提供者。");

            // (4) Full client restart simulation (wipe ALL in-memory active + suspended tables), then resume from disk sidecar!
            MultiplayerSkinSync.OnSaveRun();
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true, refreshRuntimeProviders: false, preserveSuspendedIdentity: null);
            Require(File.Exists(seat101Path), "普通 Detach 不应误删磁盘记录。");
            MultiplayerSkinSync.OnMultiplayerRunStarting(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: true);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == "other_osty",
                "客户端完全重启（内存表全空）后继续同一存档，必须从本席位落盘文件完整恢复三张表。");

            // (5) Different startTime or seed must NOT borrow saved run record; builds fresh snapshots from current local config ("skinB").
            MultiplayerSkinSync.OnRunCleanUp(fakeManager);
            MultiplayerSkinSync.OnMultiplayerRunStarting(diffStartTimeIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: true);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "skinB" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "skinB" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == null,
                "开始时间或种子不同时不得借用旧档记录，必须按当前本机配置重建默认快照。");

            // (6) Package uninstalled -> degrade ONLY the missing entry, keeping other teammates intact!
            var degradedIdentity = MultiplayerSkinSync.TryBuildRunIdentity(1700000555L, "SEED-DEG", 101UL, [101UL, 202UL, 303UL, 404UL])!;
            var teammate404 = PlayerWithId(previewPlayer, 404UL, robot);
            MultiplayerRunAppearanceStore.Save(seat101Path, new MultiplayerRunAppearanceState
            {
                Version = 1,
                RunIdentity = degradedIdentity,
                LocalPlayerId = 101UL,
                BaselineSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["defect"] = "pea" },
                TeammateBodySnapshots =
                [
                    new TeammateBodySnapshotRecord { PlayerId = 202UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "UninstalledPackA" },
                    new TeammateBodySnapshotRecord { PlayerId = 303UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "pea" },
                    new TeammateBodySnapshotRecord { PlayerId = 404UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "pea" }
                ],
                TeammateManualBodies =
                [
                    new TeammateManualBodyRecord { PlayerId = 303UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "UninstalledPackB" },
                    new TeammateManualBodyRecord { PlayerId = 404UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "skinB" }
                ],
                TeammateCompanions =
                [
                    new TeammateCompanionRecord { PlayerId = 303UL, CompanionGroupId = "osty", OptionId = "UninstalledOstyPack" },
                    new TeammateCompanionRecord { PlayerId = 404UL, CompanionGroupId = "osty", OptionId = "other_osty" }
                ]
            });
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true, refreshRuntimeProviders: false, preserveSuspendedIdentity: null);
            liveConfig.Selections["defect"] = "skinB";
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                degradedIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot), (404UL, robot)], isSavedRun: true);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    (string)resolve.Invoke(null, [teammate404.Creature, "defect"])! == "skinB" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == null &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(404UL, "osty") == "other_osty",
                "皮肤包被卸载时必须只降级对应条目（202快照→原版、303手选→回退快照pea、303随从→回退跟随），404 的有效记录必须完好保留。");

            // (7) Enter new StartRunLobby (even after full client restart with empty memory!) -> deletes ONLY seat 101's disk record;
            //     seat 202's disk record stays untouched; re-attaching the SAME StartRunLobby does NOT clear again.
            MultiplayerRunAppearanceStore.Save(seat101Path, new MultiplayerRunAppearanceState
            {
                Version = 1,
                RunIdentity = saveIdentity,
                LocalPlayerId = 101UL,
                BaselineSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["defect"] = "skinB" },
                TeammateBodySnapshots = [new TeammateBodySnapshotRecord { PlayerId = 202UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "skinB" }]
            });
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true, refreshRuntimeProviders: false, preserveSuspendedIdentity: null);
            var firstNewLobby = (StartRunLobby)RuntimeHelpers.GetUninitializedObject(typeof(StartRunLobby));
            AccessTools.Field(typeof(StartRunLobby), "<NetService>k__BackingField").SetValue(firstNewLobby, host);
            MultiplayerSkinSync.AttachToLobby(firstNewLobby);
            Require(!File.Exists(seat101Path) && File.Exists(seat202Path),
                "进入新的 StartRunLobby 必须清理本席位(101)落盘记录，且绝不删除同一 profile 下另一席位(202)的记录。");
            // Re-attaching the same StartRunLobby instance must be a no-op (not re-delete).
            MultiplayerRunAppearanceStore.Save(seat101Path, new MultiplayerRunAppearanceState
            {
                Version = 1,
                RunIdentity = saveIdentity,
                LocalPlayerId = 101UL,
                BaselineSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["defect"] = "skinB" },
                TeammateBodySnapshots = [new TeammateBodySnapshotRecord { PlayerId = 202UL, CharacterId = "DEFECT", GroupId = "defect", OptionId = "skinB" }]
            });
            MultiplayerSkinSync.AttachToLobby(firstNewLobby);
            Require(File.Exists(seat101Path), "重复附接同一个 StartRunLobby 对象不得重复清理记录。");
            MultiplayerRunAppearanceStore.Delete(seat101Path);

            // (8) Full vanilla run start (empty Config.Selections -> empty BaselineSelections) must NOT fall back to live Config.Selections later!
            liveConfig.Selections.Clear();
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                newRunIdentity, host, [(101UL, robot), (202UL, robot)], isSavedRun: false);
            liveConfig.Selections["defect"] = "skinB";
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__",
                "全原版开局冻结空底图后，局内本机切到 skinB 时队友 202 必须保持显式原版，绝不回读活的 Config.Selections。");
            using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(202UL, robot))
            {
                Require(SkinService.GetDisplayedSelection("defect") == "__base__",
                    "全原版开局后，队友 202 的作用域必须稳定返回 __base__ 而不是回读本机 skinB。");
            }

            // (9) MP Save & Quit -> Singleplayer OnEnded/Abandon/CleanUp must NOT delete suspended MP tables or disk seat!
            //     Only ending/abandoning THIS matching multiplayer run or deleting its saved MP run clears it.
            var spManager = (RunManager)RuntimeHelpers.GetUninitializedObject(typeof(RunManager));
            AccessTools.Field(typeof(RunManager), "<IsAbandoned>k__BackingField").SetValue(spManager, true);
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(spManager, [null]);
            liveConfig.Selections["defect"] = "pea";
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: false);
            liveConfig.Selections["defect"] = "skinB";
            Require(MultiplayerSkinSync.TrySetLocalFallbackSkin(remoteRobot.Creature, "defect", "__base__", out _),
                "重测前应可手选队友 202 为 __base__。");
            manualCompanions[(303UL, "osty")] = "other_osty";
            MultiplayerSkinSync.OnSaveRun();
            MultiplayerSkinSync.OnRunCleanUp(fakeManager); // save & quit -> suspended in memory + saved to disk
            AccessTools.Field(typeof(RunManager), "_startTime").SetValue(spManager, 1700009999L);
            AccessTools.Method(sync.Assembly.GetType("STS2SkinChanger.Core.MultiplayerSkinRunEndedPatch", true)!, "Prefix")!
                .Invoke(null, [spManager]);
            MultiplayerSkinSync.OnRunCleanUp(spManager);
            Require(AccessTools.Field(sync, "_suspendedRunIdentity").GetValue(null) as string == saveIdentity &&
                    File.Exists(seat101Path),
                "联机保存退出后经过单机结算/放弃，内存挂起三表与磁盘席位记录均必须完好保留。");

            // Resume original MP run -> recovers all 3 tables (snapshot 303=pea, manual body 202=__base__, manual companion 303=other_osty).
            MultiplayerSkinSync.PreparePendingSavedRun(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)]);
            MultiplayerSkinSync.OnLoadRunEntering(state: null);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == "other_osty",
                "穿过单机结局后再续原联机档，必须完整恢复快照、本体手选与随从手选三张表。");

            // Also verify disk restore path survives after an SP abandon when memory is wiped:
            MultiplayerSkinSync.OnRunCleanUp(fakeManager);
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true, refreshRuntimeProviders: false, preserveSuspendedIdentity: null);
            MultiplayerSkinSync.PreparePendingSavedRun(saveIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)]);
            MultiplayerSkinSync.OnLoadRunEntering(state: null);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "__base__" &&
                    (string)resolve.Invoke(null, [otherRemoteRobot.Creature, "defect"])! == "pea" &&
                    MultiplayerSkinSync.GetTeammateCompanionSelection(303UL, "osty") == "other_osty",
                "单机放弃/结算后重开客户端再续原联机档，也必须能从磁盘完整恢复三张表。");

            // Also test DeleteCurrentMultiplayerRun from main menu:
            //   - Deleting a DIFFERENT run identity leaves seat 101 & seat 202 intact;
            //   - Deleting the MATCHING run identity clears ONLY seat 101's matching disk file and suspended tables, leaving seat 202 untouched!
            MultiplayerSkinSync.OnRunCleanUp(fakeManager);
            MultiplayerRunAppearanceStore.Save(seat202Path, seat202Record);
            MultiplayerSkinSync.LocalPlayerIdResolverForTests = _ => 101UL;
            SerializableRun? fakeSavedRun = null;
            MultiplayerSkinSync.SavedMultiplayerRunReaderForTests = _ => fakeSavedRun;

            fakeSavedRun = new SerializableRun
            {
                StartTime = 1700000777L,
                PlatformType = PlatformType.Steam,
                SerializableRng = new SerializableRunRngSet { Seed = "SEED-OTHER" },
                Players =
                [
                    new SerializablePlayer { NetId = 101UL },
                    new SerializablePlayer { NetId = 202UL },
                    new SerializablePlayer { NetId = 303UL }
                ]
            };
            var deletePatchType = sync.Assembly.GetType("STS2SkinChanger.Core.MultiplayerSkinDeleteSavedRunPatch", true)!;
            var deletePatchPrefix = AccessTools.DeclaredMethod(deletePatchType, "Prefix")!;
            var deletePatchPostfix = AccessTools.DeclaredMethod(deletePatchType, "Postfix")!;
            // Runs the patch around a simulated game delete; deleteSucceeds=false keeps the save readable.
            void RunDeletePatch(bool deleteSucceeds)
            {
                object?[] prefixArgs = [null, null];
                deletePatchPrefix.Invoke(null, prefixArgs);
                if (deleteSucceeds)
                {
                    fakeSavedRun = null;
                }

                deletePatchPostfix.Invoke(null, [null, prefixArgs[1]]);
            }

            RunDeletePatch(deleteSucceeds: true);
            Require(File.Exists(seat101Path) && File.Exists(seat202Path) &&
                    AccessTools.Field(sync, "_suspendedRunIdentity").GetValue(null) as string == saveIdentity,
                "主菜单删除另一局的联机存档时，不得误删本席位(101)旧档的挂起记录或磁盘记录。");

            fakeSavedRun = new SerializableRun
            {
                StartTime = 1700000123L,
                PlatformType = PlatformType.Steam,
                SerializableRng = new SerializableRunRngSet { Seed = "SEED-A" },
                Players =
                [
                    new SerializablePlayer { NetId = 101UL },
                    new SerializablePlayer { NetId = 202UL },
                    new SerializablePlayer { NetId = 303UL }
                ]
            };
            var matchingSavedRun = fakeSavedRun;
            RunDeletePatch(deleteSucceeds: false);
            Require(File.Exists(seat101Path) && File.Exists(seat202Path) &&
                    AccessTools.Field(sync, "_suspendedRunIdentity").GetValue(null) as string == saveIdentity,
                "游戏删除匹配的联机存档失败、存档仍可续玩时，不得提前清掉本席位(101)的挂起表与磁盘记录。");

            fakeSavedRun = matchingSavedRun;
            RunDeletePatch(deleteSucceeds: true);
            Require(!File.Exists(seat101Path) && File.Exists(seat202Path) &&
                    AccessTools.Field(sync, "_suspendedRunIdentity").GetValue(null) == null,
                "从联机菜单直接删除已保存的匹配联机档时，必须清理本席位(101)匹配的挂起表与磁盘记录，且不影响同一 profile 的 202 席位。");
            MultiplayerRunAppearanceStore.Delete(seat202Path);

            // (10) Active MP RunEnded -> deletes matching seat record without deleting other identities/seats.
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                newRunIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: false);
            Require(MultiplayerSkinSync.TrySetLocalFallbackSkin(remoteRobot.Creature, "defect", "pea", out _),
                "新局中应可手选队友外观。");
            MultiplayerSkinSync.OnSaveRun();
            Require(File.Exists(seat101Path), "存档后本席位落盘文件应存在。");

            var mpEndState = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
            var rngType = AccessTools.Property(typeof(RunState), "Rng")!.PropertyType;
            var mpRng = RuntimeHelpers.GetUninitializedObject(rngType);
            AccessTools.Field(rngType, "<StringSeed>k__BackingField").SetValue(mpRng, "SEED-B");
            AccessTools.Field(typeof(RunState), "<Rng>k__BackingField").SetValue(mpEndState, mpRng);
            AccessTools.Field(typeof(RunState), "_players").SetValue(mpEndState, new List<Player>
            {
                localRobot, remoteRobot, otherRemoteRobot
            });
            var mpEndManager = (RunManager)RuntimeHelpers.GetUninitializedObject(typeof(RunManager));
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(mpEndManager, [host]);
            AccessTools.Field(typeof(RunManager), "_startTime").SetValue(mpEndManager, 1700000999L);
            AccessTools.Field(typeof(RunManager), "<State>k__BackingField").SetValue(mpEndManager, mpEndState);

            // Wrong identity ending on this manager must NOT delete newRunIdentity's disk record!
            AccessTools.Field(typeof(RunManager), "_startTime").SetValue(mpEndManager, 1700000888L);
            MultiplayerSkinSync.OnRunEndedOrAbandoned(mpEndManager);
            Require(File.Exists(seat101Path), "身份不匹配的 RunEnded 不得误删当前存档的席位记录。");

            // Matching MP RunEnded -> deletes seat 101 record and prevents resume restoration.
            AccessTools.Field(typeof(RunManager), "_startTime").SetValue(mpEndManager, 1700000999L);
            MultiplayerSkinSync.OnRunEndedOrAbandoned(mpEndManager);
            MultiplayerSkinSync.OnRunCleanUp(fakeManager);
            Require(!File.Exists(seat101Path), "匹配本局与席位的联机对局结局或放弃后必须清理本席位落盘记录。");
            MultiplayerSkinSync.OnMultiplayerRunStarting(newRunIdentity, host, [(101UL, robot), (202UL, robot), (303UL, robot)], isSavedRun: true);
            Require((string)resolve.Invoke(null, [remoteRobot.Creature, "defect"])! == "skinB",
                "对局结局或放弃清理后，不得再恢复该局队友手选。");

            // Verify all RunManager / NGame / SaveManager / LoadRunLobby lifecycle patch classes exist.
            Require(Type("Core.MultiplayerSkinNewRunBindingPatch") != null &&
                    Type("Core.MultiplayerSkinSavedRunBindingPatch") != null &&
                    Type("Core.MultiplayerSkinLoadRunBindingPatch") != null &&
                    Type("Core.MultiplayerSkinRunSavePatch") != null &&
                    Type("Core.MultiplayerSkinLoadLobbyCleanupPatch") != null &&
                    Type("Core.MultiplayerSkinRunEndedPatch") != null &&
                    Type("Core.MultiplayerSkinDeleteSavedRunPatch") != null &&
                    Type("Core.MultiplayerSkinRunCleanupPatch") != null,
                "必须挂接新局、异步读档、LoadRun 恢复、SaveRun 落盘、LoadRunLobby 清理、结局/放弃、菜单删档与清理全部生命周期补丁。");
            _refreshProviderCounter = null;

            // AttachToRun binds transport, queues HUD icon refresh, and emits ZERO packets.
            _localPlayer = localRobot;
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(RunManager.Instance, [host]);
            AccessTools.Field(sync, "_inRun").SetValue(null, false);
            transport.Messages.Clear();
            pendingIcons.Clear();
            MultiplayerSkinSync.AttachToRun();
            Require(transport.Messages.Count == 0 && pendingIcons.Contains(101UL) && pendingIcons.Contains(202UL),
                "进入对局只绑定本机会话并排队刷新头像，不得发送任何同步消息。");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            configProperty.SetValue(null, previousConfig);
            catalogProperty.SetValue(null, previousCatalog);
            configLoaded.SetValue(null, wasLoaded);
            foreach (var (name, value) in previous) AccessTools.Field(sync, name).SetValue(null, value);
            for (var i = 0; i < stateCollections.Length; i++)
            {
                var collection = stateCollections[i];
                collection.GetType().GetMethod("Clear")!.Invoke(collection, null);
                foreach (var item in oldCollectionItems[i])
                {
                    if (collection is IDictionary dictionary)
                    {
                        var key = item.GetType().GetProperty("Key")!.GetValue(item)!;
                        dictionary.Add(key, item.GetType().GetProperty("Value")!.GetValue(item));
                    }
                    else collection.GetType().GetMethod("Add")!.Invoke(collection, [item]);
                }
            }
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = previousRecordPathResolver;
            MultiplayerSkinSync.SavedMultiplayerRunReaderForTests = null;
            MultiplayerSkinSync.LocalPlayerIdResolverForTests = null;
            try { if (Directory.Exists(tempRecordDir)) Directory.Delete(tempRecordDir, recursive: true); } catch { }
            AccessTools.PropertySetter(typeof(RunManager), "NetService").Invoke(RunManager.Instance, [runNetService]);
            CharacterAppearanceRuntime.ClearAllPendingCombatRetryCreatures();
            _ownsOstySummonBody = false;
            RebuiltCreatures.Clear();
            _localPlayer = null;
            RunPlayers.Clear();
        }
        Console.WriteLine("Multiplayer appearance identity passed: local-only display, nested scope masking, teammate refresh, manual overrides and zero network sends.");
    }

    private static T Character<T>(string id) where T : CharacterModel
    {
        var character = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(character, new ModelId("CHARACTER", id));
        return character;
    }

    private static Player PlayerWithId(Player template, ulong id, CharacterModel? character = null)
    {
        var constructor = typeof(Player).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(c => c.GetParameters().Length == 15);
        character ??= template.Character;
        return (Player)constructor.Invoke([character, id, character.StartingHp, character.StartingHp,
            character.MaxEnergy, 0, 0, character.BaseOrbSlotCount, new RelicGrabBag(), null, null, null, null, null, null]);
    }

    private static object CreateCatalog(Assembly assembly, Type catalogType)
    {
        var catalog = RuntimeHelpers.GetUninitializedObject(catalogType);
        var groupType = assembly.GetType("STS2SkinChanger.Catalog.SkinGroup", true)!;
        var optionType = assembly.GetType("STS2SkinChanger.Catalog.SkinOption", true)!;
        var groups = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType))!;
        foreach (var (id, optionIds) in new[]
                 {
                     ("ironclad", new[] { "__base__" }),
                     ("defect", new[] { "pea", "skinB" }),
                     ("necrobinder", new[] { "knight" }),
                     ("osty", new[] { "__base__", "other_osty" })
                 })
        {
            var group = Activator.CreateInstance(groupType, [id, id])!;
            var constructor = optionType.GetConstructors().Single(c => c.GetParameters().Length > 2);
            foreach (var optionId in optionIds)
            {
                var args = constructor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue :
                    p.ParameterType.IsGenericType ? Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(p.ParameterType.GenericTypeArguments)) : null).ToArray();
                args[0] = optionId; args[1] = optionId;
                args[3] = true;
                ((IList)groupType.GetProperty("Options")!.GetValue(group)!).Add(constructor.Invoke(args));
            }
            groups.Add(group);
        }
        AccessTools.Field(catalogType, "_groups").SetValue(catalog, groups);
        AccessTools.Field(catalogType, "_characterAppearanceGroupIds").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ironclad", "defect" });
        AccessTools.Field(catalogType, "_fullRuntimeProviders").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "pea", "skinB" });
        AccessTools.Field(catalogType, "_fullRuntimeProviderGroups").SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["pea"] = ["defect"],
            ["skinB"] = ["defect"]
        });
        foreach (var setField in new[]
        {
            "_directCharacterRuntimeProviders", "_scopedMonsterRuntimeProviders", "_interactiveRuntimeProviders",
            "_instanceAnimationProviders", "_managedGodotScriptProviders", "_cosmeticLocalizationProviders",
            "_cosmeticLocalizationPaths"
        })
        {
            AccessTools.Field(catalogType, setField)?.SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }
        foreach (var field in catalogType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (field.GetValue(catalog) == null && field.FieldType.IsGenericType &&
                field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                field.SetValue(catalog, Activator.CreateInstance(field.FieldType));
            }
        }
        return catalog;
    }

    private static T FakeGodot<T>() where T : GodotObject
    {
        var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}

public class AppearanceHostProxy : DispatchProxy
{
    public List<object> Messages { get; } = [];
    public int RegisterCount { get; private set; }
    public int UnregisterCount { get; private set; }
    public Action<NetErrorInfo>? DisconnectedHandler { get; private set; }
    public bool ThrowOnSend { get; set; }

    public void RaiseDisconnected() => DisconnectedHandler?.Invoke(default);

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_Type": return NetGameType.Host;
            case "get_NetId": return 101UL;
            case "get_IsConnected": return true;
            case "RegisterMessageHandler":
                RegisterCount++;
                return null;
            case "UnregisterMessageHandler":
                UnregisterCount++;
                return null;
            case "add_Disconnected":
                DisconnectedHandler = (Action<NetErrorInfo>?)Delegate.Combine(DisconnectedHandler, (Delegate?)args![0]);
                return null;
            case "remove_Disconnected":
                DisconnectedHandler = (Action<NetErrorInfo>?)Delegate.Remove(DisconnectedHandler, (Delegate?)args![0]);
                return null;
            case "SendMessage":
                if (ThrowOnSend) throw new IOException("Test transport unavailable");
                Messages.Add(args![0]!);
                return null;
            default:
                return method.ReturnType == typeof(void) ? null :
                    method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }
}
