using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using Api = STS2SkinChanger.Core.SkinPresentationApi;

namespace WhiteCat.Czn;

// The button event and SC's skin-only refresh can arrive in either order.
// A ticket belongs to one visible selection, not to the global profile singleton.
internal static class SelectionVoice
{
    internal sealed class Ticket
    {
        internal object? Owner { get; private set; }
        internal int Generation { get; private set; }
        internal bool Change(object? next)
        {
            if (ReferenceEquals(Owner, next)) return false;
            Owner = next;
            Generation++;
            return true;
        }
    }

    private static readonly ConditionalWeakTable<NCharacterSelectButton, Ticket> Tickets = new();
    [ThreadStatic] private static object? _playing;
    private sealed class SceneOwner { internal object? Last; }
    private static readonly ConditionalWeakTable<object, SceneOwner> Scenes = new();
    private static MethodInfo _play = null!;
    private static FieldInfo _voice = null!;

    internal static void Install(Harmony h, Type runtime)
    {
        _play = AccessTools.Method(runtime, "PlaySelectedVoice", [typeof(NCharacterSelectButton)])
            ?? throw new MissingMethodException("PlaySelectedVoice");
        _voice = AccessTools.Field(runtime, "_voicePlayer") ?? throw new MissingFieldException("_voicePlayer");
        h.Patch(_play, prefix: new HarmonyMethod(typeof(SelectionVoice), nameof(BeforeVoice)));
        h.Patch(AccessTools.Method(runtime, "ApplyScreenSelection"),
            postfix: new HarmonyMethod(typeof(SelectionVoice), nameof(AfterBackground)));
        h.Patch(AccessTools.Method(typeof(NCharacterSelectButton), "Deselect"),
            postfix: new HarmonyMethod(typeof(SelectionVoice), nameof(Cancel)));
    }

    // A scene retiring after its replacement must not stop the new scene's audio.
    // The CznCore delegate target is the skin's player. Leave other listeners alone.
    internal static void InstallSceneGuard(Harmony h, Type interaction) =>
        h.Patch(AccessTools.Method(interaction, "Bind"),
            prefix: new HarmonyMethod(typeof(SelectionVoice), nameof(GuardStop)));

    private static void GuardStop(Control __0, ref Action __2)
    {
        if (__2.Target is not { } player || player.GetType().FullName != "CznCore.Presentation.CharacterSkinVoicePlayerRuntime"
            || !__0.HasMethod("try_interact")) return;
        var owner = Scenes.GetValue(player, _ => new SceneOwner());
        var current = new object();
        owner.Last = current;
        var stop = __2;
        __2 = () => { if (ReferenceEquals(owner.Last, current)) stop(); };
    }

    // Switching to a vanilla/non-CZN option does not publish a CznCore button event.
    internal static void Reconcile(CharacterModel character)
    {
        foreach (var (button, ticket) in Tickets)
            if (ticket.Owner is { } runtime && GodotObject.IsInstanceValid(button) &&
                button.IsSelected && !button.IsRandom && ReferenceEquals(button.Character, character) &&
                !CznPresentationBridge.OwnsSelection(runtime, character))
                Cancel(button);
    }

    private static void Cancel(NCharacterSelectButton __instance)
    {
        if (!Tickets.TryGetValue(__instance, out var ticket) || ticket.Owner is not { } old) return;
        ticket.Change(null);
        Stop(old);
    }

    private static void Stop(object runtime)
    {
        try
        {
            if (_voice.GetValue(runtime) is { } player)
                AccessTools.Method(player.GetType(), "Stop")?.Invoke(player, null);
        }
        catch (Exception ex) { BridgeLog.Warn("Selection voice stop: " + ex.GetBaseException().Message); }
    }

    private static bool BeforeVoice(object __instance, NCharacterSelectButton __0) =>
        ReferenceEquals(_playing, __instance) || !Queue(__instance, __0);

    private static void AfterBackground(object __instance, NCharacterSelectButton __1) => Queue(__instance, __1);

    private static bool Queue(object runtime, NCharacterSelectButton button)
    {
        try
        {
            if (!Api.Ready || !button.IsInsideTree() || !button.IsSelected || button.IsRandom || button.IsLocked) return false;
            if (!CznPresentationBridge.OwnsSelection(runtime, button.Character))
            {
                if (Tickets.TryGetValue(button, out var previous) && ReferenceEquals(previous.Owner, runtime))
                    Cancel(button);
                return false;
            }
            var ticket = Tickets.GetValue(button, key =>
            {
                key.TreeExiting += () => Cancel(key);
                key.VisibilityChanged += () => { if (!key.IsVisibleInTree()) Cancel(key); };
                return new Ticket();
            });
            var old = ticket.Owner;
            if (!ticket.Change(runtime)) return true;
            if (old != null) Stop(old);
            var generation = ticket.Generation;
            // Wait until retiring backgrounds have left the tree and run their Stop callbacks.
            var tree = button.GetTree();
            tree.ProcessFrame += Next;
            void Next()
            {
                tree.ProcessFrame -= Next;
                Callable.From(() =>
                {
                    if (ticket.Generation != generation) return;
                    try
                    {
                        if (!GodotObject.IsInstanceValid(button) || !button.IsVisibleInTree() ||
                            !button.IsSelected || button.IsLocked || button.IsRandom ||
                            !CznPresentationBridge.OwnsSelection(runtime, button.Character))
                        {
                            ticket.Change(null);
                            return;
                        }
                        _playing = runtime;
                        _play.Invoke(runtime, [button]); // keep CznCore variant, voice language and mute policy
                    }
                    catch (Exception ex) { BridgeLog.Warn("Selection voice: " + ex.GetBaseException().Message); }
                    finally { _playing = null; }
                }).CallDeferred();
            }
            return true;
        }
        catch (Exception ex)
        {
            BridgeLog.Warn("Selection voice handoff: " + ex.GetBaseException().Message);
            return false;
        }
    }
}
