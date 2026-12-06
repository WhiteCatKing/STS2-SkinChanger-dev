using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Godot;
using STS2SkinChanger.Ui;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace STS2SkinChanger.Core;

internal static class RedHoodCompanionCompat
{
    private const string Provider = "RedHoodNecrobinder";
    internal const string AuthorRestPoroNode = "PoroRestSkin";
    private static readonly StringName AuthorPoroSuppressedMeta = new("sts2sc_redhood_author_poro_suppressed");
    private static readonly StringName RestoredOstyForSuppressedPoroMeta = new("sts2sc_redhood_restored_osty_visible");
    private static readonly Harmony Patcher = new(Entry.ModId + ".redhood-companion");
    private static readonly ConditionalWeakTable<NMerchantCharacter, Player> MerchantOwners = new();
    private static readonly FieldInfo? MerchantPlayersField =
        AccessTools.Field(typeof(NMerchantRoom), "_players");

    internal static void BindMerchantOwner(NMerchantCharacter? visual, Player? player)
    {
        if (visual != null && player != null)
        {
            MerchantOwners.AddOrUpdate(visual, player);
        }
    }

    internal static void ApplyInitialLocalAppearance(string providerId)
    {
        const string groupId = "necrobinder";
        if (providerId.Equals(Provider, StringComparison.OrdinalIgnoreCase) &&
            SkinService.GetSelectedRuntimeProvider(groupId) == providerId &&
            SkinService.GetDisplayedSelection(groupId) == SkinService.Config.GetSelection(groupId))
        {
            ManualCharacterVariantBridge.ApplyLocalChoice(groupId);
        }
    }

    internal static void Prepare(Assembly assembly)
    {
        if (assembly.GetName().Name != Provider) return;

        Patch(assembly, Provider + ".NativeCreatureVisuals", "Prefix",
            [typeof(Creature), typeof(NCreatureVisuals).MakeByRefType()], nameof(AllowVisualFactory),
            nameof(KeepNativeVisualFactoryResult));
        Patch(assembly, Provider + ".Mod", "AttachCombat", [typeof(NCreature)], nameof(AllowCombatActor));
        Patch(assembly, Provider + ".Mod", "Decorate", [typeof(Node), typeof(string)],
            nameof(AllowRestSiteActor), nameof(AfterRestSiteDecorate));
    }

    private const string SelectScene = "res://RedHoodNecrobinder/portraits/selection.tscn";

    internal static void DecorateSelectBackground(Control background, string groupId)
    {
        if (background.SceneFilePath != SelectScene ||
            SkinService.GetSelectedRuntimeProvider(groupId) is not { } provider ||
            ManagedSkinModLoader.GetActiveProviderAssembly(provider) is not { } assembly ||
            assembly.GetName().Name != Provider)
            return;

        // The author's NodeAdded callback is deferred and may be suspended while the
        // provider is being switched. Use the same idempotent author callback on our rebuild.
        var decorate = AccessTools.DeclaredMethod(assembly.GetType(Provider + ".Mod"),
            "Decorate", [typeof(Node), typeof(string)]);
        decorate?.Invoke(null, [background, SelectScene]);
    }

    private static void Patch(Assembly assembly, string type, string name, Type[] arguments, string prefix, string? postfix = null)
    {
        var owner = assembly.GetType(type);
        var method = owner == null ? null : AccessTools.DeclaredMethod(owner, name, arguments);
        if (method == null || Harmony.GetPatchInfo(method)?.Owners.Contains(Patcher.Id) == true) return;
        Patcher.Patch(method, prefix: new HarmonyMethod(typeof(RedHoodCompanionCompat), prefix),
            postfix: postfix == null ? null : new HarmonyMethod(typeof(RedHoodCompanionCompat), postfix));
    }

    internal static bool UsesIndependentOsty(Creature creature) =>
        creature.Monster is Osty && creature.PetOwner != null &&
        MultiplayerSkinSync.HasIndependentOsty(creature);

    private static bool AllowVisualFactory(Creature __0, ref bool __result)
    {
        if (MultiplayerSkinSync.DoesProviderOwnCreatureVisual(Provider, __0)) return true;

        // This is the author's prefix, not Creature.CreateVisuals itself. Returning true from
        // the author callback leaves the game and the target player/Osty's selected skin in charge.
        __result = true;
        return false;
    }

    private static void KeepNativeVisualFactoryResult(Creature __0, bool __result, NCreatureVisuals __1)
    {
        // The author's false return means it built the body itself. Record BOTH target creature
        // and owning provider provenance so mismatched results can never lock out the real target.
        if (!__result && __1 != null)
            ContextualSkinControls.MarkManagedCombatVisual(__1, __0, Provider);
    }

    // Deferred author callbacks (SceneTree.NodeAdded -> CallDeferred("Decorate")) run after any
    // instantiation scope has exited. Resolve the actual owning player for both rest-site and
    // merchant character nodes, enter that player's selection scope, and check whether this
    // provider owns that player's active skin.
    private static bool AllowRestSiteActor(Node __0, MethodBase __originalMethod)
    {
        if (__0 is not NRestSiteCharacter and not NMerchantCharacter)
        {
            return true;
        }

        var player = ResolveRoomActorPlayer(__0);
        if (player == null)
        {
            return true;
        }

        return AllowRoomActorForPlayer(player, __originalMethod.DeclaringType!.Assembly);
    }

    internal static bool AllowRoomActorForPlayer(Player player, Assembly providerAssembly)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var group = ContextualSkinControls.FindGroup(
            player.Character.Id.Entry,
            player.Character.GetType().Name);
        return group != null &&
               SkinService.GetSelectedRuntimeProvider(group.Id) is { } providerId &&
               ManagedSkinModLoader.IsProviderAssemblyFor(providerId, providerAssembly);
    }

    private static Player? ResolveRoomActorPlayer(Node node)
    {
        if (node is NRestSiteCharacter rest)
        {
            return rest.Player;
        }

        if (node is NMerchantCharacter merchant)
        {
            if (MerchantOwners.TryGetValue(merchant, out var bound))
            {
                return bound;
            }

            try
            {
                if (NMerchantRoom.Instance is { } room &&
                    MerchantPlayersField?.GetValue(room) is List<Player> players &&
                    players.Count > 0)
                {
                    var index = room.PlayerVisuals.ToList().FindIndex(candidate => ReferenceEquals(candidate, merchant));
                    if (index >= 0 && index < players.Count)
                    {
                        return players[index];
                    }

                    if (players.Count == 1)
                    {
                        return players[0];
                    }
                }
            }
            catch
            {
                // Non-live room contexts (e.g. compendium preview) fall through to default allow.
            }
        }

        return null;
    }

    internal interface IAuthorRestPoroHost
    {
        bool HasAuthorPoro { get; }
        bool AuthorPoroVisible { get; set; }
        bool AuthorPoroSuppressed { get; set; }
        bool HasOriginalOsty { get; }
        bool OriginalOstyVisible { get; set; }
        bool RestoredOstyForSuppressedPoro { get; set; }
    }

    internal static bool HasAuthorRestPoro(NRestSiteCharacter character) =>
        GodotObject.IsInstanceValid(character) &&
        character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode) != null;

    /// <summary>
    /// Returns true when the Necrobinder's rest-site companion is decoupled from the owner's body
    /// skin (explicit "Game default", Tom, independent Poro, another Osty pack, or Osty impostor),
    /// meaning RedHood's own author rest-site Poro (<c>PoroRestSkin</c>) must be suppressed while
    /// keeping RedHood's Necrobinder body intact.
    /// </summary>
    internal static bool ShouldSuppressAuthorRestPoro(
        bool isNecrobinder,
        bool companionSelectionDecoupled,
        string? ostySelection,
        string? localProviderVariantId,
        string? localImpostorSkinId)
    {
        if (!isNecrobinder)
        {
            return false;
        }

        if (companionSelectionDecoupled ||
            !string.IsNullOrWhiteSpace(localImpostorSkinId) ||
            !string.IsNullOrWhiteSpace(localProviderVariantId))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(ostySelection) &&
               !ostySelection.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
               !ostySelection.Equals(Provider, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool ShouldSuppressAuthorRestPoroForOwner(Player? owner)
    {
        if (owner?.Character is not Necrobinder)
        {
            return false;
        }

        var resolved = MultiplayerSkinSync.ResolveCompanionSelection(owner, "osty", creature: null);
        if (resolved.IsIndependentCompanion)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(resolved.ResourceOptionId) &&
               !resolved.ResourceOptionId.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
               !resolved.ResourceOptionId.Equals(Provider, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Suppresses or restores RedHood's author rest-site Poro (<c>PoroRestSkin</c>) and its
    /// counterpart visibility on the vanilla <c>Osty</c> node without affecting RedHood's body.
    /// </summary>
    internal static void ReconcileAuthorRestPoro(
        IAuthorRestPoroHost host,
        bool suppressAuthorPoro,
        bool hasSwitcherActor)
    {
        if (!host.HasAuthorPoro)
        {
            return;
        }

        if (suppressAuthorPoro)
        {
            if (host.AuthorPoroVisible || !host.AuthorPoroSuppressed)
            {
                host.AuthorPoroVisible = false;
                host.AuthorPoroSuppressed = true;
            }

            if (!hasSwitcherActor && host.HasOriginalOsty && !host.OriginalOstyVisible)
            {
                host.OriginalOstyVisible = true;
                host.RestoredOstyForSuppressedPoro = true;
            }
            return;
        }

        if (host.AuthorPoroSuppressed)
        {
            host.AuthorPoroSuppressed = false;
            host.AuthorPoroVisible = true;
        }

        if (host.RestoredOstyForSuppressedPoro)
        {
            host.RestoredOstyForSuppressedPoro = false;
            if (!hasSwitcherActor && host.HasOriginalOsty)
            {
                host.OriginalOstyVisible = false;
            }
        }
    }

    internal static void ReconcileRestSiteCompanion(
        NRestSiteCharacter character,
        bool suppressAuthorPoro,
        bool hasSwitcherActor)
    {
        if (!GodotObject.IsInstanceValid(character))
        {
            return;
        }

        ReconcileAuthorRestPoro(new RestSiteAuthorPoroHost(character), suppressAuthorPoro, hasSwitcherActor);
    }

    private static void AfterRestSiteDecorate(Node __0, bool __runOriginal)
    {
        if (!__runOriginal || __0 is not NRestSiteCharacter restCharacter ||
            !GodotObject.IsInstanceValid(restCharacter))
        {
            return;
        }

        try
        {
            using var scope = restCharacter.Player == null
                ? null
                : MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(
                    restCharacter.Player.NetId,
                    restCharacter.Player.Character);
            RestSiteCompanionCoordinator.BindCharacter(restCharacter);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("RedHood RestSite Companion", error);
        }
    }

    private sealed class RestSiteAuthorPoroHost(NRestSiteCharacter character) : IAuthorRestPoroHost
    {
        private CanvasItem? AuthorPoro => character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode);
        private CanvasItem? OriginalOsty => character.GetNodeOrNull<CanvasItem>("Osty");

        public bool HasAuthorPoro => AuthorPoro != null;

        public bool AuthorPoroVisible
        {
            get => AuthorPoro?.Visible ?? false;
            set
            {
                if (AuthorPoro is { } poro)
                {
                    poro.Visible = value;
                }
            }
        }

        public bool AuthorPoroSuppressed
        {
            get => AuthorPoro is { } poro && poro.HasMeta(AuthorPoroSuppressedMeta) &&
                   poro.GetMeta(AuthorPoroSuppressedMeta).AsBool();
            set
            {
                if (AuthorPoro is not { } poro)
                {
                    return;
                }

                if (value)
                {
                    poro.SetMeta(AuthorPoroSuppressedMeta, true);
                }
                else if (poro.HasMeta(AuthorPoroSuppressedMeta))
                {
                    poro.RemoveMeta(AuthorPoroSuppressedMeta);
                }
            }
        }

        public bool HasOriginalOsty => OriginalOsty != null;

        public bool OriginalOstyVisible
        {
            get => OriginalOsty?.Visible ?? false;
            set
            {
                if (OriginalOsty is { } osty)
                {
                    osty.Visible = value;
                }
            }
        }

        public bool RestoredOstyForSuppressedPoro
        {
            get => OriginalOsty is { } osty && osty.HasMeta(RestoredOstyForSuppressedPoroMeta) &&
                   osty.GetMeta(RestoredOstyForSuppressedPoroMeta).AsBool();
            set
            {
                if (OriginalOsty is not { } osty)
                {
                    return;
                }

                if (value)
                {
                    osty.SetMeta(RestoredOstyForSuppressedPoroMeta, true);
                }
                else if (osty.HasMeta(RestoredOstyForSuppressedPoroMeta))
                {
                    osty.RemoveMeta(RestoredOstyForSuppressedPoroMeta);
                }
            }
        }
    }

    private static bool AllowCombatActor(NCreature __0) =>
        MultiplayerSkinSync.DoesProviderOwnCreatureVisual(Provider, __0?.Entity);
}
