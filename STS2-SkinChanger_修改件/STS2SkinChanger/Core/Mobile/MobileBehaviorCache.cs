using HarmonyLib;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace STS2SkinChanger.Core;

// Written only by the provider lifecycle on the game thread. Game callbacks can run
// elsewhere, so the generated forwarder reads a volatile flag and never touches the map.
internal static class MobileBehaviorCache
{
    private sealed record Slot(MethodInfo Forwarder, int[] Active);
    private readonly record struct Key(MethodBase Target, MethodInfo Source, bool Prefix);
    private static readonly Dictionary<string, Dictionary<Key, Slot>> Providers =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<(MethodBase, MethodInfo)> Forwarded = [];
    internal static bool HasForwarder(MethodBase target, MethodInfo source) =>
        Forwarded.Contains((target, source));

    private static ModuleBuilder? _module;
    private static int _next;
    private static bool _emitUnavailable;

    internal static bool Eligible(MethodInfo source, bool prefix)
    {
        if (!source.IsStatic || source.IsGenericMethod || source.DeclaringType == null ||
            source.DeclaringType.IsGenericType ||
            (source.ReturnType != typeof(void) && !(prefix && source.ReturnType == typeof(bool))) ||
            source.IsDefined(typeof(HarmonyArgument)) || source.DeclaringType.IsDefined(typeof(HarmonyArgument)) ||
            Harmony.GetPatchInfo(source)?.Owners.Count > 0)
            return false;

        var args = source.GetParameters();
        return args.Length <= 12 && args.All(p =>
        {
            var type = p.ParameterType;
            if (type.IsByRef)
            {
                if (p.Name != "__result" || p.IsOut || p.IsIn) return false;
                type = type.GetElementType()!;
            }
            return type.IsVisible && !type.IsPointer && !type.IsFunctionPointer && !type.IsByRefLike &&
                !p.IsDefined(typeof(HarmonyArgument)) && !string.IsNullOrEmpty(p.Name) &&
                (!p.Name.StartsWith("__", StringComparison.Ordinal) ||
                    p.Name is "__instance" or "__result" or "__originalMethod");
        });
    }

    internal static bool TryResume(string id, Harmony harmony, MethodBase target, MethodInfo source,
        bool prefix, HarmonyMethod spec, out bool reused)
    {
        reused = false;
        if (!MobileRuntime.Enabled || !RuntimeFeature.IsDynamicCodeSupported || _emitUnavailable)
            return false;

        var key = new Key(target, source, prefix);
        try
        {
            if (!Providers.TryGetValue(id, out var slots))
                Providers[id] = slots = [];
            var patches = Harmony.GetPatchInfo(target);
            var installed = prefix ? patches?.Prefixes : patches?.Postfixes;
            if (installed?.Any(p => p.PatchMethod == source) == true)
                return true; // Already restored by the author. Remove normally on departure.

            if (!slots.TryGetValue(key, out var slot))
            {
                if (!Eligible(source, prefix)) return false;
                slots[key] = slot = Create(source);
            }
            if (installed?.Any(p => p.PatchMethod == slot.Forwarder) == true)
                reused = true;
            else
            {
                var proxy = new HarmonyMethod(slot.Forwarder, spec.priority, spec.before, spec.after, spec.debug);
                if (prefix) harmony.Patch(target, prefix: proxy);
                else harmony.Patch(target, postfix: proxy);
            }
            Forwarded.Add((target, source));
            Volatile.Write(ref slot.Active[0], 1);
            return true;
        }
        catch (Exception ex)
        {
            // A failed installation stays inert. Fall through to the normal physical patch.
            if (ex.GetBaseException() is PlatformNotSupportedException) _emitUnavailable = true;
            ModLog.Warn($"[移动端] {id} 的 {source.Name} 回退到常规安装，{ex.GetBaseException().Message}");
            return false;
        }
    }

    internal static void Suspend(string id)
    {
        if (!Providers.TryGetValue(id, out var slots)) return;
        foreach (var slot in slots.Values) Volatile.Write(ref slot.Active[0], 0);
    }

    // Keep parameter names and exact types for Harmony injection. A typed delegate
    // reaches private author callbacks without reflection or allocations on every frame.
    private static Slot Create(MethodInfo source)
    {
        _module ??= AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("SkinChanger.MobileCallbacks"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Callbacks");
        var type = _module.DefineType("Callback" + ++_next,
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Abstract);
        var args = source.GetParameters();
        var signature = args.Select(p => p.ParameterType).ToArray();
        var handler = Expression.GetDelegateType([.. signature, source.ReturnType]);
        var callback = source.CreateDelegate(handler);
        const FieldAttributes fields = FieldAttributes.Public | FieldAttributes.Static;
        var flag = type.DefineField("Active", typeof(int[]), fields);
        var action = type.DefineField("Handler", handler, fields);
        var method = type.DefineMethod("Forward", MethodAttributes.Public | MethodAttributes.Static,
            source.ReturnType, signature);
        for (var i = 0; i < args.Length; i++)
            method.DefineParameter(i + 1, ParameterAttributes.None, args[i].Name);
        var il = method.GetILGenerator();
        var invoke = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, flag);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldelema, typeof(int));
        il.Emit(OpCodes.Volatile);
        il.Emit(OpCodes.Ldind_I4);
        il.Emit(OpCodes.Brtrue_S, invoke);
        if (source.ReturnType == typeof(bool)) il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(invoke);
        il.Emit(OpCodes.Ldsfld, action);
        for (short i = 0; i < args.Length; i++) il.Emit(OpCodes.Ldarg, i);
        il.Emit(OpCodes.Callvirt, handler.GetMethod("Invoke")!);
        il.Emit(OpCodes.Ret);
        var built = type.CreateType()!;
        var active = new int[1];
        built.GetField("Active")!.SetValue(null, active);
        built.GetField("Handler")!.SetValue(null, callback);
        var forwarder = built.GetMethod("Forward")!;
        RuntimeHelpers.PrepareMethod(forwarder.MethodHandle);
        return new Slot(forwarder, active);
    }
}
