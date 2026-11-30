using System.Reflection;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

/// <summary>
/// Every manual companion choice keeps the companion out of the owner's node-ready replay.
/// The independent companion Mod skin, a provider variant and an explicit "game default" all keep
/// the companion group at <c>__base__</c>; treating them as "follows the owner" replayed a
/// whole-character pack's NCreature._Ready on the rebuilt Osty, which hid the chosen body
/// (BlueWitchNecrobinder 2.0.4, 2026-11-30). Follow mode must still let the owner's pack draw it.
/// </summary>
internal static class CompanionManualChoiceTests
{
    internal static void Run()
    {
        var method = typeof(SkinService).Assembly
            .GetType("STS2SkinChanger.Ui.CharacterAppearanceRuntime", throwOnError: true)!
            .GetMethod("PetGroupOwnsProvider", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("缺少 CharacterAppearanceRuntime.PetGroupOwnsProvider。");
        bool Owns(string? groupId) => (bool)method.Invoke(null, [groupId])!;

        var config = SkinService.Config;
        var oldDecoupled = config.CompanionSelectionDecoupled;
        var oldImpostor = config.CompanionImpostorSkinId;
        var oldVariant = config.CompanionProviderVariantId;
        var oldSelection = config.GetSelection("osty");
        try
        {
            void Set(bool decoupled, string? impostor, string? variant, string selection)
            {
                config.CompanionSelectionDecoupled = decoupled;
                config.CompanionImpostorSkinId = impostor;
                config.CompanionProviderVariantId = variant;
                config.Selections["osty"] = selection;
            }

            Set(decoupled: false, impostor: null, variant: null, SkinCatalog.BaseOptionId);
            Require(!Owns("osty"), "跟随角色皮肤时，随从外观仍由主人的皮肤包负责，必须继续回放主人的外观初始化。");

            Set(decoupled: true, impostor: null, variant: null, SkinCatalog.BaseOptionId);
            Require(Owns("osty"), "玩家手动选了“游戏默认”骨手，主人的整包皮肤不能再把骨手画成它自己的。");

            Set(decoupled: true, impostor: "OstyDefectImpostor.ground_defect", variant: null, SkinCatalog.BaseOptionId);
            Require(Owns("osty"), "选了独立随从 Mod 的骨手（鸡煲）时，不能回放主人的外观初始化把它盖掉。");

            Set(decoupled: true, impostor: null, variant: "redhood_bot01", SkinCatalog.BaseOptionId);
            Require(Owns("osty"), "选了提供者随从变体（魄罗）时，不能回放主人的外观初始化把它盖掉。");

            Set(decoupled: true, impostor: null, variant: null, "Moe-Necrobinder");
            Require(Owns("osty"), "单独选了骨手皮肤时，随从外观归这个皮肤。");

            Require(!Owns(null) && !Owns(string.Empty), "没有分组的召唤物不归任何随从选择。");
        }
        finally
        {
            config.CompanionSelectionDecoupled = oldDecoupled;
            config.CompanionImpostorSkinId = oldImpostor;
            config.CompanionProviderVariantId = oldVariant;
            config.Selections["osty"] = oldSelection;
        }

        Console.WriteLine("Companion manual choice tests passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
