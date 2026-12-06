using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

// Providers may write directly to these TextureRects from their own run or
// vote refreshes. Keep the confirmed per-version choice on each individual widget.
[HarmonyPatch(typeof(TextureRect), nameof(TextureRect.SetTexture))]
internal static class ManualTeammatePortrait
{
    private sealed record Selection(
        ulong PlayerNetId,
        long RunEpoch,
        long SelectionVersion,
        Texture2D Texture,
        string Source)
    {
        public bool ReportedWrite { get; set; }
    }

    private static readonly ConditionalWeakTable<TextureRect, Selection> Selections = new();

    internal static void Set(TextureRect icon, Player player, Texture2D texture) =>
        Set(
            icon,
            player.NetId,
            texture,
            confirmedOwnership: MultiplayerSkinSync.HasManualTeammateSkin(player),
            source: "LegacyPlayerSet");

    internal static void Set(
        TextureRect icon,
        ulong playerNetId,
        Texture2D? texture,
        bool confirmedOwnership,
        string source)
    {
        Selections.Remove(icon);
        if (texture != null && confirmedOwnership && MultiplayerSkinSync.IsTeammateNetId(playerNetId))
        {
            var runEpoch = MultiplayerSkinSync.CurrentRunAppearanceEpoch;
            var selectionVersion = MultiplayerSkinSync.GetPlayerPortraitVersion(playerNetId);
            Selections.Add(icon, new Selection(playerNetId, runEpoch, selectionVersion, texture, source));
        }

        if (texture != null)
        {
            icon.Texture = texture;
        }
    }

    internal static void Clear(TextureRect icon) => Selections.Remove(icon);

    internal static bool Clear(TextureRect icon, out Texture2D? previousTexture)
    {
        if (Selections.TryGetValue(icon, out var existing))
        {
            previousTexture = existing.Texture;
            Selections.Remove(icon);
            return true;
        }

        previousTexture = null;
        return false;
    }

    [HarmonyPriority(Priority.Last)]
    private static bool Prefix(TextureRect __instance, Texture2D? __0)
    {
        if (!Selections.TryGetValue(__instance, out var selection))
        {
            return true;
        }

        if (!MultiplayerSkinSync.IsTeammateNetId(selection.PlayerNetId) ||
            selection.RunEpoch != MultiplayerSkinSync.CurrentRunAppearanceEpoch ||
            selection.SelectionVersion != MultiplayerSkinSync.GetPlayerPortraitVersion(selection.PlayerNetId) ||
            !GodotObject.IsInstanceValid(selection.Texture))
        {
            Selections.Remove(__instance);
            return true;
        }

        if (ReferenceEquals(__0, selection.Texture))
        {
            return true;
        }

        if (!selection.ReportedWrite)
        {
            selection.ReportedWrite = true;
            var caller = new StackTrace().GetFrames()
                .Select(frame => frame.GetMethod())
                .FirstOrDefault(method => method?.DeclaringType is { } owner &&
                    owner.Assembly != typeof(ManualTeammatePortrait).Assembly &&
                    owner.Assembly != typeof(TextureRect).Assembly);
            var callerName = caller == null
                ? "<unknown>"
                : $"{caller.DeclaringType?.FullName}.{caller.Name}";
            string controlName;
            try
            {
                controlName = GodotObject.IsInstanceValid(__instance) ? __instance.Name.ToString() : __instance.GetType().Name;
            }
            catch
            {
                controlName = __instance.GetType().Name;
            }
            ModLog.Info(
                $"[队友头像锁定] 已拦截覆盖：playerNetId={selection.PlayerNetId} " +
                $"runEpoch={selection.RunEpoch} selectionVersion={selection.SelectionVersion} " +
                $"source={selection.Source} control={controlName} caller={callerName}。");
        }

        return false;
    }
}
