using System.Text.Json;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

internal static class ProtectedCharacterTests
{
    internal static void Run(string gamePack, string[] roots)
    {
        var silencer = AuditLogSilencer.Install();
        try
        {
            var descriptors = roots.Select(root =>
            {
                var manifest = Directory.GetFiles(root, "*.json").First(path =>
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(path));
                    return json.RootElement.TryGetProperty("id", out _);
                });
                using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                var id = doc.RootElement.GetProperty("id").GetString()!;
                return new SkinModDescriptor(id, id, Path.Combine(root, id + ".pck"), false, root, true);
            }).ToArray();
            using var catalog = SkinCatalog.BuildWithGlobalWriteAudit(gamePack, descriptors);
            var group = catalog.Groups.Single(group => group.Id == "ironclad");
            foreach (var provider in descriptors)
            {
                if (provider.Id == "JoanofArcIroncladHpwear")
                    JoanStagePaletteTests.Run(Path.Combine(provider.RootPath!, "JoanofArcIroncladHpwear.dll"));
                var options = group.Options.Where(option => option.EffectiveProviderId == provider.Id).ToArray();
                if (provider.Id.StartsWith("JoanofArc", StringComparison.OrdinalIgnoreCase) &&
                    options.Any(option => (catalog.RuntimeStageSources("ironclad", option.Id).Length != 0) !=
                        (provider.Id == "JoanofArcIroncladHpwear")))
                    throw new Exception("Resident stage detection must distinguish the two actual Joan packs.");
                var minimum = provider.Id == "CrusaderSkin" ? 5 : 4;
                if (options.Length < minimum) throw new Exception("Protected variants missing: " + provider.Id);
                var scenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var ledgerChecked = false;
                foreach (var selection in options)
                {
                    if (provider.Id.StartsWith("JoanofArc", StringComparison.OrdinalIgnoreCase))
                    {
                        var wear = catalog.ReadProviderFile("ironclad", selection.Id, "s2_charselect_data.tres") is { Length: > 0 };
                        if (wear != (provider.Id == "JoanofArcIroncladHpwear"))
                            throw new Exception("Joan stage capability crossed package boundary: " + selection.Id);
                        foreach (var gameplayKey in StagePalettePages.GameplayPageKeys)
                        {
                            var ships = catalog.ProviderShipsFile("ironclad", selection.Id, $"palette/{gameplayKey}/index.png");
                            if (ships != wear)
                                throw new Exception($"Joan gameplay palette presence mismatch: {selection.Id}/{gameplayKey}={ships}");
                        }
                        if (wear)
                        {
                            foreach (var gameplayKey in StagePalettePages.GameplayPageKeys)
                                foreach (var file in StagePalettePages.RequiredPageFiles(gameplayKey))
                                {
                                    var data = catalog.ReadProviderFile("ironclad", selection.Id, $"palette/{gameplayKey}/{file}");
                                    if (data is not { Length: > 24 } || data[0] != 0x89 || data[1] != (byte)'P')
                                        throw new Exception($"Missing selected-package gameplay palette: {selection.Id}/{gameplayKey}/{file}");
                                }
                            foreach (var stage in Enumerable.Range(1, 3))
                                foreach (var file in new[] { "index.png", "1.png", "2.png", "3.png" })
                                {
                                    var data = catalog.ReadProviderFile("ironclad", selection.Id, $"palette/s{stage}_charselect/{file}");
                                    if (data is not { Length: > 24 } || data[0] != 0x89 || data[1] != (byte)'P')
                                        throw new Exception("Missing selected-package stage palette: " + selection.Id + "/" + stage + "/" + file);
                                }
                            var stageRoots = Enumerable.Range(1, 3).Select(stage =>
                                $"res://joanofarcironcladhpwear/s{stage}_charselect_data.tres").ToArray();
                            var stages = catalog.BuildRuntimeResourceOverlay("ironclad", selection.Id, stageRoots, "protected-stages/001", true);
                            if (!ledgerChecked)
                            {
                                var bg = catalog.BuildRuntimeResourceOverlay("ironclad", selection.Id,
                                    ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"],
                                    "protected-stages/002", true);
                                var stageBytes = RuntimeLoadSafety.EstimateOverlayTextureBytes(stages.Files);
                                var backgroundBytes = RuntimeLoadSafety.EstimateOverlayTextureBytes(bg.Files);
                                var combat = catalog.BuildRuntimeResourceOverlay("ironclad", selection.Id,
                                    ["res://scenes/creature_visuals/ironclad.tscn"], "protected-stages/003", true);
                                var combatBytes = RuntimeLoadSafety.EstimateOverlayTextureBytes(combat.Files);
                                var workingSet = stageBytes + backgroundBytes + combatBytes;
                                if (workingSet > RuntimeLoadSafety.StageBundleBudget)
                                    throw new Exception("The three observed Joan contexts must fit the selected budget.");
                                Console.WriteLine($"Joan runtime working set: stage batch={stageBytes / 1048576d:F1} MiB; " +
                                    $"selection background={backgroundBytes / 1048576d:F1} MiB; combat={combatBytes / 1048576d:F1} MiB; " +
                                    $"total={workingSet / 1048576d:F1} MiB");
                            }
                            if (!stages.CanBindDependencies || stageRoots.Any(path => !stages.ResourcePaths.ContainsKey(path)) ||
                                RuntimeLoadSafety.EstimateTextureBytes(stages.Files) > RuntimeLoadSafety.MaximumSingleLoadBytes)
                                throw new Exception("Joan stage graph incomplete or outside budget: " + selection.Id +
                                    "; bind=" + stages.CanBindDependencies + "; bytes=" + RuntimeLoadSafety.EstimateTextureBytes(stages.Files) +
                                    "; missing=" + string.Join(",", stageRoots.Where(path => !stages.ResourcePaths.ContainsKey(path))) +
                                    "; unbound=" + string.Join(",", stages.UnboundDependencies));
                        }
                    }
                    const string canonical = "res://scenes/creature_visuals/ironclad.tscn";
                    var scenePath = selection.Assets.TryGetValue(canonical, out var sceneAsset) ? sceneAsset.SourcePath : canonical;
                    scenes.Add(scenePath);
                    var overlay = catalog.BuildRuntimeResourceOverlay("ironclad", selection.Id,
                        [scenePath], "protected-test/001", true);
                    if (!ledgerChecked)
                    {
                        GlobalWriteLedgerTests.AssertSafeGeneratedPack(catalog, GlobalWriteSite.A06,
                            overlay.Files, provider.Id + " scoped combat runtime");
                        if (provider.Id == "JoanofArcIroncladHpwear")
                        {
                            var onlyIronclad = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ironclad" };
                            var correction = catalog.BuildOverlay(
                                new Dictionary<string, string> { ["ironclad"] = selection.Id }, onlyIronclad);
                            GlobalWriteLedgerTests.AssertSafeGeneratedPack(catalog, GlobalWriteSite.A11,
                                correction.ToDictionary(pair => pair.Key, pair => pair.Value.Read(), StringComparer.OrdinalIgnoreCase),
                                "Joan and the original select portrait correction");
                            if (GlobalResourceWrites.Snapshot()[^1] is not
                                { Result: GlobalWriteResult.OriginalRestored, OriginalCount: > 0 })
                                throw new InvalidOperationException("The real A11 correction must restore original protected portrait bytes.");
                        }
                        ledgerChecked = true;
                    }
                    var estimated = RuntimeLoadSafety.EstimateTextureBytes(overlay.Files);
                    if (estimated > RuntimeLoadSafety.MaximumSingleLoadBytes) throw new Exception("Protected model exceeds new budget: " + provider.Id);
                    Console.WriteLine($"Protected real package: {provider.Id}; variant={selection.Id}; estimated={estimated / 1048576d:F1} MiB; bound graph={overlay.CanBindDependencies}; order={overlay.LoadOrder.Count}");
                    if (!overlay.CanBindDependencies || overlay.LoadOrder.Count != overlay.ResourcePaths.Count)
                        throw new Exception("Incomplete isolated dependency graph: " + provider.Id + "; " + string.Join("; ", overlay.UnboundDependencies.Take(6)));
                }
                if (provider.Id == "CrusaderSkin" && scenes.Count != 5)
                    throw new Exception("Crusader variants collapsed to the same combat scene.");
            }
            Console.WriteLine("Protected character package/variant and texture budget contracts passed.");
        }
        finally { silencer.UnpatchAll(silencer.Id); }
    }
}
