using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Bestiary;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rooms;
using STS2SkinChanger;
using System.Reflection;

if (args is ["--test-native-declarations"])
{
    NativePackageDeclarationTests.Run();
    return;
}

if (args is ["--test-early-style-ui", var gamePackPath, var uiDirectory, var adapterDirectory])
{
    CznCompatibilityTests.CheckEarlyStyleUi(gamePackPath, uiDirectory, adapterDirectory);
    return;
}

if (args is ["--test-mobile", var body])
{
    MobileRuntimeTests.Run(body);
    return;
}

if (args is ["--test-pack-selection-cache"])
{
    try { PackSelectionCacheTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-run-load-and-portraits"])
{
    try { RunLoadReadinessAndPortraitTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-osty-placement-and-inspect-signature"])
{
    try { OstyPlacementAndInspectSignatureTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-merchant-room-ownership-gate"])
{
    try { MerchantRoomLocalSlotOwnershipGateTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-companion-revive-ownership-gate"])
{
    try { CompanionReviveOwnershipGateTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-companion-hit-and-inline-gate"])
{
    try { CompanionCombatHitAndInlineGateTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-multiplayer-config-migration"])
{
    try { MultiplayerConfigMigrationTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-ancient-startup-priority"])
{
    try { AncientStartupPriorityTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-blitz-merchant-ownership"])
{
    try { BlitzMerchantOwnershipOverlayTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-no-pck-direct-character-runtime"])
{
    try { NoPckDirectCharacterRuntimeTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-fake-merchant-seats"])
{
    try { FakeMerchantMultiplayerSeatTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-non-combat-teammate-skin"])
{
    try { NonCombatTeammateSkinAndLogConvergenceTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-redhood-room-ownership"])
{
    try { RedHoodRoomOwnershipTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-inspect-signature-switch-click"])
{
    try { InspectSignatureSwitchClickTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-settings-screen-entry-toggles"])
{
    try { SettingsScreenEntryTogglesTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-provider-card-cleanup"])
{
    try { ProviderCardDeactivationCleanupTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-relic-bundle-residency"])
{
    try { RelicBundleResidencyTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args.Length >= 4 && args[0] == "--bench-pack-selection")
{
    try { PackSelectionCacheTests.Benchmark(args[1], args[2], args[3..]); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--audit-relic-bundle-residency", var relicGame, var relicMod])
{
    try { RelicBundleResidencyTests.Audit(relicGame, relicMod); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args is ["--test-twig-slime-packs", var twigGamePack, var twigPackRoot])
{
    SharedMonsterGroupTests.CheckSizeVariants(twigGamePack, twigPackRoot);
    return;
}

if (args.Length == 2 && args[0] == "--test-poro-pack")
{
    PoroPackTests.Run(args[1]);
    return;
}

if (args.Length == 3 && args[0] == "--test-event-pack-switch")
{
    EventPackSwitchTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 2 && args[0] == "--test-byrdine-attack")
{
    ByrdineAttackTests.Run(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--test-extra-creatures")
{
    ExtraCreatureTests.Run(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--test-character-strip-portraits")
{
    CharacterStripPortraitTests.Run(args[1]);
    return;
}

if (args.Length == 4 && args[0] == "--test-merchant-variants")
{
    MerchantVariantTests.Run(args[1], args[2], args[3]);
    return;
}

if (args.Length == 2 && args[0] == "--test-mode-presentation-parity")
{
    ModePresentationParityTests.Run(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--test-crossbow-select")
{
    CrossbowSelectTests.Run(args[1]);
    return;
}

if (args.Length == 5 && args[0] == "--test-mlm-order-guard")
{
    MlmOrderGuardTests.Run(args[1], args[2], args[3], args[4]);
    return;
}

if (args.Length == 2 && args[0] == "--test-mlm-context")
{
    MlmAssemblyContextTests.Run(args[1]);
    return;
}


if (args.Length == 1 && args[0] == "--test-relic-ownership")
{
    RelicOwnershipTests.Run();
    AncientWaifusSupportTests.Run();
    return;
}

if (args is ["--audit-tinker-card-art", var gameArchive, var cardArchive])
{
    CardPoolOwnershipTests.CheckTinkerCardArt(gameArchive, cardArchive);
    return;
}

if (args.Length == 1 && args[0] == "--test-card-pool-ownership")
{
    CardPoolOwnershipTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-fool-card-pack-isolation")
{
    FoolCardPackIsolationTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-global-write-ledger")
{
    GlobalWriteLedgerTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-global-write-fallback")
{
    GlobalWriteFallbackTests.Run();
    return;
}

if (args.Length == 5 && args[0] == "--audit-global-write-packs")
{
    GlobalWritePackAudit.Run(args[1], args[2], args[3], args[4]);
    return;
}

if (args.Length == 6 && args[0] == "--inspect-global-write-overlay")
{
    GlobalWritePackAudit.InspectOverlay(args[1], args[2], args[3], args[4], args[5]);
    return;
}

if (args.Length == 1 && args[0] == "--test-ancient-runtime-images")
{
    AncientRuntimeImageTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-hina-ui-osty")
{
    HinaUiOstyRegressionTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-load-order-risk-notice")
{
    LoadOrderRiskNoticeTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-required-fixes-manifest")
{
    RequiredFixesManifestTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-ui-injection-guard")
{
    UiInjectionGuardTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-vanilla-integrity")
{
    VanillaIntegritySelfCheckTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-deferred-dispatch")
{
    DeferredDispatchTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-postreview-fixes")
{
    PostReviewFixesTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-card-library-memory")
{
    CardLibraryMemoryTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-character-select-modes")
{
    CharacterSelectModeTests.Run();
    return;
}

if (args.Length == 3 && args[0] == "--test-private-merchant")
{
    PrivateMerchantTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 2 && args[0] == "--test-standalone-map-markers")
{
    var pack = args[1];
    if (!STS2SkinChanger.Core.StandaloneMapMarkers.TryDescribe(
            new STS2SkinChanger.Catalog.SkinModDescriptor("fixture", "fixture", pack, false), out var markers) ||
        !new HashSet<string>(markers.Keys, StringComparer.OrdinalIgnoreCase).SetEquals(
            ["ironclad", "silent", "regent", "necrobinder", "defect", "fool"]) ||
        markers.Values.Any(string.IsNullOrEmpty) ||
        STS2SkinChanger.Core.StandaloneMapMarkers.Classify(
            [.. markers.Values, "res://scenes/creature_visuals/silent.tscn"]) != null)
        throw new InvalidOperationException("Standalone marker detection or exclusion of mixed skin packs failed.");

    Console.WriteLine("Standalone map marker pack: six original textures found; mixed skin pack excluded.");
    return;
}

if (args.Length == 2 && args[0] == "--test-insatiable-gameover")
{
    var assembly = System.Reflection.Assembly.LoadFrom(Path.GetFullPath(args[1]));
    var boss = assembly.GetType("InsatiableIdleTest.BossVisual", throwOnError: true)!;
    var streamed = HarmonyLib.AccessTools.DeclaredMethod(boss, "AddStreamedPortrait");
    var signal = HarmonyLib.PatchProcessor.GetOriginalInstructions(streamed);
    if (!signal.Any(instruction => instruction.operand is System.Reflection.MethodInfo method &&
                                   method.Name == "add_TreeExiting"))
        throw new InvalidOperationException("The installed provider must use the TreeExiting cleanup route.");

    var rewritten = STS2SkinChanger.Core.InsatiableMonsterCompat.RouteStreamedPortraitCleanup(signal).ToArray();
    if (rewritten.Count(instruction => instruction.operand is System.Reflection.MethodInfo method &&
                                       method.Name == "BindStreamedPortraitCleanup") != 1 ||
        rewritten.Any(instruction => instruction.operand is System.Reflection.MethodInfo method &&
                                     method.Name == "add_TreeExiting"))
        throw new InvalidOperationException("The provider's streamed portrait cleanup was not intercepted.");

    if (HarmonyLib.AccessTools.DeclaredMethod(boss, "GetPortraitPackPath", [typeof(string)]) is { } packPath)
    {
        var root = Path.GetDirectoryName(assembly.Location)!;
        var pack = Directory.EnumerateFiles(Path.Combine(root, "portraits-round2"), "*.pack").First();
        var compat = typeof(STS2SkinChanger.Core.InsatiableMonsterCompat);
        var storedRoot = HarmonyLib.AccessTools.DeclaredField(compat, "_root");
        var priorRoot = storedRoot.GetValue(null);
        var harmony = new HarmonyLib.Harmony("Gurio.SkinChanger.tests.insatiable-workshop-path");
        try
        {
            storedRoot.SetValue(null, root);
            harmony.Patch(packPath, prefix: new HarmonyLib.HarmonyMethod(
                HarmonyLib.AccessTools.DeclaredMethod(compat, "BeforeGetPortraitPackPath")));
            var resolved = (string?)packPath.Invoke(null, [Path.GetFileNameWithoutExtension(pack)]);
            if (!string.Equals(pack, resolved, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The provider did not resolve the pack in its installed directory.");
            Console.WriteLine("Insatiable external portrait path passed using the installed provider DLL and pack directory.");
        }
        finally
        {
            harmony.Unpatch(packPath, HarmonyLib.HarmonyPatchType.Prefix, harmony.Id);
            storedRoot.SetValue(null, priorRoot);
        }
    }

    Console.WriteLine("Insatiable game-over handoff passed using the installed provider DLL.");
    return;
}

if (args.Length == 3 && args[0] == "--test-cultist-isolation")
{
    CultistSkinIsolationTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-half-hp-provider-isolation")
{
    HalfHpProviderIsolationTests.Run();
    return;
}

if (args.Length == 3 && args[0] == "--test-kaiser-crab-startup")
{
    KaiserCrabStartupTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 4 && args[0] == "--test-decimillipede-isolation")
{
    DecimillipedeSkinIsolationTests.Run(args[1], args[2], args[3]);
    return;
}

if (args.Length == 2 && args[0] == "--test-vakuu-vanilla")
{
    VakuuVanillaArtTests.Run(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-ancient-background-contract")
{
    AncientBackgroundContractTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-preview-binding")
{
    StandaloneModelPreviewTests.Run();
    AppearanceQueueTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-protected-boundaries")
{
    JoanStageBindingTests.Run();
    ManualCharacterVariantTests.Run();
    ScopedSkinBehaviorTests.Run();
    AnimatorPatchDiscoveryTests.Run();
    CharacterCatalogOwnershipTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-cache-write-notice")
{
    CacheWriteNoticeTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-large-provider-overlay")
{
    LargeProviderOverlayTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-card-pipeline-exception")
{
    CardPipelineExceptionTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-card-portrait-performance")
{
    CardPortraitPerformanceTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-card-cache-reuse")
{
    try { CardCacheReuseTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args.Length == 1 && args[0] == "--test-card-portrait-session")
{
    CardPortraitSessionTests.Run();
    return;
}

if (args is ["--audit-paired-signature", var pairedGame, var pairedPck])
{
    try { SignatureCardCompatTests.TestPairedCardSignature(pairedGame, pairedPck); }
    catch (Exception ex) { Console.Error.WriteLine(ex); System.Environment.ExitCode = 1; }
    return;
}

if (args.Length == 1 && args[0] == "--test-signature-card-compat")
{
    SignatureCardCompatTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-assembly-reuse")
{
    ProviderAssemblyReuseTests.Run();
    return;
}

if (args is ["--test-runtime-bundle-residency"])
{
    try { RuntimeBundleResidencyTests.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); System.Environment.ExitCode = 1; }
    return;
}

if (args.Length == 1 && args[0] == "--test-twin-assembly-behavior")
{
    TwinAssemblyBehaviorDelegationTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-runtime-safety")
{
    RuntimeSafetyTests.Run();
    return;
}
if (args is ["--test-hibiki-select-portrait", var hibikiGame, var hibikiRoot, var hibikiJoan, var hibikiRitsu, var hibikiSignature])
{
    CharacterSelectPortraitIsolationTests.Audit(hibikiGame, hibikiRoot, hibikiJoan, hibikiRitsu, hibikiSignature);
    return;
}

if (args.Length >= 3 && args[0] == "--test-protected-characters")
{
    ProtectedCharacterTests.Run(args[1], args.Skip(2).ToArray());
    return;
}

if (args.Length == 2 && args[0] == "--test-crusader-hooks")
{
    CrusaderHookTests.Run(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-mode-background")
{
    CharacterSelectModeBackgroundTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-merchant-lifecycle")
{
    MerchantLifecycleTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-switch-resource-lifetime")
{
    SwitchResourceLifetimeTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-crash-diagnostics")
{
    CrashDiagnosticsTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-game-branch")
{
    GameBranchCompatibilityTests.Run();
    return;
}

if (args.Length == 3 && args[0] == "--test-independent-fool-skins")
{
    IndependentFoolSkinTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 2 && args[0] == "--test-legacy-defect")
{
    LegacyDefectPresentationTests.Run(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-custom-merchant-boundary")
{
    CustomMerchantBoundaryTests.Run();
    return;
}

if (args.Length == 2 && args[0] == "--test-fox-char-select")
{
    FoxCharSelectTests.Run(args[1]);
    return;
}

if (args.Length == 3 && args[0] == "--test-czn-style-ui")
{
    CznCompatibilityTests.CheckStyleUi(args[1], args[2]);
    return;
}

if (args.Length == 3 && args[0] == "--test-czn-compatibility")
{
    CznCompatibilityTests.Run(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-card-inspect-portrait")
{
    CardInspectPortraitBoundaryTests.Run();
    return;
}
if (args.Length == 1 && args[0] == "--test-card-art-packs")
{
    CardArtPackTests.Run();
    return;
}

if (args.Length >= 3 && args[0] == "--audit-art-pack-recognition")
{
    CardArtPackRecognitionAudit.Run(args[1], args.Skip(2).ToArray());
    return;
}

if (args.Length >= 5 && args[0] == "--audit-github-recognition")
{
    GitHubRecognitionAudit.Run(args[1], args[2], args[3], args[4], args.Skip(5).ToArray());
    return;
}

if (args.Length == 1 && args[0] == "--test-workshop-reply-sort")
{
    WorkshopReplySortTests.Run();
    return;
}

if (args.Length is 1 or 2 && args[0] == "--test-exported-card-surface")
{
    ExportedCardSurfaceTests.Run(args.Length == 2 ? args[1] : null);
    return;
}

if (args.Length == 1 && args[0] == "--test-card-priority-performance")
{
    CardPriorityPerformanceTests.Run();
    return;
}

if (args.Length == 1 && args[0] is "--test-card-layout-reuse" or "--test-card-node-ownership")
{
    CardPresentationLifecycleTests.Run(ownershipOnly: args[0] == "--test-card-node-ownership");
    return;
}

if (args.Length == 3 && args[0] == "--audit-stateful-card-art")
{
    StatefulCardArtTests.Audit(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-stateful-card-boundaries")
{
    StatefulCardArtTests.CheckObservers();
    Console.WriteLine("Stateful card runtime boundaries passed: native Harmony installation, per-provider eligibility and observer-only action hooks.");
    return;
}

if (args.Length == 1 && args[0] == "--test-multiplayer-retries")
{
    MultiplayerAppearanceIdentityTests.Run(testRetries: true);
    return;
}

if (args.Length == 1 && args[0] == "--test-multiplayer-hands")
{
    MultiplayerSourceTests.Run(handsOnly: true);
    MultiplayerAppearanceIdentityTests.Run(testHands: true);
    return;
}

if (args.Length == 1 && args[0] == "--test-github-swap")
{
    GitHubFolderSwapTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-storage")
{
    StorageLifecycleTests.Run();
    StorageLifecycleTests.TestQuitAndLockedFiles();
    QuitBoundaryTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-script-registration")
{
    ProviderScriptRegistrationTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-compatibility")
{
    ProviderCompatibilityTests.Run();
    ProviderRuntimeAuditTests.Run();
    ModPrivateDependencyResolverTests.Run();
    ProviderMinimumVersionPolicyTests.Run();
    ProviderVersionTakeoverTests.Run();
    ProviderScriptRegistrationTests.Run();
    return;
}
if (args.Length == 1 && args[0] == "--test-workshop-submissions")
{
    await WorkshopSubmissionIntegrityTests.Run();
    await WorkshopSubmissionTests.Run();
    return;
}
if (args.Length == 1 && args[0] == "--check-workshop-discussion")
{
    using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
    var read=STS2SkinChanger.Core.WorkshopSubmissionCodec.Read(await STS2SkinChanger.Core.WorkshopDiscussionSource.ReadAllPosts(STS2SkinChanger.Core.WorkshopDiscussionSource.Fetch,null,timeout.Token));
    Console.WriteLine($"Live submission discussion read passed: {read.Candidates.Length} complete submissions, {read.Issues.Length} errors (read only, no Steam/game initialization).");
    return;
}
if(args.Length==4 && args[0]=="--audit-workshop-submission")
{
    WorkshopSubmissionTests.Audit(args[1],args[2],ulong.Parse(args[3]));
    return;
}
if (args.Length == 1 && args[0] == "--test-package-compatibility")
{
    PackageCompatibilityTests.Run();
    return;
}
if (args.Length == 3 && args[0] == "--audit-package-compatibility")
{
    PackageCompatibilityTests.Audit(args[1], args[2]);
    return;
}
if (args.Length == 2 && args[0] == "--audit-provider-compatibility")
{
    ProviderCompatibilityTests.Audit(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-toolbars")
{
    ProviderToolbarTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-intrinsic-previews")
{
    IntrinsicPreviewTests.Run();
    return;
}
if (args.Length == 2 && args[0] == "--audit-intrinsic-previews")
{
    IntrinsicPreviewTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--test-framework-card-visuals")
{
    FrameworkCardVisualTests.Run(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--inspect-workshop-metadata")
{
    WorkshopLiveMetadataCheck.Run(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-workshop")
{
    WorkshopTests.Run();
    Console.WriteLine("Workshop policy tests passed.");
    return;
}

if (args.Length == 1 && args[0] == "--test-creature-intents")
{
    CreatureIntentLayoutTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-appearance-boundaries")
{
    AppearanceResourceBoundaryTests.Run();
    return;
}
if (args.Length == 4 && args[0] == "--audit-catalog-settings-variants")
{
    // <game.pck> <mod root> <mod id>: builds a real catalog for one provider and prints its options.
    var silencer = AuditLogSilencer.Install();
    try
    {
        using var catalog = STS2SkinChanger.Catalog.SkinCatalog.Build(args[1],
        [
            new STS2SkinChanger.Catalog.SkinModDescriptor(
                args[3],
                args[3],
                Path.Combine(args[2], args[3] + ".pck"),
                AffectsGameplay: false,
                RootPath: args[2],
                HasDll: true)
        ]);
        foreach (var group in catalog.Groups)
        {
            foreach (var option in group.Options)
            {
                if (option.EffectiveProviderId.Equals(args[3], StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"{group.Id}: [{option.Id}] {option.Name}");
                }
            }
        }
    }
    finally
    {
        silencer.UnpatchAll(silencer.Id);
    }
    return;
}

if (args.Length == 3 && args[0] == "--audit-provider-content")
{
    var definesContent = STS2SkinChanger.Core.ProviderGameplayContentPolicy
        .DefinesNewContent(args[1], args[2]);
    Console.WriteLine($"definesNewContent={definesContent} root={args[1]} id={args[2]}");
    return;
}

if (args.Length == 2 && args[0] == "--audit-provider-content-all")
{
    // Walks every mod folder under the given roots and reports the ones that add content models.
    var roots = args[1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var root in roots.Where(Directory.Exists))
    {
        foreach (var manifestPath in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            string? id;
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(
                    File.ReadAllText(manifestPath).TrimStart('\uFEFF'));
                if (!document.RootElement.TryGetProperty("id", out var idElement))
                {
                    continue;
                }

                id = idElement.GetString();
            }
            catch
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var directory = Path.GetDirectoryName(manifestPath)!;
            var definesContent = STS2SkinChanger.Core.ProviderGameplayContentPolicy
                .DefinesNewContent(directory, id);
            if (definesContent)
            {
                Console.WriteLine($"CONTENT {id} ({directory})");
            }
        }
    }
    return;
}

if (args.Length == 4 && args[0] == "--audit-provider-probe")
{
    // <game.pck> <mod root> <mod id>: does the catalog treat this package as a skin provider?
    var probeSilencer = AuditLogSilencer.Install();
    try
    {
        var probes = STS2SkinChanger.Catalog.SkinCatalog.ProbeSkinProviders(
        [
            new STS2SkinChanger.Catalog.SkinModDescriptor(
                args[3],
                args[3],
                Path.Combine(args[2], args[3] + ".pck"),
                AffectsGameplay: false,
                RootPath: args[2],
                HasDll: true)
        ], args[1]);
        foreach (var probe in probes)
        {
            Console.WriteLine(
                $"PROVIDER {probe.Id} visual={probe.VisualGroupCount} cards={probe.CardAssetCount} " +
                $"presentations={probe.CardPresentationCount} images={probe.RuntimeImageCount} " +
                $"scripts={probe.ManagedScriptCount}");
        }

        if (probes.Count == 0)
        {
            Console.WriteLine("NO_PROVIDER (package is loaded by the game as-is)");
        }
    }
    finally
    {
        probeSilencer.UnpatchAll(probeSilencer.Id);
    }
    return;
}

if (args.Length == 2 && args[0] == "--audit-settings-variants")
{
    var contract = STS2SkinChanger.Catalog.ProviderSettingsVariantOptions
        .ScanAssemblyForDiagnostics(args[1]);
    if (contract == null)
    {
        Console.WriteLine("no settings-driven appearance variants detected: " + args[1]);
        return;
    }

    Console.WriteLine(
        $"settings variants: assembly={contract.AssemblyName} " +
        $"runtime={contract.RuntimeTypeName}.{contract.InstanceMemberName} " +
        $"settings={contract.SettingsTypeName}.{contract.PropertyName} " +
        $"persist={contract.PersistMemberName} " +
        $"labels=[{string.Join(" | ", contract.Labels)}]");
    return;
}

if (args.Length == 3 && args[0] == "--audit-cold-character-icon")
{
    AppearanceResourceBoundaryTests.Audit(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "--audit-standalone-relics")
{
    AppearanceResourceBoundaryTests.AuditRelics(args[1], args[2]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-runtime-visual-owner")
{
    RuntimeVisualOwnerAudit.Run(args[1], args[2]);
    return;
}

if (args.Length == 4 && args[0] == "--audit-loose-card-pack")
{
    CardArtPackRecognitionAudit.RunLoose(args[1], args[2], args[3]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-loose-card-packs")
{
    CardArtPackRecognitionAudit.RunLooseSweep(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-appearance-revival-random-exclusion")
{
    AppearanceRevivalTests.Run();
    RandomSkinExclusionTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-mod-character-skins")
{
    ModCharacterSkinFixtures.ModCharacterSkinTests.Run();
    return;
}

if (args.Length == 3 && args[0] == "--audit-mod-character-skin")
{
    ModCharacterSkinFixtures.ModCharacterSkinTests.Audit(args[1], args[2]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-ljhcx-embedded-bridges")
{
    LjhcxSkinCompatTests.AuditEmbeddedBridges(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-random-character-skins")
{
    RandomCharacterSkinTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-managed-card-portraits")
{
    ManagedCardPortraitTests.Run();
    return;
}
if (args.Length == 3 && args[0] == "--audit-parasitophobia-cards")
{
    ManagedCardPortraitTests.Audit(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-previews")
{
    CreatureVisualParentTests.Run();
    SlotVisibilityTests.Run();
    ManualCharacterVariantTests.Run();
    return;
}

if (args.Length == 2 && args[0] == "--audit-manual-variants")
{
    ManualCharacterVariantTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-visual-parents")
{
    CreatureVisualParentTests.Audit(args[1]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-manual-variant-catalog")
{
    ManualCharacterVariantTests.AuditCatalog(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-theme")
{
    ModThemeTests.Run();
    return;
}
if (args.Length == 1 && args[0] == "--test-event-skins")
{
    EventSkinTests.Run();
    return;
}
if (args.Length == 3 && args[0] == "--audit-event-skins")
{
    EventSkinTests.Audit(args[1], args[2]);
    return;
}

if (args.Length == 1 && args[0] == "--test-bundle-content-modes")
{
    BundleContentModeTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-ancient-card-priorities")
{
    AncientCardPriorityTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-card-option-order")
{
    CardOptionOrderTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-bundle-sources")
{
    CharacterSkinBundleSourceTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-animator-discovery")
{
    AnimatorPatchDiscoveryTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-patch-capture")
{
    ProviderPatchCaptureTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-provider-scene-tree-signals")
{
    ProviderSceneTreeSignalTests.Run();
    return;
}

if (args.Length == 1 && args[0] == "--test-character-catalog")
{
    CharacterCatalogOwnershipTests.Run();
    return;
}

if (args.Length == 4 && args[0] == "--audit-character-catalog")
{
    CharacterCatalogOwnershipTests.Audit(args[1], args[2], args[3]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-card-presets")
{
    CardPresetMigrationTests.Audit(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--test-combat-hud")
{
    CombatHudLifecycleTests.Run();
    return;
}

if (args.Length == 2 && args[0] == "--audit-combat-hud")
{
    CombatHudLifecycleTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-skin-behavior")
{
    ScopedSkinBehaviorTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-provider-settings")
{
    ProviderSettingsTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-preserved-settings")
{
    ProviderSettingsTests.AuditPreserved(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-slot-toggle")
{
    SlotVisibilityTests.Audit(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-provider-animation")
{
    ProviderAnimationCompatibilityTests.Audit(args[1]);
    return;
}

if (args.Length == 4 && args[0] == "--audit-character-targets")
{
    DirectCharacterRuntimeTests.AuditTargets(args[1], args[2], args[3]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-direct-character-runtime")
{
    DirectCharacterRuntimeTests.Audit(args[1], args[2]);
    return;
}

if (args.Length == 2 && args[0] == "--audit-base-lib-duplicates")
{
    DuplicateProviderLoadingTests.Run(args[1]);
    return;
}

if (args.Length >= 5 && args[0] == "--audit-duplicate-providers")
{
    DuplicateProviderLoadingTests.AuditInstalled(args[1], args[2], args.Skip(3).ToArray());
    return;
}

if (args.Length == 2 && args[0] == "--audit-provider-folder")
{
    ProviderLookupTests.AuditFolder(args[1]);
    return;
}

if (args.Length >= 3 && args[0] == "--audit-provider-serving")
{
    ProviderLookupTests.AuditServing(args[1], args.Skip(2).ToArray());
    return;
}

if (args.Length == 3 && args[0] == "--audit-provider-details")
{
    ProviderLookupTests.AuditDetails(args[1], args[2]);
    return;
}

if (args.Length == 3 && args[0] == "--audit-part-takeover")
{
    PartTakeoverRecognitionAudit.Run(args[1], args[2]);
    return;
}

var fullSuiteFailed = false;
try
{
Gate.Run("MobileRuntimeTests", () => MobileRuntimeTests.Run());
Gate.Run("RequiredFixesManifestTests", () => RequiredFixesManifestTests.Run());
Gate.Run("GlobalWriteLedgerTests", () => GlobalWriteLedgerTests.Run());
Gate.Run("UiInjectionGuardTests", () => UiInjectionGuardTests.Run());
Gate.Run("VanillaIntegritySelfCheckTests", () => VanillaIntegritySelfCheckTests.Run());
Gate.Run("NativePackageDeclarationTests", NativePackageDeclarationTests.Run);
Gate.Run("ProviderPatchCaptureTests", () => ProviderPatchCaptureTests.Run());
Gate.Run("ProviderSceneTreeSignalTests", () => ProviderSceneTreeSignalTests.Run());
Gate.Run("FoolWaifuIdentityTests", () => FoolWaifuIdentityTests.Run());
Gate.Run("LateTakeoverGuardTests", () => LateTakeoverGuardTests.Run());
Gate.Run("OrchisRoomCallbackTests", () => OrchisRoomCallbackTests.Run());
Gate.Run("SpineResourcePreflightTests", () => SpineResourcePreflightTests.Run());
Gate.Run("BaselinePartTakeoverTests", () => BaselinePartTakeoverTests.Run());
Gate.Run("CacheWriteNoticeTests", () => CacheWriteNoticeTests.Run());
Gate.Run("LargeProviderOverlayTests", () => LargeProviderOverlayTests.Run());
Gate.Run("CardPortraitSessionTests", () => CardPortraitSessionTests.Run());
Gate.Run("CardPortraitPerformanceTests", () => CardPortraitPerformanceTests.Run());
Gate.Run("CardPipelineExceptionTests", () => CardPipelineExceptionTests.Run());
Gate.Run("ProviderAssemblyReuseTests", () => ProviderAssemblyReuseTests.Run());
Gate.Run("MerchantFigureScopeTests", () => MerchantFigureScopeTests.Run());
Gate.Run("MerchantLifecycleTests", () => MerchantLifecycleTests.RunInputIsolation());
Gate.Run("StorageLifecycleTests", () => StorageLifecycleTests.Run());
Gate.Run("StorageLifecycleTests", () => StorageLifecycleTests.TestQuitAndLockedFiles());
Gate.Run("QuitBoundaryTests", () => QuitBoundaryTests.Run());
Gate.Run("CreatureVisualParentTests", () => CreatureVisualParentTests.Run());
Gate.Run("ProviderToolbarTests", () => ProviderToolbarTests.Run());
Gate.Run("CharacterSelectModeBackgroundTests", () => CharacterSelectModeBackgroundTests.Run());
Gate.Run("ManualCharacterVariantTests", () => ManualCharacterVariantTests.Run());
Gate.Run("AppearanceResourceBoundaryTests", () => AppearanceResourceBoundaryTests.Run());
Gate.Run("CharacterSelectPortraitIsolationTests", () => CharacterSelectPortraitIsolationTests.Run());
Gate.Run("CreatureIntentLayoutTests", () => CreatureIntentLayoutTests.Run());
Gate.Run("ManagedCardPortraitTests", () => ManagedCardPortraitTests.Run());
Gate.Run("RandomCharacterSkinTests", () => RandomCharacterSkinTests.Run());
Gate.Run("PresentationNodeOwnershipTests", () => PresentationNodeOwnershipTests.Run());
Gate.Run("AppearanceRevivalTests", () => AppearanceRevivalTests.Run());
Gate.Run("ModCharacterSkinTests", ModCharacterSkinFixtures.ModCharacterSkinTests.Run);
Gate.Run("RandomSkinExclusionTests", () => RandomSkinExclusionTests.Run());
Gate.Run("RenderedPreviewFramingTests", () => RenderedPreviewFramingTests.Run());
Gate.Run("FrameworkSelectorCycleTests", () => FrameworkSelectorCycleTests.Run());
Gate.Run("FrameworkModelPreviewTests", () => FrameworkModelPreviewTests.Run());
Gate.Run("IntrinsicPreviewTests", () => IntrinsicPreviewTests.Run());
Gate.Run("AnimatorPatchDiscoveryTests", () => AnimatorPatchDiscoveryTests.Run());
Gate.Run("MultiplayerAppearanceIdentityTests", () => MultiplayerAppearanceIdentityTests.Run());
Gate.Run("MultiplayerAppearanceIdentityTests", () => MultiplayerAppearanceIdentityTests.Run(testRetries: true));
Gate.Run("MultiplayerSourceTests", () => MultiplayerSourceTests.Run(handsOnly: true));
Gate.Run("MultiplayerAppearanceIdentityTests", () => MultiplayerAppearanceIdentityTests.Run(testHands: true));
Gate.Run("OptionalCharacterVfxTests", () => OptionalCharacterVfxTests.Run());
Gate.Run("CombatHudLifecycleTests", () => CombatHudLifecycleTests.Run());
Gate.Run("DragHandleHoverTests", () => DragHandleHoverTests.Run());
Gate.Run("StandaloneModelPreviewTests", () => StandaloneModelPreviewTests.Run());
Gate.Run("ScopedSkinBehaviorTests", () => ScopedSkinBehaviorTests.Run());
Gate.Run("ProviderSettingsTests", () => ProviderSettingsTests.Run());
Gate.Run("SlotVisibilityTests", () => SlotVisibilityTests.Run());
Gate.Run("ProviderAnimationCompatibilityTests", () => ProviderAnimationCompatibilityTests.Run());
Gate.Run("ProviderCompatibilityTests", () => ProviderCompatibilityTests.Run());
Gate.Run("ProviderRuntimeAuditTests", () => ProviderRuntimeAuditTests.Run());
Gate.Run("ModPrivateDependencyResolverTests", () => ModPrivateDependencyResolverTests.Run());
Gate.Run("ProviderMinimumVersionPolicyTests", () => ProviderMinimumVersionPolicyTests.Run());
Gate.Run("ProviderVersionTakeoverTests", () => ProviderVersionTakeoverTests.Run());
Gate.Run("PackageCompatibilityTests", () => PackageCompatibilityTests.Run());
await Gate.RunAsync("WorkshopSubmissionIntegrityTests", () => WorkshopSubmissionIntegrityTests.Run());
await Gate.RunAsync("WorkshopSubmissionTests", () => WorkshopSubmissionTests.Run());
Gate.Run("AppearanceControlContractTests", () => AppearanceControlContractTests.Run());
Gate.Run("ModThemeTests", () => ModThemeTests.Run());
Gate.Run("AppearanceSelectionHintTests", () => AppearanceSelectionHintTests.Run());
Gate.Run("ProviderLookupTests", () => ProviderLookupTests.Run());
Gate.Run("CharacterCatalogOwnershipTests", () => CharacterCatalogOwnershipTests.Run());
Gate.Run("CharacterDialogueLocalizationTests", () => CharacterDialogueLocalizationTests.Run());
Gate.Run("EventSkinTests", () => EventSkinTests.Run());
Gate.Run("DuplicateProviderLoadingTests", () => DuplicateProviderLoadingTests.Run());
Gate.Run("CreatureVisualLifecycleTests", () => CreatureVisualLifecycleTests.Run());
Gate.Run("SharedMonsterGroupTests", () => SharedMonsterGroupTests.Run());
Gate.Run("BundlePresetTests", () => BundlePresetTests.Run());
Gate.Run("BundleContentModeTests", () => BundleContentModeTests.Run());
Gate.Run("CardPresetMigrationTests", () => CardPresetMigrationTests.Run());
Gate.Run("CardOptionOrderTests", () => CardOptionOrderTests.Run());
Gate.Run("CardArtPackTests", () => CardArtPackTests.CheckDisabledAndUnloadedModsSkippedAndFallbackToDefault());
Gate.Run("AncientCardPriorityTests", () => AncientCardPriorityTests.Run());
Gate.Run("CardPoolOwnershipTests", () => CardPoolOwnershipTests.Run());
Gate.Run("CharacterSkinBundleContractTests", () => CharacterSkinBundleContractTests.Run());
Gate.Run("CharacterSkinBundleSourceTests", () => CharacterSkinBundleSourceTests.Run());
Gate.Run("CharacterSkinBundleRunTests", () => CharacterSkinBundleRunTests.Run());
Gate.Run("CharacterSkinPopupContractTests", () => CharacterSkinPopupContractTests.Run());
Gate.Run("ScrollListRebuildContractTests", () => ScrollListRebuildContractTests.Run());
Gate.Run("CardSkinRefreshContractTests", () => CardSkinRefreshContractTests.Run());
Gate.Run("CardProviderBridgeContractTests", () => CardProviderBridgeContractTests.Run());
Gate.Run("SceneAppearanceLifecycleTests", () => SceneAppearanceLifecycleTests.Run());
Gate.Run("MerchantPlayerCharacterIsolationTests", () => MerchantPlayerCharacterIsolationTests.Run());
Gate.Run("MerchantRoomPathTests", () => MerchantRoomPathTests.Run());
Gate.Run("NonoFoolPreviewTests", () => NonoFoolPreviewTests.Run());
Gate.Run("FoolCardPackIsolationTests", () => FoolCardPackIsolationTests.Run());
Gate.Run("HinaUiOstyRegressionTests", () => HinaUiOstyRegressionTests.Run());
Gate.Run("RelicOwnershipTests", () => RelicOwnershipTests.Run());
Gate.Run("AncientWaifusSupportTests", () => AncientWaifusSupportTests.Run());
Gate.Run("LoadOrderSafetyTests", () => LoadOrderSafetyTests.Run());
Gate.Run("LoadOrderRiskNoticeTests", () => LoadOrderRiskNoticeTests.Run());
Gate.Run("EntryPatchIsolationTests", () => EntryPatchIsolationTests.Run());
var skinChangerAssembly = typeof(Entry).Assembly;
var expectedApiVersion = new Version(1, 0, 44, 0);
var actualApiVersion = skinChangerAssembly.GetName().Version;
var actualFileVersion = skinChangerAssembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
if (actualApiVersion != expectedApiVersion ||
    actualFileVersion != Entry.InternalTestVersion)
{
    throw new InvalidOperationException(
        $"程序集公开接口版本（AssemblyVersion）必须固定为 {expectedApiVersion}（LJHcX 作者内嵌桥接只认 1.0.44，与公开版号脱钩；实际={actualApiVersion}），" +
        $"且文件版本（AssemblyFileVersion）必须等于 Entry.InternalTestVersion（{Entry.InternalTestVersion}；实际={actualFileVersion}）。");
}

var managedModListPatchType = typeof(Entry).Assembly.GetType(
                                  "STS2SkinChanger.Ui.ManagedModListNamePatch") ??
                              throw new InvalidOperationException("找不到 Mod 列表 [SC] 标记补丁类型。");
var managedModListPostfix = managedModListPatchType.GetMethod(
                                "Postfix",
                                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ??
                            throw new InvalidOperationException("找不到 Mod 列表 [SC] 标记后置补丁。");
var managedModListPriority = managedModListPostfix.GetCustomAttributesData()
    .FirstOrDefault(attribute => attribute.AttributeType == typeof(HarmonyPriority))?
    .ConstructorArguments.FirstOrDefault().Value;
if (managedModListPriority is not int priority || priority != Priority.First)
{
    throw new InvalidOperationException(
        "[SC] 标记必须作为最先执行的后置补丁写入 Mod 行；否则正式版中不兼容的第三方列表补丁抛错后，所有标记都会消失。");
}

var patchType = typeof(Entry).Assembly.GetType(
                    "STS2SkinChanger.Core.FrameworkRelicPackedIconPatch") ??
                throw new InvalidOperationException("找不到框架遗物路径补丁类型。");
var relicGetters = patchType.GetMethod(
                        "RelicGetters",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ??
                    throw new InvalidOperationException("找不到框架遗物 getter 目标枚举。");
var targets = ((IEnumerable<MethodBase>?)relicGetters.Invoke(
                   null,
                   ["PackedIconPath"]))?
              .ToArray() ?? [];
var baseGetter = AccessTools.PropertyGetter(typeof(RelicModel), "PackedIconPath") ??
                 throw new InvalidOperationException("游戏缺少 RelicModel.PackedIconPath getter。");

if (!targets.Contains(baseGetter))
{
    throw new InvalidOperationException(
        "框架遗物路径补丁漏掉了 RelicModel 基类 getter；继承原版路径的遗物会被通用后置补丁恢复成原图。");
}

var frameworkCombatPatchType = typeof(Entry).Assembly.GetType(
                                   "STS2SkinChanger.Core.FrameworkCombatVisualPatch") ??
                               throw new InvalidOperationException(
                                   "找不到框架角色战斗场景工厂补丁；Node2D 皮肤场景会被游戏原方法直接转换成 NCreatureVisuals 并中断战斗。");
var frameworkCombatPrefix = frameworkCombatPatchType.GetMethod(
                                "Prefix",
                                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ??
                            throw new InvalidOperationException("找不到框架角色战斗场景工厂前置补丁。");
var frameworkCombatParameters = frameworkCombatPrefix.GetParameters();
if (frameworkCombatPrefix.ReturnType != typeof(bool) ||
    frameworkCombatParameters.Length != 2 ||
    frameworkCombatParameters[0].ParameterType != typeof(CharacterModel) ||
    frameworkCombatParameters[1].ParameterType != typeof(NCreatureVisuals).MakeByRefType())
{
    throw new InvalidOperationException(
        "框架角色战斗场景必须在 CharacterModel.CreateVisuals 原方法之前经场景工厂转换，不能依赖执行不到的后置替换。");
}
var frameworkCombatPriority = frameworkCombatPrefix.GetCustomAttributesData()
    .FirstOrDefault(attribute => attribute.AttributeType == typeof(HarmonyPriority))?
    .ConstructorArguments.FirstOrDefault().Value;
if (frameworkCombatPriority is not int combatPriority || combatPriority != Priority.First)
{
    throw new InvalidOperationException(
        "框架角色战斗场景工厂补丁必须最先执行，避免游戏先把允许为 Node2D 的框架场景强制转换成 NCreatureVisuals。");
}

// 框架内容注册表的 CharacterSceneAssetSet.VisualsPath 同样占用角色规范战斗场景路径，
// 而框架场景允许是纯 Node2D：前置补丁必须按当前选择接管创建，不能只处理声明式 CombatVisual 契约。
var frameworkCombatCalls = PatchProcessor.GetOriginalInstructions(frameworkCombatPrefix)
    .Select(instruction => instruction.operand).OfType<MethodInfo>().ToArray();
if (!frameworkCombatCalls.Any(method => method.Name == "SelectionServesCombatScene") ||
    !frameworkCombatCalls.Any(method => method.Name == "InstantiateManagedCharacterCreatureVisuals"))
{
    throw new InvalidOperationException(
        "框架注册的皮肤自己提供规范战斗场景时，必须在 CharacterModel.CreateVisuals 原方法之前接管创建并走场景工厂；" +
        "否则纯 Node2D 场景会在战斗中被游戏强转成 NCreatureVisuals 而中断整场战斗。");
}
var frameworkCombatMarker = frameworkCombatPatchType
    .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    .SelectMany(method => PatchProcessor.GetOriginalInstructions(method))
    .Any(instruction => instruction.operand is string text &&
                        text == "sts2_skin_managed_combat_scene");
if (!frameworkCombatMarker)
{
    throw new InvalidOperationException(
        "场景工厂创建的角色节点必须留下归属标记；否则最终结果替换会再实例化同一份框架场景并强转失败。");
}

var skinControlsType = typeof(Entry).Assembly.GetType(
                           "STS2SkinChanger.Ui.ContextualSkinControls") ??
                       throw new InvalidOperationException("找不到上下文皮肤控件类型。");
var replaceCreatedVisuals = AccessTools.Method(
                                skinControlsType,
                                "ReplaceCreatedVisuals",
                                [
                                    typeof(string),
                                    typeof(string),
                                    typeof(string),
                                    typeof(NCreatureVisuals).MakeByRefType(),
                                    typeof(NCreatureVisuals)
                                ]) ??
                            throw new InvalidOperationException("找不到最终结果替换入口。");
var replaceCreatedInstructions = PatchProcessor.GetOriginalInstructions(replaceCreatedVisuals).ToArray();
var managedSceneMarkerIndex = Array.FindIndex(
    replaceCreatedInstructions,
    instruction => instruction.operand is string text && text == "sts2_skin_managed_combat_scene");
var replacementInstantiationIndex = Array.FindIndex(
    replaceCreatedInstructions,
    instruction => instruction.operand is MethodInfo method && method.Name == "InstantiateRuntimeSceneOrKeepNative");
if (managedSceneMarkerIndex < 0 ||
    replacementInstantiationIndex < 0 ||
    managedSceneMarkerIndex > replacementInstantiationIndex)
{
    throw new InvalidOperationException(
        "最终结果替换必须在实例化之前跳过已由场景工厂创建的角色节点；" +
        "否则框架场景会再次强转失败，普通皮肤也会重复实例化整份场景。");
}

var combatRoomCreate = typeof(NCombatRoom).GetMethod(
    nameof(NCombatRoom.Create),
    BindingFlags.Static | BindingFlags.Public,
    binder: null,
    types: [typeof(ICombatRoomVisuals), typeof(CombatRoomMode)],
    modifiers: null);
if (combatRoomCreate == null)
{
    throw new InvalidOperationException(
        "当前游戏版本缺少 NCombatRoom.Create(ICombatRoomVisuals, CombatRoomMode)，" +
        "无法在创建战斗场景前收窄怪物皮肤运行期。");
}

var skinServiceType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Core.SkinService") ??
                      throw new InvalidOperationException("找不到 SkinService 类型。");
var skinConfigType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Core.SkinConfig") ??
                     throw new InvalidOperationException("找不到 SkinConfig 类型。");
var skinConfigBackingField = skinServiceType.GetField(
                                 "<Config>k__BackingField",
                                 BindingFlags.Static | BindingFlags.NonPublic) ??
                             throw new InvalidOperationException("找不到 SkinService.Config 存储字段。");
var configLoadedField = skinServiceType.GetField(
                            "_configLoaded",
                            BindingFlags.Static | BindingFlags.NonPublic) ??
                        throw new InvalidOperationException("找不到 SkinService 配置加载状态。");
var testConfig = Activator.CreateInstance(skinConfigType) ??
                 throw new InvalidOperationException("无法建立隔离的测试配置。");
skinConfigBackingField.SetValue(null, testConfig);
configLoadedField.SetValue(null, true);
var multiplayerSyncType = typeof(Entry).Assembly.GetType(
                              "STS2SkinChanger.Core.MultiplayerSkinSync") ??
                          throw new InvalidOperationException("找不到联机皮肤类型。");
var legacyCompatType = typeof(Entry).Assembly.GetType(
                           "STS2SkinChanger.Core.LegacySkinSyncCompat") ??
                       throw new InvalidOperationException("找不到旧版联机包只收兼容类型。");
var legacyMessageType = typeof(Entry).Assembly.GetType(
                            "STS2SkinChanger.Core.LegacySkinChangerNetMessage") ??
                        throw new InvalidOperationException("找不到旧版联机消息接收壳类型。");
var getAvailableSelectionMaps = multiplayerSyncType.GetMethod(
                                    "GetAvailableSelectionMaps",
                                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ??
                                throw new InvalidOperationException("找不到联机手动皮肤映射读取方法。");
if (legacyCompatType.GetMethod("EnsureRegistered", BindingFlags.Static | BindingFlags.NonPublic) == null ||
    !typeof(INetMessage).IsAssignableFrom(legacyMessageType))
{
    throw new InvalidOperationException("旧版联机包只收兼容契约不完整。");
}
var disabledSelectionMaps = getAvailableSelectionMaps.Invoke(null, null)
                            as System.Collections.IEnumerable ??
                            throw new InvalidOperationException("无法读取离线状态的联机手动皮肤映射。");
if (disabledSelectionMaps.Cast<object>().Any())
{
    throw new InvalidOperationException("未连接联机会话时不应向运行时暴露队友手动皮肤映射。");
}
var characterPreviewApply = skinServiceType.GetMethod(
    "ApplyCharacterPreviewSelection",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(string), typeof(string)],
    modifiers: null);
var characterPreviewClear = skinServiceType.GetMethod(
    "ClearCharacterPreviewSelection",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(bool)],
    modifiers: null);
if (characterPreviewApply?.ReturnType != typeof(bool) ||
    characterPreviewClear?.ReturnType != typeof(bool))
{
    throw new InvalidOperationException(
        "选角皮肤悬浮必须使用不写配置的临时选择层，并能在列表关闭后恢复持久选择。");
}
var focusRuntimeProviders = skinServiceType.GetMethod(
    "FocusRuntimeProviderBehaviorsOnGroups",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(IEnumerable<string>), typeof(IReadOnlyCollection<string>), typeof(string)],
    modifiers: null);
if (focusRuntimeProviders == null)
{
    throw new InvalidOperationException(
        "缺少按可见分组与地区环境授权分别收窄运行期提供者的方法；" +
        "否则单只怪物皮肤仍会错误启用整局背景和音乐。");
}

var managedLoaderType = typeof(Entry).Assembly.GetType(
                            "STS2SkinChanger.Core.ManagedSkinModLoader") ??
                        throw new InvalidOperationException("找不到托管皮肤提供者加载器。");
var externalCardVisualBridge = typeof(Entry).Assembly.GetType(
                                   "STS2SkinChanger.Core.ExternalCardVisualBridge") ??
                               throw new InvalidOperationException("找不到外部卡牌视觉管理器兼容桥。");
var nodeOwnershipProbe = externalCardVisualBridge.GetMethod(
    "GetOwnership",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard)],
    modifiers: null);
var providerSynchronizer = externalCardVisualBridge.GetMethod(
    "SynchronizeProvider",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard)],
    modifiers: null);
if (nodeOwnershipProbe == null || providerSynchronizer?.ReturnType != typeof(void))
{
    throw new InvalidOperationException(
        "动态卡图编辑器兼容必须按实际 NCard 读取覆盖状态，并在最终呈现后同步提供者缓存；" +
        "仅按 CardModel 探测会漏掉脚本管理器维护的节点元数据。");
}
var configureRunEnvironment = managedLoaderType.GetMethod(
    "ConfigureRunEnvironmentProviders",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(IEnumerable<string>)],
    modifiers: null);
if (configureRunEnvironment == null)
{
    throw new InvalidOperationException(
        "托管皮肤提供者缺少独立的地区环境行为开关，无法隔离背景、地图音乐和战斗 BGM。");
}

var refreshRunEnvironment = managedLoaderType.GetMethod(
    "RefreshRunEnvironmentPresentation",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: Type.EmptyTypes,
    modifiers: null);
if (refreshRunEnvironment == null)
{
    throw new InvalidOperationException(
        "地区环境切换后必须能按当前地图/战斗状态统一重建 BGM，而不是直接调用地图音乐更新。");
}

var inRunScopePatch = RequirePatchType(
    "STS2SkinChanger.Ui.InRunCharacterAppearanceRuntimePatch",
    "缺少进入对局时的皮肤运行期范围补丁。");
var inRunScopePrefix = RequirePatchMethod(inRunScopePatch, "Prefix");
if (inRunScopePrefix.ReturnType != typeof(void) ||
    inRunScopePrefix.GetParameters() is not [{ ParameterType: var runType }] ||
    runType.FullName != "MegaCrit.Sts2.Core.Nodes.NRun")
{
    throw new InvalidOperationException(
        "地区环境范围必须在 NRun._Ready 原方法播放地图音乐之前建立，不能留到后置阶段。");
}

var appearanceRuntimeType = typeof(Entry).Assembly.GetType(
                                "STS2SkinChanger.Ui.CharacterAppearanceRuntime") ??
                            throw new InvalidOperationException("找不到局内外观运行时。");
var combatBackgroundRefresh = appearanceRuntimeType.GetMethod(
    "RefreshCurrentCombatBackground",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: Type.EmptyTypes,
    modifiers: null);
if (combatBackgroundRefresh?.ReturnType != typeof(bool))
{
    throw new InvalidOperationException(
        "局内修改怪物皮肤或地区优先级后必须通过统一入口重建当前战斗背景。");
}

var contextualControlsType = typeof(Entry).Assembly.GetType(
                                 "STS2SkinChanger.Ui.ContextualSkinControls") ??
                             throw new InvalidOperationException("找不到图鉴皮肤控件类型。");
var bestiaryNameRefresh = contextualControlsType.GetMethod(
    "RefreshBestiaryMonsterNames",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(NBestiary)],
    modifiers: null);
if (bestiaryNameRefresh == null)
{
    throw new InvalidOperationException(
        "地区皮肤优先级变化后必须刷新怪物图鉴当前地区已有条目与选中怪物的名称。");
}

var bestiaryInitialNamePatch = typeof(Entry).Assembly.GetType(
    "STS2SkinChanger.Ui.BestiaryInitialSkinNamePatch") ??
    throw new InvalidOperationException("怪物图鉴缺少首次皮肤名称刷新补丁。");
var bestiaryHarmony = new Harmony("Gurio.SkinChanger.Tests.BestiaryInitialNames");
try
{
    bestiaryHarmony.CreateClassProcessor(bestiaryInitialNamePatch).Patch();
    var target = AccessTools.Method(typeof(NBestiary), nameof(NBestiary.OnSubmenuOpened)) ??
                 throw new InvalidOperationException("当前游戏版本缺少怪物图鉴打开入口。");
    if (Harmony.GetPatchInfo(target)?.Owners.Contains(bestiaryHarmony.Id) != true)
    {
        throw new InvalidOperationException("怪物图鉴首次名称刷新没有挂到条目生成完成之后。");
    }
}
finally
{
    bestiaryHarmony.UnpatchAll(bestiaryHarmony.Id);
}

foreach (var methodName in new[]
         {
             "GetMonsterSkinPresets", "CreateMonsterSkinPreset", "OverwriteMonsterSkinPreset",
             "RenameMonsterSkinPreset", "DeleteMonsterSkinPreset", "ApplyMonsterSkinPreset"
         })
{
    if (skinServiceType.GetMethod(
            methodName,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
    {
        throw new InvalidOperationException($"怪物图鉴预设缺少持久化边界：{methodName}。");
    }
}

foreach (var methodName in new[]
         {
             "GetCharacterSkinBundles", "CreateCharacterSkinBundle",
             "OverwriteCharacterSkinBundle", "RenameCharacterSkinBundle",
             "DeleteCharacterSkinBundle", "GetCharacterSkinBundleCharacterOption",
             "ApplySelectedCharacterSkinBundleForRun", "RestoreCharacterSkinBundleAfterRun",
             "GetCardPresetCategories", "GetMonsterPresetCategories"
         })
{
    if (skinServiceType.GetMethod(
            methodName,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
    {
        throw new InvalidOperationException($"皮肤包服务缺少边界：{methodName}。");
    }
}
var presetConfigPath = Path.Combine(Path.GetTempPath(), $"skin-changer-monster-preset-{Guid.NewGuid():N}.json");
var presetRoundTripPath = presetConfigPath + ".roundtrip";
try
{
    File.WriteAllText(presetConfigPath, """
        {"MonsterSkinPresets":[{"Name":"Act 1","CategoryId":"act:one",
        "Priority":[{"OptionId":"skin:czn","Enabled":true}],
        "Selections":{"monster:jaw_worm":"skin:czn"},
        "FollowingGroupIds":["monster:jaw_worm"]}],
        "ActiveMonsterSkinPresets":{"act:one":"Act 1"}}
        """);
    var loadedConfig = skinConfigType.GetMethod(
        "Load", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
        .Invoke(null, [presetConfigPath])!;
    skinConfigType.GetMethod(
        "Save", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .Invoke(loadedConfig, [presetRoundTripPath]);
    using var presetDocument = System.Text.Json.JsonDocument.Parse(File.ReadAllText(presetRoundTripPath));
    var root = presetDocument.RootElement;
    if (root.GetProperty("MonsterSkinPresets").GetArrayLength() != 1 ||
        root.GetProperty("ActiveMonsterSkinPresets").GetProperty("act:one").GetString() != "Act 1")
    {
        throw new InvalidOperationException("怪物皮肤预设和当前地区预设未能经过配置文件往返保存。");
    }
}
finally
{
    foreach (var path in new[]
             {
                 presetConfigPath, presetConfigPath + ".bak", presetRoundTripPath,
                 presetRoundTripPath + ".bak", presetRoundTripPath + ".tmp"
             })
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
var monsterPresetLocalizationType = typeof(Entry).Assembly.GetType(
    "STS2SkinChanger.Core.ModLocalization") ??
    throw new InvalidOperationException("找不到怪物预设本地化服务。");
var noMonsterPresetTexts = (IReadOnlyDictionary<string, string>?)monsterPresetLocalizationType.GetField(
    "NoMonsterPresetTexts", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) ??
    throw new InvalidOperationException("怪物预设缺少本地化文本。");
if (noMonsterPresetTexts.Count != 15 || noMonsterPresetTexts.Values.Any(string.IsNullOrWhiteSpace))
{
    throw new InvalidOperationException("怪物预设提示必须覆盖工坊使用的全部 15 种语言。");
}

var appearanceScreenType = typeof(Entry).Assembly.GetType(
                               "STS2SkinChanger.Ui.CharacterAppearanceScreen") ??
                           throw new InvalidOperationException("找不到局内外观界面。");
var bossMapTargetSelection = appearanceScreenType.GetMethod(
    "SelectBossMapTarget",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    types: [typeof(NBossMapPoint), typeof(Vector2)],
    modifiers: null);
if (bossMapTargetSelection?.ReturnType != typeof(bool))
{
    throw new InvalidOperationException(
        "地图外观模式必须能把 Boss 大图标作为只切换皮肤的目标。");
}
var bossPresentationRefresh = appearanceRuntimeType.GetMethod(
    "RefreshCurrentBossPresentation",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
if (bossPresentationRefresh == null ||
    bossPresentationRefresh.GetParameters() is not [{ ParameterType: var affectedGroupsType }] ||
    affectedGroupsType != typeof(IReadOnlySet<string>))
{
    throw new InvalidOperationException(
        "局内修改本阶段 Boss 皮肤后必须有统一刷新地图大图标、顶部图标和悬浮名称的入口。");
}

var roomIconUpdate = AccessTools.Method(typeof(NTopBarRoomIcon), "UpdateIcon") ??
                     throw new InvalidOperationException("当前游戏缺少房间图标刷新入口。");
var roomIconPatch = RequirePatchType(
    "STS2SkinChanger.Ui.TopBarRoomIconSkinTexturePatch",
    "房间图标仍绕过通用皮肤贴图替换流程。");
var roomIconTranspiler = RequirePatchMethod(roomIconPatch, "Transpiler");
var compressedTextureLoader = AccessTools.Method(typeof(AssetCache), nameof(AssetCache.GetCompressedTexture2D));
var managedTextureLoader = AccessTools.Method(typeof(AssetCache), nameof(AssetCache.GetTexture2D));
var originalRoomIconInstructions = PatchProcessor.GetOriginalInstructions(roomIconUpdate);
if (originalRoomIconInstructions.Count(instruction => instruction.Calls(compressedTextureLoader)) != 2)
    throw new InvalidOperationException("房间图标原方法已变化，请重新核对图标与描边的读取方式。");
var roomIconInstructions = ((IEnumerable<CodeInstruction>)roomIconTranspiler.Invoke(
    null, new object[] { originalRoomIconInstructions })!).ToArray();
if (roomIconInstructions.Any(instruction => instruction.Calls(compressedTextureLoader)) ||
    roomIconInstructions.Count(instruction => instruction.Calls(managedTextureLoader)) != 2)
    throw new InvalidOperationException("房间图标及描边都必须使用支持托管皮肤的 Texture2D 加载路径。");
var roomIconTestHarmony = new Harmony("Gurio.SkinChanger.RuntimeTests.RoomIcon");
try
{
    // Compile the patched game method as well as inspecting it, catching invalid IL/type changes.
    roomIconTestHarmony.Patch(roomIconUpdate, transpiler: new HarmonyMethod(roomIconTranspiler));
}
finally
{
    roomIconTestHarmony.Unpatch(roomIconUpdate, HarmonyPatchType.All, roomIconTestHarmony.Id);
}

var hasMonsterCategory = skinServiceType.GetMethod("HasMonsterSkinCategory") ??
                         throw new InvalidOperationException("外观菜单无法判定怪物的分类优先级。");
var monsterCategories = (Dictionary<string, List<string>>)skinConfigType
    .GetProperty("MonsterSkinCategoryGroups")!.GetValue(testConfig)!;
monsterCategories["act:test"] = ["monster:test", "boss:test"];
foreach (var monsterGroup in new[] { "monster:test", "BOSS:TEST" })
{
    if (hasMonsterCategory.Invoke(null, new object[] { monsterGroup }) is not true)
        throw new InvalidOperationException("普通怪物与 Boss 均应支持跟随分类。");
}
if (hasMonsterCategory.Invoke(null, new object[] { "character:test" }) is not false)
    throw new InvalidOperationException("角色不应出现怪物跟随分类选项。");
monsterCategories.Remove("act:test");
var inheritMonsterId = (string)skinServiceType.GetField("InheritMonsterSelectionId")!.GetRawConstantValue()!;
var applyVisualSelection = skinServiceType.GetMethod("ApplySelection")!;
if (applyVisualSelection.Invoke(null, new object[] { "unregistered:monster", inheritMonsterId }) is not false ||
    skinServiceType.GetProperty("LastError")!.GetValue(null) as string !=
        "怪物 unregistered:monster 不属于已登记的图鉴分类。")
    throw new InvalidOperationException("跟随分类必须路由到地区优先级，不能作为一个皮肤素材 ID 应用。");

var nativeBossMapRefresh = appearanceRuntimeType.GetMethod(
    "RefreshNativeBossMapPoint",
    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
if (nativeBossMapRefresh == null ||
    nativeBossMapRefresh.GetParameters() is not
        [{ ParameterType: var nativeBossPointType }, { ParameterType: var runStateType }] ||
    nativeBossPointType != typeof(NBossMapPoint) ||
    runStateType.FullName != "MegaCrit.Sts2.Core.Runs.IRunState")
{
    throw new InvalidOperationException(
        "Boss 地图大图标必须能从当前游戏资源重建；仅重放 DLL 皮肤回调会漏掉纯资源皮肤。 ");
}

var bossMapPointPresentationPatch = RequirePatchType(
    "STS2SkinChanger.Ui.BossMapPointSkinPresentationPatch",
    "缺少 Boss 地图大图标的托管初始化补丁；新生成的地图节点不会应用当前皮肤。");
var bossMapPointPostfix = RequirePatchMethod(bossMapPointPresentationPatch, "Postfix");
if (bossMapPointPostfix.GetParameters() is not [{ ParameterType: var bossMapPointType }] ||
    bossMapPointType != typeof(NBossMapPoint))
{
    throw new InvalidOperationException(
        "Boss 地图大图标初始化必须把当前 NBossMapPoint 交给统一的可逆皮肤流程。");
}

var managedBossReadyTarget = managedLoaderType.GetMethod(
    "IsNodeReadyPresentationTarget",
    BindingFlags.Static | BindingFlags.NonPublic) ??
    throw new InvalidOperationException("找不到第三方场景初始化隔离判定。");
var bossReady = AccessTools.Method(typeof(NBossMapPoint), nameof(NBossMapPoint._Ready)) ??
                throw new InvalidOperationException("当前游戏版本缺少 NBossMapPoint._Ready。");
if (managedBossReadyTarget.Invoke(null, [bossReady]) is not true)
{
    throw new InvalidOperationException(
        "第三方 Boss 地图 _Ready 补丁必须由 Skin Changer 隔离并可逆重放；" +
        "否则切离 CZN 后会残留其地图大图标。");
}

var multiplayerMerchantPatch = RequirePatchType(
    "STS2SkinChanger.Core.MultiplayerMerchantPlayerVisualIsolationPatch",
    "缺少商店多人角色外观隔离补丁；同角色玩家会全部显示本机选择的皮肤。");
var merchantTarget = (MethodBase?)RequirePatchMethod(multiplayerMerchantPatch, "TargetMethod")
    .Invoke(null, null);
if (merchantTarget?.DeclaringType != typeof(NMerchantRoom) ||
    merchantTarget.Name != "AfterRoomIsLoaded")
{
    throw new InvalidOperationException(
        "商店多人隔离必须接管 NMerchantRoom.AfterRoomIsLoaded 的逐玩家创建过程。");
}
var merchantIsolationPrefix = RequirePatchMethod(multiplayerMerchantPatch, "Prefix");
var merchantIsolationParameters = merchantIsolationPrefix.GetParameters();
if (merchantIsolationPrefix.ReturnType != typeof(bool) ||
    merchantIsolationParameters.Length != 3 ||
    merchantIsolationParameters.Any(parameter =>
        parameter.Name == null ||
        !parameter.Name.StartsWith("___", StringComparison.Ordinal) ||
        AccessTools.Field(typeof(NMerchantRoom), parameter.Name[3..])?.FieldType !=
        parameter.ParameterType))
{
    throw new InvalidOperationException(
        "商店多人隔离必须完整替代原创建循环，并保留玩家、容器和可视列表三个原字段。");
}

var restCreatePatch = RequirePatchType(
    "STS2SkinChanger.Core.MultiplayerRestSiteCreateScopePatch",
    "缺少休息点角色创建隔离补丁；远端玩家会复用本机角色皮肤。");
RequirePlayerScopePatch(restCreatePatch, typeof(Player));

var restReadyPatch = RequirePatchType(
    "STS2SkinChanger.Core.MultiplayerRestSiteReadyScopePatch",
    "缺少休息点角色初始化隔离补丁；延迟加载的骨骼和素材会窜用本机皮肤。");
RequirePlayerScopePatch(restReadyPatch, typeof(NRestSiteCharacter));

var handReadyPatch = RequirePatchType(
    "STS2SkinChanger.Core.MultiplayerTreasureHandReadyScopePatch",
    "缺少遗物宝箱手部初始贴图隔离补丁；远端玩家会显示本机皮肤的手。");
RequirePlayerScopePatch(handReadyPatch, typeof(NHandImage));

var handMovePatch = RequirePatchType(
    "STS2SkinChanger.Core.MultiplayerTreasureHandMoveScopePatch",
    "缺少遗物争夺动作贴图隔离补丁；石头剪刀布动作会重新窜回本机皮肤。");
var handMoveTarget = (MethodBase?)RequirePatchMethod(handMovePatch, "TargetMethod")
    .Invoke(null, null);
if (handMoveTarget?.DeclaringType != typeof(NHandImage) ||
    handMoveTarget.Name != "SetTextureToFightMove")
{
    throw new InvalidOperationException(
        "遗物争夺动作隔离必须覆盖 NHandImage.SetTextureToFightMove。");
}
RequirePlayerScopePatch(handMovePatch, typeof(NHandImage));

var cardRewardPreloadPatch = RequirePatchType(
    "STS2SkinChanger.Ui.CardRewardPortraitPreloadPatch",
    "缺少卡牌奖励批量卡图预载补丁；奖励牌会逐张扩展同一个隔离资源包并造成明显卡顿。");
var cardRewardPreloadTarget = (MethodBase?)RequirePatchMethod(
        cardRewardPreloadPatch,
        "TargetMethod")
    .Invoke(null, null);
if (cardRewardPreloadTarget?.DeclaringType != typeof(NCardRewardSelectionScreen) ||
    cardRewardPreloadTarget.Name != nameof(NCardRewardSelectionScreen.RefreshOptions))
{
    throw new InvalidOperationException(
        "卡牌奖励批量预载必须覆盖 NCardRewardSelectionScreen.RefreshOptions，包含首次打开和刷新奖励两条路径。");
}
var cardRewardPreloadPrefix = RequirePatchMethod(cardRewardPreloadPatch, "Prefix");
var cardRewardPreloadParameters = cardRewardPreloadPrefix.GetParameters();
if (cardRewardPreloadParameters.Length != 1 ||
    cardRewardPreloadParameters[0].ParameterType != typeof(IReadOnlyList<CardCreationResult>))
{
    throw new InvalidOperationException(
        "卡牌奖励批量预载必须一次接收整组 CardCreationResult，不能退回逐张建立隔离包。");
}

var skinCatalogType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Catalog.SkinCatalog") ??
                      throw new InvalidOperationException("找不到皮肤目录类型。");
var skinOptionType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Catalog.SkinOption") ??
                     throw new InvalidOperationException("找不到皮肤选项类型。");
var compositionSourcesProperty = skinOptionType.GetProperty(
    "CompositionSourceOptionIds",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
if (compositionSourcesProperty?.PropertyType != typeof(IReadOnlyList<string>))
{
    throw new InvalidOperationException(
        "虚拟合并皮肤必须保留有序原始来源，供头像、动态行为、本地化和多人同步共同解析。");
}
var compositionProvidersProperty = skinOptionType.GetProperty(
    "CompositionSourceProviderIds",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
if (compositionProvidersProperty?.PropertyType != typeof(IReadOnlyList<string>))
{
    throw new InvalidOperationException(
        "虚拟合并皮肤必须保留每个来源的提供者，避免私有依赖和共享遗物跨 Mod 串用。");
}

foreach (var methodName in new[]
         {
             "SynchronizeCharacterSkinCompositions",
             "GetRawCharacterOptions",
             "GetCompositionSourceOptionIds",
             "GetSelectionProviderIds",
             "SelectionUsesVisualProvider"
         })
{
    if (skinCatalogType.GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) == null)
    {
        throw new InvalidOperationException($"皮肤目录缺少合并皮肤边界：{methodName}。");
    }
}

foreach (var methodName in new[]
         {
             "GetCharacterSkinOptions",
             "GetRawCharacterSkinOptions",
             "GetCharacterSkinCompositions",
             "SaveCharacterSkinComposition",
             "DeleteCharacterSkinComposition"
         })
{
    if (skinServiceType.GetMethod(
            methodName,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
    {
        throw new InvalidOperationException($"皮肤服务缺少合并皮肤边界：{methodName}。");
    }
}

var buildSelectorMethod = contextualControlsType.GetMethod(
                              "BuildSelector",
                              BindingFlags.Static | BindingFlags.NonPublic) ??
                          throw new InvalidOperationException("找不到皮肤下拉框构建方法。");
if (buildSelectorMethod.GetParameters().Length != 0)
{
    throw new InvalidOperationException(
        "角色皮肤选择器不能再保留独立头像控件参数；头像必须与普通皮肤走同一选择。");
}

foreach (var removedMethodName in new[]
         {
             "GetCharacterIconSelection",
             "ApplyCharacterIconSelection"
         })
{
    if (skinServiceType.GetMethod(
            removedMethodName,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) != null)
    {
        throw new InvalidOperationException(
            $"独立头像写入 API {removedMethodName} 仍然存在，会让头像与角色皮肤再次分叉。");
    }
}

foreach (var removedCatalogMethodName in new[]
         {
             "GetCharacterIconOptions",
             "IsCharacterIconOnlyOption",
             "CharacterIconOptionContainsResource"
         })
{
    if (skinCatalogType.GetMethod(
            removedCatalogMethodName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null)
    {
        throw new InvalidOperationException(
            $"皮肤目录仍暴露独立头像来源接口：{removedCatalogMethodName}；头像包必须只是普通角色皮肤。");
    }
}

var compositionControlsType = typeof(Entry).Assembly.GetType(
                                  "STS2SkinChanger.Ui.CharacterSkinCompositionControls") ??
                              throw new InvalidOperationException(
                                  "缺少选角界面的角色皮肤合并编辑器。");
var compositionShowMethod = compositionControlsType.GetMethod(
                                "Show",
                                BindingFlags.Static | BindingFlags.Public |
                                BindingFlags.NonPublic) ??
                            throw new InvalidOperationException(
                                "角色皮肤合并编辑器缺少 Show 入口。");
if (compositionShowMethod.GetParameters().Length != 3)
{
    throw new InvalidOperationException(
        "角色皮肤合并编辑器 Show 必须接收选角界面、当前角色分组和刷新回调。");
}

var modTextType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Core.ModText") ??
                  throw new InvalidOperationException("找不到 ModText。");
var compositionEditorStateType = compositionControlsType.GetNestedType("EditorState", BindingFlags.NonPublic)!;
var compositionEditorState = Activator.CreateInstance(compositionEditorStateType, new object?[] { null, null, null, null })!;
var confirmCompositionDelete = compositionEditorStateType.GetMethod("TryConfirmDelete") ??
                               throw new InvalidOperationException("合并皮肤删除缺少二次确认。");
var editingCompositionId = compositionEditorStateType.GetProperty("EditingCompositionId")!;
editingCompositionId.SetValue(compositionEditorState, "composition:first");
if ((bool)confirmCompositionDelete.Invoke(compositionEditorState, null)!)
    throw new InvalidOperationException("首次点击删除不能直接删除合并皮肤。");
if (!(bool)confirmCompositionDelete.Invoke(compositionEditorState, null)!)
    throw new InvalidOperationException("第二次点击删除应确认当前合并皮肤。");
if ((bool)confirmCompositionDelete.Invoke(compositionEditorState, null)!)
    throw new InvalidOperationException("删除确认只能使用一次。");
editingCompositionId.SetValue(compositionEditorState, "composition:second");
if ((bool)confirmCompositionDelete.Invoke(compositionEditorState, null)!)
    throw new InvalidOperationException("切换合并皮肤后不能沿用旧的删除确认。");
compositionControlsType.GetMethod("ResetDraft", BindingFlags.Static | BindingFlags.NonPublic)!
    .Invoke(null, new[] { compositionEditorState });
editingCompositionId.SetValue(compositionEditorState, "composition:second");
if ((bool)confirmCompositionDelete.Invoke(compositionEditorState, null)!)
    throw new InvalidOperationException("重开编辑器后必须重新确认删除。");
var compositionTextNames = new[]
{
    "CharacterSkinMerge",
    "NewCharacterSkinMerge",
    "CharacterSkinMergeName",
    "HideMergedSkinSources",
    "SaveCharacterSkinMerge",
    "DeleteCharacterSkinMerge",
    "ConfirmDeleteCharacterSkinMerge",
    "CharacterSkinSourceUnavailable",
    "CharacterSkinMergeNeedsSource"
};
foreach (var textName in compositionTextNames)
{
    if (!Enum.GetNames(modTextType).Contains(textName, StringComparer.Ordinal))
    {
        throw new InvalidOperationException($"角色皮肤合并缺少本地化键：{textName}。");
    }
}

if (Enum.GetNames(modTextType).Contains("CharacterIcon", StringComparer.Ordinal) ||
    Enum.GetNames(modTextType).Contains("FollowCharacterSkin", StringComparer.Ordinal))
{
    throw new InvalidOperationException("独立头像文本仍然存在，头像尚未完全并入角色皮肤。");
}

var modLocalizationType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Core.ModLocalization") ??
                          throw new InvalidOperationException("找不到 ModLocalization。");
var compositionPacksField = modLocalizationType.GetField(
                                "CharacterSkinCompositionPacks",
                                BindingFlags.Static | BindingFlags.NonPublic) ??
                            throw new InvalidOperationException(
                                "缺少角色皮肤合并的多语言文本包。");
var compositionPacks = compositionPacksField.GetValue(null) as System.Collections.IDictionary ??
                       throw new InvalidOperationException(
                           "角色皮肤合并的多语言文本包类型无效。");
if (compositionPacks.Count != 15)
{
    throw new InvalidOperationException(
        $"角色皮肤合并必须覆盖 15 种语言，当前只有 {compositionPacks.Count} 种。");
}

foreach (System.Collections.DictionaryEntry pack in compositionPacks)
{
    var values = pack.Value!.GetType().GetProperties()
        .Where(property => property.PropertyType == typeof(string))
        .Select(property => property.GetValue(pack.Value) as string)
        .ToArray();
    if (values.Length < compositionTextNames.Length ||
        values.Any(string.IsNullOrWhiteSpace))
    {
        throw new InvalidOperationException(
            $"角色皮肤合并语言 {pack.Key} 存在空白或缺失文本。");
    }
}

Gate.Run("CardPresentationLifecycleTests", () => CardPresentationLifecycleTests.Run());
Gate.Run("CardPriorityPerformanceTests", () => CardPriorityPerformanceTests.Run());
Gate.Run("ExportedCardSurfaceTests", () => ExportedCardSurfaceTests.Run());
Gate.Run("StatefulCardArtTests", () => StatefulCardArtTests.CheckObservers());
Gate.Run("GitHubFolderSwapTests", () => GitHubFolderSwapTests.Run());
Gate.Run("MlmLaunchPlanSyncTests", () => MlmLaunchPlanSyncTests.Run());
Gate.Run("DeferredDispatchTests", () => DeferredDispatchTests.Run());
Gate.Run("HalfHpProviderIsolationTests", () => HalfHpProviderIsolationTests.Run());
Gate.Run("TwinAssemblyBehaviorDelegationTests", () => TwinAssemblyBehaviorDelegationTests.Run());
Gate.Run("PostReviewFixesTests", () => PostReviewFixesTests.Run());
Gate.Run("LifecycleCharacterPresentationTests", () => LifecycleCharacterPresentationTests.Run());
Gate.Run("CompanionManualChoiceTests", () => CompanionManualChoiceTests.Run());
Gate.Run("InRunCompanionFollowDropdownTests", () => InRunCompanionFollowDropdownTests.Run());
Gate.Run("CompanionImpostorFollowOwnershipTests", () => CompanionImpostorFollowOwnershipTests.Run());
Gate.Run("BlueWitchCompanionGateTests", () => BlueWitchCompanionGateTests.Run());
Gate.Run("TomJerryOstyCompatTests", () => TomJerryOstyCompatTests.Run());
Gate.Run("InsatiableMonsterDefaultTests", () => InsatiableMonsterDefaultTests.Run());
Gate.Run("CompatReviewFixesTests", () => CompatReviewFixesTests.Run());
Gate.Run("ExternalReflectionApiContractTests", () => ExternalReflectionApiContractTests.Run());
Gate.Run("MultiplayerSharedOstyFollowTests", () => MultiplayerSharedOstyFollowTests.Run());
Gate.Run("MultiplayerConfigMigrationTests", () => MultiplayerConfigMigrationTests.Run());
Gate.Run("LjhcxSkinCompatTests", () => LjhcxSkinCompatTests.Run());
Gate.Run("SingleplayerCompanionPreviewAndRestTests", () => SingleplayerCompanionPreviewAndRestTests.Run());
Gate.Run("JoanStagePaletteTests", () => JoanStagePaletteTests.RunOffline());
Gate.Run("CardLibraryMemoryTests", () => CardLibraryMemoryTests.Run());
Gate.Run("SignatureCardCompatTests", () => SignatureCardCompatTests.Run());
Gate.Run("RunLoadReadinessAndPortraitTests", () => RunLoadReadinessAndPortraitTests.Run());
Gate.Run("OstyPlacementAndInspectSignatureTests", () => OstyPlacementAndInspectSignatureTests.Run());
Gate.Run("MerchantRoomLocalSlotOwnershipGateTests", () => MerchantRoomLocalSlotOwnershipGateTests.Run());
Gate.Run("CompanionReviveOwnershipGateTests", () => CompanionReviveOwnershipGateTests.Run());
Gate.Run("CompanionCombatHitAndInlineGateTests", () => CompanionCombatHitAndInlineGateTests.Run());
Gate.Run("InspectSignatureSwitchClickTests", () => InspectSignatureSwitchClickTests.Run());
Gate.Run("AncientStartupPriorityTests", () => AncientStartupPriorityTests.Run());
Gate.Run("BlitzMerchantOwnershipOverlayTests", () => BlitzMerchantOwnershipOverlayTests.Run());
Gate.Run("NoPckDirectCharacterRuntimeTests", () => NoPckDirectCharacterRuntimeTests.Run());
Gate.Run("FakeMerchantMultiplayerSeatTests", () => FakeMerchantMultiplayerSeatTests.Run());
Gate.Run("NonCombatTeammateSkinAndLogConvergenceTests", () => NonCombatTeammateSkinAndLogConvergenceTests.Run());
Gate.Run("RedHoodRoomOwnershipTests", () => RedHoodRoomOwnershipTests.Run());
Gate.Run("AncientRuntimeImageTests", () => AncientRuntimeImageTests.Run());
Gate.Run("ProviderCardDeactivationCleanupTests", () => ProviderCardDeactivationCleanupTests.Run());
Console.WriteLine("Skin Changer runtime patch target tests passed.");
Gate.Run("RequiredLibraryVisualGuardTests", () => RequiredLibraryVisualGuardTests.Run(args));
Gate.Run("WorkshopTests", () => WorkshopTests.Run());
}
catch
{
    fullSuiteFailed = true;
    throw;
}
finally
{
    var (_, failCount, notRunCount, _, _) = Gate.PrintReport();
    if (!fullSuiteFailed && (failCount > 0 || notRunCount > 0))
    {
        System.Environment.ExitCode = 1;
    }
}

if (!fullSuiteFailed && System.Environment.ExitCode == 0)
{
    Console.WriteLine("Workshop policy tests passed.");
}

static Type RequirePatchType(string name, string error) =>
    typeof(Entry).Assembly.GetType(name) ?? throw new InvalidOperationException(error);

static MethodInfo RequirePatchMethod(Type patchType, string methodName) =>
    patchType.GetMethod(
        methodName,
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ??
    throw new InvalidOperationException($"找不到 {patchType.Name}.{methodName}。");

static void RequirePlayerScopePatch(Type patchType, Type ownerType)
{
    var prefix = RequirePatchMethod(patchType, "Prefix");
    var prefixParameters = prefix.GetParameters();
    if (prefix.ReturnType != typeof(void) ||
        prefixParameters.Length != 2 ||
        prefixParameters[0].ParameterType != ownerType ||
        prefixParameters[1].ParameterType != typeof(IDisposable).MakeByRefType())
    {
        throw new InvalidOperationException(
            $"{patchType.Name} 必须在整个调用期间保存对应玩家的皮肤上下文。");
    }

    var finalizer = RequirePatchMethod(patchType, "Finalizer");
    var finalizerParameters = finalizer.GetParameters();
    if (finalizer.ReturnType != typeof(Exception) ||
        finalizerParameters.Length != 2 ||
        finalizerParameters[0].ParameterType != typeof(Exception) ||
        finalizerParameters[1].ParameterType != typeof(IDisposable))
    {
        throw new InvalidOperationException(
            $"{patchType.Name} 必须用 Harmony finalizer 在成功和异常路径都释放皮肤上下文。");
    }
}
