using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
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
            if (manifest == "SeoYoonSilentSkin")
                Require(SeoYoonRandomReveal.Resolve(bridge.Assembly) != null,
                    "徐芸实际 DLL 必须提供随机揭晓需要的本地开关、动态立绘及背景接口。");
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
            Require(!CharacterStripPortraits.TryResolveExternalPortraitProvider("ironclad", "SoloveyIroncladSkin", out _, out _),
                "未绑定前外部头像提供者登记表不得包含苏罗薇。");
            Require(!LjhcxSkinCompat.Matches(unrelatedMod) && !LjhcxSkinCompat.CanSelect(unrelatedMod),
                "非苏罗薇 Mod 不得匹配专用适配。");
            Require(LjhcxSkinCompat.Matches(soloveyMod) && !LjhcxSkinCompat.IsBound && !LjhcxSkinCompat.CanSelect(soloveyMod),
                "未成功绑定前，SkinCatalog 不得列出苏罗薇选项。");

            // 2. Missing required member (SkinOptions.Save): all-or-nothing rollback, zero residual patches, Warn logged.
            CapturedWarnings.Clear();
            Require(!LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyBrokenFixture"),
                "缺少必需成员 SkinOptions.Save() 时必须整体放弃接管。");
            Require(!LjhcxSkinCompat.IsBound && !LjhcxSkinCompat.CanSelect(soloveyMod) &&
                    !CharacterStripPortraits.TryResolveExternalPortraitProvider("ironclad", "SoloveyIroncladSkin", out _, out _),
                "绑定失败后 IsBound、CanSelect 与外部头像登记表必须均为未绑定状态。");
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
            Require(CharacterStripPortraits.TryResolveExternalPortraitProvider("ironclad", "SoloveyIroncladSkin", out var extPid, out var extAsm) &&
                    extPid == "SoloveyIroncladSkin" && ReferenceEquals(extAsm, testAssembly) &&
                    !CharacterStripPortraits.TryResolveExternalPortraitProvider("necrobinder", "SoloveyIroncladSkin", out _, out _),
                "绑定成功后应仅在 ironclad 分组下登记已绑定的外部头像程序集。");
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
            var refreshPlayer = AccessTools.DeclaredMethod(typeof(MerchantRuntimeAppearance), nameof(MerchantRuntimeAppearance.TryRefreshPlayer))!;
            Require(
                PatchProcessor.GetCurrentInstructions(refreshPlayer).Any(ins =>
                    ins.operand is MethodBase target &&
                    target.DeclaringType == typeof(LjhcxSkinCompat) &&
                    target.Name == nameof(LjhcxSkinCompat.RefreshMerchantRoomPlayerVisual)),
                "MerchantRuntimeAppearance.TryRefreshPlayer 必须调用 LjhcxSkinCompat.RefreshMerchantRoomPlayerVisual。");
            var refreshFakeMerchant = AccessTools.DeclaredMethod(typeof(RoomPlayerAppearance), nameof(RoomPlayerAppearance.RefreshFakeMerchant))!;
            Require(
                PatchProcessor.GetCurrentInstructions(refreshFakeMerchant).Any(ins =>
                    ins.operand is MethodBase target &&
                    target.DeclaringType == typeof(LjhcxSkinCompat) &&
                    target.Name == nameof(LjhcxSkinCompat.RefreshFakeMerchantVisual)),
                "RoomPlayerAppearance.RefreshFakeMerchant 必须调用 LjhcxSkinCompat.RefreshFakeMerchantVisual。");

            // 3c. Non-combat per-seat gating across standard shop, rest site, and fake merchant.
            VerifyNonCombatPerSeatGating(selections);
            VerifyStandardShopTeammateHotSwitch(selections);

            // 4. Degraded contract: missing Entry.Portrait + campfire/shop/fake-merchant patch + transpiler 0-hit MUST log explicit ModLog.Warn.
            LjhcxSkinCompat.ResetForTesting();
            CapturedWarnings.Clear();
            Require(LjhcxSkinCompat.BindContractForTesting(testAssembly, "SoloveyDegradedFixture"),
                "头像、商店热切与转译器字面量允许降级，核心契约仍应绑定成功。");
            Require(CapturedWarnings.Any(message => message.Contains("Entry.Portrait", StringComparison.Ordinal)),
                "头像接口缺失降级时必须记 ModLog.Warn，不能静默跳过。");
            Require(CapturedWarnings.Any(message => message.Contains("SoloveyCampfirePatch.Postfix", StringComparison.Ordinal)),
                "火堆补丁接口缺失降级时必须记 ModLog.Warn，不能静默跳过。");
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
            Require(!CharacterStripPortraits.TryResolveExternalPortraitProvider("ironclad", "SoloveyIroncladSkin", out _, out _),
                "ResetForTesting 后外部头像登记表必须清空。");
            harmony.UnpatchAll(harmony.Id);
            configProperty.SetValue(null, previousConfig);
            catalogProperty.SetValue(null, previousCatalog);
            configLoadedField.SetValue(null, previousConfigLoaded);
            CapturedWarnings.Clear();
        }

        Console.WriteLine("LjhcxSkinCompat tests passed: config save isolation, raw author toggle, all-or-nothing rollback, catalog gate, non-combat per-seat gating and degradation warnings.");
    }

    private sealed class NonCombatRoomHarness : IDisposable
    {
        private static NonCombatRoomHarness? _active;
        private readonly Harmony _harmony = new("tests.ljhcx-noncombat-harness." + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<Node, List<Node>> _children = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Node?> _parents = new(ReferenceEqualityComparer.Instance);
        private readonly ConditionalWeakTable<Godot.Collections.Array<Node>, List<Node>> _childArrays = new();

        public NonCombatRoomHarness()
        {
            _active = this;
            _harmony.Patch(
                AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockIsInstanceValidTrue)));
            _harmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockGetParent)));
            _harmony.Patch(
                typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == nameof(Node.GetChildren) && !m.IsGenericMethod && m.GetParameters().Length == 1),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockGetChildren)));
            _harmony.Patch(
                AccessTools.Method(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.GetEnumerator)),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockArrayGetEnumerator)));
            var nonGenericGetEnum = typeof(Godot.Collections.Array<Node>)
                .GetInterfaceMap(typeof(IEnumerable))
                .TargetMethods
                .Single(m => m.Name.EndsWith("GetEnumerator", StringComparison.Ordinal));
            _harmony.Patch(
                nonGenericGetEnum,
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockArrayGetEnumeratorNonGeneric)));
            _harmony.Patch(
                AccessTools.PropertyGetter(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.Count)),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockArrayGetCount)));
            _harmony.Patch(
                AccessTools.Constructor(typeof(StringName), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockVoid)));
            _harmony.Patch(
                AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockStringNameImplicit)));
            _harmony.Patch(
                AccessTools.Constructor(typeof(NodePath), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockVoid)));
            _harmony.Patch(
                AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]),
                prefix: new HarmonyMethod(typeof(NonCombatRoomHarness), nameof(MockNodePathImplicit)));
        }

        public void SetFakeMerchantVisuals(NFakeMerchant room, Control container, IReadOnlyList<NCreatureVisuals> visualsInPlayerOrder)
        {
            _parents[container] = room;
            // Native fake merchant prepends visuals at index 0, so GetChildren() sees reverse order.
            var reversed = visualsInPlayerOrder.Reverse().Cast<Node>().ToList();
            _children[container] = reversed;
            foreach (var v in visualsInPlayerOrder)
            {
                _parents[v] = container;
            }
        }

        public void Dispose()
        {
            _harmony.UnpatchAll(_harmony.Id);
            if (ReferenceEquals(_active, this))
            {
                _active = null;
            }
        }

        private static bool MockVoid() => false;

        private static bool MockStringNameImplicit(ref StringName __result)
        {
            var sn = (StringName)RuntimeHelpers.GetUninitializedObject(typeof(StringName));
            GC.SuppressFinalize(sn);
            __result = sn;
            return false;
        }

        private static bool MockNodePathImplicit(ref NodePath __result)
        {
            var np = (NodePath)RuntimeHelpers.GetUninitializedObject(typeof(NodePath));
            GC.SuppressFinalize(np);
            __result = np;
            return false;
        }

        private static bool MockIsInstanceValidTrue(GodotObject? __0, ref bool __result)
        {
            __result = __0 != null;
            return false;
        }

        private static bool MockGetParent(Node __instance, ref Node? __result)
        {
            __result = _active?._parents.GetValueOrDefault(__instance);
            return false;
        }

        private static bool MockGetChildren(Node __instance, ref Godot.Collections.Array<Node> __result)
        {
            var arr = (Godot.Collections.Array<Node>)RuntimeHelpers.GetUninitializedObject(typeof(Godot.Collections.Array<Node>));
            GC.SuppressFinalize(arr);
            var list = _active!._children.TryGetValue(__instance, out var existing) ? existing.ToList() : [];
            _active._childArrays.AddOrUpdate(arr, list);
            __result = arr;
            return false;
        }

        private static bool MockArrayGetEnumerator(Godot.Collections.Array<Node> __instance, ref IEnumerator<Node> __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.GetEnumerator();
                return false;
            }
            return true;
        }

        private static bool MockArrayGetEnumeratorNonGeneric(Godot.Collections.Array<Node> __instance, ref IEnumerator __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.GetEnumerator();
                return false;
            }
            return true;
        }

        private static bool MockArrayGetCount(Godot.Collections.Array<Node> __instance, ref int __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.Count;
                return false;
            }
            return true;
        }
    }

    public class StubMpNetService : DispatchProxy
    {
        public ulong FixedNetId { get; set; } = 1001UL;
        public NetGameType FixedType { get; set; } = NetGameType.Host;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_NetId" => FixedNetId,
            "get_Type" => FixedType,
            "get_IsConnected" => true,
            _ => targetMethod != null && targetMethod.ReturnType.IsValueType && targetMethod.ReturnType != typeof(void)
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null
        };
    }

    private static void VerifyNonCombatPerSeatGating(IDictionary<string, string> selections)
    {
        var previousLocalNetId = AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").GetValue(null);
        var previousRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;
        var syncType = typeof(MultiplayerSkinSync);
        var previousNetService = AccessTools.Field(syncType, "_netService")!.GetValue(null);
        var previousInRun = AccessTools.Field(syncType, "_inRun")!.GetValue(null);
        var previousHasActiveRunState = AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.GetValue(null);
        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();

        static T Bare<T>() where T : class
        {
            var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(obj);
            return obj;
        }

        static NMerchantRoom CreateMerchantRoom(List<Player> players, List<NMerchantCharacter> visuals)
        {
            var roomType = typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom);
            var room = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
            GC.SuppressFinalize(room);
            AccessTools.Field(typeof(NMerchantRoom), "_players").SetValue(room, players);
            AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals").SetValue(room, visuals);
            return room;
        }

        static NRestSiteCharacter CreateRestSiteCharacter(Player player)
        {
            var node = Bare<NRestSiteCharacter>();
            AccessTools.Field(typeof(NRestSiteCharacter), "<Player>k__BackingField").SetValue(node, player);
            return node;
        }

        static (NFakeMerchant Room, Control Container) CreateFakeMerchantRoom(List<Player> players)
        {
            var room = Bare<NFakeMerchant>();
            var container = Bare<Control>();
            AccessTools.Field(typeof(NFakeMerchant), "_players").SetValue(room, players);
            AccessTools.Field(typeof(NFakeMerchant), "_characterContainer").SetValue(room, container);
            return (room, container);
        }

        static CharacterModel CreateCustomThirdPartyCharacterModel()
        {
            var customType = typeof(AnimatorPatchDiscoveryTests).GetNestedType("AnimatorFixtureCharacter", BindingFlags.NonPublic)!;
            var model = (CharacterModel)RuntimeHelpers.GetUninitializedObject(customType);
            AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(model, new ModelId("CHARACTER", "CUSTOM_MOD"));
            return model;
        }

        try
        {
            using var harness = new NonCombatRoomHarness();
            var localPlayer = CreatePlayer(typeof(Ironclad), 1001UL);
            var remotePlayer = CreatePlayer(typeof(Ironclad), 2002UL);
            var necroPlayer = CreatePlayer(typeof(Necrobinder), 3003UL);
            AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").SetValue(null, 1001UL);
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () =>
            [
                (localPlayer.NetId, localPlayer.Character),
                (remotePlayer.NetId, remotePlayer.Character),
                (necroPlayer.NetId, necroPlayer.Character)
            ];

            // Ensure author's global toggle is ON so gating isolates purely by Skin Changer selection.
            SoloveyValidFixture.SkinOptions.SetEnabled(true);

            // 1. Single-player cold entry: RedHood, Crusader, and Vanilla skip all 3 author hooks; Solovey runs once.
            foreach (var nonSoloveySelection in new[] { "RedHoodIronclad", "CrusaderSkin", SkinCatalog.BaseOptionId })
            {
                selections["ironclad"] = nonSoloveySelection;
                SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
                SoloveyValidFixture.SoloveyCampfirePatch.Reset();
                SoloveyValidFixture.SoloveyFakeMerchantPatch.Reset();

                var soloShopVisual = Bare<NMerchantCharacter>();
                var soloShop = CreateMerchantRoom([localPlayer], [soloShopVisual]);
                SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(soloShop, [localPlayer]);
                Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 0,
                    $"单人真商店选 {nonSoloveySelection} 时必须跳过 SoloveyShopIdlePatch.Postfix。");

                var soloRest = CreateRestSiteCharacter(localPlayer);
                SoloveyValidFixture.SoloveyCampfirePatch.Postfix(soloRest);
                Require(SoloveyValidFixture.SoloveyCampfirePatch.Calls == 0,
                    $"单人火堆选 {nonSoloveySelection} 时必须跳过 SoloveyCampfirePatch.Postfix。");

                var soloFakeVisual = Bare<NCreatureVisuals>();
                var (soloFakeRoom, soloFakeContainer) = CreateFakeMerchantRoom([localPlayer]);
                harness.SetFakeMerchantVisuals(soloFakeRoom, soloFakeContainer, [soloFakeVisual]);
                SoloveyValidFixture.SoloveyFakeMerchantPatch.Postfix([localPlayer], soloFakeContainer);
                Require(SoloveyValidFixture.SoloveyFakeMerchantPatch.Calls == 0,
                    $"单人假商人选 {nonSoloveySelection} 时必须跳过 SoloveyFakeMerchantPatch.Postfix。");
            }

            // Single-player Solovey selected -> attaches once across all 3 non-combat rooms; switch away -> skipped; switch back -> attaches once.
            selections["ironclad"] = "SoloveyIroncladSkin";
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            SoloveyValidFixture.SoloveyCampfirePatch.Reset();
            SoloveyValidFixture.SoloveyFakeMerchantPatch.Reset();

            var soloVisualSol = Bare<NMerchantCharacter>();
            var soloRoomSol = CreateMerchantRoom([localPlayer], [soloVisualSol]);
            SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(soloRoomSol, [localPlayer]);
            SoloveyValidFixture.SoloveyCampfirePatch.Postfix(CreateRestSiteCharacter(localPlayer));
            var soloFakeSolVisual = Bare<NCreatureVisuals>();
            var (soloFakeSolRoom, soloFakeSolContainer) = CreateFakeMerchantRoom([localPlayer]);
            harness.SetFakeMerchantVisuals(soloFakeSolRoom, soloFakeSolContainer, [soloFakeSolVisual]);
            SoloveyValidFixture.SoloveyFakeMerchantPatch.Postfix([localPlayer], soloFakeSolContainer);
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1 &&
                    SoloveyValidFixture.SoloveyCampfirePatch.AttachedPlayers.Count == 1 &&
                    SoloveyValidFixture.SoloveyFakeMerchantPatch.AttachedSlots.Count == 1,
                "单人选择苏罗薇时，真商店、火堆与假商人三处必须正常各自挂载 1 次。");

            // Switching from RedHood -> Solovey in standard shop attaches once and respects HasNode idempotency.
            selections["ironclad"] = "RedHoodIronclad";
            LjhcxSkinCompat.RefreshMerchantRoomVisual(soloRoomSol, localPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1,
                "商店切为小红帽时不得再次挂载苏罗薇。");
            selections["ironclad"] = "SoloveyIroncladSkin";
            LjhcxSkinCompat.RefreshMerchantRoomVisual(soloRoomSol, localPlayer, "ironclad");
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 2,
                "从非苏罗薇热切回苏罗薇时必须恰好挂载 1 次苏罗薇节点。");

            // Author master switch OFF skips non-combat attach even when Solovey is selected in Skin Changer.
            SoloveyValidFixture.SkinOptions.SetEnabled(false);
            SoloveyValidFixture.SoloveyCampfirePatch.Reset();
            SoloveyValidFixture.SoloveyCampfirePatch.Postfix(CreateRestSiteCharacter(localPlayer));
            Require(SoloveyValidFixture.SoloveyCampfirePatch.Calls == 0,
                "作者总开关关闭时火堆也必须跳过挂载。");
            SoloveyValidFixture.SkinOptions.SetEnabled(true);

            // Necrobinder (e.g., RedHoodNecrobinder) is unaffected by Ironclad campfire/shop gating.
            SoloveyValidFixture.SoloveyCampfirePatch.Reset();
            SoloveyValidFixture.SoloveyCampfirePatch.Postfix(CreateRestSiteCharacter(necroPlayer));
            Require(SoloveyValidFixture.SoloveyCampfirePatch.Calls == 1 &&
                    SoloveyValidFixture.SoloveyCampfirePatch.AttachedPlayers.Count == 0,
                "骨妹等非铁甲角色不得被火堆门控拦截或误挂载。");

            // 2. Dual-Ironclad multiplayer cold entry & hot-switch parity (both slot orders: RedHood@0+Solovey@1 and Solovey@0+RedHood@1).
            var hostNet = DispatchProxy.Create<INetHostGameService, StubMpNetService>();
            ((StubMpNetService)(object)hostNet).FixedNetId = localPlayer.NetId;
            ((StubMpNetService)(object)hostNet).FixedType = NetGameType.Host;
            AccessTools.Field(syncType, "_netService")!.SetValue(null, hostNet);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);

            var recordFakeVisualMethod = AccessTools.DeclaredMethod(
                typeof(RoomPlayerAppearance),
                "RecordFakeMerchantPlayerVisual")!;

            foreach (var hostUsesSolovey in new[] { false, true })
            {
                var hostSelection = hostUsesSolovey ? "SoloveyIroncladSkin" : "RedHoodIronclad";
                var clientSelection = hostUsesSolovey ? "RedHoodIronclad" : "SoloveyIroncladSkin";
                var expectedSoloveySlot = hostUsesSolovey ? 0 : 1;
                var expectedSoloveyPlayer = hostUsesSolovey ? localPlayer : remotePlayer;

                selections["ironclad"] = hostSelection;
                manual.Clear();
                manual[(localPlayer.NetId, "IRONCLAD")] = ("ironclad", hostSelection);
                manual[(remotePlayer.NetId, "IRONCLAD")] = ("ironclad", clientSelection);

                // Standard shop: preserve original list length=2, original slot indices, do not mutate caller list, only attach Solovey seat.
                SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
                var shopVis0 = Bare<NMerchantCharacter>();
                var shopVis1 = Bare<NMerchantCharacter>();
                RedHoodCompanionCompat.BindMerchantOwner(shopVis0, localPlayer);
                RedHoodCompanionCompat.BindMerchantOwner(shopVis1, remotePlayer);
                var shopPlayers = new List<Player> { localPlayer, remotePlayer };
                var shopRoom = CreateMerchantRoom(shopPlayers, [shopVis0, shopVis1]);
                SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(shopRoom, shopPlayers);
                Require(ReferenceEquals(shopPlayers[0], localPlayer) && ReferenceEquals(shopPlayers[1], remotePlayer),
                    "真商店逐席门控不得原地篡改传入的玩家列表。");
                Require(SoloveyValidFixture.SoloveyShopIdlePatch.LastPlayers?.Count == 2 &&
                        SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1 &&
                        SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots[0] == (expectedSoloveySlot, expectedSoloveyPlayer),
                    $"双铁甲联机真商店必须保留列表长度 2 与原下标，且仅挂载苏罗薇席位 {expectedSoloveySlot}。");

                // Hot-switch on host seat while remote keeps its skin.
                var toggledHostSelection = hostUsesSolovey ? "RedHoodIronclad" : "SoloveyIroncladSkin";
                selections["ironclad"] = toggledHostSelection;
                manual[(localPlayer.NetId, "IRONCLAD")] = ("ironclad", toggledHostSelection);
                SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
                var refreshedHostVis = Bare<NMerchantCharacter>();
                RedHoodCompanionCompat.BindMerchantOwner(refreshedHostVis, localPlayer);
                shopRoom = CreateMerchantRoom(shopPlayers, [refreshedHostVis, shopVis1]);
                LjhcxSkinCompat.RefreshMerchantRoomVisual(shopRoom, localPlayer, "ironclad");
                if (!hostUsesSolovey)
                {
                    Require(SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1 &&
                            ReferenceEquals(SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots[0].Player, localPlayer),
                        "双铁甲热切将主机切回苏罗薇时必须恰好挂载 1 次主机节点。");
                }
                else
                {
                    Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 0,
                        "双铁甲热切将主机切离苏罗薇时不得挂载苏罗薇节点。");
                }

                // Restore selections for rest site + fake merchant checks in this polarity.
                selections["ironclad"] = hostSelection;
                manual[(localPlayer.NetId, "IRONCLAD")] = ("ironclad", hostSelection);

                // Rest site: per-seat NRestSiteCharacter.Player gating.
                SoloveyValidFixture.SoloveyCampfirePatch.Reset();
                SoloveyValidFixture.SoloveyCampfirePatch.Postfix(CreateRestSiteCharacter(localPlayer));
                SoloveyValidFixture.SoloveyCampfirePatch.Postfix(CreateRestSiteCharacter(remotePlayer));
                Require(SoloveyValidFixture.SoloveyCampfirePatch.AttachedPlayers.Count == 1 &&
                        ReferenceEquals(SoloveyValidFixture.SoloveyCampfirePatch.AttachedPlayers[0], expectedSoloveyPlayer),
                    $"双铁甲联机火堆必须仅挂载苏罗薇席位（netId={expectedSoloveyPlayer.NetId}），小红帽席位不得挂载。");

                // Fake merchant: preserve original list length=2, original slot indices, do not mutate caller list, only attach Solovey seat.
                SoloveyValidFixture.SoloveyFakeMerchantPatch.Reset();
                var fmVis0 = Bare<NCreatureVisuals>();
                var fmVis1 = Bare<NCreatureVisuals>();
                var fmPlayers = new List<Player> { localPlayer, remotePlayer };
                var (fmRoom, fmContainer) = CreateFakeMerchantRoom(fmPlayers);
                harness.SetFakeMerchantVisuals(fmRoom, fmContainer, [fmVis0, fmVis1]);
                recordFakeVisualMethod.Invoke(null, [fmRoom, localPlayer.NetId, fmVis0]);
                recordFakeVisualMethod.Invoke(null, [fmRoom, remotePlayer.NetId, fmVis1]);
                SoloveyValidFixture.SoloveyFakeMerchantPatch.Postfix(fmPlayers, fmContainer);
                Require(ReferenceEquals(fmPlayers[0], localPlayer) && ReferenceEquals(fmPlayers[1], remotePlayer),
                    "假商人逐席门控不得原地篡改传入的玩家列表。");
                Require(SoloveyValidFixture.SoloveyFakeMerchantPatch.LastPlayerCount == 2 &&
                        SoloveyValidFixture.SoloveyFakeMerchantPatch.AttachedSlots.Count == 1 &&
                        SoloveyValidFixture.SoloveyFakeMerchantPatch.AttachedSlots[0] == (expectedSoloveySlot, expectedSoloveyPlayer),
                    $"双铁甲联机假商人必须保留列表长度 2 与原下标，且仅挂载苏罗薇席位 {expectedSoloveySlot}。");
            }

            // 3. Untrusted pairing & mixed custom-character lobby fallbacks must yield (keep existing behavior).
            selections["ironclad"] = "RedHoodIronclad";
            manual.Clear();
            manual[(localPlayer.NetId, "IRONCLAD")] = ("ironclad", "RedHoodIronclad");
            manual[(remotePlayer.NetId, "IRONCLAD")] = ("ironclad", "RedHoodIronclad");

            // Standard shop without BindMerchantOwner -> untrusted -> yields to author hook.
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            var unboundVis0 = Bare<NMerchantCharacter>();
            var unboundVis1 = Bare<NMerchantCharacter>();
            var unboundShop = CreateMerchantRoom([localPlayer, remotePlayer], [unboundVis0, unboundVis1]);
            SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(unboundShop, [localPlayer, remotePlayer]);
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 1 &&
                    SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 2,
                "多人真商店缺少 BindMerchantOwner 可信归属时必须退让，保持既有作者挂载行为。");

            // Single-player standard shop with visuals == null -> untrusted -> yields to author hook.
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            var nullVisualsShop = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom));
            GC.SuppressFinalize(nullVisualsShop);
            AccessTools.Field(typeof(NMerchantRoom), "_players").SetValue(nullVisualsShop, new List<Player> { localPlayer });
            AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals").SetValue(nullVisualsShop, null);
            SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(nullVisualsShop, [localPlayer]);
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 1 &&
                    SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1,
                "单人真商店 PlayerVisuals 为 null 时必须退让，保持既有作者挂载行为。");

            // Fake merchant without FakeMerchantVisualLedger entry -> untrusted -> yields to author hook.
            SoloveyValidFixture.SoloveyFakeMerchantPatch.Reset();
            var unboundFmPlayers = new List<Player> { localPlayer, remotePlayer };
            var (unboundFmRoom, unboundFmContainer) = CreateFakeMerchantRoom(unboundFmPlayers);
            harness.SetFakeMerchantVisuals(unboundFmRoom, unboundFmContainer, [Bare<NCreatureVisuals>(), Bare<NCreatureVisuals>()]);
            SoloveyValidFixture.SoloveyFakeMerchantPatch.Postfix(unboundFmPlayers, unboundFmContainer);
            Require(SoloveyValidFixture.SoloveyFakeMerchantPatch.Calls == 1 &&
                    SoloveyValidFixture.SoloveyFakeMerchantPatch.AttachedSlots.Count == 2,
                "多人假商人缺少创建台账记录时必须退让，保持既有作者挂载行为。");

            // Mixed lobby with third-party custom CharacterModel -> yields to native/author behavior.
            var customPlayer = Bare<Player>();
            AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(customPlayer, CreateCustomThirdPartyCharacterModel());
            AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(customPlayer, 4004UL);
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            var mixedVis0 = Bare<NMerchantCharacter>();
            var mixedVis1 = Bare<NMerchantCharacter>();
            RedHoodCompanionCompat.BindMerchantOwner(mixedVis0, localPlayer);
            RedHoodCompanionCompat.BindMerchantOwner(mixedVis1, customPlayer);
            var mixedShop = CreateMerchantRoom([localPlayer, customPlayer], [mixedVis0, mixedVis1]);
            SoloveyValidFixture.SoloveyShopIdlePatch.Postfix(mixedShop, [localPlayer, customPlayer]);
            Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 1 &&
                    SoloveyValidFixture.SoloveyShopIdlePatch.AttachedSlots.Count == 1,
                "自定义角色混编多人局必须退让并保留原有列表，不屏蔽作者调用。");
        }
        finally
        {
            manual.Clear();
            foreach (DictionaryEntry entry in oldManual)
            {
                manual[entry.Key] = entry.Value;
            }

            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = previousRosterResolver;
            AccessTools.Field(syncType, "_netService")!.SetValue(null, previousNetService);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, previousInRun);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, previousHasActiveRunState);
            AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").SetValue(null, previousLocalNetId);
            SoloveyValidFixture.SkinOptions.Reset();
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            SoloveyValidFixture.SoloveyCampfirePatch.Reset();
            SoloveyValidFixture.SoloveyFakeMerchantPatch.Reset();
        }
    }

    private sealed class TeammateShopHotSwitchHarness : IDisposable
    {
        private static TeammateShopHotSwitchHarness? _active;
        private readonly Harmony _harmony = new("tests.ljhcx-teammate-shop-hotswitch." + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<Node, List<Node>> _children = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Node?> _parents = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, string> _names = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel)> _canvas = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Control> _bounds = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Control, Vector2> _controlSizes = new(ReferenceEqualityComparer.Instance);
        private readonly ConditionalWeakTable<StringName, string> _stringNames = new();
        private readonly ConditionalWeakTable<NodePath, string> _nodePaths = new();
        private readonly ConditionalWeakTable<Godot.Collections.Array<Node>, List<Node>> _childArrays = new();

        public NMerchantRoom? ActiveMerchantRoom;
        public Player? LocalPlayer;
        public readonly Queue<NMerchantCharacter> PendingShopVisuals = new();
        public float MockVisualHeight = 180f;

        public TeammateShopHotSwitchHarness()
        {
            _active = this;
            PatchAll();
        }

        public static T Bare<T>() where T : class
        {
            var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(obj);
            return obj;
        }

        public NMerchantCharacter NewShopVisual(string name)
        {
            var v = Bare<NMerchantCharacter>();
            _names[v] = name;
            _canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            return v;
        }

        public List<Node> GetChildrenList(Node parent) =>
            _children.TryGetValue(parent, out var list) ? [.. list] : [];

        public string GetNodeName(Node node) =>
            _names.GetValueOrDefault(node, string.Empty);

        public void AddChildDirect(Node parent, Node child, string? name = null)
        {
            if (name != null) _names[child] = name;
            MockAddChild(parent, child);
        }

        public void Dispose()
        {
            _harmony.UnpatchAll(_harmony.Id);
            if (ReferenceEquals(_active, this))
            {
                _active = null;
            }
        }

        private void PatchAll()
        {
            void Prefix(MethodBase? m, string name)
            {
                if (m != null) _harmony.Patch(m, prefix: new HarmonyMethod(typeof(TeammateShopHotSwitchHarness), name));
            }

            Prefix(AccessTools.Constructor(typeof(SoloveyValidFixture.SoloveyShopIdle), Type.EmptyTypes), nameof(MockSoloveyShopIdleCtor));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]), nameof(MockIsInstanceValidTrue));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)), nameof(MockGetInstanceId));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Free)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)), nameof(MockVoid));
            Prefix(typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0), nameof(MockGetParent));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.AddChild)), nameof(MockAddChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild)), nameof(MockRemoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.MoveChild)), nameof(MockMoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.GetIndex)), nameof(MockGetIndex));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.HasNode), [typeof(NodePath)]), nameof(MockHasNode));
            Prefix(typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetChildren) && !m.IsGenericMethod && m.GetParameters().Length == 1), nameof(MockGetChildren));
            Prefix(AccessTools.Method(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.GetEnumerator)), nameof(MockArrayGetEnumerator));
            Prefix(AccessTools.PropertyGetter(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.Count)), nameof(MockArrayGetCount));
            var nonGenericGetEnum = typeof(Godot.Collections.Array<Node>)
                .GetInterfaceMap(typeof(IEnumerable))
                .TargetMethods
                .Single(m => m.Name.EndsWith("GetEnumerator", StringComparison.Ordinal));
            Prefix(nonGenericGetEnum, nameof(MockArrayGetEnumeratorNonGeneric));
            Prefix(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)), nameof(MockGetName));
            Prefix(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name)), nameof(MockSetName));
            Prefix(AccessTools.PropertyGetter(typeof(Node2D), nameof(Node2D.Position)), nameof(MockGetPosition));
            Prefix(AccessTools.PropertySetter(typeof(Node2D), nameof(Node2D.Position)), nameof(MockSetPosition));
            Prefix(AccessTools.PropertyGetter(typeof(Node2D), nameof(Node2D.Scale)), nameof(MockGetScale));
            Prefix(AccessTools.PropertySetter(typeof(Node2D), nameof(Node2D.Scale)), nameof(MockSetScale));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)), nameof(MockGetVisible));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible)), nameof(MockSetVisible));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)), nameof(MockGetModulate));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)), nameof(MockSetModulate));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)), nameof(MockGetSelfModulate));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)), nameof(MockSetSelfModulate));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.ZIndex)), nameof(MockGetZIndex));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.ZIndex)), nameof(MockSetZIndex));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.ZAsRelative)), nameof(MockGetZAsRelative));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.ZAsRelative)), nameof(MockSetZAsRelative));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Size)), nameof(MockGetControlSize));
            Prefix(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.Bounds)), nameof(MockGetBounds));
            Prefix(AccessTools.Constructor(typeof(StringName), [typeof(string)]), nameof(MockStringNameCtor));
            Prefix(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]), nameof(MockStringNameImplicit));
            Prefix(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)), nameof(MockStringNameToString));
            Prefix(AccessTools.Constructor(typeof(NodePath), [typeof(string)]), nameof(MockNodePathCtor));
            Prefix(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]), nameof(MockNodePathImplicit));

            Prefix(AccessTools.PropertyGetter(typeof(NMerchantRoom), nameof(NMerchantRoom.Instance)), nameof(MockMerchantRoomInstance));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.GetLocalPlayer)), nameof(MockGetLocalPlayer));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), "InstantiateMerchantCharacterVisual"), nameof(MockInstantiateShopVisual));
            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.Begin)), nameof(MockNullResult));
            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginRuntimeResourceScope)), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginCharacterRuntimeResourceScope)), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(SkinService), "BeginRuntimeResourceScopeCore"), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(TomJerryOstyCompat), nameof(TomJerryOstyCompat.TryIsolateOutgoingShopActor)), nameof(MockNullResult));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.RestoreUnselectedNodeReadyBehaviors)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget)), nameof(MockEmptyReplay));
            Prefix(AccessTools.Method(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals)), nameof(MockCreateVisuals));
        }

        private sealed class NoOpDisposable : IDisposable { public static readonly NoOpDisposable Instance = new(); public void Dispose() { } }
        private static bool MockSoloveyShopIdleCtor(SoloveyValidFixture.SoloveyShopIdle __instance)
        {
            GC.SuppressFinalize(__instance);
            __instance.Height = 1f;
            return false;
        }
        private static bool MockVoid() => false;
        private static bool MockNullResult(ref object? __result) { __result = null; return false; }
        private static bool MockNoOpDisposable(ref IDisposable? __result) { __result = NoOpDisposable.Instance; return false; }
        private static bool MockEmptyReplay(ref IReadOnlyList<(string ProviderId, IReadOnlyList<Node> AddedRoots)> __result)
        {
            __result = Array.Empty<(string ProviderId, IReadOnlyList<Node> AddedRoots)>();
            return false;
        }
        private static bool MockIsInstanceValidTrue(GodotObject? __0, ref bool __result) { __result = __0 != null; return false; }
        private static bool MockGetInstanceId(GodotObject __instance, ref ulong __result) { __result = (ulong)(uint)RuntimeHelpers.GetHashCode(__instance); return false; }
        private static bool MockGetParent(Node __instance, ref Node? __result) { __result = _active?._parents.GetValueOrDefault(__instance); return false; }
        private static bool MockAddChild(Node __instance, Node __0)
        {
            var h = _active!;
            if (!h._children.TryGetValue(__instance, out var list)) { list = []; h._children[__instance] = list; }
            if (!list.Contains(__0)) list.Add(__0);
            h._parents[__0] = __instance;
            return false;
        }
        private static bool MockRemoveChild(Node __instance, Node __0)
        {
            var h = _active!;
            if (h._children.TryGetValue(__instance, out var list)) list.Remove(__0);
            h._parents[__0] = null;
            return false;
        }
        private static bool MockMoveChild(Node __instance, Node __0, int __1)
        {
            var h = _active!;
            if (h._children.TryGetValue(__instance, out var list) && list.Remove(__0))
                list.Insert(Math.Clamp(__1, 0, list.Count), __0);
            return false;
        }
        private static bool MockGetIndex(Node __instance, ref int __result)
        {
            var h = _active!;
            __result = h._parents.TryGetValue(__instance, out var p) && p != null && h._children.TryGetValue(p, out var list)
                ? list.IndexOf(__instance) : -1;
            return false;
        }
        private static bool MockHasNode(Node __instance, NodePath __0, ref bool __result)
        {
            var h = _active!;
            if (__0 != null && h._nodePaths.TryGetValue(__0, out var name) &&
                h._children.TryGetValue(__instance, out var list))
            {
                __result = list.Any(child => string.Equals(h._names.GetValueOrDefault(child, string.Empty), name, StringComparison.Ordinal));
                return false;
            }
            __result = false;
            return false;
        }
        private static bool MockGetChildren(Node __instance, ref Godot.Collections.Array<Node> __result)
        {
            var arr = Bare<Godot.Collections.Array<Node>>();
            var list = _active!._children.TryGetValue(__instance, out var existing) ? existing.ToList() : [];
            _active._childArrays.AddOrUpdate(arr, list);
            __result = arr;
            return false;
        }
        private static bool MockArrayGetEnumerator(Godot.Collections.Array<Node> __instance, ref IEnumerator<Node> __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list)) { __result = list.GetEnumerator(); return false; }
            return true;
        }
        private static bool MockArrayGetEnumeratorNonGeneric(Godot.Collections.Array<Node> __instance, ref IEnumerator __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list)) { __result = list.GetEnumerator(); return false; }
            return true;
        }
        private static bool MockArrayGetCount(Godot.Collections.Array<Node> __instance, ref int __result)
        {
            if (_active != null && _active._childArrays.TryGetValue(__instance, out var list)) { __result = list.Count; return false; }
            return true;
        }
        private static bool MockGetName(Node __instance, ref StringName __result)
        {
            var sn = Bare<StringName>();
            _active!._stringNames.AddOrUpdate(sn, _active._names.GetValueOrDefault(__instance, string.Empty));
            __result = sn;
            return false;
        }
        private static bool MockSetName(Node __instance, StringName __0)
        {
            _active!._names[__instance] = __0 != null && _active._stringNames.TryGetValue(__0, out var s) ? s : string.Empty;
            return false;
        }
        private static (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel) GetCanvas(Node n) =>
            _active!._canvas.GetValueOrDefault(n, (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true));
        private static void SetCanvas(Node n, (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel) v) =>
            _active!._canvas[n] = v;
        private static bool MockGetPosition(Node2D __instance, ref Vector2 __result) { __result = GetCanvas(__instance).Pos; return false; }
        private static bool MockSetPosition(Node2D __instance, Vector2 __0) { var v = GetCanvas(__instance); v.Pos = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetScale(Node2D __instance, ref Vector2 __result) { __result = GetCanvas(__instance).Scale; return false; }
        private static bool MockSetScale(Node2D __instance, Vector2 __0) { var v = GetCanvas(__instance); v.Scale = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetVisible(CanvasItem __instance, ref bool __result) { __result = GetCanvas(__instance).Visible; return false; }
        private static bool MockSetVisible(CanvasItem __instance, bool __0) { var v = GetCanvas(__instance); v.Visible = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetModulate(CanvasItem __instance, ref Color __result) { __result = GetCanvas(__instance).Modulate; return false; }
        private static bool MockSetModulate(CanvasItem __instance, Color __0) { var v = GetCanvas(__instance); v.Modulate = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetSelfModulate(CanvasItem __instance, ref Color __result) { __result = GetCanvas(__instance).SelfModulate; return false; }
        private static bool MockSetSelfModulate(CanvasItem __instance, Color __0) { var v = GetCanvas(__instance); v.SelfModulate = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetZIndex(CanvasItem __instance, ref int __result) { __result = GetCanvas(__instance).ZIndex; return false; }
        private static bool MockSetZIndex(CanvasItem __instance, int __0) { var v = GetCanvas(__instance); v.ZIndex = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetZAsRelative(CanvasItem __instance, ref bool __result) { __result = GetCanvas(__instance).ZRel; return false; }
        private static bool MockSetZAsRelative(CanvasItem __instance, bool __0) { var v = GetCanvas(__instance); v.ZRel = __0; SetCanvas(__instance, v); return false; }
        private static bool MockGetControlSize(Control __instance, ref Vector2 __result)
        {
            __result = _active!._controlSizes.TryGetValue(__instance, out var size) ? size : new Vector2(120f, _active.MockVisualHeight);
            return false;
        }
        private static bool MockGetBounds(Node __instance, ref Control __result)
        {
            __result = _active!._bounds.TryGetValue(__instance, out var c) ? c : Bare<Control>();
            return false;
        }
        private static bool MockStringNameCtor(StringName __instance, string __0) { _active!._stringNames.AddOrUpdate(__instance, __0); return false; }
        private static bool MockStringNameImplicit(string __0, ref StringName __result)
        {
            var sn = Bare<StringName>();
            _active!._stringNames.AddOrUpdate(sn, __0);
            __result = sn;
            return false;
        }
        private static bool MockStringNameToString(StringName __instance, ref string __result)
        {
            __result = _active!._stringNames.TryGetValue(__instance, out var s) ? s : string.Empty;
            return false;
        }
        private static bool MockNodePathCtor(NodePath __instance, string __0) { _active!._nodePaths.AddOrUpdate(__instance, __0); return false; }
        private static bool MockNodePathImplicit(string __0, ref NodePath __result)
        {
            var np = Bare<NodePath>();
            _active!._nodePaths.AddOrUpdate(np, __0);
            __result = np;
            return false;
        }
        private static bool MockMerchantRoomInstance(ref NMerchantRoom? __result) { __result = _active?.ActiveMerchantRoom; return false; }
        private static bool MockGetLocalPlayer(ref Player? __result) { __result = _active?.LocalPlayer; return false; }
        private static bool MockInstantiateShopVisual(ref NMerchantCharacter __result) { __result = _active!.PendingShopVisuals.Dequeue(); return false; }
        private static bool MockCreateVisuals(ref NCreatureVisuals __result)
        {
            var v = Bare<NCreatureVisuals>();
            var bounds = Bare<Control>();
            _active!._controlSizes[bounds] = new Vector2(120f, _active.MockVisualHeight);
            _active._bounds[v] = bounds;
            _active._canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            __result = v;
            return false;
        }
    }

    private static void VerifyStandardShopTeammateHotSwitch(IDictionary<string, string> selections)
    {
        var previousLocalNetId = AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").GetValue(null);
        var previousRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;
        var syncType = typeof(MultiplayerSkinSync);
        var previousNetService = AccessTools.Field(syncType, "_netService")!.GetValue(null);
        var previousInRun = AccessTools.Field(syncType, "_inRun")!.GetValue(null);
        var previousHasActiveRunState = AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.GetValue(null);
        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var catalogProperty = AccessTools.Property(typeof(SkinService), nameof(SkinService.Catalog))!;
        var previousCatalog = catalogProperty.GetValue(null);
        var tempRoot = Path.Combine(Path.GetTempPath(), "sts2-ljhcx-shop-hotswitch-" + Guid.NewGuid().ToString("N"));
        SkinCatalog? tempCatalog = null;

        static Player CreateShopPlayer(ulong netId)
        {
            var player = CreatePlayer(typeof(Ironclad), netId);
            var creature = TeammateShopHotSwitchHarness.Bare<Creature>();
            AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(creature, player);
            AccessTools.Field(typeof(Player), "<Creature>k__BackingField")!.SetValue(player, creature);
            return player;
        }

        try
        {
            Directory.CreateDirectory(tempRoot);
            var gamePack = Path.Combine(tempRoot, "game.pck");
            PckArchive.Write(gamePack, new Dictionary<string, byte[]>
            {
                ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
                ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
            });
            var redHoodPck = Path.Combine(tempRoot, "RedHoodIronclad.pck");
            PckArchive.Write(redHoodPck, new Dictionary<string, byte[]>
            {
                ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
            });
            tempCatalog = SkinCatalog.Build(gamePack, [
                new SkinModDescriptor("RedHoodIronclad", "RedHood", redHoodPck, false, tempRoot, false),
                new SkinModDescriptor("SoloveyIroncladSkin", "Solovey", null, false, tempRoot, true)
            ]);
            catalogProperty.SetValue(null, tempCatalog);

            using var h = new TeammateShopHotSwitchHarness();
            var localPlayer = CreateShopPlayer(1001UL);
            var remotePlayer = CreateShopPlayer(2002UL);
            h.LocalPlayer = localPlayer;
            AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").SetValue(null, localPlayer.NetId);
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () =>
            [
                (localPlayer.NetId, localPlayer.Character),
                (remotePlayer.NetId, remotePlayer.Character)
            ];
            var hostNet = DispatchProxy.Create<INetHostGameService, StubMpNetService>();
            ((StubMpNetService)(object)hostNet).FixedNetId = localPlayer.NetId;
            ((StubMpNetService)(object)hostNet).FixedType = NetGameType.Host;
            AccessTools.Field(syncType, "_netService")!.SetValue(null, hostNet);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, true);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, true);
            SoloveyValidFixture.SkinOptions.SetEnabled(true);

            var roomType = typeof(NMerchantRoom).IsAbstract
                ? typeof(NMerchantRoom).Assembly.GetTypes().First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
                : typeof(NMerchantRoom);

            foreach (var hostUsesSolovey in new[] { false, true })
            {
                var hostSelection = hostUsesSolovey ? "SoloveyIroncladSkin" : "RedHoodIronclad";
                selections["ironclad"] = hostSelection;
                manual.Clear();
                manual[(localPlayer.NetId, "IRONCLAD")] = ("ironclad", hostSelection);
                manual[(remotePlayer.NetId, "IRONCLAD")] = ("ironclad", "SoloveyIroncladSkin");

                var roomParent = TeammateShopHotSwitchHarness.Bare<Node>();
                var slot0Initial = h.NewShopVisual("ShopPlayer0");
                var slot1Initial = h.NewShopVisual("ShopPlayer1");
                h.AddChildDirect(roomParent, slot0Initial);
                h.AddChildDirect(roomParent, slot1Initial);
                RedHoodCompanionCompat.BindMerchantOwner(slot0Initial, localPlayer);
                RedHoodCompanionCompat.BindMerchantOwner(slot1Initial, remotePlayer);

                Node? hostActorRef = null;
                if (hostUsesSolovey)
                {
                    var hostActor = new SoloveyValidFixture.SoloveyShopIdle();
                    hostActor.SkinPlayer = localPlayer;
                    hostActor.Height = 180f;
                    h.AddChildDirect(slot0Initial, hostActor, "SoloveyShopIdle");
                    hostActorRef = hostActor;
                }

                var shopPlayers = new List<Player> { localPlayer, remotePlayer };
                var shopVisuals = new List<NMerchantCharacter> { slot0Initial, slot1Initial };
                var shopRoom = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(roomType);
                GC.SuppressFinalize(shopRoom);
                AccessTools.Field(typeof(NMerchantRoom), "_players")!.SetValue(shopRoom, shopPlayers);
                AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals")!.SetValue(shopRoom, shopVisuals);
                h.ActiveMerchantRoom = shopRoom;

                List<SoloveyValidFixture.SoloveyShopIdle> GetSoloveyNodes(NMerchantCharacter visual) =>
                    h.GetChildrenList(visual)
                        .Where(c => h.GetNodeName(c) == "SoloveyShopIdle")
                        .OfType<SoloveyValidFixture.SoloveyShopIdle>()
                        .ToList();

                void AssertSlot0Unchanged()
                {
                    Require(ReferenceEquals(shopVisuals[0], slot0Initial),
                        "真商店热切队友时第 0 槽视觉节点引用必须保持不变。");
                    var slot0Actors = GetSoloveyNodes(slot0Initial);
                    if (hostUsesSolovey)
                    {
                        Require(slot0Actors.Count == 1 && ReferenceEquals(slot0Actors[0], hostActorRef),
                            "主机选中苏罗薇时，第 0 槽既有苏罗薇节点引用与数量必须保持不变。");
                    }
                    else
                    {
                        Require(slot0Actors.Count == 0,
                            "主机未选苏罗薇时，第 0 槽不得因队友刷新而被误挂苏罗薇节点。");
                    }
                }

                // 1. Switch teammate while selected = SoloveyIroncladSkin via TryRefreshPlayer -> slot 1 has exactly 1 node.
                SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
                var slot1SoloveyFirst = h.NewShopVisual("ShopPlayer1_Solovey1");
                h.PendingShopVisuals.Enqueue(slot1SoloveyFirst);
                Require(MerchantRuntimeAppearance.TryRefreshPlayer(remotePlayer, out var err1) && err1 == null,
                    $"真商店队友初始刷新苏罗薇应成功，实际 error={err1}");
                var actors1 = GetSoloveyNodes(shopVisuals[1]);
                Require(ReferenceEquals(shopVisuals[1], slot1SoloveyFirst) &&
                        actors1.Count == 1 &&
                        ReferenceEquals(actors1[0].SkinPlayer, remotePlayer) &&
                        Math.Abs(actors1[0].Height - 180f) < 0.01f,
                    "真商店队友刷新为苏罗薇后，第 1 槽必须恰好挂载 1 个归属队友的 SoloveyShopIdle 节点。");
                Require(SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 0,
                    "真商店队友单槽热切不得调用作者从 PlayerVisuals[0] 起算的全房委托。");
                AssertSlot0Unchanged();

                // 2. Switch teammate away -> RedHoodIronclad and Base (__base__) -> slot 1 has 0 nodes.
                foreach (var nonSoloveySelection in new[] { "RedHoodIronclad", SkinCatalog.BaseOptionId })
                {
                    manual[(remotePlayer.NetId, "IRONCLAD")] = ("ironclad", nonSoloveySelection);
                    var slot1Other = h.NewShopVisual("ShopPlayer1_" + nonSoloveySelection);
                    h.PendingShopVisuals.Enqueue(slot1Other);
                    Require(MerchantRuntimeAppearance.TryRefreshPlayer(remotePlayer, out var errAway) && errAway == null,
                        $"真商店队友切离苏罗薇到 {nonSoloveySelection} 应成功，实际 error={errAway}");
                    Require(ReferenceEquals(shopVisuals[1], slot1Other) &&
                            GetSoloveyNodes(shopVisuals[1]).Count == 0 &&
                            SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 0,
                        $"真商店队友切为 {nonSoloveySelection} 后第 1 槽不得挂载苏罗薇节点且不得调用全房委托。");
                    AssertSlot0Unchanged();
                }

                // 3. Switch teammate back to SoloveyIroncladSkin via TryRefreshPlayer -> slot 1 has exactly 1 node, slot 0 unchanged.
                manual[(remotePlayer.NetId, "IRONCLAD")] = ("ironclad", "SoloveyIroncladSkin");
                var slot1SoloveyBack = h.NewShopVisual("ShopPlayer1_SoloveyBack");
                h.PendingShopVisuals.Enqueue(slot1SoloveyBack);
                Require(MerchantRuntimeAppearance.TryRefreshPlayer(remotePlayer, out var errBack) && errBack == null,
                    $"真商店队友切回苏罗薇应成功，实际 error={errBack}");
                var actorsBack = GetSoloveyNodes(shopVisuals[1]);
                Require(ReferenceEquals(shopVisuals[1], slot1SoloveyBack) &&
                        actorsBack.Count == 1 &&
                        ReferenceEquals(actorsBack[0].SkinPlayer, remotePlayer) &&
                        Math.Abs(actorsBack[0].Height - 180f) < 0.01f &&
                        SoloveyValidFixture.SoloveyShopIdlePatch.Calls == 0,
                    "真商店队友切回苏罗薇后第 1 槽必须恰好挂载 1 个归属队友的 SoloveyShopIdle 节点，且不得调用全房委托。");
                AssertSlot0Unchanged();

                // 4. Idempotency: re-invoking on the same node when SoloveyShopIdle already exists keeps count == 1.
                LjhcxSkinCompat.RefreshMerchantRoomPlayerVisual(shopRoom, remotePlayer, shopVisuals[1], "ironclad");
                var actorsIdempotent = GetSoloveyNodes(shopVisuals[1]);
                Require(actorsIdempotent.Count == 1 && ReferenceEquals(actorsIdempotent[0], actorsBack[0]),
                    "真商店队友同一节点已存在 SoloveyShopIdle 时再次补挂必须幂等（保持恰好 1 个节点）。");
                AssertSlot0Unchanged();

                // 5. Untrusted pairing: mismatched players/visuals count causes TryRefreshPlayer to reject cleanly.
                shopPlayers.Add(CreateShopPlayer(3003UL));
                Require(!MerchantRuntimeAppearance.TryRefreshPlayer(remotePlayer, out _),
                    "真商店玩家与视觉列表配对不可信时 TryRefreshPlayer 必须拒绝。");
                AssertSlot0Unchanged();
            }
        }
        finally
        {
            manual.Clear();
            foreach (DictionaryEntry entry in oldManual)
            {
                manual[entry.Key] = entry.Value;
            }

            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = previousRosterResolver;
            AccessTools.Field(syncType, "_netService")!.SetValue(null, previousNetService);
            AccessTools.Field(syncType, "_inRun")!.SetValue(null, previousInRun);
            AccessTools.Field(syncType, "_hasActiveRunAppearanceState")!.SetValue(null, previousHasActiveRunState);
            AccessTools.Field(typeof(LocalContext), "<NetId>k__BackingField").SetValue(null, previousLocalNetId);
            SoloveyValidFixture.SkinOptions.Reset();
            SoloveyValidFixture.SoloveyShopIdlePatch.Reset();
            catalogProperty.SetValue(null, previousCatalog);
            tempCatalog?.Dispose();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static Player CreatePlayer(Type characterType, ulong netId = 1001UL)
    {
        var character = (CharacterModel)RuntimeHelpers.GetUninitializedObject(characterType);
        var entry = characterType == typeof(Ironclad) ? "IRONCLAD" :
                    characterType == typeof(Necrobinder) ? "NECROBINDER" :
                    characterType.Name.ToUpperInvariant();
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(character, new ModelId("CHARACTER", entry));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField").SetValue(player, character);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField").SetValue(player, netId);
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
        internal Player? SkinPlayer;
        internal float Height = 1f;
        internal string? LastClip;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public SoloveyShopIdle() { }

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
        public static List<(int Index, Player Player)> AttachedSlots { get; } = [];

        public static void Reset()
        {
            Calls = 0;
            LastRoom = null;
            LastPlayers = null;
            AttachedSlots.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Postfix(NMerchantRoom __instance, List<Player> ____players)
        {
            Calls++;
            LastRoom = __instance;
            LastPlayers = ____players;
            for (var i = 0; i < ____players.Count; i++)
            {
                if (____players[i]?.Character is Ironclad)
                {
                    AttachedSlots.Add((i, ____players[i]));
                }
            }
        }
    }

    internal static class SoloveyCampfirePatch
    {
        public static int Calls { get; private set; }
        public static List<Player> AttachedPlayers { get; } = [];

        public static void Reset()
        {
            Calls = 0;
            AttachedPlayers.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Postfix(NRestSiteCharacter __instance)
        {
            Calls++;
            if (__instance.Player?.Character is Ironclad)
            {
                AttachedPlayers.Add(__instance.Player);
            }
        }
    }

    internal static class SoloveyFakeMerchantPatch
    {
        public static int Calls { get; private set; }
        public static int LastPlayerCount { get; private set; }
        public static List<(int Index, Player Player)> AttachedSlots { get; } = [];

        public static void Reset()
        {
            Calls = 0;
            LastPlayerCount = 0;
            AttachedSlots.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Postfix(List<Player> ____players, Control ____characterContainer)
        {
            Calls++;
            LastPlayerCount = ____players.Count;
            for (var i = 0; i < ____players.Count; i++)
            {
                if (____players[i]?.Character is Ironclad)
                {
                    AttachedSlots.Add((i, ____players[i]));
                }
            }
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
