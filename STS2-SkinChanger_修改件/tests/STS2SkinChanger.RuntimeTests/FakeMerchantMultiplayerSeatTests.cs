using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

public static class FakeMerchantMultiplayerSeatTests
{
    private const string DirectNoPckId = "FmSynthDualNoPck";
    private const string FullVariantId = "FmSynthFullVariant";
    private const string TomProviderId = "Hcxmmx_TomAndJerry_Skin";
    private const string BlueWitchProviderId = "BlueWitchNecrobinder";
    private const string RedHoodProviderId = "RedHoodIronclad";
    private const string SoloveyProviderId = "SoloveyIroncladSkin";

    private sealed class Harness : IDisposable
    {
        private readonly Harmony _harmony = new("sc.tests.fake-merchant-seats." + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<Node, List<Node>> _children = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Node?> _parents = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, string> _names = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel)> _canvas = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Control> _bounds = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Control, Vector2> _controlSizes = new(ReferenceEqualityComparer.Instance);
        private readonly ConditionalWeakTable<StringName, string> _stringNames = new();
        private readonly ConditionalWeakTable<NodePath, string> _nodePaths = new();
        private readonly ConditionalWeakTable<Godot.Collections.Array<Node>, List<Node>> _childArrays = new();

        public readonly List<string> LoggedMessages = [];
        public readonly List<(string DisplayedSelection, string? RuntimeProvider, object Model, string? ControlledReplayProvider, int Depth)> VisualPostfixCalls = [];
        public readonly List<(NCreatureVisuals Visual, string ScenePath)> RedHoodDecorates = [];
        public readonly List<(NCreatureVisuals Visual, string?[] CharIds)> TomAndJerryCalls = [];
        public readonly List<NCreatureVisuals> BlueWitchCalls = [];
        public bool FailNextCreateVisuals;
        public bool FailNextVisualPostfix;

        public readonly Dictionary<CharacterModel, NCreatureVisuals?> NextCreatedVisuals = new(ReferenceEqualityComparer.Instance);
        public NEventRoom? ActiveEventRoom;
        public NFakeMerchant? ActiveCustomEventRoom;
        public NRun? ActiveRun;
        public ulong LocalNetId = 1001UL;

        private static Harness? _current;

        public Harness()
        {
            _current = this;
            PatchAll();
        }

        public static T Bare<T>() where T : class
        {
            var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(obj);
            return obj;
        }

        public NCreatureVisuals NewVisual(string label = "Visual")
        {
            var v = Bare<NCreatureVisuals>();
            _names[v] = label;
            _canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            var bounds = Bare<Control>();
            _bounds[v] = bounds;
            _controlSizes[bounds] = new Vector2(100f, 180f);
            return v;
        }

        public T NewNode2D<T>(string name) where T : Node2D
        {
            var n = Bare<T>();
            _names[n] = name;
            _canvas[n] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            return n;
        }

        public void SetTransform(Node2D node, Vector2 pos, Vector2 scale, bool visible, Color mod, Color selfMod, int zIndex, bool zRel) =>
            _canvas[node] = (pos, scale, visible, mod, selfMod, zIndex, zRel);

        public (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel) GetTransform(Node2D node) =>
            _canvas.GetValueOrDefault(node, (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true));

        public IReadOnlyList<Node> GetChildrenList(Node parent) =>
            _children.TryGetValue(parent, out var list) ? list : [];

        public void AddChildDirect(Node parent, Node child) => MockAddChild(parent, child);

        public void MoveChildDirect(Node parent, Node child, int idx) => MockMoveChild(parent, child, idx);

        public string GetNodeName(Node n) => _names.GetValueOrDefault(n, string.Empty);

        public void Dispose()
        {
            _harmony.UnpatchAll(_harmony.Id);
            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }
        }

        private void PatchAll()
        {
            void Prefix(MethodBase? m, string name)
            {
                if (m != null) _harmony.Patch(m, prefix: new HarmonyMethod(typeof(Harness), name));
            }

            foreach (var name in new[] { "Info", "Warn", "Error" })
            {
                var logMethod = typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.ModLog", true)!
                    .GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (logMethod != null)
                {
                    _harmony.Patch(
                        logMethod,
                        prefix: new HarmonyMethod(typeof(Harness), nameof(MockModLog)) { priority = Priority.First });
                }
            }

            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]), nameof(MockIsInstanceValidTrue));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Free)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)), nameof(MockVoid));
            Prefix(typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetParent) && !m.IsGenericMethod && m.GetParameters().Length == 0), nameof(MockGetParent));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.AddChild)), nameof(MockAddChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.RemoveChild)), nameof(MockRemoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.MoveChild)), nameof(MockMoveChild));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.GetIndex)), nameof(MockGetIndex));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.GetChildren)), nameof(MockGetChildren));
            Prefix(AccessTools.Method(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.GetEnumerator)), nameof(MockArrayGetEnumerator));
            Prefix(AccessTools.PropertyGetter(typeof(Godot.Collections.Array<Node>), nameof(Godot.Collections.Array<Node>.Count)), nameof(MockArrayGetCount));
            var nonGenericGetEnum = typeof(Godot.Collections.Array<Node>)
                .GetInterfaceMap(typeof(IEnumerable))
                .TargetMethods
                .Single(m => m.Name.EndsWith("GetEnumerator", StringComparison.Ordinal));
            Prefix(nonGenericGetEnum, nameof(MockArrayGetEnumeratorNonGeneric));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.HasNode)), nameof(MockHasNode));
            Prefix(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)), nameof(MockGetName));
            Prefix(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name)), nameof(MockSetName));
            Prefix(typeof(Node).GetMethod(nameof(Node.GetNodeOrNull), 0, [typeof(NodePath)]), nameof(MockGetNodeOrNull));
            var genericGetNode = typeof(Node).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(m => m.Name == nameof(Node.GetNodeOrNull) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            Prefix(genericGetNode.MakeGenericMethod(typeof(Control)), nameof(MockGetNodeOrNull));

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

            Prefix(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.SpineBody)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.Bounds)), nameof(MockGetBounds));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Size)), nameof(MockGetControlSize));
            Prefix(AccessTools.Constructor(typeof(StringName), [typeof(string)]), nameof(MockStringNameCtor));
            Prefix(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]), nameof(MockStringNameImplicit));
            Prefix(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)), nameof(MockStringNameToString));
            Prefix(AccessTools.Constructor(typeof(NodePath), [typeof(string)]), nameof(MockNodePathCtor));
            Prefix(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]), nameof(MockNodePathImplicit));

            Prefix(AccessTools.PropertyGetter(typeof(NEventRoom), nameof(NEventRoom.Instance)), nameof(MockEventRoomInstance));
            Prefix(AccessTools.PropertyGetter(typeof(NEventRoom), nameof(NEventRoom.CustomEventNode)), nameof(MockCustomEventNode));
            Prefix(AccessTools.PropertyGetter(typeof(NRestSiteRoom), nameof(NRestSiteRoom.Instance)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NMerchantRoom), nameof(NMerchantRoom.Instance)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NRun), nameof(NRun.Instance)), nameof(MockRunInstance));
            Prefix(AccessTools.Method(typeof(LocalContext), nameof(LocalContext.GetMe), [typeof(IRunState)]), nameof(MockLocalGetMeRunState));
            Prefix(AccessTools.Method(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals)), nameof(MockCreateVisuals));

            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.Begin)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginRuntimeResourceScope)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginCharacterRuntimeResourceScope)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), "BeginRuntimeResourceScopeCore"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BindModCharacterSkins)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ResolveVariantCombatPath"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), "TryApplyModCharacterVisualPostfix"), nameof(MockFalse));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "HasCustomVisualsPath"), nameof(MockFalse));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ReplaceCreatedVisuals"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ApplySelectedProviderVisualPostfix"), nameof(MockApplySelectedProviderVisualPostfix));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.RestoreUnselectedNodeReadyBehaviors)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviors)), nameof(MockVoid));

            // Rebuild wrappers for methods that may have been JIT-inlined during earlier tests in a full suite run
            // before this harness installed detours on NEventRoom/NRestSiteRoom/NMerchantRoom getters.
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus)), nameof(MockTrue));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.GetLocalPlayer)), nameof(MockTrue));
            Prefix(AccessTools.Method(typeof(RoomPlayerAppearance), "FindFakeMerchantRoomForNode"), nameof(MockTrue));
            Prefix(AccessTools.Method(typeof(LjhcxSkinCompat), "FindFakeMerchantRoom"), nameof(MockTrue));
        }

        private static bool MockModLog(string __0) { _current?.LoggedMessages.Add(__0); return false; }
        private static bool MockIsInstanceValidTrue(GodotObject __0, ref bool __result) { __result = __0 != null; return false; }
        private static bool MockVoid() => false;
        private static bool MockTrue() => true;
        private static bool MockFalse(ref bool __result) { __result = false; return false; }
        private static bool MockGetParent(Node __instance, ref Node? __result) { __result = _current?._parents.GetValueOrDefault(__instance); return false; }
        private static bool MockAddChild(Node __instance, Node __0)
        {
            var h = _current!;
            if (!h._children.TryGetValue(__instance, out var list)) { list = []; h._children[__instance] = list; }
            if (!list.Contains(__0)) list.Add(__0);
            h._parents[__0] = __instance;
            return false;
        }
        private static bool MockRemoveChild(Node __instance, Node __0)
        {
            var h = _current!;
            if (h._children.TryGetValue(__instance, out var list)) list.Remove(__0);
            h._parents[__0] = null;
            return false;
        }
        private static bool MockMoveChild(Node __instance, Node __0, int __1)
        {
            var h = _current!;
            if (h._children.TryGetValue(__instance, out var list) && list.Remove(__0))
            {
                list.Insert(Math.Clamp(__1, 0, list.Count), __0);
            }
            return false;
        }
        private static bool MockGetIndex(Node __instance, ref int __result)
        {
            var h = _current!;
            __result = h._parents.TryGetValue(__instance, out var p) && p != null && h._children.TryGetValue(p, out var list)
                ? list.IndexOf(__instance)
                : -1;
            return false;
        }
        private static bool MockGetChildren(Node __instance, ref Godot.Collections.Array<Node> __result)
        {
            var arr = (Godot.Collections.Array<Node>)RuntimeHelpers.GetUninitializedObject(typeof(Godot.Collections.Array<Node>));
            GC.SuppressFinalize(arr);
            var list = _current!._children.TryGetValue(__instance, out var existing)
                ? existing.ToList()
                : [];
            _current._childArrays.AddOrUpdate(arr, list);
            __result = arr;
            return false;
        }
        private static bool MockArrayGetEnumerator(Godot.Collections.Array<Node> __instance, ref IEnumerator<Node> __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.GetEnumerator();
                return false;
            }
            return true;
        }
        private static bool MockArrayGetEnumeratorNonGeneric(Godot.Collections.Array<Node> __instance, ref IEnumerator __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.GetEnumerator();
                return false;
            }
            return true;
        }
        private static bool MockArrayGetCount(Godot.Collections.Array<Node> __instance, ref int __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list))
            {
                __result = list.Count;
                return false;
            }
            return true;
        }
        private static bool MockHasNode(Node __instance, NodePath __0, ref bool __result)
        {
            var h = _current!;
            var name = h._nodePaths.TryGetValue(__0, out var s) ? s : string.Empty;
            __result = h._children.TryGetValue(__instance, out var list) &&
                       list.Any(c => string.Equals(h._names.GetValueOrDefault(c, string.Empty), name, StringComparison.Ordinal));
            return false;
        }
        private static bool MockGetName(Node __instance, ref StringName __result)
        {
            var h = _current!;
            var sn = Bare<StringName>();
            h._stringNames.AddOrUpdate(sn, h._names.GetValueOrDefault(__instance, string.Empty));
            __result = sn;
            return false;
        }
        private static bool MockSetName(Node __instance, StringName __0)
        {
            var h = _current!;
            h._names[__instance] = h._stringNames.TryGetValue(__0, out var s) ? s : string.Empty;
            return false;
        }
        private static bool MockGetNodeOrNull(Node __instance, NodePath __0, ref Node? __result)
        {
            var h = _current!;
            var target = h._nodePaths.TryGetValue(__0, out var p) ? p : string.Empty;
            if (target.StartsWith('%') && target.Length > 1) target = target[1..];
            __result = h._children.TryGetValue(__instance, out var list)
                ? list.FirstOrDefault(c => string.Equals(h._names.GetValueOrDefault(c, string.Empty), target, StringComparison.Ordinal))
                : null;
            return false;
        }
        private static bool MockGetPosition(Node2D __instance, ref Vector2 __result) { __result = _current!.GetTransform(__instance).Pos; return false; }
        private static bool MockSetPosition(Node2D __instance, Vector2 __0) { var t = _current!.GetTransform(__instance); t.Pos = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetScale(Node2D __instance, ref Vector2 __result) { __result = _current!.GetTransform(__instance).Scale; return false; }
        private static bool MockSetScale(Node2D __instance, Vector2 __0) { var t = _current!.GetTransform(__instance); t.Scale = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetVisible(CanvasItem __instance, ref bool __result) { __result = _current!.GetTransform((Node2D)__instance).Visible; return false; }
        private static bool MockSetVisible(CanvasItem __instance, bool __0) { var t = _current!.GetTransform((Node2D)__instance); t.Visible = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetModulate(CanvasItem __instance, ref Color __result) { __result = _current!.GetTransform((Node2D)__instance).Modulate; return false; }
        private static bool MockSetModulate(CanvasItem __instance, Color __0) { var t = _current!.GetTransform((Node2D)__instance); t.Modulate = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetSelfModulate(CanvasItem __instance, ref Color __result) { __result = _current!.GetTransform((Node2D)__instance).SelfModulate; return false; }
        private static bool MockSetSelfModulate(CanvasItem __instance, Color __0) { var t = _current!.GetTransform((Node2D)__instance); t.SelfModulate = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetZIndex(CanvasItem __instance, ref int __result) { __result = _current!.GetTransform((Node2D)__instance).ZIndex; return false; }
        private static bool MockSetZIndex(CanvasItem __instance, int __0) { var t = _current!.GetTransform((Node2D)__instance); t.ZIndex = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetZAsRelative(CanvasItem __instance, ref bool __result) { __result = _current!.GetTransform((Node2D)__instance).ZRel; return false; }
        private static bool MockSetZAsRelative(CanvasItem __instance, bool __0) { var t = _current!.GetTransform((Node2D)__instance); t.ZRel = __0; _current._canvas[__instance] = t; return false; }
        private static bool MockGetBounds(NCreatureVisuals __instance, ref Control __result) { __result = _current!._bounds[__instance]; return false; }
        private static bool MockGetControlSize(Control __instance, ref Vector2 __result) { __result = _current!._controlSizes.GetValueOrDefault(__instance, new Vector2(100f, 180f)); return false; }
        private static bool MockStringNameCtor(StringName __instance, string __0) { _current!._stringNames.AddOrUpdate(__instance, __0); return false; }
        private static bool MockStringNameImplicit(string __0, ref StringName __result) { var sn = Bare<StringName>(); _current!._stringNames.AddOrUpdate(sn, __0); __result = sn; return false; }
        private static bool MockStringNameToString(StringName __instance, ref string __result) { __result = _current!._stringNames.TryGetValue(__instance, out var s) ? s : string.Empty; return false; }
        private static bool MockNodePathCtor(NodePath __instance, string __0) { _current!._nodePaths.AddOrUpdate(__instance, __0); return false; }
        private static bool MockNodePathImplicit(string __0, ref NodePath __result) { var np = Bare<NodePath>(); _current!._nodePaths.AddOrUpdate(np, __0); __result = np; return false; }
        private static bool MockEventRoomInstance(ref NEventRoom? __result) { __result = _current?.ActiveEventRoom; return false; }
        private static bool MockCustomEventNode(ref ICustomEventNode? __result) { __result = _current?.ActiveCustomEventRoom; return false; }
        private static bool MockRunInstance(ref NRun? __result) { __result = _current?.ActiveRun; return false; }
        private static bool MockLocalGetMeRunState(IRunState? __0, ref Player? __result)
        {
            var localId = _current?.LocalNetId ?? 1001UL;
            __result = __0?.Players.FirstOrDefault(p => p != null && p.NetId == localId) ?? __0?.Players.FirstOrDefault();
            return false;
        }

        private static bool MockCreateVisuals(CharacterModel __instance, ref NCreatureVisuals __result)
        {
            var h = _current!;
            if (h.FailNextCreateVisuals)
            {
                h.FailNextCreateVisuals = false;
                throw new InvalidOperationException("synthetic create failure");
            }

            if (h.NextCreatedVisuals.TryGetValue(__instance, out var preset) && preset != null)
            {
                h.NextCreatedVisuals[__instance] = null;
                __result = preset;
            }
            else
            {
                __result = h.NewVisual($"Created_{__instance.Id.Entry}");
            }

            // Simulate Harmony's real postfix chain on CharacterModel.CreateVisuals.
            var charVisualPatch = AccessTools.Method(
                typeof(SkinService).Assembly.GetType("STS2SkinChanger.Ui.CharacterVisualResultPatch", true)!,
                "Postfix")!;
            object?[] args = [__instance, __result];
            charVisualPatch.Invoke(null, args);
            __result = (NCreatureVisuals)args[1]!;
            return false;
        }

        private static bool MockApplySelectedProviderVisualPostfix(string __0, string? __1, object __2, ref NCreatureVisuals __3)
        {
            var h = _current!;
            if (h.FailNextVisualPostfix)
            {
                h.FailNextVisualPostfix = false;
                throw new InvalidOperationException("synthetic visual postfix failure");
            }

            var groupId = __0.ToLowerInvariant();
            var displayed = SkinService.GetDisplayedSelection(groupId);
            var runtimeProvider = SkinService.GetSelectedRuntimeProvider(groupId);
            var replayOk = SkinService.TryGetControlledReplayRuntimeProvider(groupId, out var replayPid);
            h.VisualPostfixCalls.Add((displayed, runtimeProvider, __2, replayOk ? replayPid : null, MultiplayerSkinSync.GetScopedSelections() == null ? 0 : 1));
            return false;
        }
    }

    public class StubHostNetService : DispatchProxy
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

    private static Player MakeCustomThirdPartyPlayer(ulong netId, string entry)
    {
        var customType = typeof(AnimatorPatchDiscoveryTests).GetNestedType("AnimatorFixtureCharacter", BindingFlags.NonPublic)!;
        var ch = (CharacterModel)RuntimeHelpers.GetUninitializedObject(customType);
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(ch, new ModelId("CHARACTER", entry));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, ch);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        return player;
    }

    private static IReadOnlyList<(ulong PlayerId, CharacterModel Character)> ToRosterTuples(params Player[] players) =>
        players.Select(p => (p.NetId, p.Character)).ToArray();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Player MakePlayer<TChar>(ulong netId, string entry) where TChar : CharacterModel
    {
        var ch = (CharacterModel)RuntimeHelpers.GetUninitializedObject(typeof(TChar));
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(ch, new ModelId("CHARACTER", entry));
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, ch);
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        return player;
    }

    private static (NFakeMerchant Room, Control Container) SetupFakeMerchantRoom(Harness h, IEnumerable<Player> playersInRoomOrder)
    {
        var room = Harness.Bare<NFakeMerchant>();
        var container = Harness.Bare<Control>();
        h.AddChildDirect(room, container);
        AccessTools.Field(typeof(NFakeMerchant), "_players")!.SetValue(room, playersInRoomOrder.ToList());
        AccessTools.Field(typeof(NFakeMerchant), "_characterContainer")!.SetValue(room, container);

        var evRoom = Harness.Bare<NEventRoom>();
        AccessTools.PropertySetter(typeof(NEventRoom), nameof(NEventRoom.CustomEventNode))?.Invoke(evRoom, [room]);
        AccessTools.Field(typeof(NEventRoom), "<CustomEventNode>k__BackingField")?.SetValue(evRoom, room);
        h.ActiveEventRoom = evRoom;
        h.ActiveCustomEventRoom = room;
        return (room, container);
    }

    private static NRun SetupRun(Harness h, IReadOnlyList<Player> runOrderPlayers)
    {
        var run = Harness.Bare<NRun>();
        var runState = (RunState)RuntimeHelpers.GetUninitializedObject(typeof(RunState));
        AccessTools.Field(typeof(RunState), "_players")!.SetValue(runState, runOrderPlayers.ToList());
        AccessTools.Field(typeof(NRun), "_state")?.SetValue(run, runState);
        foreach (var p in runOrderPlayers)
        {
            AccessTools.Field(typeof(Player), "<RunState>k__BackingField")?.SetValue(p, runState);
        }
        h.ActiveRun = run;
        return run;
    }

    private static void SimulateNativeLoopForPlayers(Harness h, NFakeMerchant room, Control container)
    {
        var players = RoomPlayerAppearance.GetFakeMerchantPlayers(room)!;
        for (var i = 0; i < players.Count; i++)
        {
            var visual = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(players[i], room);
            h.AddChildDirect(container, visual);
            h.MoveChildDirect(container, visual, 0);
            h.SetTransform((Node2D)visual, new Vector2(-100f * i, -50f * (i / 2)), new Vector2(1.1f + 0.1f * i, 1.1f), true,
                i >= 2 ? new Color(0.5f, 0.5f, 0.5f, 1f) : Colors.White, new Color(0.9f, 0.9f, 1f, 1f), i + 2, false);
        }
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("sc-fm-seats-");
        var previousCatalog = SkinService.Catalog;
        var previousConfig = SkinService.Config;
        var configLoadedField = AccessTools.Field(typeof(SkinService), "_configLoaded")!;
        var previousConfigLoaded = configLoadedField.GetValue(null);
        var syncType = typeof(MultiplayerSkinSync);
        var loaderType = typeof(ManagedSkinModLoader);
        var previousSyncFields = new[] { "_netService", "_inRun", "_hasActiveRunAppearanceState", "_activeRunIdentity" }
            .ToDictionary(n => n, n => AccessTools.Field(syncType, n)!.GetValue(null));
        var previousRosterResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;
        var manual = (IDictionary)AccessTools.Field(syncType, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(syncType, "TeammateBodySnapshots")!.GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var baseline = (IDictionary)AccessTools.Field(syncType, "BaselineSelections")!.GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var sessionChars = (IDictionary)AccessTools.Field(syncType, "SessionPlayerCharacters")!.GetValue(null)!;
        var oldSessionChars = sessionChars.Cast<DictionaryEntry>().ToArray();
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes")!.GetValue(null)!;
        var oldActiveRuntimes = activeRuntimes.Cast<DictionaryEntry>().ToArray();

        try
        {
            VerifyTranspilerCallSiteMatching();
            VerifyColdEntryHotRefreshIsolationAndFallbacks(root.FullName);
            VerifySinglePlayerAndMixedLocalControlledReplay(root.FullName);
            VerifySoloveyNonHostDualIroncladHotSwitch(root.FullName);
            Console.WriteLine("Fake merchant per-seat multiplayer tests passed.");
        }
        finally
        {
            LjhcxSkinCompat.ResetForTesting();
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = previousRosterResolver;
            void RestoreDict(IDictionary d, DictionaryEntry[] entries)
            {
                d.Clear();
                foreach (var e in entries) d[e.Key] = e.Value;
            }
            RestoreDict(manual, oldManual);
            RestoreDict(snapshots, oldSnapshots);
            RestoreDict(baseline, oldBaseline);
            RestoreDict(sessionChars, oldSessionChars);
            RestoreDict(activeRuntimes, oldActiveRuntimes);
            foreach (var (k, v) in previousSyncFields) AccessTools.Field(syncType, k)!.SetValue(null, v);
            AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Catalog))!.Invoke(null, [previousCatalog]);
            AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Config))!.Invoke(null, [previousConfig]);
            configLoadedField.SetValue(null, previousConfigLoaded);
            try { root.Delete(recursive: true); } catch { }
        }
    }

    private static void VerifyTranspilerCallSiteMatching()
    {
        using var h = new Harness();
        var target = AccessTools.Method(typeof(NFakeMerchant), "AfterRoomIsLoaded")!;
        var original = PatchProcessor.GetOriginalInstructions(target).ToList();
        var transpiled = MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(original, out var matchCount);
        Require(matchCount == 1, $"NFakeMerchant.AfterRoomIsLoaded 必须精确匹配 1 处逐玩家 CreateVisuals 调用点，实际={matchCount}。");
        var helper = AccessTools.Method(typeof(RoomPlayerAppearance), nameof(RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom))!;
        Require(transpiled.Count(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, helper)) == 1,
            "转译后指令必须恰好插入 1 次 CreateFakeMerchantPlayerVisualForRoom 调用。");

        // 0-match failure: return original instructions unchanged and emit diagnostic log.
        h.LoggedMessages.Clear();
        var zeroMatchInput = new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ret)
        };
        var zeroOut = MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(zeroMatchInput, out var zeroCount);
        Require(zeroCount == 0 && zeroOut.SequenceEqual(zeroMatchInput) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 调用点不匹配", StringComparison.Ordinal)),
            "0 命中时必须退回原指令且记 [假商人席位] 调用点不匹配。");

        // 2-match failure: return original instructions unchanged and emit diagnostic log.
        h.LoggedMessages.Clear();
        var getChar = AccessTools.PropertyGetter(typeof(Player), nameof(Player.Character))!;
        var createVis = AccessTools.Method(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals), Type.EmptyTypes)!;
        var dupInput = new[]
        {
            new CodeInstruction(OpCodes.Ldloc_0),
            new CodeInstruction(OpCodes.Callvirt, getChar),
            new CodeInstruction(OpCodes.Callvirt, createVis),
            new CodeInstruction(OpCodes.Ldloc_1),
            new CodeInstruction(OpCodes.Callvirt, getChar),
            new CodeInstruction(OpCodes.Callvirt, createVis),
            new CodeInstruction(OpCodes.Ret)
        };
        var dupOut = MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(dupInput, out var dupCount);
        Require(dupCount == 2 && dupOut.SequenceEqual(dupInput) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 调用点不匹配", StringComparison.Ordinal)),
            "多于 1 处命中时必须退回原指令且记 [假商人席位] 调用点不匹配。");

        // Boundary hardening: single match with exception block on first instruction must fail closed.
        h.LoggedMessages.Clear();
        var blockedFirst = new CodeInstruction(OpCodes.Callvirt, getChar);
        blockedFirst.blocks.Add(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock));
        var blockedInput = new[]
        {
            new CodeInstruction(OpCodes.Ldloc_0),
            blockedFirst,
            new CodeInstruction(OpCodes.Callvirt, createVis),
            new CodeInstruction(OpCodes.Ret)
        };
        var blockedOut = MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(blockedInput, out var blockedCount);
        Require(blockedCount == 1 && blockedOut.SequenceEqual(blockedInput) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 调用点不匹配", StringComparison.Ordinal)),
            "唯一候选首条指令带异常块时必须退回原指令并记退让日志。");

        // Boundary hardening: 2 raw candidates where one second instruction carries a Label still counts as 2 matches and backs off.
        h.LoggedMessages.Clear();
        var labeledSecond = new CodeInstruction(OpCodes.Callvirt, createVis);
        labeledSecond.labels.Add(new System.Reflection.Emit.Label());
        var mixedDupInput = new[]
        {
            new CodeInstruction(OpCodes.Ldloc_0),
            new CodeInstruction(OpCodes.Callvirt, getChar),
            labeledSecond,
            new CodeInstruction(OpCodes.Ldloc_1),
            new CodeInstruction(OpCodes.Callvirt, getChar),
            new CodeInstruction(OpCodes.Callvirt, createVis),
            new CodeInstruction(OpCodes.Ret)
        };
        var mixedDupOut = MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(mixedDupInput, out var mixedDupCount);
        Require(mixedDupCount == 2 && mixedDupOut.SequenceEqual(mixedDupInput) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 调用点不匹配", StringComparison.Ordinal)),
            "含带标签候选在内的多候选必须计为 2 处并整体退回原指令。");

        VerifyRealTranspilerExecutionChain(h);
    }

    private static bool _chainPrefixRan;
    private static bool _chainPostfixRan;
    private static bool _chainWelcomeRan;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SyntheticAfterRoomIsLoaded(NFakeMerchant room, List<Player> players, Control container)
    {
        for (var i = 0; i < players.Count; i++)
        {
            var visual = players[i].Character.CreateVisuals();
            container.AddChild(visual);
            container.MoveChild(visual, 0);
        }
        _chainWelcomeRan = true;
    }

    private static IEnumerable<CodeInstruction> SyntheticChainTranspiler(IEnumerable<CodeInstruction> instructions) =>
        MultiplayerFakeMerchantPlayerVisualIsolationPatch.TranspileAfterRoomIsLoaded(instructions, out _);

    private static void SyntheticChainPrefix() => _chainPrefixRan = true;
    private static void SyntheticChainPostfix() => _chainPostfixRan = true;

    private static void VerifyRealTranspilerExecutionChain(Harness h)
    {
        var p1 = MakePlayer<Ironclad>(5001UL, "IRONCLAD");
        var p2 = MakePlayer<Silent>(5002UL, "SILENT");
        var (room, container) = SetupFakeMerchantRoom(h, [p1, p2]);
        var target = typeof(FakeMerchantMultiplayerSeatTests).GetMethod(
            nameof(SyntheticAfterRoomIsLoaded),
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var chainHarmony = new Harmony("sc.tests.fm.real-transpiler." + Guid.NewGuid().ToString("N"));
        _chainPrefixRan = false;
        _chainPostfixRan = false;
        _chainWelcomeRan = false;
        try
        {
            chainHarmony.Patch(
                target,
                prefix: new HarmonyMethod(typeof(FakeMerchantMultiplayerSeatTests), nameof(SyntheticChainPrefix)),
                postfix: new HarmonyMethod(typeof(FakeMerchantMultiplayerSeatTests), nameof(SyntheticChainPostfix)),
                transpiler: new HarmonyMethod(typeof(FakeMerchantMultiplayerSeatTests), nameof(SyntheticChainTranspiler)));

            target.Invoke(null, [room, RoomPlayerAppearance.GetFakeMerchantPlayers(room)!, container]);

            Require(_chainPrefixRan && _chainWelcomeRan && _chainPostfixRan,
                "真实安装窄转译器后，前后缀与原有后续对白/建树逻辑必须照常顺序执行。");
            var children = h.GetChildrenList(container);
            Require(children.Count == 2 &&
                    RoomPlayerAppearance.TryResolveTrustedFakeMerchantSlot(room, p1, out var v1, out _, out _, out _, out _) &&
                    RoomPlayerAppearance.TryResolveTrustedFakeMerchantSlot(room, p2, out var v2, out _, out _, out _, out _) &&
                    ReferenceEquals(children[1], v1) &&
                    ReferenceEquals(children[0], v2),
                "真实安装转译器后，逐席建立视觉并按倒序入树且完成溯源账本登记。");
        }
        finally
        {
            chainHarmony.UnpatchAll(chainHarmony.Id);
        }
    }

    private static SkinCatalog BuildSyntheticCatalog(string root)
    {
        var gamePack = Path.Combine(root, "fm_game.pck");
        PckArchive.Write(gamePack, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/creature_visuals/silent.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/creature_visuals/necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_silent.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray()
        });

        var directDir = Path.Combine(root, DirectNoPckId);
        Directory.CreateDirectory(directDir);
        EmitDummyDirectAssembly(Path.Combine(directDir, DirectNoPckId + ".dll"), DirectNoPckId);

        var fullDir = Path.Combine(root, FullVariantId);
        Directory.CreateDirectory(fullDir);
        var fullPck = Path.Combine(fullDir, FullVariantId + ".pck");
        PckArchive.Write(fullPck, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
        });

        return SkinCatalog.Build(gamePack, [
            new SkinModDescriptor(DirectNoPckId, DirectNoPckId, null, false, directDir, true),
            new SkinModDescriptor(FullVariantId, FullVariantId, fullPck, false, fullDir, false)
        ]);
    }

    private static byte[] EmitDummyDirectAssembly(string outPath, string asmName)
    {
        var ab = new PersistedAssemblyBuilder(new AssemblyName(asmName), typeof(object).Assembly);
        var mb = ab.DefineDynamicModule(asmName);
        var harmonyTypeAndName = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string)])!;
        var tb = mb.DefineType($"{asmName}.CreateVisualsPatch", TypeAttributes.Public | TypeAttributes.Class);
        tb.SetCustomAttribute(new CustomAttributeBuilder(
            harmonyTypeAndName, [typeof(CharacterModel), nameof(CharacterModel.CreateVisuals)]));
        var f1 = tb.DefineField("TargetCharacterIronclad", typeof(string), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
        f1.SetConstant("ironclad");
        var f2 = tb.DefineField("TargetCharacterSilent", typeof(string), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault);
        f2.SetConstant("silent");
        var m = tb.DefineMethod("PatchVisual", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []);
        m.GetILGenerator().Emit(OpCodes.Ret);
        tb.CreateType();
        var dir = Path.GetDirectoryName(outPath)!;
        Directory.CreateDirectory(dir);
        ab.Save(outPath);
        return File.ReadAllBytes(outPath);
    }

    private static void VerifyColdEntryHotRefreshIsolationAndFallbacks(string root)
    {
        using var h = new Harness();
        using var catalog = BuildSyntheticCatalog(root);
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
        AccessTools.Field(typeof(SkinService), "_configLoaded")!.SetValue(null, true);

        var config = new SkinConfig();
        config.Selections["ironclad"] = DirectNoPckId;
        config.Selections["silent"] = SkinCatalog.BaseOptionId;
        config.Selections["necrobinder"] = SkinCatalog.BaseOptionId;
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Config))!.Invoke(null, [config]);

        var hostNet = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
        ((StubHostNetService)(object)hostNet).FixedNetId = 1001UL;
        AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, hostNet);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_hasActiveRunAppearanceState")!.SetValue(null, true);

        var localA = MakePlayer<Ironclad>(1001UL, "IRONCLAD"); // DirectNoPckId (local)
        var mateB = MakePlayer<Ironclad>(2002UL, "IRONCLAD");  // FullVariantId (same class, manual)
        var mateC = MakePlayer<Silent>(3003UL, "SILENT");      // snapshot vanilla
        IReadOnlyList<Player> roster = [localA, mateB, mateC];
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA, mateB, mateC);
        SetupRun(h, roster);

        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        var snapshots = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "TeammateBodySnapshots")!.GetValue(null)!;
        manual.Clear();
        snapshots.Clear();
        manual[(mateB.NetId, "IRONCLAD")] = ("ironclad", FullVariantId);
        snapshots[(mateC.NetId, "SILENT")] = ("silent", SkinCatalog.BaseOptionId);

        // 1) Cold entry: 3 distinct selections, local (GetScopedSelection==null) & teammate (GetScopedSelection!=null)
        //    must BOTH run ApplySelectedProviderVisualPostfix EXACTLY ONCE, and only verified DirectNoPckId sees controlled replay.
        var (room3, container3) = SetupFakeMerchantRoom(h, roster);
        h.VisualPostfixCalls.Clear();
        SimulateNativeLoopForPlayers(h, room3, container3);

        Require(h.VisualPostfixCalls.Count == 3, $"三人冷进房每席模型后置应各执行 1 次（总计 3 次），实际={h.VisualPostfixCalls.Count}。");
        Require(h.VisualPostfixCalls[0].Model == localA.Character &&
                h.VisualPostfixCalls[0].DisplayedSelection == DirectNoPckId &&
                h.VisualPostfixCalls[0].RuntimeProvider == DirectNoPckId &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId,
            $"本机直连席位应执行 1 次后置且拿到目标受控重放授权，实际={h.VisualPostfixCalls[0]}。");
        Require(h.VisualPostfixCalls[1].Model == mateB.Character &&
                h.VisualPostfixCalls[1].DisplayedSelection == FullVariantId &&
                h.VisualPostfixCalls[1].RuntimeProvider == FullVariantId &&
                h.VisualPostfixCalls[1].ControlledReplayProvider == FullVariantId &&
                h.VisualPostfixCalls[1].ControlledReplayProvider != DirectNoPckId,
            $"同职业队友手选全量包应隔离各自后置且不得继承本机受控重放，实际={h.VisualPostfixCalls[1]}。");
        Require(h.VisualPostfixCalls[2].Model == mateC.Character &&
                h.VisualPostfixCalls[2].DisplayedSelection == SkinCatalog.BaseOptionId &&
                h.VisualPostfixCalls[2].RuntimeProvider == null &&
                h.VisualPostfixCalls[2].ControlledReplayProvider == null,
            $"第三席应保持原版，实际={h.VisualPostfixCalls[2]}。");
        Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "假商人冷进建视觉结束后受控重放栈必须清空。");

        // Bare CharacterModel.CreateVisuals outside room helper MUST NOT gain controlled replay authorization.
        h.VisualPostfixCalls.Clear();
        _ = mateB.Character.CreateVisuals();
        Require(h.VisualPostfixCalls.Count == 1 && h.VisualPostfixCalls[0].ControlledReplayProvider == null,
            "脱离假商人按席位辅助方法的裸 CharacterModel.CreateVisuals 绝不得拿到受控重放授权。");

        // 2) In-room hot refresh single seat (mateB -> DirectNoPckId): preserves index & visual properties, other two untouched.
        var oldChildren = h.GetChildrenList(container3).ToArray(); // [C, B, A]
        var visualCBefore = (NCreatureVisuals)oldChildren[0];
        var visualBBefore = (NCreatureVisuals)oldChildren[1];
        var visualABefore = (NCreatureVisuals)oldChildren[2];
        var decoyChildOnC = h.NewNode2D<Node2D>("SiblingDecoy");
        h.AddChildDirect(visualCBefore, decoyChildOnC);

        manual[(mateB.NetId, "IRONCLAD")] = ("ironclad", DirectNoPckId);
        h.VisualPostfixCalls.Clear();
        var st = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(st == PlayerRoomRefreshStatus.Succeeded, $"队友热刷必须成功，实际={st}。");
        var afterChildren = h.GetChildrenList(container3).ToArray();
        Require(afterChildren.Length == 3 &&
                ReferenceEquals(afterChildren[0], visualCBefore) &&
                !ReferenceEquals(afterChildren[1], visualBBefore) &&
                ReferenceEquals(afterChildren[2], visualABefore),
            "热刷 1 席时仅可替换目标索引位，其余两席节点引用绝不可变。");
        Require(h.GetChildrenList(visualCBefore).Contains(decoyChildOnC), "旁席子节点与装饰必须原样保留。");
        var rebuiltB = (NCreatureVisuals)afterChildren[1];
        Require(h.GetTransform(rebuiltB) == h.GetTransform(visualBBefore),
            "假商人专用替换必须完整保留 Position/Scale/Visible/Modulate/SelfModulate/ZIndex/ZAsRelative。");
        Require(h.VisualPostfixCalls.Count == 1 && h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId,
            "热刷已核实直连队友席位时应进入受控重放。");

        // 3) Build failure & visual-postfix fallback during hot refresh keep old node, decorations, and ledger.
        var childBeforeFail = h.NewNode2D<Node2D>("KeepOnFailure");
        h.AddChildDirect(rebuiltB, childBeforeFail);
        h.FailNextCreateVisuals = true;
        var stFail = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(stFail == PlayerRoomRefreshStatus.FailedOrPending &&
                ReferenceEquals(h.GetChildrenList(container3)[1], rebuiltB) &&
                h.GetChildrenList(rebuiltB).Contains(childBeforeFail),
            "建模失败时必须保留旧节点与旧装饰并返回 FailedOrPending。");

        // Item 2 (#700): visual postfix fails inside ApplyScopedCharacterModelVisual -> FinishVisual returns fallback-marked node;
        // RefreshFakeMerchant must reject the fallback node, keep rebuiltB + KeepOnFailure + ledger, and return FailedOrPending.
        h.LoggedMessages.Clear();
        h.FailNextVisualPostfix = true;
        var stFallbackReject = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(stFallbackReject == PlayerRoomRefreshStatus.FailedOrPending &&
                ReferenceEquals(h.GetChildrenList(container3)[1], rebuiltB) &&
                h.GetChildrenList(rebuiltB).Contains(childBeforeFail) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 热刷外观降级", StringComparison.Ordinal)),
            "多人热刷内部外观降级时必须回收候选节点、保留旧节点/旧装饰并返回 FailedOrPending。");
        var stAfterFallback = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(stAfterFallback == PlayerRoomRefreshStatus.Succeeded,
            "降级退让后原有账本必须完整保留，后续正常热刷仍可成功。");
        rebuiltB = (NCreatureVisuals)h.GetChildrenList(container3)[1];

        // 4) Pairing fallbacks: missing ledger & equal-length node swap both refuse write and emit distinct logs.
        h.LoggedMessages.Clear();
        RoomPlayerAppearance.ClearFakeMerchantVisualLedgerForTests(room3);
        var stNoLedger = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(stNoLedger == PlayerRoomRefreshStatus.FailedOrPending &&
                ReferenceEquals(h.GetChildrenList(container3)[1], rebuiltB) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 创建记录缺失", StringComparison.Ordinal)),
            "账本缺失时绝不得按当前倒序补证，必须保留现状并记创建记录缺失日志。");

        // Equal-length swap test with recorded ledger:
        var (roomSwap, containerSwap) = SetupFakeMerchantRoom(h, [localA, mateB]);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA, mateB);
        SetupRun(h, [localA, mateB]);
        SimulateNativeLoopForPlayers(h, roomSwap, containerSwap);
        var swapKidsBefore = h.GetChildrenList(containerSwap).ToArray(); // [B, A]
        h.MoveChildDirect(containerSwap, swapKidsBefore[0], 1); // now [A, B] (equal length, swapped!)
        h.LoggedMessages.Clear();
        var stSwap = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
        Require(stSwap == PlayerRoomRefreshStatus.FailedOrPending &&
                ReferenceEquals(h.GetChildrenList(containerSwap)[0], swapKidsBefore[1]) &&
                ReferenceEquals(h.GetChildrenList(containerSwap)[1], swapKidsBefore[0]) &&
                h.LoggedMessages.Any(m => m.Contains("[假商人席位] 已记录节点换位", StringComparison.Ordinal)),
            "等长换位时必须退让、保留已有画面并记已记录节点换位日志。");

        // 5) Single-player parity with HEAD + verified local controlled-replay authorization:
        //    CreateFakeMerchantPlayerVisualForRoom and single-player UI Refresh authorize the verified local player
        //    only during CreateVisuals, while keeping single-call parity and HEAD Replace semantics
        //    (copying only Position/Visible/Modulate and preserving new skin's Scale/SelfModulate/ZIndex/ZAsRelative).
        var (spRoom, spContainer) = SetupFakeMerchantRoom(h, [localA]);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA);
        SetupRun(h, [localA]);
        h.VisualPostfixCalls.Clear();
        var spOld = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(localA, spRoom);
        Require(h.VisualPostfixCalls.Count == 1 &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId &&
                h.VisualPostfixCalls[0].Depth == 0 &&
                !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "单人局冷进本机建模应保持 1 次后置调用、在同步建模内授予本机受控重放授权并于结束后立即释放。");
        h.AddChildDirect(spContainer, spOld);
        var modCol = new Color(0.7f, 0.8f, 0.9f, 1f);
        var oldSelfMod = new Color(0.4f, 0.5f, 0.6f, 1f);
        h.SetTransform((Node2D)spOld, new Vector2(12f, 34f), new Vector2(1.6f, 1.6f), false, modCol, oldSelfMod, 7, false);
        var spNewPreset = h.NewVisual("SpNewScalePreset");
        var newSelfMod = new Color(0.2f, 0.9f, 0.3f, 1f);
        h.SetTransform((Node2D)spNewPreset, Vector2.Zero, new Vector2(0.85f, 0.85f), true, Colors.White, newSelfMod, 3, true);
        h.NextCreatedVisuals[localA.Character] = spNewPreset;
        Require(CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(localA.NetId) ==
                PlayerRoomRefreshStatus.NotApplicable,
            "普通单人不应走按席位热刷路由，必须保持 HEAD 路径。");
        var spTarget = RoomPlayerAppearance.GetVisual(localA);
        Require(ReferenceEquals(spTarget, spOld), "单人本机 GetVisual 必须命中原生节点。");
        h.VisualPostfixCalls.Clear();
        var spRefreshed = (NCreatureVisuals)RoomPlayerAppearance.Refresh(localA, spTarget!);
        Require(h.VisualPostfixCalls.Count == 1 &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId &&
                h.VisualPostfixCalls[0].Depth == 0 &&
                !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "单人局本机热刷建模应保持 1 次后置调用、在同步建模内授予本机受控重放授权并于结束后立即释放。");
        var spT = h.GetTransform(spRefreshed);
        Require(ReferenceEquals(spRefreshed, spNewPreset) &&
                spT.Pos == new Vector2(12f, 34f) &&
                !spT.Visible &&
                spT.Modulate == modCol &&
                spT.Scale == new Vector2(0.85f, 0.85f) &&
                spT.SelfModulate == newSelfMod &&
                spT.ZIndex == 3 &&
                spT.ZRel,
            $"普通单人热刷必须保留新皮肤自身 Scale/SelfModulate/Z 层级，仅继承 Position/Visible/Modulate（实际={spT}）。");

        // 6) Custom third-party CharacterModel falls back cleanly to HEAD paths (both mixed lobby and pure solo).
        var customPlayer = MakeCustomThirdPartyPlayer(9009UL, "IRONCLAD");
        var (mixedRoom, mixedContainer) = SetupFakeMerchantRoom(h, [localA, customPlayer]);
        var customVis = h.NewVisual("CustomVis");
        var localVis = h.NewVisual("LocalMixedVis");
        h.AddChildDirect(mixedContainer, customVis);
        h.AddChildDirect(mixedContainer, localVis);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA, customPlayer);
        SetupRun(h, [localA, customPlayer]);
        Require(CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(localA.NetId) ==
                PlayerRoomRefreshStatus.NotApplicable,
            "包含第三方自定义角色局热刷也必须遵循相同原生退让规则。");
        Require(ReferenceEquals(RoomPlayerAppearance.GetVisual(localA), localVis) &&
                RoomPlayerAppearance.GetVisual(customPlayer) == null,
            "混合局退让后本机点选仍须命中末尾本机视觉，且队友槽不得错误绑定。");

        // Pure custom-character single-player: local UI GetVisual + Refresh both work via HEAD path.
        var (customSoloRoom, customSoloContainer) = SetupFakeMerchantRoom(h, [customPlayer]);
        var customSoloVis = h.NewVisual("CustomSoloVis");
        h.AddChildDirect(customSoloContainer, customSoloVis);
        h.SetTransform((Node2D)customSoloVis, new Vector2(-50f, 10f), new Vector2(1.4f, 1.4f), true, Colors.White, Colors.White, 0, true);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(customPlayer);
        SetupRun(h, [customPlayer]);
        var gotCustomSolo = RoomPlayerAppearance.GetVisual(customPlayer);
        Require(ReferenceEquals(gotCustomSolo, customSoloVis), "纯自定义角色单人必须能通过原生 Last 路径拿到本机目标。");
        var customSoloPreset = h.NewVisual("CustomSoloNew");
        h.SetTransform((Node2D)customSoloPreset, Vector2.Zero, new Vector2(0.75f, 0.75f), true, Colors.White, Colors.White, 0, true);
        h.NextCreatedVisuals[customPlayer.Character] = customSoloPreset;
        var refreshedCustomSolo = (NCreatureVisuals)RoomPlayerAppearance.Refresh(customPlayer, gotCustomSolo!);
        Require(ReferenceEquals(refreshedCustomSolo, customSoloPreset) &&
                h.GetTransform(refreshedCustomSolo).Scale == new Vector2(0.75f, 0.75f),
            "纯自定义角色单人本机热刷必须成功并按 HEAD 保留新模型缩放。");

        // 7) Compat packs regression: TomAndJerry sentinel mask, RedHood scoped Decorate, BlueWitch teammate skip.
        VerifyCompatPacksInFakeMerchant(h);
    }

    private static void VerifySinglePlayerAndMixedLocalControlledReplay(string root)
    {
        using var h = new Harness();
        using var catalog = BuildSyntheticCatalog(root);
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Catalog))!.Invoke(null, [catalog]);
        AccessTools.Field(typeof(SkinService), "_configLoaded")!.SetValue(null, true);

        var config = new SkinConfig();
        config.Selections["ironclad"] = DirectNoPckId;
        config.Selections["silent"] = SkinCatalog.BaseOptionId;
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Config))!.Invoke(null, [config]);

        var localA = MakePlayer<Ironclad>(1001UL, "IRONCLAD");
        var stranger = MakePlayer<Ironclad>(7777UL, "IRONCLAD");
        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        var snapshots = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "TeammateBodySnapshots")!.GetValue(null)!;
        manual.Clear();
        snapshots.Clear();

        void VerifySoloMode(INetGameService? netService, string label)
        {
            AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, netService);
            AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
            AccessTools.Field(typeof(MultiplayerSkinSync), "_hasActiveRunAppearanceState")!.SetValue(null, false);
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA);
            SetupRun(h, [localA]);
            var (room, container) = SetupFakeMerchantRoom(h, [localA]);

            // 1) Cold entry: verified local player receives controlled replay authorization during CreateVisuals only.
            h.VisualPostfixCalls.Clear();
            var coldVis = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(localA, room);
            Require(h.VisualPostfixCalls.Count == 1 &&
                    h.VisualPostfixCalls[0].Model == localA.Character &&
                    h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId &&
                    h.VisualPostfixCalls[0].Depth == 0,
                $"{label} 单人冷进本机应拿到受控重放授权且后置执行 1 次，实际={h.VisualPostfixCalls.Count}。");
            Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 单人冷进建模结束后受控重放栈必须清空。");
            h.AddChildDirect(container, coldVis);

            // Cold entry exception must still unwind controlled replay scope.
            h.FailNextCreateVisuals = true;
            var coldThrew = false;
            try
            {
                _ = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(localA, room);
            }
            catch (InvalidOperationException)
            {
                coldThrew = true;
            }
            Require(coldThrew && !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 单人冷进建模异常退出后必须释放受控重放授权。");

            // Unverified stranger seat MUST NOT gain authorization.
            h.VisualPostfixCalls.Clear();
            _ = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(stranger, room);
            Require(h.VisualPostfixCalls.Count == 1 &&
                    h.VisualPostfixCalls[0].ControlledReplayProvider == null &&
                    !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 未核实身份的陌生玩家在单人假商人里绝不得获得受控重放授权。");

            // 2) Hot refresh: verified local player receives controlled replay authorization during CreateVisuals only.
            h.VisualPostfixCalls.Clear();
            var refreshedVis = (NCreatureVisuals)RoomPlayerAppearance.Refresh(localA, coldVis);
            Require(!ReferenceEquals(refreshedVis, coldVis) &&
                    h.VisualPostfixCalls.Count == 1 &&
                    h.VisualPostfixCalls[0].Model == localA.Character &&
                    h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId &&
                    h.VisualPostfixCalls[0].Depth == 0,
                $"{label} 单人热刷本机应拿到受控重放授权且后置执行 1 次。");
            Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 单人热刷结束后受控重放栈必须清空。");

            // Hot refresh exception must also unwind controlled replay scope.
            h.FailNextCreateVisuals = true;
            var refreshThrew = false;
            try
            {
                _ = RoomPlayerAppearance.Refresh(localA, refreshedVis);
            }
            catch (InvalidOperationException)
            {
                refreshThrew = true;
            }
            Require(refreshThrew && !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 单人热刷建模异常退出后必须释放受控重放授权。");

            // 5) Bare CharacterModel.CreateVisuals outside room helper remains unauthorized.
            h.VisualPostfixCalls.Clear();
            _ = localA.Character.CreateVisuals();
            Require(h.VisualPostfixCalls.Count == 1 &&
                    h.VisualPostfixCalls[0].ControlledReplayProvider == null &&
                    !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
                $"{label} 脱离假商人入口的裸 CharacterModel.CreateVisuals 仍不得获得受控重放授权。");
        }

        // True single-player with _netService == null and with NetGameType.Singleplayer.
        VerifySoloMode(null, "Solo(netService=null)");
        var soloNet = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
        ((StubHostNetService)(object)soloNet).FixedNetId = 1001UL;
        ((StubHostNetService)(object)soloNet).FixedType = NetGameType.Singleplayer;
        VerifySoloMode(soloNet, "Solo(Singleplayer)");

        // 3) Mixed lobby [localA, mateB(vanilla Ironclad teammate), customPlayer(third-party CharacterModel)]:
        //    Only confirmed local player gains authorization; both custom seat and mixed-lobby vanilla teammate do NOT.
        var hostNet = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
        ((StubHostNetService)(object)hostNet).FixedNetId = 1001UL;
        ((StubHostNetService)(object)hostNet).FixedType = NetGameType.Host;
        AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, hostNet);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_hasActiveRunAppearanceState")!.SetValue(null, true);

        var mateB = MakePlayer<Ironclad>(2002UL, "IRONCLAD");
        var customPlayer = MakeCustomThirdPartyPlayer(9009UL, "IRONCLAD");
        manual[(mateB.NetId, "IRONCLAD")] = ("ironclad", DirectNoPckId);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localA, mateB, customPlayer);
        SetupRun(h, [localA, mateB, customPlayer]);
        var (mixedRoom, mixedContainer) = SetupFakeMerchantRoom(h, [localA, mateB, customPlayer]);
        Require(!RoomPlayerAppearance.UsesPerSeatFakeMerchantIsolation(RoomPlayerAppearance.GetFakeMerchantPlayers(mixedRoom)),
            "含第三方自定义角色的混合局必须走非按席位隔离的原生假商人路径。");

        h.VisualPostfixCalls.Clear();
        SimulateNativeLoopForPlayers(h, mixedRoom, mixedContainer);
        Require(h.VisualPostfixCalls.Count == 3,
            $"三人混合局冷进每席后置应各调用 1 次（总计 3 次），实际={h.VisualPostfixCalls.Count}。");
        Require(h.VisualPostfixCalls[0].Model == localA.Character &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId,
            $"混合局本机席位冷进应拿到受控重放授权，实际={h.VisualPostfixCalls[0]}。");
        Require(h.VisualPostfixCalls[1].Model == mateB.Character &&
                h.VisualPostfixCalls[1].ControlledReplayProvider == null,
            $"混合局未按席位隔离时的同职业队友席位绝不得拿到受控重放授权，实际={h.VisualPostfixCalls[1]}。");
        Require(h.VisualPostfixCalls[2].Model == customPlayer.Character &&
                h.VisualPostfixCalls[2].ControlledReplayProvider == null,
            $"混合局自定义角色席位绝不得拿到受控重放授权，实际={h.VisualPostfixCalls[2]}。");
        Require(!SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "混合局冷进结束后受控重放栈必须清空。");

        var localMixedTarget = RoomPlayerAppearance.GetVisual(localA);
        Require(localMixedTarget != null, "混合局本机 GetVisual 必须命中末尾本机视觉。");
        h.VisualPostfixCalls.Clear();
        var localMixedRefreshed = (NCreatureVisuals)RoomPlayerAppearance.Refresh(localA, localMixedTarget!);
        Require(!ReferenceEquals(localMixedRefreshed, localMixedTarget) &&
                h.VisualPostfixCalls.Count == 1 &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == DirectNoPckId &&
                !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "混合局本机热刷应拿到受控重放授权并于结束后立即释放。");

        // Bare CreateVisuals in mixed lobby remains unauthorized for both local and teammate.
        h.VisualPostfixCalls.Clear();
        _ = localA.Character.CreateVisuals();
        _ = mateB.Character.CreateVisuals();
        Require(h.VisualPostfixCalls.Count == 2 &&
                h.VisualPostfixCalls.All(c => c.ControlledReplayProvider == null),
            "混合局外裸调 CharacterModel.CreateVisuals 仍不得拿到受控重放授权。");

        // Base selection (__base__) never opens controlled replay authorization.
        config.Selections["ironclad"] = SkinCatalog.BaseOptionId;
        h.VisualPostfixCalls.Clear();
        _ = RoomPlayerAppearance.CreateFakeMerchantPlayerVisualForRoom(localA, mixedRoom);
        Require(h.VisualPostfixCalls.Count == 1 &&
                h.VisualPostfixCalls[0].ControlledReplayProvider == null &&
                !SkinService.TryGetControlledReplayRuntimeProvider("ironclad", out _),
            "本机选原版时单人/混合局假商人建模不得开启受控重放授权。");
    }

    private static void VerifyCompatPacksInFakeMerchant(Harness h)
    {
        var loaderType = typeof(ManagedSkinModLoader);
        var activeRuntimes = (IDictionary)AccessTools.Field(loaderType, "ActiveProviderRuntimes")!.GetValue(null)!;
        var runtimeType = loaderType.GetNestedType("ActiveProviderRuntime", BindingFlags.NonPublic)!;
        var patchType = loaderType.GetNestedType("ProviderPatch", BindingFlags.NonPublic)!;
        var kindType = loaderType.GetNestedType("ProviderPatchKind", BindingFlags.NonPublic)!;
        var postfixKind = Enum.Parse(kindType, "Postfix");

        object BuildRuntime(MethodInfo? callback, Assembly? asm = null)
        {
            var empty = Array.CreateInstance(patchType, 0);
            Array arr;
            if (callback != null)
            {
                var mPatch = Activator.CreateInstance(
                    patchType,
                    AccessTools.Method(typeof(NFakeMerchant), nameof(NFakeMerchant._Ready))!,
                    callback,
                    postfixKind,
                    400,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    false)!;
                arr = Array.CreateInstance(patchType, 1);
                arr.SetValue(mPatch, 0);
            }
            else
            {
                arr = empty;
            }
            var rt = RuntimeHelpers.GetUninitializedObject(runtimeType);
            AccessTools.Field(runtimeType, "<Patches>k__BackingField")!.SetValue(rt, empty);
            AccessTools.Field(runtimeType, "<NodeReadyPresentationPatches>k__BackingField")!.SetValue(rt, arr);
            AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!
                .SetValue(rt, Activator.CreateInstance(AccessTools.Field(runtimeType, "<NodeReadyMutations>k__BackingField")!.FieldType));
            if (asm != null)
            {
                AccessTools.Field(runtimeType, "<Assembly>k__BackingField")?.SetValue(rt, asm);
            }
            return rt;
        }

        // Dynamic RedHood assembly
        var redHoodAsm = EmitRedHoodStubAssembly(h);
        var tomCallback = typeof(FakeMerchantMultiplayerSeatTests).GetMethod(nameof(StubTomReady), BindingFlags.Static | BindingFlags.NonPublic)!;
        var blueCallback = typeof(FakeMerchantMultiplayerSeatTests).GetMethod(nameof(StubBlueWitchReady), BindingFlags.Static | BindingFlags.NonPublic)!;

        // Register compat catalog descriptors cleanly using temporary pck + assemblies
        var tmpCompat = Directory.CreateTempSubdirectory("sc-fm-compat-");
        try
        {
            var gPck = Path.Combine(tmpCompat.FullName, "g.pck");
            PckArchive.Write(gPck, new Dictionary<string, byte[]>
            {
                ["res://scenes/creature_visuals/necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray(),
                ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
                ["res://scenes/screens/char_select/char_select_bg_necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray(),
                ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
            });
            var tomDir = Path.Combine(tmpCompat.FullName, TomProviderId);
            var blueDir = Path.Combine(tmpCompat.FullName, BlueWitchProviderId);
            var redDir = Path.Combine(tmpCompat.FullName, RedHoodProviderId);
            Directory.CreateDirectory(tomDir);
            Directory.CreateDirectory(blueDir);
            Directory.CreateDirectory(redDir);

            var tomPck = Path.Combine(tomDir, TomProviderId + ".pck");
            PckArchive.Write(tomPck, new Dictionary<string, byte[]>
            {
                [$"res://{TomProviderId}/Shared/CombatActor.gd"] = "extends Node2D\n"u8.ToArray(),
                ["res://scenes/creature_visuals/necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray()
            });
            var bluePck = Path.Combine(blueDir, BlueWitchProviderId + ".pck");
            PckArchive.Write(bluePck, new Dictionary<string, byte[]>
            {
                ["res://scenes/creature_visuals/necrobinder.tscn"] = "[gd_scene]\n"u8.ToArray()
            });
            var redPck = Path.Combine(redDir, RedHoodProviderId + ".pck");
            PckArchive.Write(redPck, new Dictionary<string, byte[]>
            {
                ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
            });

            using var compatCatalog = SkinCatalog.Build(gPck, [
                new SkinModDescriptor(TomProviderId, TomProviderId, tomPck, false, tomDir, true),
                new SkinModDescriptor(BlueWitchProviderId, BlueWitchProviderId, bluePck, false, blueDir, true),
                new SkinModDescriptor(RedHoodProviderId, RedHoodProviderId, redPck, false, redDir, true)
            ]);
            AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Catalog))!.Invoke(null, [compatCatalog]);

            var localNecro = MakePlayer<Necrobinder>(1001UL, "NECROBINDER");
            var mateNecro = MakePlayer<Necrobinder>(2002UL, "NECROBINDER");
            var mateIron = MakePlayer<Ironclad>(3003UL, "IRONCLAD");
            var roster = new Player[] { localNecro, mateNecro, mateIron };
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localNecro, mateNecro, mateIron);
            SetupRun(h, roster);

            var cfg = new SkinConfig();
            cfg.Selections["necrobinder"] = SkinCatalog.BaseOptionId;
            cfg.Selections["ironclad"] = SkinCatalog.BaseOptionId;
            AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Config))!.Invoke(null, [cfg]);

            var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
            manual.Clear();
            manual[(localNecro.NetId, "NECROBINDER")] = ("necrobinder", SkinCatalog.BaseOptionId);
            manual[(mateNecro.NetId, "NECROBINDER")] = ("necrobinder", TomProviderId);
            manual[(mateIron.NetId, "IRONCLAD")] = ("ironclad", RedHoodProviderId);

            activeRuntimes[TomProviderId] = BuildRuntime(tomCallback);
            activeRuntimes[BlueWitchProviderId] = BuildRuntime(blueCallback);
            activeRuntimes[RedHoodProviderId] = BuildRuntime(null, redHoodAsm);

            var (room, container) = SetupFakeMerchantRoom(h, roster);
            var vLocal = h.NewVisual("VLocal");
            var vTom = h.NewVisual("VTom");
            var vRed = h.NewVisual("VRed");
            h.AddChildDirect(container, vRed);
            h.AddChildDirect(container, vTom);
            h.AddChildDirect(container, vLocal);
            RoomPlayerAppearance.RecordFakeMerchantPlayerVisual(room, localNecro.NetId, vLocal);
            RoomPlayerAppearance.RecordFakeMerchantPlayerVisual(room, mateNecro.NetId, vTom);
            RoomPlayerAppearance.RecordFakeMerchantPlayerVisual(room, mateIron.NetId, vRed);

            _compatHarness = h;
            var harmonyCompat = new Harmony("sc.tests.fm.compat." + Guid.NewGuid().ToString("N"));
            try
            {
                harmonyCompat.Patch(
                    AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget)),
                    prefix: new HarmonyMethod(typeof(FakeMerchantMultiplayerSeatTests), nameof(InterceptRoomReadyTarget)));

                // RedHood + TomAndJerry on mate slots:
                RoomPlayerAppearance.ReplayFakeMerchantRoomBehaviorsForAllPlayers(room);
                Require(h.TomAndJerryCalls.Count == 1 &&
                        ReferenceEquals(h.TomAndJerryCalls[0].Visual, vTom) &&
                        h.TomAndJerryCalls[0].CharIds.Length == 3 &&
                        h.TomAndJerryCalls[0].CharIds[1] == "NECROBINDER" &&
                        h.TomAndJerryCalls[0].CharIds[0] != "NECROBINDER" &&
                        h.TomAndJerryCalls[0].CharIds[2] != "NECROBINDER",
                    "TomAndJerry 必须保持 _players 长度并把其余槽位替换为非骨妹哨兵，仅让目标槽命中。");
                var roomPlayersAfterTom = RoomPlayerAppearance.GetFakeMerchantPlayers(room)!;
                Require(ReferenceEquals(roomPlayersAfterTom[0], localNecro) && ReferenceEquals(roomPlayersAfterTom[2], mateIron),
                    "TomAndJerry 同步回调结束后必须原样恢复房间 _players 列表。");
                Require(h.RedHoodDecorates.Count == 1 && ReferenceEquals(h.RedHoodDecorates[0].Visual, vRed),
                    "RedHood 必须在目标玩家作用域内仅对目标席位节点 Decorate 一次。");

                // BlueWitch on teammate slotIndex > 0 skipped; on local slotIndex == 0 allowed:
                manual[(mateNecro.NetId, "NECROBINDER")] = ("necrobinder", BlueWitchProviderId);
                h.BlueWitchCalls.Clear();
                h.LoggedMessages.Clear();
                RoomPlayerAppearance.ReplayFakeMerchantRoomBehaviorForPlayer(room, mateNecro, vTom, 1, roomPlayersAfterTom);
                Require(h.BlueWitchCalls.Count == 0 &&
                        h.LoggedMessages.Any(m => m.Contains("action=local_only_skipped", StringComparison.Ordinal)),
                    "队友席位选择青女巫时必须跳过房间重放防止覆盖本机，并记录跳过日志。");

                cfg.Selections["necrobinder"] = BlueWitchProviderId;
                manual[(localNecro.NetId, "NECROBINDER")] = ("necrobinder", BlueWitchProviderId);
                RoomPlayerAppearance.ReplayFakeMerchantRoomBehaviorForPlayer(room, localNecro, vLocal, 0, roomPlayersAfterTom);
                Require(h.BlueWitchCalls.Count == 1 && ReferenceEquals(h.BlueWitchCalls[0], vLocal),
                    "本机席位（slotIndex=0）选择青女巫仍保留 HEAD 放行。");

                // Item 1 (#700): Mixed lobby (local RedHood Ironclad + custom third-party CharacterModel)
                // preserves HEAD cold-entry local RedHood decoration (1 call) and local UI hot refresh.
                cfg.Selections["ironclad"] = RedHoodProviderId;
                var localRedIron = MakePlayer<Ironclad>(1001UL, "IRONCLAD");
                var customMate = MakeCustomThirdPartyPlayer(9009UL, "IRONCLAD");
                MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(localRedIron, customMate);
                SetupRun(h, [localRedIron, customMate]);
                var (mixedRedRoom, mixedRedContainer) = SetupFakeMerchantRoom(h, [localRedIron, customMate]);
                var vMixedCustom = h.NewVisual("MixedCustom");
                var vMixedLocal = h.NewVisual("MixedLocal");
                h.AddChildDirect(mixedRedContainer, vMixedCustom);
                h.AddChildDirect(mixedRedContainer, vMixedLocal);
                h.RedHoodDecorates.Clear();
                RoomPlayerAppearance.ReplayFakeMerchantRoomBehaviorsForAllPlayers(mixedRedRoom);
                Require(h.RedHoodDecorates.Count == 1 && ReferenceEquals(h.RedHoodDecorates[0].Visual, vMixedLocal),
                    "混合局退让到原生分支后，本机小红帽冷进装饰必须按 HEAD 执行恰好 1 次且命中末尾本机视觉。");
                h.RedHoodDecorates.Clear();
                var gotMixedTarget = RoomPlayerAppearance.GetVisual(localRedIron);
                Require(ReferenceEquals(gotMixedTarget, vMixedLocal), "混合局本机 GetVisual 必须命中末尾本机视觉。");
                var mixedRefreshed = (NCreatureVisuals)RoomPlayerAppearance.Refresh(localRedIron, gotMixedTarget!);
                Require(!ReferenceEquals(mixedRefreshed, vMixedLocal) &&
                        h.RedHoodDecorates.Count == 1 &&
                        ReferenceEquals(h.RedHoodDecorates[0].Visual, mixedRefreshed),
                    "混合局本机 UI 热刷必须按 HEAD 成功替换并重新触发本机小红帽装饰。");
            }
            finally
            {
                _compatHarness = null;
                harmonyCompat.UnpatchAll(harmonyCompat.Id);
            }
        }
        finally
        {
            try { tmpCompat.Delete(recursive: true); } catch { }
        }
    }

    private static Harness? _compatHarness;
    private static void StubTomReady(NFakeMerchant _) { }
    private static void StubBlueWitchReady(NFakeMerchant _) { }

    private static bool InterceptRoomReadyTarget(Node room, Node targetVisual, string? providerId)
    {
        var h = _compatHarness!;
        if (string.Equals(providerId, TomProviderId, StringComparison.OrdinalIgnoreCase))
        {
            var players = RoomPlayerAppearance.GetFakeMerchantPlayers((NFakeMerchant)room)!;
            h.TomAndJerryCalls.Add(((NCreatureVisuals)targetVisual, players.Select(p => p?.Character?.Id.Entry).ToArray()));
        }
        else if (string.Equals(providerId, BlueWitchProviderId, StringComparison.OrdinalIgnoreCase))
        {
            h.BlueWitchCalls.Add((NCreatureVisuals)targetVisual);
        }
        return false;
    }

    private static Assembly EmitRedHoodStubAssembly(Harness h)
    {
        _compatHarness = h;
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("RedHoodTestStub_" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule("m");
        var tb = mb.DefineType("RedHoodNecrobinder.Mod", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var m = tb.DefineMethod("Decorate", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(Node), typeof(string)]);
        var il = m.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(FakeMerchantMultiplayerSeatTests).GetMethod(nameof(RecordRedHoodDecorate), BindingFlags.Static | BindingFlags.Public)!);
        il.Emit(OpCodes.Ret);
        tb.CreateType();
        return ab;
    }

    public static void RecordRedHoodDecorate(Node visual, string scenePath) =>
        _compatHarness?.RedHoodDecorates.Add(((NCreatureVisuals)visual, scenePath));

    private static void VerifySoloveyNonHostDualIroncladHotSwitch(string root)
    {
        using var h = new Harness();
        LjhcxSkinCompat.ResetForTesting();

        var soloveyDir = Path.Combine(root, SoloveyProviderId);
        Directory.CreateDirectory(soloveyDir);
        var soloveyGamePack = Path.Combine(soloveyDir, "game.pck");
        PckArchive.Write(soloveyGamePack, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
        });
        var soloveyPck = Path.Combine(soloveyDir, SoloveyProviderId + ".pck");
        PckArchive.Write(soloveyPck, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray()
        });
        using var soloveyCatalog = SkinCatalog.Build(soloveyGamePack, [
            new SkinModDescriptor(SoloveyProviderId, SoloveyProviderId, soloveyPck, false, soloveyDir, true)
        ]);
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Catalog))!.Invoke(null, [soloveyCatalog]);

        // Build non-host client (2002) + host (1001) both playing Ironclad!
        var hostNet = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
        var netStub = (StubHostNetService)(object)hostNet;
        netStub.FixedNetId = 2002UL; // Non-host client window!
        netStub.FixedType = NetGameType.Client;
        AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, hostNet);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, true);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_hasActiveRunAppearanceState")!.SetValue(null, true);

        var hostPlayer = MakePlayer<Ironclad>(1001UL, "IRONCLAD");
        var clientPlayer = MakePlayer<Ironclad>(2002UL, "IRONCLAD");
        var clientCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        var hostCreature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(clientCreature, clientPlayer);
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(hostCreature, hostPlayer);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField")?.SetValue(clientPlayer, clientCreature);
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField")?.SetValue(hostPlayer, hostCreature);

        // RunState.Players is [Host(1001), Client(2002)], while NFakeMerchant._players has Client(2002) at index 0!
        SetupRun(h, [hostPlayer, clientPlayer]);
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => ToRosterTuples(hostPlayer, clientPlayer);
        var (room, container) = SetupFakeMerchantRoom(h, [clientPlayer, hostPlayer]);

        var cfg = new SkinConfig();
        cfg.Selections["ironclad"] = SoloveyProviderId; // Client uses Solovey
        AccessTools.PropertySetter(typeof(SkinService), nameof(SkinService.Config))!.Invoke(null, [cfg]);
        AccessTools.Field(typeof(SkinService), "_configLoaded")!.SetValue(null, true);

        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        manual.Clear();
        manual[(clientPlayer.NetId, "IRONCLAD")] = ("ironclad", SoloveyProviderId);
        manual[(hostPlayer.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId); // Host starts Vanilla!

        // Bind LjhcxSkinCompat to a dynamic Solovey assembly with SoloveyShopIdle(SkinPlayer, Height) + SoloveyFakeMerchantPatch!
        var soloveyAsm = EmitSoloveyDualIroncladFixture(h);
        LjhcxSkinCompatTestsResetAndBind(soloveyAsm);

        // Cold entry: build both seats & simulate author's native SoloveyFakeMerchantPatch.Postfix running ONCE!
        SimulateNativeLoopForPlayers(h, room, container);
        var hostColdVisual = (NCreatureVisuals)h.GetChildrenList(container)[0];
        var clientColdVisual = (NCreatureVisuals)h.GetChildrenList(container)[1];

        var postFix = soloveyAsm.GetType("SoloveyIroncladSkin.SoloveyFakeMerchantPatch")!.GetMethod("Postfix")!;
        postFix.Invoke(null, [RoomPlayerAppearance.GetFakeMerchantPlayers(room)!, container]);

        // Cold entry check: Client has visible actor (SkinPlayer=Client); Host is gated out before attachment.
        int CountSoloveyActors(NCreatureVisuals v) => h.GetChildrenList(v).Count(c => h.GetNodeName(c) == "SoloveyShopIdle");
        var clientActorRef = h.GetChildrenList(clientColdVisual).Single(c => h.GetNodeName(c) == "SoloveyShopIdle");
        Require(CountSoloveyActors(clientColdVisual) == 1 && _soloveyLastAttachedPlayers[clientColdVisual] == clientPlayer &&
                _soloveyActorVisible[clientActorRef],
            "冷进后客机席位应挂有可见苏罗薇演员。");
        Require(CountSoloveyActors(hostColdVisual) == 0,
            "冷进后原版房主席位不得再被挂上苏罗薇控制器节点。");

        // Reset full-room call counter so we verify hot refresh NEVER calls SoloveyFakeMerchantPatch.Postfix!
        _soloveyFullRoomCalls = 0;

        // Step A -> B: Switch Host from Vanilla -> Solovey on non-host Client window!
        manual[(hostPlayer.NetId, "IRONCLAD")] = ("ironclad", SoloveyProviderId);
        var st1 = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(hostPlayer.NetId);
        var hostVis1 = (NCreatureVisuals)h.GetChildrenList(container)[0];
        Require(st1 == PlayerRoomRefreshStatus.Succeeded &&
                !ReferenceEquals(hostVis1, hostColdVisual) &&
                CountSoloveyActors(hostVis1) == 1 &&
                ReferenceEquals(_soloveyLastAttachedPlayers[hostVis1], hostPlayer) &&
                _soloveyActorVisible[h.GetChildrenList(hostVis1).Single(c => h.GetNodeName(c) == "SoloveyShopIdle")],
            "非房主窗口把房主切为苏罗薇时，目标席位必须恰有 1 个 SkinPlayer=Host 的可见演员。");
        Require(ReferenceEquals(h.GetChildrenList(container)[1], clientColdVisual) &&
                CountSoloveyActors(clientColdVisual) == 1 &&
                ReferenceEquals(h.GetChildrenList(clientColdVisual).Single(c => h.GetNodeName(c) == "SoloveyShopIdle"), clientActorRef) &&
                ReferenceEquals(_soloveyLastAttachedPlayers[clientColdVisual], clientPlayer) &&
                _soloveyActorVisible[clientActorRef],
            "客机旁席引用、同一演员节点引用、SkinPlayer 与可见性必须完全不变。");
        Require(_soloveyFullRoomCalls == 0, "热刷过程严禁调用全房委托 SoloveyFakeMerchantPatch.Postfix。");

        // Step B -> A: Switch Host back to Vanilla!
        manual[(hostPlayer.NetId, "IRONCLAD")] = ("ironclad", SkinCatalog.BaseOptionId);
        var st2 = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(hostPlayer.NetId);
        var hostVis2 = (NCreatureVisuals)h.GetChildrenList(container)[0];
        Require(st2 == PlayerRoomRefreshStatus.Succeeded &&
                !ReferenceEquals(hostVis2, hostVis1) &&
                CountSoloveyActors(hostVis2) == 0,
            "切回原版战士时目标席位不得再残留或重挂苏罗薇演员。");
        Require(ReferenceEquals(h.GetChildrenList(container)[1], clientColdVisual) &&
                CountSoloveyActors(clientColdVisual) == 1 &&
                ReferenceEquals(h.GetChildrenList(clientColdVisual).Single(c => h.GetNodeName(c) == "SoloveyShopIdle"), clientActorRef) &&
                ReferenceEquals(_soloveyLastAttachedPlayers[clientColdVisual], clientPlayer) &&
                _soloveyActorVisible[clientActorRef],
            "切回原版时客机旁席引用、同一演员节点引用、SkinPlayer 与可见性必须完全不变。");

        // Step A -> B again: Switch Host back to Solovey!
        manual[(hostPlayer.NetId, "IRONCLAD")] = ("ironclad", SoloveyProviderId);
        var st3 = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(hostPlayer.NetId);
        var hostVis3 = (NCreatureVisuals)h.GetChildrenList(container)[0];
        Require(st3 == PlayerRoomRefreshStatus.Succeeded &&
                !ReferenceEquals(hostVis3, hostVis2) &&
                CountSoloveyActors(hostVis3) == 1 &&
                ReferenceEquals(_soloveyLastAttachedPlayers[hostVis3], hostPlayer) &&
                _soloveyActorVisible[h.GetChildrenList(hostVis3).Single(c => h.GetNodeName(c) == "SoloveyShopIdle")],
            "再次切回苏罗薇时目标席位必须恰有 1 个 SkinPlayer=Host 的可见演员。");
        Require(ReferenceEquals(h.GetChildrenList(container)[1], clientColdVisual) &&
                CountSoloveyActors(clientColdVisual) == 1 &&
                ReferenceEquals(h.GetChildrenList(clientColdVisual).Single(c => h.GetNodeName(c) == "SoloveyShopIdle"), clientActorRef) &&
                ReferenceEquals(_soloveyLastAttachedPlayers[clientColdVisual], clientPlayer) &&
                _soloveyActorVisible[clientActorRef] &&
                _soloveyFullRoomCalls == 0,
            "来回热切全程旁席同一演员/SkinPlayer/可见性不变且全房委托调用次数恒为 0。");
    }

    private static void LjhcxSkinCompatTestsResetAndBind(Assembly asm)
    {
        Require(LjhcxSkinCompat.BindContractForTesting(asm, "SoloveyIroncladSkin"),
            "苏罗薇假商人测试契约必须绑定成功。");
    }

    private static Harness? _soloveyHarness;
    private static int _soloveyFullRoomCalls;
    private static readonly Dictionary<Node, Player?> _soloveyLastAttachedPlayers = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Node, bool> _soloveyActorVisible = new(ReferenceEqualityComparer.Instance);
    private static MethodInfo? _soloveyForMethod;
    private static PropertyInfo? _soloveyEnabledProp;

    private static Assembly EmitSoloveyDualIroncladFixture(Harness h)
    {
        _soloveyHarness = h;
        _soloveyLastAttachedPlayers.Clear();
        _soloveyActorVisible.Clear();
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SoloveyTestAsm_" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule("m");

        // PlayerSkinProfile(bool) + get_Enabled
        var prof = mb.DefineType("SoloveyIroncladSkin.PlayerSkinProfile", TypeAttributes.Public);
        var profRemote = prof.DefineField("_remote", typeof(bool), FieldAttributes.Private);
        var ctor = prof.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(bool)]);
        var cil = ctor.GetILGenerator();
        cil.Emit(OpCodes.Ldarg_0);
        cil.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        cil.Emit(OpCodes.Ldarg_0);
        cil.Emit(OpCodes.Ldarg_1);
        cil.Emit(OpCodes.Stfld, profRemote);
        cil.Emit(OpCodes.Ret);
        var profEn = prof.DefineProperty("Enabled", PropertyAttributes.None, typeof(bool), null);
        var profGetEn = prof.DefineMethod("get_Enabled", MethodAttributes.Public | MethodAttributes.SpecialName, typeof(bool), []);
        var gil = profGetEn.GetILGenerator();
        gil.Emit(OpCodes.Ldarg_0);
        gil.Emit(OpCodes.Ldfld, profRemote);
        gil.Emit(OpCodes.Ldc_I4_0);
        gil.Emit(OpCodes.Ceq);
        gil.Emit(OpCodes.Ret);
        profEn.SetGetMethod(profGetEn);
        var profType = prof.CreateType();
        _soloveyEnabledProp = profType.GetProperty("Enabled")!;

        // SkinOptions
        var opts = mb.DefineType("SoloveyIroncladSkin.SkinOptions", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var optsEn = opts.DefineProperty("Enabled", PropertyAttributes.None, typeof(bool), null);
        var optsGet = opts.DefineMethod("get_Enabled", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, typeof(bool), []);
        var o1 = optsGet.GetILGenerator(); o1.Emit(OpCodes.Ldc_I4_1); o1.Emit(OpCodes.Ret);
        optsEn.SetGetMethod(optsGet);
        opts.DefineMethod("Save", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []).GetILGenerator().Emit(OpCodes.Ret);
        opts.DefineMethod("SetEnabled", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(bool)]).GetILGenerator().Emit(OpCodes.Ret);
        opts.CreateType();

        // SoloveyModConfig
        var modCfg = mb.DefineType("SoloveyIroncladSkin.SoloveyModConfig", TypeAttributes.Public);
        var cfgProp = modCfg.DefineProperty("EnableSkin", PropertyAttributes.None, typeof(bool), null);
        var cfgGet = modCfg.DefineMethod("get_EnableSkin", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, typeof(bool), []);
        var cgil = cfgGet.GetILGenerator(); cgil.Emit(OpCodes.Ldc_I4_1); cgil.Emit(OpCodes.Ret);
        cfgProp.SetGetMethod(cfgGet);
        modCfg.CreateType();

        // PlayerSkin.For(Player)
        var pSkin = mb.DefineType("SoloveyIroncladSkin.PlayerSkin", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var mFor = pSkin.DefineMethod("For", MethodAttributes.Public | MethodAttributes.Static, profType, [typeof(Player)]);
        var fil = mFor.GetILGenerator();
        fil.Emit(OpCodes.Ldc_I4_0);
        fil.Emit(OpCodes.Newobj, ctor);
        fil.Emit(OpCodes.Ret);
        var pSkinType = pSkin.CreateType();
        _soloveyForMethod = pSkinType.GetMethod("For")!;

        // SkinVisibility
        var vis = mb.DefineType("SoloveyIroncladSkin.SkinVisibility", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        vis.DefineMethod("RefreshScreen", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(Control)]).GetILGenerator().Emit(OpCodes.Ret);
        vis.DefineMethod("Refresh", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []).GetILGenerator().Emit(OpCodes.Ret);
        vis.CreateType();

        // SoloveyCombatIdle + SoloveyShopIdle(SkinPlayer, Height)
        var idle = mb.DefineType("SoloveyIroncladSkin.SoloveyCombatIdle", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        idle.DefineMethod("Load", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []).GetILGenerator().Emit(OpCodes.Ret);
        idle.CreateType();
        var shopIdle = mb.DefineType("SoloveyIroncladSkin.SoloveyShopIdle", TypeAttributes.Public, typeof(Node2D));
        shopIdle.DefineField("Height", typeof(float), FieldAttributes.Public);
        shopIdle.DefineField("SkinPlayer", typeof(Player), FieldAttributes.Public);
        var proc = shopIdle.DefineMethod("_Process", MethodAttributes.Public, typeof(void), [typeof(double)]);
        var pil = proc.GetILGenerator(); pil.Emit(OpCodes.Ldstr, "DAMAGE_STUN"); pil.Emit(OpCodes.Pop); pil.Emit(OpCodes.Ret);
        shopIdle.CreateType();

        // SkinChangerCompatibility.AfterShop(Player, NCreatureVisuals)
        var scc = mb.DefineType("SoloveyIroncladSkin.SkinChangerCompatibility", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var afterShop = scc.DefineMethod("AfterShop", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(Player), typeof(NCreatureVisuals)]);
        var ail = afterShop.GetILGenerator();
        ail.Emit(OpCodes.Ldarg_0);
        ail.Emit(OpCodes.Ldarg_1);
        ail.Emit(OpCodes.Call, typeof(FakeMerchantMultiplayerSeatTests).GetMethod(nameof(AttachSoloveyActor), BindingFlags.Static | BindingFlags.Public)!);
        ail.Emit(OpCodes.Ret);
        scc.CreateType();

        // SoloveyFakeMerchantPatch.Postfix(List<Player>, Control)
        var fmp = mb.DefineType("SoloveyIroncladSkin.SoloveyFakeMerchantPatch", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var post = fmp.DefineMethod("Postfix", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(List<Player>), typeof(Control)]);
        var fpil = post.GetILGenerator();
        fpil.Emit(OpCodes.Ldarg_0);
        fpil.Emit(OpCodes.Ldarg_1);
        fpil.Emit(OpCodes.Call, typeof(FakeMerchantMultiplayerSeatTests).GetMethod(nameof(RunSoloveyFullRoomColdEntry), BindingFlags.Static | BindingFlags.Public)!);
        fpil.Emit(OpCodes.Ret);
        fmp.CreateType();

        return ab;
    }

    public static void AttachSoloveyActor(Player player, NCreatureVisuals visual)
    {
        var profile = _soloveyForMethod!.Invoke(null, [player])!;
        var enabled = (bool)_soloveyEnabledProp!.GetValue(profile)!;
        if (!enabled) return;
        if (_soloveyHarness!.GetChildrenList(visual).Any(c => _soloveyHarness.GetNodeName(c) == "SoloveyShopIdle")) return;
        var actor = _soloveyHarness.NewNode2D<Node2D>("SoloveyShopIdle");
        _soloveyHarness.AddChildDirect(visual, actor);
        _soloveyLastAttachedPlayers[visual] = player;
        _soloveyActorVisible[actor] = true;
    }

    public static void RunSoloveyFullRoomColdEntry(List<Player> players, Control container)
    {
        _soloveyFullRoomCalls++;
        var visuals = _soloveyHarness!.GetChildrenList(container).OfType<NCreatureVisuals>().Reverse().ToArray();
        if (visuals.Length != players.Count) return;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].Character is not Ironclad) continue;
            var v = visuals[i];
            if (_soloveyHarness.GetChildrenList(v).Any(c => _soloveyHarness.GetNodeName(c) == "SoloveyShopIdle")) continue;
            var actor = _soloveyHarness.NewNode2D<Node2D>("SoloveyShopIdle");
            _soloveyHarness.AddChildDirect(v, actor);
            _soloveyLastAttachedPlayers[v] = players[i];
            var prof = _soloveyForMethod!.Invoke(null, [players[i]])!;
            _soloveyActorVisible[actor] = (bool)_soloveyEnabledProp!.GetValue(prof)!;
        }
    }
}
