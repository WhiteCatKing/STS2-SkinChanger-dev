using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

// Providers may write directly to these TextureRects from their own run or
// vote refreshes. Keep the local manual choice on the individual widget.
[HarmonyPatch(typeof(TextureRect), nameof(TextureRect.SetTexture))]
internal static class ManualTeammatePortrait
{
    private sealed record Selection(Player Player, Texture2D Texture)
    {
        public bool ReportedWrite { get; set; }
    }

    private static readonly ConditionalWeakTable<TextureRect, Selection> Selections = new();

    internal static void Set(TextureRect icon, Player player, Texture2D texture)
    {
        Selections.Remove(icon);
        if (MultiplayerSkinSync.HasManualTeammateSkin(player))
            Selections.Add(icon, new Selection(player, texture));
        icon.Texture = texture;
    }

    [HarmonyPriority(Priority.Last)]
    private static bool Prefix(TextureRect __instance, Texture2D? __0)
    {
        if (!Selections.TryGetValue(__instance, out var selection) ||
            !MultiplayerSkinSync.HasManualTeammateSkin(selection.Player) ||
            ReferenceEquals(__0, selection.Texture) ||
            !GodotObject.IsInstanceValid(selection.Texture))
            return true;

        if (!selection.ReportedWrite)
        {
            selection.ReportedWrite = true;
            var caller = new StackTrace().GetFrames()
                .Select(frame => frame.GetMethod())
                .FirstOrDefault(method => method?.DeclaringType is { } owner &&
                    owner.Assembly != typeof(ManualTeammatePortrait).Assembly &&
                    owner.Assembly != typeof(TextureRect).Assembly);
            ModLog.Info($"Manual teammate portrait retained instead of an overwrite from {caller?.DeclaringType?.FullName}.{caller?.Name}.");
        }

        return false;
    }
}
