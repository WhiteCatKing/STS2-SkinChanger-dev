using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace WhiteCat.Czn;

// Skin Changer 1.0.46 (workshop build 4) already handles the other profiles. Rin's
// initializer includes several skeletons so that build declines the declaration.
internal static class LegacyDeclaration
{
    private const string Id = "CznIroncladRinSkin";
    private static object? _declaration;
    internal static void Install(Harmony harmony, Assembly sc)
    {
        var mods = ModManager.Mods.Where(m => m.manifest?.id == Id && m.state == ModLoadState.None).ToArray();
        if (mods.Length == 0) return;
        var scanner = sc.GetType("STS2SkinChanger.Catalog.ManagedCharacterAssetReplacementScanner", true)!;
        var scan = AccessTools.Method(scanner, "ScanAssemblyCached", [typeof(string)]);
        var ctor = AccessTools.Constructor(scan.ReturnType, [typeof(string),typeof(IReadOnlyDictionary<string,string>)]);
        var entry = Bridge.Characters[Id];
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            [$"res://{Id}/animations/body/{entry.Body}_skel_data.tres"] =
                $"res://animations/characters/{entry.Group}/{entry.Group}_skel_data.tres"
        };
        _declaration = ctor.Invoke([entry.Group,map]);
        harmony.Patch(scan,postfix:new HarmonyMethod(typeof(LegacyDeclaration),nameof(AddMissingBody)));
        var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader",true)!;
        var key = AccessTools.Method(loader,"ProviderLookupKey").CreateDelegate<Func<string,string,string>>();
        var negative = (HashSet<string>)AccessTools.Field(loader,"NegativeProviderIdentities").GetValue(null)!;
        foreach (var mod in mods) negative.Remove(key(mod.path, Id));
    }

    private static void AddMissingBody(string __0, ref object? __result)
    {
        if (__result == null && Path.GetFileName(__0).Equals(Id + ".dll", StringComparison.OrdinalIgnoreCase))
            __result = _declaration;
    }
}
