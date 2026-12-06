using System.Text.Json.Nodes;
using STS2SkinChanger.Core;

internal static class MultiplayerConfigMigrationTests
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("sts2-config-migration-");
        try
        {
            var path = Path.Combine(directory.FullName, "skin_changer.json");
            var baseline = JsonNode.Parse("""
                {
                  "Selections": { "ironclad": "skin:custom", "osty": "skin:companion" },
                  "CompanionSelectionDecoupled": true,
                  "CompanionProviderVariantId": "companion:variant",
                  "CharacterCombatTransforms": {
                    "ironclad": { "skin:custom": { "Scale": 1.25, "OffsetX": 12, "OffsetY": -5 } }
                  },
                  "CardSkinPriorities": { "ironclad": [{ "OptionId": "cards:custom", "Enabled": true }] },
                  "BackgroundSelections": { "overgrowth": "background:custom" },
                  "ShowInRunAppearanceEntry": false
                }
                """)!.AsObject();

            File.WriteAllText(path, baseline.ToJsonString());
            var baselineConfig = SkinConfig.Load(path);
            baselineConfig.Save(path);
            var expected = ReadConfig(path);

            foreach (var mode in new[] { JsonValue.Create(1)!, JsonValue.Create("Shared")! })
            {
                var legacy = (JsonObject)baseline.DeepClone();
                legacy["MultiplayerSkinMode"] = mode;
                legacy["MultiplayerSkinSyncEnabled"] = false;
                legacy["LoadOtherPlayersCustomSkins"] = true;
                File.WriteAllText(path, legacy.ToJsonString());

                // A distinct backup exposes a silent fallback from the primary config.
                File.WriteAllText(path + ".bak", "{}");
                var config = SkinConfig.Load(path);
                if (config.GetSelection("ironclad") != "skin:custom")
                {
                    throw new InvalidOperationException($"Loading legacy mode {mode.ToJsonString()} lost the saved skin.");
                }

                config.Save(path);
                foreach (var savedPath in new[] { path, path + ".bak" })
                {
                    var actual = ReadConfig(savedPath);
                    if (actual.ContainsKey("MultiplayerSkinMode") ||
                        actual.ContainsKey("MultiplayerSkinSyncEnabled") ||
                        actual.ContainsKey("LoadOtherPlayersCustomSkins") ||
                        !JsonNode.DeepEquals(expected, actual))
                    {
                        throw new InvalidOperationException(
                            $"Saving legacy mode {mode.ToJsonString()} retained old fields or changed other settings.");
                    }
                }
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        Console.WriteLine("Multiplayer config migration passed: numeric and string legacy modes, stable settings and backup.");
    }

    private static JsonObject ReadConfig(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
}
