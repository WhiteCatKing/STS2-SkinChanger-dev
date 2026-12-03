using System.Text.Json;
using STS2SkinChanger.Catalog;

internal static class CultistSkinIsolationTests
{
    internal static void Run(string gamePack, string skinRoot)
    {
        AuditLogSilencer.Install();
        var mods = Directory.EnumerateFiles(skinRoot, "*.pck", SearchOption.AllDirectories)
            .Select(path =>
            {
                using var manifest = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(path, ".json")));
                var id = manifest.RootElement.GetProperty("id").GetString()!;
                return new SkinModDescriptor(id, id, path, false, Path.GetDirectoryName(path),
                    HasDll: manifest.RootElement.GetProperty("has_dll").GetBoolean());
            }).ToArray();
        using var catalog = SkinCatalog.Build(gamePack, mods);
        var hurt = mods.Single(mod => mod.HasDll).Id;
        var standard = mods.Single(mod => !mod.HasDll).Id;

        const string damaged = "res://animations/monsters/cultists/cultists_hurt.tres";
        foreach (var group in new[] { "damp_cultist", "calcified_cultist" })
        {
            var scene = $"res://scenes/creature_visuals/{group}.tscn";
            foreach (var option in new[] { hurt, standard, SkinCatalog.BaseOptionId })
            {
                var transaction = catalog.BuildVisualSelectionTransaction(group, option, new Dictionary<string, string>());
                if (transaction.Count != 1 || transaction.GetValueOrDefault(group) != option)
                    throw new InvalidOperationException($"Cultist selection leaked across models: {group}/{option}.");
                var overlay = catalog.BuildRuntimeResourceOverlay(group, option,
                    option == hurt ? [scene, damaged] : [scene], "cultist-test/001", includeProviderDependencies: true);
                if (!overlay.ResourcePaths.ContainsKey(scene) ||
                    (option == hurt && (!catalog.SelectedOptionProvidesResource(group, option, damaged) ||
                                        !overlay.ResourcePaths.ContainsKey(damaged))))
                    throw new InvalidOperationException($"Missing isolated cultist resource: {group}/{option}.");
            }
        }
        Console.WriteLine("Cultist isolation passed for both variants, both packages and game default.");
    }
}
