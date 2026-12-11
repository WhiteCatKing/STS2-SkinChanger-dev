using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

[EditorBrowsable(EditorBrowsableState.Never)]
public class RestSiteRunStateMaskProxy : DispatchProxy
{
    private IRunState? _inner;
    private IReadOnlyList<Player>? _maskedPlayers;

    internal void Initialize(IRunState inner, IReadOnlyList<Player> maskedPlayers)
    {
        _inner = inner;
        _maskedPlayers = maskedPlayers;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod == null || _inner == null)
        {
            return null;
        }

        if (targetMethod.Name == "get_Players" && (args == null || args.Length == 0))
        {
            return _maskedPlayers;
        }

        return targetMethod.Invoke(_inner, args);
    }
}

internal static class RoomPlayerAppearance
{
    private static readonly FieldInfo? RestSiteRunStateField =
        AccessTools.Field(typeof(NRestSiteRoom), "_runState");
    private static readonly FieldInfo? RunStatePlayersField =
        AccessTools.Field(typeof(RunState), "_players");
    private static readonly FieldInfo? FakeMerchantPlayersField =
        AccessTools.Field(typeof(NFakeMerchant), "_players");
    private static readonly FieldInfo? FakeMerchantCharacterContainerField =
        AccessTools.Field(typeof(NFakeMerchant), "_characterContainer");
    private static readonly ConditionalWeakTable<NFakeMerchant, Dictionary<ulong, WeakReference<NCreatureVisuals>>> FakeMerchantVisualLedger = new();

    internal static List<Player>? GetFakeMerchantPlayers(NFakeMerchant? room) =>
        room == null ? null : FakeMerchantPlayersField?.GetValue(room) as List<Player>;

    internal static Control? GetFakeMerchantCharacterContainer(NFakeMerchant? room)
    {
        if (room == null || !GodotObject.IsInstanceValid(room))
        {
            return null;
        }

        if (FakeMerchantCharacterContainerField?.GetValue(room) is Control container &&
            GodotObject.IsInstanceValid(container))
        {
            return container;
        }

        return room.GetNodeOrNull<Control>("%CharacterContainer");
    }

    internal static void RecordFakeMerchantPlayerVisual(
        NFakeMerchant room,
        ulong playerNetId,
        NCreatureVisuals visual)
    {
        if (!GodotObject.IsInstanceValid(room) || !GodotObject.IsInstanceValid(visual))
        {
            return;
        }

        lock (FakeMerchantVisualLedger)
        {
            var map = FakeMerchantVisualLedger.GetOrCreateValue(room);
            map[playerNetId] = new WeakReference<NCreatureVisuals>(visual);
        }
    }

    internal static void ClearFakeMerchantVisualLedgerForTests(NFakeMerchant room)
    {
        lock (FakeMerchantVisualLedger)
        {
            FakeMerchantVisualLedger.Remove(room);
        }
    }

    internal static Node2D? GetVisual(Player player) =>
        NRestSiteRoom.Instance?.GetCharacterForPlayer(player) is { } restCharacter
            ? restCharacter
            : GetFakeMerchantVisual(NEventRoom.Instance?.CustomEventNode as NFakeMerchant, player);

    internal static bool TryGetRestSitePlayers(
        NRestSiteRoom? room,
        out IReadOnlyList<Player> players)
    {
        players = Array.Empty<Player>();
        if (room == null || !GodotObject.IsInstanceValid(room))
        {
            return false;
        }

        if (RestSiteRunStateField?.GetValue(room) is IRunState roomRunState &&
            roomRunState.Players is { Count: > 0 } roomPlayers)
        {
            players = roomPlayers;
            return true;
        }

        if (CharacterAppearanceRuntime.TryGetRunState(NRun.Instance, out var runState) &&
            runState.Players is { Count: > 0 } runPlayers)
        {
            players = runPlayers;
            return true;
        }

        return false;
    }

    internal static IEnumerable<(Player Player, Node2D Visual)> EnumerateSelectableRoomPlayerVisuals(
        Player? localPlayer)
    {
        if (NRestSiteRoom.Instance is { } restRoom && GodotObject.IsInstanceValid(restRoom))
        {
            if (localPlayer != null &&
                restRoom.GetCharacterForPlayer(localPlayer) is { } localRestCharacter &&
                GodotObject.IsInstanceValid(localRestCharacter))
            {
                yield return (localPlayer, localRestCharacter);
            }

            if (!TryGetRestSitePlayers(restRoom, out var restPlayers) ||
                restPlayers.Count <= 1 ||
                MultiplayerMerchantPlayerVisualIsolationPatch.RequiresNativeCharacterCreation(restPlayers))
            {
                yield break;
            }

            var seenNetIds = new HashSet<ulong>();
            foreach (var player in restPlayers)
            {
                if (player == null || !seenNetIds.Add(player.NetId))
                {
                    yield break;
                }
            }

            foreach (var candidate in restPlayers)
            {
                if ((localPlayer != null && candidate.NetId == localPlayer.NetId) ||
                    !MultiplayerSkinSync.UsesLocalFallbackControls(candidate))
                {
                    continue;
                }

                var restCharacter = restRoom.GetCharacterForPlayer(candidate);
                if (restCharacter == null ||
                    !GodotObject.IsInstanceValid(restCharacter) ||
                    (restCharacter.Player != null && restCharacter.Player.NetId != candidate.NetId))
                {
                    continue;
                }

                yield return (candidate, restCharacter);
            }

            yield break;
        }

        if (NEventRoom.Instance?.CustomEventNode is NFakeMerchant fakeRoom &&
            GodotObject.IsInstanceValid(fakeRoom))
        {
            if (localPlayer != null &&
                GetFakeMerchantVisual(fakeRoom, localPlayer) is { } localFakeVisual &&
                GodotObject.IsInstanceValid(localFakeVisual))
            {
                yield return (localPlayer, localFakeVisual);
            }

            var fmPlayers = GetFakeMerchantPlayers(fakeRoom);
            if (!UsesPerSeatFakeMerchantIsolation(fmPlayers))
            {
                yield break;
            }

            foreach (var candidate in fmPlayers)
            {
                if (candidate == null ||
                    (localPlayer != null && candidate.NetId == localPlayer.NetId) ||
                    !MultiplayerSkinSync.UsesLocalFallbackControls(candidate))
                {
                    continue;
                }

                if (TryResolveTrustedFakeMerchantSlot(
                        fakeRoom,
                        candidate,
                        out var fmVisual,
                        out _,
                        out _,
                        out _,
                        out _) &&
                    fmVisual != null &&
                    GodotObject.IsInstanceValid(fmVisual))
                {
                    yield return (candidate, fmVisual);
                }
            }
        }
    }

    internal static bool UsesPerSeatFakeMerchantIsolation([NotNullWhen(true)] List<Player>? players) =>
        players is { Count: > 1 } &&
        !MultiplayerMerchantPlayerVisualIsolationPatch.RequiresNativeCharacterCreation(players);

    // The native loop inserts the local player first, then moves each visual to index zero.
    internal static NCreatureVisuals? GetFakeMerchantVisual(NFakeMerchant? room, Player? player = null)
    {
        if (room == null)
        {
            return null;
        }

        var players = GetFakeMerchantPlayers(room);
        if (UsesPerSeatFakeMerchantIsolation(players))
        {
            return player != null &&
                   TryResolveTrustedFakeMerchantSlot(room, player, out var visual, out _, out _, out _, out _)
                ? visual
                : null;
        }

        if (player != null &&
            players is { Count: > 1 } &&
            players[0] != null &&
            players[0].NetId != player.NetId)
        {
            return null;
        }

        return GetFakeMerchantCharacterContainer(room)?.GetChildren()
            .OfType<NCreatureVisuals>()
            .LastOrDefault(GodotObject.IsInstanceValid);
    }

    internal static NCreatureVisuals CreateFakeMerchantPlayerVisualForRoom(
        Player player,
        NFakeMerchant room)
    {
        var players = GetFakeMerchantPlayers(room);
        if (!UsesPerSeatFakeMerchantIsolation(players))
        {
            // Single-player and custom third-party CharacterModel rooms keep the untouched HEAD path,
            // adding only verified local-player controlled-replay authorization around CreateVisuals.
            using (MultiplayerSkinSync.BeginVerifiedLocalPlayerControlledReplayScope(player))
            {
                return player.Character.CreateVisuals();
            }
        }

        var visual = CreateMultiplayerFakeMerchantPlayerVisual(player);
        RecordFakeMerchantPlayerVisual(room, player.NetId, visual);
        using (MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character))
        {
            var groupId = ContextualSkinControls.FindGroup(player.Character.Id.Entry, player.Character.GetType().Name)?.Id ?? string.Empty;
            ModLog.Info(
                $"[假商人席位] 冷进房建视觉：netId={player.NetId}, char={player.Character.Id.Entry}, provider={SkinService.GetDisplayedSelection(groupId)}。");
        }
        return visual;
    }

    internal static NCreatureVisuals CreateMultiplayerFakeMerchantPlayerVisual(Player player)
    {
        var scenePath = ContextualSkinControls.CanonicalScenePath(
            "creature_visuals/" + player.Character.Id.Entry.ToLowerInvariant());
        using var boundary = CombatAppearanceBoundary.Begin(
            () => MultiplayerSkinSync.BeginPlayerRuntimeScope(player, scenePath));

        NCreatureVisuals original;
        using (var sceneLease = RemoteRoomSceneLease.Begin(player, scenePath, "假商人角色"))
        using (ContextualSkinControls.BeginSuppressCharacterVisualResultPatch())
        {
            original = player.Character.CreateVisuals() ??
                       throw new InvalidOperationException("The current character did not create room visuals.");
            RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded(original, scenePath, sceneLease);
        }

        return ContextualSkinControls.ApplyScopedCharacterModelVisual(player, original);
    }

    internal static bool TryResolveTrustedFakeMerchantSlot(
        NFakeMerchant room,
        Player player,
        out NCreatureVisuals? visual,
        out int slotIndex,
        out List<Player>? players,
        out List<NCreatureVisuals>? visuals,
        out string? failureReason)
    {
        visual = null;
        slotIndex = -1;
        players = null;
        visuals = null;
        failureReason = null;

        if (!GodotObject.IsInstanceValid(room) || player == null)
        {
            failureReason = "invalid_room_or_player";
            return false;
        }

        players = GetFakeMerchantPlayers(room);
        var container = GetFakeMerchantCharacterContainer(room);
        if (players == null || players.Count == 0 || container == null)
        {
            failureReason = "missing_room_lists";
            return false;
        }

        visuals = container.GetChildren()
            .OfType<NCreatureVisuals>()
            .Where(GodotObject.IsInstanceValid)
            .ToList();
        if (visuals.Count != players.Count)
        {
            failureReason = "count_mismatch";
            return false;
        }

        var seenNetIds = new HashSet<ulong>();
        var duplicateNetId = false;
        for (var i = 0; i < players.Count; i++)
        {
            var candidate = players[i];
            if (candidate == null)
            {
                failureReason = "null_player_slot";
                return false;
            }

            if (!seenNetIds.Add(candidate.NetId))
            {
                duplicateNetId = true;
            }

            if (candidate.NetId == player.NetId)
            {
                slotIndex = i;
            }
        }

        if (duplicateNetId)
        {
            failureReason = "duplicate_netid";
            return false;
        }

        if (slotIndex < 0 || slotIndex >= players.Count)
        {
            failureReason = "missing_netid";
            return false;
        }

        var reverseIndex = visuals.Count - 1 - slotIndex;
        var indexedVisual = visuals[reverseIndex];

        NCreatureVisuals? recordedVisual = null;
        var hasLedgerEntry = false;
        lock (FakeMerchantVisualLedger)
        {
            if (FakeMerchantVisualLedger.TryGetValue(room, out var map) &&
                map.TryGetValue(player.NetId, out var weak))
            {
                hasLedgerEntry = weak.TryGetTarget(out recordedVisual) && GodotObject.IsInstanceValid(recordedVisual);
            }
        }

        if (players.Count == 1 && !MultiplayerMerchantPlayerVisualIsolationPatch.RequiresNativeCharacterCreation(players))
        {
            if (hasLedgerEntry && !ReferenceEquals(recordedVisual, indexedVisual))
            {
                failureReason = "provenance_mismatch";
                return false;
            }

            visual = indexedVisual;
            return true;
        }

        if (!hasLedgerEntry || recordedVisual == null)
        {
            failureReason = "missing_ledger";
            return false;
        }

        if (!ReferenceEquals(recordedVisual.GetParent(), container))
        {
            failureReason = "parent_mismatch";
            return false;
        }

        if (!ReferenceEquals(recordedVisual, indexedVisual))
        {
            failureReason = "provenance_mismatch";
            return false;
        }

        visual = recordedVisual;
        return true;
    }

    internal static bool IsVerifiedFakeMerchantVisual(
        NFakeMerchant room,
        Player player,
        NCreatureVisuals visual) =>
        visual != null &&
        GodotObject.IsInstanceValid(visual) &&
        TryResolveTrustedFakeMerchantSlot(room, player, out var resolved, out _, out _, out _, out _) &&
        ReferenceEquals(resolved, visual);

    private static void LogFakeMerchantPairingFallback(
        string stage,
        ulong playerNetId,
        string? reason,
        int playerCount,
        int visualCount)
    {
        var message = reason switch
        {
            "missing_ledger" => $"[假商人席位] 创建记录缺失（{stage}）：netId={playerNetId}, players={playerCount}, visuals={visualCount}，保留现有视觉。",
            "provenance_mismatch" or "parent_mismatch" => $"[假商人席位] 已记录节点换位（{stage}）：reason={reason}, netId={playerNetId}, players={playerCount}, visuals={visualCount}，保留现有视觉。",
            _ => $"[假商人席位] 配对退让（{stage}）：reason={reason}, netId={playerNetId}, players={playerCount}, visuals={visualCount}，保留现有视觉。"
        };
        ModLog.Warn(message);
    }

    internal static Control GetBounds(Node2D visual) => visual is NRestSiteCharacter rest
        ? rest.Hitbox
        : ((NCreatureVisuals)visual).Bounds;

    internal static Node2D Refresh(Player player, Node2D previous) =>
        previous is NRestSiteCharacter rest
            ? RefreshRestSite(player, rest)
            : RefreshFakeMerchant(player, (NCreatureVisuals)previous);

    internal static void DecorateFakeMerchantPlayer(Player player, NCreatureVisuals visual)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var group = ContextualSkinControls.FindGroup(player.Character.Id.Entry, player.Character.GetType().Name);
        if (group == null) return;
        var provider = SkinService.GetSelectedRuntimeProvider(group.Id);
        if (provider is not ("RedHoodIronclad" or "RedHoodNecrobinder")) return;
        var assembly = ManagedSkinModLoader.GetActiveProviderAssembly(provider);
        // Red Hood supplies a merchant pose from its scene decorator. The fake event uses
        // the battle presentation type, so hand that same decorator the authored shop path.
        var mod = assembly?.GetType("RedHoodNecrobinder.Mod");
        if (mod != null)
            AccessTools.DeclaredMethod(mod, "Decorate", [typeof(Node), typeof(string)])
                ?.Invoke(null, [visual, player.Character.MerchantAnimPath]);
    }

    internal static void ReplayFakeMerchantRoomBehaviorsForAllPlayers(NFakeMerchant room)
    {
        var players = GetFakeMerchantPlayers(room);
        if (!UsesPerSeatFakeMerchantIsolation(players))
        {
            var characterProviderId = MerchantRuntimeAppearance.GetSelectedLocalCharacterProvider();
            if (!string.IsNullOrEmpty(characterProviderId))
            {
                ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviors(room, characterProviderId);
            }

            if (CharacterAppearanceRuntime.GetLocalPlayer() is { } localPlayer &&
                GetFakeMerchantVisual(room) is { } localVisual)
            {
                DecorateFakeMerchantPlayer(localPlayer, localVisual);
            }

            return;
        }

        foreach (var player in players.ToArray())
        {
            if (player == null)
            {
                continue;
            }

            if (!TryResolveTrustedFakeMerchantSlot(
                    room,
                    player,
                    out var visual,
                    out var slotIndex,
                    out var currentPlayers,
                    out var currentVisuals,
                    out var reason) ||
                visual == null ||
                currentPlayers == null)
            {
                LogFakeMerchantPairingFallback(
                    "冷进重放",
                    player.NetId,
                    reason,
                    currentPlayers?.Count ?? players.Count,
                    currentVisuals?.Count ?? -1);
                continue;
            }

            DecorateFakeMerchantPlayer(player, visual);
            ReplayFakeMerchantRoomBehaviorForPlayer(room, player, visual, slotIndex, currentPlayers);
        }
    }

    private static bool IsBlueWitchProvider(string? providerId, string? behaviorId)
    {
        if (string.Equals(behaviorId, BlueWitchHandCompat.FullProvider, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(providerId) &&
            ManagedSkinModLoader.GetActiveProviderAssembly(providerId)?.GetName().Name is { } asmName &&
            string.Equals(asmName, BlueWitchHandCompat.FullProvider, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    internal static void ReplayFakeMerchantRoomBehaviorForPlayer(
        NFakeMerchant room,
        Player player,
        NCreatureVisuals visual,
        int slotIndex,
        List<Player> players)
    {
        if (player == null || !GodotObject.IsInstanceValid(visual))
        {
            return;
        }

        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var group = ContextualSkinControls.FindGroup(player.Character.Id.Entry, player.Character.GetType().Name);
        var providerId = group == null ? null : SkinService.GetSelectedCreatureRuntimeProvider(group.Id);
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        var behaviorId = ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
        if (slotIndex > 0 && IsBlueWitchProvider(providerId, behaviorId))
        {
            ModLog.Info(
                $"[假商人席位] 兼容回放 slot={slotIndex} provider={behaviorId} action=local_only_skipped");
            return;
        }

        if (TomJerryOstyCompat.MatchesProvider(behaviorId) && players.Count > 1 &&
            slotIndex >= 0 && slotIndex < players.Count)
        {
            var savedPlayers = players.ToArray();
            var sentinel = TomJerryOstyCompat.CreateNonMatchingSentinelPlayer(player.Character);
            try
            {
                for (var i = 0; i < players.Count; i++)
                {
                    if (i != slotIndex)
                    {
                        players[i] = sentinel;
                    }
                }

                ModLog.Info(
                    $"[假商人席位] 兼容回放 slot={slotIndex} provider={behaviorId} action=sentinel_masked");
                ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget(room, visual, providerId);
            }
            finally
            {
                players.Clear();
                players.AddRange(savedPlayers);
            }

            return;
        }

        ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget(room, visual, providerId);
    }

    internal static bool TryRefreshFakeMerchantPlayer(
        NFakeMerchant room,
        Player player,
        out NCreatureVisuals? refreshed)
    {
        refreshed = null;
        if (!TryResolveTrustedFakeMerchantSlot(
                room,
                player,
                out var previous,
                out _,
                out var players,
                out var visuals,
                out var reason) ||
            previous == null)
        {
            LogFakeMerchantPairingFallback(
                "热刷",
                player.NetId,
                reason,
                players?.Count ?? 0,
                visuals?.Count ?? 0);
            return false;
        }

        try
        {
            var result = RefreshFakeMerchant(player, previous);
            if (!GodotObject.IsInstanceValid(result) || ReferenceEquals(result, previous))
            {
                return false;
            }

            refreshed = result;
            return true;
        }
        catch (Exception error)
        {
            ModLog.Warn($"[假商人席位] 热刷席位 netId={player.NetId} 失败，保留原有节点：{error.GetBaseException().Message}");
            return false;
        }
    }

    private static NFakeMerchant? FindFakeMerchantRoomForNode(Node node)
    {
        if (NEventRoom.Instance?.CustomEventNode is NFakeMerchant liveRoom &&
            GodotObject.IsInstanceValid(liveRoom))
        {
            return liveRoom;
        }

        for (Node? current = node.GetParent(); current != null; current = current.GetParent())
        {
            if (current is NFakeMerchant room && GodotObject.IsInstanceValid(room))
            {
                return room;
            }
        }

        return null;
    }

    internal static NCreatureVisuals RefreshFakeMerchant(Player player, NCreatureVisuals previous)
    {
        if (player == null || !GodotObject.IsInstanceValid(previous))
        {
            return previous;
        }

        var room = FindFakeMerchantRoomForNode(previous);
        var players = GetFakeMerchantPlayers(room);
        if (!UsesPerSeatFakeMerchantIsolation(players))
        {
            // Single-player and custom third-party CharacterModel rooms preserve HEAD Replace semantics
            // (copies only Position/Visible/Modulate, preserving new skin Scale) without touching the ledger,
            // adding only verified local-player controlled-replay authorization around CreateVisuals.
            NCreatureVisuals legacyReplacement;
            using (MultiplayerSkinSync.BeginVerifiedLocalPlayerControlledReplayScope(player))
            {
                legacyReplacement = player.Character.CreateVisuals() ??
                    throw new InvalidOperationException("The current character did not create room visuals.");
            }

            Replace(previous, legacyReplacement);
            if (legacyReplacement.SpineBody is { } legacySpine)
            {
                var animation = legacySpine.HasAnimation("relaxed_loop") ? "relaxed_loop" : "idle_loop";
                if (legacySpine.HasAnimation(animation))
                {
                    legacyReplacement.SpineAnimation.SetAnimation(animation);
                    using var track = legacyReplacement.SpineAnimation.GetCurrentTrack();
                    track?.SetLoop(true);
                }
            }

            DecorateFakeMerchantPlayer(player, legacyReplacement);
            LjhcxSkinCompat.RefreshFakeMerchantVisual(player, legacyReplacement);
            return legacyReplacement;
        }

        if (room == null)
        {
            LogFakeMerchantPairingFallback("热刷", player.NetId, "missing_room_lists", players?.Count ?? 0, -1);
            return previous;
        }

        if (!TryResolveTrustedFakeMerchantSlot(
                room,
                player,
                out var trustedPrevious,
                out var slotIndex,
                out var verifiedPlayers,
                out var currentVisuals,
                out var reason) ||
            !ReferenceEquals(trustedPrevious, previous))
        {
            var effectiveReason = reason ?? "provenance_mismatch";
            LogFakeMerchantPairingFallback(
                "热刷",
                player.NetId,
                effectiveReason,
                verifiedPlayers?.Count ?? 0,
                currentVisuals?.Count ?? 0);
            return previous;
        }

        NCreatureVisuals replacement;
        try
        {
            replacement = CreateMultiplayerFakeMerchantPlayerVisual(player);
        }
        catch (Exception error)
        {
            ModLog.Warn($"[假商人席位] 热刷建模失败，保留旧节点：netId={player.NetId} error={error.GetBaseException().Message}");
            return previous;
        }

        if (replacement == null || !GodotObject.IsInstanceValid(replacement))
        {
            return previous;
        }

        if (CombatAppearanceBoundary.IsFallback(replacement))
        {
            ModLog.Warn($"[假商人席位] 热刷外观降级，回收候选节点并保留旧节点：netId={player.NetId}。");
            CombatAppearanceBoundary.ReleaseNode(replacement);
            return previous;
        }

        var parent = previous.GetParent();
        if (parent == null || !GodotObject.IsInstanceValid(parent))
        {
            CombatAppearanceBoundary.ReleaseNode(replacement);
            return previous;
        }

        var oldIndex = previous.GetIndex();
        ManagedSkinModLoader.RestoreUnselectedNodeReadyBehaviors(previous, []);
        ReplaceFakeMerchantNode(previous, replacement);
        RecordFakeMerchantPlayerVisual(room, player.NetId, replacement);

        if (replacement.SpineBody is { } spine)
        {
            var animation = spine.HasAnimation("relaxed_loop") ? "relaxed_loop" : "idle_loop";
            if (spine.HasAnimation(animation))
            {
                replacement.SpineAnimation.SetAnimation(animation);
                using var track = replacement.SpineAnimation.GetCurrentTrack();
                track?.SetLoop(true);
            }
        }

        DecorateFakeMerchantPlayer(player, replacement);
        if (verifiedPlayers != null)
        {
            ReplayFakeMerchantRoomBehaviorForPlayer(room, player, replacement, slotIndex, verifiedPlayers);
        }

        LjhcxSkinCompat.RefreshFakeMerchantVisual(player, replacement);
        ModLog.Info(
            $"[假商人席位] 热刷席位：slot={slotIndex}, netId={player.NetId}, oldIndex={oldIndex}, newIndex={replacement.GetIndex()}。");
        return replacement;
    }

    private static void ReplaceFakeMerchantNode(NCreatureVisuals previous, NCreatureVisuals replacement)
    {
        var parent = previous.GetParent();
        var index = previous.GetIndex();
        replacement.Position = previous.Position;
        replacement.Scale = previous.Scale;
        replacement.Visible = previous.Visible;
        replacement.Modulate = previous.Modulate;
        replacement.SelfModulate = previous.SelfModulate;
        replacement.ZIndex = previous.ZIndex;
        replacement.ZAsRelative = previous.ZAsRelative;
        parent.AddChild(replacement);
        parent.MoveChild(replacement, index);
        parent.RemoveChild(previous);
        previous.QueueFree();
    }

    internal static void ReplayRestSiteRoomBehaviorForPlayer(
        NRestSiteRoom room,
        Player player,
        NRestSiteCharacter replacement)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var group = ContextualSkinControls.FindGroup(player.Character.Id.Entry, player.Character.GetType().Name);
        var providerId = group == null ? null : SkinService.GetSelectedFullRuntimeProvider(group.Id);
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        ResolvedCompanionSelection? resolvedCompanion = player.Character is Necrobinder
            ? MultiplayerSkinSync.ResolveCompanionSelection(player, "osty", creature: null)
            : null;
        CanvasItem? preOstyNode = null;
        var hasPreOsty = false;
        var preOstyVisible = false;
        Color preOstyModulate = default;
        Color preOstySelfModulate = default;
        if (resolvedCompanion != null)
        {
            TryCaptureRestOstyState(replacement, out preOstyNode, out hasPreOsty, out preOstyVisible, out preOstyModulate, out preOstySelfModulate);
        }

        using var companionSelectionScope = resolvedCompanion.HasValue && MultiplayerSkinSync.IsTeammatePlayer(player)
            ? MultiplayerSkinSync.BeginCompanionGroupSelectionOverride("osty", resolvedCompanion.Value.ResourceOptionId)
            : null;
        using var companionConfigScope = resolvedCompanion.HasValue
            ? ProjectSlotCompanionConfigForReplay(player, resolvedCompanion.Value)
            : null;

        var behaviorId = ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
        var fallbackSlotIndex = room.Characters?.IndexOf(replacement) ?? -1;
        using var runStateMask = MaskRunStatePlayersForSlot(room, player, fallbackSlotIndex);

        var characters = room.Characters;
        var anims = room.characterAnims;
        List<NRestSiteCharacter>? savedCharacters = null;
        List<NRestSiteCharacter>? savedAnims = null;
        if (!TomJerryOstyCompat.MatchesProvider(behaviorId))
        {
            if (characters != null && characters.Count > 1)
            {
                savedCharacters = [.. characters];
                characters.Clear();
                characters.Add(replacement);
            }

            if (anims != null && anims.Count > 1)
            {
                savedAnims = [.. anims];
                anims.Clear();
                anims.Add(replacement);
            }
        }

        try
        {
            ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget(room, replacement, providerId);
        }
        finally
        {
            if (savedCharacters != null && characters != null)
            {
                characters.Clear();
                foreach (var entry in savedCharacters)
                {
                    characters.Add(entry);
                }
            }

            if (savedAnims != null && anims != null)
            {
                anims.Clear();
                foreach (var entry in savedAnims)
                {
                    anims.Add(entry);
                }
            }

            if (resolvedCompanion != null && TomJerryOstyCompat.ResolveRestSiteSelection(player) == null)
            {
                var removedAuthorTom = TomJerryOstyCompat.RemoveAuthorRestTomActors(replacement);
                if (hasPreOsty && preOstyNode != null)
                {
                    TryRestoreRestOstyStateIfChanged(
                        preOstyNode,
                        forceRestore: removedAuthorTom,
                        preOstyVisible,
                        preOstyModulate,
                        preOstySelfModulate);
                }
            }
        }
    }

    private static IDisposable? ProjectSlotCompanionConfigForReplay(
        Player player,
        ResolvedCompanionSelection resolved)
    {
        if (!MultiplayerSkinSync.IsTeammatePlayer(player) || SkinService.Config is not { } config)
        {
            return null;
        }

        var prevDecoupled = config.CompanionSelectionDecoupled;
        var prevImpostor = config.CompanionImpostorSkinId;
        var prevVariant = config.CompanionProviderVariantId;
        var prevRandom = config.CompanionRandomEnabled;
        var hasPrevBody = config.Selections.TryGetValue("necrobinder", out var prevBody);
        var hasPrevOsty = config.Selections.TryGetValue("osty", out var prevOsty);

        config.CompanionRandomEnabled = false;
        config.Selections["necrobinder"] = resolved.OwnerEffectiveSelection;
        switch (resolved.Mode)
        {
            case CompanionSelectionMode.FollowOwner:
                config.CompanionSelectionDecoupled = false;
                config.CompanionImpostorSkinId = null;
                config.CompanionProviderVariantId = null;
                config.Selections["osty"] = resolved.ResourceOptionId;
                break;

            case CompanionSelectionMode.GameDefault:
                config.CompanionSelectionDecoupled = true;
                config.CompanionImpostorSkinId = null;
                config.CompanionProviderVariantId = null;
                config.Selections["osty"] = SkinCatalog.BaseOptionId;
                break;

            case CompanionSelectionMode.ProviderVariant:
                config.CompanionSelectionDecoupled = true;
                config.CompanionImpostorSkinId = null;
                config.CompanionProviderVariantId = resolved.ProviderVariantSkinId;
                config.Selections["osty"] = SkinCatalog.BaseOptionId;
                break;

            case CompanionSelectionMode.IndependentMod:
                config.CompanionSelectionDecoupled = true;
                config.CompanionImpostorSkinId = resolved.IndependentModSkinId;
                config.CompanionProviderVariantId = null;
                config.Selections["osty"] = SkinCatalog.BaseOptionId;
                break;

            case CompanionSelectionMode.IndependentOption:
                config.CompanionSelectionDecoupled = true;
                config.CompanionImpostorSkinId = null;
                config.CompanionProviderVariantId = null;
                config.Selections["osty"] = resolved.ResourceOptionId;
                break;
        }

        return new RestoreAction(() =>
        {
            config.CompanionSelectionDecoupled = prevDecoupled;
            config.CompanionImpostorSkinId = prevImpostor;
            config.CompanionProviderVariantId = prevVariant;
            config.CompanionRandomEnabled = prevRandom;
            if (hasPrevBody) config.Selections["necrobinder"] = prevBody!;
            else config.Selections.Remove("necrobinder");
            if (hasPrevOsty) config.Selections["osty"] = prevOsty!;
            else config.Selections.Remove("osty");
        });
    }

    private static void TryCaptureRestOstyState(
        NRestSiteCharacter replacement,
        out CanvasItem? ostyNode,
        out bool hasOsty,
        out bool visible,
        out Color modulate,
        out Color selfModulate)
    {
        ostyNode = null;
        hasOsty = false;
        visible = false;
        modulate = default;
        selfModulate = default;
        try
        {
            if (!GodotObject.IsInstanceValid(replacement) ||
                replacement.GetParent() == null ||
                replacement.GetNodeOrNull<CanvasItem>("Osty") is not { } osty ||
                !GodotObject.IsInstanceValid(osty))
            {
                return;
            }

            ostyNode = osty;
            visible = osty.Visible;
            modulate = osty.Modulate;
            selfModulate = osty.SelfModulate;
            hasOsty = true;
        }
        catch
        {
            // Headless unit tests without Godot node shims do not instantiate real scene children.
        }
    }

    private static void TryRestoreRestOstyStateIfChanged(
        CanvasItem ostyNode,
        bool forceRestore,
        bool savedVisible,
        Color savedModulate,
        Color savedSelfModulate)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(ostyNode))
            {
                return;
            }

            if (forceRestore ||
                ostyNode.Modulate != savedModulate ||
                ostyNode.SelfModulate != savedSelfModulate ||
                ostyNode.Visible != savedVisible)
            {
                ostyNode.Modulate = savedModulate;
                ostyNode.SelfModulate = savedSelfModulate;
                ostyNode.Visible = savedVisible;
            }
        }
        catch
        {
            // Ignore in headless unit tests where CanvasItem properties are unpatched.
        }
    }

    internal static int ResolveRestSiteSlotIndex(NRestSiteRoom room, Player player, int fallbackIndex)
    {
        if (RestSiteRunStateField?.GetValue(room) is IRunState runState && runState.Players is { Count: > 0 } players)
        {
            for (var i = 0; i < players.Count; i++)
            {
                if (ReferenceEquals(players[i], player) || players[i].NetId == player.NetId)
                {
                    return i;
                }
            }
        }

        return fallbackIndex;
    }

    /// <summary>
    /// Masks <c>NRestSiteRoom._runState.Players</c> during targeted room-ready replay while
    /// preserving the true slot index so callbacks that look up <c>_runState.Players</c> and
    /// <c>BgContainer/Character_&lt;i+1&gt;</c> (such as TomAndJerry) skip every other player's slot.
    /// </summary>
    private static IDisposable? MaskRunStatePlayersForSlot(
        NRestSiteRoom room,
        Player player,
        int fallbackSlotIndex)
    {
        if (RestSiteRunStateField?.GetValue(room) is not IRunState runState ||
            runState.Players is not { Count: > 1 } players)
        {
            return null;
        }

        var slotIndex = ResolveRestSiteSlotIndex(room, player, fallbackSlotIndex);
        if (slotIndex < 0 || slotIndex >= players.Count)
        {
            return null;
        }

        var sentinel = TomJerryOstyCompat.CreateNonMatchingSentinelPlayer(player.Character);
        if (runState is RunState concreteRunState &&
            RunStatePlayersField?.GetValue(concreteRunState) is List<Player> mutablePlayers &&
            mutablePlayers.Count == players.Count)
        {
            var saved = mutablePlayers.ToArray();
            for (var i = 0; i < mutablePlayers.Count; i++)
            {
                if (i != slotIndex)
                {
                    mutablePlayers[i] = sentinel;
                }
            }

            return new RestoreAction(() =>
            {
                mutablePlayers.Clear();
                mutablePlayers.AddRange(saved);
            });
        }

        var masked = new List<Player>(players.Count);
        for (var i = 0; i < players.Count; i++)
        {
            masked.Add(i == slotIndex ? players[i] : sentinel);
        }

        var proxy = DispatchProxy.Create<IRunState, RestSiteRunStateMaskProxy>();
        ((RestSiteRunStateMaskProxy)(object)proxy).Initialize(runState, masked);
        RestSiteRunStateField.SetValue(room, proxy);
        return new RestoreAction(() => RestSiteRunStateField.SetValue(room, runState));
    }

    private sealed class RestoreAction(Action restore) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            restore();
        }
    }

    private static NRestSiteCharacter RefreshRestSite(Player player, NRestSiteCharacter previous)
    {
        var room = NRestSiteRoom.Instance!;
        var index = room.Characters.IndexOf(previous);
        var animationIndex = room.characterAnims.IndexOf(previous);
        if (index < 0 || animationIndex < 0)
        {
            return previous;
        }

        var slotIndex = ResolveRestSiteSlotIndex(room, player, index);
        var replacement = NRestSiteCharacter.Create(player, index);
        room.Characters[index] = replacement;
        room.characterAnims[animationIndex] = replacement;
        ManagedSkinModLoader.RestoreUnselectedNodeReadyBehaviors(previous, []);
        TomJerryOstyCompat.CleanupRestSiteSlotActors(previous.GetParent(), slotIndex);
        Replace(previous, replacement);
        if (index % 2 == 1) replacement.FlipX();
        ReplayRestSiteRoomBehaviorForPlayer(room, player, replacement);
        TomJerryOstyCompat.DeduplicateRestSiteRoom(room);
        return replacement;
    }

    private static void Replace(Node2D previous, Node2D replacement)
    {
        var parent = previous.GetParent();
        var index = previous.GetIndex();
        replacement.Position = previous.Position;
        replacement.Visible = previous.Visible;
        replacement.Modulate = previous.Modulate;
        parent.AddChild(replacement);
        parent.MoveChild(replacement, index);
        parent.RemoveChild(previous);
        previous.QueueFree();
    }
}
