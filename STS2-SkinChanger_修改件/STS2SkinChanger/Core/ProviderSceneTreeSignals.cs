using System.Reflection;
using System.Reflection.Emit;
using Godot;
using Godot.NativeInterop;
using HarmonyLib;

namespace STS2SkinChanger.Core;

internal static class ProviderSceneTreeSignals
{
    private const string PatchId = Entry.ModId + ".provider-scene-tree";
    private static readonly Dictionary<Assembly, Lifetime> Lifetimes = [];
    private static readonly List<Connection> Connections = [];
    private static bool _installAttempted;
    private static bool _installed;

    [ThreadStatic]
    private static Scope? _current;

    internal static ScopeLease EnterInitializer(Assembly assembly)
    {
        if (!EnsureInstalled()) return new ScopeLease(null);

        if (!Lifetimes.TryGetValue(assembly, out var lifetime))
        {
            lifetime = new Lifetime(assembly, static (callback, args) => callback.CallDeferred(args));
            Lifetimes.Add(assembly, lifetime);
        }

        lifetime.Activate();
        return new ScopeLease(new Scope(lifetime, Epoch: null));
    }

    internal static bool EnsureInstalled()
    {
        if (_installAttempted) return _installed;
        _installAttempted = true;
        try
        {
            Install(new Harmony(PatchId));
            _installed = true;
        }
        catch (Exception exception)
        {
            ModLog.Warn($"提供者场景树信号接管安装失败：{exception.GetBaseException().Message}");
        }
        return _installed;
    }

    private static void Install(Harmony harmony)
    {
        Patch(typeof(GodotObject), nameof(GodotObject.Connect), nameof(ConnectPrefix), nameof(ConnectPostfix));
        Patch(typeof(GodotObject), nameof(GodotObject.Disconnect), nameof(DisconnectPrefix), nameof(DisconnectPostfix));
        Patch(typeof(GodotObject), nameof(GodotObject.IsConnected), nameof(IsConnectedPrefix));
        Patch(typeof(Callable), nameof(Callable.CallDeferred), nameof(CallDeferredPrefix));

        // A SceneTree accessor compiled before activation can already contain an inlined
        // GodotObject.Connect/Disconnect. Recompile it after Harmony has detoured those methods.
        foreach (var signal in typeof(SceneTree).GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var recompile = new HarmonyMethod(typeof(ProviderSceneTreeSignals), nameof(RecompileAccessor));
            harmony.Patch(signal.GetAddMethod(), transpiler: recompile);
            harmony.Patch(signal.GetRemoveMethod(), transpiler: recompile);
        }

        void Patch(Type type, string method, string prefix, string? postfix = null) =>
            harmony.Patch(AccessTools.DeclaredMethod(type, method),
                prefix: new HarmonyMethod(typeof(ProviderSceneTreeSignals), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(ProviderSceneTreeSignals), postfix));
    }

    private static IEnumerable<CodeInstruction> RecompileAccessor(IEnumerable<CodeInstruction> instructions)
    {
        CodeInstruction? previous = null;
        foreach (var instruction in instructions)
        {
            // Some bundled Harmony/MonoMod versions cannot import the function pointer in
            // CreateWithUnsafeTrampoline's signature. Keep the original ldftn and use an IntPtr
            // parameter at the call site so the recompiled accessor can still use that trampoline.
            if (instruction.opcode == OpCodes.Call &&
                (instruction.operand == null && previous?.opcode == OpCodes.Ldftn ||
                 instruction.operand is MethodInfo { DeclaringType: { } owner, Name: nameof(Callable.CreateWithUnsafeTrampoline) } &&
                 owner == typeof(Callable)))
            {
                instruction.operand = AccessTools.Method(typeof(ProviderSceneTreeSignals), nameof(CreateEventCallable));
            }
            previous = instruction;
            yield return instruction;
        }
    }

    private static unsafe Callable CreateEventCallable(Delegate callback, nint trampoline) =>
        Callable.CreateWithUnsafeTrampoline(callback,
            (delegate* managed<object, NativeVariantPtrArgs, out godot_variant, void>)trampoline);

    internal static void Resume(Assembly assembly)
    {
        if (!Lifetimes.TryGetValue(assembly, out var lifetime)) return;
        lifetime.Activate();

        foreach (var connection in Connections.Where(entry => entry.Lifetime == lifetime).ToArray())
        {
            if (connection.TryResume()) continue;
            Forget(connection);
        }
        lifetime.ResumeSetup();
    }

    internal static void Suspend(Assembly assembly)
    {
        if (!Lifetimes.TryGetValue(assembly, out var lifetime)) return;
        lifetime.Suspend();

        foreach (var connection in Connections.Where(entry => entry.Lifetime == lifetime).ToArray())
        {
            if (connection.TrySuspend()) continue;
            Forget(connection);
        }
    }

    // Callables received by a framework or the game while a provider is on the stack still
    // belong to their own assembly. The scope alone is insufficient evidence of ownership.
    private static bool IsOwnedBy(Callable callable, Lifetime lifetime)
    {
        if (callable.Delegate is not { } callbacks) return false;
        foreach (var callback in Delegate.EnumerateInvocationList(callbacks))
        {
            if (!ReferenceEquals(callback.Method.Module.Assembly, lifetime.Assembly)) return false;
        }
        return true;
    }

    private static Connection? Find(SceneTree tree, StringName signal, Callable callback) =>
        callback.Delegate is { } handler
            ? Connections.Find(connection => connection.Endpoint is TreeSignal endpoint &&
                ReferenceEquals(endpoint.Tree, tree) && endpoint.Name == signal &&
                handler.Equals(connection.Original.Delegate))
            : null;

    private static void Forget(Connection connection)
    {
        Connections.Remove(connection);
        ((TreeSignal)connection.Endpoint).Name.Dispose();
    }

    private static bool ConnectPrefix(
        GodotObject __instance, StringName __0, ref Callable __1, uint __2,
        ref Connection? __state, ref Error __result)
    {
        if (__instance is not SceneTree tree || __0 == null || __1.Delegate == null) return true;

        var existing = Find(tree, __0, __1);
        if (existing is { IsAttached: true, OneShot: true } &&
            !existing.Endpoint.IsConnected(existing.Wrapped))
        {
            Forget(existing);
            existing = null;
        }
        if (existing != null)
        {
            if (!existing.IsAttached)
            {
                __result = existing.AllowDuplicate ? Error.Ok : Error.InvalidParameter;
                if (existing.AllowDuplicate) existing.References++;
                return false;
            }

            __state = existing;
            __1 = existing.Wrapped;
            return true;
        }

        if (_current is not { } scope || !IsOwnedBy(__1, scope.Lifetime)) return true;
        if (!scope.IsCurrent)
        {
            __result = Error.Ok;
            return false;
        }

        var endpoint = new TreeSignal(tree, new StringName(__0.ToString()));
        __state = new Connection(endpoint, __1, __2, scope.Lifetime);
        __1 = __state.Wrapped;
        return true;
    }

    private static void ConnectPostfix(Connection? __state, Error __result)
    {
        if (__state == null) return;
        if (__result == Error.Ok)
        {
            if (__state.References++ == 0) Connections.Add(__state);
        }
        else if (__state.References == 0)
        {
            ((TreeSignal)__state.Endpoint).Name.Dispose();
        }
    }

    private static bool DisconnectPrefix(
        GodotObject __instance, StringName __0, ref Callable __1, ref Connection? __state)
    {
        if (__instance is not SceneTree tree || __0 == null ||
            Find(tree, __0, __1) is not { } connection) return true;

        __state = connection;
        __1 = connection.Wrapped;
        return connection.IsAttached;
    }

    private static void DisconnectPostfix(Connection? __state)
    {
        if (__state != null && --__state.References == 0) Forget(__state);
    }

    private static bool IsConnectedPrefix(GodotObject __instance, StringName __0, ref Callable __1, ref bool __result)
    {
        if (__instance is not SceneTree tree || __0 == null ||
            Find(tree, __0, __1) is not { } connection) return true;

        if (connection.IsAttached)
        {
            __1 = connection.Wrapped;
            return true;
        }

        __result = true;
        return false;
    }

    private static bool CallDeferredPrefix(ref Callable __instance, Variant[] __0)
    {
        if (_current is not { } scope || !IsOwnedBy(__instance, scope.Lifetime)) return true;
        // Preserve the author's FIFO enqueue point and earliest Godot queue drain, including the
        // native copy of arguments. No coalescing or polling. A parked setup is queued once after
        // reactivation; deferred signal work is cancelled as soon as its activation ends.
        if (scope.IsCurrent) scope.Lifetime.Defer(__instance, scope, __0);
        return false;
    }

    // Forward through the original managed Godot trampoline so argument count, types,
    // multicast behaviour and return values stay the same. Godot copies deferred arguments
    // when they first enter its queue, as it does for an unwrapped callable.
    private delegate void Invocation(NativeVariantPtrArgs args, out godot_variant result);

    internal static unsafe Callable Wrap(Callable original, Scope scope)
    {
        Invocation invocation = (NativeVariantPtrArgs args, out godot_variant result) =>
        {
            if (!TargetIsAlive(original))
            {
                result = default;
                return;
            }
            if (scope.IsCurrent)
            {
                using var lease = new ScopeLease(scope);
                original.Trampoline(original.Delegate, args, out result);
                return;
            }

            result = default;
            if (scope.Epoch != null) return;

            // Setup may be the only chance to register a subscription. If Godot drains
            // this call while deselected, save it for the next activation in the same order.
            var saved = new Variant[args.Count];
            for (var i = 0; i < saved.Length; i++) saved[i] = Variant.CreateCopyingBorrowed(in args[i]);
            scope.Lifetime.ParkSetup(() =>
            {
                try { scope.Lifetime.Defer(original, scope, saved); }
                finally { foreach (var arg in saved) arg.Dispose(); }
            });
        };
        return Callable.CreateWithUnsafeTrampoline(invocation, &Invoke);
    }

    private static void Invoke(object callback, NativeVariantPtrArgs args, out godot_variant result) =>
        ((Invocation)callback)(args, out result);

    // The trampoline's closure is the new callable target. Keep Godot's lifetime check on
    // the original target where the managed delegate was bound to a Godot object.
    private static bool TargetIsAlive(Callable callback) =>
        callback.Target is not { } target || GodotObject.IsInstanceValid(target);

    internal sealed class Lifetime(Assembly assembly, Action<Callable, Variant[]> enqueue)
    {
        private readonly List<Action> _parkedSetup = [];
        internal Assembly Assembly { get; } = assembly;
        internal object? Epoch { get; private set; }
        internal void Activate() => Epoch ??= new object();
        internal void Suspend() => Epoch = null;
        internal void ParkSetup(Action enqueue) => _parkedSetup.Add(enqueue);
        internal void Defer(Callable callback, Scope scope, Variant[] args) => enqueue(Wrap(callback, scope), args);

        internal void ResumeSetup()
        {
            if (_parkedSetup.Count == 0) return;
            var pending = _parkedSetup.ToArray();
            _parkedSetup.Clear();
            foreach (var enqueue in pending) enqueue();
        }
    }

    internal sealed record Scope(Lifetime Lifetime, object? Epoch)
    {
        internal bool IsCurrent => Lifetime.Epoch != null &&
            (Epoch == null || ReferenceEquals(Epoch, Lifetime.Epoch));
    }

    internal readonly struct ScopeLease : IDisposable
    {
        private readonly Scope? _previous;
        internal ScopeLease(Scope? scope)
        {
            _previous = _current;
            _current = scope;
        }
        public void Dispose() => _current = _previous;
    }

    internal interface ISignalEndpoint
    {
        bool IsAlive { get; }
        bool IsConnected(Callable callback);
        Error Connect(Callable callback, uint flags);
        void Disconnect(Callable callback);
    }

    private sealed record TreeSignal(SceneTree Tree, StringName Name) : ISignalEndpoint
    {
        public bool IsAlive => GodotObject.IsInstanceValid(Tree);
        public bool IsConnected(Callable callback) => Tree.IsConnected(Name, callback);
        public Error Connect(Callable callback, uint flags) => Tree.Connect(Name, callback, flags);
        public void Disconnect(Callable callback) => Tree.Disconnect(Name, callback);
        public override string ToString() => Name.ToString();
    }

    internal sealed class Connection(ISignalEndpoint endpoint, Callable original, uint flags, Lifetime lifetime)
    {
        internal ISignalEndpoint Endpoint { get; } = endpoint;
        internal Callable Original { get; } = original;
        internal Lifetime Lifetime { get; } = lifetime;
        internal Callable Wrapped { get; private set; } = Wrap(original, new Scope(lifetime, lifetime.Epoch));
        internal bool IsAttached { get; private set; } = true;
        internal bool AllowDuplicate => (flags & (uint)GodotObject.ConnectFlags.ReferenceCounted) != 0;
        internal bool OneShot => (flags & (uint)GodotObject.ConnectFlags.OneShot) != 0;
        internal int References { get; set; }

        internal bool TrySuspend()
        {
            if (!Endpoint.IsAlive) return false;
            if (!IsAttached) return true;
            // One-shot connections consumed by the engine should never be restored.
            if (!Endpoint.IsConnected(Wrapped)) return false;
            for (var i = 0; i < References; i++) Endpoint.Disconnect(Wrapped);
            IsAttached = false;
            return TargetIsAlive(Original);
        }

        internal bool TryResume()
        {
            if (IsAttached) return true;
            if (!Endpoint.IsAlive || !TargetIsAlive(Original)) return false;
            Wrapped = Wrap(Original, new Scope(Lifetime, Lifetime.Epoch));
            for (var i = 0; i < References; i++)
            {
                var error = Endpoint.Connect(Wrapped, flags);
                if (error == Error.Ok) continue;
                ModLog.Warn($"恢复提供者 {Lifetime.Assembly.GetName().Name} 的场景树信号 {Endpoint} 失败：{error}");
                if (i == 0) return false;
                References = i;
            }
            IsAttached = true;
            return true;
        }
    }
}
