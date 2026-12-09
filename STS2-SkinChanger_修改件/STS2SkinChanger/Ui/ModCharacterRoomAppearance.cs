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
        SkinService.Catalog?.HasModCharacterSkins(groupId) == true;

    private static bool Refresh(Player player, string groupId, Node2D root)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var selection = SkinService.GetDisplayedSelection(groupId);
        if (selection == SkinCatalog.BaseOptionId)
        {
            Restore(root);
            return true;
        }

        if (SkinService.Catalog?.GetModCharacterSkin(groupId, selection) is not { } skin) return false;
        if (Outfits.TryGetValue(root, out var current))
        {
            if (current.ProviderId == skin.ProviderId) return true;
            Restore(root);
        }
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
                // CreateVisuals already ran the selected skin's postfix inside this player's scope.
                if (AddedOutfit(donor) is not { } sprite) return false;
                sprite.GetParent()?.RemoveChild(sprite);
                sprite.Position = native.Position;
                sprite.Scale *= native.Scale;
                if (native.FlipH) sprite.Scale = new Vector2(-sprite.Scale.X, sprite.Scale.Y);
                sprite.ZIndex = native.ZIndex;
                holder.AddChild(sprite);
                var tint = native.SelfModulate;
                Outfits.Add(root, new Outfit(skin.ProviderId, native, sprite, tint));
                native.SelfModulate = new Color(tint.R, tint.G, tint.B, 0);
                ModLog.Info($"[新角色皮肤] 已在 {root.GetType().Name} 显示 {skin.ProviderName} 的待机模型。");
                return true;
            }
            finally { donor.Free(); }
        }
        catch (Exception exception)
        {
            ModLog.Warn($"[新角色皮肤] 刷新房间外观失败：{exception.GetBaseException().Message}");
            return false;
        }
    }

    private static void Restore(Node2D root)
    {
        if (!Outfits.TryGetValue(root, out var outfit)) return;
        if (GodotObject.IsInstanceValid(outfit.Original))
            outfit.Original.SelfModulate = outfit.OriginalTint;
        if (GodotObject.IsInstanceValid(outfit.Sprite))
        {
            outfit.Sprite.GetParent()?.RemoveChild(outfit.Sprite);
            outfit.Sprite.QueueFree();
        }
        Outfits.Remove(root);
        ModLog.Info($"[新角色皮肤] 已恢复 {root.GetType().Name} 原版模型。");
    }

    // The skin's visual postfix adds its own model under the detached battle model. Nodes from the
    // character scene are owned by it; a node added at runtime has no owner. Borrow it only when
    // exactly one such top-level Node2D exists; otherwise keep the room's native model.
    private static Node2D? AddedOutfit(Node donor)
    {
        var added = donor.FindChildren("*", "Node2D", recursive: true, owned: false).OfType<Node2D>()
            .Where(node => node.Owner == null && node.GetParent() is { } parent &&
                           (parent == donor || parent.Owner != null))
            .Take(3).ToArray();
        if (added.Length != 1)
            ModLog.Info($"[新角色皮肤] 借用房间外观需要恰好 1 个皮肤新增节点，实际 {added.Length} 个：" +
                        string.Join("、", added.Select(node => node.Name.ToString())) + "。保留原版模型。");
        return added.Length == 1 ? added[0] : null;
    }

    private sealed record Outfit(string ProviderId, Sprite2D Original, Node2D Sprite, Color OriginalTint);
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
