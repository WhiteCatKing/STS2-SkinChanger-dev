using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

public static class RunLoadReadinessAndPortraitTests
{
    private static Texture2D _authorATex = null!;
    private static Texture2D _authorAOutline = null!;
    private static Texture2D _authorBTex = null!;
    private static Texture2D _vanillaTex = null!;
    private static Texture2D _vanillaOutline = null!;
    private static bool _authorAPostfixSawRunOriginalTrue;
    private static bool _authorAPostfixCalled;

    internal static void Run()
    {
        TestAsyncPendingSavedSetupAndRunLoadReadiness();
        TestUnifiedTeammatePortraitsAndVersionedLock();
        TestExternalNativePortraitProviderRegistry();
        Console.WriteLine("Run load readiness and teammate portrait tests passed.");
    }

    private static void TestAsyncPendingSavedSetupAndRunLoadReadiness()
    {
        var harmony = new Harmony("sc.tests.run-load-readiness");
        var previousConfig = AccessTools.Property(typeof(SkinService), "Config").GetValue(null);
        var previousCatalog = AccessTools.Property(typeof(SkinService), "Catalog").GetValue(null);
        var configLoadedField = AccessTools.Field(typeof(SkinService), "_configLoaded");
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var previousMountedOwners = new Dictionary<string, OverlayOwner>(
            (Dictionary<string, OverlayOwner>)AccessTools.Field(typeof(SkinService), "MountedOverlayOwners").GetValue(null)!,
            StringComparer.OrdinalIgnoreCase);
        var mountedOwners = (Dictionary<string, OverlayOwner>)AccessTools.Field(typeof(SkinService), "MountedOverlayOwners").GetValue(null)!;
        var previousActiveRuntimes = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in GetActiveProviderRuntimesDictionary())
        {
            previousActiveRuntimes[(string)entry.Key] = entry.Value!;
        }
        var previousMountOverride = SkinService.MountOverlayOverrideForTests;
        var previousActivateOverride = SkinService.ActivateProviderOverrideForTests;
        var previousDiagnosticSink = SkinService.RunReadinessDiagnosticSinkForTests;
        var previousLoadRunNetResolver = MultiplayerSkinSync.LoadRunNetServiceResolverForTests;
        var tempDir = Path.Combine(Path.GetTempPath(), $"sts2sc-readiness-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        PckArchive? gameArchive = null;
        PckArchive? skinArchive = null;

        var logs = new List<string>();
        var allModLogs = new List<string>();
        SkinService.RunReadinessDiagnosticSinkForTests = logs.Add;

        var activatedProviders = new List<string>();
        SkinService.ActivateProviderOverrideForTests = providerId =>
        {
            activatedProviders.Add(providerId);
            RegisterDummyActiveProvider(providerId);
            return true;
        };

        var mountedRepairs = new List<string[]>();
        SkinService.MountOverlayOverrideForTests = (groups, files) =>
        {
            mountedRepairs.Add(groups.OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToArray());
            return files.Count;
        };

        try
        {
            ResetMultiplayerSyncState();
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(SaveManager), nameof(SaveManager.Instance)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoSaveStub)));
            harmony.Patch(
                AccessTools.Method(typeof(MultiplayerRunAppearanceStore), nameof(MultiplayerRunAppearanceStore.TryResolveRecordPath)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoRecordPathStub)));
            harmony.Patch(
                AccessTools.Method(typeof(SkinService), nameof(SkinService.RefreshSessionRuntimeProviders)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoOpVoidStub)));
            PatchModLog(harmony, modLogs: allModLogs);

            const string necroScene = "res://scenes/creature_visuals/necrobinder.tscn";
            var gamePckPath = Path.Combine(tempDir, "game_base.pck");
            var skinPckPath = Path.Combine(tempDir, "LocalSkinB.pck");
            PckArchive.Write(gamePckPath, new Dictionary<string, byte[]> { ["res://dummy.txt"] = "ok"u8.ToArray() });
            PckArchive.Write(skinPckPath, new Dictionary<string, byte[]> { [necroScene] = "[gd_scene format=3]\n"u8.ToArray() });
            gameArchive = PckArchive.Open(gamePckPath);
            skinArchive = PckArchive.Open(skinPckPath);

            var service = CreateMultiplayerNetService(1001UL);
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = () => service;

            var catalog = CreateCatalog(
                gameArchive,
                ("necrobinder", ["LocalSkinB", "TeammateSkinC"]),
                ("ironclad", ["WarriorPack"]),
                ("slime_monster", ["UnrelatedMonsterProvider"]));
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, catalog);

            var config = new SkinConfig();
            config.Selections["necrobinder"] = "LocalSkinB";
            config.Selections["ironclad"] = "__base__";
            config.Selections["slime_monster"] = "UnrelatedMonsterProvider";
            AccessTools.Property(typeof(SkinService), "Config").SetValue(null, config);
            configLoadedField.SetValue(null, true);

            // Seed expected canonical asset for necrobinder/LocalSkinB and ironclad/WarriorPack
            var expectedNecroFile = new ResourceFile(skinArchive, necroScene);
            SetOptionAsset(catalog, "necrobinder", "LocalSkinB", necroScene, expectedNecroFile);
            MarkOptionAsRuntimeProvider(catalog, "necrobinder", "LocalSkinB");
            MarkOptionAsRuntimeProvider(catalog, "necrobinder", "TeammateSkinC");
            MarkOptionAsRuntimeProvider(catalog, "slime_monster", "UnrelatedMonsterProvider");

            var necroModel = FakeCharacter<Necrobinder>("NECROBINDER");
            var runState = CreateRunState("SEED-READINESS-01", (1001UL, necroModel), (2002UL, necroModel));
            const long startTime = 1733500100L;
            var runId = MultiplayerSkinSync.TryBuildRunIdentity(startTime, "SEED-READINESS-01", 1001UL, [1001UL, 2002UL])!;

            // Suspend a prior MP run record with teammate manual skin C before exiting, then verify async
            // pending Task does NOT consume suspended state until NGame.LoadRun Prefix enters.
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                runId,
                service,
                [(1001UL, necroModel), (2002UL, necroModel)],
                isSavedRun: false);
            SetTeammateManualSelection(2002UL, "NECROBINDER", "necrobinder", "TeammateSkinC");
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: false, preserveSuspendedIdentity: runId);

            // Simulate pending saved setup Task (still incomplete / waiting) + SavedRunBinding postfix with faulted vs pending:
            var pendingTcs = new TaskCompletionSource<bool>();
            var savedPatch = typeof(MultiplayerSkinSync).Assembly.GetType("STS2SkinChanger.Core.MultiplayerSkinSavedRunBindingPatch")!;
            var runManager = (RunManager)RuntimeHelpers.GetUninitializedObject(typeof(RunManager));
            AccessTools.Field(typeof(RunManager), "_startTime")?.SetValue(runManager, startTime);
            AccessTools.Property(typeof(RunManager), "NetService")?.SetValue(runManager, service);
            _runManagerStub = runManager;
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(RunManager), nameof(RunManager.Instance)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetRunManagerStub)));
            var lobby = CreateLoadRunLobby(service, startTime);
            AccessTools.Method(savedPatch, "Postfix")!.Invoke(null, [runManager, runState, new object[] { lobby }, pendingTcs.Task]);

            // Before LoadRun enters: suspended tables MUST still hold teammate state and no LoadRun readiness log emitted yet.
            Require(logs.All(line => !line.Contains("loadPath=MultiplayerLoadRun", StringComparison.Ordinal)),
                "Saved setup postfix prematurely ran LoadRun readiness before NGame.LoadRun entered.");
            var suspendedField = AccessTools.Field(typeof(MultiplayerSkinSync), "_suspendedRunIdentity")!;
            Require(string.Equals(suspendedField.GetValue(null) as string, runId, StringComparison.Ordinal),
                "Pending SetUpSavedMultiplayer consumed _suspendedRunIdentity early.");

            // Case A: mismatched owner in MountedOverlayOwners for necrobinder, complete setup then enter LoadRun!
            // Ensure run-character providers start inactive while unrelated monster provider is also selected & inactive.
            GetActiveProviderRuntimesDictionary().Clear();
            pendingTcs.SetResult(true);
            mountedOwners.Clear();
            mountedOwners[necroScene] = new OverlayOwner("C:/fake/WrongOldPack.pck", necroScene);
            logs.Clear();
            mountedRepairs.Clear();
            activatedProviders.Clear();

            MultiplayerSkinSync.OnLoadRunEntering(runState);

            Require(mountedRepairs.Count == 1,
                $"Expected exact 1 selective repair, saw {mountedRepairs.Count}. Readiness: [{string.Join(" | ", logs)}], ModLog: [{string.Join(" | ", allModLogs)}]");
            Require(mountedRepairs[0].SequenceEqual(["necrobinder"]),
                $"Expected only [necrobinder] repaired, saw [{string.Join(",", mountedRepairs[0])}].");
            Require(activatedProviders.Contains("LocalSkinB", StringComparer.OrdinalIgnoreCase) &&
                    activatedProviders.Contains("TeammateSkinC", StringComparer.OrdinalIgnoreCase),
                $"Expected narrow activation of LocalSkinB and TeammateSkinC, got [{string.Join(",", activatedProviders)}].");
            Require(!activatedProviders.Contains("UnrelatedMonsterProvider", StringComparer.OrdinalIgnoreCase),
                $"Run-load readiness must NOT synchronously activate unrelated monster/ancient/card providers: [{string.Join(",", activatedProviders)}].");
            Require(logs.Count == 1, $"Expected 1 readiness log for local player, saw {logs.Count}.");
            var mpLog = logs[0];
            foreach (var requiredToken in new[]
            {
                $"pid={System.Environment.ProcessId}",
                "localNetId=1001",
                "character=NECROBINDER",
                "group=necrobinder",
                "runId=",
                "loadPath=MultiplayerLoadRun",
                "rawOption=LocalSkinB",
                "effectiveOption=LocalSkinB",
                "behaviorProvider=LocalSkinB",
                "behaviorActive=True",
                "mountedSource=LocalSkinB.pck",
                $"mismatchedPaths={necroScene}",
                "repairedGroups=necrobinder",
                "fallback=False",
                "fallbackReason=none",
                "branch=Ready"
            })
            {
                Require(mpLog.Contains(requiredToken, StringComparison.Ordinal),
                    $"Readiness log missing token '{requiredToken}': {mpLog}");
            }

            // Re-entering OnLoadRunEntering with identical run epoch/state must stay idempotent.
            MultiplayerSkinSync.OnLoadRunEntering(runState);
            Require(logs.Count == 1 && mountedRepairs.Count == 1,
                "Duplicate OnLoadRunEntering call should be idempotent for same run entry.");

            // Verify restored teammate manual selection remained intact after LoadRun readiness.
            var restoredTeammateSelection =
                MultiplayerSkinSync.ResolveRemoteVisualSelection(2002UL, "NECROBINDER", "necrobinder");
            Require(
                string.Equals(restoredTeammateSelection, "TeammateSkinC", StringComparison.OrdinalIgnoreCase),
                $"LoadRun lost restored teammate manual selection (got '{restoredTeammateSelection}'). ModLogs: {string.Join(" | ", allModLogs)}");

            // Case B: Singleplayer LoadRun must NOT consume suspended MP state, and when paths/behaviors
            // are already ready it emits diagnostic logs only without mounting or activating anything.
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: false, preserveSuspendedIdentity: runId);
            AccessTools.Method(savedPatch, "Postfix")!.Invoke(null, [runManager, runState, new object[] { lobby }, Task.CompletedTask]);
            var singleplayerService = CreateMultiplayerNetService(1001UL, NetGameType.Singleplayer);
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = () => singleplayerService;
            mountedOwners[necroScene] = new OverlayOwner(skinArchive.Path, necroScene);
            logs.Clear();
            mountedRepairs.Clear();
            activatedProviders.Clear();

            MultiplayerSkinSync.OnLoadRunEntering(runState);
            Require(string.Equals(suspendedField.GetValue(null) as string, runId, StringComparison.Ordinal),
                "Singleplayer OnLoadRunEntering must preserve _suspendedRunIdentity.");
            Require(mountedRepairs.Count == 0 && activatedProviders.Count == 0,
                $"Expected diagnostic-only SingleplayerLoadRun when already ready, saw repairs={mountedRepairs.Count}, activated={activatedProviders.Count}.");
            Require(logs.Count == 1 && logs[0].Contains("loadPath=SingleplayerLoadRun", StringComparison.Ordinal) &&
                    logs[0].Contains("branch=Ready", StringComparison.Ordinal),
                $"Expected SingleplayerLoadRun Ready log, got: {string.Join(" | ", logs)}");

            // Case C: Zero-manual-selection local readiness & diagnostic branches:
            // C1: MountedOwnerMismatch when mount override leaves owner wrong
            SkinService.MountOverlayOverrideForTests = (_, _) => -1;
            mountedOwners[necroScene] = new OverlayOwner("C:/fake/StillWrong.pck", necroScene);
            var mismatchRes = SkinService.EnsureRunCharacterResourcesReady(
                [("NECROBINDER", "necrobinder")],
                runId,
                1001UL,
                "MultiplayerNewRun");
            Require(mismatchRes.Count == 1 && mismatchRes[0].Branch == "MountedOwnerMismatch" && mismatchRes[0].Fallback,
                "Expected MountedOwnerMismatch branch when repaired mount still mismatches.");

            // C2: ProviderNotReady when runtime provider behavior is not active and override refuses activation
            SkinService.MountOverlayOverrideForTests = (_, files) => files.Count;
            SkinService.ActivateProviderOverrideForTests = _ => false;
            GetActiveProviderRuntimesDictionary().Remove("LocalSkinB");
            var providerNotReadyRes = SkinService.EnsureRunCharacterResourcesReady(
                [("NECROBINDER", "necrobinder")],
                runId,
                1001UL,
                "MultiplayerLoadRun");
            Require(providerNotReadyRes.Count == 1 &&
                    providerNotReadyRes[0].Branch == "ProviderNotReady" &&
                    providerNotReadyRes[0].Fallback &&
                    !providerNotReadyRes[0].BehaviorActive,
                "Expected ProviderNotReady branch when active behavior runtime is absent.");

            // C3: SelectionVanilla when raw config specifies an unavailable/unknown non-base option
            config.Selections["necrobinder"] = "MissingVanillaDowngrade";
            var vanillaBranchRes = SkinService.EnsureRunCharacterResourcesReady(
                [("NECROBINDER", "necrobinder")],
                runId,
                1001UL,
                "MultiplayerLoadRun");
            Require(vanillaBranchRes.Count == 1 &&
                    vanillaBranchRes[0].Branch == "SelectionVanilla" &&
                    vanillaBranchRes[0].Fallback &&
                    vanillaBranchRes[0].RawOption == "MissingVanillaDowngrade" &&
                    vanillaBranchRes[0].EffectiveOption == SkinCatalog.BaseOptionId,
                "Expected SelectionVanilla branch when effective selection degraded to __base__.");
        }
        finally
        {
            _localUnscopedIcon = null;
            _localUnscopedOutline = null;
            _runManagerStub = null;
            _capturedModLogs = null;
            harmony.UnpatchAll(harmony.Id);
            skinArchive?.Dispose();
            gameArchive?.Dispose();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            SkinService.MountOverlayOverrideForTests = previousMountOverride;
            SkinService.ActivateProviderOverrideForTests = previousActivateOverride;
            SkinService.RunReadinessDiagnosticSinkForTests = previousDiagnosticSink;
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = previousLoadRunNetResolver;
            AccessTools.Property(typeof(SkinService), "Config").SetValue(null, previousConfig);
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            mountedOwners.Clear();
            foreach (var pair in previousMountedOwners) mountedOwners[pair.Key] = pair.Value;
            var activeRuntimes = GetActiveProviderRuntimesDictionary();
            activeRuntimes.Clear();
            foreach (var pair in previousActiveRuntimes) activeRuntimes[pair.Key] = pair.Value;
            ResetMultiplayerSyncState();
        }
    }

    private static void TestUnifiedTeammatePortraitsAndVersionedLock()
    {
        var harmony = new Harmony("sc.tests.teammate-portraits");
        var portraitLockHarmony = new Harmony("sc.tests.manual-portrait-lock");
        var previousBaseLoader = SkinService.TryLoadBaseCharacterIconResourceForTests;
        var previousAssemblyResolver = ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests;

        try
        {
            _authorATex = FakeGodot<Texture2D>();
            _authorAOutline = FakeGodot<Texture2D>();
            _authorBTex = FakeGodot<Texture2D>();
            _vanillaTex = FakeGodot<Texture2D>();
            _vanillaOutline = FakeGodot<Texture2D>();
            var rogueTex = FakeGodot<Texture2D>();
            _authorAPostfixSawRunOriginalTrue = true;
            _authorAPostfixCalled = false;

            harmony.Patch(
                AccessTools.PropertyGetter(typeof(SaveManager), nameof(SaveManager.Instance)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoSaveStub)));
            harmony.Patch(
                AccessTools.Method(typeof(MultiplayerRunAppearanceStore), nameof(MultiplayerRunAppearanceStore.TryResolveRecordPath)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoRecordPathStub)));
            var portraitModLogs = new List<string>();
            PatchModLog(harmony, portraitModLogs);
            harmony.Patch(
                AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(IsInstanceValidStub)));

            var textureAssignmentStore = new Dictionary<TextureRect, Texture2D?>();
            portraitLockHarmony.CreateClassProcessor(typeof(ManualTeammatePortrait)).Patch();
            harmony.Patch(
                AccessTools.Method(typeof(TextureRect), nameof(TextureRect.SetTexture), [typeof(Texture2D)]),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(SetTextureStub))
                {
                    priority = Priority.Last,
                    after = [portraitLockHarmony.Id]
                });
            harmony.Patch(
                AccessTools.Method(typeof(TextureRect), nameof(TextureRect.GetTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetTextureStub)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetCharacterIconTextureStub)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconOutlineTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetCharacterIconOutlineTextureStub)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetNodeNameStub)));
            harmony.Patch(
                AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(StringNameToStringStub)));

            _textureStore = textureAssignmentStore;

            var asmA = BuildFakeAuthorAssembly(
                "FakeAuthorA.PortraitMod",
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(AuthorAIconPrefix), BindingFlags.Static | BindingFlags.Public)!,
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(AuthorAIconPostfix), BindingFlags.Static | BindingFlags.Public)!,
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(AuthorAOutlinePostfix), BindingFlags.Static | BindingFlags.Public)!,
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(InvalidInitPrefixStub), BindingFlags.Static | BindingFlags.Public)!);
            var asmB = BuildFakeAuthorAssembly(
                "FakeAuthorB.PortraitMod",
                prefixMethod: null,
                postfixMethod: typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(AuthorBIconPostfix), BindingFlags.Static | BindingFlags.Public)!,
                outlinePostfixMethod: null,
                initPrefixMethod: null);

            // Contract discovery assertions: Prefix + Postfix + Outline discovered, NCharacterSelectButton.Init Prefix rejected.
            var contractsA = CharacterStripPortraits.ReadContracts(asmA);
            Require(contractsA.Any(c => c.IsPrefix && c.Target.Name == "get_IconTexture"),
                "AuthorA bool Prefix on get_IconTexture was not discovered.");
            Require(contractsA.Any(c => !c.IsPrefix && c.Target.Name == "get_IconOutlineTexture"),
                "AuthorA Postfix on get_IconOutlineTexture was not discovered.");
            Require(!contractsA.Any(c => c.Target.Name == "Init"),
                "NCharacterSelectButton.Init Prefix must be rejected by ReadTypeContracts.");

            var necro = FakeCharacter<Necrobinder>("NECROBINDER");
            var replayedA = CharacterStripPortraits.ReplayRunIcon(asmA, necro, _vanillaTex);
            Require(ReferenceEquals(replayedA, _authorATex), "ReplayRunIcon did not return AuthorA Prefix texture.");
            Require(_authorAPostfixCalled && !_authorAPostfixSawRunOriginalTrue,
                "AuthorA bool Prefix short-circuit did not propagate __runOriginal=false to Postfix.");
            Require(ReferenceEquals(CharacterStripPortraits.ReplayRunIconOutline(asmA, necro, _vanillaOutline), _authorAOutline),
                "ReplayRunIconOutline did not return AuthorA outline texture.");

            // Multi-player isolation: local=2002 (AuthorB), teammate=1001 (AuthorA -> AuthorB -> __base__ -> AuthorA)
            ResetMultiplayerSyncState();
            var service = CreateMultiplayerNetService(2002UL);
            SkinService.TryLoadBaseCharacterIconResourceForTests = (_, path) =>
                path.Contains("outline", StringComparison.OrdinalIgnoreCase) ? _vanillaOutline : _vanillaTex;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = providerId => providerId switch
            {
                "AuthorA" => asmA,
                "AuthorB" => asmB,
                _ => null
            };

            var runId = MultiplayerSkinSync.TryBuildRunIdentity(1733500200L, "SEED-PORTRAIT-01", 2002UL, [1001UL, 2002UL])!;
            MultiplayerSkinSync.OnMultiplayerRunStarting(
                runId,
                service,
                [(1001UL, necro), (2002UL, necro)],
                isSavedRun: false);
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorA");

            // 1. AuthorA for teammate 1001 -> texA & outlineA
            var resIconA = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            var resOutlineA = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIconOutline);
            Require(ReferenceEquals(resIconA.Texture, _authorATex) && resIconA.ConfirmedOwnership && resIconA.Source == "provider_callback",
                $"Expected confirmed AuthorA icon, got source={resIconA.Source}.");
            Require(ReferenceEquals(resOutlineA.Texture, _authorAOutline) && resOutlineA.ConfirmedOwnership && resOutlineA.Source == "provider_callback",
                $"Expected confirmed AuthorA outline, got source={resOutlineA.Source}.");

            var hudIcon = FakeGodot<TextureRect>();
            ManualTeammatePortrait.Set(hudIcon, 1001UL, resIconA.Texture, resIconA.ConfirmedOwnership, resIconA.Source);
            Require(ReferenceEquals(hudIcon.Texture, _authorATex), "HUD icon did not receive AuthorA texture.");
            hudIcon.Texture = rogueTex;
            Require(ReferenceEquals(hudIcon.Texture, _authorATex), "ManualTeammatePortrait failed to block rogue overwrite at version A.");
            Require(portraitModLogs.Any(m => m.Contains("[队友头像锁定] 已拦截覆盖：", StringComparison.Ordinal) &&
                                             m.Contains("playerNetId=1001", StringComparison.Ordinal)),
                "Expected [队友头像锁定] log on rogue overwrite.");

            // 2. Switch 1001 -> AuthorB (has no outline patch! must fall back to verified_vanilla UNCONFIRMED, NEVER outlineA)
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorB");
            var resIconB = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            var resOutlineB = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIconOutline);
            Require(ReferenceEquals(resIconB.Texture, _authorBTex) && resIconB.ConfirmedOwnership,
                "Expected confirmed AuthorB icon after A -> B switch.");
            Require(ReferenceEquals(resOutlineB.Texture, _vanillaOutline) && !resOutlineB.ConfirmedOwnership && resOutlineB.Source == "verified_vanilla",
                $"AuthorB missing outline must resolve unconfirmed verified_vanilla, got confirmed={resOutlineB.ConfirmedOwnership} source={resOutlineB.Source}.");

            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudIcon, 1001UL, resIconB);
            Require(ReferenceEquals(hudIcon.Texture, _authorBTex), "Lock did not update from A -> B.");
            hudIcon.Texture = _authorATex;
            Require(ReferenceEquals(hudIcon.Texture, _authorBTex), "Lock at B failed to block old A texture.");

            // 3. Switch 1001 -> __base__ -> must update lock to verified vanilla and block B overwrite
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", SkinCatalog.BaseOptionId);
            var resIconBase = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resIconBase.Texture, _vanillaTex) && resIconBase.ConfirmedOwnership && resIconBase.Source == "explicit_base_vanilla",
                $"Expected explicit_base_vanilla at __base__, got {resIconBase.Source}.");
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudIcon, 1001UL, resIconBase);
            Require(ReferenceEquals(hudIcon.Texture, _vanillaTex), "Lock did not update from B -> __base__.");
            hudIcon.Texture = _authorBTex;
            Require(ReferenceEquals(hudIcon.Texture, _vanillaTex), "Lock at __base__ failed to block stale AuthorB write.");

            // 4. Switch 1001 -> AuthorA again -> lock updates back to AuthorA
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorA");
            var resIconA2 = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudIcon, 1001UL, resIconA2);
            Require(ReferenceEquals(hudIcon.Texture, _authorATex), "Lock did not update from __base__ -> A.");
            hudIcon.Texture = _vanillaTex;
            Require(ReferenceEquals(hudIcon.Texture, _authorATex), "Lock at A2 failed to block vanilla write.");

            // 5. Switch manual override from locked AuthorA -> AuthorDirect (no getter callbacks, no PCK icon):
            // stale AuthorA lock is cleared and verified_vanilla is applied UNLOCKED, so direct author writes work and are preserved.
            var directAuthorTex = FakeGodot<Texture2D>();
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorDirect");
            var resDirectManual = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(resDirectManual.Texture, _vanillaTex) && !resDirectManual.ConfirmedOwnership &&
                    resDirectManual.Source == "verified_vanilla",
                $"Expected unconfirmed verified_vanilla for AuthorDirect, got confirmed={resDirectManual.ConfirmedOwnership} source={resDirectManual.Source}.");
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudIcon, 1001UL, resDirectManual);
            Require(ReferenceEquals(hudIcon.Texture, _vanillaTex), "Switching AuthorA -> AuthorDirect should replace stale locked AuthorA texture with unlocked vanilla.");
            hudIcon.Texture = directAuthorTex;
            Require(ReferenceEquals(hudIcon.Texture, directAuthorTex), "AuthorDirect direct write onto TextureRect was blocked instead of remaining unlocked.");
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudIcon, 1001UL, resDirectManual);
            Require(ReferenceEquals(hudIcon.Texture, directAuthorTex), "verified_vanilla fallback overwrote existing direct author texture.");

            // 6. Follow-mode (snapshot only, no manual selection) with AuthorDirect must also leave verified_vanilla unlocked and preserve direct writes.
            var followPreviousConfig = AccessTools.Property(typeof(SkinService), "Config").GetValue(null);
            try
            {
                var followConfig = new SkinConfig();
                followConfig.Selections["necrobinder"] = "AuthorDirect";
                AccessTools.Property(typeof(SkinService), "Config").SetValue(null, followConfig);
                ResetMultiplayerSyncState();
                var followRunId = MultiplayerSkinSync.TryBuildRunIdentity(1733500300L, "SEED-PORTRAIT-02", 2002UL, [1001UL, 2002UL])!;
                MultiplayerSkinSync.OnMultiplayerRunStarting(
                    followRunId,
                    service,
                    [(1001UL, necro), (2002UL, necro)],
                    isSavedRun: false);
                var followRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
                Require(ReferenceEquals(followRes.Texture, _vanillaTex) && !followRes.ConfirmedOwnership &&
                        followRes.Source == "verified_vanilla",
                    $"Expected unconfirmed verified_vanilla in follow mode for AuthorDirect, got confirmed={followRes.ConfirmedOwnership} source={followRes.Source}.");
                var followWidget = FakeGodot<TextureRect>();
                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(followWidget, 1001UL, followRes);
                Require(ReferenceEquals(followWidget.Texture, _vanillaTex), "Empty follow-mode widget should receive initial vanilla fallback.");
                followWidget.Texture = directAuthorTex;
                Require(ReferenceEquals(followWidget.Texture, directAuthorTex), "Follow-mode AuthorDirect write should not be blocked.");
                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(followWidget, 1001UL, followRes);
                Require(ReferenceEquals(followWidget.Texture, directAuthorTex), "Follow-mode verified_vanilla fallback overwrote valid direct author texture.");
            }
            finally
            {
                AccessTools.Property(typeof(SkinService), "Config").SetValue(null, followPreviousConfig);
            }

            // 7. Same-class teammate with no-portrait skin B while widget was pre-filled by unscoped
            // local character.IconTexture / IconOutlineTexture (e.g. local skin A): must overwrite
            // with unlocked verified vanilla (both HUD IconTexture & Vote Outline), then preserve direct B writes.
            var leakPrevConfig = AccessTools.Property(typeof(SkinService), "Config").GetValue(null);
            try
            {
                var leakConfig = new SkinConfig();
                leakConfig.Selections["necrobinder"] = "AuthorA";
                AccessTools.Property(typeof(SkinService), "Config").SetValue(null, leakConfig);
                _localUnscopedIcon = _authorATex;
                _localUnscopedOutline = _authorAOutline;

                SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorDirect");
                var resTeammateDirectIcon = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
                var resTeammateDirectOutline = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(
                    1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIconOutline);

                var leakedHudWidget = FakeGodot<TextureRect>();
                var leakedOutlineWidget = FakeGodot<TextureRect>();
                leakedHudWidget.Texture = _authorATex;
                leakedOutlineWidget.Texture = _authorAOutline;

                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(
                    leakedHudWidget, 1001UL, resTeammateDirectIcon, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(
                    leakedOutlineWidget, 1001UL, resTeammateDirectOutline, necro, ContextualSkinControls.PortraitSlotKind.RunIconOutline);

                Require(ReferenceEquals(leakedHudWidget.Texture, _vanillaTex),
                    "Unscoped local IconTexture leaked onto teammate widget was not replaced with verified vanilla.");
                Require(ReferenceEquals(leakedOutlineWidget.Texture, _vanillaOutline),
                    "Unscoped local IconOutlineTexture leaked onto teammate outline widget was not replaced with verified vanilla.");

                var directOutlineTex = FakeGodot<Texture2D>();
                leakedHudWidget.Texture = directAuthorTex;
                leakedOutlineWidget.Texture = directOutlineTex;
                Require(ReferenceEquals(leakedHudWidget.Texture, directAuthorTex),
                    "Teammate widget was unexpectedly locked after replacing local-leak vanilla.");
                Require(ReferenceEquals(leakedOutlineWidget.Texture, directOutlineTex),
                    "Teammate outline widget was unexpectedly locked after replacing local-leak vanilla.");

                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(
                    leakedHudWidget, 1001UL, resTeammateDirectIcon, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
                ContextualSkinControls.ApplyResolvedMultiplayerPortrait(
                    leakedOutlineWidget, 1001UL, resTeammateDirectOutline, necro, ContextualSkinControls.PortraitSlotKind.RunIconOutline);
                Require(ReferenceEquals(leakedHudWidget.Texture, directAuthorTex) &&
                        ReferenceEquals(leakedOutlineWidget.Texture, directOutlineTex),
                    "Direct author writes on teammate widgets were overwritten on subsequent refresh.");
            }
            finally
            {
                _localUnscopedIcon = null;
                _localUnscopedOutline = null;
                AccessTools.Property(typeof(SkinService), "Config").SetValue(null, leakPrevConfig);
            }

            // 8. Re-lock AuthorA then DetachFromRun expires stale lock on old widget automatically
            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "AuthorA");
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(
                hudIcon,
                1001UL,
                ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon));
            MultiplayerSkinSync.DetachFromRun(clearManualSelections: true);
            hudIcon.Texture = rogueTex;
            Require(ReferenceEquals(hudIcon.Texture, rogueTex), "Stale ManualTeammatePortrait lock did not expire after DetachFromRun.");
        }
        finally
        {
            _localUnscopedIcon = null;
            _localUnscopedOutline = null;
            _runManagerStub = null;
            _capturedModLogs = null;
            _textureStore = null;
            portraitLockHarmony.UnpatchAll(portraitLockHarmony.Id);
            harmony.UnpatchAll(harmony.Id);
            SkinService.TryLoadBaseCharacterIconResourceForTests = previousBaseLoader;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = previousAssemblyResolver;
            ResetMultiplayerSyncState();
        }
    }

    private static Texture2D? _localUnscopedIcon;
    private static Texture2D? _localUnscopedOutline;
    private static RunManager? _runManagerStub;
    private static Dictionary<TextureRect, Texture2D?>? _textureStore;
    private static List<string>? _capturedModLogs;

    private static bool GetRunManagerStub(ref RunManager? __result)
    {
        __result = _runManagerStub;
        return false;
    }

    private static void PatchModLog(Harmony harmony, List<string>? modLogs)
    {
        _capturedModLogs = modLogs;
        var stub = new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(CaptureModLogStub));
        harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info)), prefix: stub);
        harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)), prefix: stub);
        harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Error)), prefix: stub);
    }

    private static bool CaptureModLogStub(string __0)
    {
        _capturedModLogs?.Add(__0);
        return false;
    }

    private static string EmptyLookupKey<T>(T _) => string.Empty;

    private static bool NoOpVoidStub() => false;

    private static bool NoSaveStub(ref SaveManager? __result)
    {
        __result = null;
        return false;
    }

    private static bool NoRecordPathStub(ref string? __result)
    {
        __result = null;
        return false;
    }

    private static bool IsInstanceValidStub(GodotObject? __0, ref bool __result)
    {
        __result = __0 != null;
        return false;
    }

    private static bool SetTextureStub(TextureRect __instance, Texture2D? __0)
    {
        if (_textureStore != null)
        {
            _textureStore[__instance] = __0;
        }
        return false;
    }

    private static bool GetTextureStub(TextureRect __instance, ref Texture2D? __result)
    {
        __result = _textureStore != null && _textureStore.TryGetValue(__instance, out var tex) ? tex : null;
        return false;
    }

    private static bool GetCharacterIconTextureStub(ref Texture2D? __result)
    {
        __result = _localUnscopedIcon;
        return false;
    }

    private static bool GetCharacterIconOutlineTextureStub(ref Texture2D? __result)
    {
        __result = _localUnscopedOutline;
        return false;
    }

    private static bool GetNodeNameStub(ref StringName __result)
    {
        var name = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        GC.SuppressFinalize(name);
        __result = name;
        return false;
    }

    private static bool StringNameToStringStub(ref string __result)
    {
        __result = "FakeControl";
        return false;
    }

    private static Texture2D _extNormalTex = null!;
    private static Texture2D _extOutlineTex = null!;
    private static bool _extAuthorEnabled = true;
    private static Dictionary<Resource, string>? _resourcePaths;

    private static bool GetResourcePathStub(Resource __instance, ref string __result)
    {
        if (_resourcePaths != null && _resourcePaths.TryGetValue(__instance, out var path))
        {
            __result = path;
            return false;
        }
        __result = string.Empty;
        return false;
    }

    public static IEnumerable<MethodBase> ExternalTargetMethodsStub()
    {
        yield return AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconTexture))!;
        yield return AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconOutlineTexture))!;
    }

    public static void ExternalSoloveyLikePostfix(CharacterModel __instance, ref Texture2D __result)
    {
        if (__instance is not Ironclad || __result == null || !_extAuthorEnabled) return;
        if (!SkinService.GetDisplayedSelection("ironclad").Equals("SoloveyExternalTest", StringComparison.OrdinalIgnoreCase)) return;
        var path = __result.ResourcePath ?? string.Empty;
        __result = path.EndsWith("_outline.png", StringComparison.OrdinalIgnoreCase)
            ? _extOutlineTex
            : _extNormalTex;
    }

    private static Assembly BuildFakeTargetMethodsIconAssembly(
        string assemblyName,
        MethodInfo targetMethodsMethod,
        MethodInfo postfixMethod)
    {
        var asm = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var module = asm.DefineDynamicModule(assemblyName);
        var tb = module.DefineType($"{assemblyName}.SoloveyLikeTexturePatch",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var tm = tb.DefineMethod("TargetMethods", MethodAttributes.Public | MethodAttributes.Static,
            typeof(IEnumerable<MethodBase>), Type.EmptyTypes);
        var tmIl = tm.GetILGenerator();
        tmIl.Emit(OpCodes.Call, targetMethodsMethod);
        tmIl.Emit(OpCodes.Ret);
        var pf = tb.DefineMethod("Postfix", MethodAttributes.Public | MethodAttributes.Static, typeof(void),
            [typeof(CharacterModel), typeof(Texture2D).MakeByRefType()]);
        pf.DefineParameter(1, ParameterAttributes.None, "__instance");
        pf.DefineParameter(2, ParameterAttributes.None, "__result");
        pf.SetCustomAttribute(new CustomAttributeBuilder(typeof(HarmonyPostfix).GetConstructor(Type.EmptyTypes)!, []));
        var pfIl = pf.GetILGenerator();
        pfIl.Emit(OpCodes.Ldarg_0);
        pfIl.Emit(OpCodes.Ldarg_1);
        pfIl.Emit(OpCodes.Call, postfixMethod);
        pfIl.Emit(OpCodes.Ret);
        tb.CreateType();
        return asm;
    }

    private static void TestExternalNativePortraitProviderRegistry()
    {
        var harmony = new Harmony("sc.tests.external-portrait-registry");
        var portraitLockHarmony = new Harmony("sc.tests.external-portrait-lock");
        var previousBaseLoader = SkinService.TryLoadBaseCharacterIconResourceForTests;
        var previousAssemblyResolver = ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests;
        var previousConfig = AccessTools.Property(typeof(SkinService), "Config").GetValue(null);
        var previousCatalog = AccessTools.Property(typeof(SkinService), "Catalog").GetValue(null);
        var configLoadedField = AccessTools.Field(typeof(SkinService), "_configLoaded");
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var previousNetResolver = MultiplayerSkinSync.LoadRunNetServiceResolverForTests;
        var tempDir = Path.Combine(Path.GetTempPath(), $"sts2sc-ext-portrait-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        PckArchive? gameArchive = null;
        Assembly? extAsm = null;

        try
        {
            _vanillaTex = FakeGodot<Texture2D>();
            _vanillaOutline = FakeGodot<Texture2D>();
            _extNormalTex = FakeGodot<Texture2D>();
            _extOutlineTex = FakeGodot<Texture2D>();
            _extAuthorEnabled = true;
            _resourcePaths = new Dictionary<Resource, string>
            {
                [_vanillaTex] = "res://images/ui/top_panel/character_icon_ironclad.png",
                [_vanillaOutline] = "res://images/ui/top_panel/character_icon_ironclad_outline.png",
                [_extNormalTex] = string.Empty,
                [_extOutlineTex] = string.Empty
            };
            var textureStore = new Dictionary<TextureRect, Texture2D?>();
            _textureStore = textureStore;

            harmony.Patch(AccessTools.PropertyGetter(typeof(SaveManager), nameof(SaveManager.Instance)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoSaveStub)));
            harmony.Patch(AccessTools.Method(typeof(MultiplayerRunAppearanceStore), nameof(MultiplayerRunAppearanceStore.TryResolveRecordPath)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(NoRecordPathStub)));
            PatchModLog(harmony, []);
            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(IsInstanceValidStub)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Resource), nameof(Resource.ResourcePath)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetResourcePathStub)));
            portraitLockHarmony.CreateClassProcessor(typeof(ManualTeammatePortrait)).Patch();
            harmony.Patch(AccessTools.Method(typeof(TextureRect), nameof(TextureRect.SetTexture), [typeof(Texture2D)]),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(SetTextureStub))
                {
                    priority = Priority.Last,
                    after = [portraitLockHarmony.Id]
                });
            harmony.Patch(AccessTools.Method(typeof(TextureRect), nameof(TextureRect.GetTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetTextureStub)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetCharacterIconTextureStub)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(CharacterModel), nameof(CharacterModel.IconOutlineTexture)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetCharacterIconOutlineTextureStub)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(GetNodeNameStub)));
            harmony.Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
                prefix: new HarmonyMethod(typeof(RunLoadReadinessAndPortraitTests), nameof(StringNameToStringStub)));

            var gamePckPath = Path.Combine(tempDir, "game_base.pck");
            PckArchive.Write(gamePckPath, new Dictionary<string, byte[]> { ["res://dummy.txt"] = "ok"u8.ToArray() });
            gameArchive = PckArchive.Open(gamePckPath);
            var catalog = CreateCatalog(
                gameArchive,
                ("ironclad", ["SoloveyExternalTest", "UnregisteredExternalPack", "RegisteredNoFlagOption"]),
                ("necrobinder", ["SoloveyExternalTest"]));
            SetOptionRuntimeProviderFlag(catalog, "ironclad", "SoloveyExternalTest");
            SetOptionRuntimeProviderFlag(catalog, "ironclad", "UnregisteredExternalPack");
            SetOptionRuntimeProviderFlag(catalog, "necrobinder", "SoloveyExternalTest");
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, catalog);
            var config = new SkinConfig();
            config.Selections["ironclad"] = SkinCatalog.BaseOptionId;
            AccessTools.Property(typeof(SkinService), "Config").SetValue(null, config);
            configLoadedField.SetValue(null, true);

            // Production-exact resolution without portrait test resolver stub.
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = null;
            SkinService.TryLoadBaseCharacterIconResourceForTests = (_, path) =>
                path.Contains("outline", StringComparison.OrdinalIgnoreCase) ? _vanillaOutline : _vanillaTex;

            extAsm = BuildFakeTargetMethodsIconAssembly(
                "SoloveyExternalTest",
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(ExternalTargetMethodsStub), BindingFlags.Static | BindingFlags.Public)!,
                typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(ExternalSoloveyLikePostfix), BindingFlags.Static | BindingFlags.Public)!);
            CharacterStripPortraits.RegisterExternalPortraitProvider("SoloveyExternalTest", "ironclad", extAsm);
            CharacterStripPortraits.RegisterExternalPortraitProvider("RegisteredNoFlagOption", "ironclad", extAsm);

            Require(SkinService.ResolveRuntimeProviderForSelection("ironclad", "RegisteredNoFlagOption") == null,
                "External portrait registration must NOT alter SkinService.ResolveRuntimeProviderForSelection.");

            ResetMultiplayerSyncState();
            var mpService = CreateMultiplayerNetService(2002UL, NetGameType.Host);
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = () => mpService;
            var ironclad = FakeCharacter<Ironclad>("IRONCLAD");
            var necro = FakeCharacter<Necrobinder>("NECROBINDER");
            var runId = MultiplayerSkinSync.TryBuildRunIdentity(1733500400L, "SEED-EXT-01", 2002UL, [1001UL, 2002UL])!;
            MultiplayerSkinSync.OnMultiplayerRunStarting(runId, mpService, [(1001UL, ironclad), (2002UL, ironclad)], isSavedRun: false);
            SetTeammateManualSelection(1001UL, "IRONCLAD", "ironclad", "SoloveyExternalTest");

            // 1. Trusted teammate hit: normal icon & outline icon split via _outline.png suffix.
            var iconRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            var outlineRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIconOutline);
            Require(ReferenceEquals(iconRes.Texture, _extNormalTex) && iconRes.ConfirmedOwnership && iconRes.Source == "provider_callback",
                $"Expected external normal portrait callback, got source={iconRes.Source} confirmed={iconRes.ConfirmedOwnership}.");
            Require(ReferenceEquals(outlineRes.Texture, _extOutlineTex) && outlineRes.ConfirmedOwnership && outlineRes.Source == "provider_callback",
                $"Expected external outline portrait callback, got source={outlineRes.Source} confirmed={outlineRes.ConfirmedOwnership}.");
            Require(!ReferenceEquals(iconRes.Texture, outlineRes.Texture),
                "External normal icon and outline icon must produce distinct textures.");

            var hudWidget = FakeGodot<TextureRect>();
            var voteOutlineWidget = FakeGodot<TextureRect>();
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(hudWidget, 1001UL, iconRes, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            ContextualSkinControls.ApplyResolvedMultiplayerPortrait(voteOutlineWidget, 1001UL, outlineRes, ironclad, ContextualSkinControls.PortraitSlotKind.RunIconOutline);
            hudWidget.Texture = _vanillaTex;
            voteOutlineWidget.Texture = _vanillaOutline;
            Require(ReferenceEquals(hudWidget.Texture, _extNormalTex) && ReferenceEquals(voteOutlineWidget.Texture, _extOutlineTex),
                "External teammate portraits should be locked against stale vanilla overwrites.");

            // Author switch OFF falls back cleanly to unconfirmed verified_vanilla.
            _extAuthorEnabled = false;
            var disabledRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(disabledRes.Texture, _vanillaTex) && !disabledRes.ConfirmedOwnership && disabledRes.Source == "verified_vanilla",
                $"Expected verified_vanilla when author switch disabled, got source={disabledRes.Source}.");
            _extAuthorEnabled = true;

            // 2. Miss fallback: unregistered option & wrong group both fall back to verified_vanilla.
            SetTeammateManualSelection(1001UL, "IRONCLAD", "ironclad", "UnregisteredExternalPack");
            var unregisteredRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(unregisteredRes.Texture, _vanillaTex) && !unregisteredRes.ConfirmedOwnership && unregisteredRes.Source == "verified_vanilla",
                $"Unregistered external option should fall back to verified_vanilla, got {unregisteredRes.Source}.");

            SetTeammateManualSelection(1001UL, "NECROBINDER", "necrobinder", "SoloveyExternalTest");
            var wrongGroupRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, necro, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(wrongGroupRes.Texture, _vanillaTex) && !wrongGroupRes.ConfirmedOwnership && wrongGroupRes.Source == "verified_vanilla",
                $"Group mismatch must not match ironclad external entry, got {wrongGroupRes.Source}.");

            // 3. Untrusted / unscoped seats must NOT query ExternalPortraitProviders (even when local config selects SoloveyExternalTest).
            config.Selections["ironclad"] = "SoloveyExternalTest";
            var unscopedDirect = ContextualSkinControls.ResolveScopedCharacterPortrait(ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon, isScopedOrTeammate: false);
            Require(unscopedDirect.Source != "provider_callback" && !ReferenceEquals(unscopedDirect.Texture, _extNormalTex),
                "Unscoped ResolveScopedCharacterPortrait must NOT consult ExternalPortraitProviders.");
            var rogueNetRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(9999UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(rogueNetRes.Source != "provider_callback" && !ReferenceEquals(rogueNetRes.Texture, _extNormalTex),
                "Untrusted/non-roster NetId must NOT consult ExternalPortraitProviders.");

            // Local seat keeps native getter fallback (no ExternalPortraitProviders interception).
            var localFallbackTex = FakeGodot<Texture2D>();
            _localUnscopedIcon = localFallbackTex;
            var localRes = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(2002UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(localRes.Texture, localFallbackTex) && localRes.Source == "local_unscoped_fallback",
                $"Local seat must keep native fallback path, got source={localRes.Source}.");

            // After unregistering, teammate reverts to verified_vanilla.
            SetTeammateManualSelection(1001UL, "IRONCLAD", "ironclad", "SoloveyExternalTest");
            CharacterStripPortraits.UnregisterExternalPortraitProvider("SoloveyExternalTest", extAsm);
            var afterUnregister = ContextualSkinControls.ResolveMultiplayerPlayerPortrait(1001UL, ironclad, ContextualSkinControls.PortraitSlotKind.RunIcon);
            Require(ReferenceEquals(afterUnregister.Texture, _vanillaTex) && !afterUnregister.ConfirmedOwnership && afterUnregister.Source == "verified_vanilla",
                $"After unregistration teammate must fall back to verified_vanilla, got {afterUnregister.Source}.");
        }
        finally
        {
            if (extAsm != null)
            {
                CharacterStripPortraits.UnregisterExternalPortraitProvider("SoloveyExternalTest", extAsm);
                CharacterStripPortraits.UnregisterExternalPortraitProvider("RegisteredNoFlagOption", extAsm);
            }
            _localUnscopedIcon = null;
            _localUnscopedOutline = null;
            _resourcePaths = null;
            _textureStore = null;
            _capturedModLogs = null;
            portraitLockHarmony.UnpatchAll(portraitLockHarmony.Id);
            harmony.UnpatchAll(harmony.Id);
            SkinService.TryLoadBaseCharacterIconResourceForTests = previousBaseLoader;
            ContextualSkinControls.TryResolveProviderAssemblyForPortraitTests = previousAssemblyResolver;
            AccessTools.Property(typeof(SkinService), "Config").SetValue(null, previousConfig);
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = previousNetResolver;
            ResetMultiplayerSyncState();
            gameArchive?.Dispose();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public static bool AuthorAIconPrefix(CharacterModel __instance, ref Texture2D __result)
    {
        if (__instance is Necrobinder)
        {
            __result = _authorATex;
            return false;
        }
        return true;
    }

    public static void AuthorAIconPostfix(CharacterModel __instance, ref Texture2D __result, bool __runOriginal)
    {
        _authorAPostfixCalled = true;
        _authorAPostfixSawRunOriginalTrue = __runOriginal;
    }

    public static void AuthorAOutlinePostfix(CharacterModel __instance, ref Texture2D __result)
    {
        if (__instance is Necrobinder)
        {
            __result = _authorAOutline;
        }
    }

    public static void AuthorBIconPostfix(CharacterModel __instance, ref Texture2D __result)
    {
        if (__instance is Necrobinder)
        {
            __result = _authorBTex;
        }
    }

    public static void InvalidInitPrefixStub(NCharacterSelectButton __instance) { }

    private static Assembly BuildFakeAuthorAssembly(
        string assemblyName,
        MethodInfo? prefixMethod,
        MethodInfo? postfixMethod,
        MethodInfo? outlinePostfixMethod,
        MethodInfo? initPrefixMethod)
    {
        var asm = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var module = asm.DefineDynamicModule(assemblyName);
        var patchCtor4 = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string), typeof(MethodType)])!;
        var patchCtor2 = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string)])!;
        var prefixAttrCtor = typeof(HarmonyPrefix).GetConstructor(Type.EmptyTypes)!;
        var postfixAttrCtor = typeof(HarmonyPostfix).GetConstructor(Type.EmptyTypes)!;

        if (prefixMethod != null || postfixMethod != null)
        {
            var tb = module.DefineType($"{assemblyName}.IconTexturePatch",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            tb.SetCustomAttribute(new CustomAttributeBuilder(patchCtor4, [typeof(CharacterModel), nameof(CharacterModel.IconTexture), MethodType.Getter]));

            if (prefixMethod != null)
            {
                var mb = tb.DefineMethod("Prefix", MethodAttributes.Public | MethodAttributes.Static, typeof(bool),
                    [typeof(CharacterModel), typeof(Texture2D).MakeByRefType()]);
                mb.DefineParameter(1, ParameterAttributes.None, "__instance");
                mb.DefineParameter(2, ParameterAttributes.None, "__result");
                mb.SetCustomAttribute(new CustomAttributeBuilder(prefixAttrCtor, []));
                var il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, prefixMethod);
                il.Emit(OpCodes.Ret);
            }

            if (postfixMethod != null)
            {
                var hasRunOriginal = postfixMethod.GetParameters().Any(p => p.Name == "__runOriginal");
                var paramTypes = hasRunOriginal
                    ? new[] { typeof(CharacterModel), typeof(Texture2D).MakeByRefType(), typeof(bool) }
                    : new[] { typeof(CharacterModel), typeof(Texture2D).MakeByRefType() };
                var mb = tb.DefineMethod("Postfix", MethodAttributes.Public | MethodAttributes.Static, typeof(void), paramTypes);
                mb.DefineParameter(1, ParameterAttributes.None, "__instance");
                mb.DefineParameter(2, ParameterAttributes.None, "__result");
                if (hasRunOriginal) mb.DefineParameter(3, ParameterAttributes.None, "__runOriginal");
                mb.SetCustomAttribute(new CustomAttributeBuilder(postfixAttrCtor, []));
                var il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                if (hasRunOriginal) il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Call, postfixMethod);
                il.Emit(OpCodes.Ret);
            }

            tb.CreateType();
        }

        if (outlinePostfixMethod != null)
        {
            var tb = module.DefineType($"{assemblyName}.IconOutlinePatch",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            tb.SetCustomAttribute(new CustomAttributeBuilder(patchCtor4, [typeof(CharacterModel), nameof(CharacterModel.IconOutlineTexture), MethodType.Getter]));
            var mb = tb.DefineMethod("Postfix", MethodAttributes.Public | MethodAttributes.Static, typeof(void),
                [typeof(CharacterModel), typeof(Texture2D).MakeByRefType()]);
            mb.DefineParameter(1, ParameterAttributes.None, "__instance");
            mb.DefineParameter(2, ParameterAttributes.None, "__result");
            mb.SetCustomAttribute(new CustomAttributeBuilder(postfixAttrCtor, []));
            var il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, outlinePostfixMethod);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        }

        if (initPrefixMethod != null)
        {
            var tb = module.DefineType($"{assemblyName}.InvalidInitPrefixPatch",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            tb.SetCustomAttribute(new CustomAttributeBuilder(patchCtor2, [typeof(NCharacterSelectButton), "Init"]));
            var mb = tb.DefineMethod("Prefix", MethodAttributes.Public | MethodAttributes.Static, typeof(void),
                [typeof(NCharacterSelectButton)]);
            mb.DefineParameter(1, ParameterAttributes.None, "__instance");
            mb.SetCustomAttribute(new CustomAttributeBuilder(prefixAttrCtor, []));
            var il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, initPrefixMethod);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        }

        return asm;
    }

    private static SkinCatalog CreateCatalog(
        PckArchive gameArchive,
        params (string GroupId, string[] OptionIds)[] specs)
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var groups = new List<SkinGroup>();
        foreach (var (groupId, optionIds) in specs)
        {
            var group = new SkinGroup(groupId, groupId);
            group.Options.Add(new SkinOption(SkinCatalog.BaseOptionId, "Base", new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)));
            foreach (var optionId in optionIds)
            {
                group.Options.Add(new SkinOption(optionId, optionId, new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)));
            }
            groups.Add(group);
        }

        AccessTools.Field(typeof(SkinCatalog), "_gameArchive").SetValue(catalog, gameArchive);
        var gwp = new GlobalWriteProtection(gameArchive, _ => []);
        AccessTools.Field(typeof(SkinCatalog), "_globalWriteProtection")
            .SetValue(catalog, new Lazy<GlobalWriteProtection>(() => gwp));

        AccessTools.Field(typeof(SkinCatalog), "_groups").SetValue(catalog, groups);
        AccessTools.Field(typeof(SkinCatalog), "_pckCardOptions").SetValue(catalog, new List<CardSkinOption>());
        AccessTools.Field(typeof(SkinCatalog), "_configuredCardGroups").SetValue(catalog, new List<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_baselineIndexes").SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes").SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_passthroughLocalizationFiles")
            .SetValue(catalog, new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_fakeMerchantEventPresentation")?
            .SetValue(catalog, new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase));
        var locField = AccessTools.Field(typeof(SkinCatalog), "_characterDialogueLocalization")!;
        var locElemType = locField.FieldType.GetGenericArguments()[1];
        var toLookup = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == nameof(Enumerable.ToLookup) &&
                        m.GetGenericArguments().Length == 2 &&
                        m.GetParameters().Length == 2)
            .MakeGenericMethod(locElemType, typeof(string));
        var keySel = Delegate.CreateDelegate(
            typeof(Func<,>).MakeGenericType(locElemType, typeof(string)),
            typeof(RunLoadReadinessAndPortraitTests).GetMethod(nameof(EmptyLookupKey), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(locElemType));
        locField.SetValue(catalog, toLookup.Invoke(null, [Array.CreateInstance(locElemType, 0), keySel]));
        AccessTools.Field(typeof(SkinCatalog), "_characterAppearanceGroupIds")
            .SetValue(catalog, specs.Select(s => s.GroupId).ToHashSet(StringComparer.OrdinalIgnoreCase));

        foreach (var setField in new[]
        {
            "_fullRuntimeProviders", "_directCharacterRuntimeProviders", "_scopedMonsterRuntimeProviders",
            "_interactiveRuntimeProviders", "_instanceAnimationProviders", "_managedGodotScriptProviders",
            "_cosmeticLocalizationProviders", "_cosmeticLocalizationPaths"
        })
        {
            AccessTools.Field(typeof(SkinCatalog), setField)?
                .SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups")?
            .SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_scopedMonsterRuntimeProviderGroups")?
            .SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_resourceGroupIds")?
            .SetValue(catalog, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        foreach (var field in typeof(SkinCatalog).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (field.GetValue(catalog) == null && field.FieldType.IsGenericType)
            {
                var def = field.FieldType.GetGenericTypeDefinition();
                if (def == typeof(Dictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
                {
                    var dictType = typeof(Dictionary<,>).MakeGenericType(field.FieldType.GetGenericArguments());
                    field.SetValue(catalog, Activator.CreateInstance(dictType));
                }
            }
        }

        return catalog;
    }

    private static void SetOptionAsset(SkinCatalog catalog, string groupId, string optionId, string canonicalPath, ResourceFile file)
    {
        var group = catalog.Groups.Single(g => g.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var idx = group.Options.FindIndex(o => o.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        var option = group.Options[idx];
        var asset = new ResourceAsset(canonicalPath);
        asset.Files.Add(file);
        var assets = new Dictionary<string, ResourceAsset>(option.Assets, StringComparer.OrdinalIgnoreCase)
        {
            [canonicalPath] = asset
        };
        group.Options[idx] = option with { Assets = assets };
    }

    private static void SetOptionRuntimeProviderFlag(SkinCatalog catalog, string groupId, string optionId)
    {
        var group = catalog.Groups.Single(g => g.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var idx = group.Options.FindIndex(o => o.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        group.Options[idx] = group.Options[idx] with { IsRuntimeProvider = true };
    }

    private static void MarkOptionAsRuntimeProvider(SkinCatalog catalog, string groupId, string optionId)
    {
        var group = catalog.Groups.Single(g => g.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var idx = group.Options.FindIndex(o => o.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        group.Options[idx] = group.Options[idx] with { IsRuntimeProvider = true, ProviderId = optionId };
        var direct = (HashSet<string>)AccessTools.Field(typeof(SkinCatalog), "_directCharacterRuntimeProviders").GetValue(catalog)!;
        direct.Add(optionId);
    }

    private static IDictionary GetActiveProviderRuntimesDictionary()
    {
        var field = AccessTools.Field(typeof(ManagedSkinModLoader), "ActiveProviderRuntimes");
        return (IDictionary)field.GetValue(null)!;
    }

    private static void RegisterDummyActiveProvider(string providerId)
    {
        var dict = GetActiveProviderRuntimesDictionary();
        var valueType = typeof(ManagedSkinModLoader).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .First(f => f.Name == "ActiveProviderRuntimes").FieldType.GetGenericArguments()[1];
        dict[providerId] = RuntimeHelpers.GetUninitializedObject(valueType);
    }

    private static CharacterModel FakeCharacter<TCharacter>(string entryId) where TCharacter : CharacterModel
    {
        var character = (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(TCharacter));
        var modelId = new ModelId("CHARACTER", entryId);
        var backing = typeof(AbstractModel).GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        backing?.SetValue(character, modelId);
        return character;
    }

    private static RunState CreateRunState(string seed, params (ulong NetId, CharacterModel Character)[] playerSpecs)
    {
        var state = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
        var players = new List<Player>();
        foreach (var (netId, character) in playerSpecs)
        {
            var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            typeof(Player).GetField("<NetId>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(player, netId);
            typeof(Player).GetField("<Character>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(player, character);
            players.Add(player);
        }

        var rngSet = (RunRngSet)RuntimeHelpers.GetUninitializedObject(typeof(RunRngSet));
        typeof(RunRngSet).GetField("<StringSeed>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(rngSet, seed);

        typeof(RunState).GetField("<Players>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(state, players);
        typeof(RunState).GetField("_players", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(state, players);
        typeof(RunState).GetField("<Rng>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(state, rngSet);
        return state;
    }

    private static object CreateLoadRunLobby(INetGameService service, long startTime)
    {
        var lobbyType = typeof(LoadRunLobby);
        var lobby = RuntimeHelpers.GetUninitializedObject(lobbyType);
        lobbyType.GetField("<NetService>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(lobby, service);
        return lobby;
    }

    private static INetGameService CreateMultiplayerNetService(ulong netId, NetGameType type = NetGameType.Host)
    {
        var proxy = DispatchProxy.Create<INetGameService, ReadinessTestNetServiceProxy>();
        var wrapper = (ReadinessTestNetServiceProxy)(object)proxy;
        wrapper.NetId = netId;
        wrapper.GameType = type;
        return proxy;
    }

    private static T FakeGodot<T>() where T : GodotObject
    {
        var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static void SetTeammateManualSelection(ulong playerId, string characterId, string groupId, string optionId)
    {
        var syncObj = AccessTools.Field(typeof(MultiplayerSkinSync), "Sync").GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections").GetValue(null)!;
        var bump = AccessTools.Method(typeof(MultiplayerSkinSync), "BumpSelectionVersion");
        lock (syncObj)
        {
            manual[(playerId, characterId)] = (groupId, optionId);
        }
        bump.Invoke(null, [playerId]);
    }

    private static void ResetMultiplayerSyncState()
    {
        MultiplayerSkinSync.DetachFromRun(clearManualSelections: true);
        MultiplayerSkinSync.ResetConnectionState(refreshRuntimeProviders: false);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public class ReadinessTestNetServiceProxy : DispatchProxy
    {
        public ulong NetId { get; set; }
        public NetGameType GameType { get; set; } = NetGameType.Host;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method?.Name switch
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
    }
}
