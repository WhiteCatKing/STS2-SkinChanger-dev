using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace STS2SkinChanger.Catalog;

// Some ordinary portrait packs also register a separate, full-height texture per card.
// Read only an explicit card ID table linked to a SignatureInfo factory. Never run Init.
internal sealed record PairedCardSignature(string Id, float X, float Y,
    IReadOnlyDictionary<string, string> Paths)
{
    internal HashSet<string> Registered { get; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static partial class ManagedCardPresentationScanner
{
    internal static PairedCardSignature? ScanPairedSignature(PckResourceIndex index)
    {
        var mod = index.Mod;
        if (!mod.HasDll || mod.RootPath == null) return null;
        try
        {
            var paths = ManagedCardPortraitReplacementScanner.GetAssemblyPaths(mod.RootPath, mod.ResourceNamespaceId);
            if (paths.Count != 1) return null;
            using var file = File.OpenRead(paths[0]);
            using var pe = new PEReader(file);
            var reader = pe.GetMetadataReader();
            if (!reader.AssemblyReferences.Any(h =>
                    reader.GetString(reader.GetAssemblyReference(h).Name) == "SignatureLib") ||
                !reader.MemberReferences.Any(h =>
                    ResolveMemberName(reader, h) == "SignatureManager.RegisterSignatureInfosProvider")) return null;

            var tables = new Dictionary<string, Dictionary<string, string>>();
            (string Field, string Id, float X, float Y)? binding = null;
            foreach (var handle in reader.MethodDefinitions)
            {
                var method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0) continue;
                var code = ReadSurfaceInstructions(reader, pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!);
                if (reader.GetString(method.Name) == ".cctor")
                {
                    var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < code.Count; i++)
                    {
                        if (code[i].Op == OpCodes.Stsfld && code[i].Member is { } name)
                        {
                            if (entries.Count > 0) tables.Add(name, entries);
                            entries = new(StringComparer.OrdinalIgnoreCase);
                        }
                        else if (i >= 3 && code[i].Member is "Add" or "set_Item" &&
                                 code[i - 3].Op == OpCodes.Dup && code[i - 2].Literal is { } key &&
                                 code[i - 1].Literal is { } path && path.StartsWith("res://", StringComparison.Ordinal) &&
                                 !path.Contains("..") && index.Archive.Paths.Contains(path + ".import"))
                            entries.Add(key, path);
                    }
                    continue;
                }
                if (!code.Any(i => i.Member == "ModelId.get_Entry") ||
                    !code.Any(i => i.Member == "TryGetValue") ||
                    !code.Any(i => i.Member == "SignatureInfo.Img" && i.Op == OpCodes.Stfld)) continue;
                var id = code.FindIndex(i => i.Member == "SignatureInfo.Id" && i.Op == OpCodes.Stfld);
                var scale = code.FindIndex(i => i.Member == "SignatureInfo.Scale" && i.Op == OpCodes.Stfld);
                var fields = code.Where(i => i.Op == OpCodes.Ldsfld).ToArray();
                if (fields.Length != 1 || fields[0].Member is not { } field ||
                    id < 1 || code[id - 1].Literal is not { Length: > 0 } raw ||
                    scale < 3 || code[scale - 1].Member != "Vector2..ctor" ||
                    code[scale - 3].Float is not (> 0 and <= 16) ||
                    code[scale - 2].Float is not (> 0 and <= 16)) continue;
                if (binding != null) return null;
                binding = (field, raw, code[scale - 3].Float!.Value, code[scale - 2].Float!.Value);
            }
            if (binding is { } b && tables.TryGetValue(b.Field, out var images))
                return new(b.Id, b.X, b.Y, images);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"Skipping optional signature metadata for {mod.Id}: {e.Message}");
        }
        return null;
    }
}
