using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;

internal static class AncientStartupPriorityTests
{
    private static readonly Assembly ModAssembly = typeof(STS2SkinChanger.Entry).Assembly;
    private static readonly Type ServiceType = typeof(SkinService);
    private static readonly Type ConfigType = typeof(SkinConfig);

    private static IReadOnlyList<AncientEventModel> _syntheticAncients = [];
    private static string _tempConfigPath = string.Empty;
    private static readonly List<string[]> MountCalls = [];

    internal static void Run()
    {
        var silence = AuditLogSilencer.Install();
        var harmony = new Harmony("sc.tests.ancient-startup-priority");
        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var tempDir = Directory.CreateTempSubdirectory("sc-ancient-startup-priority-");
        try
        {
            VerifyStartupWiringAndLock();

            _tempConfigPath = Path.Combine(tempDir.FullName, "skin_changer.json");
            var gamePack = Path.Combine(tempDir.FullName, "game.pck");
            var neowPack = Path.Combine(tempDir.FullName, "neowSkin.pck");
            var darvPack = Path.Combine(tempDir.FullName, "AncientPack.pck");
            var darvHiPack = Path.Combine(tempDir.FullName, "HigherAncientPack.pck");

            PckArchive.Write(gamePack, BuildBaselineFiles());
            PckArchive.Write(neowPack, BuildTexturePack("res://animations/backgrounds/neow_room/neow.png", 11));
            PckArchive.Write(darvPack, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://scenes/events/background_scenes/darv.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Darv\" type=\"Control\"]\n")
            });
            PckArchive.Write(darvHiPack, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://scenes/events/background_scenes/darv.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"DarvHigh\" type=\"Control\"]\n")
            });

            _syntheticAncients =
            [
                CreateSyntheticAncientModel("NEOW"),
                CreateSyntheticAncientModel("DARV"),
                CreateSyntheticAncientModel("VAKUU")
            ];

            PatchAllAncientsGetter(harmony);
            harmony.Patch(
                AccessTools.PropertyGetter(ServiceType, "ConfigPath"),
                prefix: new HarmonyMethod(typeof(AncientStartupPriorityTests), nameof(StubConfigPath)));
            harmony.Patch(
                AccessTools.Method(ServiceType, "MountOverlay", [typeof(IReadOnlySet<string>), typeof(bool)]),
                prefix: new HarmonyMethod(typeof(AncientStartupPriorityTests), nameof(StubMountOverlay)));

            var descriptors = new[]
            {
                new SkinModDescriptor("NeowSkin", "NeowSkin", neowPack, false, tempDir.FullName, false),
                new SkinModDescriptor("AncientPack", "AncientPack", darvPack, false, tempDir.FullName, false),
                new SkinModDescriptor("HigherAncientPack", "HigherAncientPack", darvHiPack, false, tempDir.FullName, false)
            };

            using var catalog = SkinCatalog.Build(gamePack, descriptors);
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Catalog)).Invoke(null, [catalog]);

            // 1. 冷启动无先古优先级记录时，自动登记 all_ancients、按优先级启用 neow/darv，并排除 Vakuu 彩蛋项。
            MountCalls.Clear();
            var coldConfig = new SkinConfig();
            coldConfig.Selections["neow"] = SkinCatalog.BaseOptionId;
            coldConfig.Selections["darv"] = SkinCatalog.BaseOptionId;
            coldConfig.Selections["vakuu"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Config)).Invoke(null, [coldConfig]);

            SkinService.InitializeAncientSkinCategories();

            var regionGroups = coldConfig.AncientSkinPriorities.RegionGroups[SkinService.AncientRegionKey];
            Require(regionGroups.Contains("neow", StringComparer.OrdinalIgnoreCase) &&
                    regionGroups.Contains("darv", StringComparer.OrdinalIgnoreCase) &&
                    regionGroups.Contains("vakuu", StringComparer.OrdinalIgnoreCase),
                "冷启动自动登记应收录 ModelDb.AllAncients 中全部有皮肤组的先古（含 neow/darv/vakuu）。");
            Require(coldConfig.GetSelection("neow") == "NeowSkin",
                $"冷启动未开图鉴时 neow 应按优先级自动启用 NeowSkin，实际：{coldConfig.GetSelection("neow")}");
            Require(coldConfig.GetSelection("darv") == "AncientPack",
                $"冷启动未开图鉴时 darv 应按优先级自动启用第一顺位皮肤，实际：{coldConfig.GetSelection("darv")}");
            Require(coldConfig.GetSelection("vakuu") == SkinCatalog.BaseOptionId,
                $"VakuuVanillaArt.EasterEggId 不得被启动先古优先级自动选中，实际：{coldConfig.GetSelection("vakuu")}");
            Require(MountCalls.Count == 1 && MountCalls[0].Contains("neow") && MountCalls[0].Contains("darv"),
                "冷启动首次按优先级启用先古后必须触发一次 MountOverlay。");
            Require(File.Exists(_tempConfigPath), "冷启动登记完成后应落盘保存 skin_changer.json。");

            // 2. 再次调用（模拟启动后玩家再次打开 AncientCompendiumScreen.OnSubmenuOpened）保持幂等且不重复重建覆盖包。
            var firstPassPriorities = coldConfig.AncientSkinPriorities.Priorities[SkinService.AncientRegionKey]
                .Select(e => (e.OptionId, e.Enabled)).ToArray();
            var firstPassManual = coldConfig.AncientSkinPriorities.ManualGroups.ToArray();
            MountCalls.Clear();
            SkinService.InitializeAncientSkinCategories();
            Require(MountCalls.Count == 0, "无新增变更时重复调用 InitializeAncientSkinCategories 不得重复挂载覆盖包。");
            Require(coldConfig.GetSelection("neow") == "NeowSkin" && coldConfig.GetSelection("darv") == "AncientPack",
                "幂等调用不得改变已有先古生效选择。");
            Require(coldConfig.AncientSkinPriorities.ManualGroups.SequenceEqual(firstPassManual) &&
                    coldConfig.AncientSkinPriorities.Priorities[SkinService.AncientRegionKey]
                        .Select(e => (e.OptionId, e.Enabled)).SequenceEqual(firstPassPriorities),
                "幂等调用不得破坏先古优先级顺序或 ManualGroups。");

            // 3A. 已有 ManualGroups 显式标记为原版的选择必须保留，不得被榜单覆盖。
            MountCalls.Clear();
            var manualVanillaJson = JsonSerializer.Serialize(new
            {
                Selections = new Dictionary<string, string>
                {
                    ["neow"] = SkinCatalog.BaseOptionId,
                    ["darv"] = SkinCatalog.BaseOptionId
                },
                AncientSkinPriorities = new
                {
                    RegionGroups = new Dictionary<string, List<string>>
                    {
                        [SkinService.AncientRegionKey] = ["neow", "darv"]
                    },
                    ManualGroups = new List<string> { "neow" },
                    Priorities = new Dictionary<string, object[]>
                    {
                        [SkinService.AncientRegionKey] =
                        [
                            new { OptionId = "NeowSkin", Enabled = true },
                            new { OptionId = "AncientPack", Enabled = true }
                        ]
                    }
                }
            });
            var manualVanillaConfig = (SkinConfig)AccessTools.Method(ConfigType, "Deserialize").Invoke(null, [manualVanillaJson])!;
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Config)).Invoke(null, [manualVanillaConfig]);
            SkinService.InitializeAncientSkinCategories();
            Require(manualVanillaConfig.GetSelection("neow") == SkinCatalog.BaseOptionId &&
                    !manualVanillaConfig.AncientSkinPriorities.IsFollowing("neow"),
                "已在 ManualGroups 中显式设为原版的先古分组在启动登记时必须保留原版。");
            Require(manualVanillaConfig.GetSelection("darv") == "AncientPack",
                "同一配置中仍处于跟随状态的先古分组应按优先级启用。");

            // 3B. 旧配置仅存裸 "__base__" 且未进入 ManualGroups（与初始默认值无法区分）允许按榜单启用。
            MountCalls.Clear();
            var legacyBareBaseJson = """{"Selections":{"neow":"__base__"}}""";
            var legacyBareBaseConfig = (SkinConfig)AccessTools.Method(ConfigType, "Deserialize").Invoke(null, [legacyBareBaseJson])!;
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Config)).Invoke(null, [legacyBareBaseConfig]);
            SkinService.InitializeAncientSkinCategories();
            Require(legacyBareBaseConfig.GetSelection("neow") == "NeowSkin",
                "旧配置仅存裸 __base__ 且不在 ManualGroups 中时无法与默认值区分，允许跟随先古优先级榜单启用。");

            // 3C. 已有非 "__base__" 手动选择（无 ManualGroups 记录的旧配置）升级后保留手动选择并记入 ManualGroups。
            MountCalls.Clear();
            var manualSkinJson = """{"Selections":{"darv":"AncientPack"}}""";
            var manualSkinConfig = (SkinConfig)AccessTools.Method(ConfigType, "Deserialize").Invoke(null, [manualSkinJson])!;
            manualSkinConfig.AncientSkinPriorities.Priorities[SkinService.AncientRegionKey] =
            [
                new EventSkinPriorityEntry("HigherAncientPack", true),
                new EventSkinPriorityEntry("AncientPack", true)
            ];
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Config)).Invoke(null, [manualSkinConfig]);
            SkinService.InitializeAncientSkinCategories();
            Require(manualSkinConfig.GetSelection("darv") == "AncientPack" &&
                    !manualSkinConfig.AncientSkinPriorities.IsFollowing("darv"),
                "已有非 __base__ 手动选择的先古即使排在优先级第二位，登记后也必须保留原选择并记入 ManualGroups。");

            Console.WriteLine("Ancient startup priority passed: wiring/lock, cold-start neow+ancient registration, Vakuu egg exclusion, manual/vanilla preservation and idempotency.");
        }
        finally
        {
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Catalog)).Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(ServiceType, nameof(SkinService.Config)).Invoke(null, [previousConfig]);
            harmony.UnpatchAll(harmony.Id);
            silence.UnpatchAll(silence.Id);
            try { Directory.Delete(tempDir.FullName, recursive: true); } catch { }
        }
    }

    private static void VerifyStartupWiringAndLock()
    {
        var initAfterModels = AccessTools.Method(ServiceType, nameof(SkinService.InitializeCardGroupsAfterModels))
            ?? throw new InvalidOperationException("找不到 SkinService.InitializeCardGroupsAfterModels。");
        var initAncient = AccessTools.Method(ServiceType, nameof(SkinService.InitializeAncientSkinCategories))
            ?? throw new InvalidOperationException("找不到 SkinService.InitializeAncientSkinCategories。");

        var afterModelCalls = PatchProcessor.GetOriginalInstructions(initAfterModels)
            .Select(instruction => instruction.operand as MethodInfo)
            .Where(method => method != null)
            .ToArray();
        var eventIndex = Array.FindIndex(afterModelCalls, m => m!.Name == "InitializeEventSkinCategoriesAfterModels");
        var ancientIndex = Array.FindIndex(afterModelCalls, m => m!.Name == nameof(SkinService.InitializeAncientSkinCategories));
        Require(eventIndex >= 0 && ancientIndex > eventIndex,
            "InitializeCardGroupsAfterModels 必须在 InitializeEventSkinCategoriesAfterModels 之后调用 InitializeAncientSkinCategories。");

        var ancientInstructions = PatchProcessor.GetOriginalInstructions(initAncient);
        Require(ancientInstructions.Any(instruction =>
                instruction.operand is MethodInfo method &&
                method.DeclaringType == typeof(Monitor) &&
                method.Name == nameof(Monitor.Enter)),
            "InitializeAncientSkinCategories 必须持有 Monitor (lock(Sync)) 保护。");
    }

    private static void PatchAllAncientsGetter(Harmony harmony)
    {
        var getter = AccessTools.PropertyGetter(typeof(ModelDb), nameof(ModelDb.AllAncients))
            ?? throw new MissingMethodException(typeof(ModelDb).FullName, "get_AllAncients");
        var stubName = getter.ReturnType == typeof(IEnumerable<AncientEventModel>)
            ? nameof(StubAllAncientsEnumerable)
            : getter.ReturnType == typeof(IReadOnlyList<AncientEventModel>)
                ? nameof(StubAllAncientsReadOnlyList)
                : nameof(StubAllAncientsArray);
        harmony.Patch(getter, prefix: new HarmonyMethod(typeof(AncientStartupPriorityTests), stubName));
    }

    private static bool StubAllAncientsEnumerable(ref IEnumerable<AncientEventModel> __result)
    {
        __result = _syntheticAncients;
        return false;
    }

    private static bool StubAllAncientsReadOnlyList(ref IReadOnlyList<AncientEventModel> __result)
    {
        __result = _syntheticAncients;
        return false;
    }

    private static bool StubAllAncientsArray(ref AncientEventModel[] __result)
    {
        __result = [.. _syntheticAncients];
        return false;
    }

    private static bool StubConfigPath(ref string __result)
    {
        __result = _tempConfigPath;
        return false;
    }

    private static bool StubMountOverlay(IReadOnlySet<string> groups)
    {
        MountCalls.Add([.. groups]);
        return false;
    }

    private static AncientEventModel CreateSyntheticAncientModel(string entryId)
    {
        var ancientType = typeof(AncientEventModel).Assembly.GetTypes()
            .First(type => !type.IsAbstract && typeof(AncientEventModel).IsAssignableFrom(type));
        var model = (AncientEventModel)RuntimeHelpers.GetUninitializedObject(ancientType);
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!
            .SetValue(model, new ModelId("ANCIENT", entryId));
        return model;
    }

    private static Dictionary<string, byte[]> BuildBaselineFiles()
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        AddTexture(files, "res://animations/backgrounds/neow_room/neow.png", 1);
        files["res://scenes/events/background_scenes/darv.tscn"] =
            Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"DarvBase\" type=\"Control\"]\n");
        AddTexture(files, VakuuVanillaArt.NormalPath, 2);
        AddTexture(files, VakuuVanillaArt.EasterEggPath, 3);
        return files;
    }

    private static Dictionary<string, byte[]> BuildTexturePack(string resourcePath, byte marker)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        AddTexture(files, resourcePath, marker);
        return files;
    }

    private static void AddTexture(Dictionary<string, byte[]> files, string path, byte marker)
    {
        var imported = "res://.godot/imported/" + path["res://".Length..].Replace('/', '-') + $"_{marker}.ctex";
        files[path + ".import"] = Encoding.UTF8.GetBytes($"[remap]\npath=\"{imported}\"\n");
        files[imported] = CreateSyntheticPngPayload(marker);
    }

    private static byte[] CreateSyntheticPngPayload(byte marker)
    {
        var bytes = new byte[53];
        "GST2"u8.CopyTo(bytes);
        bytes[40] = 1;
        bytes[42] = 1;
        bytes[52] = marker;
        return bytes;
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
