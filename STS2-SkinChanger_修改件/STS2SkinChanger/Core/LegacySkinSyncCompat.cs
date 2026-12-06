using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;

namespace STS2SkinChanger.Core;

/// <summary>
/// Receive-only wire shell for the retired Skin Changer multiplayer skin sync envelope (ID 254).
/// Older clients still emit this packet toward newer hosts/peers; recognizing the ID only when
/// unclaimed by the game and routing it to a pre-registered no-op handler prevents the game's
/// <c>NetMessageBus</c> from logging warnings/errors without sending, buffering, relaying, or
/// mutating any appearance state.
/// </summary>
internal struct LegacySkinChangerNetMessage : INetMessage
{
    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.VeryDebug;
    public bool ShouldBuffer => false;

    public void Serialize(PacketWriter writer)
    {
    }

    public void Deserialize(PacketReader reader)
    {
    }
}

/// <summary>
/// Manages per-service-instance registration of the receive-only empty handler for legacy
/// <see cref="LegacySkinChangerNetMessage"/> packets across host/client construction, reconnects,
/// and teardown.
/// </summary>
internal static class LegacySkinSyncCompat
{
    internal const int ReservedMessageId = 254;

    private static readonly object Sync = new();
    private static readonly ConditionalWeakTable<INetGameService, ServiceRegistration> Registrations = new();
    private static readonly MessageHandlerDelegate<LegacySkinChangerNetMessage> IgnoreHandler = static (_, _) => { };

    private sealed class ServiceRegistration
    {
        internal bool Registered;
        internal Action<NetErrorInfo>? DisconnectedCallback;
    }

    internal static void EnsureRegistered(INetGameService? service)
    {
        if (service == null)
        {
            return;
        }

        try
        {
            lock (Sync)
            {
                var registration = Registrations.GetOrCreateValue(service);
                if (registration.Registered)
                {
                    return;
                }

                service.RegisterMessageHandler(IgnoreHandler);
                Action<NetErrorInfo> onDisconnected = _ => Unregister(service);
                service.Disconnected += onDisconnected;
                registration.DisconnectedCallback = onDisconnected;
                registration.Registered = true;
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn("注册旧版联机皮肤包兼容空处理器失败：" + exception.GetBaseException().Message);
        }
    }

    internal static void Unregister(INetGameService? service)
    {
        if (service == null)
        {
            return;
        }

        try
        {
            lock (Sync)
            {
                if (!Registrations.TryGetValue(service, out var registration) || !registration.Registered)
                {
                    return;
                }

                registration.Registered = false;
                if (registration.DisconnectedCallback != null)
                {
                    service.Disconnected -= registration.DisconnectedCallback;
                    registration.DisconnectedCallback = null;
                }

                service.UnregisterMessageHandler(IgnoreHandler);
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn("注销旧版联机皮肤包兼容空处理器失败：" + exception.GetBaseException().Message);
        }
    }

    internal static bool IsRegistered(INetGameService? service)
    {
        if (service == null)
        {
            return false;
        }

        lock (Sync)
        {
            return Registrations.TryGetValue(service, out var registration) && registration.Registered;
        }
    }
}

/// <summary>
/// Recognizes the retired reserved message ID (254) only when the game's own message table has
/// not claimed it, keeping native and gameplay-mod message IDs completely untouched.
/// </summary>
[HarmonyPatch(typeof(MessageTypes), nameof(MessageTypes.TryGetMessageType))]
internal static class LegacySkinSyncMessageTypePatch
{
    private static void Postfix(int id, ref Type? type, ref bool __result)
    {
        if (__result || id != LegacySkinSyncCompat.ReservedMessageId)
        {
            return;
        }

        type = typeof(LegacySkinChangerNetMessage);
        __result = true;
    }
}

/// <summary>
/// Registers the receive-only no-op handler on every <see cref="NetHostGameService"/> and
/// <see cref="NetClientGameService"/> as soon as its <c>NetMessageBus</c> is created, before any
/// application message can arrive.
/// </summary>
[HarmonyPatch]
internal static class LegacySkinSyncServiceCtorPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var ctor in typeof(NetHostGameService).GetConstructors(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            yield return ctor;
        }

        foreach (var ctor in typeof(NetClientGameService).GetConstructors(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            yield return ctor;
        }
    }

    private static void Postfix(INetGameService __instance) =>
        LegacySkinSyncCompat.EnsureRegistered(__instance);
}

/// <summary>
/// Re-ensures handler registration before transport activation in case a host/client service
/// instance is reused after a prior disconnect.
/// </summary>
[HarmonyPatch]
internal static class LegacySkinSyncServiceStartPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (AccessTools.Method(typeof(NetHostGameService), nameof(NetHostGameService.StartSteamHost)) is { } steamHost)
        {
            yield return steamHost;
        }

        if (AccessTools.Method(typeof(NetHostGameService), nameof(NetHostGameService.StartENetHost)) is { } enetHost)
        {
            yield return enetHost;
        }

        if (AccessTools.Method(typeof(NetClientGameService), nameof(NetClientGameService.Initialize)) is { } clientInit)
        {
            yield return clientInit;
        }
    }

    private static void Prefix(INetGameService __instance) =>
        LegacySkinSyncCompat.EnsureRegistered(__instance);
}

[HarmonyPatch]
internal static class LegacySkinSyncServiceDisconnectPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (AccessTools.Method(typeof(NetHostGameService), nameof(NetHostGameService.Disconnect)) is { } hostDisconnect)
        {
            yield return hostDisconnect;
        }

        if (AccessTools.Method(typeof(NetClientGameService), nameof(NetClientGameService.Disconnect)) is { } clientDisconnect)
        {
            yield return clientDisconnect;
        }
    }

    private static void Postfix(INetGameService __instance) =>
        LegacySkinSyncCompat.Unregister(__instance);
}
