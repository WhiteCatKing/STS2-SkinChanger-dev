using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

/// <summary>
/// Covers <see cref="SummonModCompat.ResolveOwnsBody"/> and <see cref="SummonModCompat.ResolveMustDefer"/>
/// across adapter-backed and adapter-less independent summon mods so Follow-Owner mode never blocks
/// in-run owner skin switches or strips companion PCK overlays
/// (godot.log:L2995, L4726, L4770; godot2026-11-30T21.03.54.log:L2997, L3095).
/// </summary>
internal static class CompanionImpostorFollowOwnershipTests
{
    internal static void Run()
    {
        // Case 1: No independent summon body owner installed.
        Require(!SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: false,
                hasUnadaptedBodyOwner: false,
                isDecoupled: false,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: SkinCatalog.BaseOptionId),
            "未安装独立随从 Mod 时，不应判定为第三方占有本体。");
        Require(!SummonModCompat.ResolveMustDefer(
                hasBodyOwner: false,
                hasUnadaptedBodyOwner: false,
                isDecoupled: false,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false),
            "未安装独立随从 Mod 时，不应让出随从分组。");

        // Case 2: Provider companion variant selected (e.g. Poro) drawn on native Osty body.
        foreach (var unadapted in new[] { false, true })
        {
            Require(!SummonModCompat.ResolveOwnsBody(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: unadapted,
                    isDecoupled: true,
                    hasProviderVariant: true,
                    impostorSkinSelected: false,
                    anyAdapterActive: true,
                    groupSelection: SkinCatalog.BaseOptionId),
                "选择提供者随从变体时，本体由本 Mod 绘制，第三方不应占坑。");
            Require(!SummonModCompat.ResolveMustDefer(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: unadapted,
                    isDecoupled: false,
                    hasProviderVariant: true,
                    impostorSkinSelected: false,
                    anyAdapterActive: true),
                "选择提供者随从变体时，不应把随从分组让给第三方。");
        }

        // Case 3: Player explicitly selected an adapter-backed impostor skin.
        Require(SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: true,
                anyAdapterActive: true,
                groupSelection: SkinCatalog.BaseOptionId),
            "玩家明确选中独立随从 Mod 皮肤时，必须由第三方占有本体。");
        Require(!SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: true,
                anyAdapterActive: true),
            "已解耦且随从组为 __base__ 时，选中独立 Mod 皮肤不需要额外 MustDefer。");
        Require(SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: false,
                hasProviderVariant: false,
                impostorSkinSelected: true,
                anyAdapterActive: true),
            "若配置中未解耦但选中了独立 Mod 皮肤，仍应让出随从资源避免双骨骼冲突。");

        // Case 4a: Adapter-backed mod installed + Follow-Owner mode after ApplyQuiet(null)
        // (godot.log:L2995, L4726, L4770; godot2026-11-30T21.03.54.log:L2997, L3095).
        // Runtime-provider owner packs keep osty at __base__, while PCK packs select a pack ID.
        foreach (var followSelection in new[] { SkinCatalog.BaseOptionId, "PackWithCompanionPck" })
        {
            Require(!SummonModCompat.ResolveOwnsBody(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: false,
                    isDecoupled: false,
                    hasProviderVariant: false,
                    impostorSkinSelected: false,
                    anyAdapterActive: false,
                    groupSelection: followSelection),
                $"跟随角色皮肤且已适配独立 Mod 已静音时（selection={followSelection}），不应阻止局内重建随从。");
            Require(!SummonModCompat.ResolveMustDefer(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: false,
                    isDecoupled: false,
                    hasProviderVariant: false,
                    impostorSkinSelected: false,
                    anyAdapterActive: false),
                $"跟随角色皮肤且已适配独立 Mod 已静音时（selection={followSelection}），不应从视觉选择中剔除随从分组。");
        }

        // Case 4b: Adapter-backed mod installed + explicit Game Default (decoupled, __base__, impostor silenced).
        Require(!SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: SkinCatalog.BaseOptionId),
            "显式选择游戏默认且已适配独立 Mod 已静音时，不应再判定为第三方占有本体。");
        Require(!SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false),
            "显式选择游戏默认时不应触发 MustDefer。");

        // Case 4c: Adapter-backed mod installed + untouched startup config while provider still holds
        // its own active custom skin (!isDecoupled, anyAdapterActive == true).
        foreach (var selection in new[] { SkinCatalog.BaseOptionId, "PackWithCompanionPck" })
        {
            Require(SummonModCompat.ResolveOwnsBody(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: false,
                    isDecoupled: false,
                    hasProviderVariant: false,
                    impostorSkinSelected: false,
                    anyAdapterActive: true,
                    groupSelection: selection),
                "首次启动未解耦且第三方适配器自身仍激活自定义皮肤时，必须继续保护其本体。");
            Require(SummonModCompat.ResolveMustDefer(
                    hasBodyOwner: true,
                    hasUnadaptedBodyOwner: false,
                    isDecoupled: false,
                    hasProviderVariant: false,
                    impostorSkinSelected: false,
                    anyAdapterActive: true),
                "首次启动未解耦且第三方适配器自身仍激活自定义皮肤时，必须让出随从资源避免双骨骼冲突。");
        }

        // Case 4d: Adapter-backed mod installed + PCK companion pack manually selected.
        Require(!SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: "PackWithCompanionPck"),
            "手动选择 PCK 随从皮肤包时，第三方适配器不应占有本体。");
        Require(!SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: false,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false),
            "手动选择 PCK 随从皮肤包时不应触发 MustDefer。");

        // Case 5: Adapter-less third-party summon body owner mod MUST remain safely protected.
        Require(SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: true,
                isDecoupled: false,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: SkinCatalog.BaseOptionId),
            "无适配器第三方随从 Mod 在未解耦且 __base__ 时必须保持安全让位。");
        Require(SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: true,
                isDecoupled: false,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false),
            "无适配器第三方随从 Mod 在未解耦时必须保持 MustDefer=true。");
        Require(SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: true,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: SkinCatalog.BaseOptionId),
            "无适配器第三方随从 Mod 无法被 ApplyQuiet 关闭，随从组为 __base__ 时仍须保护其本体。");
        Require(!SummonModCompat.ResolveOwnsBody(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: true,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false,
                groupSelection: "PackWithCompanionPck"),
            "存在无适配器第三方 Mod 但玩家已解耦并选了明确皮肤包时，不应阻止皮肤包接管。");
        Require(!SummonModCompat.ResolveMustDefer(
                hasBodyOwner: true,
                hasUnadaptedBodyOwner: true,
                isDecoupled: true,
                hasProviderVariant: false,
                impostorSkinSelected: false,
                anyAdapterActive: false),
            "存在无适配器第三方 Mod 但玩家已解耦时，MustDefer 应为 false。");

        Console.WriteLine("Companion impostor follow ownership tests passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
