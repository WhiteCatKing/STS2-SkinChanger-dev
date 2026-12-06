using System.ComponentModel;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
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
    internal static Node2D? GetVisual(Player player) =>
        NRestSiteRoom.Instance?.GetCharacterForPlayer(player) is { } restCharacter
            ? restCharacter
            : GetFakeMerchantVisual(NEventRoom.Instance?.CustomEventNode as NFakeMerchant);

    // The native loop inserts the local player first, then moves each visual to index zero.
    internal static NCreatureVisuals? GetFakeMerchantVisual(NFakeMerchant? room) =>
        room?.GetNodeOrNull<Control>("%CharacterContainer")?.GetChildren()
            .OfType<NCreatureVisuals>().LastOrDefault();

    internal static Control GetBounds(Node2D visual) => visual is NRestSiteCharacter rest
        ? rest.Hitbox
        : ((NCreatureVisuals)visual).Bounds;

    internal static Node2D Refresh(Player player, Node2D previous) =>
        previous is NRestSiteCharacter rest
            ? RefreshRestSite(player, rest)
            : RefreshFakeMerchant(player, (NCreatureVisuals)previous);

    internal static void DecorateFakeMerchantPlayer(Player player, NCreatureVisuals visual)
    {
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

    internal static NCreatureVisuals RefreshFakeMerchant(Player player, NCreatureVisuals previous)
    {
        var replacement = player.Character.CreateVisuals() ??
            throw new InvalidOperationException("The current character did not create room visuals.");
        Replace(previous, replacement);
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
        LjhcxSkinCompat.RefreshFakeMerchantVisual(player, replacement);
        return replacement;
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
