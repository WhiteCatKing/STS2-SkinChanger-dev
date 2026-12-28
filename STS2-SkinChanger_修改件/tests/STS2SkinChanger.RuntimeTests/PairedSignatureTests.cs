using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using Manager = SignatureCardCompatTests.FakeSignatureLib.FakeSignatureManager;
using Helper = SignatureCardCompatTests.FakeSignatureLib.FakeNCardHelper;

public static partial class SignatureCardCompatTests
{
    private static bool AcceptPairedMount(ref bool __result)
    {
        __result = true;
        return false;
    }

    internal static void TestPairedCardSignature(string? game = null, string? pack = null)
    {
        using var scope = new ServiceFixtureScope();
        var boundary = new Harmony("SkinChanger.Tests.PairedCardSignature");
        var temp = Directory.CreateTempSubdirectory("paired-signature-");
        var writer = PckArchive.WriteOutput;
        var overlays = (System.Collections.IDictionary)AccessTools.Field(ServiceType, "IsolatedCardOverlayCache").GetValue(null)!;
        var oldKeys = overlays.Keys.Cast<string>().ToHashSet();
        var registered = AccessTools.Field(ServiceType, "_registeredPairedCatalog");
        var previous = registered.GetValue(null);
        SignatureCardPresentation.ResetForTests();
        FakeSignatureLib.Reset();
        try
        {
            boundary.Patch(typeof(NCard).TypeInitializer!,
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(SkipNativeInit)));
            boundary.Patch(AccessTools.Method(typeof(SkinChangerPaths), "LoadResourcePack"),
                prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(AcceptPairedMount)));
            PckArchive.WriteOutput = null;
            const string art = "res://signature/regent/solar_strike.png";
            const string regular = "res://images/packed/card_portraits/regent/solar_strike.png";
            var real = pack != null;
            if (real)
            {
                foreach (var method in typeof(ModLog).GetMethods().Where(m => m.Name is "Info" or "Error" or "Warn"))
                    boundary.Patch(method, prefix: new HarmonyMethod(typeof(SignatureCardCompatTests),
                        method.Name == "Warn" ? nameof(CaptureWarn) : nameof(SuppressLog)));
                boundary.Patch(AccessTools.Method(typeof(Engine), nameof(Engine.GetMainLoop)),
                    prefix: new HarmonyMethod(typeof(SignatureCardCompatTests), nameof(ReturnNullMainLoop)));
            }
            if (!real)
            {
                game = Path.Combine(temp.FullName, "game.pck");
                pack = Path.Combine(temp.FullName, "SecondArtist.pck");
                PckArchive.Write(game, new Dictionary<string, byte[]> { ["res://unused.txt"] = [1] });
                var files = new Dictionary<string, byte[]>();
                foreach (var path in new[] { regular, art })
                {
                    files[path + ".import"] = System.Text.Encoding.UTF8.GetBytes($"[remap]\npath=\"{path}.ctex\"\n");
                    files[path + ".ctex"] = CardPoolOwnershipTests.TestTexture(1);
                }
                PckArchive.Write(pack, files);
            }
            var id = Path.GetFileNameWithoutExtension(pack!);
            using var catalog = SkinCatalog.Build(game!, [new(id, id, pack, false, Path.GetDirectoryName(pack), real)]);
            var card = MakeCard(new SolarStrike(), new RegentCardPool(), "SOLAR_STRIKE");
            var all = new List<CardModel> { card };
            if (real)
            {
                var paths = catalog.PckCardOptions.Single().PairedSignature!.Paths;
                var pool = new RegentCardPool();
                var token = new TokenCardPool();
                foreach (var type in typeof(CardModel).Assembly.GetTypes().Where(t =>
                             t.IsSubclassOf(typeof(CardModel)) && !t.IsAbstract && t != typeof(SolarStrike)))
                {
                    var entry = ModelDb.GetId(type).Entry;
                    if (paths.TryGetValue(entry, out var path))
                        all.Add(MakeCard((CardModel)Activator.CreateInstance(type)!,
                            path.Contains("/token/") ? token : pool, entry));
                }
            }
            scope.SetCards(all.ToArray());
            var entries = (CardCatalogEntry[])AccessTools.Method(ServiceType, "BuildCardCatalogEntries")
                .Invoke(null, [all.ToArray()])!;
            if (!real)
            {
                var option = catalog.PckCardOptions.Single();
                Require(option.PairedSignature == null, "A matching filename alone must not enable signatures.");
                var fixture = new PairedCardSignature("second:full", .5f, .5f,
                    new Dictionary<string, string> { ["SOLAR_STRIKE"] = art });
                AccessTools.Field(CatalogType, "_pckCardOptions").SetValue(catalog,
                    new List<CardSkinOption> { option with { PairedSignature = fixture } });
            }
            catalog.FinalizeCardGroups(entries);
            var group = catalog.CardGroups.Single(g => g.Id == "regent");
            var pair = group.Options.Single(o => o.Id == id).PairedSignature ??
                throw new Exception("Missing declared signature table.");
            Require(pair.Paths["SOLAR_STRIKE"] == art && pair.X == .5f && pair.Y == .5f,
                "Missing full-art path or declared scale.");
            if (real)
            {
                var overlay = catalog.BuildIsolatedCardResources("regent", id, pair.Paths.Values, true, "paired-test");
                Require(pair.Paths.Count == 90 && pair.Paths.Values.All(overlay.ResourcePaths.ContainsKey) &&
                        overlay.Files.Keys.All(k => k.StartsWith("res://sts2_skin_runtime/paired-test/")),
                    "All 90 images must mount under private paths.");
            }
            scope.SetCatalog(catalog);
            scope.SetConfig("""{"CardPriorityDefaultsVersion":1,"CardAllOriginalIntentVersion":1}""");
            var key = "cards:item:" + card.Id.ToString().ToLowerInvariant();
            SkinService.Config.Selections[key] = id;
            Require(SkinService.GetEffectiveCardSelection(card) == id, "No-library ordinary selection lost.");
            var other = new FakeSignatureLib.FakeSignatureInfo { Id = "other:solar", Img = "res://other.png" };
            Manager.AddSignatureByCardId(card.Id, other);
            Manager.CurrentSignature[card.Id] = other;
            Manager.SignatureEnable[card.Id] = true;
            Require(SignatureCardPresentation.TryBindAssembly(typeof(Manager).Assembly,
                [typeof(Manager), typeof(Helper), typeof(FakeSignatureLib.FakeNCardHolderPatch),
                    typeof(FakeSignatureLib.FakeSignatureImgNode)]), "Unable to bind signature library.");
            Manager.LoadSignatureSetting();
            Manager.LoadSignatureSetting();
            if (real)
            {
                var missed = pair.Paths.Keys.Except(pair.Registered).ToArray();
                Console.WriteLine($"Registered {pair.Registered.Count} of {pair.Paths.Count}. Missing: {string.Join(", ", missed)}");
                Require(all.All(c => pair.Registered.Contains(c.Id.Entry)), "Registration missed existing game cards.");
            }
            var paired = Manager.GetSignatureInfos(card).SingleOrDefault(i => i.Id == pair.Id);
            Require(paired?.Img?.StartsWith("res://sts2_skin_runtime/") == true &&
                    paired.Scale == new Vector2(.5f, .5f) && pair.Registered.Contains(card.Id.Entry),
                $"Paired signature registration failed. Entered={registered.GetValue(null) == catalog}, path={paired?.Img}, " +
                string.Join(" / ", CapturedWarns.TakeLast(3)));
            SkinService.RefreshExternalCardSignatures(all);
            Require(SkinService.GetCardOptions(card).Count == 2, "Duplicate paired dropdown row.");
            SignatureCardPresentation.NodeReadyCheckForTests = FakeSignatureLib.ReadyCards.Contains;
            var node = MakeFakeNCard(card);
            SignatureCardPresentation.SynchronizeCardNode(node);
            Require(Helper.SignatureImg(node)?.RenderedId == pair.Id && !Helper.IsOriginVanillaVisible(node),
                $"Expected paired art, got {Helper.SignatureImg(node)?.RenderedId} with {SkinService.ResolveCardVisualDecision(card, node)}.");
            Manager.SignatureEnable[card.Id] = false;
            SignatureCardPresentation.SynchronizeCardNode(node);
            Require(Helper.IsOriginVanillaVisible(node) && SkinService.GetEffectiveCardSelection(card) == id,
                "Unchecked must keep the ordinary portrait.");
            Manager.SignatureEnable[card.Id] = true;
            SkinService.Config.Selections[key] = SignatureCardPresentation.EncodeOptionId(other.Id);
            SignatureCardPresentation.SynchronizeCardNode(node);
            Require(Helper.SignatureImg(node)?.RenderedId == other.Id, "Explicit external selection lost.");
            SkinService.Config.Selections[key] = SkinCatalog.BaseOptionId;
            SignatureCardPresentation.SynchronizeCardNode(node);
            Require(Helper.IsOriginVanillaVisible(node) && Manager.CurrentSignature[card.Id] == other &&
                    Manager.SignatureEnable[card.Id], "Vanilla reset changed library data.");
            Console.WriteLine($"Paired signature passed: {id}, {pair.Paths.Count} images, {pair.X}x, toggle and isolation.");
        }
        finally
        {
            SignatureCardPresentation.ResetForTests();
            FakeSignatureLib.Reset();
            registered.SetValue(null, previous);
            foreach (var key in overlays.Keys.Cast<string>().Except(oldKeys).ToArray()) overlays.Remove(key);
            PckArchive.WriteOutput = writer;
            boundary.UnpatchAll(boundary.Id);
            temp.Delete(true);
        }
    }
}
