using STS2SkinChanger.Catalog;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

internal static class SkinOptionStylePolicy
{
    public static bool IsAccented(string optionId) =>
        optionId is SkinService.InheritCardSelectionId or SkinService.InheritMonsterSelectionId or SkinService.InheritEventSelectionId ||
        // Accent "Follow character skin" consistently with "Game default" across CharacterAppearanceScreen
        // and AncientCompendium now that companion follow-owner is exposed in combat (godot.log:L3224).
        (!string.IsNullOrEmpty(optionId) && OstySkinChoices.IsFollowOwner(optionId)) ||
        optionId == SkinCatalog.BaseOptionId ||
        optionId == VakuuVanillaArt.EasterEggId ||
        optionId == BackgroundSkinPolicy.ModDefaultId ||
        !WorkshopCatalogPolicy.IsSkinChoice(optionId) ||
        RandomCharacterSkinPolicy.IsRandom(optionId) ||
        CharacterSkinBundlePolicy.TryGetSelectionBundleName(optionId, out _);
}
