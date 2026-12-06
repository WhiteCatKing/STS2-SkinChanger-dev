using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;
using CoreRestSiteCoordinator = STS2SkinChanger.Core.RestSiteCompanionCoordinator;

internal static class MultiplayerSharedOstyFollowTests
{
    private static bool SkipLog() => false;

    internal static void Run()
    {
        var assembly = typeof(Entry).Assembly;
        var sync = typeof(MultiplayerSkinSync);
        var service = typeof(SkinService);
        var configType = assembly.GetType("STS2SkinChanger.Core.SkinConfig", true)!;
        var configProperty = AccessTools.Property(service, "Config");
        var catalogProperty = AccessTools.Property(service, "Catalog");
        var configLoadedField = AccessTools.Field(service, "_configLoaded");
        var previousConfig = configProperty.GetValue(null);
        var previousCatalog = catalogProperty.GetValue(null);
        var previousConfigLoaded = configLoadedField.GetValue(null);

        var syncFieldNames = new[]
        {
            "_netService", "_inRun", "_hasActiveRunAppearanceState",
            "_activeRunIdentity", "_activeLocalPlayerId", "_activeRecordPath",
            "_suspendedRunIdentity", "_suspendedLocalPlayerId", "_activeRunEnded", "_pendingSavedRun"
        };
        var previousSyncFields = syncFieldNames.ToDictionary(
            name => name,
            name => AccessTools.Field(sync, name).GetValue(null));
        var previousRecordPathResolver = MultiplayerRunAppearanceStore.RecordPathResolverForTests;

        var baseline = (IDictionary)AccessTools.Field(sync, "BaselineSelections").GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(sync, "TeammateBodySnapshots").GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var manual = (IDictionary)AccessTools.Field(sync, "ManualSelections").GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var manualCompanions = (IDictionary)AccessTools.Field(sync, "ManualCompanionSelections").GetValue(null)!;
        var oldManualCompanions = manualCompanions.Cast<DictionaryEntry>().ToArray();
        var petChoices = AccessTools.Field(sync, "PetSkinChoices").GetValue(null)!;
        var petChoicesType = petChoices.GetType();
        var petChoiceType = sync.GetNestedType("PetSkinChoice", BindingFlags.NonPublic)!;
        var addOrUpdatePetChoice = petChoicesType.GetMethod("AddOrUpdate")!;
        var removePetChoice = petChoicesType.GetMethod("Remove", [typeof(Creature)])!;
        var allowVisualFactory = AccessTools.DeclaredMethod(
            typeof(RedHoodCompanionCompat),
            "AllowVisualFactory",
            [typeof(Creature), typeof(bool).MakeByRefType()])!;

        var harmony = new Harmony("tests.multiplayer-local-only-and-fixes");
        var localOsty = CreateRemoteOsty(101UL, out var localOwner);
        var localSecondOsty = CreateRemoteOsty(101UL, out _);
        var remoteOsty = CreateRemoteOsty(202UL, out var remoteOwner);
        var secondRoomOsty = CreateRemoteOsty(202UL, out _);
        var teammateBOsty1 = CreateRemoteOsty(303UL, out var teammateBOwner);
        var teammateBOsty2 = CreateRemoteOsty(303UL, out _);
        var teammateBOsty3 = CreateRemoteOsty(303UL, out _);
        try
        {
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = _ => null;
            foreach (var method in assembly.GetType("STS2SkinChanger.Core.ModLog", true)!
                         .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(m => m.Name is "Info" or "Warn" or "Error"))
            {
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(SkipLog)));
            }

            var catalog = CreateCatalog();
            catalogProperty.SetValue(null, catalog);
            var host = DispatchProxy.Create<INetHostGameService, AppearanceHostProxy>();
            AccessTools.Field(sync, "_netService").SetValue(null, host);
            AccessTools.Field(sync, "_inRun").SetValue(null, true);
            AccessTools.Field(sync, "_hasActiveRunAppearanceState").SetValue(null, true);
            baseline.Clear();
            snapshots.Clear();
            manual.Clear();
            manualCompanions.Clear();

            // 1. Rule 2.2: Local companion switches (decoupled / standalone Osty / Poro / Impostor / GameDefault)
            //    apply ONLY to the local player (101); an un-overridden teammate (202, RedHood body) ALWAYS
            //    follows their own effective body and displays "Follow character skin".
            SetConfig(configProperty, configLoadedField, configType, """
                {"CompanionSelectionDecoupled":true,
                 "CompanionProviderVariantId":"redhood_bot01",
                 "Selections":{"necrobinder":"BlueWitchNecrobinder","osty":"other_osty"}}
                """);
            catalog.CompanionAutoFollow = false;
            snapshots[(202UL, "NECROBINDER")] = ("necrobinder", "RedHoodNecrobinder");
            using (var scope = MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(scope != null &&
                        MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId,
                    "队友随从作用域必须显式写入推导结果，阻断本机独立 osty（如特莉波卡）穿透。");
                Require(!MultiplayerSkinSync.HasIndependentOsty(remoteOsty),
                    "规则 2.2：本机随从已解耦（独立奥斯提/魄罗）时，未手选随从的队友奥斯提仍必须默认跟随该队友本体。");
                Require(!RedHoodCompanionCompat.UsesIndependentOsty(remoteOsty),
                    "本机解耦不得阻止小红帽队友默认随从放行作者随从工厂。");
                var factoryArgs = new object?[] { remoteOsty, false };
                Require((bool)allowVisualFactory.Invoke(null, factoryArgs)!,
                    "小红帽队友奥斯提默认跟随时 AllowVisualFactory 必须返回 true 放行。");
                Require(MultiplayerSkinSync.GetSelectionForCreature(remoteOsty, "osty") == OstySkinChoices.FollowOwnerOptionId,
                    "未手选随从的队友奥斯提下拉必须显示“跟随角色皮肤”，不得回退本机配置。");
                Require(!RedHoodCompanionCompat.ShouldSuppressAuthorRestPoroForOwner(remoteOwner),
                    "本机解耦为独立随从时，火堆不得误压制小红帽队友的作者魄罗。");
            }

            // Local player 101 STILL obeys local decoupled explicit Game Default (__base__) and blocks owner suite companion!
            SetConfig(configProperty, configLoadedField, configType, """
                {"CompanionSelectionDecoupled":true,
                 "Selections":{"necrobinder":"RedHoodNecrobinder","osty":"__base__"}}
                """);
            catalog.CompanionAutoFollow = false;
            Require(MultiplayerSkinSync.HasIndependentOsty(localOsty) &&
                    RedHoodCompanionCompat.UsesIndependentOsty(localOsty) &&
                    MultiplayerSkinSync.GetSelectionForCreature(localOsty, "osty") == SkinCatalog.BaseOptionId,
                "本机解耦并显式选游戏默认（__base__）时，本机奥斯提必须与跟随区分，挡住本机小红帽随从。");
            var localBlockedFactoryArgs = new object?[] { localOsty, false };
            Require(!(bool)allowVisualFactory.Invoke(null, localBlockedFactoryArgs)! && (bool)localBlockedFactoryArgs[1]!,
                "本机显式游戏默认时 AllowVisualFactory 前缀必须返回 false 且置 __result=true 拦截作者工厂。");
            Require(!MultiplayerSkinSync.HasIndependentOsty(remoteOsty) &&
                    MultiplayerSkinSync.GetSelectionForCreature(remoteOsty, "osty") == OstySkinChoices.FollowOwnerOptionId,
                "本机显式游戏默认只作用于本机，不得影响未手选随从的队友 202。");

            // 2. Two same-class teammates A(202) and B(303) + cross-battle summons:
            //    Selecting other_osty for teammate B(303) persists across battle 1, 2, 3 summons of B,
            //    leaving A(202), B's body, and local 101 untouched; returning to Follow reads B's effective body;
            //    explicit GameDefault (__base__) blocks author companion without reverting to Follow.
            SetConfig(configProperty, configLoadedField, configType, """
                {"CompanionSelectionDecoupled":true,
                 "Selections":{"necrobinder":"BlueWitchNecrobinder","osty":"other_osty"}}
                """);
            snapshots[(202UL, "NECROBINDER")] = ("necrobinder", "RedHoodNecrobinder");
            snapshots[(303UL, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
            manual[(303UL, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
            manualCompanions[(303UL, "osty")] = "other_osty";

            foreach (var bSummon in new[] { teammateBOsty1, teammateBOsty2, teammateBOsty3 })
            {
                using (MultiplayerSkinSync.BeginCreatureSelectionScope(bSummon))
                {
                    var own = MultiplayerSkinSync.ResolveCreatureVisualOwnership(bSummon);
                    Require(own.IsIndependentCompanion && !own.FollowsOwnerBody &&
                            own.EffectiveSelection == "other_osty" &&
                            MultiplayerSkinSync.GetScopedSelection("osty") == "other_osty" &&
                            MultiplayerSkinSync.GetSelectionForCreature(bSummon, "osty") == "other_osty",
                        "规则 2.2：给队友 B(303) 选独立随从 other_osty 后，本场及换两场战斗新召唤的同组随从都必须保持 other_osty。");
                }
            }
            Require(!MultiplayerSkinSync.HasIndependentOsty(remoteOsty) &&
                    MultiplayerSkinSync.ResolveCreatureVisualOwnership(remoteOsty).EffectiveBehaviorProviderId == "RedHoodNecrobinder" &&
                    MultiplayerSkinSync.ResolveCreatureVisualOwnership(teammateBOwner.Creature).EffectiveSelection == TomJerryOstyCompat.ProviderId &&
                    MultiplayerSkinSync.ResolveCreatureVisualOwnership(localOwner.Creature).EffectiveSelection == "BlueWitchNecrobinder",
                "修改队友 B(303) 的随从绝不能影响队友 A(202) 的本体/随从、队友 B 本体或本机 101 本体。");

            // Teammate B explicit GameDefault (__base__): blocks TomJerry author companion in both combat and rest site!
            manualCompanions[(303UL, "osty")] = SkinCatalog.BaseOptionId;
            foreach (var bSummon in new[] { teammateBOsty1, teammateBOsty2 })
            {
                using (MultiplayerSkinSync.BeginCreatureSelectionScope(bSummon))
                {
                    var own = MultiplayerSkinSync.ResolveCreatureVisualOwnership(bSummon);
                    Require(own.IsIndependentCompanion && !own.FollowsOwnerBody &&
                            own.EffectiveSelection == SkinCatalog.BaseOptionId &&
                            own.EffectiveBehaviorProviderId == null &&
                            MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId &&
                            MultiplayerSkinSync.GetSelectionForCreature(bSummon, "osty") == SkinCatalog.BaseOptionId,
                        "队友 B 随从显式选游戏原版（__base__）必须整局保持原版且绝不继承主人（猫和老鼠）作者行为。");
                }
            }
            Require(TomJerryOstyCompat.ResolveRestSiteSelection(teammateBOwner) == null,
                "队友 B 随从显式选原版时，火堆（无 Creature）也必须阻断汤姆挂载。");
            Require(RedHoodCompanionCompat.ShouldSuppressAuthorRestPoroForOwner(teammateBOwner),
                "队友随从显式选原版时，火堆必须压制作者自带火堆魄罗。");

            // Teammate B returns to FollowOwner (key removed): reads ONLY B's effective body (TomJerry), NOT local BlueWitch/other_osty!
            manualCompanions.Remove((303UL, "osty"));
            using (var scope = MultiplayerSkinSync.BeginCreatureSelectionScope(teammateBOsty2))
            {
                Require(scope != null &&
                        MultiplayerSkinSync.GetScopedSelection("necrobinder") == TomJerryOstyCompat.ProviderId &&
                        MultiplayerSkinSync.GetScopedSelection("osty") == TomJerryOstyCompat.ProviderId &&
                        !MultiplayerSkinSync.HasIndependentOsty(teammateBOsty2) &&
                        MultiplayerSkinSync.GetSelectionForCreature(teammateBOsty2, "osty") == OstySkinChoices.FollowOwnerOptionId,
                    "队友 B 随从切回“跟随角色皮肤”后必须只读 B 的有效本体（猫和老鼠），绝不受本机解耦开关影响。");
            }
            Require(TomJerryOstyCompat.ResolveRestSiteSelection(teammateBOwner) == TomJerryOstyCompat.ProviderId,
                "队友 B 随从切回跟随时，火堆必须随 B 本体（猫和老鼠）解析出剑客汤姆。");

            // 3. Compat entries zero-fallback verification (BlueWitch, BlueWitchHand, TomJerry, Poro, Orchis, ReplaceCreatedVisuals).
            VerifyCompanionCompatNoLocalFallback(
                catalog,
                localOwner,
                remoteOwner,
                remoteOsty,
                teammateBOwner,
                teammateBOsty1,
                snapshots,
                manual,
                manualCompanions);

            // 4. Local multi-pet per-creature PetSkinChoices still isolates sibling local summons!
            SetConfig(configProperty, configLoadedField, configType, """
                {"CompanionSelectionDecoupled":true,
                 "Selections":{"necrobinder":"BlueWitchNecrobinder","osty":"other_osty"}}
                """);
            addOrUpdatePetChoice.Invoke(petChoices,
                [localOsty, Activator.CreateInstance(petChoiceType, ["osty", SkinCatalog.BaseOptionId])!]);
            Require(MultiplayerSkinSync.ResolveCreatureVisualOwnership(localOsty).EffectiveSelection == SkinCatalog.BaseOptionId &&
                    MultiplayerSkinSync.ResolveCreatureVisualOwnership(localSecondOsty).EffectiveSelection == "other_osty",
                "本机多同类随从的逐只 PetSkinChoices 能力必须保留，只影响指定那一只本机随从。");
            removePetChoice.Invoke(petChoices, [localOsty]);
            manualCompanions.Clear();
            snapshots.Clear();
            manual.Clear();

            // 5. Issue #15 body activation: pack B used only as companion locally, but manually picked as body for teammate.
            var localOnlyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["necrobinder"] = "BlueWitchNecrobinder",
                ["osty"] = TomJerryOstyCompat.ProviderId
            };
            var teammateBodyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["necrobinder"] = TomJerryOstyCompat.ProviderId
            };
            Require(catalog.IsCompanionOnlyProviderSelection(TomJerryOstyCompat.ProviderId, localOnlyMap),
                "仅本机随从选中猫和老鼠时，仍应判定为仅随从提供者以防串皮。");
            Require(!catalog.IsCompanionOnlyProviderSelection(TomJerryOstyCompat.ProviderId, [localOnlyMap, teammateBodyMap]),
                "本机仅作随从但手选给队友当本体时，不能再把该提供者误判为仅随从并剔除激活。");

            // 6. Legacy receive-only compat (ID 254, ModTypes exclusion, no ToId patch, per-service handler lifecycle).
            VerifyLegacyReceiveOnlyCompat();

            // 7. Issue #12 + Review Issue 2: RemoteRoomSceneLease cache origin proof & RedHood room gating.
            VerifyIssue12RoomSceneLeaseAndRedHoodGating(remoteOwner, manual);

            // 8. Review Issue 3: Targeted room-level _Ready replay in Merchant (teammate) & RestSite (no null wildcard).
            VerifyIssue3TargetedRoomReadyReplay(remoteOwner, manual);

            // 9. Issue #13 / #15: Osty behind-owner z-order helper and dual hook wiring (PositionPlayersAndPets + AddCreature).
            VerifyIssue13OstyZOrder();

            // 10. #555 Combat cross-contamination fixes: resource-only scope recovery (A->B, B->A, B nested in A, exception),
            //     dual character-only fake author factories, outer ownership gates, visual provenance, and companion isolation.
            VerifyCombatCrossContaminationIsolation(
                remoteOwner,
                remoteOsty,
                manual,
                petChoices,
                addOrUpdatePetChoice,
                removePetChoice,
                petChoiceType);

            // 11. #577 Must-Fix 2: Rest-site author callbacks (TomAndJerry + OrchisSkinFix) with two same-class Necrobinders.
            VerifyRestSiteCompanionAuthorCallbacks(remoteOwner, manual, manualCompanions);
        }
        finally
        {
            removePetChoice.Invoke(petChoices, [localOsty]);
            removePetChoice.Invoke(petChoices, [remoteOsty]);
            harmony.UnpatchAll(harmony.Id);
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = previousRecordPathResolver;
            configProperty.SetValue(null, previousConfig);
            catalogProperty.SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(sync, name).SetValue(null, value);
            }
            baseline.Clear();
            foreach (var entry in oldBaseline) baseline.Add(entry.Key, entry.Value);
            snapshots.Clear();
            foreach (var entry in oldSnapshots) snapshots.Add(entry.Key, entry.Value);
            manual.Clear();
            foreach (var entry in oldManual) manual.Add(entry.Key, entry.Value);
            manualCompanions.Clear();
            foreach (var entry in oldManualCompanions) manualCompanions.Add(entry.Key, entry.Value);
        }

        Console.WriteLine("Multiplayer local-only companion, legacy compat, and Issue #12/#13/#15 regression tests passed.");
    }

    private static void VerifyCompanionCompatNoLocalFallback(
        SkinCatalog catalog,
        Player localOwner,
        Player teammateAOwner,
        Creature teammateAOsty,
        Player teammateBOwner,
        Creature teammateBOsty,
        IDictionary snapshots,
        IDictionary manual,
        IDictionary manualCompanions)
    {
        var config = (SkinConfig)SkinService.Config;

        // BlueWitchHandCompat: local decoupled to BlueWitchHand must NOT affect teammate A (FollowOwner),
        // while teammate B explicitly choosing BlueWitchHand resolves to BlueWitchHand.
        config.CompanionSelectionDecoupled = true;
        config.Selections["osty"] = BlueWitchHandCompat.Provider;
        snapshots[(teammateAOwner.NetId, "NECROBINDER")] = ("necrobinder", "BlueWitchNecrobinder");
        manual.Remove((teammateAOwner.NetId, "NECROBINDER"));
        manualCompanions.Remove((teammateAOwner.NetId, "osty"));
        var ostyGroup = catalog.Groups.Single(g => g.Id == "osty");
        var handOption = new SkinOption(BlueWitchHandCompat.Provider, "BlueWitchHand", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: false);
        var orchisOption = new SkinOption(OrchisSkinFixCompat.ProviderId, "Orchis", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true);
        ostyGroup.Options.Add(handOption);
        ostyGroup.Options.Add(orchisOption);
        var tempPoroDir = Path.Combine(Path.GetTempPath(), "sts2sc-poro-uninstall-" + Guid.NewGuid().ToString("N"));
        PckArchive? poroArchive = null;
        var cosmeticIndexes = (List<PckResourceIndex>)AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes").GetValue(catalog)!;
        var necroGroup = catalog.Groups.Single(g => g.Id == "necrobinder");
        var poroOwnerOption = new SkinOption("MockPoroPack", "MockPoro", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true);
        try
        {
            var resolvedA = MultiplayerSkinSync.ResolveCompanionSelection(teammateAOwner, "osty", teammateAOsty);
            Require(resolvedA.FollowsOwnerBody && BlueWitchHandCompat.HandSelectionSource(resolvedA) == null,
                "本机解耦为小魔女手部时，未手选随从的队友 A 不得被套用独立手部。");
            manualCompanions[(teammateBOwner.NetId, "osty")] = BlueWitchHandCompat.Provider;
            var resolvedB = MultiplayerSkinSync.ResolveCompanionSelection(teammateBOwner, "osty", teammateBOsty);
            Require(BlueWitchHandCompat.HandSelectionSource(resolvedB) == BlueWitchHandCompat.Provider,
                "队友 B 明确手选小魔女手部时，HandSelectionSource 必须返回该独立手部。");

            // OrchisSkinFixCompat: local osty=Orchis must NOT allow Orchis Osty hooks onto non-Orchis teammate A,
            // while teammate B with osty=Orchis IS allowed even when local osty is vanilla.
            var allowOrchisCreatureVisuals = AccessTools.DeclaredMethod(typeof(OrchisSkinFixCompat), "AllowCreatureVisuals", [typeof(Creature)])!;
            config.Selections["osty"] = OrchisSkinFixCompat.ProviderId;
            manualCompanions.Remove((teammateAOwner.NetId, "osty"));
            Require(!(bool)allowOrchisCreatureVisuals.Invoke(null, [teammateAOsty])!,
                "本机奥斯提选 Orchis 时，不得放行 Orchis 奥斯提补丁到非 Orchis 的队友 A。");
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            manualCompanions[(teammateBOwner.NetId, "osty")] = OrchisSkinFixCompat.ProviderId;
            Require((bool)allowOrchisCreatureVisuals.Invoke(null, [teammateBOsty])!,
                "队友 B 随从手选 Orchis 时，即使本机奥斯提为原版也必须对队友 B 放行 Orchis 奥斯提补丁。");
            manualCompanions[(teammateBOwner.NetId, "osty")] = SkinCatalog.BaseOptionId;
            Require(!(bool)allowOrchisCreatureVisuals.Invoke(null, [teammateBOsty])!,
                "队友 B 随从显式选原版时，必须拦截 Orchis 奥斯提补丁。");

            // PoroVariantBridge + real PCK uninstall degradation check:
            // Mount a minimal real PCK containing spine_factory.gd + spine42/poro_bot01 -> poro:base works for teammate B
            // (both combat ResolveCompanionSelection and rest-site ResolveRestSiteSkinIdForOwner);
            // after removing that PCK from catalog (simulating pack uninstall), poro:base degrades back to FollowOwner!
            Directory.CreateDirectory(tempPoroDir);
            var poroPckPath = Path.Combine(tempPoroDir, "MockPoroPack.pck");
            PckArchive.Write(poroPckPath, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://MockPoroPack/scripts/spine_factory.gd"] = System.Text.Encoding.UTF8.GetBytes("extends RefCounted\n"),
                ["res://MockPoroPack/spine42/poro_bot01/poro_bot01.spine-json"] = System.Text.Encoding.UTF8.GetBytes("{}")
            });
            poroArchive = PckArchive.Open(poroPckPath);
            var poroMod = new SkinModDescriptor("MockPoroPack", "MockPoroPack", poroPckPath, false, tempPoroDir, true, "MockPoroPack");
            var poroIndex = PckResourceIndex.Build(poroMod, poroArchive, new(StringComparer.OrdinalIgnoreCase), _ => false);
            necroGroup.Options.Add(poroOwnerOption);
            cosmeticIndexes.Add(poroIndex);
            // Reset PoroVariantBridge cached catalog so it discovers the new PCK.
            AccessTools.Field(typeof(PoroVariantBridge), "_catalog").SetValue(null, null);

            config.CompanionProviderVariantId = null;
            manualCompanions[(teammateBOwner.NetId, "osty")] = "poro:base";
            var poroResolved = MultiplayerSkinSync.ResolveCompanionSelection(teammateBOwner, "osty", teammateBOsty);
            Require(poroResolved.Mode == CompanionSelectionMode.ProviderVariant &&
                    poroResolved.ProviderVariantSkinId == "poro_bot01" &&
                    poroResolved.ResourceOptionId == SkinCatalog.BaseOptionId &&
                    PoroVariantBridge.ResolveRestSiteSkinIdForOwner(teammateBOwner) == "poro_bot01" &&
                    PoroVariantBridge.ResolveRestSiteSkinIdForOwner(teammateAOwner) == null,
                "队友 B 随从手选 poro:base 时，战斗解析与火堆解析均应返回 poro_bot01，且不影响队友 A。");

            // Simulate uninstalling MockPoroPack: poro:base must degrade cleanly to FollowOwner (never stay stuck as invalid poro:base)!
            necroGroup.Options.Remove(poroOwnerOption);
            cosmeticIndexes.Remove(poroIndex);
            AccessTools.Field(typeof(PoroVariantBridge), "_catalog").SetValue(null, null);
            var degradedPoro = MultiplayerSkinSync.ResolveCompanionSelection(teammateBOwner, "osty", teammateBOsty);
            Require(degradedPoro.Mode == CompanionSelectionMode.FollowOwner &&
                    degradedPoro.UiOptionId == OstySkinChoices.FollowOwnerOptionId &&
                    PoroVariantBridge.ResolveRestSiteSkinIdForOwner(teammateBOwner) == null,
                "卸载魄罗提供者包后，队友 B 的 poro:base 随从记录必须单条降级回退跟随主人，不得卡在无效变体上。");

            // Verify ContextualSkinControls.ReplaceCreatedVisuals skips local OstyImpostorCompat.OwnsSummonBody inside explicit scoped companion.
            var replaceInstructions = PatchProcessor.GetCurrentInstructions(
                AccessTools.Method(typeof(ContextualSkinControls), "ReplaceCreatedVisuals",
                [typeof(string), typeof(string), typeof(string), typeof(NCreatureVisuals).MakeByRefType(), typeof(NCreatureVisuals)])!);
            var scopeCallIdx = replaceInstructions.FindIndex(i => i.operand is MethodBase m && m.Name == nameof(MultiplayerSkinSync.GetScopedSelections));
            var ownsSummonIdx = replaceInstructions.FindIndex(i => i.operand is MethodBase m && m.Name == nameof(OstyImpostorCompat.OwnsSummonBody));
            Require(scopeCallIdx >= 0 && ownsSummonIdx > scopeCallIdx,
                "ContextualSkinControls.ReplaceCreatedVisuals 必须在检查本机 OstyImpostorCompat.OwnsSummonBody 之前放行显式作用域随从。");

            // Verify localOwner still obeys local Poro variant when decoupled.
            config.CompanionSelectionDecoupled = true;
            config.CompanionProviderVariantId = "redhood_bot01";
            Require(PoroVariantBridge.ResolveRestSiteSkinIdForOwner(localOwner) == "redhood_bot01",
                "本机解耦选择魄罗变体时，本机火堆仍应按本机配置返回 redhood_bot01。");
            config.CompanionProviderVariantId = null;
        }
        finally
        {
            necroGroup.Options.Remove(poroOwnerOption);
            cosmeticIndexes.RemoveAll(idx => idx.Mod.Id == "MockPoroPack");
            AccessTools.Field(typeof(PoroVariantBridge), "_catalog").SetValue(null, null);
            poroArchive?.Dispose();
            try { if (Directory.Exists(tempPoroDir)) Directory.Delete(tempPoroDir, recursive: true); } catch { }
            ostyGroup.Options.Remove(handOption);
            ostyGroup.Options.Remove(orchisOption);
            manualCompanions.Clear();
            config.CompanionProviderVariantId = null;
        }
    }

    private static void VerifyLegacyReceiveOnlyCompat()
    {
        var msg = default(LegacySkinChangerNetMessage);
        Require(!msg.ShouldBroadcast && !msg.ShouldBuffer,
            "旧版兼容接收壳不得广播也不得缓冲。");

        // Must stay excluded from ReflectionHelper.ModTypes automatic numbering.
        var filterPatch = AccessTools.DeclaredMethod(
            typeof(Entry).Assembly.GetType("STS2SkinChanger.DuplicateModelTypeCompatibilityPatch", true)!,
            "Postfix")!;
        object?[] filterArgs = [new[] { typeof(LegacySkinChangerNetMessage), typeof(string) }];
        filterPatch.Invoke(null, filterArgs);
        var filtered = (Type[])filterArgs[0]!;
        Require(!filtered.Contains(typeof(LegacySkinChangerNetMessage)) && filtered.Contains(typeof(string)),
            "LegacySkinChangerNetMessage 必须继续排除在 ReflectionHelper.ModTypes 自动编号之外。");

        // MessageTypes.TryGetMessageType Postfix: only claims 254 when unclaimed; never overwrites claimed IDs.
        var readPostfix = AccessTools.DeclaredMethod(typeof(LegacySkinSyncMessageTypePatch), "Postfix")!;
        object?[] unclaimedArgs = [LegacySkinSyncCompat.ReservedMessageId, null, false];
        readPostfix.Invoke(null, unclaimedArgs);
        Require((bool)unclaimedArgs[2]! && Equals(unclaimedArgs[1], typeof(LegacySkinChangerNetMessage)),
            "未认领的 254 号旧消息必须映射到 LegacySkinChangerNetMessage。");

        object?[] alreadyClaimedArgs = [LegacySkinSyncCompat.ReservedMessageId, typeof(string), true];
        readPostfix.Invoke(null, alreadyClaimedArgs);
        Require((bool)alreadyClaimedArgs[2]! && Equals(alreadyClaimedArgs[1], typeof(string)),
            "游戏类型表已认领的 ID 绝不能被旧包兼容补丁覆盖。");

        object?[] otherIdArgs = [123, null, false];
        readPostfix.Invoke(null, otherIdArgs);
        Require(!(bool)otherIdArgs[2]! && otherIdArgs[1] == null,
            "非 254 的未知消息 ID 不应被旧包兼容补丁认领。");

        // No MessageTypes.ToId write patch and no NetMessageBus.TryDeserializeMessage prefix should exist.
        var assemblyTypes = typeof(Entry).Assembly.GetTypes();
        Require(assemblyTypes.All(t => t.Name is not ("SkinChangerMessageIdWritePatch" or "SkinChangerCapabilityTrailerPatch" or "SkinChangerCapabilityReceivePatch")),
            "发送/写 ID/能力尾标补丁必须已全部拆除。");

        // Per-service registration lifecycle: idempotent register, clean unregister on Disconnect/Disconnected, re-register on reuse.
        var host = DispatchProxy.Create<INetHostGameService, AppearanceHostProxy>();
        var proxy = (AppearanceHostProxy)(object)host;
        LegacySkinSyncCompat.EnsureRegistered(host);
        LegacySkinSyncCompat.EnsureRegistered(host);
        Require(LegacySkinSyncCompat.IsRegistered(host) && proxy.RegisterCount == 1 && proxy.UnregisterCount == 0,
            "同一网络服务实例重复注册空处理器必须幂等，只注册一次。");
        proxy.RaiseDisconnected();
        Require(!LegacySkinSyncCompat.IsRegistered(host) && proxy.UnregisterCount == 1,
            "服务断开事件必须注销旧包空处理器。");
        LegacySkinSyncCompat.EnsureRegistered(host);
        Require(LegacySkinSyncCompat.IsRegistered(host) && proxy.RegisterCount == 2,
            "同实例重连复用时必须能重新注册旧包空处理器。");
        LegacySkinSyncCompat.Unregister(host);
        Require(!LegacySkinSyncCompat.IsRegistered(host) && proxy.UnregisterCount == 2,
            "显式 Disconnect 注销必须清理注册状态。");
    }

    private static void VerifyIssue12RoomSceneLeaseAndRedHoodGating(Player remoteOwner, IDictionary manual)
    {
        // Pure decision table for RemoteRoomSceneLease (RedHood / pure-resource / vanilla / custom char).
        // Review Issue 2 regression: cache holds stale skin A whose ResourcePath == canonicalScenePath,
        // and local config has switched to code-driven RedHood or __base__ (cacheProvenBaseGame == false)
        // -> MUST swap in verified base-game scene rather than KeepCached!
        Require(
            RemoteRoomSceneLease.DecideSceneLease("RedHoodNecrobinder", selectedProvidesScene: false, hasBaseGameScene: true, cacheProvenBaseGame: false)
            == RoomSceneLeaseAction.SwapToVanillaScene,
            "共享缓存未证实来自游戏原包（即使 ResourcePath 仍是规范路径、且当前已切到小红帽），必须临时换回原包规范场景。");
        Require(
            RemoteRoomSceneLease.DecideSceneLease(SkinCatalog.BaseOptionId, selectedProvidesScene: false, hasBaseGameScene: true, cacheProvenBaseGame: false)
            == RoomSceneLeaseAction.SwapToVanillaScene,
            "缓存内仍可能残留旧资源包 A 且当前已切回游戏默认时，必须临时换回原包规范场景，不能误判为原版复用。");
        Require(
            RemoteRoomSceneLease.DecideSceneLease("RedHoodNecrobinder", selectedProvidesScene: false, hasBaseGameScene: true, cacheProvenBaseGame: true)
            == RoomSceneLeaseAction.KeepCached,
            "仅当共享缓存已证实来自游戏原包时，小红帽/原版才直接复用缓存并保持规范路径。");
        Require(
            RemoteRoomSceneLease.DecideSceneLease("CustomModCharSkin", selectedProvidesScene: false, hasBaseGameScene: false, cacheProvenBaseGame: false)
            == RoomSceneLeaseAction.KeepCached,
            "无游戏原包场景的第三方自定义角色必须保留缓存，不得破坏第三方原生工厂。");
        Require(
            RemoteRoomSceneLease.DecideSceneLease("ResourcePackA", selectedProvidesScene: true, hasBaseGameScene: true, cacheProvenBaseGame: false)
            == RoomSceneLeaseAction.SwapToSkinScene,
            "真正自带替换场景的纯资源包必须继续隔离加载皮肤场景。");

        // Verify original-byte proof distinguishes unverified cached PackedScene from verified base-game PackedScene.
        var canonicalMerchantPath = "res://scenes/merchant/characters/necrobinder_merchant.tscn";
        var unverifiedSkinA = FakeGodot<PackedScene>();
        var verifiedVanilla = FakeGodot<PackedScene>();
        Require(!SkinService.IsProvenBaseGameScene(canonicalMerchantPath, unverifiedSkinA),
            "未经过原包校验的缓存场景（即便挂在规范路径下）不得被当作已证实原版场景。");
        GlobalResourceWrites.RememberVerifiedOriginal(verifiedVanilla, canonicalMerchantPath);
        Require(SkinService.IsProvenBaseGameScene(canonicalMerchantPath, verifiedVanilla),
            "经过原包校验登记的场景对象必须被识别为已证实原版场景。");
        Require(!SkinService.IsProvenBaseGameScene("res://scenes/rest_site/characters/necrobinder_rest_site.tscn", verifiedVanilla),
            "另一规范路径的校验记录不得串用到不同房间路径。");

        // RedHood room actor gating must use the player's actual scope (both local and teammate, no !IsMe bypass).
        var localConfig = (SkinConfig)SkinService.Config;
        localConfig.Selections["necrobinder"] = "RedHoodNecrobinder";
        manual.Clear();
        Require(RedHoodCompanionCompat.AllowRoomActorForPlayer(remoteOwner, typeof(MultiplayerSharedOstyFollowTests).Assembly) == false,
            "程序集不匹配时，队友也必须被门控拦住，不能因 !LocalContext.IsMe 无条件放行。");
        manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
        using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(remoteOwner.NetId, remoteOwner.Character))
        {
            Require(SkinService.GetDisplayedSelection("necrobinder") == SkinCatalog.BaseOptionId,
                "手选原版的队友在房间作用域内必须解析为原版。");
        }
        manual.Clear();
    }

    private static readonly List<Node> _merchantPaintedVisuals = [];
    private static readonly List<Node> _restPaintedCharacters = [];
    private static readonly List<Node> _trackedNodes = [];
    private static int _otherActiveProviderCalls;
    private static bool _merchantButtonTouched;

    private sealed class FakeSceneActor(string name, Node parent, Vector2 position, bool visible)
    {
        internal string Name { get; set; } = name;
        internal Node Parent { get; set; } = parent;
        internal Vector2 Position { get; set; } = position;
        internal bool Visible { get; set; } = visible;
        internal int TouchCount { get; set; }
    }

    private static Node? _tomShopContainer;
    private static readonly Dictionary<Node, Vector2> _tomVisualPositions = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Node, bool> _tomVisualVisibility = new(ReferenceEqualityComparer.Instance);
    private static readonly List<FakeSceneActor> _tomShopActors = [];
    private static readonly Dictionary<int, Node> _tomRestSlotContainers = [];
    private static readonly Dictionary<int, Vector2> _tomRestSlotPositions = [];
    private static readonly List<FakeSceneActor> _tomRestActors = [];

    private static void RealPatternTomJerryMerchantReadyPostfix(NMerchantRoom __instance)
    {
        // Mirrors real Hcxmmx_TomAndJerry_Skin (Workshop 3845211404) NMerchantRoom_Ready_TomJerry_Patch.Postfix
        // IL_0094-00FD: iterates _players & PlayerVisuals by list index i, names actors TomJerryShop_<i>,
        // and REUSES any existing root with that name (moving it to visuals[i]'s position).
        var players = (List<Player>)AccessTools.Field(typeof(NMerchantRoom), "_players").GetValue(__instance)!;
        var visuals = __instance.PlayerVisuals;
        var count = Math.Min(players.Count, visuals.Count);
        for (var i = 0; i < count; i++)
        {
            if (players[i].Character is not Necrobinder)
            {
                continue;
            }

            var actorName = TomJerryOstyCompat.AuthorShopNodePrefix + i;
            var pos = _tomVisualPositions[visuals[i]];
            var existing = _tomShopActors.FirstOrDefault(a => a.Name == actorName);
            if (existing != null)
            {
                existing.Parent = _tomShopContainer!;
                existing.Position = pos;
                existing.Visible = true;
                existing.TouchCount++;
            }
            else
            {
                _tomShopActors.Add(new FakeSceneActor(actorName, _tomShopContainer!, pos, true) { TouchCount = 1 });
            }

            _tomVisualVisibility[visuals[i]] = false;
        }
    }

    private static void RealPatternTomJerryRestReadyPostfix(NRestSiteRoom __instance)
    {
        // Mirrors real Hcxmmx_TomAndJerry_Skin (Workshop 3845211404) NRestSiteRoom_Ready_TomJerry_Patch.Postfix
        // IL_000C-00A4, IL_030E-031E: completely ignores room.Characters / room.characterAnims, reads
        // room._runState.Players directly, and looks up BgContainer/Character_<i+1>.
        var runState = (IRunState)AccessTools.Field(typeof(NRestSiteRoom), "_runState").GetValue(__instance)!;
        var players = runState.Players;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].Character is not Necrobinder)
            {
                continue;
            }

            var slotContainer = _tomRestSlotContainers[i + 1]; // BgContainer/Character_<i+1>
            var actorName = TomJerryOstyCompat.AuthorRestJerryNodePrefix + i;
            var pos = _tomRestSlotPositions[i + 1];
            var existing = _tomRestActors.FirstOrDefault(a => a.Parent == slotContainer && a.Name == actorName);
            if (existing != null)
            {
                existing.Position = pos;
                existing.Visible = true;
                existing.TouchCount++;
            }
            else
            {
                _tomRestActors.Add(new FakeSceneActor(actorName, slotContainer, pos, true) { TouchCount = 1 });
            }
        }
    }

    private static bool StubIsInstanceValidTrue(ref bool __result) { __result = true; return false; }
    private static bool StubGetParentNull(ref Node? __result) { __result = null; return false; }
    private static bool StubBeginNodeReadyTracking(Node node) { _trackedNodes.Add(node); return false; }
    private static bool StubEndNodeReadyTracking() => false;
    private static bool StubGetTrackedAdditions(ref IReadOnlyList<Node> __result) { __result = []; return false; }
    private static bool StubTrackProviderRoots() => false;

    private static void RoomPaintMerchantReadyPostfix(NMerchantRoom __instance)
    {
        foreach (var visual in __instance.PlayerVisuals)
        {
            _merchantPaintedVisuals.Add(visual);
        }
    }

    private static void RoomPaintRestReadyPostfix(NRestSiteRoom __instance)
    {
        foreach (var character in __instance.Characters)
        {
            _restPaintedCharacters.Add(character);
        }
    }

    private static void OtherProviderMerchantReadyPostfix(NMerchantRoom __instance)
    {
        _otherActiveProviderCalls++;
        if (__instance.MerchantButton != null)
        {
            _merchantButtonTouched = true;
        }
    }

    private static void OtherProviderRestReadyPostfix(NRestSiteRoom __instance)
    {
        _otherActiveProviderCalls++;
    }

    private static void VerifyIssue3TargetedRoomReadyReplay(Player remoteOwner, IDictionary manual)
    {
        const string paintProviderId = "TestRoomPaintPack";
        const string otherProviderId = "TestOtherActivePack";
        var loaderType = typeof(ManagedSkinModLoader);
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes").GetValue(null)!;
        var runtimeType = loaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
        var patchType = loaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
        var kindType = loaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
        var postfixKind = Enum.Parse(kindType, "Postfix");

        object BuildRuntime(MethodInfo merchantCb, MethodInfo restCb)
        {
            var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
            var mPatch = Activator.CreateInstance(
                patchType,
                AccessTools.Method(typeof(NMerchantRoom), nameof(NMerchantRoom._Ready))!,
                merchantCb,
                postfixKind,
                400,
                Array.Empty<string>(),
                Array.Empty<string>(),
                false)!;
            var rPatch = Activator.CreateInstance(
                patchType,
                AccessTools.Method(typeof(NRestSiteRoom), nameof(NRestSiteRoom._Ready))!,
                restCb,
                postfixKind,
                400,
                Array.Empty<string>(),
                Array.Empty<string>(),
                false)!;
            var arr = Array.CreateInstance(patchType, 2);
            arr.SetValue(mPatch, 0);
            arr.SetValue(rPatch, 1);
            var emptyArr = Array.CreateInstance(patchType, 0);
            AccessTools.Field(runtimeType, "<Patches>k__BackingField").SetValue(rt, emptyArr);
            AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField").SetValue(rt, arr);
            AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")
                .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField").FieldType));
            return rt;
        }

        // Register RoomPaintPack in catalog as full runtime provider for necrobinder.
        var catalog = SkinService.Catalog!;
        var necroGroup = catalog.Groups.Single(g => g.Id == "necrobinder");
        var paintOption = new SkinOption(paintProviderId, "RoomPaint", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true);
        necroGroup.Options.Add(paintOption);
        var fullSet = (HashSet<string>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders").GetValue(catalog)!;
        var fullMap = (Dictionary<string, IReadOnlyList<string>>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups").GetValue(catalog)!;
        fullSet.Add(paintProviderId);
        fullMap[paintProviderId] = ["necrobinder"];

        var localHarmony = new Harmony("tests.multiplayer-issue3-room-replay");
        try
        {
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubIsInstanceValidTrue)));
            localHarmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubGetParentNull)));
            localHarmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.BeginSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubBeginNodeReadyTracking)));
            localHarmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.EndSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubEndNodeReadyTracking)));
            localHarmony.Patch(AccessTools.Method(loaderType, "GetTrackedNodeReadyAdditions"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubGetTrackedAdditions)));
            localHarmony.Patch(AccessTools.Method(typeof(MerchantRuntimeAppearance), "TrackProviderRoots"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubTrackProviderRoots)));

            activeRuntimes[paintProviderId] = BuildRuntime(
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(RoomPaintMerchantReadyPostfix))!,
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(RoomPaintRestReadyPostfix))!);
            activeRuntimes[otherProviderId] = BuildRuntime(
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(OtherProviderMerchantReadyPostfix))!,
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(OtherProviderRestReadyPostfix))!);

            var localOwner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(localOwner, remoteOwner.Character);
            AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(localOwner, 101UL);

            // (a) Merchant teammate hot-swap: RoomPaintPack runs ONLY on teammateVisual; localVisual & MerchantButton untouched.
            var merchantRoomType = typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom);
            var merchantRoom = (NMerchantRoom)FakeGodot(merchantRoomType);
            var localVisual = FakeGodot<NMerchantCharacter>();
            var teammateVisual = FakeGodot<NMerchantCharacter>();
            var merchantButtonField = AccessTools.Field(merchantRoomType, "_merchantButton") ??
                                      AccessTools.Field(typeof(NMerchantRoom), "<MerchantButton>k__BackingField")!;
            var merchantButton = FakeGodot(merchantButtonField.FieldType);
            var merchantVisuals = new List<NMerchantCharacter> { localVisual, teammateVisual };
            var merchantPlayers = new List<Player> { localOwner, remoteOwner };
            AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals").SetValue(merchantRoom, merchantVisuals);
            AccessTools.Field(typeof(NMerchantRoom), "_players").SetValue(merchantRoom, merchantPlayers);
            merchantButtonField.SetValue(merchantRoom, merchantButton);

            _merchantPaintedVisuals.Clear();
            _trackedNodes.Clear();
            _otherActiveProviderCalls = 0;
            _merchantButtonTouched = false;
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", paintProviderId);
            var replayedRoots = new List<Node>();
            using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(remoteOwner.NetId, remoteOwner.Character))
            {
                MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                    merchantRoom, remoteOwner, teammateVisual, "necrobinder", replayedRoots);
            }
            Require(_merchantPaintedVisuals.Count == 1 && ReferenceEquals(_merchantPaintedVisuals[0], teammateVisual),
                "商店队友热切重放房间 _Ready 时，必须只着色目标队友节点，不得改动另一位玩家节点。");
            Require(_otherActiveProviderCalls == 0 && !_merchantButtonTouched,
                "商店队友热切不得重放其他活跃提供者，也不得改动商人节点。");
            Require(_trackedNodes.Count == 1 && ReferenceEquals(_trackedNodes[0], teammateVisual),
                "商店房间 _Ready 节点跟踪必须限定在目标玩家视觉节点而非整个房间。");
            Require(merchantVisuals.Count == 2 && ReferenceEquals(merchantVisuals[0], localVisual) && ReferenceEquals(merchantVisuals[1], teammateVisual) &&
                    merchantPlayers.Count == 2 && ReferenceEquals(merchantPlayers[0], localOwner) && ReferenceEquals(merchantPlayers[1], remoteOwner),
                "商店定向重放结束后必须完整恢复房间的玩家与视觉列表。");

            // (b) RestSite switch to vanilla (providerId == null): MUST NOT replay any active provider!
            var restRoom = FakeGodot<NRestSiteRoom>();
            var localRest = FakeGodot<NRestSiteCharacter>();
            var teammateRest = FakeGodot<NRestSiteCharacter>();
            var restCharacters = new List<NRestSiteCharacter> { localRest, teammateRest };
            var restAnims = new List<NRestSiteCharacter> { localRest, teammateRest };
            AccessTools.Field(typeof(NRestSiteRoom), "<Characters>k__BackingField").SetValue(restRoom, restCharacters);
            AccessTools.Field(typeof(NRestSiteRoom), "characterAnims").SetValue(restRoom, restAnims);

            _restPaintedCharacters.Clear();
            _trackedNodes.Clear();
            _otherActiveProviderCalls = 0;
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
            RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
            var nullTargetResult = ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget(restRoom, teammateRest, null);
            Require(_restPaintedCharacters.Count == 0 && _otherActiveProviderCalls == 0 && nullTargetResult.Count == 0,
                "火堆切回原版或传入 null 提供者时，严禁按通配符重放房间内其他活跃提供者。");

            // (c) RestSite hot-swap to RoomPaintPack: runs ONLY on teammateRest; localRest untouched; lists restored.
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", paintProviderId);
            RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
            Require(_restPaintedCharacters.Count == 1 && ReferenceEquals(_restPaintedCharacters[0], teammateRest),
                "火堆队友热切重放房间 _Ready 时，必须只着色目标队友角色节点，不得改动另一位玩家。");
            Require(_otherActiveProviderCalls == 0,
                "火堆定向重放不得触发其他活跃提供者。");
            Require(_trackedNodes.Count == 1 && ReferenceEquals(_trackedNodes[0], teammateRest),
                "火堆房间 _Ready 节点跟踪必须限定在目标角色节点而非整个房间。");
            Require(restCharacters.Count == 2 && ReferenceEquals(restCharacters[0], localRest) && ReferenceEquals(restCharacters[1], teammateRest) &&
                    restAnims.Count == 2 && ReferenceEquals(restAnims[0], localRest) && ReferenceEquals(restAnims[1], teammateRest),
                "火堆定向重放结束后必须完整恢复 Characters 与 characterAnims 列表。");

            // (d) Issue 3 regression (#550): Real-pattern TomAndJerry Shop (TomJerryShop_<i> reuse) &
            //     RestSite (_runState.Players -> BgContainer/Character_<i+1> bypass) with two Necrobinders.
            //     Player 0 stays TomAndJerry; Player 1 hot-switches Vanilla <-> RedHood <-> TomAndJerry.
            //     Player 0's existing actors MUST preserve exact instance, parent, position, visibility & 0 mutations!
            activeRuntimes[TomJerryOstyCompat.ProviderId] = BuildRuntime(
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(RealPatternTomJerryMerchantReadyPostfix))!,
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(RealPatternTomJerryRestReadyPostfix))!);

            var localConfig = (SkinConfig)SkinService.Config;
            localConfig.Selections["necrobinder"] = TomJerryOstyCompat.ProviderId;
            localConfig.Selections["osty"] = TomJerryOstyCompat.ProviderId;

            _tomShopContainer = FakeGodot<Control>();
            _tomVisualPositions.Clear();
            _tomVisualVisibility.Clear();
            _tomShopActors.Clear();
            _tomVisualPositions[localVisual] = new Vector2(0f, 0f);
            _tomVisualPositions[teammateVisual] = new Vector2(-275f, 0f);
            _tomVisualVisibility[localVisual] = true;
            _tomVisualVisibility[teammateVisual] = true;

            // Shop initial entry: Player 0 = TomAndJerry (local default), Player 1 = Vanilla (manual override).
            manual.Clear();
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
            MerchantRuntimeAppearance.ReplayInitialMerchantRoomPlayerBehaviors(merchantRoom);
            Require(_tomShopActors.Count == 1 && _tomShopActors[0].Name == "TomJerryShop_0" &&
                    _tomVisualVisibility[teammateVisual],
                "商店首次入房时，只有选中汤姆杰瑞的玩家 0 应生成 TomJerryShop_0，手选原版的队友 1 不得被误画。");
            var tomShop0 = _tomShopActors[0];
            Require(ReferenceEquals(tomShop0.Parent, _tomShopContainer) &&
                    tomShop0.Position == new Vector2(0f, 0f) &&
                    tomShop0.Visible && tomShop0.TouchCount == 1,
                "玩家 0 的初始 TomJerryShop_0 状态异常。");

            // Shop hot-switch 1: Player 1 Vanilla -> TomAndJerry (slot 1 MUST stay index 1, NOT hijack TomJerryShop_0!).
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, remoteOwner, teammateVisual, "necrobinder", replayedRoots, slotIndex: 1);
            var tomShop1 = _tomShopActors.SingleOrDefault(a => a.Name == "TomJerryShop_1");
            Require(tomShop1 != null && ReferenceEquals(tomShop1.Parent, _tomShopContainer) &&
                    tomShop1.Position == new Vector2(-275f, 0f) && tomShop1.Visible &&
                    !_tomVisualVisibility[teammateVisual],
                "队友 1 热切到汤姆杰瑞必须在原槽位 1 生成 TomJerryShop_1 并位于 (-275, 0)。");
            Require(ReferenceEquals(tomShop0.Parent, _tomShopContainer) &&
                    tomShop0.Position == new Vector2(0f, 0f) &&
                    tomShop0.Visible && tomShop0.TouchCount == 1,
                "队友 1 热切到汤姆杰瑞时，玩家 0 已有的 TomJerryShop_0 不得被复用、挪位、隐藏或改写父节点。");

            // Shop hot-switch 2: Player 1 TomAndJerry -> Vanilla (removes ONLY TomJerryShop_1; TomJerryShop_0 untouched).
            _tomShopActors.RemoveAll(a => a.Name == "TomJerryShop_1");
            _tomVisualVisibility[teammateVisual] = true;
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, remoteOwner, teammateVisual, "necrobinder", replayedRoots, slotIndex: 1);
            Require(_tomShopActors.Count == 1 && ReferenceEquals(_tomShopActors[0], tomShop0) &&
                    ReferenceEquals(tomShop0.Parent, _tomShopContainer) &&
                    tomShop0.Position == new Vector2(0f, 0f) &&
                    tomShop0.Visible && tomShop0.TouchCount == 1,
                "队友 1 从汤姆杰瑞切回原版后，玩家 0 的 TomJerryShop_0 必须保持原父节点、位置与显隐且零变动。");

            // Shop hot-switch 3: Player 1 Vanilla -> RedHood (RedHood has no shop _Ready patch; TomJerryShop_0 untouched).
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", "RedHoodNecrobinder");
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, remoteOwner, teammateVisual, "necrobinder", replayedRoots, slotIndex: 1);
            Require(_tomShopActors.Count == 1 && ReferenceEquals(_tomShopActors[0], tomShop0) &&
                    tomShop0.Position == new Vector2(0f, 0f) && tomShop0.Visible && tomShop0.TouchCount == 1,
                "队友 1 切到小红帽时，玩家 0 的 TomJerryShop_0 必须保持原父节点、位置与显隐且零变动。");

            // Shop hot-switch 4: Player 1 RedHood -> TomAndJerry again; then symmetric Player 0 hot-switch leaving Player 1 intact.
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, remoteOwner, teammateVisual, "necrobinder", replayedRoots, slotIndex: 1);
            var tomShop1Reattached = _tomShopActors.SingleOrDefault(a => a.Name == "TomJerryShop_1");
            Require(tomShop1Reattached != null && tomShop1Reattached.Position == new Vector2(-275f, 0f) &&
                    tomShop0.Position == new Vector2(0f, 0f) && tomShop0.Visible && tomShop0.TouchCount == 1,
                "队友 1 从小红帽切回汤姆杰瑞时，必须重新挂回 TomJerryShop_1 且仍不触碰 TomJerryShop_0。");

            _tomShopActors.RemoveAll(a => a.Name == "TomJerryShop_0");
            MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer(
                merchantRoom, localOwner, localVisual, "necrobinder", replayedRoots, slotIndex: 0);
            Require(ReferenceEquals(tomShop1Reattached!.Parent, _tomShopContainer) &&
                    tomShop1Reattached.Position == new Vector2(-275f, 0f) &&
                    tomShop1Reattached.Visible && tomShop1Reattached.TouchCount == 1,
                "对称校验：玩家 0 热切汤姆杰瑞时，队友 1 已有的 TomJerryShop_1 必须保持原父节点、位置与显隐且零变动。");

            // RestSite isolation: test BOTH concrete RunState._players AND IRunState DispatchProxy masking!
            var char1Container = FakeGodot<Control>();
            var char2Container = FakeGodot<Control>();
            _tomRestSlotContainers.Clear();
            _tomRestSlotPositions.Clear();
            _tomRestSlotContainers[1] = char1Container;
            _tomRestSlotContainers[2] = char2Container;
            _tomRestSlotPositions[1] = new Vector2(10f, 20f);
            _tomRestSlotPositions[2] = new Vector2(310f, 40f);

            // Build both a concrete RunState and a custom IRunState proxy to exercise both masking paths.
            var concreteRunState = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
            var concretePlayers = new List<Player> { localOwner, remoteOwner };
            AccessTools.Field(typeof(RunState), "_players").SetValue(concreteRunState, concretePlayers);
            var proxyRunState = DispatchProxy.Create<IRunState, FakeRunStateProxy>();
            ((FakeRunStateProxy)(object)proxyRunState).Players = [localOwner, remoteOwner];

            foreach (var (modeName, runStateObj) in new (string, IRunState)[] { ("RunState", concreteRunState), ("IRunStateProxy", proxyRunState) })
            {
                _tomRestActors.Clear();
                AccessTools.Field(typeof(NRestSiteRoom), "_runState").SetValue(restRoom, runStateObj);

                // Initial RestSite: Player 0 = TomAndJerry, Player 1 = Vanilla.
                manual.Clear();
                manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, localOwner, localRest);
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
                Require(_tomRestActors.Count == 1 && _tomRestActors[0].Name == "TomJerryCampJerry_0" &&
                        ReferenceEquals(_tomRestActors[0].Parent, char1Container),
                    $"火堆({modeName})首次按玩家重放时，应只为玩家 0 在 Character_1 生成 TomJerryCampJerry_0。");
                var camp0 = _tomRestActors[0];

                // Player 1 hot-switches Vanilla -> TomAndJerry -> Vanilla -> RedHood -> TomAndJerry.
                manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
                var camp1 = _tomRestActors.SingleOrDefault(a => a.Name == "TomJerryCampJerry_1");
                Require(camp1 != null && ReferenceEquals(camp1.Parent, char2Container) &&
                        camp1.Position == new Vector2(310f, 40f) && camp1.Visible,
                    $"火堆({modeName})队友 1 热切汤姆杰瑞应在 Character_2 生成 TomJerryCampJerry_1。");
                Require(ReferenceEquals(camp0.Parent, char1Container) && camp0.Position == new Vector2(10f, 20f) &&
                        camp0.Visible && camp0.TouchCount == 1,
                    $"火堆({modeName})队友 1 切到汤姆杰瑞时，玩家 0 的 TomJerryCampJerry_0 不得被 _runState.Players 循环再次触碰或挪动。");

                _tomRestActors.RemoveAll(a => a.Name == "TomJerryCampJerry_1");
                manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
                manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", "RedHoodNecrobinder");
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
                manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);
                RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer(restRoom, remoteOwner, teammateRest);
                Require(_tomRestActors.Any(a => a.Name == "TomJerryCampJerry_1" && ReferenceEquals(a.Parent, char2Container)) &&
                        ReferenceEquals(camp0.Parent, char1Container) && camp0.Position == new Vector2(10f, 20f) &&
                        camp0.Visible && camp0.TouchCount == 1,
                    $"火堆({modeName})队友 1 历经原版/小红帽/汤姆杰瑞热切后，玩家 0 的 TomJerryCampJerry_0 仍须保持原父节点、位置与显隐且零变动。");

                var restoredPlayers = ((IRunState)AccessTools.Field(typeof(NRestSiteRoom), "_runState").GetValue(restRoom)!).Players;
                Require(restoredPlayers.Count == 2 && ReferenceEquals(restoredPlayers[0], localOwner) &&
                        ReferenceEquals(restoredPlayers[1], remoteOwner),
                    $"火堆({modeName})重放结束后必须完整恢复 _runState.Players 原始列表。");
            }

            // Verify IL wiring for per-slot outgoing actor cleanup and initial per-player room replay.
            static MethodBase[] CallsOf(MethodBase method) =>
                PatchProcessor.GetCurrentInstructions(method)
                    .Select(i => i.operand as MethodBase)
                    .Where(m => m != null).Select(m => m!).ToArray();
            Require(
                CallsOf(AccessTools.DeclaredMethod(typeof(MerchantRuntimeAppearance), nameof(MerchantRuntimeAppearance.TryRefreshLocalPlayer))!)
                    .Any(m => m.DeclaringType == typeof(TomJerryOstyCompat) && m.Name == nameof(TomJerryOstyCompat.TryIsolateOutgoingShopActor)) &&
                CallsOf(AccessTools.DeclaredMethod(typeof(MerchantRuntimeAppearance), nameof(MerchantRuntimeAppearance.TryRefreshPlayer))!)
                    .Any(m => m.DeclaringType == typeof(TomJerryOstyCompat) && m.Name == nameof(TomJerryOstyCompat.TryIsolateOutgoingShopActor)) &&
                CallsOf(AccessTools.DeclaredMethod(typeof(RoomPlayerAppearance), "RefreshRestSite")!)
                    .Any(m => m.DeclaringType == typeof(TomJerryOstyCompat) && m.Name == nameof(TomJerryOstyCompat.CleanupRestSiteSlotActors)) &&
                CallsOf(AccessTools.DeclaredMethod(typeof(MerchantRoomPlayerAppearancePatch), "Postfix")!)
                    .Any(m => m.DeclaringType == typeof(MerchantRuntimeAppearance) && m.Name == nameof(MerchantRuntimeAppearance.ReplayInitialMerchantRoomPlayerBehaviors)) &&
                CallsOf(AccessTools.DeclaredMethod(typeof(RestSitePlayerAppearancePatch), "Postfix")!)
                    .Any(m => m.DeclaringType == typeof(RoomPlayerAppearance) && m.Name == nameof(RoomPlayerAppearance.ReplayRestSiteRoomBehaviorForPlayer)),
                "商店与火堆的入房与热切路径必须接好按槽位隔离/清理与逐玩家定向重放。");
        }
        finally
        {
            localHarmony.UnpatchAll(localHarmony.Id);
            activeRuntimes.Remove(paintProviderId);
            activeRuntimes.Remove(otherProviderId);
            activeRuntimes.Remove(TomJerryOstyCompat.ProviderId);
            necroGroup.Options.Remove(paintOption);
            fullSet.Remove(paintProviderId);
            fullMap.Remove(paintProviderId);
            manual.Clear();
            _merchantPaintedVisuals.Clear();
            _restPaintedCharacters.Clear();
            _trackedNodes.Clear();
            _tomShopActors.Clear();
            _tomRestActors.Clear();
            _tomVisualPositions.Clear();
            _tomVisualVisibility.Clear();
            _tomRestSlotContainers.Clear();
            _tomRestSlotPositions.Clear();
            _tomShopContainer = null;
            _otherActiveProviderCalls = 0;
            _merchantButtonTouched = false;
        }
    }

    private static int _combatOverlayMountCalls;
    private static int _combatDeactivateCalls;
    private static readonly List<Dictionary<string, ResourceFile>> _combatDeltaMounts = [];
    private static int _factoryACalls;
    private static int _factoryBCalls;
    private static NCreatureVisuals? _factoryAVisual;
    private static NCreatureVisuals? _factoryBVisual;
    private static int _unstrippedBoolCalls;
    private static int _unstrippedVoidCalls;
    private static string? _lastCombatWarn;

    private static bool CaptureCombatWarn(string message) { _lastCombatWarn = message; return false; }
    private static bool CaptureBoundaryWarn(string stage, Exception error) { _lastCombatWarn = $"{stage}: {error}"; return false; }

    private static bool CountCombatMountOverlay() { _combatOverlayMountCalls++; return false; }
    private static bool CountCombatDeactivate() { _combatDeactivateCalls++; return false; }
    private static bool CaptureCombatDeltaMount(
        IReadOnlyDictionary<string, ResourceFile> files,
        ref int __result)
    {
        _combatDeltaMounts.Add(new Dictionary<string, ResourceFile>(files, StringComparer.OrdinalIgnoreCase));
        __result = files.Count;
        return false;
    }
    private static bool SkipRefreshScenes() => false;
    private static bool StubIsInstanceValidForNCreature(GodotObject? instance, ref bool __result)
    {
        __result = instance is NCreature;
        return false;
    }

    private static bool FakeAuthorFactoryAPrefix(Creature __instance, ref NCreatureVisuals? __result)
    {
        // Intentionally matches ONLY by character type (like RedHood NativeCreatureVisuals.Prefix), never checking NetId.
        if (__instance.Player?.Character is not Necrobinder) return true;
        _factoryACalls++;
        __result = _factoryAVisual;
        return false;
    }

    private static bool FakeAuthorFactoryBPrefix(Creature __instance, ref NCreatureVisuals? __result)
    {
        if (__instance.Player?.Character is not Necrobinder) return true;
        _factoryBCalls++;
        __result = _factoryBVisual;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UnstrippedCombatBoolPrefix(Creature creature)
    {
        _unstrippedBoolCalls++;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnstrippedCombatVoidPostfix(NCreature node)
    {
        _unstrippedVoidCalls++;
    }

    private static void VerifyCombatCrossContaminationIsolation(
        Player remoteOwner,
        Creature remoteOsty,
        IDictionary manual,
        object petChoices,
        MethodInfo addOrUpdatePetChoice,
        MethodInfo removePetChoice,
        Type petChoiceType)
    {
        const string canonicalNecroPath = "res://scenes/creature_visuals/necrobinder.tscn";
        const string providerA = "TestCombatProviderA";
        const string providerB = "TestCombatProviderB";
        const string providerGlobal = "TestCombatProviderGlobal";
        const string pureResourcePack = "TestPureResourceNecro";

        var catalog = SkinService.Catalog!;
        var necroGroup = catalog.Groups.Single(g => g.Id == "necrobinder");
        var ostyGroup = catalog.Groups.Single(g => g.Id == "osty");

        static SkinOption MakeOverlappingOption(string id, string archivePath, bool isRuntime)
        {
            var fakeArchive = (PckArchive)RuntimeHelpers.GetUninitializedObject(typeof(PckArchive));
            AccessTools.Field(typeof(PckArchive), "<Path>k__BackingField").SetValue(fakeArchive, archivePath);
            var asset = new ResourceAsset(canonicalNecroPath);
            asset.AddFile(fakeArchive, canonicalNecroPath);
            return new SkinOption(
                id,
                id,
                new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)
                {
                    [canonicalNecroPath] = asset
                },
                IsRuntimeProvider: isRuntime);
        }

        var optA = MakeOverlappingOption(providerA, "PackA.pck", isRuntime: true);
        var optB = MakeOverlappingOption(providerB, "PackB.pck", isRuntime: true);
        var optGlobal = MakeOverlappingOption(providerGlobal, "PackGlobal.pck", isRuntime: true);
        var optPure = MakeOverlappingOption(pureResourcePack, "PackPure.pck", isRuntime: false);
        necroGroup.Options.Add(optA);
        necroGroup.Options.Add(optB);
        necroGroup.Options.Add(optGlobal);
        necroGroup.Options.Add(optPure);

        var fullSet = (HashSet<string>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders").GetValue(catalog)!;
        var fullMap = (Dictionary<string, IReadOnlyList<string>>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups").GetValue(catalog)!;
        foreach (var id in new[] { providerA, providerB, providerGlobal })
        {
            fullSet.Add(id);
            fullMap[id] = ["necrobinder"];
        }

        var loaderType = typeof(ManagedSkinModLoader);
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes").GetValue(null)!;
        var runtimeType = loaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
        var patchType = loaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
        var kindType = loaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
        var prefixKind = Enum.Parse(kindType, "Prefix");
        var postfixKind = Enum.Parse(kindType, "Postfix");
        var createVisualsTarget = AccessTools.Method(typeof(Creature), nameof(Creature.CreateVisuals))!;
        var creatureReadyTarget = AccessTools.Method(typeof(NCreature), nameof(NCreature._Ready))!;
        var providersByAssembly = (Dictionary<Assembly, HashSet<string>>)AccessTools.Field(loaderType, "ProviderIdsByAssembly").GetValue(null)!;
        var testAssembly = typeof(MultiplayerSharedOstyFollowTests).Assembly;
        var hadAssemblyEntry = providersByAssembly.TryGetValue(testAssembly, out var prevAssemblyProviders);
        var prevAssemblyCopy = hadAssemblyEntry ? new HashSet<string>(prevAssemblyProviders!, StringComparer.OrdinalIgnoreCase) : null;

        var localOwner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(localOwner, remoteOwner.Character);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(localOwner, 101UL);
        var localCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField").SetValue(localCreature, localOwner);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField").SetValue(localOwner, localCreature);

        var thirdOwner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(thirdOwner, remoteOwner.Character);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(thirdOwner, 303UL);
        var thirdCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField").SetValue(thirdCreature, thirdOwner);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField").SetValue(thirdOwner, thirdCreature);

        var combatHarmony = new Harmony("tests.multiplayer-combat-cross-contamination");
        var config = (SkinConfig)SkinService.Config;
        try
        {
            combatHarmony.Patch(AccessTools.Method(typeof(SkinService), "MountOverlay"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(CountCombatMountOverlay)));
            combatHarmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.DeactivateProvidersExcept)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(CountCombatDeactivate)));
            combatHarmony.Patch(AccessTools.Method(typeof(SkinService), "MountOverlayDeltaCore"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(CaptureCombatDeltaMount)));
            combatHarmony.Patch(AccessTools.Method(typeof(SkinService), "RefreshCachedCreatureVisualScenes"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(SkipRefreshScenes)));
            combatHarmony.Patch(AccessTools.Method(typeof(AppearanceDiagnostics), nameof(AppearanceDiagnostics.Log)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(SkipRefreshScenes)));
            combatHarmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(SkipRefreshScenes)));
            combatHarmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(CaptureCombatWarn)));
            combatHarmony.Patch(AccessTools.Method(typeof(CombatAppearanceBoundary), nameof(CombatAppearanceBoundary.Warn)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(CaptureBoundaryWarn)));
            combatHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubIsInstanceValidForNCreature)));

            // 1. Root Cause 1: GetActiveRuntimeProviders & GetGlobalVisualSelections MUST keep local provider A active
            //    even while teammate 202's scope (provider B) is on top of MultiplayerSkinSync._selectionScopes!
            config.Selections["necrobinder"] = providerA;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            config.CompanionSelectionDecoupled = false;
            manual.Clear();
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", providerB);

            var getActiveProviders = AccessTools.Method(typeof(SkinService), "GetActiveRuntimeProviders")!;
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOwner.Creature))
            {
                Require(SkinService.GetDisplayedSelection("necrobinder") == providerB,
                    "队友 202 作用域内应显示队友手选的 ProviderB。");
                Require(SkinService.GetGlobalVisualSelections()["necrobinder"] == providerA,
                    "全局视觉选择必须忽略线程局部队友作用域，继续返回本机已提交的 ProviderA。");
                var active = (HashSet<string>)getActiveProviders.Invoke(null, [catalog])!;
                Require(active.Contains(providerA) && active.Contains(providerB),
                    "在队友作用域栈顶期间计算活跃提供者时，本机 ProviderA 与队友 ProviderB 必须同时保持活跃，不得停用本机提供者。");
            }

            // 2. Resource-only temporary scope recovery: A->B, B->A, B nested in A, and exception exit!
            var scopeType = typeof(SkinService).GetNestedType("MountedRuntimeResourceScope", BindingFlags.NonPublic)!;
            var scopeCtor = scopeType.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(c => c.GetParameters().Length == 6);
            var scopeStackField = AccessTools.Field(typeof(SkinService), "_activeResourceScopeSelections")!;

            IDisposable OpenTempScope(
                string activeProvider,
                IReadOnlyDictionary<string, string> parentMap,
                bool hasParent)
            {
                var stack = scopeStackField.GetValue(null) as Stack<IReadOnlyDictionary<string, string>>;
                if (stack == null)
                {
                    stack = new Stack<IReadOnlyDictionary<string, string>>();
                    scopeStackField.SetValue(null, stack);
                }
                stack.Push(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["necrobinder"] = activeProvider });
                return (IDisposable)scopeCtor.Invoke([
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "necrobinder" },
                    null,
                    parentMap,
                    new[] { canonicalNecroPath },
                    hasParent,
                    true
                ]);
            }

            // (a) A -> B -> exit B restores PackA.pck with 0 MountOverlay and 0 DeactivateProvidersExcept.
            _combatOverlayMountCalls = 0;
            _combatDeactivateCalls = 0;
            _combatDeltaMounts.Clear();
            config.Selections["necrobinder"] = providerA;
            using (var scopeB = OpenTempScope(providerB, SkinService.GetGlobalVisualSelections(), hasParent: false))
            {
                // Inside B scope.
            }
            Require(_combatOverlayMountCalls == 0 && _combatDeactivateCalls == 0 &&
                    _combatDeltaMounts.Count == 1 &&
                    _combatDeltaMounts[0].TryGetValue(canonicalNecroPath, out var restoredA) &&
                    restoredA.ArchivePath == "PackA.pck",
                $"A→B 临时资源作用域退出时必须只恢复 PackA.pck，且 0 次全局 MountOverlay、0 次停用提供者。(mounts={_combatOverlayMountCalls}, deact={_combatDeactivateCalls}, deltas={_combatDeltaMounts.Count}, keys={(_combatDeltaMounts.Count > 0 ? string.Join(",", _combatDeltaMounts[0].Keys) : "<none>")}, warn={_lastCombatWarn})");

            // (b) B -> A -> exit A restores PackB.pck with 0 MountOverlay and 0 DeactivateProvidersExcept.
            _combatOverlayMountCalls = 0;
            _combatDeactivateCalls = 0;
            _combatDeltaMounts.Clear();
            config.Selections["necrobinder"] = providerB;
            using (var scopeA = OpenTempScope(providerA, SkinService.GetGlobalVisualSelections(), hasParent: false))
            {
                // Inside A scope.
            }
            Require(_combatOverlayMountCalls == 0 && _combatDeactivateCalls == 0 &&
                    _combatDeltaMounts.Count == 1 &&
                    _combatDeltaMounts[0][canonicalNecroPath].ArchivePath == "PackB.pck",
                "B→A 临时资源作用域退出时必须只恢复 PackB.pck，且 0 次全局 MountOverlay、0 次停用提供者。");

            // (c) B nested inside A (Global = PackGlobal): exit B restores PackA (parent), exit A restores PackGlobal!
            _combatOverlayMountCalls = 0;
            _combatDeactivateCalls = 0;
            _combatDeltaMounts.Clear();
            config.Selections["necrobinder"] = providerGlobal;
            var globalSnapshot = SkinService.GetGlobalVisualSelections();
            using (var outerA = OpenTempScope(providerA, globalSnapshot, hasParent: false))
            {
                var parentA = ((Stack<IReadOnlyDictionary<string, string>>)scopeStackField.GetValue(null)!).Peek();
                using (var innerB = OpenTempScope(providerB, parentA, hasParent: true))
                {
                    // Inside B nested in A.
                }
                Require(_combatDeltaMounts.Count == 1 &&
                        _combatDeltaMounts[0][canonicalNecroPath].ArchivePath == "PackA.pck",
                    "B 内嵌于 A 时，内层 B 退出必须恢复父作用域 PackA.pck，而非跳回全局 PackGlobal.pck。");
            }
            Require(_combatOverlayMountCalls == 0 && _combatDeactivateCalls == 0 &&
                    _combatDeltaMounts.Count == 2 &&
                    _combatDeltaMounts[1][canonicalNecroPath].ArchivePath == "PackGlobal.pck",
                "B 内嵌于 A 的外层 A 退出时必须恢复全局 PackGlobal.pck，全程 0 次 MountOverlay 与 0 次停用提供者。");

            // (d) Exception exit inside B nested in A unwinds cleanly to PackA then PackGlobal.
            _combatOverlayMountCalls = 0;
            _combatDeactivateCalls = 0;
            _combatDeltaMounts.Clear();
            try
            {
                using var outerA = OpenTempScope(providerA, globalSnapshot, hasParent: false);
                var parentA = ((Stack<IReadOnlyDictionary<string, string>>)scopeStackField.GetValue(null)!).Peek();
                using var innerB = OpenTempScope(providerB, parentA, hasParent: true);
                throw new InvalidOperationException("simulated nested scope failure");
            }
            catch (InvalidOperationException)
            {
            }
            var residualStack = scopeStackField.GetValue(null) as Stack<IReadOnlyDictionary<string, string>>;
            Require(_combatOverlayMountCalls == 0 && _combatDeactivateCalls == 0 &&
                    (residualStack == null || residualStack.Count == 0) &&
                    _combatDeltaMounts.Count == 2 &&
                    _combatDeltaMounts[0][canonicalNecroPath].ArchivePath == "PackA.pck" &&
                    _combatDeltaMounts[1][canonicalNecroPath].ArchivePath == "PackGlobal.pck",
                "嵌套作用域异常退出必须按栈序先恢复父级 PackA.pck 再恢复全局 PackGlobal.pck，并清空资源作用域栈。");

            // 3. Root Cause 2: Generic isolation of short-circuit Creature.CreateVisuals factory Prefixes
            //    with two character-only-matching factories (FactoryA & FactoryB) active simultaneously!
            var factoryAMethod = AccessTools.DeclaredMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(FakeAuthorFactoryAPrefix))!;
            var factoryBMethod = AccessTools.DeclaredMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(FakeAuthorFactoryBPrefix))!;
            var isManagedOwnership = AccessTools.Method(loaderType, "IsManagedResourceOwnershipPatch")!;
            var patchA = Activator.CreateInstance(patchType, createVisualsTarget, factoryAMethod, prefixKind, Priority.High, Array.Empty<string>(), Array.Empty<string>(), false)!;
            var patchB = Activator.CreateInstance(patchType, createVisualsTarget, factoryBMethod, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!;
            Require(ManagedSkinModLoader.CanReplayVisualFactoryPrefix(factoryAMethod, typeof(Creature)) &&
                    (bool)isManagedOwnership.Invoke(null, [patchA])! &&
                    (bool)isManagedOwnership.Invoke(null, [patchB])!,
                "支持短路与 ref __result 契约的 Creature.CreateVisuals 工厂 Prefix 必须被通用识别并从全局 Harmony 链剥离。");

            object BuildFactoryRuntime(object factoryPatch)
            {
                var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
                var emptyArr = Array.CreateInstance(patchType, 0);
                var factoryArr = Array.CreateInstance(patchType, 1);
                factoryArr.SetValue(factoryPatch, 0);
                AccessTools.Field(runtimeType, "<Patches>k__BackingField").SetValue(rt, emptyArr);
                AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField").SetValue(rt, emptyArr);
                AccessTools.Field(runtimeType, "<CreatureVisualFactoryPatches>k__BackingField").SetValue(rt, factoryArr);
                AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")
                    .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField").FieldType));
                return rt;
            }

            activeRuntimes[providerA] = BuildFactoryRuntime(patchA);
            activeRuntimes[providerB] = BuildFactoryRuntime(patchB);
            _factoryAVisual = FakeGodot<NCreatureVisuals>();
            _factoryBVisual = FakeGodot<NCreatureVisuals>();

            // A -> B: local=A, teammate 202=B, teammate 303=pureResourcePack (both A & B remain active!)
            config.Selections["necrobinder"] = providerA;
            manual.Clear();
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", providerB);
            manual[(thirdOwner.NetId, "NECROBINDER")] = ("necrobinder", pureResourcePack);

            _factoryACalls = 0; _factoryBCalls = 0;
            NCreatureVisuals? outLocal = null;
            var ownLocal = MultiplayerSkinSync.ResolveCreatureVisualOwnership(localCreature);
            Require(ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes(ownLocal.EffectiveBehaviorProviderId, localCreature, ref outLocal, out var scLocal) &&
                    scLocal && ReferenceEquals(outLocal, _factoryAVisual) && _factoryACalls == 1 && _factoryBCalls == 0,
                "玩家 101 选 ProviderA 时必须仅触发 FactoryA 且产出 VisualA，绝不触发活跃的 FactoryB。");

            _factoryACalls = 0; _factoryBCalls = 0;
            NCreatureVisuals? outRemote = null;
            var ownRemote = MultiplayerSkinSync.ResolveCreatureVisualOwnership(remoteOwner.Creature);
            Require(ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes(ownRemote.EffectiveBehaviorProviderId, remoteOwner.Creature, ref outRemote, out var scRemote) &&
                    scRemote && ReferenceEquals(outRemote, _factoryBVisual) && _factoryBCalls == 1 && _factoryACalls == 0,
                "队友 202 选 ProviderB 时必须仅触发 FactoryB 且产出 VisualB，绝不触发活跃的 FactoryA。");

            // Pure resource pack / vanilla target must invoke NEITHER FactoryA NOR FactoryB!
            _factoryACalls = 0; _factoryBCalls = 0;
            NCreatureVisuals? outThird = null;
            var ownThird = MultiplayerSkinSync.ResolveCreatureVisualOwnership(thirdCreature);
            Require(ownThird.EffectiveBehaviorProviderId == null &&
                    !ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes(ownThird.EffectiveBehaviorProviderId, thirdCreature, ref outThird, out var scThird) &&
                    !scThird && outThird == null && _factoryACalls == 0 && _factoryBCalls == 0,
                "纯资源包或原版目标即使同场存在活跃作者工厂 A/B，也不得被任何一方工厂劫持。");

            // Nested B inside A: while inside local A's selection scope, evaluating remote B STILL runs ONLY FactoryB!
            _factoryACalls = 0; _factoryBCalls = 0;
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(localCreature))
            {
                NCreatureVisuals? nestedRemote = null;
                var ownNestedB = MultiplayerSkinSync.ResolveCreatureVisualOwnership(remoteOwner.Creature);
                Require(ManagedSkinModLoader.TryInvokeSelectedCreatureVisualFactoryPrefixes(ownNestedB.EffectiveBehaviorProviderId, remoteOwner.Creature, ref nestedRemote, out var scNestedB) &&
                        scNestedB && ReferenceEquals(nestedRemote, _factoryBVisual) && _factoryBCalls == 1 && _factoryACalls == 0,
                    "在玩家 A 作用域内嵌套解析玩家 B 时，仍必须只调用 FactoryB 产出 VisualB。");
            }

            // 4. Owner-bound visual provenance: VisualA bound to (localCreature, providerA) is rejected on remoteOwner or after switch.
            ContextualSkinControls.MarkManagedCombatVisual(_factoryAVisual, localCreature, providerA);
            Require(ContextualSkinControls.IsManagedCombatVisualValidForCreature(localCreature, _factoryAVisual),
                "归属匹配的已管理视觉应校验通过。");
            Require(!ContextualSkinControls.IsManagedCombatVisualValidForCreature(remoteOwner.Creature, _factoryAVisual),
                "标给玩家 101 的已管理视觉绝不能被队友 202 复用通过校验。");
            config.Selections["necrobinder"] = SkinCatalog.BaseOptionId;
            Require(!ContextualSkinControls.IsManagedCombatVisualValidForCreature(localCreature, _factoryAVisual),
                "玩家 101 切回原版后，旧 ProviderA 的已管理视觉必须被溯源校验拒绝。");
            config.Selections["necrobinder"] = providerA;

            // 5. Outer ownership gate for unstripped combat callbacks: keeps original call running on denial!
            providersByAssembly[testAssembly] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { providerA };
            var unstrippedBoolMethod = AccessTools.DeclaredMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(UnstrippedCombatBoolPrefix))!;
            var unstrippedVoidMethod = AccessTools.DeclaredMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(UnstrippedCombatVoidPostfix))!;
            var unstrippedPatches = new[]
            {
                Activator.CreateInstance(patchType, createVisualsTarget, unstrippedBoolMethod, prefixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!,
                Activator.CreateInstance(patchType, creatureReadyTarget, unstrippedVoidMethod, postfixKind, Priority.Normal, Array.Empty<string>(), Array.Empty<string>(), false)!
            };
            var behaviorList = Array.CreateInstance(patchType, 2);
            behaviorList.SetValue(unstrippedPatches[0], 0);
            behaviorList.SetValue(unstrippedPatches[1], 1);
            AccessTools.Method(loaderType, "EnsureCombatVisualOwnershipGates")!
                .Invoke(null, [testAssembly, behaviorList]);

            var localNode = FakeGodot<NCreature>();
            AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField").SetValue(localNode, localCreature);
            var remoteNode = FakeGodot<NCreature>();
            AccessTools.Field(typeof(NCreature), "<Entity>k__BackingField").SetValue(remoteNode, remoteOwner.Creature);

            _unstrippedBoolCalls = 0; _unstrippedVoidCalls = 0;
            Require(!UnstrippedCombatBoolPrefix(localCreature) && _unstrippedBoolCalls == 1,
                "外层归属门控对归属匹配的本机玩家 101 必须放行未剥离战斗回调。");
            UnstrippedCombatVoidPostfix(localNode);
            Require(_unstrippedVoidCalls == 1, "外层归属门控对归属匹配的本机节点必须放行 Ready 回调。");

            _unstrippedBoolCalls = 0; _unstrippedVoidCalls = 0;
            Require(UnstrippedCombatBoolPrefix(remoteOwner.Creature) && _unstrippedBoolCalls == 0,
                "外层归属门控拦截非归属队友 202 的 bool Prefix 时，必须跳过回调并返回 true 以保留游戏原方法继续执行。");
            UnstrippedCombatVoidPostfix(remoteNode);
            Require(_unstrippedVoidCalls == 0,
                "外层归属门控必须拦截非归属队友 202 的 void 战斗回调。");

            // 5b. Ownerless creatures (enemies) and single-player runs are never gated.
            var ownerlessCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            _unstrippedBoolCalls = 0;
            Require(!UnstrippedCombatBoolPrefix(ownerlessCreature) && _unstrippedBoolCalls == 1,
                "外层归属门控对无主生物（敌怪）必须放行，保留原有怪物路径。");
            var netServiceField = AccessTools.Field(typeof(MultiplayerSkinSync), "_netService");
            var savedNetService = netServiceField.GetValue(null);
            try
            {
                netServiceField.SetValue(null, null);
                _unstrippedBoolCalls = 0; _unstrippedVoidCalls = 0;
                Require(!UnstrippedCombatBoolPrefix(remoteOwner.Creature) && _unstrippedBoolCalls == 1,
                    "单机（非联机会话）时外层归属门控必须一律放行 bool 回调。");
                UnstrippedCombatVoidPostfix(remoteNode);
                Require(_unstrippedVoidCalls == 1, "单机时外层归属门控必须一律放行 void 回调。");
            }
            finally
            {
                netServiceField.SetValue(null, savedNetService);
            }

            // 6. RedHood AllowVisualFactory / AllowCombatActor now gate player bodies AND pets by actual ownership!
            config.Selections["necrobinder"] = "RedHoodNecrobinder";
            manual.Clear();
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", pureResourcePack);
            var allowFactory = AccessTools.DeclaredMethod(typeof(RedHoodCompanionCompat), "AllowVisualFactory", [typeof(Creature), typeof(bool).MakeByRefType()])!;
            var allowCombat = AccessTools.DeclaredMethod(typeof(RedHoodCompanionCompat), "AllowCombatActor", [typeof(NCreature)])!;
            object?[] hostFactoryArgs = [localCreature, false];
            object?[] mateFactoryArgs = [remoteOwner.Creature, false];
            Require((bool)allowFactory.Invoke(null, hostFactoryArgs)! && (bool)allowCombat.Invoke(null, [localNode])!,
                "小红帽本机本体必须放行 RedHood 工厂与战斗演员。");
            Require(!(bool)allowFactory.Invoke(null, mateFactoryArgs)! && (bool)mateFactoryArgs[1]! &&
                    !(bool)allowCombat.Invoke(null, [remoteNode])!,
                "队友本体为纯资源包（如 Tlipoca/Nekobinder）时，RedHood 工厂与 AttachCombat 必须全部拦截且置 __result=true。");

            // 7. Companion isolation: independent companion does NOT promote full character pack;
            //    teammate companion choice persists across newly summoned entities of the same owner+group!
            var beginScopeCandidates = typeof(SkinService)
                .GetNestedTypes(BindingFlags.NonPublic)
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                .Where(m => m.Name.Contains("BeginRuntimeResourceScopeCore", StringComparison.Ordinal))
                .Prepend(AccessTools.DeclaredMethod(typeof(SkinService), "BeginRuntimeResourceScopeCore")!)
                .ToArray();
            var beginScopeCalls = beginScopeCandidates
                .SelectMany(m => PatchProcessor.GetCurrentInstructions(m))
                .Select(i => i.operand as MethodBase).Where(m => m != null).ToArray();
            var companionGuardIdx = Array.FindIndex(beginScopeCalls, m => m!.Name == nameof(SkinCatalog.IsCompanionGroup));
            var contextualPromoteIdx = Array.FindIndex(beginScopeCalls, m => m!.Name == "MountContextualFullRuntimeProviderPacks");
            Require(companionGuardIdx >= 0 && contextualPromoteIdx > companionGuardIdx,
                "BeginRuntimeResourceScopeCore 必须在调用 MountContextualFullRuntimeProviderPacks 前检查 IsCompanionGroup，禁止独立随从提权整套角色包。");

            var manualCompanionsField = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualCompanionSelections").GetValue(null)!;
            manualCompanionsField[(remoteOwner.NetId, "osty")] = "other_osty";
            var sameEntityOwn1 = MultiplayerSkinSync.ResolveCreatureVisualOwnership(remoteOsty);
            var freshNextBattleOsty = CreateRemoteOsty(remoteOwner.NetId, out _);
            var freshPersistedOwn = MultiplayerSkinSync.ResolveCreatureVisualOwnership(freshNextBattleOsty);
            Require(sameEntityOwn1.IsIndependentCompanion && sameEntityOwn1.EffectiveSelection == "other_osty" &&
                    freshPersistedOwn.IsIndependentCompanion && freshPersistedOwn.EffectiveSelection == "other_osty" &&
                    !freshPersistedOwn.FollowsOwnerBody,
                "规则 2.2：队友 202 手选独立随从 other_osty 后，同一存活实体与下一场新召唤的同组实体都必须保留 other_osty。");

            manualCompanionsField.Remove((remoteOwner.NetId, "osty"));
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", "BlueWitchNecrobinder");
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            var freshFollowDespiteLocalDecouple = MultiplayerSkinSync.ResolveCreatureVisualOwnership(freshNextBattleOsty);
            Require(freshFollowDespiteLocalDecouple.FollowsOwnerBody &&
                    !freshFollowDespiteLocalDecouple.IsIndependentCompanion &&
                    freshFollowDespiteLocalDecouple.EffectiveBehaviorProviderId == "BlueWitchNecrobinder",
                "规则 2.2：队友未手选随从时，即使本机随从已解耦为原版，队友新随从仍必须跟随队友自己的有效本体（BlueWitch）。");

            manualCompanionsField[(remoteOwner.NetId, "osty")] = SkinCatalog.BaseOptionId;
            var freshExplicitBaseOwn = MultiplayerSkinSync.ResolveCreatureVisualOwnership(freshNextBattleOsty);
            Require(freshExplicitBaseOwn.IsIndependentCompanion && !freshExplicitBaseOwn.FollowsOwnerBody &&
                    freshExplicitBaseOwn.EffectiveSelection == SkinCatalog.BaseOptionId &&
                    freshExplicitBaseOwn.EffectiveBehaviorProviderId == null,
                "队友随从显式设为游戏原版（__base__）时，新随从必须保持原版且绝不继承主人整包提供者。");
            manualCompanionsField.Remove((remoteOwner.NetId, "osty"));
        }
        finally
        {
            combatHarmony.UnpatchAll(combatHarmony.Id);
            activeRuntimes.Remove(providerA);
            activeRuntimes.Remove(providerB);
            necroGroup.Options.Remove(optA);
            necroGroup.Options.Remove(optB);
            necroGroup.Options.Remove(optGlobal);
            necroGroup.Options.Remove(optPure);
            foreach (var id in new[] { providerA, providerB, providerGlobal })
            {
                fullSet.Remove(id);
                fullMap.Remove(id);
            }
            if (hadAssemblyEntry) providersByAssembly[testAssembly] = prevAssemblyCopy!;
            else providersByAssembly.Remove(testAssembly);
            manual.Clear();
            _combatDeltaMounts.Clear();
            _factoryAVisual = null;
            _factoryBVisual = null;
            var scopeStack = AccessTools.Field(typeof(SkinService), "_activeResourceScopeSelections").GetValue(null) as Stack<IReadOnlyDictionary<string, string>>;
            scopeStack?.Clear();
        }
    }

    private static void VerifyIssue13OstyZOrder()
    {
        Require(CharacterAppearanceRuntime.ShouldMoveOstyBehindOwner(isOsty: true, sameParent: true, ostyIndex: 2, ownerIndex: 1),
            "奥斯提子索引大于主人（绘在主人前方）且同父节点时，必须移回主人后方。");
        Require(!CharacterAppearanceRuntime.ShouldMoveOstyBehindOwner(isOsty: true, sameParent: true, ostyIndex: 0, ownerIndex: 1),
            "奥斯提已在主人后方时不得多余移动。");
        Require(!CharacterAppearanceRuntime.ShouldMoveOstyBehindOwner(isOsty: false, sameParent: true, ostyIndex: 2, ownerIndex: 1),
            "非奥斯提宠物不得改动原生层序。");
        Require(!CharacterAppearanceRuntime.ShouldMoveOstyBehindOwner(isOsty: true, sameParent: false, ostyIndex: 2, ownerIndex: 1),
            "不在同一父节点下不得跨节点移动。");

        var layoutPostfix = AccessTools.DeclaredMethod(
            typeof(Entry).Assembly.GetType("STS2SkinChanger.Ui.CharacterAppearancePlayerLayoutPatch", true)!,
            "Postfix");
        var addCreaturePatchType = typeof(Entry).Assembly.GetType("STS2SkinChanger.Ui.CharacterAppearanceAddCreaturePatch");
        var addCreaturePostfix = addCreaturePatchType == null ? null : AccessTools.DeclaredMethod(addCreaturePatchType, "Postfix");
        Require(layoutPostfix != null && addCreaturePostfix != null,
            "奥斯提层序修正必须同时挂接 NCombatRoom.PositionPlayersAndPets 与 NCombatRoom.AddCreature 两个入口。");
        Require(typeof(NCombatRoom).GetMethod(nameof(NCombatRoom.AddCreature)) != null,
            "游戏程序集必须存在 NCombatRoom.AddCreature 目标方法。");
    }

    private static void SetConfig(PropertyInfo configProperty, FieldInfo configLoadedField, Type configType, string json)
    {
        var config = JsonSerializer.Deserialize(json, configType)!;
        configProperty.SetValue(null, config);
        configLoadedField.SetValue(null, true);
    }

    private static Creature CreateRemoteOsty(ulong netId, out Player owner)
    {
        var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));

        owner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(owner, necro);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(owner, netId);
        var ownerCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField").SetValue(ownerCreature, owner);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField").SetValue(owner, ownerCreature);

        var ostyModel = (Osty)RuntimeHelpers.GetUninitializedObject(typeof(Osty));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(ostyModel, new ModelId("MONSTER", "OSTY"));

        var ostyCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "_petOwner").SetValue(ostyCreature, owner);
        AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(ostyCreature, ostyModel);
        return ostyCreature;
    }

    private static SkinCatalog CreateCatalog()
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var necro = new SkinGroup("necrobinder", "necrobinder");
        necro.Options.Add(new SkinOption("RedHoodNecrobinder", "RedHood", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption(TomJerryOstyCompat.ProviderId, "TomJerry", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption("BlueWitchNecrobinder", "BlueWitch", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var osty = new SkinGroup("osty", "osty");
        osty.Options.Add(new SkinOption(TomJerryOstyCompat.ProviderId, "TomJerry", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        osty.Options.Add(new SkinOption("other_osty", "OtherOsty", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var emptyGame = (PckArchive)RuntimeHelpers.GetUninitializedObject(typeof(PckArchive));
        AccessTools.Field(typeof(PckArchive), "<Path>k__BackingField").SetValue(emptyGame, "GameBaseline.pck");
        var entriesField = AccessTools.Field(typeof(PckArchive), "_entries");
        entriesField.SetValue(emptyGame, Activator.CreateInstance(entriesField.FieldType, [StringComparer.OrdinalIgnoreCase]));
        AccessTools.Field(typeof(SkinCatalog), "_gameArchive").SetValue(catalog, emptyGame);
        AccessTools.Field(typeof(SkinCatalog), "_globalWriteProtection").SetValue(catalog,
            new Lazy<GlobalWriteProtection>(() => new GlobalWriteProtection(emptyGame, static _ => [])));
        AccessTools.Field(typeof(SkinCatalog), "_groups").SetValue(catalog, new List<SkinGroup> { necro, osty });
        AccessTools.Field(typeof(SkinCatalog), "_baselineIndexes").SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes").SetValue(catalog, new List<PckResourceIndex>());
        AccessTools.Field(typeof(SkinCatalog), "_configuredCardGroups").SetValue(catalog, Array.Empty<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_pckCardOptions").SetValue(catalog, Array.Empty<CardSkinOption>());
        AccessTools.Field(typeof(SkinCatalog), "_cardGroups").SetValue(catalog, new List<CardSkinGroup>());
        AccessTools.Field(typeof(SkinCatalog), "_passthroughLocalizationFiles").SetValue(catalog, new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase));
        var dialogueField = AccessTools.Field(typeof(SkinCatalog), "_characterDialogueLocalization")!;
        var dialogueItemType = dialogueField.FieldType.GetGenericArguments()[1];
        var emptyDialogueArray = Array.CreateInstance(dialogueItemType, 0);
        var toLookup = typeof(Enumerable).GetMethods()
            .Single(m => m.Name == nameof(Enumerable.ToLookup) && m.GetParameters().Length == 2)
            .MakeGenericMethod(dialogueItemType, typeof(string));
        var keySelector = typeof(MultiplayerSharedOstyFollowTests)
            .GetMethod(nameof(EmptyKeySelector), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(dialogueItemType)
            .CreateDelegate(typeof(Func<,>).MakeGenericType(dialogueItemType, typeof(string)));
        dialogueField.SetValue(catalog, toLookup.Invoke(null, [emptyDialogueArray, keySelector]));
        foreach (var setField in new[]
        {
            "_managedGodotScriptProviders", "_cosmeticLocalizationProviders", "_cosmeticLocalizationPaths",
            "_directCharacterRuntimeProviders", "_scopedMonsterRuntimeProviders", "_interactiveRuntimeProviders",
            "_instanceAnimationProviders"
        })
        {
            AccessTools.Field(typeof(SkinCatalog), setField).SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }
        AccessTools.Field(typeof(SkinCatalog), "_scopedMonsterRuntimeProviderGroups").SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_resourceGroupIds").SetValue(catalog, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderBaselineOverlays").SetValue(catalog, new Dictionary<string, IReadOnlyDictionary<string, ResourceFile>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_isolatedRelicProviderPaths").SetValue(catalog, new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase));
        AccessTools.Field(typeof(SkinCatalog), "_overlayDependencyCache").SetValue(catalog, new Dictionary<string, IReadOnlyDictionary<string, ResourceFile>>(StringComparer.Ordinal));
        AccessTools.Field(typeof(SkinCatalog), "_workshopSourceIds").SetValue(catalog, new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase));
        foreach (var field in typeof(SkinCatalog).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (field.GetValue(catalog) == null && field.FieldType.IsGenericType &&
                field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                field.SetValue(catalog, Activator.CreateInstance(field.FieldType));
            }
        }
        AccessTools.Field(typeof(SkinCatalog), "_characterAppearanceGroupIds").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "necrobinder" });
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders").SetValue(catalog, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RedHoodNecrobinder", TomJerryOstyCompat.ProviderId, "BlueWitchNecrobinder" });
        AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups").SetValue(catalog, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["RedHoodNecrobinder"] = ["necrobinder"],
            [TomJerryOstyCompat.ProviderId] = ["necrobinder", "osty"],
            ["BlueWitchNecrobinder"] = ["necrobinder"]
        });
        catalog.CompanionAutoFollow = false;
        return catalog;
    }

    private sealed class RestNodeMockState
    {
        public string Name = string.Empty;
        public Node? Parent;
        public List<Node> Children = [];
        public bool Visible = true;
        public Color Modulate = Colors.White;
        public Color SelfModulate = Colors.White;
        public Dictionary<string, Variant> Meta = new(StringComparer.Ordinal);
        public bool Freed;
    }

    private static readonly ConditionalWeakTable<object, RestNodeMockState> _restMockNodes = new();
    private static readonly ConditionalWeakTable<object, List<Node>> _restChildArrays = new();
    private static readonly ConditionalWeakTable<StringName, string> _restStringNames = new();
    private static readonly ConditionalWeakTable<NodePath, string> _restNodePaths = new();
    private static readonly Dictionary<Node, Player> _restCharacterPlayers = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<string, NRestSiteCharacter> _restSlotCharactersByContainerName = new(StringComparer.Ordinal);
    private static readonly List<Player> _restCallbackPlayers = [];
    private static bool _stubbornTomRestSpawn;

    private static RestNodeMockState EnsureRestMock(object node) =>
        _restMockNodes.GetOrCreateValue(node);

    private static void AttachRestMockChild(Node parent, Node child, string name)
    {
        var pState = EnsureRestMock(parent);
        var cState = EnsureRestMock(child);
        if (cState.Parent is { } oldParent && _restMockNodes.TryGetValue(oldParent, out var oldState))
        {
            oldState.Children.Remove(child);
        }

        cState.Name = name;
        cState.Parent = parent;
        cState.Freed = false;
        if (!pState.Children.Contains(child))
        {
            pState.Children.Add(child);
        }
    }

    private static bool MockStringNameCtor(StringName __instance, string? __0)
    {
        _restStringNames.AddOrUpdate(__instance, __0 ?? string.Empty);
        return false;
    }

    private static bool MockNodeHasMeta(GodotObject __instance, StringName __0, ref bool __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st) && _restStringNames.TryGetValue(__0, out var key))
        {
            __result = st.Meta.ContainsKey(key);
            return false;
        }

        return true;
    }

    private static bool MockNodeGetMeta(GodotObject __instance, StringName __0, Variant __1, ref Variant __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st) && _restStringNames.TryGetValue(__0, out var key))
        {
            __result = st.Meta.TryGetValue(key, out var val) ? val : __1;
            return false;
        }

        return true;
    }

    private static bool MockNodeSetMeta(GodotObject __instance, StringName __0, Variant __1)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st) && _restStringNames.TryGetValue(__0, out var key))
        {
            st.Meta[key] = __1;
            return false;
        }

        return true;
    }

    private static bool MockNodeRemoveMeta(GodotObject __instance, StringName __0)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st) && _restStringNames.TryGetValue(__0, out var key))
        {
            st.Meta.Remove(key);
            return false;
        }

        return true;
    }

    private static bool MockRestGetInstanceId(GodotObject __instance, ref ulong __result)
    {
        __result = (ulong)RuntimeHelpers.GetHashCode(__instance);
        return false;
    }

    private static bool MockRestIsInstanceValid(GodotObject? __0, ref bool __result)
    {
        __result = __0 != null && (!_restMockNodes.TryGetValue(__0, out var st) || !st.Freed);
        return false;
    }

    private static bool MockStringNameImplicit(string? __0, ref StringName __result)
    {
        var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
        _restStringNames.AddOrUpdate(sn, __0 ?? string.Empty);
        __result = sn;
        return false;
    }

    private static bool MockStringNameToString(StringName __instance, ref string __result)
    {
        if (_restStringNames.TryGetValue(__instance, out var value))
        {
            __result = value;
            return false;
        }

        return true;
    }

    private static bool MockNodePathImplicit(string? __0, ref NodePath __result)
    {
        var np = (NodePath)RuntimeHelpers.GetUninitializedObject(typeof(NodePath));
        _restNodePaths.AddOrUpdate(np, __0 ?? string.Empty);
        __result = np;
        return false;
    }

    private static bool MockNodePathToString(NodePath __instance, ref string __result)
    {
        if (_restNodePaths.TryGetValue(__instance, out var value))
        {
            __result = value;
            return false;
        }

        return true;
    }

    private static bool MockRestGetName(Node __instance, ref StringName __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
            _restStringNames.AddOrUpdate(sn, st.Name);
            __result = sn;
            return false;
        }

        return true;
    }

    private static bool MockRestGetParent(Node __instance, ref Node? __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Parent;
            return false;
        }

        return true;
    }

    private static bool MockRestGetChildren(Node __instance, ref Godot.Collections.Array<Node> __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            var arr = (Godot.Collections.Array<Node>)RuntimeHelpers.GetUninitializedObject(typeof(Godot.Collections.Array<Node>));
            GC.SuppressFinalize(arr);
            _restChildArrays.AddOrUpdate(arr, st.Children.ToList());
            __result = arr;
            return false;
        }

        return true;
    }

    private static bool MockRestArrayGetEnumerator(
        Godot.Collections.Array<Node> __instance,
        ref IEnumerator<Node> __result)
    {
        if (_restChildArrays.TryGetValue(__instance, out var list))
        {
            __result = list.GetEnumerator();
            return false;
        }

        return true;
    }

    private static bool MockRestArrayGetCount(Godot.Collections.Array<Node> __instance, ref int __result)
    {
        if (_restChildArrays.TryGetValue(__instance, out var list))
        {
            __result = list.Count;
            return false;
        }

        return true;
    }

    private static bool MockRestRemoveChild(Node __instance, Node __0)
    {
        if (_restMockNodes.TryGetValue(__instance, out var pState))
        {
            pState.Children.Remove(__0);
            if (_restMockNodes.TryGetValue(__0, out var cState) && ReferenceEquals(cState.Parent, __instance))
            {
                cState.Parent = null;
            }

            return false;
        }

        return true;
    }

    private static bool MockRestQueueFree(Node __instance)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            st.Freed = true;
            return false;
        }

        return true;
    }

    private static bool MockRestGetNodeOrNullNonGeneric(Node __instance, NodePath? __0, ref Node? __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            var pathStr = __0 != null && _restNodePaths.TryGetValue(__0, out var text)
                ? text
                : string.Empty;
            __result = st.Children.FirstOrDefault(c =>
                _restMockNodes.TryGetValue(c, out var cs) && !cs.Freed && cs.Name == pathStr);
            return false;
        }

        return true;
    }

    private static bool MockRestGetNodeOrNullGenericCanvasItem(Node __instance, NodePath? __0, ref CanvasItem? __result)
    {
        Node? found = null;
        MockRestGetNodeOrNullNonGeneric(__instance, __0, ref found);
        __result = found as CanvasItem;
        return false;
    }

    private static bool MockRestGetNodeOrNullGenericNode(Node __instance, NodePath? __0, ref Node? __result) =>
        MockRestGetNodeOrNullNonGeneric(__instance, __0, ref __result);

    private static bool MockCanvasGetVisible(CanvasItem __instance, ref bool __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Visible;
            return false;
        }

        return true;
    }

    private static bool MockCanvasSetVisible(CanvasItem __instance, bool __0)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            st.Visible = __0;
            return false;
        }

        return true;
    }

    private static bool MockCanvasGetModulate(CanvasItem __instance, ref Color __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.Modulate;
            return false;
        }

        return true;
    }

    private static bool MockCanvasSetModulate(CanvasItem __instance, Color __0)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            st.Modulate = __0;
            return false;
        }

        return true;
    }

    private static bool MockCanvasGetSelfModulate(CanvasItem __instance, ref Color __result)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            __result = st.SelfModulate;
            return false;
        }

        return true;
    }

    private static bool MockCanvasSetSelfModulate(CanvasItem __instance, Color __0)
    {
        if (_restMockNodes.TryGetValue(__instance, out var st))
        {
            st.SelfModulate = __0;
            return false;
        }

        return true;
    }

    private static bool MockRestCharacterGetPlayer(NRestSiteCharacter __instance, ref Player __result)
    {
        if (_restCharacterPlayers.TryGetValue(__instance, out var player))
        {
            __result = player;
            return false;
        }

        return true;
    }

    private static void ConfigReflectingTomJerryRestReadyPostfix(NRestSiteRoom __instance)
    {
        // Mirrors Workshop 3845211404 NRestSiteRoom_Ready_TomJerry_Patch.Postfix + ShouldReplaceOsty:
        // reads SkinService.Config directly (bypassing thread scopes) and fades original Osty Modulate.A -> 0
        // whenever adding TomJerryCampTom_<i>.
        var runState = (IRunState)AccessTools.Field(typeof(NRestSiteRoom), "_runState").GetValue(__instance)!;
        var cfg = SkinService.Config;
        var configAllowsOsty = !string.IsNullOrEmpty(cfg.CompanionImpostorSkinId) || !string.IsNullOrEmpty(cfg.CompanionProviderVariantId)
            ? false
            : cfg.CompanionSelectionDecoupled
                ? TomJerryOstyCompat.MatchesProvider(cfg.Selections.GetValueOrDefault("osty"))
                : TomJerryOstyCompat.MatchesProvider(cfg.Selections.GetValueOrDefault("necrobinder"));

        var players = runState.Players;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].Character is not Necrobinder)
            {
                continue;
            }

            var containerKey = "Character_" + (i + 1);
            var restCharacter = _restSlotCharactersByContainerName[containerKey];
            var slotContainer = EnsureRestMock(restCharacter).Parent!;

            var jerryName = TomJerryOstyCompat.AuthorRestJerryNodePrefix + i;
            if (!EnsureRestMock(slotContainer).Children.Any(c => EnsureRestMock(c).Name == jerryName && !EnsureRestMock(c).Freed))
            {
                AttachRestMockChild(slotContainer, FakeGodot<Node2D>(), jerryName);
            }

            if (_stubbornTomRestSpawn || configAllowsOsty)
            {
                var tomName = TomJerryOstyCompat.AuthorRestNodePrefix + i;
                if (!EnsureRestMock(slotContainer).Children.Any(c => EnsureRestMock(c).Name == tomName && !EnsureRestMock(c).Freed))
                {
                    AttachRestMockChild(slotContainer, FakeGodot<Node2D>(), tomName);
                }

                var ostyNode = EnsureRestMock(restCharacter).Children.FirstOrDefault(c => EnsureRestMock(c).Name == "Osty");
                if (ostyNode != null)
                {
                    var ostyState = EnsureRestMock(ostyNode);
                    ostyState.Modulate = new Color(1f, 1f, 1f, 0f);
                }
            }
        }
    }

    private static void VerifyRestSiteCompanionAuthorCallbacks(
        Player remoteOwner,
        IDictionary manual,
        IDictionary manualCompanions)
    {
        const string tempPoroRestPack = "MockPoroRestPack";
        var loaderType = typeof(ManagedSkinModLoader);
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes").GetValue(null)!;
        var runtimeType = loaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
        var patchType = loaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
        var kindType = loaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
        var postfixKind = Enum.Parse(kindType, "Postfix");

        var catalog = SkinService.Catalog!;
        var necroGroup = catalog.Groups.Single(g => g.Id == "necrobinder");
        var ostyGroup = catalog.Groups.Single(g => g.Id == "osty");
        var fullSet = (HashSet<string>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders").GetValue(catalog)!;
        var fullMap = (Dictionary<string, IReadOnlyList<string>>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups").GetValue(catalog)!;
        var orchisOption = new SkinOption(OrchisSkinFixCompat.ProviderId, "Orchis", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true);
        var poroOwnerOption = new SkinOption(tempPoroRestPack, "MockPoroRest", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true);
        var cosmeticIndexes = (List<PckResourceIndex>)AccessTools.Field(typeof(SkinCatalog), "_cosmeticIndexes").GetValue(catalog)!;
        var tempPoroDir = Path.Combine(Path.GetTempPath(), "sts2sc-rest-poro-" + Guid.NewGuid().ToString("N"));
        PckArchive? poroArchive = null;
        var hadOldTomRuntime = activeRuntimes.Contains(TomJerryOstyCompat.ProviderId);
        var oldTomRuntime = hadOldTomRuntime ? activeRuntimes[TomJerryOstyCompat.ProviderId] : null;
        var config = (SkinConfig)SkinService.Config;

        var localHarmony = new Harmony("tests.multiplayer-restsite-companion-callbacks");
        try
        {
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetInstanceId)));
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestIsInstanceValid)));
            localHarmony.Patch(AccessTools.Constructor(typeof(StringName), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockStringNameCtor)));
            localHarmony.Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockStringNameImplicit)));
            localHarmony.Patch(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockStringNameToString)));
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.HasMeta)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodeHasMeta)));
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetMeta)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodeGetMeta)));
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.SetMeta)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodeSetMeta)));
            localHarmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.RemoveMeta)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodeRemoveMeta)));
            localHarmony.Patch(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodePathImplicit)));
            localHarmony.Patch(AccessTools.Method(typeof(NodePath), nameof(NodePath.ToString)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockNodePathToString)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetName)));
            localHarmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetParent)));
            localHarmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.GetChildren)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetChildren)));
            localHarmony.Patch(AccessTools.Method(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.GetEnumerator)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestArrayGetEnumerator)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.Count)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestArrayGetCount)));
            localHarmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestRemoveChild)));
            localHarmony.Patch(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestQueueFree)));
            localHarmony.Patch(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)])!,
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetNodeOrNullNonGeneric)));
            var genericGetNode = typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetNodeOrNull) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            localHarmony.Patch(genericGetNode.MakeGenericMethod(typeof(CanvasItem)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetNodeOrNullGenericCanvasItem)));
            localHarmony.Patch(genericGetNode.MakeGenericMethod(typeof(Node)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestGetNodeOrNullGenericNode)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasGetVisible)));
            localHarmony.Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasSetVisible)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasGetModulate)));
            localHarmony.Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasSetModulate)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasGetSelfModulate)));
            localHarmony.Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockCanvasSetSelfModulate)));
            localHarmony.Patch(AccessTools.PropertyGetter(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.Player)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(MockRestCharacterGetPlayer)));
            localHarmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.BeginSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubBeginNodeReadyTracking)));
            localHarmony.Patch(AccessTools.Method(loaderType, nameof(ManagedSkinModLoader.EndSelectedNodeReadyTracking)),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubEndNodeReadyTracking)));
            localHarmony.Patch(AccessTools.Method(loaderType, "GetTrackedNodeReadyAdditions"),
                prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(StubGetTrackedAdditions)));

            // Prepare Poro PCK so poro:base resolves cleanly for both players.
            Directory.CreateDirectory(tempPoroDir);
            var poroPckPath = Path.Combine(tempPoroDir, tempPoroRestPack + ".pck");
            PckArchive.Write(poroPckPath, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://MockPoroRestPack/scripts/spine_factory.gd"] = System.Text.Encoding.UTF8.GetBytes("extends RefCounted\n"),
                ["res://MockPoroRestPack/spine42/poro_bot01/poro_bot01.spine-json"] = System.Text.Encoding.UTF8.GetBytes("{}")
            });
            poroArchive = PckArchive.Open(poroPckPath);
            var poroMod = new SkinModDescriptor(tempPoroRestPack, tempPoroRestPack, poroPckPath, false, tempPoroDir, true, tempPoroRestPack);
            var poroIndex = PckResourceIndex.Build(poroMod, poroArchive, new(StringComparer.OrdinalIgnoreCase), _ => false);
            necroGroup.Options.Add(poroOwnerOption);
            cosmeticIndexes.Add(poroIndex);
            AccessTools.Field(typeof(PoroVariantBridge), "_catalog").SetValue(null, null);

            var localOwner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(localOwner, remoteOwner.Character);
            AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(localOwner, 101UL);

            var restRoom = FakeGodot<NRestSiteRoom>();
            var char1Container = FakeGodot<Control>();
            var char2Container = FakeGodot<Control>();
            EnsureRestMock(char1Container).Name = "Character_1";
            EnsureRestMock(char2Container).Name = "Character_2";
            var localRest = FakeGodot<NRestSiteCharacter>();
            var teammateRest = FakeGodot<NRestSiteCharacter>();
            var localOstyNode = FakeGodot<Node2D>();
            var teammateOstyNode = FakeGodot<Node2D>();
            AttachRestMockChild(char1Container, localRest, "Player0");
            AttachRestMockChild(char2Container, teammateRest, "Player1");
            AttachRestMockChild(localRest, localOstyNode, "Osty");
            AttachRestMockChild(teammateRest, teammateOstyNode, "Osty");
            _restCharacterPlayers[localRest] = localOwner;
            _restCharacterPlayers[teammateRest] = remoteOwner;
            _restSlotCharactersByContainerName["Character_1"] = localRest;
            _restSlotCharactersByContainerName["Character_2"] = teammateRest;

            var restChars = new List<NRestSiteCharacter> { localRest, teammateRest };
            var restAnims = new List<NRestSiteCharacter> { localRest, teammateRest };
            AccessTools.Field(typeof(NRestSiteRoom), "<Characters>k__BackingField").SetValue(restRoom, restChars);
            AccessTools.Field(typeof(NRestSiteRoom), "characterAnims").SetValue(restRoom, restAnims);
            var proxyRunState = DispatchProxy.Create<IRunState, FakeRunStateProxy>();
            ((FakeRunStateProxy)(object)proxyRunState).Players = [localOwner, remoteOwner];
            AccessTools.Field(typeof(NRestSiteRoom), "_runState").SetValue(restRoom, proxyRunState);

            // Install TomAndJerry NRestSiteRoom._Ready callback reflecting on live SkinService.Config.
            var tomRt = RuntimeHelpers.GetUninitializedObject(runtimeType);
            var tomPatch = Activator.CreateInstance(
                patchType,
                AccessTools.Method(typeof(NRestSiteRoom), nameof(NRestSiteRoom._Ready))!,
                AccessTools.Method(typeof(MultiplayerSharedOstyFollowTests), nameof(ConfigReflectingTomJerryRestReadyPostfix))!,
                postfixKind,
                400,
                Array.Empty<string>(),
                Array.Empty<string>(),
                false)!;
            var arr = Array.CreateInstance(patchType, 1);
            arr.SetValue(tomPatch, 0);
            AccessTools.Field(runtimeType, "<Patches>k__BackingField").SetValue(tomRt, Array.CreateInstance(patchType, 0));
            AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField").SetValue(tomRt, arr);
            AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")
                .SetValue(tomRt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField").FieldType));
            activeRuntimes[TomJerryOstyCompat.ProviderId] = tomRt;

            bool HasMockChild(Node container, string name) =>
                EnsureRestMock(container).Children.Any(c => !EnsureRestMock(c).Freed && EnsureRestMock(c).Name == name);
            void ClearMockActors(Node container) =>
                EnsureRestMock(container).Children.RemoveAll(c =>
                    EnsureRestMock(c).Name.StartsWith(TomJerryOstyCompat.AuthorRestJerryNodePrefix, StringComparison.Ordinal) ||
                    EnsureRestMock(c).Name.StartsWith(TomJerryOstyCompat.AuthorRestNodePrefix, StringComparison.Ordinal));

            var replayRestPatch = AccessTools.DeclaredMethod(typeof(RestSitePlayerAppearancePatch), "Postfix")!;

            // 1) Local = TomAndJerry + Follow, Teammate = TomAndJerry: test FollowOwner -> GameDefault -> Poro!
            config.Selections["necrobinder"] = TomJerryOstyCompat.ProviderId;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            config.CompanionSelectionDecoupled = false;
            config.CompanionImpostorSkinId = null;
            config.CompanionProviderVariantId = null;
            config.CompanionRandomEnabled = false;
            manual.Clear();
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", TomJerryOstyCompat.ProviderId);

            // 1a. Teammate FollowOwner -> both local & teammate show Jerry + Tom.
            manualCompanions.Remove((remoteOwner.NetId, "osty"));
            replayRestPatch.Invoke(null, [restRoom]);
            Require(HasMockChild(char1Container, "TomJerryCampJerry_0") && HasMockChild(char1Container, "TomJerryCampTom_0") &&
                    HasMockChild(char2Container, "TomJerryCampJerry_1") && HasMockChild(char2Container, "TomJerryCampTom_1"),
                "双汤姆进火堆且队友随从为跟随时，双方都应允许挂出作者汤姆与杰瑞。");

            // 1b. Teammate GameDefault (__base__) -> teammate gets ONLY Jerry, NO Tom, Osty remains visible alpha=1; neighbor keeps Tom!
            ClearMockActors(char1Container);
            ClearMockActors(char2Container);
            EnsureRestMock(localOstyNode).Visible = true;
            EnsureRestMock(localOstyNode).Modulate = Colors.White;
            EnsureRestMock(teammateOstyNode).Visible = true;
            EnsureRestMock(teammateOstyNode).Modulate = Colors.White;
            manualCompanions[(remoteOwner.NetId, "osty")] = SkinCatalog.BaseOptionId;
            replayRestPatch.Invoke(null, [restRoom]);
            Require(HasMockChild(char1Container, "TomJerryCampJerry_0") && HasMockChild(char1Container, "TomJerryCampTom_0") &&
                    HasMockChild(char2Container, "TomJerryCampJerry_1") && !HasMockChild(char2Container, "TomJerryCampTom_1") &&
                    EnsureRestMock(teammateOstyNode).Visible && EnsureRestMock(teammateOstyNode).Modulate.A >= 0.999f &&
                    !config.CompanionSelectionDecoupled &&
                    config.Selections["necrobinder"] == TomJerryOstyCompat.ProviderId &&
                    config.Selections["osty"] == SkinCatalog.BaseOptionId,
                "队友汤姆随从选游戏默认时，火堆必须保住队友杰瑞、阻断作者汤姆并保持原骨手完全不透明，且不得污损本机配置与邻座汤姆。");

            // 1c. Teammate Independent Poro (poro:base) -> teammate gets ONLY Jerry, NO author Tom; neighbor keeps Tom!
            ClearMockActors(char1Container);
            ClearMockActors(char2Container);
            EnsureRestMock(teammateOstyNode).Visible = true;
            EnsureRestMock(teammateOstyNode).Modulate = Colors.White;
            manualCompanions[(remoteOwner.NetId, "osty")] = "poro:base";
            replayRestPatch.Invoke(null, [restRoom]);
            Require(HasMockChild(char1Container, "TomJerryCampJerry_0") && HasMockChild(char1Container, "TomJerryCampTom_0") &&
                    HasMockChild(char2Container, "TomJerryCampJerry_1") && !HasMockChild(char2Container, "TomJerryCampTom_1") &&
                    EnsureRestMock(teammateOstyNode).Visible && EnsureRestMock(teammateOstyNode).Modulate.A >= 0.999f,
                "队友汤姆随从手选独立魄罗时，火堆必须阻断作者汤姆并恢复/保持原骨手不透明，让魄罗接管；邻座汤姆不受影响。");

            // 1d. Stubborn author callback (spawns TomJerryCampTom_1 and sets Osty alpha=0 even under projection):
            //     post-replay & DeduplicateRestSiteRoom must remove TomJerryCampTom_1 and restore Osty alpha=1 + Visible=true!
            ClearMockActors(char1Container);
            ClearMockActors(char2Container);
            EnsureRestMock(teammateOstyNode).Visible = true;
            EnsureRestMock(teammateOstyNode).Modulate = Colors.White;
            manualCompanions[(remoteOwner.NetId, "osty")] = SkinCatalog.BaseOptionId;
            _stubbornTomRestSpawn = true;
            replayRestPatch.Invoke(null, [restRoom]);
            _stubbornTomRestSpawn = false;
            Require(HasMockChild(char1Container, "TomJerryCampJerry_0") && HasMockChild(char1Container, "TomJerryCampTom_0") &&
                    HasMockChild(char2Container, "TomJerryCampJerry_1") && !HasMockChild(char2Container, "TomJerryCampTom_1") &&
                    EnsureRestMock(teammateOstyNode).Visible && EnsureRestMock(teammateOstyNode).Modulate.A >= 0.999f,
                "即使作者回调强行生成队友 TomJerryCampTom_1 并把原骨手透明度置 0，回放与房间去重后也必须清掉队友汤姆并把原骨手透明度与可见性恢复为 1。");

            // Verify coordinator Apply for GameDefault clears lingering author Tom and restores Osty visibility/opacity.
            AttachRestMockChild(char2Container, FakeGodot<Node2D>(), "TomJerryCampTom_1");
            EnsureRestMock(teammateOstyNode).Modulate = new Color(1f, 1f, 1f, 0f);
            EnsureRestMock(teammateOstyNode).Visible = false;
            CoreRestSiteCoordinator.BindCharacter(teammateRest);
            Require(!HasMockChild(char2Container, "TomJerryCampTom_1") &&
                    EnsureRestMock(teammateOstyNode).Visible &&
                    EnsureRestMock(teammateOstyNode).Modulate.A >= 0.999f,
                "RestSiteCompanionCoordinator 在队友选游戏默认时必须清掉残留作者汤姆并恢复原骨手可见与不透明。");

            // 1e. Reverse symmetry: Local = GameDefault, Teammate = FollowOwner -> Local has NO Tom & alpha=1, Teammate has Tom!
            ClearMockActors(char1Container);
            ClearMockActors(char2Container);
            EnsureRestMock(localOstyNode).Visible = true;
            EnsureRestMock(localOstyNode).Modulate = Colors.White;
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            manualCompanions.Remove((remoteOwner.NetId, "osty"));
            replayRestPatch.Invoke(null, [restRoom]);
            Require(HasMockChild(char1Container, "TomJerryCampJerry_0") && !HasMockChild(char1Container, "TomJerryCampTom_0") &&
                    EnsureRestMock(localOstyNode).Visible && EnsureRestMock(localOstyNode).Modulate.A >= 0.999f &&
                    HasMockChild(char2Container, "TomJerryCampJerry_1") && HasMockChild(char2Container, "TomJerryCampTom_1"),
                "对称验证：本机选游戏默认而队友跟随时，本机无作者汤姆且原骨手保持透明度 1，队友仍正常挂汤姆。");

            // 2) OrchisSkinFix two-Necrobinder RestSite skeleton filtering:
            //    lloyd_relax_skel_data.tres MUST obey each slot owner's Osty selection (Follow -> true, __base__/poro -> false),
            //    keeping body skeleton (rest_site_necrobinder_skel_data.tres -> true) and neighbor player intact!
            necroGroup.Options.Add(orchisOption);
            ostyGroup.Options.Add(orchisOption);
            fullSet.Add(OrchisSkinFixCompat.ProviderId);
            fullMap[OrchisSkinFixCompat.ProviderId] = ["necrobinder", "osty"];
            config.Selections["necrobinder"] = OrchisSkinFixCompat.ProviderId;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            config.CompanionSelectionDecoupled = false;
            manual[(remoteOwner.NetId, "NECROBINDER")] = ("necrobinder", OrchisSkinFixCompat.ProviderId);

            var enterOrchisRest = AccessTools.DeclaredMethod(typeof(OrchisSkinFixCompat), "EnterRestSitePlayer")!;
            var filterOrchisSkeleton = AccessTools.DeclaredMethod(typeof(OrchisSkinFixCompat), "FilterRestSiteSkeleton")!;
            var exitOrchisRest = AccessTools.DeclaredMethod(typeof(OrchisSkinFixCompat), "ExitRestSitePlayer")!;
            const string orchisBodyPath = "res://OrchisNecrobinderSkinMod/animations/rest_site/necrobinder/rest_site_necrobinder_skel_data.tres";
            const string orchisOstyPath = "res://OrchisNecrobinderSkinMod/animations/rest_site/necrobinder/lloyd_relax_skel_data.tres";

            bool CheckOrchisSkeletonAllowed(NRestSiteCharacter restChar, string path)
            {
                object?[] enterArgs = [restChar, null];
                enterOrchisRest.Invoke(null, enterArgs);
                try
                {
                    object? sentinelResource = FakeGodot<Resource>();
                    object?[] filterArgs = [path, sentinelResource];
                    var allowed = (bool)filterOrchisSkeleton.Invoke(null, filterArgs)!;
                    if (!allowed)
                    {
                        Require(filterArgs[1] == null, "被拦截的火堆骨架必须清空 __result。");
                    }

                    return allowed;
                }
                finally
                {
                    exitOrchisRest.Invoke(null, [enterArgs[1]]);
                }
            }

            // 2a. Teammate = FollowOwner -> body true, osty true.
            manualCompanions.Remove((remoteOwner.NetId, "osty"));
            Require(CheckOrchisSkeletonAllowed(teammateRest, orchisBodyPath) &&
                    CheckOrchisSkeletonAllowed(teammateRest, orchisOstyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisBodyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisOstyPath),
                "双奥契丝进火堆且随从为跟随时，双方本体与奥斯提骨架都应放行。");

            // 2b. Teammate = GameDefault (__base__) -> teammate body true, teammate osty FALSE; neighbor local stays TRUE!
            manualCompanions[(remoteOwner.NetId, "osty")] = SkinCatalog.BaseOptionId;
            Require(CheckOrchisSkeletonAllowed(teammateRest, orchisBodyPath) &&
                    !CheckOrchisSkeletonAllowed(teammateRest, orchisOstyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisBodyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisOstyPath),
                "队友奥契丝本体不变但奥斯提显式选游戏默认时，火堆必须放行本体骨架并拦截 lloyd_relax_skel_data.tres，且邻座奥契丝仍完整放行。");

            // 2c. Teammate = Independent Poro (poro:base) -> teammate body true, teammate osty FALSE; neighbor local stays TRUE!
            manualCompanions[(remoteOwner.NetId, "osty")] = "poro:base";
            Require(CheckOrchisSkeletonAllowed(teammateRest, orchisBodyPath) &&
                    !CheckOrchisSkeletonAllowed(teammateRest, orchisOstyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisBodyPath) &&
                    CheckOrchisSkeletonAllowed(localRest, orchisOstyPath),
                "队友奥契丝随从选独立魄罗时，火堆必须拦截奥契丝随从骨架，让独立魄罗按原骨手锚点接管。");

            // 2d. Local decoupled -> GameDefault while teammate -> FollowOwner: local osty FALSE, teammate osty TRUE.
            config.CompanionSelectionDecoupled = true;
            config.Selections["osty"] = SkinCatalog.BaseOptionId;
            manualCompanions.Remove((remoteOwner.NetId, "osty"));
            Require(CheckOrchisSkeletonAllowed(localRest, orchisBodyPath) &&
                    !CheckOrchisSkeletonAllowed(localRest, orchisOstyPath) &&
                    CheckOrchisSkeletonAllowed(teammateRest, orchisBodyPath) &&
                    CheckOrchisSkeletonAllowed(teammateRest, orchisOstyPath),
                "对称验证：本机奥契丝随从解耦选原版而队友跟随时，仅拦截本机火堆奥斯提骨架、放行队友奥斯提骨架。");
        }
        finally
        {
            _stubbornTomRestSpawn = false;
            localHarmony.UnpatchAll(localHarmony.Id);
            if (hadOldTomRuntime) activeRuntimes[TomJerryOstyCompat.ProviderId] = oldTomRuntime;
            else activeRuntimes.Remove(TomJerryOstyCompat.ProviderId);
            necroGroup.Options.Remove(orchisOption);
            ostyGroup.Options.Remove(orchisOption);
            fullSet.Remove(OrchisSkinFixCompat.ProviderId);
            fullMap.Remove(OrchisSkinFixCompat.ProviderId);
            necroGroup.Options.Remove(poroOwnerOption);
            cosmeticIndexes.RemoveAll(idx => idx.Mod.Id == tempPoroRestPack);
            AccessTools.Field(typeof(PoroVariantBridge), "_catalog").SetValue(null, null);
            poroArchive?.Dispose();
            try { if (Directory.Exists(tempPoroDir)) Directory.Delete(tempPoroDir, recursive: true); } catch { }
            _restCharacterPlayers.Clear();
            _restSlotCharactersByContainerName.Clear();
            _restCallbackPlayers.Clear();
            manual.Clear();
            manualCompanions.Clear();
        }
    }

    private static T FakeGodot<T>() where T : GodotObject => (T)FakeGodot(typeof(T));

    private static GodotObject FakeGodot(Type type)
    {
        var obj = (GodotObject)RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(obj);
        return obj;
    }

    private static string EmptyKeySelector<T>(T _) => string.Empty;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public class FakeRunStateProxy : DispatchProxy
{
    public IReadOnlyList<Player> Players { get; set; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "get_Players")
        {
            return Players;
        }

        return targetMethod?.ReturnType.IsValueType == true && targetMethod.ReturnType != typeof(void)
            ? Activator.CreateInstance(targetMethod.ReturnType)
            : null;
    }
}
