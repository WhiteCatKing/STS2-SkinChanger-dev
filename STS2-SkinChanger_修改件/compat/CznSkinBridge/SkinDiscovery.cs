using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace WhiteCat.Czn;

// The switcher needs the declaration before CznCore runs the skin initializer.
// Inspect metadata only. Do not load a provider DLL or mount its PCK here.
internal static class SkinDiscovery
{
    internal static bool Candidate(string id, bool gameplay, bool coreDependency) =>
        !gameplay && coreDependency && id.Length > 8 && id.StartsWith("Czn", StringComparison.Ordinal)
        && id.EndsWith("Skin", StringComparison.Ordinal) && id.All(char.IsAsciiLetterOrDigit);

    internal static (string Group, string Body)? Read(string root, string id)
    {
        if (!Candidate(id, false, true) || !File.Exists(Path.Combine(root,id+".pck"))) return null;
        var dll = Path.Combine(root,id+".dll");
        if (!File.Exists(dll)) return null;
        using var stream = File.OpenRead(dll);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return null;
        var reader = pe.GetMetadataReader();
        if (!reader.IsAssembly || reader.GetString(reader.GetAssemblyDefinition().Name) != id) return null;

        var bootstrap = false;
        var profile = false;
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in reader.TypeReferences)
        {
            var type = reader.GetTypeReference(handle);
            var ns = reader.GetString(type.Namespace);
            var name = reader.GetString(type.Name);
            if (ns == "MegaCrit.Sts2.Core.Models.Characters") targets.Add(name);
            if (ns != "CznCore.Presentation" || type.ResolutionScope.Kind != HandleKind.AssemblyReference) continue;
            var assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
            if (reader.GetString(assembly.Name) != "CznCore") continue;
            bootstrap |= name == "CharacterSkinModBootstrap";
            profile |= name == "CharacterSkinProfile";
        }
        if (!bootstrap || !profile) return null;
        // Some packs resolve optional characters by name to support both game branches.
        targets.Add("Fool");
        targets.Add("Watcher");
        var group = targets.Where(t => id.StartsWith("Czn"+t,StringComparison.OrdinalIgnoreCase)
            && id.Length > t.Length + 7 && char.IsAsciiLetterUpper(id[3+t.Length]))
            .OrderByDescending(t => t.Length).FirstOrDefault()?.ToLowerInvariant();
        if (group == null || !group.All(char.IsAsciiLetterOrDigit)) return null;

        IEnumerable<string> Literals()
        {
            for (var h = MetadataTokens.UserStringHandle(1); !h.IsNil; )
            {
                yield return reader.GetUserString(h);
                var next = reader.GetNextHandle(h);
                if (MetadataTokens.GetHeapOffset(next) <= MetadataTokens.GetHeapOffset(h)) yield break;
                h = next;
            }
        }
        return UniqueBody(id,Literals()) is { } body ? (group,body) : null;
    }

    internal static string? UniqueBody(string id,IEnumerable<string> literals)
    {
        var prefix = $"res://{id}/animations/body/";
        string? body = null;
        foreach (var path in literals)
        {
            if (!path.StartsWith(prefix,StringComparison.Ordinal) ||
                !path.EndsWith("_skel_data.tres",StringComparison.Ordinal)) continue;
            var relative = path[prefix.Length..];
            if (relative.Contains("..",StringComparison.Ordinal) ||
                relative.Split('/').Any(p => p.Length == 0 || p == ".") ||
                !relative.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '/' or '.')) continue;
            if (body != null && body != path) return null;
            body = path;
        }
        return body;
    }
}
