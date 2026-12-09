namespace STS2SkinChanger.Catalog;

internal sealed partial class SkinCatalog
{
    internal static bool IsMerchantAppearanceGroup(string id) =>
        id is "merchant" or "fake_merchant_monster" or "blitz_merchant";

    internal static bool IsBlitzMerchantOwnedRoot(string sourcePath)
    {
        var path = StripResourceRedirectSuffix(NormalizeTakeoverPath(sourcePath));
        return path.StartsWith("res://animations/backgrounds/blitz_merchant_room/", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("res://scenes/rooms/blitz_merchant_room.tscn", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("res://scenes/rooms/blitz_merchant_button.tscn", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("res://scenes/rooms/blitz_merchant.tscn", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("res://scenes/merchant/blitz_merchant_entry.tscn", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("res://images/vfx/fire/fire_base_blitz_merchant.png", StringComparison.OrdinalIgnoreCase);
    }

    // A package remains selectable in every merchant family, but missing art is a native
    // fallback option, never a runtime provider that can replay the wrong room's callbacks.
    internal static void AddMerchantVariantFallbackOptions(IDictionary<string, SkinGroup> groups)
    {
        var ids = new[] { "merchant", "fake_merchant_monster" };
        var existingBlitz = Core.MerchantVariantScenes.HasBlitz &&
                            groups.TryGetValue(Core.MerchantVariantScenes.BlitzEntryId, out var existingBlitzGroup)
            ? existingBlitzGroup.Options
            : [];
        var originals = ids.Where(groups.ContainsKey).SelectMany(id => groups[id].Options)
            .Concat(existingBlitz)
            .Where(o => !o.IsMerchantVariantFallback)
            .GroupBy(o => o.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                if (!group.Skip(1).Any())
                    return first;
                var mergedAssets = group
                    .SelectMany(o => o.Assets)
                    .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(pairs => pairs.Key, pairs => pairs.Last().Value, StringComparer.OrdinalIgnoreCase);
                return first with { Assets = mergedAssets };
            })
            .ToArray();
        if (originals.Length == 0) return;
        if (Core.MerchantVariantScenes.HasBlitz)
        {
            const string blitz = "blitz_merchant";
            // 部件接管选项覆盖的是各商人房间共用的原版资源（例如商店的手）：复制进闪电商人
            // 分组只会多出一个等价下拉项，还会让只做部件接管的风格包同时出现在两个分组里、
            // 被当成完整的商人皮肤。它留在 merchant 分组就够，闪电商人这里只列真正的整包外观。
            // 极速商人与普通商人按各自拥有的原版根路径隔离，避免普通商店手部等共用根被互相覆写。
            var blitzOptions = originals.Where(option => !option.IsBaselinePartOverride).ToArray();
            if (blitzOptions.Length > 0)
            {
                var group = new SkinGroup(blitz, Core.ModLocalization.BlitzMerchantTitle);
                foreach (var option in blitzOptions)
                {
                    var blitzAssets = option.Assets
                        .Where(pair => IsBlitzMerchantOwnedRoot(pair.Key))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                    group.Options.Add(option with { Assets = blitzAssets });
                }
                groups[blitz] = group;
            }

            if (groups.TryGetValue("merchant", out var merchantGroup))
            {
                for (var i = 0; i < merchantGroup.Options.Count; i++)
                {
                    var option = merchantGroup.Options[i];
                    if (option.IsMerchantVariantFallback || !option.Assets.Keys.Any(IsBlitzMerchantOwnedRoot))
                        continue;

                    var ordinaryAssets = option.Assets
                        .Where(pair => !IsBlitzMerchantOwnedRoot(pair.Key))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                    merchantGroup.Options[i] = ordinaryAssets.Count > 0
                        ? option with { Assets = ordinaryAssets }
                        : option with
                        {
                            Assets = ordinaryAssets,
                            IsRuntimeProvider = false,
                            IsDirectCharacterRuntimeProvider = false,
                            UsesPrivateMerchantRoomCallback = false,
                            IsMerchantVariantFallback = true
                        };
                }
            }
        }

        foreach (var id in ids)
        {
            if (!groups.TryGetValue(id, out var group))
                groups[id] = group = new SkinGroup(id, DisplayName(id));
            foreach (var option in originals)
            {
                if (group.Options.Any(o => o.Id.Equals(option.Id, StringComparison.OrdinalIgnoreCase))) continue;
                group.Options.Add(option with { Assets = new Dictionary<string, ResourceAsset>(), IsRuntimeProvider = false,
                    IsDirectCharacterRuntimeProvider = false, UsesPrivateMerchantRoomCallback = false,
                    IsMerchantVariantFallback = true });
            }
        }
    }
}
