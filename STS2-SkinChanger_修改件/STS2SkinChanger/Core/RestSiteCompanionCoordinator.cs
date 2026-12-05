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
    bool TryAttachTomActor();
    bool TryAttachPoroActor(string skinId);
}

/// <summary>
/// Unified rest-site coordinator for switcher-mounted Osty companions (Fencer Tom and Poro).
/// Owns the single room traversal, old-actor cleanup before mounting the next actor, and a single
/// saved-visibility state for the game's native <c>Osty</c> node so switching between actors never
/// flashes or leaks the original Osty back onto screen.
/// </summary>
internal static class RestSiteCompanionCoordinator
{
    private static readonly StringName SavedOstyVisibilityMeta = new("sts2sc_rest_osty_saved_visible");

    internal static void BindCharacter(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character) || character.Player is not { } owner ||
            owner.Character is not Necrobinder)
        {
            return;
        }

        var target = ResolveTarget(character, owner, out var tomOption);
        var host = new NodeHost(character, tomOption);
        Apply(host, target);
    }

    internal static void RefreshActiveRestSite()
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
        bool hasAuthorRestTom)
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

        return RestSiteCompanionTarget.GameDefault;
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
                    HideOriginalOsty(host);
                    return true;
                }

                host.RemoveTomActor();
                host.RemovePoroActor();
                if (host.TryAttachPoroActor(skinId))
                {
                    HideOriginalOsty(host);
                    return true;
                }

                RestoreOriginalOsty(host);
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
                host.RemovePoroActor();
                RestoreOriginalOsty(host);
                return false;
            }
        }
    }

    private static RestSiteCompanionTarget ResolveTarget(
        NRestSiteCharacter character,
        Player owner,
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
            return RestSiteCompanionTarget.GameDefault;
        }

        if (TomJerryOstyCompat.HasAuthorRestTom(character))
        {
            return RestSiteCompanionTarget.AuthorOwned;
        }

        tomOption = TomJerryOstyCompat.ResolveTomOption(tomSelection);
        return tomOption == null
            ? RestSiteCompanionTarget.GameDefault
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

        public bool TryAttachTomActor() =>
            tomOption != null && TomJerryOstyCompat.TryAttachRestSiteActor(character, tomOption);

        public bool TryAttachPoroActor(string skinId) =>
            PoroVariantBridge.TryAttachRestSiteActor(character, skinId);
    }
}
