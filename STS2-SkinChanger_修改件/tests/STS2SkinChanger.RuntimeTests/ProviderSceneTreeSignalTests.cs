using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using STS2SkinChanger.Core;
using static STS2SkinChanger.Core.ProviderSceneTreeSignals;

internal static class ProviderSceneTreeSignalTests
{
    private static int _unownedDeferrals;

    internal static void Run()
    {
        // The game or another mod can have used these accessors before a provider initializes.
        var addNode = typeof(SceneTree).GetEvent(nameof(SceneTree.NodeAdded))!.GetAddMethod()!;
        RuntimeHelpers.PrepareMethod(addNode.MethodHandle);
        var harmony = new Harmony("sc.test.provider-scene-tree-signals");
        try
        {
            Check(EnsureInstalled(), "Failed to install the production SceneTree hooks.");
            Check(Harmony.GetPatchInfo(addNode)?.Owners.Any(owner => owner.EndsWith(".provider-scene-tree")) == true,
                "Already compiled event accessor must be repatched.");
            harmony.Patch(typeof(Callable).GetMethod(nameof(Callable.CallDeferred)),
                prefix: new HarmonyMethod(typeof(ProviderSceneTreeSignalTests), nameof(InterceptNativeQueue))
                {
                    priority = Priority.Last
                });
            SignalStopsAndRestoresOnce();
            QueuedSetupSurvivesDeselection();
            UnownedDeferralsPassThrough();
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static void SignalStopsAndRestoresOnce()
    {
        var deferred = new Queue<Callable>();
        var lifetime = MakeLifetime(deferred);
        var tree = new TestSignal();
        var decorated = 0;
        var endpointNotifications = 0;
        var decorate = Callable.From(() => { decorated++; });
        var authorCallback = Callable.From(() =>
        {
            endpointNotifications++;
            Enqueue(decorate);
        });
        lifetime.Activate();
        var connection = new Connection(tree, authorCallback, 0, lifetime) { References = 1 };
        Check(tree.Connect(connection.Wrapped, 0) == Error.Ok, "First connection failed.");
        tree.Emit();
        RunCallback(deferred.Dequeue());
        Check(decorated == 1 && endpointNotifications == 1, "First activation did not decorate the new node.");

        // Alias/context holders share one execution lifetime. A repeat activation must keep
        // its epoch and existing subscription while another holder still uses the assembly.
        tree.Emit();
        lifetime.Activate();
        Check(connection.TryResume(), "Still-held connection was lost.");
        RunCallback(deferred.Dequeue());
        Check(decorated == 2 && tree.Connects == 1, "Shared executor lost work or made a second connection.");

        var staleSignal = connection.Wrapped;
        tree.Emit();
        lifetime.Suspend();
        Check(connection.TrySuspend(), "Last holder did not suspend the subscription.");
        tree.Emit();
        Check(endpointNotifications == 3 && deferred.Count == 1, "Deselected provider observed a new node.");

        lifetime.Activate();
        Check(connection.TryResume() && connection.TryResume(), "Reactivation failed.");
        RunCallback(staleSignal);
        RunCallback(deferred.Dequeue());
        Check(decorated == 2 && endpointNotifications == 3 && deferred.Count == 0,
            "Previously queued signal or decoration ran in the new activation.");
        tree.Emit();
        RunCallback(deferred.Dequeue());
        Check(decorated == 3 && endpointNotifications == 4 && tree.Connects == 2 && deferred.Count == 0,
            "Reselecting should install and run exactly one copy of the same subscription.");
    }

    private static void QueuedSetupSurvivesDeselection()
    {
        var deferred = new Queue<Callable>();
        var lifetime = MakeLifetime(deferred);
        var tree = new TestSignal();
        var initializerCalls = 0;
        var decorations = 0;
        var setup = Callable.From(() =>
        {
            var connection = new Connection(tree, Callable.From(() => { decorations++; }), 0, lifetime);
            Check(tree.Connect(connection.Wrapped, 0) == Error.Ok, "Queued setup could not connect.");
        });

        lifetime.Activate();
        using (new ScopeLease(new Scope(lifetime, Epoch: null)))
        {
            initializerCalls++;
            Enqueue(setup);
        }
        lifetime.Suspend();
        RunCallback(deferred.Dequeue());
        tree.Emit();
        Check(tree.Connects == 0 && decorations == 0, "Bootstrap registered a listener while deselected.");
        lifetime.Activate();
        lifetime.ResumeSetup();
        lifetime.ResumeSetup();
        Check(deferred.Count == 1, "Bootstrap was lost or queued twice.");
        RunCallback(deferred.Dequeue());
        tree.Emit();
        Check(initializerCalls == 1 && tree.Connects == 1 && decorations == 1,
            "Delayed setup should resume with one listener and one initializer call.");
    }

    private static void UnownedDeferralsPassThrough()
    {
        var deferred = new Queue<Callable>();
        var lifetime = MakeLifetime(deferred);
        lifetime.Activate();
        _unownedDeferrals = 0;
        var author = Callable.From(() => { });
        Enqueue(author);
        using (new ScopeLease(new Scope(lifetime, Epoch: null)))
        {
            Enqueue(Callable.From(Console.ResetColor));
        }
        Check(_unownedDeferrals == 2 && deferred.Count == 0,
            "Deferrals outside the managed scope or owned by another assembly must pass through.");
    }

    private static Lifetime MakeLifetime(Queue<Callable> queue) =>
        new(typeof(ProviderSceneTreeSignalTests).Assembly, (callback, _) => queue.Enqueue(callback));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Enqueue(Callable callback) => callback.CallDeferred();

    private static bool InterceptNativeQueue()
    {
        _unownedDeferrals++;
        return false;
    }

    private static unsafe void RunCallback(Callable callback) =>
        callback.Trampoline(callback.Delegate, default, out _);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TestSignal : ISignalEndpoint
    {
        private readonly List<Callable> _callbacks = [];
        public int Connects { get; private set; }
        public bool IsAlive => true;
        public bool IsConnected(Callable callback) =>
            _callbacks.Any(listener => Equals(listener.Delegate, callback.Delegate));

        public Error Connect(Callable callback, uint flags)
        {
            if (IsConnected(callback)) return Error.InvalidParameter;
            Connects++;
            _callbacks.Add(callback);
            return Error.Ok;
        }

        public void Disconnect(Callable callback) =>
            _callbacks.RemoveAll(listener => Equals(listener.Delegate, callback.Delegate));

        public void Emit()
        {
            foreach (var callback in _callbacks.ToArray()) RunCallback(callback);
        }
    }
}
