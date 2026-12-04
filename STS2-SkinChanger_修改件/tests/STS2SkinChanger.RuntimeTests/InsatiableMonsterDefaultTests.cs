using System.Text.Json;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

internal static class InsatiableMonsterDefaultTests
{
    private const string NativePack = "InsatiableIdleTest";
    private const string Original = SkinCatalog.BaseOptionId;

    internal static void Run()
    {
        const string monster = "soul_fysh";
        var fresh = new SkinConfig();
        Require(fresh.ResolveNativeMonsterDefault(monster, NativePack) == NativePack,
            "A monster with no stored choice should keep the native mod's portrait.");

        var config = new SkinConfig { BaselinePartTakeoverVersion = 1 };
        config.Selections[monster] = Original;
        Require(config.ResolveNativeMonsterDefault(monster, NativePack) == NativePack,
            "An old automatic original entry must not disable the portrait after the part migration ran.");

        config.MonsterGroupsWithManualSelection.Add(monster);
        var restored = JsonSerializer.Deserialize<SkinConfig>(JsonSerializer.Serialize(config))!;
        Require(restored.ResolveNativeMonsterDefault(monster, NativePack) == Original,
            "An explicit original selection must survive reopening without a registered category.");

        config.MonsterGroupsWithManualSelection.Clear();
        config.Selections[monster] = "another-pack";
        Require(config.ResolveNativeMonsterDefault(monster, NativePack) == "another-pack",
            "Keep a stored alternative even if the legacy config did not record manual groups.");
        config.Selections[monster] = NativePack;
        Require(config.ResolveNativeMonsterDefault(monster, NativePack) == NativePack,
            "Keep an existing selection of the native pack.");

        config.Selections["cultists"] = Original;
        config.MonsterGroupsWithManualSelection.Add("cultists");
        Require(config.ResolveNativeMonsterDefault("damp_cultist", NativePack) == Original &&
                config.ResolveNativeMonsterDefault("calcified_cultist", NativePack) == Original,
            "An explicit original choice on the old shared cultist group stays original for both.");
        config.Selections["damp_cultist"] = NativePack;
        Require(config.ResolveNativeMonsterDefault("damp_cultist", NativePack) == NativePack,
            "An individual cultist selection takes precedence over the shared original choice.");
        config.MonsterGroupsWithManualSelection.Clear();
        Require(config.ResolveNativeMonsterDefault("calcified_cultist", NativePack) == NativePack,
            "An automatic original value on the shared cultist group is not a manual opt-out.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
