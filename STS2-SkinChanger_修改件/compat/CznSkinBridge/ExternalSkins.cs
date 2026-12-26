using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Modding;

namespace WhiteCat.Czn;

// Independent skins remain owned by SC's catalog. A title only shortlists
// archives. Require a character resource before enabling any compatibility hook.
internal static class ExternalSkins
{
    internal static readonly HashSet<string> Providers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> Shops = new(StringComparer.Ordinal);

    internal static bool Candidate(string id, string? name, string? description) =>
        SkinDiscovery.SafeId(id) && id is not ("CznCore" or "CznEnemySkin" or "CznMainMenu" or "CznStyleUI") &&
        (id.StartsWith("Chaos_XC_", StringComparison.OrdinalIgnoreCase) ||
         id.StartsWith("Czn", StringComparison.OrdinalIgnoreCase) ||
         Regex.IsMatch($"{name} {description}", @"(?<![A-Za-z0-9])CZN(?![A-Za-z0-9])|Chaos[\s_-]*Zero[\s_-]*Nightmare|卡厄思梦境|卡厄思夢境",
             RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    internal static void Discover(Assembly sc, IEnumerable<Mod> mods, Action<string> warn)
    {
        // Reuse SC's read-only PCK reader. Never mount a pack or run an initializer.
        var archive = sc.GetType("STS2SkinChanger.Pck.PckArchive");
        if (archive?.GetMethod("Open", [typeof(string), typeof(uint)]) is not { } open ||
            archive.GetProperty("Paths") is not { } paths || archive.GetMethod("ReadFile") is not { } read ||
            archive.GetMethod("GetFileSize") is not { } size) return;
        foreach (var mod in mods)
        {
            if (mod.manifest is not { id: { } id, hasPck: true, affectsGameplay: false } m ||
                mod.state is not (ModLoadState.None or ModLoadState.Loaded) ||
                Bridge.Characters.ContainsKey(id) || Providers.Contains(id) || !Candidate(id, m.name, m.description)) continue;
            try
            {
                var path = Path.Combine(mod.path, id + ".pck");
                if (!File.Exists(path)) continue;
                using var pack = (IDisposable)open.Invoke(null, [path, 2_000_000u])!;
                var files = (IReadOnlyCollection<string>)paths.GetValue(pack)!;
                var character = files.Any(p => p.StartsWith("res://animations/characters/", StringComparison.Ordinal) &&
                    (p.EndsWith("_skel_data.tres", StringComparison.Ordinal) ||
                     p.EndsWith("_skel_data.tres.remap", StringComparison.Ordinal) ||
                     p.EndsWith(".skel.import", StringComparison.Ordinal)));
                foreach (var scene in files.Where(p => p.EndsWith(".tscn", StringComparison.Ordinal) &&
                             p.Contains("merchant", StringComparison.OrdinalIgnoreCase)))
                {
                    if ((ulong)size.Invoke(pack, [scene])! > 128 * 1024) continue;
                    var text = Encoding.UTF8.GetString((byte[])read.Invoke(pack, [scene])!);
                    if (Merchant(text) is not { } entry ||
                        !(files.Contains(entry.Body) || files.Contains(entry.Body + ".remap"))) continue;
                    character = true;
                    if (!Shops.TryAdd(entry.Body, entry.Idle) && Shops[entry.Body] != entry.Idle)
                        Shops[entry.Body] = null;
                }
                if (character) Providers.Add(id);
            }
            catch (Exception e) { warn($"Cannot inspect {id}: {e.GetBaseException().Message}"); }
        }
    }

    internal static (string Body, string Idle)? Merchant(string scene)
    {
        if (!scene.Contains("/NMerchantCharacter.cs\"", StringComparison.Ordinal)) return null;
        var nodes = scene.Split("[node ");
        // NMerchantCharacter drives its first child. Ignore secondary Spine effects.
        if (nodes.Length < 3 || !nodes[2].StartsWith("name=") ||
            !nodes[2].Contains("type=\"SpineSprite\" parent=\".\"")) return null;
        var child = nodes[2].Split("\n[", 2)[0];
        var key = Regex.Match(child, """(?m)^skeleton_data_res\s*=\s*ExtResource\("([^"]+)"\)""");
        var idle = Regex.Match(child, """(?m)^preview_animation\s*=\s*"(idle|idle_loop|stop|relax|relax_loop)"\s*$""");
        if (!key.Success || !idle.Success) return null;
        var resources = nodes[0].Split('\n').Where(line =>
            line.StartsWith("[ext_resource type=\"SpineSkeletonDataResource\"") &&
            line.Contains(" id=\"" + key.Groups[1].Value + "\"")).ToArray();
        if (resources.Length != 1) return null;
        var body = Regex.Match(resources[0], """ path="(res://[^"]+\.tres)"(?=[\s\]])""").Groups[1].Value;
        if (body.Length == 0 || body.Contains("..") || body.Contains('\\') ||
            body.StartsWith("res://animations/") || body.StartsWith("res://sts2_skin_runtime/")) return null;
        return (body, idle.Groups[1].Value);
    }

    internal static string? ShopIdle(string path)
    {
        string? result = null;
        foreach (var (body, idle) in Shops)
        {
            if (!RoomPresentation.MatchesBody(path, body)) continue;
            if (idle == null || result != null) return null;
            result = idle;
        }
        return result;
    }
}
