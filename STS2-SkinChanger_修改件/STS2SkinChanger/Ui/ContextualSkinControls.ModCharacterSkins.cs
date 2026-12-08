using Godot;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

internal static partial class ContextualSkinControls
{
    private static bool TryRebuildModCharacterDisplay(Control screen, CharacterModel character, string groupId)
    {
        if (character.GetType().Assembly == typeof(CharacterModel).Assembly ||
            !groupId.Equals(character.Id.Entry, StringComparison.OrdinalIgnoreCase) ||
            SkinService.Catalog?.HasModCharacterSkins(groupId) != true)
            return false;

        var skin = SkinService.GetSelectedModCharacterSkin(groupId);
        if (skin == null && SkinService.GetDisplayedSelection(groupId) != SkinCatalog.BaseOptionId)
            return false;

        var scene = ResourceLoader.Load<PackedScene>(character.CharacterSelectBg) ??
                    throw new AppearanceResourceUnavailableException("自定义角色的选人背景未就绪。");
        var portrait = skin?.PortraitPath is { } path
            ? SkinService.LoadModCharacterTexture(path) ??
              throw new AppearanceResourceUnavailableException("所选皮肤的立绘未就绪。")
            : null;
        ReplaceCharacterBackground(screen, character, scene);
        if (portrait != null && CharacterSelectScreenAccess.Background(screen) is { } host &&
            host.GetNodeOrNull<Control>(character.Id.Entry + "_bg") is { } background)
        {
            var portraits = EnumerateNodes(background).OfType<TextureRect>()
                .Where(node => node.Name == "CharArt").Take(2).ToArray();
            if (portraits.Length == 1) portraits[0].Texture = portrait;
        }
        RefreshCharacterButtonIcon(screen, character);
        return true;
    }
}
