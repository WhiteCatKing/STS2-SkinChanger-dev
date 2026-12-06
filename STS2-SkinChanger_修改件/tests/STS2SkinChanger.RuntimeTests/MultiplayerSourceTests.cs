using System.Runtime.CompilerServices;
using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

internal static class MultiplayerSourceTests
{
    internal static void Run(bool handsOnly = true)
    {
        _ = handsOnly;
        var previous = SkinService.Catalog;
        try
        {
            var catalog = CreateCatalog();
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, catalog);
            foreach (var pose in new[] { "point", "rock", "paper", "scissors" })
            {
                Require(catalog.FindGroupIdForResourcePath(
                    $"res://images/ui/hands/multiplayer_hand_defect_{pose}.png") == "defect",
                    $"未预先登记的宝箱 {pose} 手部资源丢失角色归属。");
            }

            Require(catalog.FindGroupIdForResourcePath("res://images/ui/hands/unrelated.png") == null,
                "不能接管无关手部资源。");
        }
        finally
        {
            AccessTools.Property(typeof(SkinService), "Catalog").SetValue(null, previous);
        }

        Console.WriteLine("Multiplayer treasure hand resource mapping passed.");
    }

    private static SkinCatalog CreateCatalog()
    {
        var catalog = (SkinCatalog)RuntimeHelpers.GetUninitializedObject(typeof(SkinCatalog));
        var group = new SkinGroup("defect", "defect");
        group.Options.Add(new SkinOption("__base__", "base", new Dictionary<string, ResourceAsset>()));
        group.Options.Add(new SkinOption("skin::variant:2", "skin", new Dictionary<string, ResourceAsset>(),
            IsRuntimeProvider: true, ProviderId: "skin"));
        Set("_groups", new List<SkinGroup> { group });
        Set("_characterAppearanceGroupIds", new HashSet<string> { "defect" });
        Set("_resourceGroupIds", new Dictionary<string, string>());
        return catalog;
        void Set(string name, object value) => AccessTools.Field(typeof(SkinCatalog), name).SetValue(catalog, value);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
