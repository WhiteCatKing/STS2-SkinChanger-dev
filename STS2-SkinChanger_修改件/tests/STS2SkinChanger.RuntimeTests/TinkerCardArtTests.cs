using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using static MegaCrit.Sts2.Core.Models.Events.TinkerTime;

internal static partial class CardPoolOwnershipTests
{
    internal static void CheckTinkerCardArt(string? game = null, string? sharedPack = null)
    {
        var temp = Directory.CreateTempSubdirectory("sc-tinker-");
        var oldWriter = PckArchive.WriteOutput;
        var catalogProperty = AccessTools.Property(typeof(SkinService), "Catalog");
        var configProperty = AccessTools.Property(typeof(SkinService), "Config");
        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var cases = new (CardType Type, RiderEffect[] Riders)[]
        {
            (CardType.Attack, [RiderEffect.Sapping, RiderEffect.Violence, RiderEffect.Choking]),
            (CardType.Skill, [RiderEffect.Energized, RiderEffect.Wisdom, RiderEffect.Chaos]),
            (CardType.Power, [RiderEffect.Expertise, RiderEffect.Curious, RiderEffect.Improvement])
        };
        try
        {
            PckArchive.WriteOutput = null;
            string Export(string name, IEnumerable<string> keys)
            {
                var path = Path.Combine(temp.FullName, name + ".pck");
                var entries = keys.Select((key, i) => new
                {
                    cardId = typeof(MadScience).FullName + key,
                    image = $"res://{name}/art_{i}.png", kind = "image"
                }).ToArray();
                var files = new Dictionary<string, byte[]>
                {
                    [$"res://{name}/card_replacements.json"] = JsonSerializer.SerializeToUtf8Bytes(new { entries })
                };
                if (name == "Sparse")
                    files["res://Sparse/frame_replacements.json"] = """
                        {"entries":[{"cardId":"MadScience|tinker=Skill","bannerVisible":true},
                                    {"cardId":"MadScience|tinker=Skill|branch=2","bannerVisible":false}]}
                        """u8.ToArray();
                foreach (var entry in entries)
                {
                    var payload = entry.image + ".ctex";
                    files[entry.image + ".import"] = System.Text.Encoding.UTF8.GetBytes($"[remap]\npath=\"{payload}\"\n");
                    files[payload] = TestTexture((byte)files.Count);
                }
                PckArchive.Write(path, files);
                return path;
            }

            if (game == null)
            {
                game = Path.Combine(temp.FullName, "game.pck");
                PckArchive.Write(game, new Dictionary<string, byte[]> { ["res://placeholder.txt"] = [1] });
            }
            sharedPack ??= Export("Shared", cases.Select(c => "|tinker=" + c.Type));
            var shared = Path.GetFileNameWithoutExtension(sharedPack);
            var branches = Export("Branches", cases.SelectMany(c =>
                Enumerable.Range(1, 3).Select(i => $"|tinker={c.Type}|branch={i}")));
            var sparse = Export("Sparse", ["|tinker=Skill", "|tinker=Skill|branch=2", "|tinker=Power|branch=4"]);
            var mixed = Export("Mixed", ["", "|tinker=Attack"]);
            using var catalog = SkinCatalog.Build(game,
            [
                new(shared, shared, sharedPack, false, Path.GetDirectoryName(sharedPack),
                    File.Exists(Path.ChangeExtension(sharedPack, ".dll"))),
                new("Branches", "Branches", branches, false),
                new("Sparse", "Sparse", sparse, false),
                new("Mixed", "Mixed", mixed, false)
            ]);
            var card = InitCard(new MadScience(), new EventCardPool(), "MAD_SCIENCE");
            var build = AccessTools.Method(typeof(SkinService), "BuildCardCatalogEntries");
            var entries = (CardCatalogEntry[])build.Invoke(null, [new[] { card }])!;
            catalog.FinalizeCardGroups(entries);
            var group = catalog.CardGroups.Single(g => g.Id == "misc");
            var category = group.Options.Single(o => o.Id == shared);
            Require(category.NormalPortraits.Count == 3 &&
                    group.Options.Single(o => o.Id == "Branches").NormalPortraits.Count == 9 &&
                    group.Options.Single(o => o.Id == "Sparse").NormalPortraits.Count == 2,
                "Only valid Tinker variants should survive under one option per package.");
            catalogProperty.SetValue(null, catalog);
            var config = new SkinConfig();
            config.Selections["cards:misc"] = shared;
            configProperty.SetValue(null, config);
            var item = "cards:item:" + card.Id.ToString().ToLowerInvariant();
            var resolve = AccessTools.Method(typeof(SkinService), "ResolveCardPortraitRequest");
            var cacheKeys = new HashSet<string>();
            void Check(string selection, string? path, bool unique = false)
            {
                var request = resolve.Invoke(null, [card]) ?? throw new Exception("No Tinker card request");
                string Read(string field) => (string)AccessTools.Property(request.GetType(), field).GetValue(request)!;
                Require(Read("Selection") == selection && Read("ResourcePath") == (path ?? card.PortraitPath),
                    $"Unexpected {card.TinkerTimeType}/{card.TinkerTimeRider}: {Read("Selection")} {Read("ResourcePath")}");
                if (!unique) return;
                Require(cacheKeys.Add(Read("CacheKey")), "Distinct portraits must not reuse the same texture key.");
                var overlay = catalog.BuildIsolatedCardResource("misc", selection, path!, true, "test");
                Require(overlay.ResourcePaths.ContainsKey(path!), "Private Tinker image did not resolve.");
            }
            void Set(CardType type, RiderEffect rider)
            {
                AccessTools.Field(typeof(MadScience), "_tinkerTimeType").SetValue(card, type);
                AccessTools.Field(typeof(MadScience), "_tinkerTimeRider").SetValue(card, rider);
            }
            var index = 0;
            foreach (var (type, riders) in cases)
            {
                config.Selections.Remove(item);
                Set(type, RiderEffect.None);
                var expected = category.NormalPortraits["MadScience|tinker=" + type];
                Check(shared, expected, true);
                foreach (var rider in riders)
                {
                    Set(type, rider);
                    config.Selections.Remove(item);
                    Check(shared, expected);
                    config.IndividualCardSkinPriorities[item] = [new("Branches", true), new(shared, true)];
                    Check("Branches", $"res://Branches/art_{index}.png");
                    config.IndividualCardSkinPriorities[item].Reverse();
                    Check(shared, expected);
                    config.IndividualCardSkinPriorities.Remove(item);
                    config.Selections[item] = "Branches";
                    Check("Branches", $"res://Branches/art_{index++}.png", true);
                }
            }
            config.Selections[item] = "Sparse";
            Set(CardType.Skill, RiderEffect.Wisdom);
            Check("Sparse", "res://Sparse/art_1.png");
            Require(SkinService.GetCardPresentation(card)?.BannerVisible == false, "Branch frame lost.");
            Set(CardType.Skill, RiderEffect.Chaos);
            Check("Sparse", "res://Sparse/art_0.png");
            Require(SkinService.GetCardPresentation(card)?.BannerVisible == true, "Category frame lost.");
            Set(CardType.Power, RiderEffect.Improvement);
            Check(SkinCatalog.BaseOptionId, null);
            Require(SkinService.GetCardPresentation(card) == null, "Skill frame leaked to power.");
            config.Selections[item] = "Mixed";
            Check("Mixed", "res://Mixed/art_0.png");
            Set(CardType.Attack, RiderEffect.None);
            Check("Mixed", "res://Mixed/art_1.png");
            config.Selections[item] = "Branches";
            Check(SkinCatalog.BaseOptionId, null);
            config.Selections[item] = SkinCatalog.BaseOptionId;
            Set(CardType.Attack, RiderEffect.Sapping);
            Check(SkinCatalog.BaseOptionId, null);
            Console.WriteLine($"Tinker card art passed: {shared}, 3 categories, 9 branches, sparse and original.");
        }
        finally
        {
            catalogProperty.SetValue(null, previousCatalog);
            configProperty.SetValue(null, previousConfig);
            PckArchive.WriteOutput = oldWriter;
            temp.Delete(recursive: true);
        }
    }
}
