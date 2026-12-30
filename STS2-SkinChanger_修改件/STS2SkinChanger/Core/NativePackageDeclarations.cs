using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using MegaCrit.Sts2.Core.Modding;
using STS2SkinChanger.Catalog;
using Instruction = STS2SkinChanger.Catalog.FrameworkSkinContractScanner.IlInstruction;

namespace STS2SkinChanger.Core;

// A later adapter cannot undo a native initializer that the loader already skipped.
// Read only a literal nativeIds array passed to our own API, never run provider code.
internal static class NativePackageDeclarations
{
    internal static HashSet<string> Discover(IEnumerable<Mod> enabled)
    {
        var active = enabled.Where(m => m.manifest?.id != null &&
            m.state is ModLoadState.None or ModLoadState.Loaded).ToArray();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in active)
        {
            if (mod.state != ModLoadState.None ||
                mod.manifest is not { id: { } id, hasDll: true, hasPck: false, dependencies: { } deps } ||
                !deps.Any(d => Entry.IsSelfModId(d.id)) ||
                deps.Any(d => !active.Any(m => m.manifest!.id == d.id)))
                continue;

            try
            {
                var path = SkinPackagePaths.Resolve(mod.path, id, ".dll");
                if (File.Exists(path)) result.UnionWith(Read(path, id));
            }
            catch (Exception error)
            {
                ModLog.Warn($"无法预读 {id} 的原生加载声明，保留常规识别。{error.GetBaseException().Message}");
            }
        }
        result.IntersectWith(active.Select(m => m.manifest!.id!));
        return result;
    }

    private static string[] Read(string path, string id)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return [];
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly || md.GetString(md.GetAssemblyDefinition().Name) != id) return [];

        var registrations = md.MemberReferences.Where(handle =>
        {
            var member = md.GetMemberReference(handle);
            if (!md.StringComparer.Equals(member.Name, nameof(SkinPresentationApi.Register)) ||
                member.Parent.Kind != HandleKind.TypeReference) return false;
            var type = md.GetTypeReference((TypeReferenceHandle)member.Parent);
            return md.StringComparer.Equals(type.Name, nameof(SkinPresentationApi)) &&
                md.StringComparer.Equals(type.Namespace, typeof(SkinPresentationApi).Namespace!) &&
                type.ResolutionScope.Kind == HandleKind.AssemblyReference &&
                md.StringComparer.Equals(md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name,
                    typeof(SkinPresentationApi).Assembly.GetName().Name!);
        }).Select(h => (EntityHandle)h).ToHashSet();
        if (registrations.Count == 0) return [];

        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            var code = FrameworkSkinContractScanner.ReadInstructions(pe, md, method).ToArray();
            for (int call = 0; call < code.Length; call++)
            {
                if (code[call].OpCode != OpCodes.Call || !registrations.Contains(code[call].Entity)) continue;
                var ids = LiteralIds(code, call, id);
                if (ids.Length != 0) return ids;
            }
        }
        return [];
    }

    private static string[] LiteralIds(Instruction[] code, int call, string id)
    {
        // Register("adapter id", adapterLocal, new string[] { ... }, characterField)
        if (call < 9 || code[call - 1].OpCode != OpCodes.Ldsfld) return [];
        int start = call - 1;
        while (start >= 4 && code[start - 4].OpCode == OpCodes.Dup &&
               code[start - 2].OpCode == OpCodes.Ldstr && code[start - 1].OpCode == OpCodes.Stelem_Ref)
            start -= 4;
        int count = (call - 1 - start) / 4;
        if (count == 0 || start < 4 || code[start - 1].OpCode != OpCodes.Newarr ||
            code[start - 2].Constant != count || code[start - 4].UserString != id ||
            code[start - 3].OpCode.Name?.StartsWith("ldloc.", StringComparison.Ordinal) != true) return [];
        var ids = new string[count];
        for (int i = 0; i < count; i++)
        {
            if (code[start + i * 4 + 1].Constant != i ||
                code[start + i * 4 + 2].UserString is not { Length: > 0 } value) return [];
            ids[i] = value;
        }
        return ids;
    }
}
