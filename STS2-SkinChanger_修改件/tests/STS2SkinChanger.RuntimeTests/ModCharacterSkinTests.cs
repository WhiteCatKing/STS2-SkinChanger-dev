using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;

namespace ModCharacterSkinFixtures;

internal static class ModCharacterSkinTests
{
    internal static void Run()
    {
        using var fixture = new Fixture();
        VerifyCharacterPacks(fixture);
        var contracts = SkinCatalog.ScanModCharacterSkins([fixture.CharacterPack, fixture.SkinPack]);
        var contract = contracts.Single();
        Require(contract.CharacterType == typeof(SwiftCharacter).FullName &&
                contract.VisualCallbacks.SetEquals([typeof(SwiftVisualPatch).FullName + ".Postfix"]),
            "识别必须锁定依赖包内的目标角色及对应 CreateVisuals 回调。");
        Require(Path.GetFileName(contract.PortraitPath) == "swiftPortrait.png" &&
                Path.GetFileName(contract.IconPath) == "swift_icon_small.png",
            "只识别 DLL 实际引用的立绘与选人图标。");
        Require(SkinCatalog.ScanModCharacterSkins([fixture.SkinPack]).Count == 0 &&
                SkinCatalog.ScanModCharacterSkins([fixture.CharacterPack, fixture.SkinPack with { Dependencies = [] }]).Count == 0,
            "缺少内容依赖或未声明对应依赖的 DLL 不得获得这个角色的皮肤选项。");

        using var catalog = SkinCatalog.Build(fixture.GamePack, [fixture.CharacterPack, fixture.SkinPack]);
        var originalGroups = catalog.Groups.ToArray();
        catalog.BindModCharacterSkins("IRONCLAD", contract.CharacterAssembly, contract.CharacterType);
        catalog.BindModCharacterSkins("IRON_CLAD", contract.CharacterAssembly, contract.CharacterType);
        Require(!catalog.HasModCharacterSkins("ironclad") && !catalog.HasModCharacterSkins("iron_clad") &&
                catalog.Groups.SequenceEqual(originalGroups),
            "新角色不能占用本体角色分组，也不能用下划线绕过已有角色 ID 的保护。");
        VerifyBinding(catalog, contract, "MODDED_SWIFT_PLAYER", fixture.SkinPack.Id);
        catalog.BindModCharacterSkins("MODDED_SWIF_T_PLAYER", contract.CharacterAssembly, contract.CharacterType);
        Require(!catalog.HasModCharacterSkins("modded_swif_t_player") &&
                catalog.Groups.Count == originalGroups.Length + 1,
            "两个角色 ID 归一化后相同，后登记的角色不能修改已有选项。");
    }

    private static void VerifyCharacterPacks(Fixture fixture)
    {
        var owner = fixture.CharacterPack with { CharacterModelIds = ["PACK-SWIFT", "IRON_CLAD"] };
        var path = Path.ChangeExtension(fixture.GamePack, ".skin.pck");
        PckArchive.Write(path, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/pack-swift.tscn"] = "[gd_scene format=3]"u8.ToArray(),
            ["res://scenes/creature_visuals/packswift.tscn"] = "[gd_scene format=3]"u8.ToArray(),
            ["res://scenes/creature_visuals/iron_clad.tscn"] = "[gd_scene format=3]"u8.ToArray(),
            ["res://scenes/creature_visuals/unrelated.tscn"] = "[gd_scene format=3]"u8.ToArray(),
            ["res://scenes/merchant/characters/pack-swift_merchant.tscn"] = "[gd_scene format=3]"u8.ToArray()
        });
        var one = fixture.SkinPack with { PckPath = path };
        var two = one with { Id = "SwiftAlternative", HasDll = false };
        var foreign = one with { Id = "Other", Dependencies = ["OtherOwner"] };
        using var catalog = SkinCatalog.Build(fixture.GamePack, [owner, one, two, foreign]);
        var group = catalog.Groups.Single(g => g.Id == "pack-swift");
        Require(group.Options.Select(o => o.Id).ToHashSet().SetEquals([one.Id, two.Id]) &&
                group.Options.All(o => o.Assets.Count == 2) &&
                !catalog.Groups.Any(g => g.Id is "iron_clad" or "packswift" or "unrelated"),
            "只有目标角色所属依赖的场景能建组，不重复加入别名或覆盖既有角色。");
        Require(catalog.UsesModCharacterNativeVisuals(group.Id, SkinCatalog.BaseOptionId) &&
                !catalog.UsesModCharacterNativeVisuals(group.Id, one.Id) &&
                !catalog.UsesModCharacterNativeVisuals(group.Id, two.Id),
            "外观场景切回原版时必须重新调用角色模组自己的模型工厂。");
        using var absent = SkinCatalog.Build(fixture.GamePack, [fixture.CharacterPack, one]);
        Require(!absent.Groups.Any(g => g.Id == "pack-swift"), "仅凭提供者文件名不能声明新角色。");
    }

    internal static void Audit(string providerRoot, string dependencyRoot)
    {
        var provider = new SkinModDescriptor("HornetPortraitBg", "大黄蜂娘化", null, false,
            providerRoot, true) { Dependencies = ["HornetMod"] };
        var character = new SkinModDescriptor("HornetMod", "大黄蜂", Path.Combine(dependencyRoot, "HornetMod.pck"),
            true, dependencyRoot, true);
        var contract = SkinCatalog.ScanModCharacterSkins([character, provider]).Single();
        Require(contract.VisualCallbacks.SetEquals(["HornetCreateVisualsPatch.Postfix"]),
            "工坊包必须只放行模型后置，选角延时和战斗生命周期回调不在放行表中。");
        Require(Path.GetFileName(contract.PortraitPath) == "silentPortrait2.png" &&
                Path.GetFileName(contract.IconPath) == "hornet_icon_small.png",
            "工坊包的实际立绘和图标路径应能静态发现。");
        var probe = SkinCatalog.ProbeSkinProviders([character, provider]).Single(item => item.Id == provider.Id);
        Require(probe.VisualGroupCount == 1 && !probe.IsBaselinePartTakeover,
            "工坊包必须作为可选皮肤接管，避免 DLL 整体初始化。");
        var compatibility = ProviderAssemblyCompatibility.PrepareForCurrentGame(
            Path.Combine(providerRoot, "HornetPortraitBg.dll"));
        using var rewritten = compatibility.Assembly;
        Require(compatibility.Report.Failure == null && rewritten == null,
            "该皮肤通过物理程序集路径定位独立 Spine 文件，实包审计必须使用作者 DLL 原路径。"
            + compatibility.Report);

        using var fixture = new Fixture();
        using var catalog = SkinCatalog.Build(fixture.GamePack, [character, provider]);
        VerifyBinding(catalog, contract, "HORNET_MOD_CHARACTER_HORNET_MOD_CHARACTER", provider.Id);
        Console.WriteLine($"{contract.CharacterAssembly}/{contract.CharacterType} => {provider.Id} ({contract.VisualCallbacks.Single()})");
    }

    private static void VerifyBinding(SkinCatalog catalog, ModCharacterSkin contract, string modelId, string providerId)
    {
        var groupId = modelId.ToLowerInvariant();
        catalog.BindModCharacterSkins(modelId, "WrongAssembly", contract.CharacterType);
        catalog.BindModCharacterSkins(modelId, contract.CharacterAssembly, "WrongCharacter");
        Require(!catalog.HasModCharacterSkins(groupId), "角色的程序集和类型必须同时匹配。");
        catalog.BindModCharacterSkins(modelId, contract.CharacterAssembly, contract.CharacterType);
        catalog.BindModCharacterSkins(modelId, contract.CharacterAssembly, contract.CharacterType);
        Require(catalog.Groups.Single(group => group.Id == groupId).Options.Single().Id == providerId &&
                catalog.IsCharacterAppearanceGroup(groupId) && catalog.IsRuntimeProviderOption(groupId, providerId),
            "模型注册后的完整 ID 必须映射到唯一的角色外观选项。");
        Require(catalog.GetModCharacterSkin(groupId, providerId) != null &&
                catalog.GetModCharacterSkin(groupId, SkinCatalog.BaseOptionId) == null,
            "选择原版应移除独立立绘、图标与模型回调的路由。");
        Require(catalog.UsesModCharacterNativeVisuals(groupId, providerId) &&
                catalog.UsesModCharacterNativeVisuals(groupId, SkinCatalog.BaseOptionId) &&
                !catalog.UsesModCharacterNativeVisuals("ironclad", SkinCatalog.BaseOptionId) &&
                !catalog.UsesModCharacterNativeVisuals(groupId, "another-resource-skin"),
            "新角色独立皮肤和默认模型应使用作者的场景入口，原版角色及其他资源选项应走原有路径。");
        var selections = new Dictionary<string, string> { [groupId] = providerId };
        Require(catalog.GetSelectedDirectCharacterRuntimeProviders(selections).Count == 0 &&
                !catalog.ProviderUsesFullRuntime(providerId),
            "局部 CreateVisuals 回调不能启用整个作者 DLL 的生命周期补丁。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("sc-custom-character-");

        internal Fixture()
        {
            var path = typeof(SwiftCharacter).Assembly.Location;
            var assets = Directory.CreateDirectory(Path.Combine(_root.FullName, "assets")).FullName;
            File.Copy(path, Path.Combine(_root.FullName, "ModCharacterSkinFixtures.dll"));
            File.Copy(path, Path.Combine(_root.FullName, "SwiftAppearance.dll"));
            foreach (var image in new[] { "swiftPortrait.png", "swift_icon_small.png", $"unreferencedPortrait-{Guid.NewGuid():N}.png" })
                File.WriteAllBytes(Path.Combine(assets, image), []);
            PckArchive.Write(GamePack, new Dictionary<string, byte[]>
            {
                ["res://localization/eng/characters.json"] = "{}"u8.ToArray(),
                ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene format=3]"u8.ToArray()
            });
        }

        internal string GamePack => Path.Combine(_root.FullName, "game.pck");
        internal SkinModDescriptor CharacterPack =>
            new("ModCharacterSkinFixtures", "Swift", null, true, _root.FullName, true);
        internal SkinModDescriptor SkinPack =>
            new("SwiftAppearance", "Swift Appearance", null, false, _root.FullName, true)
            {
                Dependencies = ["ModCharacterSkinFixtures"]
            };

        public void Dispose() => _root.Delete(recursive: true);
    }
}

[AttributeUsage(AttributeTargets.Class)]
internal sealed class RegisterCharacterAttribute : Attribute;

[RegisterCharacter]
internal sealed class SwiftCharacter;

[HarmonyPatch(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals))]
internal static class SwiftVisualPatch
{
    [HarmonyPostfix]
    internal static void Postfix(CharacterModel __instance, ref NCreatureVisuals __result)
    {
        if (__instance.GetType().FullName == "ModCharacterSkinFixtures.SwiftCharacter")
            GC.KeepAlive(__result);
    }

    internal static string[] PresentationAssets() => ["CharArt", "swiftPortrait.png", "swift_icon_small.png"];
}
