using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

internal static class LjhcxSkinCompatTests
{
    private static readonly List<string> CapturedWarnings = [];

    private static bool CaptureWarn(string __0)
    {
        CapturedWarnings.Add(__0);
        return false;
    }

    private static bool SkipLog() => false;

    internal static void AuditEmbeddedBridges(string soloveyDll, string seoYoonDll)
    {
        var changer = typeof(Entry).Assembly;
        Require(changer.GetName().Version == new Version(1, 0, 44, 0),
            "当前两款作者 DLL 只接受程序集版本 1.0.44.0。");
        Audit(soloveyDll, "SoloveyIroncladSkin", "ironclad", builtInRegistration: true);
        Audit(seoYoonDll, "SeoYoonSilentSkin", "silent", builtInRegistration: false);

        void Audit(string path, string manifest, string group, bool builtInRegistration)
        {
            var bridge = Assembly.LoadFrom(Path.GetFullPath(path))
                .GetType("LJHcX.SkinChangerIntegration.SkinChangerBridge", throwOnError: true)!;
            var skinType = bridge.GetNestedType("Skin", BindingFlags.NonPublic)!;
            var skin = Activator.CreateInstance(skinType, nonPublic: true)!;
            void Set(string property, object value) => skinType.GetProperty(property)!.SetValue(skin, value);
            Set("ManifestId", manifest);
            Set("GroupId", group);
            Set("OwnsCharacter", (Func<CharacterModel, bool>)(_ => true));
            Set("IsEnabledInAuthorSettings", (Func<bool, bool>)(_ => true));
            Set("UsesBuiltInRegistration", builtInRegistration);
            Set("RefreshSelectionScreen", (Action<Control>)(_ => { }));
            Set("AttachCombat", (Action<NCreature>)(_ => { }));
            if (!builtInRegistration)
            {
                Set("SelectionPortrait", (Func<Texture2D, Texture2D>)(texture => texture));
                Set("PlayerPortrait", (Func<Texture2D, Texture2D>)(texture => texture));
                Set("AddPreview", (Action<NCreatureVisuals>)(_ => { }));
                Set("AttachShop", (Action<Node, Player, float>)((_, _, _) => { }));
            }

            var connectionType = bridge.GetNestedType("Connection", BindingFlags.NonPublic)!;
            var connection = connectionType.GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(Assembly), skinType], null)!
                .Invoke([changer, skin]);
            try
            {
                AccessTools.DeclaredMethod(connectionType, "Install").Invoke(connection, null);
                var rebuild = AccessTools.DeclaredMethod(typeof(ContextualSkinControls), "RebuildCharacterDisplay");
                Require(Harmony.GetPatchInfo(rebuild)?.Postfixes.Any(patch =>
                    patch.owner == manifest + ".embedded-skin-changer" &&
                    patch.PatchMethod.Name == "AfterSelectionRebuild") == true,
                    $"实际作者包 {manifest} 应能挂上选角背景刷新回调。");
            }
            finally { AccessTools.DeclaredMethod(connectionType, "Rollback").Invoke(connection, null); }
            Console.WriteLine($"{manifest}: embedded selection and appearance hooks installed.");
        }
    }

    internal static void Run()
    {
        var assembly = typeof(Entry).Assembly;
        var service = typeof(SkinService);
        var configType = assembly.GetType("STS2SkinChanger.Core.SkinConfig", true)!;
        var configProperty = AccessTools.Property(service, "Config");
        var catalogProperty = AccessTools.Property(service, "Catalog");
        var configLoadedField = AccessTools.Field(service, "_configLoaded");
        var previousConfig = configProperty.GetValue(null);
        var previousCatalog = catalogProperty.GetValue(null);
        var previousConfigLoaded = configLoadedField.GetValue(null);

        var harmony = new Harmony("tests.ljhcx-skin-compat");
        var testAssembly = typeof(LjhcxSkinCompatTests).Assembly;
        var soloveyMod = new SkinModDescriptor("SoloveyIroncladSkin", "Solovey", PckPath: null, AffectsGameplay: false, HasDll: true);
        var unrelatedMod = new SkinModDescriptor("OtherIroncladSkin", "Other", PckPath: null, AffectsGameplay: false, HasDll: true);

        try
        {
            var modLog = assembly.GetType("STS2SkinChanger.Core.ModLog", true)!;
            foreach (var method in modLog.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name == "Warn")
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(LjhcxSkinCompatTests), nameof(CaptureWarn)));
                else if (method.Name is "Info" or "Error")
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(LjhcxSkinCompatTests), nameof(SkipLog)));
            }

            var config = JsonSerializer.Deserialize("""
                {"Selections":{"ironclad":"__base__"}}
                """, configType)!;
            configProperty.SetValue(null, config);
            configLoadedField.SetValue(null, true);
            catalogProperty.SetValue(null, null);
            var selections = (IDictionary<string, string>)AccessTools.Property(configType, "Selections").GetValue(config)!;

            // 1. Unbound state: SkinCatalog gating denies listing Solovey; unrelated mod never matches.
            LjhcxSkinCompat.ResetForTesting();
            Require(!LjhcxSkinCompat.Matches(unrelatedMod) && !LjhcxSkinCompat.CanSelect(unrelatedMod),
                "非苏罗薇 Mod 不得匹配专用适配。");
            Require(LjhcxSkinCompat.Matches(soloveyMod) && !LjhcxSkinCompat.IsBound && !LjhcxSkinCompat.CanSelect(soloveyMod),
                "未成功绑定前，SkinCatalog 不得列出苏罗薇选项。");

            // 2. Missing required member (SkinOptions.Save): all-or-nothing rollback, zero residual patches, Warn logged.
            CapturedWarnings.Clear();
            Require(!LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyBrokenFixture"),
                "缺少必需成员 SkinOptions.Save() 时必须整体放弃接管。");
            Require(!LjhcxSkinCompat.IsBound && !LjhcxSkinCompat.CanSelect(soloveyMod),
                "绑定失败后 IsBound 与 CanSelect 必须均为 false。");
            Require(CapturedWarnings.Any(message => message.Contains("SkinOptions.Save()", StringComparison.Ordinal)),
                "缺少必需成员时必须输出明确的 ModLog.Warn。");
            var ljhcxOwnerId = Entry.ModId + ".ljhcx";
            foreach (var member in new MethodBase?[]
                     {
                         AccessTools.PropertyGetter(typeof(SoloveyBrokenFixture.PlayerSkinProfile), "Enabled"),
                         AccessTools.PropertyGetter(typeof(SoloveyBrokenFixture.SkinOptions), "Enabled"),
                         AccessTools.DeclaredMethod(typeof(SoloveyBrokenFixture.PlayerSkin), "For", [typeof(Player)])
                     })
            {
                Require(Harmony.GetPatchInfo(member)?.Owners.Contains(ljhcxOwnerId) != true,
                    "全有或全无回滚失败：目标方法上残留了未撤销的 Harmony 补丁。");
            }

            // 3. Valid contract: config Save / SetEnabled / get_EnableSkin never get polluted while Ironclad != Solovey.
            SoloveyValidFixture.SkinOptions.Reset();
            SoloveyValidFixture.SkinVisibility.Reset();
            CapturedWarnings.Clear();
            Require(LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyValidFixture"),
                "完整苏罗薇契约应绑定成功。");
            Require(LjhcxSkinCompat.IsBound && LjhcxSkinCompat.CanSelect(soloveyMod),
                "绑定成功后 IsBound 与 CanSelect 应为 true。");
            Require(CapturedWarnings.Count == 0,
                "完整契约绑定成功时不应产生降级或失败告警：" + string.Join(" | ", CapturedWarnings));

            // Ironclad currently selects __base__ (not Solovey), author's own switch starts as true.
            selections["ironclad"] = SkinCatalog.BaseOptionId;
            Require(!SoloveyValidFixture.SkinOptions.Enabled,
                "未选中苏罗薇时，作者视觉读取 SkinOptions.Enabled 必须被拦截为 false。");
            Require(SoloveyValidFixture.SoloveyModConfig.EnableSkin,
                "未选中苏罗薇时，作者 BaseLib 配置页读取 EnableSkin 必须拿到原值 true。");
            Require(LjhcxSkinCompat.ReadAuthorEnabled(),
                "_authorEnabled 必须始终读取作者原值而非被切换器拦截后的值。");

            // Simulates changing any other setting (volume/speed/VFX) in BaseLib while NOT selecting Solovey.
            SoloveyValidFixture.SkinOptions.Save();
            Require(SoloveyValidFixture.SkinOptions.LastSavedEnabled == true,
                "未选中苏罗薇时调用作者 Save() 绝不能将 enabled=false 写死到配置文件。");

            // Simulates toggling author's EnableSkin OFF then ON while NOT selecting Solovey.
            SoloveyValidFixture.SkinOptions.SetEnabled(false);
            Require(SoloveyValidFixture.SkinOptions.LastSavedEnabled == false &&
                    !SoloveyValidFixture.SoloveyModConfig.EnableSkin &&
                    !LjhcxSkinCompat.ReadAuthorEnabled(),
                "未选中苏罗薇时在 BaseLib 关闭作者开关，必须正常落盘 false（不得早退失效）。");

            SoloveyValidFixture.SkinVisibility.Reset();
            SoloveyValidFixture.SkinOptions.SetEnabled(true);
            Require(SoloveyValidFixture.SkinOptions.LastSavedEnabled == true &&
                    SoloveyValidFixture.SoloveyModConfig.EnableSkin &&
                    LjhcxSkinCompat.ReadAuthorEnabled(),
                "未选中苏罗薇时在 BaseLib 重新打开作者开关，必须正常落盘 true。");
            Require(SoloveyValidFixture.SkinVisibility.RefreshCalls == 1 &&
                    SoloveyValidFixture.SkinVisibility.LastObservedEnabledDuringRefresh == false,
                "未选中苏罗薇时 SetEnabled(true) 触发的 SkinVisibility.Refresh 仍须受切换器门控，不得泄漏画面。");

            // Selecting Solovey in Skin Changer now restores full presentation immediately.
            selections["ironclad"] = "SoloveyIroncladSkin";
            Require(SoloveyValidFixture.SkinOptions.Enabled && LjhcxSkinCompat.ReadAuthorEnabled(),
                "重启或切换到苏罗薇后，因配置未被污染，皮肤必须正常生效。");

            // Transpiler injected ResolvePreviewClip for DAMAGE_STUN on valid fixture.
            var validProcess = AccessTools.DeclaredMethod(typeof(SoloveyValidFixture.SoloveyShopIdle), "_Process", [typeof(double)])!;
            Require(Harmony.GetPatchInfo(validProcess)?.Owners.Contains(ljhcxOwnerId) == true,
                "完整契约应为 SoloveyShopIdle._Process 安装待机动作转译器。");

            // 3b. Shop hot-switch cycle: Solovey -> Vanilla -> Solovey re-invokes SoloveyShopIdlePatch.Postfix.
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            var roomType = typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes()
                    .First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom);
            var mockRoom = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
            GC.SuppressFinalize(mockRoom);
            var ironcladPlayer = CreatePlayer(typeof(Ironclad));
            var necroPlayer = CreatePlayer(typeof(Necrobinder));

            selections["ironclad"] = "SoloveyIroncladSkin";
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, ironcladPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 1 &&
                    ReferenceEquals(SoloveyValidFixture.SoloveyShopIdlePatch.LastRoom, mockRoom) &&
                    SoloveyValidFixture.SoloveyShopIdlePatch.LastPlayers?.Count == 1 &&
                    ReferenceEquals(SoloveyValidFixture.SoloveyShopIdlePatch.LastPlayers[0], ironcladPlayer),
                "商店选中苏罗薇刷新时应调用 SoloveyShopIdlePatch.Postfix 重新挂载作者节点。");

            // Switch to Vanilla (__base__) in shop: must NOT attach SoloveyShopIdle.
            selections["ironclad"] = SkinCatalog.BaseOptionId;
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, ironcladPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 1,
                "商店切换为原版战士时不得重新挂载 SoloveyShopIdle。");

            // Switch back to Solovey in shop: MUST re-invoke SoloveyShopIdlePatch.Postfix.
            selections["ironclad"] = "SoloveyIroncladSkin";
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, ironcladPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 2,
                "商店由原版战士切回苏罗薇时必须重放 SoloveyShopIdlePatch.Postfix，恢复苏罗薇外观。");

            // Non-Ironclad player or disabled author switch must not trigger attachment.
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, necroPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 2,
                "非铁甲战士角色不得触发苏罗薇商店重挂。");
            SoloveyValidFixture.SkinOptions.SetEnabled(false);
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, ironcladPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 2,
                "作者总开关关闭时，商店切回苏罗薇应尊重作者开关不挂载。");
            SoloveyValidFixture.SkinOptions.SetEnabled(true);
            LjhcxSkinCompat.RefreshMerchantRoomVisual(mockRoom, ironcladPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 3,
                "作者总开关恢复开启后，商店刷新应重新挂载苏罗薇。");

            // Verify MerchantRuntimeAppearance.TryRefreshLocalPlayer & RoomPlayerAppearance.RefreshFakeMerchant wiring.
            var refreshLocalPlayer = AccessTools.DeclaredMethod(typeof(MerchantRuntimeAppearance), "TryRefreshLocalPlayer")!;
            Require(
                PatchProcessor.GetCurrentInstructions(refreshLocalPlayer).Any(ins =>
                    ins.operand is MethodBase target &&
                    target.DeclaringType == typeof(LjhcxSkinCompat) &&
                    target.Name == nameof(LjhcxSkinCompat.RefreshMerchantRoomVisual)),
                "MerchantRuntimeAppearance.TryRefreshLocalPlayer 必须调用 LjhcxSkinCompat.RefreshMerchantRoomVisual。");
            var refreshFakeMerchant = AccessTools.DeclaredMethod(typeof(RoomPlayerAppearance), nameof(RoomPlayerAppearance.RefreshFakeMerchant))!;
            Require(
                PatchProcessor.GetCurrentInstructions(refreshFakeMerchant).Any(ins =>
                    ins.operand is MethodBase target &&
                    target.DeclaringType == typeof(LjhcxSkinCompat) &&
                    target.Name == nameof(LjhcxSkinCompat.RefreshFakeMerchantVisual)),
                "RoomPlayerAppearance.RefreshFakeMerchant 必须调用 LjhcxSkinCompat.RefreshFakeMerchantVisual。");

            // 4. Degraded contract: missing Entry.Portrait + shop/fake-merchant patch + transpiler 0-hit MUST log explicit ModLog.Warn.
            LjhcxSkinCompat.ResetForTesting();
            CapturedWarnings.Clear();
            Require(LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyDegradedFixture"),
                "头像、商店热切与转译器字面量允许降级，核心契约仍应绑定成功。");
            Require(CapturedWarnings.Any(message => message.Contains("Entry.Portrait", StringComparison.Ordinal)),
                "头像接口缺失降级时必须记 ModLog.Warn，不能静默跳过。");
            Require(CapturedWarnings.Any(message => message.Contains("SoloveyShopIdlePatch.Postfix", StringComparison.Ordinal)),
                "商店热切接口缺失降级时必须记 ModLog.Warn，不能静默跳过。");
            Require(CapturedWarnings.Any(message => message.Contains("SoloveyFakeMerchantPatch.Postfix", StringComparison.Ordinal)),
                "假商人热切接口缺失降级时必须记 ModLog.Warn，不能静默跳过。");
            Require(CapturedWarnings.Any(message => message.Contains("DAMAGE_STUN", StringComparison.Ordinal)),
                "转译器命中次数为 0 时必须记 ModLog.Warn，不能静默透传。");

            // 5. Missing preview field (SoloveyShopIdle.Height) MUST log explicit ModLog.Warn and disable preview cleanly.
            LjhcxSkinCompat.ResetForTesting();
            CapturedWarnings.Clear();
            Require(LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyMissingPreviewFixture"),
                "选人小模型预览字段缺失时允许降级，核心契约仍应绑定成功。");
            Require(CapturedWarnings.Any(message => message.Contains("小模型预览", StringComparison.Ordinal)),
                "小模型预览降级时必须记 ModLog.Warn，不能静默跳过。");
        }
        finally
        {
            LjhcxSkinCompat.ResetForTesting();
            harmony.UnpatchAll(harmony.Id);
            configProperty.SetValue(null, previousConfig);
            catalogProperty.SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            CapturedWarnings.Clear();
        }

        Console.WriteLine("LjhcxSkinCompat tests passed: config save isolation, raw author toggle, all-or-nothing rollback, catalog gate and degradation warnings.");
    }

    private static Player CreatePlayer(Type characterType)
    {
        var character = RuntimeHelpers.GetUninitializedObject(characterType);
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(player, character);
        return player;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

namespace SoloveyBrokenFixture
{
    internal sealed class PlayerSkinProfile(bool remote)
    {
        public bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => !remote && SkinOptions.Enabled;
        }
    }

    internal static class SkinOptions
    {
        private static bool _enabled = true;
        public static bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => _enabled;
            private set => _enabled = value;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetEnabled(bool value) => Enabled = value;
        // Intentionally missing Save() to trigger all-or-nothing rollback.
    }

    internal sealed class SoloveyModConfig
    {
        public static bool EnableSkin
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => SkinOptions.Enabled;
        }
    }

    internal static class PlayerSkin
    {
        private static readonly PlayerSkinProfile Local = new(false);
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static PlayerSkinProfile For(Player? _) => Local;
    }

    internal static class SkinVisibility
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshScreen(Control _) { }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Refresh() { }
    }
}

namespace SoloveyValidFixture
{
    internal sealed class PlayerSkinProfile(bool remote)
    {
        public bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => !remote && SkinOptions.Enabled;
        }
    }

    internal static class SkinOptions
    {
        private static bool _enabled = true;
        public static bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => _enabled;
            private set => _enabled = value;
        }
        public static bool? LastSavedEnabled { get; private set; }

        public static void Reset()
        {
            _enabled = true;
            LastSavedEnabled = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetEnabled(bool value)
        {
            if (Enabled == value) return;
            Enabled = value;
            Save();
            SkinVisibility.Refresh();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Save()
        {
            // Mirrors real SoloveyIroncladSkin.SkinOptions.Save reading get_Enabled().
            LastSavedEnabled = Enabled;
        }
    }

    internal sealed class SoloveyModConfig
    {
        public static bool EnableSkin
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => SkinOptions.Enabled;
        }
    }

    internal static class PlayerSkin
    {
        private static readonly PlayerSkinProfile Local = new(false);
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static PlayerSkinProfile For(Player? _) => Local;
    }

    internal static class SkinVisibility
    {
        public static int RefreshCalls { get; private set; }
        public static bool? LastObservedEnabledDuringRefresh { get; private set; }

        public static void Reset()
        {
            RefreshCalls = 0;
            LastObservedEnabledDuringRefresh = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshScreen(Control _) { }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Refresh()
        {
            RefreshCalls++;
            LastObservedEnabledDuringRefresh = SkinOptions.Enabled;
        }
    }

    internal static class Entry
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Texture2D Portrait(Texture2D original) => original;
    }

    internal static class SoloveyCombatIdle
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Load() { }
    }

    internal sealed class SoloveyShopIdle : Node2D
    {
        internal float Height = 1f;
        internal string? LastClip;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public override void _Process(double delta)
        {
            LastClip = "DAMAGE_STUN";
        }
    }

    internal static class SoloveyShopIdlePatch
    {
        public static int Calls { get; private set; }
        public static NMerchantRoom? LastRoom { get; private set; }
        public static List<Player>? LastPlayers { get; private set; }

        public static void Reset()
        {
            Calls = 0;
            LastRoom = null;
            LastPlayers = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Postfix(NMerchantRoom __instance, List<Player> ____players)
        {
            Calls++;
            LastRoom = __instance;
            LastPlayers = ____players;
        }
    }

    internal static class SoloveyFakeMerchantPatch
    {
        public static int Calls { get; private set; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Postfix(List<Player> ____players, Control ____characterContainer)
        {
            Calls++;
        }
    }
}

namespace SoloveyDegradedFixture
{
    internal sealed class PlayerSkinProfile(bool remote)
    {
        public bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => !remote && SkinOptions.Enabled;
        }
    }

    internal static class SkinOptions
    {
        private static bool _enabled = true;
        public static bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => _enabled;
            private set => _enabled = value;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetEnabled(bool value) => Enabled = value;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Save() { _ = Enabled; }
    }

    internal sealed class SoloveyModConfig
    {
        public static bool EnableSkin
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => SkinOptions.Enabled;
        }
    }

    internal static class PlayerSkin
    {
        private static readonly PlayerSkinProfile Local = new(false);
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static PlayerSkinProfile For(Player? _) => Local;
    }

    internal static class SkinVisibility
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshScreen(Control _) { }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Refresh() { }
    }

    // Intentionally missing Entry.Portrait to verify degradation Warn.
    internal static class SoloveyCombatIdle
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Load() { }
    }

    internal sealed class SoloveyShopIdle : Node2D
    {
        internal float Height = 1f;
        internal string? LastClip;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public override void _Process(double delta)
        {
            // Intentionally uses another clip name to trigger transpiler 0-hit Warn.
            LastClip = "OTHER_IDLE";
        }
    }
}

namespace SoloveyMissingPreviewFixture
{
    internal sealed class PlayerSkinProfile(bool remote)
    {
        public bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => !remote && SkinOptions.Enabled;
        }
    }

    internal static class SkinOptions
    {
        private static bool _enabled = true;
        public static bool Enabled
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => _enabled;
            private set => _enabled = value;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetEnabled(bool value) => Enabled = value;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Save() { _ = Enabled; }
    }

    internal sealed class SoloveyModConfig
    {
        public static bool EnableSkin
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => SkinOptions.Enabled;
        }
    }

    internal static class PlayerSkin
    {
        private static readonly PlayerSkinProfile Local = new(false);
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static PlayerSkinProfile For(Player? _) => Local;
    }

    internal static class SkinVisibility
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshScreen(Control _) { }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Refresh() { }
    }

    internal static class Entry
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Texture2D Portrait(Texture2D original) => original;
    }

    internal static class SoloveyCombatIdle
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Load() { }
    }

    internal sealed class SoloveyShopIdle : Node2D
    {
        // Intentionally missing Height field to verify explicit preview degradation Warn.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public override void _Process(double delta) { }
    }
}
