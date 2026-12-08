using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Core.Features;

namespace STS2SkinChanger.Ui;

internal static class ModCharacterRoomAppearance
{
    private static readonly ConditionalWeakTable<Node2D, Outfit> Outfits = new();

    internal static bool TryRefreshMerchant(Player player, string groupId, out NMerchantCharacter? visual)
    {
        visual = null;
        if (!Supports(player.Character, groupId) ||
            NMerchantRoom.Instance?.PlayerVisuals.FirstOrDefault() is not { } root)
            return false;

        if (!Refresh(player, groupId, root)) return false;
        visual = root;
        return true;
    }

    internal static void RefreshRoomPlayer(Player player, Node2D root)
    {
        var groupId = player.Character.Id.Entry.ToLowerInvariant();
        if (Supports(player.Character, groupId))
            Refresh(player, groupId, root);
    }

    private static bool Supports(CharacterModel character, string groupId) =>
        character.GetType().Assembly != typeof(CharacterModel).Assembly &&
        character.Id.Entry.Equals(groupId, StringComparison.OrdinalIgnoreCase) &&
        SkinService.Catalog?.GetModCharacterSkin(groupId, HornetLooseSkin.ProviderId) is { } skin &&
        skin.CharacterType == character.GetType().FullName &&
        skin.CharacterAssembly == character.GetType().Assembly.GetName().Name;

    private static bool Refresh(Player player, string groupId, Node2D root)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var selection = SkinService.GetDisplayedSelection(groupId);
        if (selection == SkinCatalog.BaseOptionId)
        {
            if (Outfits.TryGetValue(root, out var outfit))
            {
                if (GodotObject.IsInstanceValid(outfit.Original))
                    outfit.Original.SelfModulate = outfit.OriginalTint;
                if (GodotObject.IsInstanceValid(outfit.Sprite))
                {
                    outfit.Sprite.GetParent()?.RemoveChild(outfit.Sprite);
                    outfit.Sprite.QueueFree();
                }
                Outfits.Remove(root);
                ModLog.Info($"[大黄蜂娘化] 已恢复 {root.GetType().Name} 原版模型。");
            }
            return true;
        }

        if (selection != HornetLooseSkin.ProviderId) return false;
        if (Outfits.TryGetValue(root, out _)) return true;
        try
        {
            var native = root.GetNodeOrNull<Sprite2D>("%Visuals") ??
                         root.FindChildren("*", "Sprite2D", recursive: true, owned: false)
                             .OfType<Sprite2D>().FirstOrDefault(sprite => sprite.Texture != null);
            if (native?.GetParent() is not { } holder) return false;

            // The room has its own native scene and UI. Borrow only the outfit sprite from a
            // detached model and leave the room's native hitbox, animations and ownership in place.
            var donor = player.Character.CreateVisuals();
            if (donor == null) return false;
            try
            {
                var visuals = donor;
                SkinService.TryApplyModCharacterVisualPostfix(groupId, player.Character, ref visuals);
                if (HornetLooseSkin.FindSprite(visuals) is not { } sprite) return false;
                sprite.GetParent()?.RemoveChild(sprite);
                sprite.Position = native.Position;
                sprite.Scale *= native.Scale;
                if (native.FlipH) sprite.Scale = new Vector2(-sprite.Scale.X, sprite.Scale.Y);
                sprite.ZIndex = native.ZIndex;
                holder.AddChild(sprite);
                var tint = native.SelfModulate;
                Outfits.Add(root, new Outfit(native, sprite, tint));
                native.SelfModulate = new Color(tint.R, tint.G, tint.B, 0);
                ModLog.Info($"[大黄蜂娘化] 已在 {root.GetType().Name} 显示皮肤待机模型。");
                return true;
            }
            finally { donor.Free(); }
        }
        catch (Exception exception)
        {
            ModLog.Warn($"[大黄蜂娘化] 刷新房间外观失败：{exception.GetBaseException().Message}");
            return false;
        }
    }

    private sealed record Outfit(Sprite2D Original, Node2D Sprite, Color OriginalTint);
}

[FeaturePatch(FeatureIds.Character)]
[HarmonyPatch(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter._Ready))]
internal static class ModCharacterRestSiteAppearancePatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NRestSiteCharacter __instance) =>
        UiInjectionGuard.Run("ModCharacterRestSiteAppearancePatch.Postfix", () =>
        {
            if (__instance.Player is { } player) ModCharacterRoomAppearance.RefreshRoomPlayer(player, __instance);
        });
}

[FeaturePatch(FeatureIds.Character)]
[HarmonyPatch(typeof(NMerchantRoom), nameof(NMerchantRoom._Ready))]
internal static class ModCharacterMerchantAppearancePatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NMerchantRoom __instance) =>
        UiInjectionGuard.Run("ModCharacterMerchantAppearancePatch.Postfix", () =>
        {
            if (!MerchantRuntimeAppearance.IsMerchantPreviewRoot(__instance) &&
                CharacterAppearanceRuntime.GetLocalPlayer() is { } player &&
                __instance.PlayerVisuals.FirstOrDefault() is { } root)
                ModCharacterRoomAppearance.RefreshRoomPlayer(player, root);
        });
}
