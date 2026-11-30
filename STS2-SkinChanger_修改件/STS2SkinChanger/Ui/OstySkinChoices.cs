using Godot;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

// One list and one saved selection for character select and the creature compendium.
internal static class OstySkinChoices
{
    internal static string GroupId => SkinService.CompanionGroupIds.FirstOrDefault() ?? "osty";

    /// <summary>“跟随角色皮肤”：随从外观由主人当前皮肤推导，是从未手动选过随从时的默认状态。</summary>
    internal const string FollowOwnerOptionId = "__follow_owner__";

    internal static bool IsFollowOwner(string optionId) =>
        optionId.Equals(FollowOwnerOptionId, StringComparison.OrdinalIgnoreCase);

    internal static string Current(string groupId) => SkinService.GetCompanionRandomEnabled(groupId)
        ? RandomCharacterSkinPolicy.OptionId
        : !SkinService.Config.CompanionSelectionDecoupled
            ? FollowOwnerOptionId
        : PoroVariantBridge.CurrentOptionId is { Length: > 0 } poro
            ? poro
            : string.IsNullOrEmpty(SkinService.Config.CompanionImpostorSkinId)
                ? SkinService.GetCompanionSelection(groupId)
                : OstyImpostorBridge.CreateOptionId(SkinService.Config.CompanionImpostorSkinId!);

    internal static void Populate(OptionButton dropdown, string groupId)
    {
        dropdown.GetPopup().Hide();
        SkinChoiceDimming.Bind(dropdown, null);
        dropdown.Clear();
        dropdown.AddItem(ModLocalization.Get(ModText.CompanionFollowOwner));
        dropdown.SetItemMetadata(0, FollowOwnerOptionId);
        dropdown.AddItem(ModLocalization.Get(ModText.GameDefault));
        dropdown.SetItemMetadata(1, SkinCatalog.BaseOptionId);
        var group = SkinService.Catalog?.Groups.FirstOrDefault(g => g.Id == groupId);
        foreach (var option in group?.Options ?? [])
        {
            var i = dropdown.ItemCount;
            dropdown.AddItem(ModLocalization.DisplayOptionName(option.Name));
            dropdown.SetItemMetadata(i, option.Id);
        }
        foreach (var option in OstyImpostorBridge.Options)
        {
            var i = dropdown.ItemCount;
            dropdown.AddItem(option.Name);
            dropdown.SetItemMetadata(i, OstyImpostorBridge.CreateOptionId(option.Id));
        }
        if (PoroVariantBridge.AvailableFor(groupId))
        {
            foreach (var option in PoroVariantBridge.Options)
            {
                var i = dropdown.ItemCount;
                dropdown.AddItem(option.Name);
                dropdown.SetItemMetadata(i, option.OptionId);
            }
        }
        if (dropdown.ItemCount > 2)
        {
            var i = dropdown.ItemCount;
            dropdown.AddItem(ModLocalization.Get(ModText.RandomCharacterSkin));
            dropdown.SetItemMetadata(i, RandomCharacterSkinPolicy.OptionId);
        }
        SkinWorkshopEntry.Append(dropdown, characterPopup: true);
        var current = Current(groupId);
        dropdown.Select(Enumerable.Range(0, dropdown.ItemCount)
            .FirstOrDefault(i => dropdown.GetItemMetadata(i).AsString().Equals(current, StringComparison.OrdinalIgnoreCase)));
    }

    internal static bool Apply(string groupId, string optionId)
    {
        if (RandomCharacterSkinPolicy.IsRandom(optionId)) return SkinService.SetCompanionRandomEnabled(groupId, true);
        if (IsFollowOwner(optionId)) return SkinService.RestoreCompanionFollow(groupId);
        SkinService.ClearCompanionRandom();
        return SkinService.ApplyCompanionSelection(groupId, optionId);
    }
}
