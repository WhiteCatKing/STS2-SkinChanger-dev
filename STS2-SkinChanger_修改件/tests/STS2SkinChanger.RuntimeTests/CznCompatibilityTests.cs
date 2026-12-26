using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using STS2SkinChanger.Pck;
using WhiteCat.Czn;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

internal static class CznCompatibilityTests
{
    internal static void Run(string gamePack, string workshop)
    {
        Require(typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.CznPresentationBridge") == null &&
                typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.CznRelicCollectionCompat") == null &&
                typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.HildeAncientDialogueCompat") == null,
                "Dedicated handlers must stay outside the main DLL.");
        CheckDiscoveryGuards();
        var options = new JsonSerializerOptions { IncludeFields = true };
        var mods = new List<Mod>();
        foreach (var file in Directory.EnumerateDirectories(workshop)
            .SelectMany(dir => Directory.EnumerateFiles(dir,"*.json").Where(f => File.Exists(Path.ChangeExtension(f, ".pck")))))
        {
            var mod = new Mod { path = Path.GetDirectoryName(file)!, state = ModLoadState.None,
                manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(file), options)! };
            Bridge.Discover(mod, Console.WriteLine);
            Bridge.Discover(mod, Console.WriteLine);
            mods.Add(mod);
        }
        ExternalSkins.Discover(typeof(SkinService).Assembly, mods, message => throw new Exception(message));
        Console.WriteLine("Independent candidates: " + string.Join(", ", ExternalSkins.Providers));
        Require(!Bridge.Characters.Keys.Any(id => id.EndsWith("Character") || id is "CznEnemySkin" or "CznStyleUI"),
            "Non-character skins leaked into the CZN body registry.");
        Require(Bridge.Register() && !Bridge.Register(), "Register once across external / embedded copies.");
        var specs = new[] { ("3858250471", "necrobinder"), ("3855415628", "ironclad"), ("3771061301", "necrobinder"), ("3761681399", "defect"), ("3840027648", "fool"), ("3826012249", "regent"),
            ("3826012071", "silent"), ("3826011833", "ironclad"), ("3789216478", "watcher") };
        var descriptors = new List<SkinModDescriptor>();
        foreach (var (id, target) in specs)
        {
            var root = Path.Combine(workshop, id);
            var manifest = Directory.GetFiles(root, "*.json").Single();
            using var json = JsonDocument.Parse(File.ReadAllText(manifest));
            var name = json.RootElement.GetProperty("id").GetString()!;
            Require(Bridge.Characters.TryGetValue(name, out var entry) && entry.Group == target,
                "Automatic discovery missed " + name);
            using var pck = PckArchive.Open(Path.Combine(root,name+".pck"));
            Require(pck.Contains(entry.Body) || pck.Contains(entry.Body+".remap"), "Missing body resource " + entry.Body);
            if (name == "CznIroncladChizuruSkin")
            {
                foreach (var (side, suffix) in new[] { ("Back", "b"), ("Front", "f") })
                {
                    var stem = $"res://{name}/spine_effects/rest_site_camping_{suffix}/rest_site_camping_{suffix}";
                    var layer = stem + ".atlas";
                    var path = RoomPresentation.CampingData(layer, stem + ".skel");
                    Require(path != null && pck.Contains(path) && pck.Contains(stem + ".skel.import") &&
                        pck.Contains(stem + ".atlas.import") && RoomPresentation.CampingData(layer, "other.skel") == null &&
                        RoomPresentation.CampingData("unrelated", stem + ".skel") == null, "Chizuru layer: " + side);
                }
            }
            var effect = $"res://{name}/spine_effects/new_pack/camp";
            Require(RoomPresentation.CampingData(effect + ".atlas", effect + ".skel") == effect + "_skel_data.tres" &&
                RoomPresentation.CampingData(effect + ".atlas", effect + "../camp.skel") == null &&
                RoomPresentation.CampingData("res://unknown/spine_effects/camp.atlas", "res://unknown/spine_effects/camp.skel") == null,
                "Camp effects should be scoped to declared providers");
            if (name == SelectionModels.Rei)
            {
                var actor = SelectionModels.Resolve(target, name, null)!;
                Require(pck.Contains(actor.Data) && pck.Contains(SelectionModels.Coco), "Rei preview resources");
                var companion = System.Text.Encoding.UTF8.GetString(pck.ReadFile("res://" + name + "/coco/companion.gd"));
                Require(companion.Contains("set_skin_by_name(\"normal\")") && companion.Contains("set_animation(\"idle_loop\""),
                    "Coco author skin / animation contract changed");
                using var game = PckArchive.Open(gamePack);
                var scene = System.Text.Encoding.UTF8.GetString(game.ReadFile("res://scenes/rest_site/characters/necrobinder_rest_site.tscn"));
                var camp = RoomPresentation.NecroCamp;
                Require(scene.Contains("name=\"Necro\" type=\"SpineSprite\"") && scene.Contains(camp) &&
                    scene.Contains("name=\"Osty\" type=\"SpineSprite\"") && scene.Contains("name=\"NecroFire\"") &&
                    RoomPresentation.IsReiCampBody(name, camp) &&
                    RoomPresentation.IsReiCampBody(name, "res://sts2_skin_runtime/s/01/" + camp[6..]) &&
                    RoomPresentation.IsReiCampBody(name, actor.Data) &&
                    !RoomPresentation.IsReiCampBody(name, camp.Replace("necrobinder_skel", "osty_skel")) &&
                    !RoomPresentation.IsReiCampBody(SelectionModels.Narja, camp) &&
                    !RoomPresentation.IsReiCampBody("__base__", camp), "Rei camp body or companion isolation");
            }
            if (name == SelectionModels.Narja)
            {
                const string merchant = "res://animations/merchant/necrobinder/necrobinder_merchant_skel_data.tres";
                const string combat = "res://animations/characters/necrobinder/necrobinder_skel_data.tres";
                const string alias = "res://sts2_skin_runtime/session/012/";
                Require(pck.Contains(merchant) && pck.Contains(combat) &&
                    RoomPresentation.HasRoomBody(name, alias + merchant[6..], false, true) &&
                    RoomPresentation.HasRoomBody(name, alias + combat[6..], false, false) &&
                    RoomPresentation.HasRoomBody(name, entry.Body, false, false) &&
                    !RoomPresentation.HasRoomBody(name, merchant, false, false) &&
                    !RoomPresentation.HasRoomBody(name, combat, false, true) &&
                    !RoomPresentation.HasRoomBody(name, alias + "../" + combat[6..], false, false) &&
                    !RoomPresentation.HasRoomBody(SelectionModels.Rei, merchant, true, true) &&
                    !RoomPresentation.HasRoomBody(SelectionModels.Rei, entry.Body, true, true) &&
                    RoomPresentation.HasRoomBody(SelectionModels.Rei, Bridge.Characters[SelectionModels.Rei].Body, true, true) &&
                    !RoomPresentation.HasRoomBody("__base__", combat, false, false),
                    "Shop/defeat body matching confused a private body with a default or unrelated one.");
                var actor = SelectionModels.Resolve(target, name, null)!;
                Require(pck.Contains(actor.Data) && pck.Contains(actor.Material!) && pck.Contains(SelectionModels.Elysion),
                    "Missing Narja menu assets");
            }
            var replacements = ManagedCharacterAssetReplacementScanner.Scan(root, name);
            Require(replacements.Any(r => r.TargetGroupId == target && r.CanonicalPathsByProviderPath.Values.Any(p =>
                    p == $"res://animations/characters/{target}/{target}_skel_data.tres")),
                $"Missing declared combat body: {name}/{target}");
            descriptors.Add(new(name, name, Path.Combine(root, name + ".pck"), false, root, true));
            Console.WriteLine($"CZN declaration: {name} -> {target}; paths={replacements.Sum(r => r.CanonicalPathsByProviderPath.Count)}");
        }
        var watcherRoot = Path.Combine(workshop, "3747526116");
        descriptors.Add(new("Watcher", "Watcher", Path.Combine(watcherRoot, "Watcher.pck"), true, watcherRoot, true));
        var tiphera = Path.Combine(workshop, "3799519206");
        Require(ProviderGameplayContentPolicy.DefinesNewContent(tiphera, "CznTipheraCharacter"), "Tiphera must retain gameplay ownership.");
        descriptors.Add(new("CznTipheraCharacter", "Tiphera", Path.Combine(tiphera, "CznTipheraCharacter.pck"), true, tiphera, true));
        foreach (var (id, name) in new[] { ("3843262230","CznOlgaCharacter"), ("3815657213","CznNineCharacter"),
                     ("3774940754","CznMainMenu"), ("3826011578","CznCore") })
        {
            var root = Path.Combine(workshop,id);
            var item = new SkinModDescriptor(name, name, Path.Combine(root,name+".pck"), name.EndsWith("Character"), root, true);
            Require(!SkinCatalog.ProbeSkinProviders([item], gamePack).Any(), "Native package isolated: "+name);
        }
        CheckStyleUi(gamePack, workshop);
        CheckOptionalMenuPacks(gamePack, workshop);
        var arabella = Path.Combine(workshop, "3797937241");
        if (File.Exists(Path.Combine(arabella, "arabella.pck")))
            descriptors.Add(new("arabella", "Arabella", Path.Combine(arabella, "arabella.pck"), false, arabella, true));
        var external = new[] { ("3842913337","TipheraSkin","necrobinder"),
            ("3747788291","Chaos_XC_necrobinder01","necrobinder"), ("3748172835","Chaos_XC_silent01","silent"),
            ("3748172927","Chaos_XC_ironclad01","ironclad"), ("3748174613","Chaos_XC_defect01","defect") };
        foreach (var (folder, id, _) in external)
        {
            var root = Path.Combine(workshop, folder);
            var path = Path.Combine(root, id + ".pck");
            if (!File.Exists(path)) continue;
            Require(ExternalSkins.Providers.Contains(id) && !Bridge.Characters.ContainsKey(id), "Independent ownership: " + id);
            descriptors.Add(new(id, id, path, false, root, true));
            if (id == "TipheraSkin")
            {
                const string body = "res://tiphera_skin/t/CznTipheraCharacter/animations/body/tiphera_body_skel_data.tres";
                Require(RoomPresentation.ShopAnimation("relaxed_loop", body, a => a is "idle" or "stop") == "stop" &&
                    RoomPresentation.ShopAnimation("relaxed_loop", body, a => a == "idle") == "relaxed_loop",
                    "Merchant must honor the linked scene's idle");
            }
        }
        var probes = SkinCatalog.ProbeSkinProviders(descriptors, gamePack);
        foreach (var descriptor in descriptors.Where(d => !d.AffectsGameplay))
            Require(probes.Any(p => p.Id == descriptor.Id && p.VisualGroupCount > 0), "Provider not recognized: " + descriptor.Id);
        Require(probes.All(p => p.Id != "CznTipheraCharacter"), "Gameplay character must not be isolated as a skin.");
        CheckCorePatchContract(Path.Combine(workshop, "3826011578", "CznCore.dll"));
        using (var built = SkinCatalog.Build(gamePack, descriptors))
        {
            CheckReiSwitch(built);
            CheckOutfitRooms(built, workshop);
            foreach (var (_, id, group) in external.Where(e => descriptors.Any(d => d.Id == e.Item2)))
                Require(built.Groups.Single(g => g.Id == group).Options.Count(o => o.EffectiveProviderId == id) == 1,
                    "Independent dropdown isolation: " + id);
            foreach (var (id, target) in specs)
            {
                var name = descriptors.Single(d => d.RootPath == Path.Combine(workshop, id)).Id;
                Require(built.Groups.Any(g => g.Id == target && g.Options.Any(o => o.EffectiveProviderId == name)),
                    "Declared skin did not reach its character dropdown: " + name);
            }
        }
        CheckSelectionGate();

        Require(!SkinPreloader.IsImmutableResourcePath("res://animations/characters/defect/defect_skel_data.tres"), "Mutable canonical path must not be loaded on a background worker.");
        Require(SkinPreloader.IsImmutableResourcePath("res://sts2_skin_runtime/session/001/body.tres"), "Private immutable paths remain eligible.");
        Require(!SkinPreloader.IsImmutableResourcePath("res://sts2_skin_runtime/../body.tres"), "Private path escape rejected.");
        Console.WriteLine("CZN compatibility passed: nine real skin declarations/probes, gameplay exclusion, shared-event ownership and immutable preloading.");
    }

    private const string OutfitProvider = "CznDefectSerenielSkin";
    private const string SummerBody = "res://CznDefectSerenielSkin/variants/swimsuit/body/body_skel_data.tres";

    private static void CheckOutfitRooms(SkinCatalog catalog, string workshop)
    {
        using var pack = PckArchive.Open(Path.Combine(workshop, "3761681399", OutfitProvider + ".pck"));
        Require(pack.Contains(SummerBody), "Missing Sereniel summer body");
        foreach (var (room, body) in new[] { ("merchant", "defect_merchant"), ("rest_site", "rest_site_defect") })
        {
            var canonical = $"res://animations/{room}/defect/{body}_skel_data.tres";
            var graph = catalog.BuildRuntimeResourceOverlay("defect", OutfitProvider,
                [$"res://scenes/{room}/characters/defect_{room}.tscn"], "outfit/" + room, true);
            var alias = graph.Files.Keys.Single(p => p.EndsWith("/" + body + "_skel_data.tres", StringComparison.Ordinal));
            Require(RoomPresentation.MatchesRoomBody(alias, [canonical]) &&
                !RoomPresentation.MatchesRoomBody(alias, [canonical.Replace("defect","silent")]),
                "Outfit room alias not recognized: " + alias);
            Console.WriteLine("Outfit room alias: " + alias);
        }
    }

    private static void CheckOutfitSelection(Assembly assembly, Type catalog)
    {
        var panel = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Ui.CharacterModelPreviewPanel", true)!;
        Require(AccessTools.Field(panel, "_character") != null && AccessTools.Field(panel, "_boundAppearance") != null &&
            AccessTools.Method(panel, "QueueRefresh", Type.EmptyTypes) != null, "SC preview refresh contract changed");
        var choose = AccessTools.Method(assembly.GetType("CznCore.Presentation.AppearanceSelection", true)!, "Choose");
        Require(Harmony.GetPatchInfo(choose)?.Postfixes.Any(p => p.PatchMethod.Name == "AfterChoose") == true,
            "Outfit selection callback missing");
        // Exercise Core's actual profile.For(null) and ChoiceCache without starting Godot or the skin DLL.
        var profile = assembly.GetType("CznCore.Presentation.CharacterSkinProfile", true)!;
        var choice = assembly.GetType("CznCore.Presentation.CharacterAppearanceChoice", true)!;
        var entry = catalog.GetNestedType("Entry", BindingFlags.NonPublic)!;
        var entries = (System.Collections.IDictionary)AccessTools.Field(catalog, "Entries").GetValue(null)!;
        var cache = (System.Collections.IDictionary)AccessTools.Field(catalog, "ChoiceCache").GetValue(null)!;
        var slot = typeof(Defect);
        const string key = "test_sereniel";
        object Model(string path)
        {
            var model = RuntimeHelpers.GetUninitializedObject(profile);
            AccessTools.Property(profile, "ProfileId").SetValue(model, key);
            AccessTools.Property(profile, "BodySkeletonDataPath").SetValue(model, path);
            return model;
        }
        var original = Model(Bridge.Characters[OutfitProvider].Body);
        var appearance = AccessTools.Property(profile, "Appearance");
        var definition = RuntimeHelpers.GetUninitializedObject(appearance.PropertyType);
        var provider = AccessTools.Property(appearance.PropertyType, "ProviderId");
        provider.SetValue(definition, OutfitProvider);
        appearance.SetValue(original, definition);
        const string merchant = "res://animations/merchant/defect/defect_merchant_skel_data.tres";
        const string camp = "res://animations/rest_site/defect/rest_site_defect_skel_data.tres";
        AccessTools.Property(profile, "NonCombatBodySkeletonPaths").SetValue(original, new[] { merchant, camp });
        const string prefix = "res://sts2_skin_runtime/session/003/";
        Require(AccessTools.Property(profile, "UseProfileBodyInRooms").GetValue(original) is false &&
            RoomPresentation.CanAliasRoomBody(original, prefix + merchant[6..]) &&
            RoomPresentation.CanAliasRoomBody(original, prefix + camp[6..]) &&
            !RoomPresentation.CanAliasRoomBody(original, prefix + camp[6..].Replace("defect", "silent")),
            "Room-specific default bodies must still allow a wardrobe change");
        provider.SetValue(definition, "not-registered");
        Require(!RoomPresentation.CanAliasRoomBody(original, prefix + camp[6..]), "Unknown room owner accepted");
        provider.SetValue(definition, OutfitProvider);
        var variants = (System.Collections.IDictionary)Activator.CreateInstance(
            typeof(Dictionary<,>).MakeGenericType(typeof(string), profile))!;
        variants.Add("default", original);
        variants.Add("swimsuit", Model(SummerBody));
        variants.Add("foreign", Model(SummerBody.Replace(OutfitProvider, "another")));
        var previous = cache[slot];
        var cached = cache.Contains(slot);
        try
        {
            entries.Add(key, Activator.CreateInstance(entry, [original, slot, (Func<string>)(() => key),
                variants, new Dictionary<string,Func<string>>()]));
            foreach (var variant in new[] { "swimsuit", "default", "foreign", "swimsuit", "default" })
            {
                cache[slot] = Activator.CreateInstance(choice, [key, variant]);
                Require(CznPresentationBridge.OutfitBody(original, OutfitProvider) ==
                    (variant == "swimsuit" ? SummerBody : null), "Preview outfit mismatch: " + variant);
            }
        }
        finally
        {
            entries.Remove(key);
            if (cached) cache[slot] = previous;
            else cache.Remove(slot);
        }
        Console.WriteLine("Core outfit resolution and preview refresh contract passed.");
    }

    private sealed record TestAppearance(string ProfileId)
    {
        public Type ResolveTargetCharacterType() => typeof(MegaCrit.Sts2.Core.Models.Characters.Necrobinder);
    }

    private static void CheckReiSwitch(SkinCatalog catalog)
    {
        const string rei = "CznNecrobinderReiSkin", narja = "CznNecrobinderNarjaSkin";
        var oldCatalog = SkinService.Catalog;
        var oldConfig = SkinService.Config;
        var catalogSetter = AccessTools.PropertySetter(typeof(SkinService), "Catalog");
        var configSetter = AccessTools.PropertySetter(typeof(SkinService), "Config");
        try
        {
            catalogSetter.Invoke(null, [catalog]);
            configSetter.Invoke(null, [new SkinConfig()]);
            var options = SkinService.GetCharacterSkinOptions("ironclad");
            foreach (var id in new[] { "CznIroncladChizuruSkin", "CznIroncladRinSkin" })
                Require(options.Count(o => o.EffectiveProviderId == id) == 1, "Missing or duplicate Ironclad entry: " + id);
            var status = SkinDiscovery.MenuStatus(typeof(SkinService).Assembly, "ironclad");
            Require(status?.Contains("CznIroncladChizuruSkin=visible") == true &&
                status.Contains("CznIroncladRinSkin=visible"), "Ironclad menu diagnostics lost the active options.");
            Console.WriteLine("Ironclad dropdown: " + string.Join(", ", options.Select(o => o.EffectiveProviderId)));
            var necro = (Necrobinder)RuntimeHelpers.GetUninitializedObject(typeof(Necrobinder));
            AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(necro, new ModelId("CHARACTER", "NECROBINDER"));
            var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(player, necro);
            foreach (var (skin, manual, expected) in new[] { (rei,false,SelectionModels.Coco), (rei,true,null),
                         (narja,false,null), ("__base__",false,null), (rei,false,SelectionModels.Coco) })
            {
                SkinService.Config.Selections["necrobinder"] = skin;
                SkinService.Config.CompanionSelectionDecoupled = manual;
                var choice = MultiplayerSkinSync.ResolveCompanionSelection(player, "osty");
                Require(CampCompanion.PathFor(choice.FollowsOwnerBody, choice.OwnerEffectiveProviderId) == expected,
                    $"Camp companion for {skin} manual={manual}: {choice.Mode} / {choice.OwnerEffectiveProviderId}");
            }
            Console.WriteLine("Camp companion follow, manual default, other owners and reselect passed.");
            // Fake bootstrap types only. Do not execute third-party mod initializers.
            foreach (var (id, profile) in new[] { (rei,"rei"), (narja,"narja") })
            {
                var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                    new AssemblyName(id), System.Reflection.Emit.AssemblyBuilderAccess.Run);
                var entry = assembly.DefineDynamicModule(id).DefineType(id+".Entry").CreateType()!;
                AccessTools.Method(typeof(AppearanceRouting),"Capture").Invoke(null,[entry,new TestAppearance(profile)]);
            }
            object? previous = null;
            foreach (var (id,expected) in new[] { (rei,"rei"), (narja,"narja"), (rei,"rei"),
                         ("__base__",null), (narja,"narja"), ("__base__",null) })
            {
                SkinService.Config.Selections["necrobinder"] = id;
                object?[] args = [typeof(MegaCrit.Sts2.Core.Models.Characters.Necrobinder),previous];
                AccessTools.Method(typeof(AppearanceRouting),"Align").Invoke(null,args);
                previous = args[1];
                var actual = previous == null ? null : AccessTools.Property(previous.GetType(),"ProfileId").GetValue(previous);
                Require(Equals(expected,actual), $"CZN cross-selection failed for {id}: {actual}");
            }
            Console.WriteLine("Rei / Narja / original selection routing passed.");
        }
        finally
        {
            catalogSetter.Invoke(null,[oldCatalog]);
            configSetter.Invoke(null,[oldConfig]);
        }
    }

    private static void CheckDiscoveryGuards()
    {
        const string id = "CznNecrobinderFutureSkin";
        const string body = "res://CznNecrobinderFutureSkin/animations/body/model/model_skel_data.tres";
        Require(SkinDiscovery.Candidate(id,false,true) && !SkinDiscovery.Candidate(id,true,true) &&
            !SkinDiscovery.Candidate(id,false,false) && !SkinDiscovery.Candidate("CznOlgaCharacter",false,true),
            "Discovery scope changed.");
        Require(SkinDiscovery.Candidate("Studio.New-Hero_01", false, true) &&
            !SkinDiscovery.Candidate("../Studio", false, true) &&
            SkinDiscovery.Target("Studio.New-Hero_01", ["Silent"]) == "silent" &&
            SkinDiscovery.Target("Studio.New-Hero_01", ["Silent","Regent"]) == null &&
            SkinDiscovery.Target("Studio.New-Hero_01", []) == null, "Independent Core packages require one target");
        Require(ExternalSkins.Candidate("Unknown", "卡厄思梦境", null) &&
            ExternalSkins.Candidate("Unknown", "A", "Chaos Zero Nightmare") &&
            !ExternalSkins.Candidate("Unknown", "chaos", null) && !ExternalSkins.Candidate("../bad", "CZN", null),
            "External family probe");
        Require(SkinDiscovery.UniqueBody(id,[body,body,body.Replace("/body/","/ping/"),
            body.Replace(id,"OtherMod")]) == body, "Unrelated skeleton overrode character body.");
        Require(SkinDiscovery.UniqueBody(id,[body,body.Replace("model/","other/")]) == null &&
            SkinDiscovery.UniqueBody(id,[body.Replace("model/","../")]) == null,
            "Ambiguous or escaping body accepted.");
    }

    internal static void CheckStyleUi(string gamePack, string workshop)
    {
        Bridge.Register();
        var uiRoot = Path.Combine(workshop, "3771060891");
        var ui = new SkinModDescriptor("CznStyleUI::copy", "CZN Style UI", Path.Combine(uiRoot, "CznStyleUI.pck"),
            false, uiRoot, true, "CznStyleUI");
        Require(!SkinCatalog.ProbeSkinProviders([ui], gamePack).Any(),
            "The real UI overhaul must retain its native initializer and complete PCK, including duplicate installations.");
        using (var uiCatalog = SkinCatalog.Build(gamePack, [ui]))
            Require(uiCatalog.PckCardOptions.Count == 0 && uiCatalog.CardGroups.Count == 0 &&
                !uiCatalog.Groups.Any(g => g.Options.Any(o => o.EffectiveProviderId == ui.Id)),
                "UI overhaul must not appear in appearance dropdowns.");
        Console.WriteLine("CznStyleUI native loader ownership passed: real PCK, duplicate manifest identity, no card or appearance options.");
    }

    private static void CheckCorePatchContract(string dll)
    {
        // Game logging initializes Godot.OS; this test process has no native engine.
        var logging = new Harmony("sc.tests.czn.logging");
        foreach (var name in new[] { "Info", "Warn" })
            logging.Patch(AccessTools.Method(typeof(BridgeLog), name), prefix: new HarmonyMethod(typeof(CznCompatibilityTests), nameof(SkipLog)));
        try
        {
            var assembly = Assembly.LoadFrom(dll);
            CznPresentationBridge.EnsureInstalled();
            CheckShopEvents(logging, assembly);
            SelectionModels.Install(typeof(SkinService).Assembly);
            SelectionModels.InstallExternal(typeof(SkinService).Assembly);
            Bridge.Optional("camp-companion", h => CampCompanion.Install(h, typeof(SkinService).Assembly));
            Require(Harmony.GetPatchInfo(AccessTools.Method(typeof(RestSiteCompanionCoordinator), "BindCharacter"))
                ?.Owners.Contains(Bridge.Id + ".camp-companion") == true, "Missing camp companion hook");
            RoomPresentation.InstallCamp(assembly);
            var finder = assembly.GetType("CznCore.Presentation.CharacterRoomPresentation+BodyCamping");
            if (finder == null)
            {
                var oldRei = Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(dll)!, "..", "3858250471", SelectionModels.Rei + ".dll"));
                finder = oldRei.GetType("CznNecrobinderReiSkin.Entry+CampingContext", true)!;
                RoomPresentation.InstallReiContext(finder);
            }
            var restRuntime = assembly.GetType("CznCore.Presentation.RestSitePresentationRuntime", true)!;
            Require(Harmony.GetPatchInfo(AccessTools.Method(finder, "FindSpineSprites"))?.Owners.Contains(Bridge.Id + ".rei-camp") == true &&
                Harmony.GetPatchInfo(AccessTools.Method(restRuntime, "CreateCampingLayer"))?.Owners.Contains(Bridge.Id + ".camp-layers") == true &&
                Harmony.GetPatchInfo(AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantCharacter), "PlayAnimation"))?
                    .Owners.Contains(Bridge.Id + ".external-shop") == true, "Missing shop or camp hook.");
            CheckMenuContract(assembly);
            AppearanceRouting.Install(logging, typeof(SkinService).Assembly, assembly);
            var applyBody = AccessTools.Method(assembly.GetType("CznCore.Presentation.BodyAppearanceResources", true)!, "Apply");
            Require(Harmony.GetPatchInfo(applyBody)?.Postfixes.Any(p => p.PatchMethod.Name == "FinishRoomBody") == true,
                "Room body finishing hook missing.");
            const string original = "res://animations/merchant/ironclad/ironclad_merchant_skel_data.tres";
            const string alias = "res://sts2_skin_runtime/session/002/animations/merchant/ironclad/ironclad_merchant_skel_data.tres";
            Require(RoomPresentation.MatchesRoomBody(alias, [original]) &&
                !RoomPresentation.MatchesRoomBody(alias, [original.Replace("ironclad","silent")]) &&
                !RoomPresentation.MatchesRoomBody(original, [original]) &&
                !RoomPresentation.MatchesRoomBody(alias.Replace("session",".."), [original]),
                "Only a matching private room skeleton may be handed to the active profile.");
            var catalog = assembly.GetType("CznCore.Presentation.CharacterAppearanceCatalog", true)!;
            CheckOutfitSelection(assembly, catalog);
            foreach (var method in catalog.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                         .Where(m => m.Name is "IsSelected" or "IsActive"))
                Require(Harmony.GetPatchInfo(method)?.Prefixes.Any(p => p.owner.EndsWith(".czn-presentation", StringComparison.Ordinal)) == true,
                    "CznCore profile ownership hook did not install: " + method);
            var bootstrap = assembly.GetType("CznCore.Presentation.CharacterSkinModBootstrap", true)!;
            Require(Harmony.GetPatchInfo(AccessTools.Method(bootstrap, "Init"))?.Prefixes.Count > 0, "CznCore registration hook missing.");
            foreach (var type in new[] { typeof(MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantCharacter),
                         typeof(MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteCharacter) })
                Require(Harmony.GetPatchInfo(AccessTools.Method(type, "_Ready"))?.Prefixes.Any(p =>
                    p.PatchMethod.Name == "RestoreNonCombatIdentity") == true,
                    "Noncombat scene identity must be restored before author callbacks: " + type.Name);
            CheckSelectionGate();
            CheckMerchantOwnership(assembly);
            Console.WriteLine("Real CznCore Harmony contract installed without running provider initializers.");
        }
        finally { logging.UnpatchAll(logging.Id); }
    }

    private static bool SkipLog() => false;

    private static class MerchantSkinFixture
    {
        internal static void Postfix() { }
    }

    private static void CheckShopEvents(Harmony hooks, Assembly core)
    {
        var guard = AccessTools.Method(typeof(VisualPatchGuard), "IsMerchantFacingPatch");
        var publishers = new List<(MethodInfo Target, HarmonyLib.Patch Callback)>();
        foreach (var (type, name) in new[] {
            (typeof(MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantCharacter), "MerchantCharacterReadyPatch"),
            (typeof(MegaCrit.Sts2.Core.Nodes.Events.Custom.NFakeMerchant), "FakeMerchantRoomLoadedPatch") })
        {
            var publisher = core.GetType("CznCore.Presentation.SkinTransportPatches+" + name, true)!;
            var target = AccessTools.Method(type, type.Name == "NFakeMerchant" ? "AfterRoomIsLoaded" : "_Ready");
            hooks.Patch(target, postfix: new HarmonyMethod(publisher, "Postfix"));
            var patch = Harmony.GetPatchInfo(target)!.Postfixes.Single(p => p.PatchMethod.DeclaringType == publisher);
            Require((bool)guard.Invoke(null, [patch])!, "Expected the unpatched guard to target " + name);
            publishers.Add((target, patch));
        }
        RoomPresentation.PreserveShopEvents(hooks, typeof(SkinService).Assembly, core);
        Require(publishers.All(p => !(bool)guard.Invoke(null, [p.Callback])!), "Core merchant event publisher would be removed.");
        var ready = publishers[0].Target;
        hooks.Patch(ready, postfix: new HarmonyMethod(typeof(MerchantSkinFixture), "Postfix"));
        var unrelated = Harmony.GetPatchInfo(ready)!.Postfixes.Single(p => p.PatchMethod.DeclaringType == typeof(MerchantSkinFixture));
        Require((bool)guard.Invoke(null, [unrelated])!, "An unrelated merchant patch escaped the normal guard.");
        VisualPatchGuard.RemoveProviderVisualPatches([Path.GetDirectoryName(core.Location)!]);
        foreach (var (target, callback) in publishers)
            Require(Harmony.GetPatchInfo(target)?.Postfixes.Any(p => p.PatchMethod == callback.PatchMethod) == true,
                "Merchant transport lost after SC cleanup.");
        Console.WriteLine("Both Core shop event publishers survive Skin Changer cleanup.");
    }

    private static void CheckOptionalMenuPacks(string gamePack, string workshop)
    {
        foreach (var (id, name, group, character) in new[]
        {
            ("3797937241", "arabella", "ironclad", ""),
            ("3841712767", "VeronicaMod", "veronica", "VeronicaMod.VeronicaCharacter")
        })
        {
            var root = Path.Combine(workshop, id);
            var path = Path.Combine(root, name + ".pck");
            if (!File.Exists(path)) continue;
            var actor = SelectionModels.Resolve(group, name, character)!;
            using var pck = PckArchive.Open(path);
            Require(pck.Contains(actor.Data) || pck.Contains(actor.Data + ".remap"), "Missing menu skeleton " + name);
            if (actor.Material != null) Require(pck.Contains(actor.Material), "Missing menu material " + name);
            if (name == "arabella")
            {
                using var catalog = SkinCatalog.Build(gamePack, [new SkinModDescriptor(name, name, path, false, root, true)]);
                Require(catalog.Groups.Any(g => g.Id == group && g.Options.Any(o => o.EffectiveProviderId == name)),
                    "Arabella not present in Ironclad selection");
                const string shop = "res://scenes/merchant/characters/ironclad_merchant.tscn";
                var scene = System.Text.Encoding.UTF8.GetString(pck.ReadFile("res://arabella/scenes/characters/arabella_merchant.tscn"));
                var graph = catalog.BuildRuntimeResourceOverlay(group, name, [shop], "shop/01", true);
                var body = graph.Files.Keys.Single(p => p.EndsWith("/30115_skel_data.tres", StringComparison.Ordinal));
                const string loop = "relaxed_loop";
                Require(scene.Contains(actor.Data) && scene.Contains("preview_animation = \"idle\"") &&
                    RoomPresentation.ShopAnimation(loop, body, a => a is "idle" or "stop") == "idle" &&
                    RoomPresentation.ShopAnimation(loop, actor.Data, a => a == "idle") == "idle" &&
                    RoomPresentation.ShopAnimation(loop, body, _ => true) == loop &&
                    RoomPresentation.ShopAnimation(loop, body, _ => false) == loop &&
                    RoomPresentation.ShopAnimation("die", body, a => a == "idle") == "die" &&
                    RoomPresentation.ShopAnimation(loop, body.Replace("arabella/", "other/"), a => a == "idle") == loop,
                    "Arabella shop idle mapping or provider isolation");
                Console.WriteLine("Arabella shop body: " + body);
            }
            Console.WriteLine("Optional menu pack passed: " + name);
        }
    }

    private static void CheckMenuContract(Assembly core)
    {
        var runtime = core.GetType("CznCore.Presentation.CharacterSelectPresentationRuntime", true)!;
        var lobby = core.GetType("CznCore.Presentation.LobbySceneInteraction", true)!;
        var sc = typeof(SkinService).Assembly;
        var osty = sc.GetType("STS2SkinChanger.Ui.OstyModelPreviewControls", true)!;
        foreach (var (target, method, feature) in new[]
        {
            (runtime, "PlaySelectedVoice", "selection-voice"), (runtime, "ApplyScreenSelection", "selection-voice"),
            (lobby, "Bind", "selection-stop"), (lobby, "Bind", "narja-dialogue"), (osty, "TryLoadSceneForCurrentSelection", "elysion"),
            (osty, "LoadSkeletonForCurrentSelection", "elysion"),
            (sc.GetType("STS2SkinChanger.Core.FrameworkModelPreview", true)!, "TryRefresh", "preview")
        })
            Require(Harmony.GetPatchInfo(AccessTools.Method(target, method))?.Owners.Contains(Bridge.Id + "." + feature) == true,
                "Missing selection callback " + method);
        var preview = sc.GetType("STS2SkinChanger.Ui.OstyModelPreviewPanel", true)!;
        Require(Harmony.GetPatchInfo(AccessTools.Method(preview, "TryFrameModel"))?.Postfixes.Any(p =>
            p.owner == Bridge.Id + ".coco") == true, "Missing companion framing");
        var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader", true)!;
        Require(Harmony.GetPatchInfo(AccessTools.Method(loader, "PatchAllTolerant"))?.Transpilers.Any(p =>
            p.owner == Bridge.Id + ".external-attributes") == true, "Missing Arabella hook");
        Require(CampCompanion.PathFor(true, SelectionModels.Rei) == SelectionModels.Coco &&
            CampCompanion.PathFor(false, SelectionModels.Rei) == null &&
            CampCompanion.PathFor(true, SelectionModels.Narja) == null &&
            CampCompanion.PathFor(true, null) == null && CampCompanion.PathFor(true, "__base__") == null,
            "Camp companion independent / default / authored ownership");
        var ticket = new SelectionVoice.Ticket();
        var first = new object();
        Require(ticket.Change(first) && !ticket.Change(first) && ticket.Generation == 1, "Duplicate selection voice");
        Require(ticket.Change(new object()) && ticket.Generation == 2 && ticket.Change(null) &&
            ticket.Change(first) && ticket.Generation == 4, "Stale selection or lost re-entry");
        const string narja = SelectionModels.Narja;
        const string rei = SelectionModels.Rei;
        Require(SelectionModels.CompanionPath("osty", true, narja) == SelectionModels.Elysion
            && SelectionModels.CompanionPath("osty", true, rei) == SelectionModels.Coco
            && SelectionModels.CompanionPath("osty", false, narja) == null
            && SelectionModels.CompanionPath("osty", false, rei) == null
            && SelectionModels.CompanionPath("osty", true, null) == null
            && SelectionModels.CompanionPath("osty", true, "other") == null
            && SelectionModels.CompanionPath("other", true, narja) == null, "Companion follow isolation");
        Require(SelectionModels.Resolve("ironclad", "arabella", null)?.Idle == "idle" &&
            SelectionModels.Resolve("ironclad", "CznIroncladChizuruSkin", null) == null &&
            SelectionModels.Resolve("necrobinder", narja, null)?.Data.Contains("narja_body") == true &&
            SelectionModels.Resolve(null, null, "VeronicaMod.VeronicaCharacter")?.Idle == "idle_30_0" &&
            SelectionModels.Resolve("veronica", "__base__", "VeronicaMod.VeronicaCharacter")?.Idle == "idle_30_0" &&
            SelectionModels.Resolve(null, "another", "VeronicaMod.VeronicaCharacter") == null, "Actor isolation");
        foreach (var width in new[] { 1280, 1920, 2560 })
        {
            var view = new Godot.Rect2(0, 0, width, 1080);
            var size = new Godot.Vector2(width * .24f, 145);
            var panels = new[] { new Godot.Rect2(width * .46f, 250, width * .14f, 480),
                new Godot.Rect2(width * .60f, 250, width * .13f, 480) };
            foreach (var x in new[] { .60f, .80f, .99f })
            {
                var point = NarjaDialogue.Place(view, new Godot.Vector2(x * width, 355), size, panels);
                var rect = new Godot.Rect2(point, size);
                Require(view.Encloses(rect) && !panels.Any(p => rect.Intersects(p)), "Dialogue outside viewport or behind actor");
            }
        }
        Console.WriteLine("Menu callbacks, voice coalescing, isolated preview ownership and nine dialogue placements passed.");
    }

    private static void CheckMerchantOwnership(Assembly core)
    {
        var player = (MegaCrit.Sts2.Core.Entities.Players.Player)RuntimeHelpers.GetUninitializedObject(
            typeof(MegaCrit.Sts2.Core.Entities.Players.Player));
        var other = (MegaCrit.Sts2.Core.Entities.Players.Player)RuntimeHelpers.GetUninitializedObject(player.GetType());
        var visual = (MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantCharacter)RuntimeHelpers.GetUninitializedObject(
            typeof(MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantCharacter));
        GC.SuppressFinalize(visual);
        var merchant = core.GetType("CznCore.Presentation.MerchantPresentationRuntime", true)!;
        var resolve = AccessTools.Method(merchant, "ResolveMerchantCharacterPlayer");
        var instance = RuntimeHelpers.GetUninitializedObject(merchant);
        var apply = AccessTools.Method(merchant, "Apply", [visual.GetType()]);
        Require(Harmony.GetPatchInfo(apply)?.Prefixes.Any(p => p.PatchMethod.Name == "AllowMerchantPresentation") == true,
            "Shared presentation must check ownership before touching Spine.");
        using (CznPresentationBridge.BeginNonCombatOwnerScope(player, visual))
        {
            for (var i = 0; i < 200; i++)
            {
                using (CznPresentationBridge.BeginNonCombatOwnerScope(other, visual))
                    Require(ReferenceEquals(resolve.Invoke(instance, [visual]), other), "Nested owner lost.");
                Require(ReferenceEquals(resolve.Invoke(instance, [visual]), player), "Owner not restored after replacement.");
            }
            var predicate = AccessTools.Field(merchant, "_appliesTo");
            var gate = AccessTools.Method(typeof(CznPresentationBridge), "AllowMerchantPresentation");
            foreach (var expected in new[] { false, true, false })
            {
                predicate.SetValue(instance, new Func<MegaCrit.Sts2.Core.Entities.Players.Player?, bool>(p =>
                    ReferenceEquals(p, player) && expected));
                Require((bool)gate.Invoke(null, [instance, visual])! == expected, "Wrong skin reached merchant body.");
            }
            var profileType = core.GetType("CznCore.Presentation.CharacterSkinProfile", true)!;
            var profile = RuntimeHelpers.GetUninitializedObject(profileType);
            AccessTools.Field(profileType, "_targetCharacterTypeResolved").SetValue(profile, true);
            AccessTools.Field(profileType, "_resolvedTargetCharacterType").SetValue(profile, typeof(string));
            var eventType = core.GetType("CznCore.Presentation.MerchantCharacterReadyEvent", true)!;
            var evt = Activator.CreateInstance(eventType, [visual]);
            var accepts = core.GetType("CznCore.Presentation.SkinEventOwnership", true)!
                .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "Accepts" && m.IsGenericMethodDefinition).MakeGenericMethod(eventType);
            Require(!(bool)accepts.Invoke(null, [profile, evt])!, "Foreign owned callback could bind its skeleton before the shared gate.");
            var rest = (MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteCharacter)RuntimeHelpers.GetUninitializedObject(
                typeof(MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteCharacter));
            GC.SuppressFinalize(rest);
            foreach (var (name, arguments) in new (string, object?[])[] {
                ("RestSiteCharacterReadyEvent", [rest]),
                ("PlayerTurnStartedEvent", [null, null, player]) })
            {
                var type = core.GetType("CznCore.Presentation." + name, true)!;
                var value = Activator.CreateInstance(type, arguments);
                var boundary = accepts.GetGenericMethodDefinition().MakeGenericMethod(type);
                Require(!(bool)boundary.Invoke(null, [profile, value])!, "Foreign profile passed native owner gate: " + name);
            }
        }
        Require(AccessTools.Field(typeof(CznPresentationBridge), "_nonCombatOwner").GetValue(null) == null,
            "Owner scope leaked after refresh.");
        Console.WriteLine("Character ownership: real CznCore merchant/rest/combat event gates, shared predicate and 200 nested replacements passed.");
    }

    private sealed class Profile
    {
        public string ProfileId => "czn-test";
        public Type ResolveTargetCharacterType() => typeof(MegaCrit.Sts2.Core.Models.Characters.Ironclad);
    }

    private static void CheckSelectionGate()
    {
        var previous = SkinService.Catalog;
        var config = SkinService.Config;
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var group = new SkinGroup("ironclad", "Ironclad");
        group.Options.Add(new("czn-source", "CZN", new Dictionary<string, ResourceAsset>(), ProviderId: "czn-provider"));
        AccessTools.Field(typeof(SkinCatalog), "_groups").SetValue(catalog, new List<SkinGroup> { group });
        var setter = AccessTools.PropertySetter(typeof(SkinService), "Catalog");
        var profile = new Profile();
        try
        {
            setter.Invoke(null, [catalog]);
            AccessTools.PropertySetter(typeof(SkinService), "Config").Invoke(null, [new SkinConfig()]);
            CznPresentationBridge.RegisterAssembly("czn-provider", typeof(CznCompatibilityTests).Assembly);
            AccessTools.Method(typeof(CznPresentationBridge), "CaptureProfile").Invoke(null, [typeof(CznCompatibilityTests), profile]);
            foreach (var (selection, expected) in new[] { ("__base__", false), ("czn-source", true), ("other-skin", false) })
            {
                SkinService.Config.Selections["ironclad"] = selection;
                object[] arguments = [profile, new object[] { profile }, true];
                var runNative = (bool)AccessTools.Method(typeof(CznPresentationBridge), "ProfileSelected").Invoke(null, arguments)!;
                Require(!runNative && (bool)arguments[2] == expected, "Stale CZN event gate for selection " + selection);
                var core = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "CznCore");
                if (core != null)
                {
                    var profileType = core.GetType("CznCore.Presentation.CharacterSkinProfile", true)!;
                    var native = RuntimeHelpers.GetUninitializedObject(profileType);
                    AccessTools.Field(profileType, "<ProfileId>k__BackingField").SetValue(native, profile.ProfileId);
                    var nativeCatalog = core.GetType("CznCore.Presentation.CharacterAppearanceCatalog", true)!;
                    Require((bool)AccessTools.Method(nativeCatalog, "IsActive").Invoke(null, [native])! == expected,
                        "Real shared CznCore gate did not follow selection " + selection);
                    var artType = core.GetType("CznCore.Presentation.BundledSkinCardArt", true)!;
                    var art = RuntimeHelpers.GetUninitializedObject(artType);
                    AccessTools.Field(artType, "_profile").SetValue(art, native);
                    AccessTools.Field(artType, "_enabled").SetValue(art, true);
                    Require((bool)AccessTools.PropertyGetter(artType, "Enabled").Invoke(art, null)! == false,
                        "Shared card art must not force the character bundle over SC's independent card selection.");
                }
            }
        }
        finally
        {
            setter.Invoke(null, [previous]);
            AccessTools.PropertySetter(typeof(SkinService), "Config").Invoke(null, [config]);
            // Uninitialized catalog owns no PCK resources; suppress its finalizer.
            GC.SuppressFinalize(catalog);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
