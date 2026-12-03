using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Pck;

namespace STS2SkinChanger.Core;

internal static partial class StandaloneMapMarkers
{
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>?> Packs =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (string Pack, string Payload)> Active =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string Pack, string Payload), CompressedTexture2D> Textures = new();

    internal static bool TryDescribe(SkinModDescriptor mod, out IReadOnlyDictionary<string, string> markers)
    {
        markers = null!;
        if (mod.AffectsGameplay || mod.PckPath is not { } path || !System.IO.File.Exists(path)) return false;
        if (!Packs.TryGetValue(path, out var match))
        {
            match = null;
            try
            {
                using var archive = PckArchive.Open(path);
                match = Classify(archive.Paths);
            }
            catch (Exception error)
            {
                ModLog.Warn($"地图标记包检查失败 {mod.Id}：{error.GetBaseException().Message}");
            }
            Packs[path] = match;
        }
        if (match == null) return false;
        markers = match;
        return true;
    }

    internal static IReadOnlyDictionary<string, string>? Classify(IEnumerable<string> paths)
    {
        var markers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Order(StringComparer.OrdinalIgnoreCase))
        {
            var imported = ImportedMarker().Match(path);
            if (imported.Success)
            {
                var id = imported.Groups[1].Value;
                if (!markers.TryGetValue(id, out var previous) || previous.Length == 0)
                    markers[id] = path;
                continue;
            }
            var texture = MarkerResource().Match(path);
            if (texture.Success)
            {
                markers.TryAdd(texture.Groups[1].Value, string.Empty);
                continue;
            }
            if (!path.Equals("res://scenes/screens/map/map_marker.tscn", StringComparison.OrdinalIgnoreCase) &&
                !MarkerAtlas().IsMatch(path)) return null;
        }
        return markers.Count > 0 ? markers : null;
    }

    internal static void RegisterLoaded(IEnumerable<SkinModDescriptor> mods)
    {
        Active.Clear();
        foreach (var mod in mods)
        {
            if (!TryDescribe(mod, out var markers)) continue;
            foreach (var marker in markers)
                Active[marker.Key] = (mod.PckPath!, marker.Value);
            ModLog.Info($"独立地图标记包 {mod.Id} 优先：{string.Join(", ", markers.Keys)}。");
        }
    }

    internal static bool HasOverride(string characterId) => Active.ContainsKey(characterId);

    internal static bool TryPrefer(string characterId, ref CompressedTexture2D result)
    {
        if (!Active.TryGetValue(characterId, out var marker)) return false;
        if (marker.Payload.Length == 0) return true;
        try
        {
            if (!Textures.TryGetValue(marker, out var texture))
            {
                // Read this pack's exact bytes so another skin's canonical redirect or cached
                // image cannot take precedence. The game still loads the original scene/DLL.
                using var archive = PckArchive.Open(marker.Pack);
                var bytes = archive.ReadFile(marker.Payload);
                var file = System.IO.Path.Combine(SkinChangerPaths.CacheDirectory,
                    "standalone_marker_" + Convert.ToHexString(SHA256.HashData(bytes)) + ".ctex");
                if (!System.IO.File.Exists(file))
                    SkinChangerPaths.WriteCache(file, () => System.IO.File.WriteAllBytes(file, bytes));
                texture = new CompressedTexture2D();
                if (texture.Load(file) != Error.Ok)
                {
                    texture.Dispose();
                    return true;
                }
                Textures[marker] = texture;
            }
            result = texture;
        }
        catch (Exception error)
        {
            ModLog.Warn($"独立地图标记读取失败 {characterId}：{error.GetBaseException().Message}");
        }
        return true;
    }

    [GeneratedRegex(@"^res://\.godot/imported/map_marker_([a-z0-9_]+)\.png-[a-f0-9]+\.ctex$", RegexOptions.IgnoreCase)]
    private static partial Regex ImportedMarker();

    [GeneratedRegex(@"^res://images/(?:packed/(?:common_ui/)?|atlases/ui_atlas\.sprites/)map/icons/map_marker_([a-z0-9_]+)\.(?:png(?:\.import)?|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerResource();

    [GeneratedRegex(@"^res://(?:images/atlases/[^/]*marker[^/]*\.png(?:\.import)?|\.godot/imported/[^/]*marker[^/]*\.png-[a-f0-9]+\.ctex)$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerAtlas();
}
