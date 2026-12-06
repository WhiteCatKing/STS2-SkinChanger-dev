using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal enum RestSiteCompanionKind
{
    GameDefault,
    AuthorOwned,
    Tom,
    Poro
}

internal readonly record struct RestSiteCompanionTarget(
    RestSiteCompanionKind Kind,
    string? Key)
{
    internal static readonly RestSiteCompanionTarget GameDefault = new(RestSiteCompanionKind.GameDefault, null);
    internal static readonly RestSiteCompanionTarget AuthorOwned = new(RestSiteCompanionKind.AuthorOwned, null);

    internal static RestSiteCompanionTarget Tom(string optionId) => new(RestSiteCompanionKind.Tom, optionId);

    internal static RestSiteCompanionTarget Poro(string skinId) => new(RestSiteCompanionKind.Poro, skinId);
}

internal interface IRestSiteCompanionHost
{
    bool HasTomActor { get; }
    string? MountedPoroSkinId { get; }
    bool HasOriginalOsty { get; }
    bool OriginalOstyVisible { get; set; }
    bool? SavedOstyVisibility { get; set; }
    void RemoveTomActor();
    void RemovePoroActor();
    void EnsureTomActorVisible();
    void EnsurePoroActorVisible();
    bool TryAttachTomActor();
    bool TryAttachPoroActor(string skinId);
    bool RemoveAuthorTomActors() => false;
    void RestoreOriginalOstyOpacity() { }
}

/// <summary>
/// Unified rest-site coordinator for switcher-mounted Osty companions (Fencer Tom and Poro).
/// Owns the single room traversal, old-actor cleanup before mounting the next actor, and a single
/// saved-visibility state for the game's native <c>Osty</c> node so switching between actors never
/// flashes or leaks the original Osty back onto screen.
/// </summary>
internal static class RestSiteCompanionCoordinator
{
    private static StringName? _savedOstyVisibilityMeta;
    private static StringName SavedOstyVisibilityMeta => _savedOstyVisibilityMeta ??= new("sts2sc_rest_osty_saved_visible");

    internal static void BindCharacter(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) || character.Player is not { } owner ||
            owner.Character is not Necrobinder)
        {
            return;
        }

        var suppressAuthorPoro = RedHoodCompanionCompat.ShouldSuppressAuthorRestPoroForOwner(owner);
        if (suppressAuthorPoro)
        {
            RedHoodCompanionCompat.ReconcileRestSiteCompanion(
                character,
                suppressAuthorPoro: true,
                hasSwitcherActor: TomJerryOstyCompat.HasRestSiteActor(character) ||
                                  PoroVariantBridge.HasRestSiteActor(character));
        }

        var target = ResolveTarget(character, owner, suppressAuthorPoro, out var tomOption);
        var host = new NodeHost(character, tomOption);
        Apply(host, target);

        if (!suppressAuthorPoro)
        {
            RedHoodCompanionCompat.ReconcileRestSiteCompanion(
                character,
                suppressAuthorPoro: false,
                hasSwitcherActor: host.HasTomActor || !string.IsNullOrWhiteSpace(host.MountedPoroSkinId));
        }
    }

    internal static void RefreshActiveRestSite() =>
        RefreshActiveRestSiteCore(onlyPlayerNetId: MultiplayerSkinSync.LocalPlayerNetId);

    internal static void RefreshActiveRestSiteForPlayer(ulong playerNetId) =>
        RefreshActiveRestSiteCore(onlyPlayerNetId: playerNetId);

    private static void RefreshActiveRestSiteCore(ulong? onlyPlayerNetId)
    {
        if (NRestSiteRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room) ||
            room.Characters == null)
        {
            return;
        }

        foreach (var character in room.Characters)
        {
            if (!GodotObject.IsInstanceValid(character) || character.Player == null)
            {
                continue;
            }

            if (onlyPlayerNetId.HasValue && character.Player.NetId != onlyPlayerNetId.Value)
            {
                continue;
            }

            try
            {
                using var scope = MultiplayerSkinSync.BeginPlayerRuntimeScope(
                    character.Player,
                    character.Player.Character.RestSiteAnimPath);
                BindCharacter(character);
            }
            catch (Exception error)
            {
                CombatAppearanceBoundary.Warn("RestSite Companion", error);
            }
        }
    }

    /// <summary>
    /// Removes a switcher-mounted Tom node when the author's own rest-site Tom is present, clearing
    /// saved <c>Osty</c> visibility metadata without unhiding <c>Osty</c> behind the author's actor.
    /// </summary>
    internal static void ReconcileAfterAuthorTomRemoval(NRestSiteCharacter character, Player owner)
    {
        if (!GodotObject.IsInstanceValid(character))
        {
            return;
        }

        RestoreOriginalOstyOpacity(character);
        try
        {
            using var scope = MultiplayerSkinSync.BeginPlayerRuntimeScope(
                owner,
                owner.Character.RestSiteAnimPath);
            BindCharacter(character);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("RestSite Companion", error);
        }
    }

    internal static void ReleaseTomToAuthor(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character))
        {
            return;
        }

        TomJerryOstyCompat.RemoveRestSiteActor(character);
        if (!PoroVariantBridge.HasRestSiteActor(character))
        {
            ClearSavedOstyVisibility(character);
        }
    }

    internal static RestSiteCompanionTarget ResolveTarget(
        string? poroSkinId,
        string? tomOptionId,
        bool hasAuthorRestTom) =>
        ResolveTarget(poroSkinId, tomOptionId, hasAuthorRestTom, hasAuthorRestPoro: false);

    internal static RestSiteCompanionTarget ResolveTarget(
        string? poroSkinId,
        string? tomOptionId,
        bool hasAuthorRestTom,
        bool hasAuthorRestPoro)
    {
        if (!string.IsNullOrWhiteSpace(poroSkinId))
        {
            return RestSiteCompanionTarget.Poro(poroSkinId);
        }

        if (!string.IsNullOrWhiteSpace(tomOptionId))
        {
            return hasAuthorRestTom
                ? RestSiteCompanionTarget.AuthorOwned
                : RestSiteCompanionTarget.Tom(tomOptionId);
        }

        return hasAuthorRestPoro
            ? RestSiteCompanionTarget.AuthorOwned
            : RestSiteCompanionTarget.GameDefault;
    }

    internal static bool Apply(IRestSiteCompanionHost host, RestSiteCompanionTarget target)
    {
        switch (target.Kind)
        {
            case RestSiteCompanionKind.Tom:
            {
                if (host.HasTomActor)
                {
                    host.RemovePoroActor();
                    host.EnsureTomActorVisible();
                    HideOriginalOsty(host);
                    return true;
                }

                host.RemovePoroActor();
                if (host.TryAttachTomActor())
                {
                    HideOriginalOsty(host);
                    return true;
                }

                RestoreOriginalOsty(host);
                return false;
            }

            case RestSiteCompanionKind.Poro when !string.IsNullOrWhiteSpace(target.Key):
            {
                var skinId = target.Key!;
                if (string.Equals(host.MountedPoroSkinId, skinId, StringComparison.OrdinalIgnoreCase))
                {
                    host.RemoveTomActor();
                    host.RemoveAuthorTomActors();
                    host.EnsurePoroActorVisible();
                    HideOriginalOsty(host);
                    return true;
                }

                host.RemoveTomActor();
                host.RemoveAuthorTomActors();
                host.RemovePoroActor();
                if (host.TryAttachPoroActor(skinId))
                {
                    HideOriginalOsty(host);
                    return true;
                }

                RestoreOriginalOsty(host);
                host.RestoreOriginalOstyOpacity();
                return false;
            }

            case RestSiteCompanionKind.AuthorOwned:
            {
                host.RemoveTomActor();
                host.RemovePoroActor();
                host.SavedOstyVisibility = null;
                return false;
            }

            default:
            {
                host.RemoveTomActor();
                var removedAuthorTom = host.RemoveAuthorTomActors();
                host.RemovePoroActor();
                RestoreOriginalOsty(host);
                host.RestoreOriginalOstyOpacity();
                if (removedAuthorTom && host.HasOriginalOsty && !host.OriginalOstyVisible)
                {
                    host.OriginalOstyVisible = true;
                }

                return false;
            }
        }
    }

    private static RestSiteCompanionTarget ResolveTarget(
        NRestSiteCharacter character,
        Player owner,
        bool suppressAuthorPoro,
        out SkinOption? tomOption)
    {
        tomOption = null;
        var poroSkinId = PoroVariantBridge.ResolveRestSiteSkinIdForOwner(owner);
        if (!string.IsNullOrWhiteSpace(poroSkinId))
        {
            return RestSiteCompanionTarget.Poro(poroSkinId);
        }

        var tomSelection = TomJerryOstyCompat.ResolveRestSiteSelection(owner);
        if (tomSelection == null)
        {
            return !suppressAuthorPoro && RedHoodCompanionCompat.HasAuthorRestPoro(character)
                ? RestSiteCompanionTarget.AuthorOwned
                : RestSiteCompanionTarget.GameDefault;
        }

        if (TomJerryOstyCompat.HasAuthorRestTom(character))
        {
            return RestSiteCompanionTarget.AuthorOwned;
        }

        tomOption = TomJerryOstyCompat.ResolveTomOption(tomSelection);
        return tomOption == null
            ? (!suppressAuthorPoro && RedHoodCompanionCompat.HasAuthorRestPoro(character)
                ? RestSiteCompanionTarget.AuthorOwned
                : RestSiteCompanionTarget.GameDefault)
            : RestSiteCompanionTarget.Tom(tomOption.Id);
    }

    private static void HideOriginalOsty(IRestSiteCompanionHost host)
    {
        if (!host.HasOriginalOsty)
        {
            return;
        }

        if (host.SavedOstyVisibility == null)
        {
            host.SavedOstyVisibility = host.OriginalOstyVisible;
        }

        host.OriginalOstyVisible = false;
    }

    private static void RestoreOriginalOsty(IRestSiteCompanionHost host)
    {
        if (!host.HasOriginalOsty || host.SavedOstyVisibility is not { } prior)
        {
            return;
        }

        host.SavedOstyVisibility = null;
        host.OriginalOstyVisible = prior;
    }

    private static void ClearSavedOstyVisibility(NRestSiteCharacter character)
    {
        if (character.GetNodeOrNull<CanvasItem>("Osty") is { } osty &&
            osty.HasMeta(SavedOstyVisibilityMeta))
        {
            osty.RemoveMeta(SavedOstyVisibilityMeta);
        }
    }

    internal static void RestoreOriginalOstyOpacity(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) ||
            character.GetNodeOrNull<CanvasItem>("Osty") is not { } osty ||
            !GodotObject.IsInstanceValid(osty))
        {
            return;
        }

        if (osty.Modulate.A < 0.999f)
        {
            var modulate = osty.Modulate;
            osty.Modulate = new Color(modulate.R, modulate.G, modulate.B, 1f);
        }

        if (osty.SelfModulate.A < 0.999f)
        {
            var selfModulate = osty.SelfModulate;
            osty.SelfModulate = new Color(selfModulate.R, selfModulate.G, selfModulate.B, 1f);
        }
    }

    private sealed class NodeHost(NRestSiteCharacter character, SkinOption? tomOption) : IRestSiteCompanionHost
    {
        private CanvasItem? OriginalOsty => character.GetNodeOrNull<CanvasItem>("Osty");

        public bool HasTomActor => TomJerryOstyCompat.HasRestSiteActor(character);

        public string? MountedPoroSkinId => PoroVariantBridge.GetMountedRestSiteSkinId(character);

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

        public bool? SavedOstyVisibility
        {
            get => OriginalOsty is { } osty && osty.HasMeta(SavedOstyVisibilityMeta)
                ? osty.GetMeta(SavedOstyVisibilityMeta).AsBool()
                : null;
            set
            {
                if (OriginalOsty is not { } osty)
                {
                    return;
                }

                if (value is { } saved)
                {
                    osty.SetMeta(SavedOstyVisibilityMeta, saved);
                }
                else if (osty.HasMeta(SavedOstyVisibilityMeta))
                {
                    osty.RemoveMeta(SavedOstyVisibilityMeta);
                }
            }
        }

        public void RemoveTomActor() => TomJerryOstyCompat.RemoveRestSiteActor(character);

        public void RemovePoroActor() => PoroVariantBridge.RemoveRestSiteActor(character);

        public void EnsureTomActorVisible() => TomJerryOstyCompat.EnsureRestSiteActorVisible(character);

        public void EnsurePoroActorVisible() => PoroVariantBridge.EnsureRestSiteActorVisible(character);

        public bool TryAttachTomActor() =>
            tomOption != null && TomJerryOstyCompat.TryAttachRestSiteActor(character, tomOption);

        public bool TryAttachPoroActor(string skinId) =>
            PoroVariantBridge.TryAttachRestSiteActor(character, skinId);

        public bool RemoveAuthorTomActors() =>
            TomJerryOstyCompat.RemoveAuthorRestTomActors(character);

        public void RestoreOriginalOstyOpacity() =>
            RestSiteCompanionCoordinator.RestoreOriginalOstyOpacity(character);
    }
}
