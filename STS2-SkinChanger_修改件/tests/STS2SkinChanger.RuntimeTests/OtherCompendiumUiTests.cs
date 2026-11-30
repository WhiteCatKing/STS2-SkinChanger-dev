using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using STS2SkinChanger;

internal static class OtherCompendiumUiTests
{
    internal static void Run()
    {
        var assembly = typeof(Entry).Assembly;
        var regions = assembly.GetType("STS2SkinChanger.Core.EventRegionPolicy");
        Require(regions != null, "事件图鉴需要使用地区事件池分组，而非全事件平铺列表。");
        var grouped = (IReadOnlyDictionary<string, string[]>)AccessTools.Method(regions, "Group").Invoke(null,
            [new[] { "A", "B", "SHARED", "MODDED", "A" },
                new Dictionary<string, IEnumerable<string>> { ["act1"] = new[] { "A", "SHARED", "UNKNOWN" },
                    ["act2"] = new[] { "B", "A" }, ["empty"] = Array.Empty<string>() }, new[] { "SHARED", "MISSING" }])!;
        Require(grouped.Keys.SequenceEqual(new[] { "__global__", "act1", "act2", "__shared__", "__other__" }) &&
                grouped["__global__"].SequenceEqual(new[] { "A", "B", "SHARED", "MODDED" }) &&
                grouped["act1"].SequenceEqual(new[] { "A" }) && grouped["act2"].SequenceEqual(new[] { "B", "A" }) &&
                grouped["__shared__"].SequenceEqual(new[] { "SHARED" }) && grouped["__other__"].SequenceEqual(new[] { "MODDED" }),
            "最前提供收录全部可预览事件的全局分组，按真实地区归属保留多地区事件，跨地区事件单列，不收录不可预览条目，不遗漏未知 Mod 地区事件。");
        var screen = assembly.GetType("STS2SkinChanger.Ui.AncientCompendiumScreen", true)!;
        var regionRefresh = AccessTools.Method(screen, "RefreshEventRegions");
        var actCatalog = assembly.GetType("STS2SkinChanger.Core.ActCatalog", true)!;
        var enumerateActs = AccessTools.Method(actCatalog, "Enumerate");
        Require(Calls(regionRefresh, actCatalog, "get_All") &&
                Calls(enumerateActs, typeof(MegaCrit.Sts2.Core.Models.ModelDb), "get_AllAbstractModelSubtypes") &&
                Calls(enumerateActs, typeof(MegaCrit.Sts2.Core.Models.ModelDb), "get_Acts") &&
                Calls(regionRefresh, typeof(MegaCrit.Sts2.Core.Models.ModelDb), "get_AllSharedEvents") &&
                Calls(AccessTools.Method(screen, "RefreshAncients"), screen, "RefreshEventRegions"),
            "实际图鉴列表必须读取游戏地区池，并在切换分类和重开时刷新，不能只测试未接入的分组函数。");
        var translations = (IDictionary)AccessTools.Field(screen, "EventRegionNames").GetValue(null)!;
        Require(translations.Count == 15 && translations.Values.Cast<(string Global, string Shared, string Other)>()
            .All(t => !string.IsNullOrWhiteSpace(t.Global) && !string.IsNullOrWhiteSpace(t.Shared) && !string.IsNullOrWhiteSpace(t.Other)), "地区补充分组（含全局）须提供全部语言。");

        var boundsMethod = AccessTools.Method(assembly.GetType("STS2SkinChanger.Core.EventPreviewPolicy", true), "TextBounds");
        Require(boundsMethod.GetParameters().Length == 3, "事件正文高度不能再以皮肤选择按钮的固定 Y 坐标截断。");
        Rect2 Bounds(float content) => (Rect2)boundsMethod.Invoke(null,
            [new Vector2(1920, 1080), new Rect2(922, 255, 800, 40), content])!;
        var ordinary = Bounds(700);
        Require(ordinary.Position == new Vector2(922, 255) && ordinary.Size.X == 820 && ordinary.Size.Y >= 700,
            "普通页应保留原生正文位置和选项宽度，并完整显示原本能容纳的内容。");
        var tall = Bounds(940);
        Require(tall.Position.Y < 255 && tall.Position.Y >= 96 && tall.Size.Y >= 940 && tall.End.Y <= 1056,
            "较长页面应先利用上方空余高度，不缩小字体或提前滚动。");
        var overflow = Bounds(1300);
        Require(overflow.Position.Y == 96 && overflow.Size.Y == 960,
            "真正超出屏幕的页面仍需滚动，不能把按钮放到屏幕外。");

        var drawer = assembly.GetType("STS2SkinChanger.Ui.CompendiumSidebarPolicy");
        Require(drawer != null, "右侧面板需要统一悬停策略，不能依赖子按钮的 MouseExited 收起。");
        float X(float viewport, float width, bool open) => (float)AccessTools.Method(drawer, "X").Invoke(null, [viewport, width, open])!;
        foreach (var width in new[] { 300f, 380f, 440f })
        {
            Require(Math.Abs(1920 - X(1920, width, false) - width * .1f) < .001f && X(1920, width, true) == 1920 - width,
                "收起只留面板宽度的 10%，展开回原位置，不能误用屏幕的 10%。");
        }
        bool Expand(bool mouse, bool popup, bool keyboard, bool allowed) => (bool)AccessTools.Method(drawer, "ShouldExpand")
            .Invoke(null, [mouse, popup, keyboard, allowed])!;
        Require(Expand(true, false, false, true) && Expand(false, true, false, true) && Expand(false, false, true, true) &&
                !Expand(false, false, false, true) && !Expand(true, true, true, false),
            "子项悬停、下拉菜单和键盘操作保持展开，离开收起，商店库存覆盖期间不能抢输入。");
        var controller = assembly.GetType("STS2SkinChanger.Ui.CompendiumSidebarDrawer", true)!;
        var idleX = AccessTools.Method(drawer, "IdleX");
        Require(idleX != null, "收起侧栏需要独立的 5%–10% 缓动边界。");
        Require((float)idleX!.Invoke(null, [1920f, 380f, false])! == 1901f &&
                (float)idleX.Invoke(null, [1920f, 380f, true])! == 1882f,
            "缓动应以面板宽度为基准，在 19–38 像素露出之间变化。");
        Require(Calls(AccessTools.Method(controller, "StartIdle"), typeof(Tween), "SetLoops") &&
                Calls(AccessTools.Method(controller, "Disconnect"), controller, "StopAnimation"),
            "缓动必须使用可取消的 Tween，退出时不能残留循环。");
        var contextual = assembly.GetType("STS2SkinChanger.Ui.ContextualSkinControls", true)!;
        Require(Calls(AccessTools.Method(contextual, "ApplyCompactButtonTheme"),
            assembly.GetType("STS2SkinChanger.Ui.ModThemeRuntime", true)!, "Button"),
            "怪物优先级、预设、重置的共用按钮样式必须绑定实时主题。");
        Require(Calls(AccessTools.Method(controller, "Connect"), typeof(Window), "add_WindowInput") &&
                Calls(AccessTools.Method(controller, "Disconnect"), typeof(Window), "remove_WindowInput"),
            "面板只在可见时监听原生输入，隐藏和退出必须停止监听，不增加永久逐帧轮询。");
        CheckReplacedCompendiumLayout(assembly);
        Console.WriteLine("Other compendium UI passed: event regions, full-height text, hover drawer and replaced-layout overlay.");
    }

    private static NCompendiumSubmenu _compendium = null!;
    private static HBoxContainer _nativeRow = null!;
    private static Viewport _viewport = null!;
    private static readonly Dictionary<Node, Node?> Parents = new();
    private static readonly Dictionary<Node, List<Node>> Children = new();
    private static readonly Dictionary<CanvasItem, bool> VisibleInTree = new();
    private static readonly Dictionary<Node, string> Names = new();
    private static readonly Dictionary<Control, Control.MouseFilterEnum> MouseFilters = new();
    private static readonly Dictionary<CanvasItem, int> ZIndices = new();
    private static readonly Dictionary<Control, bool> ClipContents = new();
    private static readonly Dictionary<Control, Vector2> Scales = new();
    private static readonly Dictionary<Control, Vector2> Sizes = new();
    private static readonly ConditionalWeakTable<NodePath, string> NodePaths = new();
    private static readonly ConditionalWeakTable<StringName, string> StringNames = new();

    private static void CheckReplacedCompendiumLayout(Assembly assembly)
    {
        var entry = assembly.GetType("STS2SkinChanger.Ui.AncientCompendiumEntry", true)!;
        var overlayName = (string)AccessTools.Field(entry, "OverlayName").GetRawConstantValue()!;
        var tryAttach = AccessTools.Method(entry, "TryAttachToVisibleHost")!;
        var tryOverlay = AccessTools.Method(entry, "TryAttachToOverlay")!;
        var harmony = new Harmony("SkinChanger.Tests.OtherCompendiumLayout");
        void Patch(MethodBase target, string prefix) =>
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(OtherCompendiumUiTests), prefix));
        void Reset()
        {
            Parents.Clear(); Children.Clear(); VisibleInTree.Clear(); Names.Clear();
            MouseFilters.Clear(); ZIndices.Clear(); ClipContents.Clear(); Scales.Clear(); Sizes.Clear();
            NodePaths.Clear(); StringNames.Clear();
        }
        try
        {
            Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)])!, nameof(StubValid));
            Patch(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)])!, nameof(StubNodePath));
            Patch(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)])!, nameof(StubStringName));
            Patch(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)])!, nameof(StubGetNodeOrNull));
            Patch(typeof(Node).GetMethod(nameof(Node.GetParent), 0, Type.EmptyTypes)!, nameof(StubGetParent));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.AddChild))!, nameof(StubAddChild));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild))!, nameof(StubRemoveChild));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.MoveChild))!, nameof(StubMoveChild));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.GetIndex))!, nameof(StubGetIndex));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.GetChildCount))!, nameof(StubGetChildCount));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.GetViewport))!, nameof(StubGetViewport));
            Patch(AccessTools.Method(typeof(Node), nameof(Node.GetPath))!, nameof(StubGetPath));
            Patch(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name))!, nameof(StubSetName));
            Patch(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.IsVisibleInTree))!, nameof(StubVisible));
            Patch(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.ZIndex))!, nameof(StubSetZIndex));
            Patch(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.GetGlobalTransformWithCanvas))!, nameof(StubTransform));
            Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.MouseFilter))!, nameof(StubSetMouseFilter));
            Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.ClipContents))!, nameof(StubSetClip));
            Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.ClipContents))!, nameof(StubGetClip));
            Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.Scale))!, nameof(StubSetScale));
            Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Scale))!, nameof(StubGetScale));
            Patch(AccessTools.PropertySetter(typeof(Control), nameof(Control.Size))!, nameof(StubSetSize));
            Patch(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Size))!, nameof(StubGetSize));
            Patch(AccessTools.Method(typeof(Viewport), nameof(Viewport.GetVisibleRect))!, nameof(StubViewportRect));
            Patch(AccessTools.Method(entry, "GetVisibleArchiveRect")!, nameof(StubArchiveRect));
            foreach (var ignored in new MethodBase[]
                     {
                         AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.Show))!,
                         AccessTools.Method(typeof(Control), nameof(Control.SetAnchorsAndOffsetsPreset))!,
                         AccessTools.PropertySetter(typeof(Control), nameof(Control.Position))!,
                         AccessTools.PropertySetter(typeof(Control), nameof(Control.FocusNeighborLeft))!,
                         AccessTools.PropertySetter(typeof(Control), nameof(Control.FocusNeighborRight))!,
                         AccessTools.Method(entry, "ConfigureFocus")!
                     })
                Patch(ignored, nameof(Skip));
            harmony.Patch(tryOverlay, transpiler: new HarmonyMethod(typeof(OtherCompendiumUiTests), nameof(ReplaceControlCtor)));
            _viewport = Bare<Viewport>();

            // Scenario A: visible vanilla BottomRow attaches directly to nativeHost with no overlay.
            Reset();
            _compendium = Bare<NCompendiumSubmenu>(); VisibleInTree[_compendium] = true;
            _nativeRow = Bare<HBoxContainer>(); VisibleInTree[_nativeRow] = true;
            var vanillaAnchor = Bare<NCompendiumBottomButton>(); VisibleInTree[vanillaAnchor] = true;
            AttachChild(_nativeRow, vanillaAnchor);
            var vanillaButton = Bare<NCompendiumBottomButton>();
            Require((bool)tryAttach.Invoke(null, [_compendium, vanillaButton, vanillaAnchor, _nativeRow])!,
                "原版 BottomRow 可见时 TryAttachToVisibleHost 应成功挂载。");
            Require(ReferenceEquals(Parents.GetValueOrDefault(vanillaButton), _nativeRow) &&
                    ChildList(_nativeRow).Contains(vanillaButton) &&
                    !ChildList(_compendium).Any(c => Names.GetValueOrDefault(c) == overlayName),
                "原版布局下入口应直接挂在 BottomRow，不能额外创建覆盖层。");

            // Scenario B: hidden BottomRow + visible foreign clipped fixed-slot container routes to overlay,
            // preserves foreign ClipContents & children, and reuses the overlay on re-entry without duplication.
            Reset();
            _compendium = Bare<NCompendiumSubmenu>(); VisibleInTree[_compendium] = true;
            _nativeRow = Bare<HBoxContainer>(); VisibleInTree[_nativeRow] = false;
            var foreignHost = Bare<GridContainer>(); VisibleInTree[foreignHost] = true; ClipContents[foreignHost] = true;
            var foreignChild = Bare<Control>(); VisibleInTree[foreignChild] = true;
            var foreignAnchor = Bare<NCompendiumBottomButton>(); VisibleInTree[foreignAnchor] = true; Sizes[foreignAnchor] = new(260f, 110f);
            AttachChild(_compendium, foreignHost);
            AttachChild(foreignHost, foreignChild);
            AttachChild(foreignHost, foreignAnchor);
            var foreignButton = Bare<NCompendiumBottomButton>();
            AttachChild(_nativeRow, foreignButton);
            Require((bool)tryAttach.Invoke(null, [_compendium, foreignButton, foreignAnchor, foreignHost])!,
                "原版 BottomRow 隐藏且外部容器可见时，应经覆盖层完成挂载。");
            var overlays = ChildList(_compendium).Where(c => Names.GetValueOrDefault(c) == overlayName).ToArray();
            if (overlays.Length != 1 || overlays[0] is not Control overlay)
                throw new InvalidOperationException("替换布局下应在 compendium 下创建唯一覆盖层节点。");
            Require(ZIndices.TryGetValue(overlay, out var zIndex) && zIndex == 20 &&
                    MouseFilters.TryGetValue(overlay, out var filter) && filter == Control.MouseFilterEnum.Ignore &&
                    ReferenceEquals(Parents.GetValueOrDefault(foreignButton), overlay) &&
                    ChildList(overlay).SequenceEqual(new Node[] { foreignButton }) &&
                    !ChildList(_nativeRow).Contains(foreignButton),
                "替换布局下应挂到 compendium 下的 OverlayName（ZIndex=20, MouseFilter=Ignore），不能塞进外部容器。");
            Require(ClipContents.GetValueOrDefault(foreignHost) &&
                    ChildList(foreignHost).SequenceEqual(new Node[] { foreignChild, foreignAnchor }),
                "外部固定槽位容器的 ClipContents 与既有子项必须保持原封不动。");

            Require((bool)tryAttach.Invoke(null, [_compendium, foreignButton, foreignAnchor, foreignHost])!,
                "重进百科再次挂载应成功复用覆盖层。");
            var overlaysAfter = ChildList(_compendium).Where(c => Names.GetValueOrDefault(c) == overlayName).ToArray();
            Require(overlaysAfter.Length == 1 && ReferenceEquals(overlaysAfter[0], overlay) &&
                    ReferenceEquals(Parents.GetValueOrDefault(foreignButton), overlay) &&
                    ChildList(overlay).SequenceEqual(new Node[] { foreignButton }) &&
                    ClipContents.GetValueOrDefault(foreignHost) &&
                    ChildList(foreignHost).SequenceEqual(new Node[] { foreignChild, foreignAnchor }),
                "重进不得重复创建覆盖层或重复挂接入口按钮，也不得改动外部容器。");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
            _compendium = null!; _nativeRow = null!; _viewport = null!;
        }
    }

    private static T Bare<T>() where T : class { var v = (T)RuntimeHelpers.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(v); return v; }
    private static Control NewStubControl() => Bare<Control>();
    private static List<Node> ChildList(Node parent) => Children.TryGetValue(parent, out var list) ? list : Children[parent] = [];
    private static void AttachChild(Node parent, Node child) { ChildList(parent).Add(child); Parents[child] = parent; }
    private static bool Skip() => false;
    private static bool StubValid(GodotObject? instance, ref bool __result) { __result = instance != null; return false; }
    private static bool StubNodePath(string from, ref NodePath __result) { var p = Bare<NodePath>(); NodePaths.AddOrUpdate(p, from ?? ""); __result = p; return false; }
    private static bool StubStringName(string from, ref StringName __result) { var s = Bare<StringName>(); StringNames.AddOrUpdate(s, from ?? ""); __result = s; return false; }
    private static bool StubGetNodeOrNull(Node __instance, NodePath? path, ref Node? __result)
    {
        var key = path != null && NodePaths.TryGetValue(path, out var text) ? text : null;
        __result = ReferenceEquals(__instance, _compendium) && key == "MarginContainer/VBoxContainer/BottomRow"
            ? _nativeRow
            : key != null && Children.TryGetValue(__instance, out var list)
                ? list.FirstOrDefault(c => Names.GetValueOrDefault(c) == key)
                : null;
        return false;
    }
    private static bool StubGetParent(Node __instance, ref Node? __result) { __result = Parents.GetValueOrDefault(__instance); return false; }
    private static bool StubAddChild(Node __instance, Node node) { AttachChild(__instance, node); return false; }
    private static bool StubRemoveChild(Node __instance, Node node)
    {
        if (Children.TryGetValue(__instance, out var list)) list.Remove(node);
        if (Parents.TryGetValue(node, out var p) && ReferenceEquals(p, __instance)) Parents.Remove(node);
        return false;
    }
    private static bool StubMoveChild(Node __instance, Node childNode, int toIndex)
    {
        var list = ChildList(__instance);
        if (list.Remove(childNode)) list.Insert(Math.Clamp(toIndex, 0, list.Count), childNode);
        return false;
    }
    private static bool StubGetIndex(Node __instance, ref int __result)
    {
        __result = Parents.TryGetValue(__instance, out var p) && p != null && Children.TryGetValue(p, out var list) ? list.IndexOf(__instance) : -1;
        return false;
    }
    private static bool StubGetChildCount(Node __instance, ref int __result) { __result = Children.TryGetValue(__instance, out var list) ? list.Count : 0; return false; }
    private static bool StubGetViewport(ref Viewport __result) { __result = _viewport; return false; }
    private static bool StubGetPath(ref NodePath __result) { __result = null!; return false; }
    private static bool StubSetName(Node __instance, StringName? value) { Names[__instance] = value != null && StringNames.TryGetValue(value, out var t) ? t : ""; return false; }
    private static bool StubVisible(CanvasItem __instance, ref bool __result) { __result = VisibleInTree.GetValueOrDefault(__instance); return false; }
    private static bool StubSetZIndex(CanvasItem __instance, int value) { ZIndices[__instance] = value; return false; }
    private static bool StubTransform(ref Transform2D __result) { __result = Transform2D.Identity; return false; }
    private static bool StubSetMouseFilter(Control __instance, Control.MouseFilterEnum value) { MouseFilters[__instance] = value; return false; }
    private static bool StubSetClip(Control __instance, bool value) { ClipContents[__instance] = value; return false; }
    private static bool StubGetClip(Control __instance, ref bool __result) { __result = ClipContents.GetValueOrDefault(__instance); return false; }
    private static bool StubSetScale(Control __instance, Vector2 value) { Scales[__instance] = value; return false; }
    private static bool StubGetScale(Control __instance, ref Vector2 __result) { __result = Scales.TryGetValue(__instance, out var s) ? s : Vector2.One; return false; }
    private static bool StubSetSize(Control __instance, Vector2 value) { Sizes[__instance] = value; return false; }
    private static bool StubGetSize(Control __instance, ref Vector2 __result) { __result = Sizes.GetValueOrDefault(__instance); return false; }
    private static bool StubViewportRect(ref Rect2 __result) { __result = new(0f, 0f, 1920f, 1080f); return false; }
    private static bool StubArchiveRect(ref Rect2? __result) { __result = null; return false; }
    private static IEnumerable<CodeInstruction> ReplaceControlCtor(IEnumerable<CodeInstruction> instructions)
    {
        var replaced = false;
        foreach (var op in instructions)
        {
            if (op.opcode == OpCodes.Newobj && op.operand is ConstructorInfo ctor && ctor.DeclaringType == typeof(Control))
            {
                op.opcode = OpCodes.Call;
                op.operand = AccessTools.Method(typeof(OtherCompendiumUiTests), nameof(NewStubControl))!;
                replaced = true;
            }
            yield return op;
        }
        Require(replaced, "TryAttachToOverlay 应创建原生 Control 覆盖层。");
    }

    private static bool Calls(MethodBase method, Type type, string name) => PatchProcessor.GetOriginalInstructions(method)
        .Any(i => i.operand is MethodInfo m && m.DeclaringType == type && m.Name == name);
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
