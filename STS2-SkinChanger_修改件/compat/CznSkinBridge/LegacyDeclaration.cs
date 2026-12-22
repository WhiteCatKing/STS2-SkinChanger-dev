using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace WhiteCat.Czn;

// On pre-API builds keep existing detections and only fill missing declarations.
internal static class LegacyDeclaration
{
    private static readonly Dictionary<string,object> Declarations = new(StringComparer.OrdinalIgnoreCase);

    internal static void Install(Harmony harmony, Assembly sc)
    {
        var mods = ModManager.Mods.Where(m => m.manifest?.id is { } id && Bridge.Characters.ContainsKey(id)
            && m.state == ModLoadState.None).ToArray();
        if (mods.Length == 0) return;
        var scanner = sc.GetType("STS2SkinChanger.Catalog.ManagedCharacterAssetReplacementScanner", true)!;
        var scan = AccessTools.Method(scanner, "ScanAssemblyCached", [typeof(string)]);
        var ctor = AccessTools.Constructor(scan.ReturnType, [typeof(string),typeof(IReadOnlyDictionary<string,string>)]);
        var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader",true)!;
        var key = AccessTools.Method(loader,"ProviderLookupKey").CreateDelegate<Func<string,string,string>>();
        var negative = (HashSet<string>)AccessTools.Field(loader,"NegativeProviderIdentities").GetValue(null)!;
        foreach (var mod in mods)
        {
            var id = mod.manifest!.id!;
            var entry = Bridge.Characters[id];
            var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                [entry.Body] = $"res://animations/characters/{entry.Group}/{entry.Group}_skel_data.tres"
            };
            Declarations[Path.GetFullPath(Path.Combine(mod.path,id+".dll"))] = ctor.Invoke([entry.Group,map]);
            negative.Remove(key(mod.path,id));
        }
        harmony.Patch(scan,postfix:new HarmonyMethod(typeof(LegacyDeclaration),nameof(AddMissingBody)));
    }

    private static void AddMissingBody(string __0, ref object? __result)
    {
        if (__result == null && Declarations.TryGetValue(__0, out var declaration)) __result = declaration;
    }
}
