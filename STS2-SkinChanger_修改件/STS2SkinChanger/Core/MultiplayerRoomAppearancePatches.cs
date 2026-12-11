using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

/// <summary>
/// The game builds every shop character in one private loop. Intercepting AssetCache alone cannot
/// tell which player owns the current scene request, so same-character players otherwise inherit
/// the local player's globally selected skin. This mirrors the game's loop while adding only the
/// missing per-player scope.
/// </summary>
[HarmonyPatch]
internal static class MultiplayerMerchantPlayerVisualIsolationPatch
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(NMerchantRoom), "AfterRoomIsLoaded") ??
        throw new MissingMethodException(typeof(NMerchantRoom).FullName, "AfterRoomIsLoaded");

    // Third-party CharacterModels may supply a plain Node2D and patch the native shop loop
    // to adapt it. Replacing that loop bypasses their patch and the typed Instantiate throws.
    // Decide before touching player order, room nodes or resource scopes. Mixed lobbies retain
    // the entire native path so third-party transpilers/prefixes keep their own creation contract.
    internal static bool RequiresNativeCharacterCreation(IEnumerable<Player> players) =>
        players.Any(player => player.Character.GetType().Assembly != typeof(MegaCrit.Sts2.Core.Models.CharacterModel).Assembly);

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(
        List<Player> ____players,
        Control ____characterContainer,
        List<NMerchantCharacter> ____playerVisuals)
    {
        // Preserve the untouched game path in single player. The replacement loop is only needed
        // when one shared CharacterModel can represent more than one player's skin selection.
        if (____players.Count <= 1 || RequiresNativeCharacterCreation(____players))
        {
            return true;
        }

        var localPlayer = LocalContext.GetMe(____players) ?? ____players[0];
        ____players.Remove(localPlayer);
        ____players.Insert(0, localPlayer);

        var gridSize = Mathf.CeilToInt(Mathf.Sqrt(____players.Count));
        for (var row = 0; row < gridSize; row++)
        {
            var x = -140f * row;
            for (var column = 0; column < gridSize; column++)
            {
                var playerIndex = row * gridSize + column;
                if (playerIndex >= ____players.Count)
                {
                    break;
                }

                var player = ____players[playerIndex];
                var merchantAnimPath = RoomAnimPathWindow.ResolveMerchantAnimPath(player);
                using var scope = MultiplayerSkinSync.BeginPlayerRuntimeScope(
                    player,
                    merchantAnimPath);
                using var sceneLease = RemoteRoomSceneLease.Begin(
                    player,
                    merchantAnimPath,
                    "商人");
                var visual = PreloadManager.Cache
                    .GetScene(merchantAnimPath)
                    .Instantiate<NMerchantCharacter>(PackedScene.GenEditState.Disabled);
                RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded(visual, merchantAnimPath, sceneLease);
                ModLog.Info(
                    $"多人商店角色创建: netId={player.NetId}, scenePath={merchantAnimPath}, " +
                    $"nodeScene={RedHoodCompanionCompat.SafeNodeText(visual, n => n.SceneFilePath)}, parent={RedHoodCompanionCompat.SafeNodeText(____characterContainer, n => n.Name.ToString())}");
                RedHoodCompanionCompat.BindMerchantOwner(visual, player);
                using var appearanceOwner = CznPresentationBridge.BeginNonCombatOwnerScope(player, visual);
                ____characterContainer.AddChildSafely(visual);
                ____characterContainer.MoveChildSafely(visual, 0);
                visual.Position = new Vector2(x, -50f * row);
                if (row > 0)
                {
                    visual.Modulate = new Color(0.5f, 0.5f, 0.5f);
                }

                x -= 275f;
                ____playerVisuals.Add(visual);
            }
        }

        return false;
    }
}

/// <summary>
/// Narrow transpiler on <c>NFakeMerchant.AfterRoomIsLoaded</c>: preserves the native loop, layout,
/// dimming, welcome dialogue, and other mods' patches while intercepting only the per-player
/// <c>player.Character.CreateVisuals()</c> call site to establish per-seat scoping, scene leases,
/// owner-aware visual finalization, and creation ledger recording.
/// </summary>
[HarmonyPatch]
internal static class MultiplayerFakeMerchantPlayerVisualIsolationPatch
{
    private static readonly MethodInfo? PlayerCharacterGetter =
        AccessTools.PropertyGetter(typeof(Player), nameof(Player.Character));
    private static readonly MethodInfo? CharacterCreateVisualsMethod =
        AccessTools.Method(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals), Type.EmptyTypes);
    private static readonly MethodInfo? ReplacementHelperMethod =
        AccessTools.Method(
            typeof(RoomPlayerAppearance),
            nameof(RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom),
            [typeof(Player), typeof(NFakeMerchant)]);

    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(NFakeMerchant), "AfterRoomIsLoaded") ??
        throw new MissingMethodException(typeof(NFakeMerchant).FullName, "AfterRoomIsLoaded");

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        TranspileAfterRoomIsLoaded(instructions, out _);

    internal static List<CodeInstruction> TranspileAfterRoomIsLoaded(
        IEnumerable<CodeInstruction> instructions,
        out int matchCount)
    {
        var original = instructions.ToList();
        matchCount = 0;
        if (PlayerCharacterGetter == null || CharacterCreateVisualsMethod == null || ReplacementHelperMethod == null)
        {
            ModLog.Warn("[假商人席位] 调用点不匹配：NFakeMerchant.AfterRoomIsLoaded 反射目标缺失，保留原方法。");
            return original;
        }

        var matchedIndex = -1;
        for (var i = 0; i + 1 < original.Count; i++)
        {
            var first = original[i];
            var second = original[i + 1];
            if ((first.opcode == OpCodes.Callvirt || first.opcode == OpCodes.Call) &&
                Equals(first.operand, PlayerCharacterGetter) &&
                (second.opcode == OpCodes.Callvirt || second.opcode == OpCodes.Call) &&
                Equals(second.operand, CharacterCreateVisualsMethod))
            {
                matchCount++;
                if (matchedIndex < 0)
                {
                    matchedIndex = i;
                }
            }
        }

        if (matchCount != 1 || matchedIndex < 0)
        {
            ModLog.Warn(
                $"[假商人席位] 调用点不匹配：NFakeMerchant.AfterRoomIsLoaded 匹配到 {matchCount} 处 Player.Character.CreateVisuals（预期 1 处），保留原方法。");
            return original;
        }

        var matchedFirst = original[matchedIndex];
        var matchedSecond = original[matchedIndex + 1];
        if (matchedFirst.blocks.Count > 0 || matchedSecond.labels.Count > 0 || matchedSecond.blocks.Count > 0)
        {
            ModLog.Warn(
                "[假商人席位] 调用点不匹配：唯一候选包含异常块边界或第二条指令带标签，保留原方法。");
            return original;
        }

        var result = new List<CodeInstruction>(original.Count);
        for (var i = 0; i < original.Count; i++)
        {
            if (i == matchedIndex)
            {
                var loadRoom = new CodeInstruction(OpCodes.Ldarg_0);
                loadRoom.labels.AddRange(original[i].labels);
                result.Add(loadRoom);
                result.Add(new CodeInstruction(OpCodes.Call, ReplacementHelperMethod));
                i++; // Consume the paired CharacterModel.CreateVisuals call.
                continue;
            }

            result.Add(original[i]);
        }

        return result;
    }
}

/// <summary>
/// Orb sprites are built from <c>OrbModel.SpritePath</c>, a canonical
/// <c>scenes/orbs/orb_visuals/&lt;orb&gt;.tscn</c> path, and are cached by that path. A remote
/// Defect's orb skin therefore stayed vanilla: the scene was created outside that player's scope
/// and the cached/preloaded canonical scene won. Create each sprite inside its owner's scope and
/// prime the cache for that one instantiation, exactly like room scenes.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.OrbModel), nameof(MegaCrit.Sts2.Core.Models.OrbModel.CreateSprite))]
internal static class MultiplayerOrbSpriteScopePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(
        MegaCrit.Sts2.Core.Models.OrbModel __instance,
        out IDisposable? __state)
    {
        try
        {
            var owner = __instance.Owner;
            if (owner?.Character == null)
            {
                __state = null;
                return;
            }

            var spritePath = Ui.ContextualSkinControls.CanonicalScenePath(
                "orbs/orb_visuals/" + __instance.Id.Entry.ToLowerInvariant());
            __state = new MultiplayerRestSiteCreateScopePatch.RoomScope(
                MultiplayerSkinSync.BeginPlayerRuntimeScope(owner, spritePath),
                RemoteRoomSceneLease.Begin(owner, spritePath, "充能球"));
        }
        catch
        {
            __state = null;
        }
    }

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

/// <summary>
/// The orb icon in the UI is another provider-overridable canonical resource
/// (<c>images/orbs/&lt;orb&gt;.png</c>). Give it the same owner scope so a teammate's skin icon
/// shows up on this client too.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.OrbModel), nameof(MegaCrit.Sts2.Core.Models.OrbModel.Icon), MethodType.Getter)]
internal static class MultiplayerOrbIconScopePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(
        MegaCrit.Sts2.Core.Models.OrbModel __instance,
        out IDisposable? __state)
    {
        try
        {
            var owner = __instance.Owner;
            if (owner?.Character == null)
            {
                __state = null;
                return;
            }

            var iconPath = "res://images/orbs/" + __instance.Id.Entry.ToLowerInvariant() + ".png";
            __state = new MultiplayerRestSiteCreateScopePatch.RoomScope(
                MultiplayerSkinSync.BeginPlayerRuntimeScope(owner, iconPath),
                RemoteRoomSceneLease.BeginTexture(owner, iconPath, "充能球图标"));
        }
        catch
        {
            __state = null;
        }
    }

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

[HarmonyPatch(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.Create))]
internal static class MultiplayerRestSiteCreateScopePatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Player player, out IDisposable? __state)
    {
        var useWindow = RoomAnimPathWindow.ShouldUseMultiplayerRoomPathWindow(player.RunState?.Players);
        var selectionScope = useWindow ? MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character) : null;
        var pathWindow = useWindow ? RoomAnimPathWindow.Begin(player) : null;
        IDisposable? playerScope = null;
        try
        {
            var path = player.Character.RestSiteAnimPath;
            playerScope = MultiplayerSkinSync.BeginPlayerRuntimeScope(player, path);
            __state = new RoomScope(
                playerScope,
                RemoteRoomSceneLease.Begin(player, path, "火堆"),
                path, pathWindow, selectionScope, useWindow ? player : null);
        }
        catch { playerScope?.Dispose(); pathWindow?.Dispose(); selectionScope?.Dispose(); throw; }
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void Postfix(NRestSiteCharacter? __result, IDisposable? __state)
    {
        if (__state is not RoomScope roomScope) return;
        RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded(__result, roomScope.ScenePath, roomScope.SceneLease);
        if (roomScope.Player is { } createdPlayer)
            ModLog.Info($"多人火堆角色创建: netId={createdPlayer.NetId}, scenePath={roomScope.ScenePath}, nodeScene={RedHoodCompanionCompat.SafeNodeText(__result, n => n.SceneFilePath)}");
    }

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state) { __state?.Dispose(); return __exception; }

    /// <summary>Disposes the player scope first, then restores the shared scene cache entry.</summary>
    internal sealed class RoomScope(IDisposable? playerScope, IDisposable? sceneLease, string? scenePath = null,
        IDisposable? pathWindow = null, IDisposable? selectionScope = null, Player? player = null) : IDisposable
    {
        internal RemoteRoomSceneLease? SceneLease => sceneLease as RemoteRoomSceneLease;
        internal string? ScenePath => scenePath;
        internal Player? Player => player;
        public void Dispose() { playerScope?.Dispose(); sceneLease?.Dispose(); pathWindow?.Dispose(); selectionScope?.Dispose(); }
    }
}

internal static class RoomAnimPathWindow
{
    [ThreadStatic]
    private static Player? _activeOwner;
    internal static Player? ActiveOwner => _activeOwner;

    internal static bool ShouldUseMultiplayerRoomPathWindow(IReadOnlyCollection<Player>? players) =>
        players is { Count: > 1 } && !MultiplayerMerchantPlayerVisualIsolationPatch.RequiresNativeCharacterCreation(players);

    internal static IDisposable Begin(Player player) { var prev = _activeOwner; _activeOwner = player; return new RestoreScope(prev); }

    internal static string ResolveMerchantAnimPath(Player player)
    {
        using var selectionScope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        using var pathWindow = Begin(player);
        return player.Character.MerchantAnimPath;
    }

    private sealed class RestoreScope(Player? previous) : IDisposable { public void Dispose() => _activeOwner = previous; }
}

// Create loads the packed scene, while _Ready resolves its deferred skeletons, materials and
// provider callbacks after the node is attached. Both stages must retain the same owner scope.
[HarmonyPatch(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter._Ready))]
internal static class MultiplayerRestSiteReadyScopePatch
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NRestSiteCharacter __instance)
    {
        ManagedSlotVisibilityBridge.BindPlayerScene(__instance, __instance.Player);
        try { RestSiteCompanionCoordinator.BindCharacter(__instance); }
        catch (Exception error) { CombatAppearanceBoundary.Warn("RestSite Companion", error); }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(NRestSiteCharacter __instance, out IDisposable? __state) =>
        __state = __instance.Player == null
            ? null
            : MultiplayerSkinSync.BeginPlayerRuntimeScope(
                __instance.Player,
                __instance.Player.Character.RestSiteAnimPath);

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

[HarmonyPatch(typeof(NHandImage), nameof(NHandImage._Ready))]
internal static class MultiplayerTreasureHandReadyScopePatch
{
    [HarmonyPostfix]
    private static void Postfix(NHandImage __instance) =>
        MultiplayerTreasureHandAppearance.Remember(__instance, null);

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(NHandImage __instance, out IDisposable? __state) =>
        __state = __instance.Player == null
            ? null
            : MultiplayerSkinSync.BeginPlayerSelectionScope(__instance.Player.NetId);

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

// The hand switches textures again during rock-paper-scissors. Without a second scope here the
// correctly initialized remote hand immediately reverts to the local player's skin on its move.
[HarmonyPatch]
internal static class MultiplayerTreasureHandMoveScopePatch
{
    [HarmonyPostfix]
    private static void Postfix(NHandImage __instance, RelicPickingFightMove move) =>
        MultiplayerTreasureHandAppearance.Remember(__instance, move);

    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(NHandImage), "SetTextureToFightMove") ??
        throw new MissingMethodException(typeof(NHandImage).FullName, "SetTextureToFightMove");

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(NHandImage __instance, out IDisposable? __state) =>
        __state = __instance.Player == null
            ? null
            : MultiplayerSkinSync.BeginPlayerSelectionScope(__instance.Player.NetId);

    private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        return __exception;
    }
}

[HarmonyPatch(typeof(NHandImage), nameof(NHandImage._ExitTree))]
internal static class MultiplayerTreasureHandExitPatch
{
    private static void Postfix(NHandImage __instance) => MultiplayerTreasureHandAppearance.Forget(__instance);
}

internal static class MultiplayerTreasureHandAppearance
{
    private sealed class Hand(NHandImage node, RelicPickingFightMove? move)
    {
        internal readonly WeakReference<NHandImage> Node = new(node);
        internal RelicPickingFightMove? Move = move;
    }

    private static readonly List<Hand> Hands = [];
    private static readonly FieldInfo TextureField = AccessTools.Field(typeof(NHandImage), "_textureRect");

    internal static void Remember(NHandImage node, RelicPickingFightMove? move)
    {
        var entry = Hands.FirstOrDefault(hand => hand.Node.TryGetTarget(out var target) && ReferenceEquals(node, target));
        if (entry == null) Hands.Add(new Hand(node, move));
        else entry.Move = move;
    }

    internal static void Forget(NHandImage node) => Hands.RemoveAll(hand =>
        !hand.Node.TryGetTarget(out var target) || ReferenceEquals(node, target));

    internal static bool RefreshPlayer(ulong playerId)
    {
        var refreshed = false;
        foreach (var hand in Hands.ToArray())
        {
            if (!hand.Node.TryGetTarget(out var node) || !GodotObject.IsInstanceValid(node))
            {
                Hands.Remove(hand);
                continue;
            }
            if (node.Player?.NetId != playerId || !node.IsInsideTree() ||
                TextureField.GetValue(node) is not TextureRect texture || !GodotObject.IsInstanceValid(texture)) continue;

            // Only swap the current pose's texture. Replaying _Ready/DoFightMove would reset
            // pivots, positions, tweens and game state during grabbing/rock-paper-scissors.
            using var scope = MultiplayerSkinSync.BeginPlayerSelectionScope(playerId);
            var character = node.Player.Character;
            texture.Texture = hand.Move switch
            {
                RelicPickingFightMove.Rock => character.ArmRockTexture,
                RelicPickingFightMove.Paper => character.ArmPaperTexture,
                RelicPickingFightMove.Scissors => character.ArmScissorsTexture,
                _ => character.ArmPointingTexture
            };
            refreshed = true;
        }
        return refreshed;
    }
}
