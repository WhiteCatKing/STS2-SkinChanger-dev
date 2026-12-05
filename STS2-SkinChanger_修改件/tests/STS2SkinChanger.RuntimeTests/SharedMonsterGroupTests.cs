using System.Collections;
using System.Reflection;
using HarmonyLib;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using System.Text.Json;

internal static class SharedMonsterGroupTests
{
    internal static void Run()
    {
        var sharedGroups = new Dictionary<string, SkinGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in new[] { "twig_slime_s", "twig_slime_m", "decimillipede", "decimillipede_segment_front" })
        {
            var group = new SkinGroup(id, id);
            group.Options.Add(new SkinOption(id, id, new Dictionary<string, ResourceAsset>()));
            sharedGroups.Add(id, group);
        }
        SkinCatalog.AddSharedMonsterOptions(sharedGroups);
        Require(sharedGroups["twig_slime_m"].Options.Count == 1 &&
                sharedGroups["twig_slime_s"].Options.Count == 1 &&
                sharedGroups["decimillipede_segment_front"].Options.Any(option => option.Id == "decimillipede"),
            "共享皮肤必须按明确的模型映射复制，小型和中型怪物保留各自的选项。");

        var assembly = typeof(Entry).Assembly;
        var controls = assembly.GetType("STS2SkinChanger.Ui.ContextualSkinControls", true)!;
        var matches = AccessTools.Method(controls, "MatchesGroupIdentity");
        var findGroup = AccessTools.Method(controls, "FindGroup");

        bool Match(string groupId, string modelId, string? typeName = null) =>
            (bool)matches.Invoke(null, [groupId, modelId, typeName])!;
        Require(Match("cultists", "damp_cultist") && Match("cultists", "calcified_cultist") &&
                Match("cultists", "unmapped_id", "DecimillipedeElite") == false &&
                Match("cultists", "weird_entry", "DampCultist") &&
                Match("decimillipede", "decimillipede_elite") &&
                Match("decimillipede", "decimillipede_segment_middle") &&
                Match("kaiser_crab", "kaiser_crab_boss") &&
                Match("bowlbug", "bowlbug_silk") &&
                Match("cultists", "ironclad") == false &&
                Match("damp_cultist", "damp_cultist"),
            "共享骨骼目录（cultists/decimillipede/kaiser_crab/bowlbug）必须映射到变体模型 ID，且不吞并无关模型。");

        // A provider naming its directory after the monster itself still wins over the shared
        // fallback: with both groups present the exact identity must resolve first.
        var catalogType = assembly.GetType("STS2SkinChanger.Catalog.SkinCatalog", true)!;
        var groupType = assembly.GetType("STS2SkinChanger.Catalog.SkinGroup", true)!;
        var service = assembly.GetType("STS2SkinChanger.Core.SkinService", true)!;
        var catalogProperty = AccessTools.Property(service, "Catalog");
        var previousCatalog = catalogProperty.GetValue(null);
        var catalog = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(catalogType);
        var groupsField = AccessTools.Field(catalogType, "_groups");
        var groups = (IList)Activator.CreateInstance(groupsField.FieldType)!;
        groupsField.SetValue(catalog, groups);
        foreach (var id in new[] { "damp_cultist", "cultists" })
        {
            groups.Add(Activator.CreateInstance(groupType, id, id)!);
        }

        try
        {
            catalogProperty.SetValue(null, catalog);
            var viaProperty = findGroup.Invoke(null, ["damp_cultist", null]);
            var viaAlias = findGroup.Invoke(null, ["calcified_cultist", null]);
            Require(viaProperty != null &&
                    AccessTools.Property(groupType, "Id").GetValue(viaProperty!)!.Equals("damp_cultist") &&
                    viaAlias != null &&
                    AccessTools.Property(groupType, "Id").GetValue(viaAlias!)!.Equals("cultists"),
                "按怪物自身命名的组要精确优先，变体模型才回退到共享骨骼目录组。");
        }
        finally
        {
            catalogProperty.SetValue(null, previousCatalog);
        }

        Console.WriteLine("Shared monster groups passed: cultists/decimillipede/kaiser_crab/bowlbug aliasing with exact identity first.");
    }

    internal static void CheckSizeVariants(string gamePack, string packRoot)
    {
        AuditLogSilencer.Install();
        var sizes = new[] { "twig_slime_m", "twig_slime_s" };
        var expected = sizes.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var mods = Directory.EnumerateFiles(packRoot, "*.pck", SearchOption.AllDirectories)
            .Select(path =>
            {
                using var manifest = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(path, ".json")));
                var id = manifest.RootElement.GetProperty("id").GetString()!;
                var group = id.EndsWith("(m)", StringComparison.OrdinalIgnoreCase) ? sizes[0] : sizes[1];
                expected[group].Add(id);
                return new SkinModDescriptor(id, id, path, false, Path.GetDirectoryName(path));
            }).ToArray();
        Require(expected.Values.All(options => options.Count == 2), "Fixture needs two packages per size.");
        using var catalog = SkinCatalog.Build(gamePack, mods);
        foreach (var id in sizes)
        {
            var options = catalog.Groups.Single(group => group.Id == id).Options;
            Require(expected[id].SetEquals(options.Select(option => option.Id)), $"Wrong packages listed for {id}.");
        }
        Console.WriteLine("Real Twig Slime packs passed: two independent options per size.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
