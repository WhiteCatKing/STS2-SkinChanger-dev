using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace STS2SkinChanger.Core;

/// <summary>
/// 统一读取 <see cref="Mod"/> 已加载的程序集集合：优先读取新版 <c>assemblies</c>，
/// 若为空或字段不存在则回退旧版单字段 <c>assembly</c>。
/// </summary>
internal static class ModAssemblyLookup
{
    private static readonly FieldInfo? ModAssembliesField =
        AccessTools.Field(typeof(Mod), "assemblies");
    private static readonly FieldInfo? ModAssemblyField =
        AccessTools.Field(typeof(Mod), "assembly");

    internal static IReadOnlyList<Assembly> GetAssemblies(Mod? mod) =>
        mod == null ? [] : ExtractAssemblies(mod, ModAssembliesField, ModAssemblyField);

    internal static bool ContainsAssembly(Mod? mod, Assembly? target)
    {
        if (mod == null || target == null)
        {
            return false;
        }

        foreach (var candidate in GetAssemblies(mod))
        {
            if (ReferenceEquals(candidate, target))
            {
                return true;
            }
        }

        return false;
    }

    internal static IReadOnlyList<Assembly> GetAssembliesFromObject(object? modLike)
    {
        if (modLike == null)
        {
            return [];
        }

        if (modLike is Mod mod)
        {
            return GetAssemblies(mod);
        }

        var type = modLike.GetType();
        return ExtractAssemblies(
            modLike,
            AccessTools.Field(type, "assemblies"),
            AccessTools.Field(type, "assembly"));
    }

    private static IReadOnlyList<Assembly> ExtractAssemblies(
        object instance,
        FieldInfo? assembliesField,
        FieldInfo? singleAssemblyField)
    {
        if (assembliesField?.GetValue(instance) is IEnumerable<Assembly> many)
        {
            List<Assembly>? collected = null;
            foreach (var candidate in many)
            {
                if (candidate == null)
                {
                    continue;
                }

                collected ??= [];
                if (!collected.Contains(candidate))
                {
                    collected.Add(candidate);
                }
            }

            if (collected is { Count: > 0 })
            {
                return collected;
            }
        }

        if (singleAssemblyField?.GetValue(instance) is Assembly single)
        {
            return [single];
        }

        return [];
    }
}
