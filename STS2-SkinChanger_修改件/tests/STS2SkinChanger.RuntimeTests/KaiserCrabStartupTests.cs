using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui.EmperorCrabCompat;

internal static class KaiserCrabStartupTests
{
    internal static void Run(string gamePack, string skinPack)
    {
        AuditLogSilencer.Install();
        var providerId = Path.GetFileNameWithoutExtension(skinPack);
        var descriptor = new SkinModDescriptor(providerId, providerId, skinPack, false,
            Path.GetDirectoryName(skinPack), HasDll: true);
        using var catalog = SkinCatalog.Build(gamePack, [descriptor]);
        var service = typeof(SkinService);
        service.GetProperty(nameof(SkinService.Catalog))!.SetValue(null, catalog);
        var groups = new[] { "kaiser_crab", "kaiser_crab_boss", "kaiser_crab_boss_setup", "crusher", "rocket" };
        foreach (var trigger in new[] { "crusher", "rocket" })
        {
            var config = new SkinConfig
            {
                MonsterPriorityDefaultsVersion = 2,
                MonsterSkinCategoryGroups = new() { ["act:hive"] = [trigger] },
                MonsterSkinPriorities = new() { ["act:hive"] = [new(providerId, false)] },
                MonsterGroupsWithManualSelection = ["kaiser_crab"],
                Selections = catalog.BuildVisualSelectionTransaction("kaiser_crab", providerId, new Dictionary<string, string>())
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            };
            if (groups.Any(group => config.GetSelection(group) != providerId))
                throw new InvalidOperationException("The actual crab pack did not select all five groups.");
            service.GetProperty(nameof(SkinService.Config))!.SetValue(null, config);
            if (!HalfHpCrabSkinPatch.SelectedCrabProvidesHurtResources())
                throw new InvalidOperationException("The selected crab package must own both hurt resources.");
            var sanitize = AccessTools.Method(service, "SanitizeMonsterSkinPriorities");
            sanitize.Invoke(null, null);
            if (groups.Any(group => config.GetSelection(group) != providerId))
                throw new InvalidOperationException($"{trigger} reset the manual crab selection on startup.");
            config.MonsterGroupsWithManualSelection.Clear();
            sanitize.Invoke(null, null);
            if (groups.Any(group => config.GetSelection(group) != SkinCatalog.BaseOptionId))
                throw new InvalidOperationException("A category-only crab selection should still fall back.");
            if (HalfHpCrabSkinPatch.SelectedCrabProvidesHurtResources())
                throw new InvalidOperationException("Game default must not claim the installed crab package's hurt resources.");
            Console.WriteLine($"Kaiser Crab startup: {trigger} honors the manual selection and category-only fallback.");
        }
    }
}
