using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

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
            "_netService", "_inRun", "_runModeSnapshot", "_runSelectionSnapshot", "_runIndependentOsty"
        };
        var previousSyncFields = syncFieldNames.ToDictionary(
            name => name,
            name => AccessTools.Field(sync, name).GetValue(null));

        var available = (IDictionary)AccessTools.Field(sync, "AvailableSelections").GetValue(null)!;
        var manual = (IDictionary)AccessTools.Field(sync, "ManualSelections").GetValue(null)!;
        var oldAvailable = available.Cast<DictionaryEntry>().ToArray();
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var petChoices = AccessTools.Field(sync, "PetSkinChoices").GetValue(null)!;
        var petChoicesType = petChoices.GetType();
        var petChoiceType = sync.GetNestedType("PetSkinChoice", BindingFlags.NonPublic)!;
        var addOrUpdatePetChoice = petChoicesType.GetMethod("AddOrUpdate")!;
        var removePetChoice = petChoicesType.GetMethod("Remove", [typeof(Creature)])!;
        var allowVisualFactory = AccessTools.DeclaredMethod(
            typeof(RedHoodCompanionCompat),
            "AllowVisualFactory",
            [typeof(Creature), typeof(bool).MakeByRefType()])!;

        var harmony = new Harmony("tests.multiplayer-shared-osty-follow");
        var remoteOsty = CreateRemoteOsty(out var remoteOwner);
        try
        {
            foreach (var method in assembly.GetType("STS2SkinChanger.Core.ModLog", true)!
                         .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(m => m.Name is "Info" or "Warn" or "Error"))
            {
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(MultiplayerSharedOstyFollowTests), nameof(SkipLog)));
            }

            // Observer locally decoupled Osty and picked a completely different Osty skin.
            var config = JsonSerializer.Deserialize("""
                {"MultiplayerSkinMode":1,"MultiplayerSkinSyncEnabled":true,"LoadOtherPlayersCustomSkins":true,
                 "CompanionSelectionDecoupled":true,
                 "Selections":{"necrobinder":"BlueWitchNecrobinder","osty":"other_osty"}}
                """, configType)!;
            configProperty.SetValue(null, config);
            configLoadedField.SetValue(null, true);

            var catalog = CreateCatalog(assembly);
            catalogProperty.SetValue(null, catalog);

            var host = DispatchProxy.Create<INetHostGameService, AppearanceHostProxy>();
            AccessTools.Field(sync, "_netService").SetValue(null, host);
            AccessTools.Field(sync, "_inRun").SetValue(null, true);
            AccessTools.Field(sync, "_runModeSnapshot").SetValue(null, MultiplayerSkinMode.Shared);
            AccessTools.Field(sync, "_runIndependentOsty").SetValue(null, true);
            AccessTools.Field(sync, "_runSelectionSnapshot").SetValue(null,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "BlueWitchNecrobinder",
                    ["osty"] = "other_osty"
                });

            available.Clear();
            manual.Clear();

            // 1. Shared mode: matched RedHoodNecrobinder body with NO "osty" key in SelectionOverrides.
            available[202UL] = new SessionCharacterSelection(
                "NECROBINDER",
                "necrobinder",
                "RedHoodNecrobinder",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "RedHoodNecrobinder"
                },
                new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                OwnerAppearanceLoaded: true);

            using (var scope = MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(scope != null, "双方都有模式下应建立队友随从作用域。");
                Require(MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId,
                    "缺省 osty 时不得泄漏本机观察者的 other_osty 皮肤。");
                Require(!MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    "双方都有模式匹配队友本体且 osty 缺省时，不能把补出来的 __base__ 当成独立选择。");
                Require(!RedHoodCompanionCompat.UsesIndependentOsty(remoteOsty),
                    "小红帽本体已匹配且 osty 缺省时，应沿用主人配套魄罗，不能跳过作者随从工厂。");
                var factoryArgs = new object?[] { remoteOsty, false };
                Require((bool)allowVisualFactory.Invoke(null, factoryArgs)!,
                    "小红帽缺省跟随时，AllowVisualFactory 前缀必须返回 true 放行作者随从工厂。");
                Require(MultiplayerSkinSync.GetSelectionForCreature(remoteOsty, "osty") == OstySkinChoices.FollowOwnerOptionId,
                    "缺省跟随时，队友奥斯提界面选择应显示跟随角色皮肤。");
            }

            // 2. Shared mode: matched RedHoodNecrobinder when SelectionOverrides already carries derived "__base__".
            available[202UL] = new SessionCharacterSelection(
                "NECROBINDER",
                "necrobinder",
                "RedHoodNecrobinder",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "RedHoodNecrobinder",
                    ["osty"] = SkinCatalog.BaseOptionId
                },
                new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                OwnerAppearanceLoaded: true);

            using (var scope = MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(scope != null && !MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty) &&
                        !RedHoodCompanionCompat.UsesIndependentOsty(remoteOsty),
                    "观察端未解耦时由事务写入的默认 osty=__base__ 同样应沿用小红帽配套魄罗。");
            }

            // 3. Shared mode: matched TomAndJerry body (both when SelectionOverrides omits "osty"
            //    and when it already carries catalog-derived non-base "osty") resolves companion
            //    resources while still reporting follow-owner semantics.
            foreach (var (caseLabel, overrides) in new (string, Dictionary<string, string>)[]
                     {
                         ("缺省 osty 键", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                         {
                             ["necrobinder"] = TomJerryOstyCompat.ProviderId
                         }),
                         ("已有目录推导非原版 osty 键", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                         {
                             ["necrobinder"] = TomJerryOstyCompat.ProviderId,
                             ["osty"] = TomJerryOstyCompat.ProviderId
                         })
                     })
            {
                available[202UL] = new SessionCharacterSelection(
                    "NECROBINDER",
                    "necrobinder",
                    TomJerryOstyCompat.ProviderId,
                    overrides,
                    new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                    OwnerAppearanceLoaded: true);

                using var scope = MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty);
                var scopedOsty = MultiplayerSkinSync.GetScopedSelection("osty");
                var scopedOwner = MultiplayerSkinSync.GetScopedSelection("necrobinder");
                Require(scopedOsty == TomJerryOstyCompat.ProviderId,
                    $"剑客汤姆本体已匹配（{caseLabel}）时，战斗作用域应解析为主人配套奥斯提资源。");
                Require(!MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    $"剑客汤姆本体已匹配（{caseLabel}）时，不能把配套随从误判为队友独立选择的奥斯提。");
                Require(MultiplayerSkinSync.GetSelectionForCreature(remoteOsty, "osty") == OstySkinChoices.FollowOwnerOptionId,
                    $"剑客汤姆本体已匹配（{caseLabel}）时，局内随从下拉应显示跟随角色皮肤。");
                Require(TomJerryOstyCompat.ResolveSelection(
                            scopedOsty, scopedOwner, localOwner: false, decoupled: true,
                            localOsty: "other_osty", localOwnerSelection: "BlueWitchNecrobinder",
                            localImpostorSkinId: null, localProviderVariantId: null) == TomJerryOstyCompat.ProviderId,
                    $"剑客汤姆本体已匹配（{caseLabel}）时，应沿用剑客汤姆随从。");
            }

            // Restore RedHood for priority checks 4..7.
            available[202UL] = new SessionCharacterSelection(
                "NECROBINDER",
                "necrobinder",
                "RedHoodNecrobinder",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "RedHoodNecrobinder"
                },
                new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                OwnerAppearanceLoaded: true);

            // 4. Priority: observer's manual individual pick (__base__ / poro / follow_owner) overrides Shared.
            addOrUpdatePetChoice.Invoke(petChoices,
                [remoteOsty, Activator.CreateInstance(petChoiceType, ["osty", SkinCatalog.BaseOptionId])!]);
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty) &&
                        RedHoodCompanionCompat.UsesIndependentOsty(remoteOsty) &&
                        MultiplayerSkinSync.GetSelectionForCreature(remoteOsty, "osty") == SkinCatalog.BaseOptionId,
                    "观察端逐只手选原版（__base__）优先级最高，必须按原版显示并拦截小红帽魄罗。");
                var factoryArgs = new object?[] { remoteOsty, false };
                Require(!(bool)allowVisualFactory.Invoke(null, factoryArgs)! && (bool)factoryArgs[1]!,
                    "观察端逐只手选原版时，AllowVisualFactory 前缀必须返回 false 且置 __result=true 以跳过作者随从工厂。");
            }

            addOrUpdatePetChoice.Invoke(petChoices,
                [remoteOsty, Activator.CreateInstance(petChoiceType, ["osty", "poro:base"])!]);
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty) &&
                        MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId,
                    "观察端逐只手选魄罗变体必须被识别为独立随从。");
            }

            addOrUpdatePetChoice.Invoke(petChoices,
                [remoteOsty, Activator.CreateInstance(petChoiceType, ["osty", OstySkinChoices.FollowOwnerOptionId])!]);
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(!MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty) &&
                        !RedHoodCompanionCompat.UsesIndependentOsty(remoteOsty),
                    "观察端逐只切回“跟随角色皮肤”后必须恢复跟随主人。");
            }
            removePetChoice.Invoke(petChoices, [remoteOsty]);

            // 5. Shared mode: peer's body skin NOT installed locally (OwnerAppearanceLoaded == false) -> vanilla.
            available[202UL] = new SessionCharacterSelection(
                "NECROBINDER",
                "necrobinder",
                SkinCatalog.BaseOptionId,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = SkinCatalog.BaseOptionId
                },
                new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                OwnerAppearanceLoaded: false);

            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId &&
                        MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    "本体皮肤未安装或队友明确选原版时，必须回退游戏外观，不能跟随。");
            }

            // 6. Vanilla mode: even with matched RedHood in AvailableSelections, always falls back to vanilla.
            available[202UL] = new SessionCharacterSelection(
                "NECROBINDER",
                "necrobinder",
                "RedHoodNecrobinder",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "RedHoodNecrobinder"
                },
                new Dictionary<string, CharacterCombatTransform>(StringComparer.OrdinalIgnoreCase),
                OwnerAppearanceLoaded: true);
            AccessTools.Field(sync, "_runModeSnapshot").SetValue(null, MultiplayerSkinMode.Vanilla);

            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(MultiplayerSkinSync.GetScopedSelection("necrobinder") == SkinCatalog.BaseOptionId &&
                        MultiplayerSkinSync.GetScopedSelection("osty") == SkinCatalog.BaseOptionId &&
                        MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    "“原版”模式下队友本体与随从均必须回退游戏外观。");
            }

            // 7. Mine mode keeps existing run-start decoupled semantics intact.
            AccessTools.Field(sync, "_runModeSnapshot").SetValue(null, MultiplayerSkinMode.Mine);
            AccessTools.Field(sync, "_runSelectionSnapshot").SetValue(null,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["necrobinder"] = "RedHoodNecrobinder",
                    ["osty"] = SkinCatalog.BaseOptionId
                });
            AccessTools.Field(sync, "_runIndependentOsty").SetValue(null, true);
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    "“队友显示我用的皮肤”模式下已解耦原版仍应保持独立。");
            }
            AccessTools.Field(sync, "_runIndependentOsty").SetValue(null, false);
            using (MultiplayerSkinSync.BeginCreatureSelectionScope(remoteOsty))
            {
                Require(!MultiplayerSkinSync.HasIndependentRemoteOsty(remoteOsty),
                    "“队友显示我用的皮肤”模式下未解耦时仍应跟随主人。");
            }
        }
        finally
        {
            removePetChoice.Invoke(petChoices, [remoteOsty]);
            harmony.UnpatchAll(harmony.Id);
            configProperty.SetValue(null, previousConfig);
            catalogProperty.SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            foreach (var (name, value) in previousSyncFields)
            {
                AccessTools.Field(sync, name).SetValue(null, value);
            }
            available.Clear();
            foreach (var entry in oldAvailable) available.Add(entry.Key, entry.Value);
            manual.Clear();
            foreach (var entry in oldManual) manual.Add(entry.Key, entry.Value);
        }

        Console.WriteLine("Multiplayer shared Osty follow tests passed: matched owner follows, manual/vanilla/uninstalled priorities preserved.");
    }

    private static Creature CreateRemoteOsty(out Player owner)
    {
        var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));

        owner = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(owner, necro);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(owner, 202UL);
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

    private static SkinCatalog CreateCatalog(Assembly assembly)
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var necro = new SkinGroup("necrobinder", "necrobinder");
        necro.Options.Add(new SkinOption("RedHoodNecrobinder", "RedHood", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption(TomJerryOstyCompat.ProviderId, "TomJerry", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        necro.Options.Add(new SkinOption("BlueWitchNecrobinder", "BlueWitch", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        var osty = new SkinGroup("osty", "osty");
        osty.Options.Add(new SkinOption(TomJerryOstyCompat.ProviderId, "TomJerry", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        osty.Options.Add(new SkinOption("other_osty", "OtherOsty", new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));

        AccessTools.Field(typeof(SkinCatalog), "_groups").SetValue(catalog, new List<SkinGroup> { necro, osty });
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

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
