using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;

namespace STS2SkinChanger.Core;

internal enum RoomSceneLeaseAction
{
    KeepCached,
    SwapToSkinScene,
    SwapToVanillaScene
}

/// <summary>
/// Makes each player's room scene (rest site, merchant, orb visuals) match that player's active
/// skin while preserving the canonical <c>SceneFilePath</c> for vanilla and code-driven skins.
///
/// <para>
/// The game preloads room scenes once per room under the canonical path in
/// <see cref="PreloadManager"/>.Cache. When a player's active skin actually ships that canonical
/// scene, we temporarily prime the cache with the skin's isolated scene and restore the previous
/// entry on disposal. When a player uses vanilla or a code-driven skin (such as
/// <c>RedHoodNecrobinder</c>, which matches <c>Node.SceneFilePath</c> against the canonical path
/// inside <c>SceneTree.NodeAdded</c>), we never alias the canonical scene—and if the shared cache
/// is currently occupied by another player's resource-backed scene pack, we temporarily swap in a
/// clean vanilla scene for this instantiation and restore both the canonical <c>SceneFilePath</c>
/// (before <c>AddChild</c>) and the shared cache entry (on disposal).
/// </para>
/// </summary>
internal sealed class RemoteRoomSceneLease : IDisposable
{
    private static readonly HashSet<string> Reported = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _path;
    private readonly PackedScene? _previous;
    private readonly bool _applied;

    internal bool ExpectsCanonicalScenePath { get; }

    private RemoteRoomSceneLease(string path, PackedScene? previous, bool applied, bool expectsCanonicalScenePath)
    {
        _path = path;
        _previous = previous;
        _applied = applied;
        ExpectsCanonicalScenePath = expectsCanonicalScenePath;
    }

    internal static RoomSceneLeaseAction DecideSceneLease(
        string? displayedSelection,
        bool selectedProvidesScene,
        bool hasBaseGameScene,
        bool cacheProvenBaseGame)
    {
        var isNonBase = !string.IsNullOrWhiteSpace(displayedSelection) &&
                        !displayedSelection.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase);
        if (isNonBase && selectedProvidesScene)
        {
            return RoomSceneLeaseAction.SwapToSkinScene;
        }

        if (!hasBaseGameScene)
        {
            return RoomSceneLeaseAction.KeepCached;
        }

        return cacheProvenBaseGame
            ? RoomSceneLeaseAction.KeepCached
            : RoomSceneLeaseAction.SwapToVanillaScene;
    }

    public static RemoteRoomSceneLease? Begin(Player? player, string? scenePath, string kind)
    {
        if (player == null || string.IsNullOrWhiteSpace(scenePath))
        {
            return null;
        }

        try
        {
            var groupId = Ui.ContextualSkinControls.FindGroup(
                player.Character.Id.Entry,
                player.Character.GetType().Name)?.Id;
            if (groupId == null)
            {
                return null;
            }

            var selection = SkinService.GetDisplayedSelection(groupId);
            var selectedProvidesScene =
                !string.IsNullOrWhiteSpace(selection) &&
                !selection.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
                SkinService.SelectedSkinProvidesResource(groupId, scenePath);

            PackedScene? previous;
            try
            {
                previous = PreloadManager.Cache.GetScene(scenePath);
            }
            catch
            {
                previous = null;
            }

            var hasBaseGameScene = SkinService.HasBaseGameResource(scenePath);
            var cacheProvenBaseGame = hasBaseGameScene &&
                                      SkinService.IsProvenBaseGameScene(scenePath, previous);
            var action = DecideSceneLease(
                selection,
                selectedProvidesScene,
                hasBaseGameScene,
                cacheProvenBaseGame);
            if (action == RoomSceneLeaseAction.KeepCached)
            {
                return null;
            }

            if (action == RoomSceneLeaseAction.SwapToVanillaScene)
            {
                var vanilla = SkinService.LoadCanonicalBaseSceneForLease(scenePath);
                if (vanilla == null)
                {
                    return null;
                }

                if (ReferenceEquals(vanilla, previous))
                {
                    return new RemoteRoomSceneLease(scenePath, previous, applied: false, expectsCanonicalScenePath: true);
                }

                GlobalResourceWrites.SetPreloadAsset(GlobalWriteSite.A25, PreloadManager.Cache, scenePath, vanilla, restoring: true);
                if (Reported.Add(groupId + "\nvanilla\n" + scenePath))
                {
                    ModLog.Info(
                        $"联机{kind}场景已临时恢复规范原版：“{groupId}”的玩家使用 {selection}，" +
                        $"该皮肤未自带替换场景且共享缓存未证实为游戏原包（{scenePath}）。");
                }

                return new RemoteRoomSceneLease(scenePath, previous, applied: true, expectsCanonicalScenePath: true);
            }

            var resolved = SkinService.GetOrLoadRuntimeScene(groupId, scenePath);
            if (resolved == null || ReferenceEquals(resolved, previous))
            {
                return null;
            }

            GlobalResourceWrites.SetPreloadAsset(GlobalWriteSite.A25, PreloadManager.Cache, scenePath, resolved);
            if (Reported.Add(groupId + "\n" + scenePath))
            {
                ModLog.Info(
                    $"联机{kind}场景已切换：“{groupId}”的玩家使用 {selection}，" +
                    $"房间场景取皮肤资源而不是共享缓存（{scenePath}）。");
            }

            return new RemoteRoomSceneLease(scenePath, previous, applied: true, expectsCanonicalScenePath: false);
        }
        catch (Exception exception)
        {
            ModLog.Warn($"联机{kind}场景切换失败：" + exception.GetBaseException().Message);
            return null;
        }
    }

    internal static void RestoreCanonicalSceneFilePathIfNeeded(
        Node? node,
        string? canonicalScenePath,
        RemoteRoomSceneLease? lease = null)
    {
        if (node == null || string.IsNullOrWhiteSpace(canonicalScenePath))
        {
            return;
        }

        var current = node.SceneFilePath;
        if (string.Equals(current, canonicalScenePath, StringComparison.Ordinal))
        {
            return;
        }

        if (lease?.ExpectsCanonicalScenePath == true ||
            (!string.IsNullOrEmpty(current) &&
             NonCombatSceneIdentity.Resolve(current).Equals(canonicalScenePath, StringComparison.Ordinal)))
        {
            node.SceneFilePath = canonicalScenePath;
        }
    }

    public void Dispose()
    {
        if (!_applied)
        {
            return;
        }

        try
        {
            if (_previous != null && GodotObject.IsInstanceValid(_previous))
            {
                GlobalResourceWrites.SetPreloadAsset(GlobalWriteSite.A26, PreloadManager.Cache, _path, _previous, restoring: true);
            }
        }
        catch
        {
            // Restoring the world's cache is best effort; the node already has its own scene.
        }
    }

    /// <summary>
    /// Same trick for a canonical <b>texture</b> the provider overrides (orb icons, card frames,
    /// UI art): serve the owner's skin texture for this one lookup, then restore the shared entry.
    /// </summary>
    internal static IDisposable? BeginTexture(Player? player, string? texturePath, string kind)
    {
        if (player == null || string.IsNullOrWhiteSpace(texturePath))
        {
            return null;
        }

        try
        {
            var groupId = Ui.ContextualSkinControls.FindGroup(
                player.Character.Id.Entry,
                player.Character.GetType().Name)?.Id;
            if (groupId == null)
            {
                return null;
            }

            var selection = SkinService.GetDisplayedSelection(groupId);
            if (string.IsNullOrWhiteSpace(selection) ||
                selection.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
                !SkinService.SelectedSkinProvidesResource(groupId, texturePath))
            {
                return null;
            }

            Resource? previous = null;
            try
            {
                previous = PreloadManager.Cache.GetAsset<Resource>(texturePath);
            }
            catch
            {
                // Not cached yet is fine.
            }

            var resolved = SkinService.GetOrLoadRuntimeResource(groupId, texturePath);
            if (resolved == null || ReferenceEquals(resolved, previous))
            {
                return null;
            }

            GlobalResourceWrites.SetPreloadAsset(GlobalWriteSite.A27, PreloadManager.Cache, texturePath, resolved);
            if (Reported.Add(groupId + "\n" + texturePath))
            {
                ModLog.Info(
                    $"联机{kind}已切换：“{groupId}”的玩家使用 {selection}，" +
                    $"该资源取皮肤包而不是原版（{texturePath}）。");
            }

            return new RemoteTextureLease(texturePath, previous as Texture2D);
        }
        catch (Exception exception)
        {
            ModLog.Warn($"联机{kind}切换失败：" + exception.GetBaseException().Message);
            return null;
        }
    }

    private sealed class RemoteTextureLease(string path, Texture2D? previous) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (previous != null && GodotObject.IsInstanceValid(previous))
                {
                    GlobalResourceWrites.SetPreloadAsset(GlobalWriteSite.A28, PreloadManager.Cache, path, previous, restoring: true);
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }
}
