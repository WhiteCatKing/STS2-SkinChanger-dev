using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;
using STS2SkinChanger.Ui;

public static class NonCombatTeammateSkinAndLogConvergenceTests
{
    private const string SuccubusProviderId = "succubusIroncladHpWear";
    private const string SoloveyProviderId = "SoloveyIroncladSkin";
    private const string MultiHeroProviderId = "MultiFullHero";
    private const string ThirdIroncladProviderId = "IroncladVariantThree";

    private sealed class Harness : IDisposable
    {
        private readonly Harmony _harmony = new("sc.tests.non-combat-teammate." + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<Node, List<Node>> _children = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Node?> _parents = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, string> _names = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel)> _canvas = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Control, (Vector2 Size, float AnchorLeft, float AnchorRight, float AnchorTop, float AnchorBottom, float OffsetLeft, float OffsetRight, Control.GrowDirection GrowVertical)> _controls = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Godot.Range, double> _rangeValues = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Godot.Range, bool> _editableControls = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<BaseButton, bool> _disabledButtons = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<BaseButton, bool> _pressedButtons = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Label, string> _labelText = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Node, Control> _bounds = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<NRestSiteCharacter, Player> _restPlayers = new(ReferenceEqualityComparer.Instance);
        private readonly ConditionalWeakTable<StringName, string> _stringNames = new();
        private readonly ConditionalWeakTable<NodePath, string> _nodePaths = new();
        private readonly ConditionalWeakTable<Godot.Collections.Array<Node>, List<Node>> _childArrays = new();

        public readonly List<string> LoggedMessages = [];
        public readonly Queue<NMerchantCharacter> PendingShopVisualInstantiations = new();
        public readonly Queue<NCreatureVisuals> PendingCreatureVisualsInstantiations = new();
        public readonly Dictionary<ulong, NRestSiteCharacter> RestSiteCharacterMap = [];
        public readonly Dictionary<ulong, Queue<NRestSiteCharacter>> PendingRestSiteCreations = [];
        public readonly List<ulong> RefreshedIconNetIds = [];

        public NRun? ActiveRun;
        public NMerchantRoom? ActiveMerchantRoom;
        public NRestSiteRoom? ActiveRestSiteRoom;
        public NEventRoom? ActiveEventRoom;
        public NFakeMerchant? ActiveCustomEventRoom;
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

        public NCreatureVisuals NewCreatureVisual(string name)
        {
            var v = Bare<NCreatureVisuals>();
            _names[v] = name;
            _canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            var b = Bare<Control>();
            _bounds[v] = b;
            SetControlRect(b, new Vector2(120f, 180f));
            return v;
        }

        public NMerchantCharacter NewShopVisual(string name)
        {
            var v = Bare<NMerchantCharacter>();
            _names[v] = name;
            _canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            return v;
        }

        public NRestSiteCharacter NewRestSiteVisual(string name, Player owner)
        {
            var v = Bare<NRestSiteCharacter>();
            _names[v] = name;
            _canvas[v] = (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true);
            _restPlayers[v] = owner;
            var hitbox = Bare<Control>();
            _bounds[v] = hitbox;
            SetControlRect(hitbox, new Vector2(140f, 200f));
            return v;
        }

        public void SetControlRect(Control control, Vector2 size)
        {
            _controls[control] = (size, 0f, 0f, 0f, 0f, 0f, 0f, Control.GrowDirection.End);
        }

        public void AddChildDirect(Node parent, Node child) => MockAddChild(parent, child);

        public CharacterAppearanceScreen CreateAppearanceScreen(Player localPlayer)
        {
            var screen = Bare<CharacterAppearanceScreen>();
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_player")!.SetValue(screen, localPlayer);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionMode")!.SetValue(screen, true);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_canEditSkin")!.SetValue(screen, true);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_canEditTransform")!.SetValue(screen, true);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_skinControls")!.SetValue(screen, new List<CanvasItem>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_modelControls")!.SetValue(screen, new List<CanvasItem>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_creatureOnlyControls")!.SetValue(screen, new List<CanvasItem>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_intentOnlyControls")!.SetValue(screen, new List<CanvasItem>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionReticleOnlyControls")!.SetValue(screen, new List<CanvasItem>());

            var dragSurface = Bare<CharacterDragSurface>();
            SetControlRect(dragSurface, new Vector2(1920f, 1080f));
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_dragSurface")!.SetValue(screen, dragSurface);

            var panel = Bare<PanelContainer>();
            _canvas[panel] = (Vector2.Zero, Vector2.One, false, Colors.White, Colors.White, 0, true);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_panel")!.SetValue(screen, panel);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_modelSpacer")!.SetValue(screen, Bare<Control>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_hintLayer")!.SetValue(screen, Bare<CanvasLayer>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_panelLayer")!.SetValue(screen, Bare<CanvasLayer>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionHintTimer")!.SetValue(screen, Bare<Godot.Timer>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_backButton")!.SetValue(screen, Bare<NBackButton>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_nextTargetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_compareButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_skinResetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_modelResetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_healthBarResetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_intentResetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionReticleResetButton")!.SetValue(screen, Bare<Button>());
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_restorePlayerButton")!.SetValue(screen, Bare<Button>());

            var dropdown = Bare<OptionButton>();
            _canvas[dropdown] = (Vector2.Zero, Vector2.One, false, Colors.White, Colors.White, 0, true);
            AccessTools.Field(typeof(CharacterAppearanceScreen), "_skinDropdown")!.SetValue(screen, dropdown);

            foreach (var labelField in new[]
                     {
                         "_title", "_status", "_hint", "_selectionHint",
                         "_scaleValue", "_healthBarScaleValue", "_intentScaleValue", "_selectionReticleScaleValue"
                     })
            {
                AccessTools.Field(typeof(CharacterAppearanceScreen), labelField)!.SetValue(screen, Bare<Label>());
            }

            foreach (var sliderField in new[]
                     {
                         "_scaleSlider", "_healthBarScaleSlider", "_intentScaleSlider", "_selectionReticleScaleSlider"
                     })
            {
                var slider = Bare<HSlider>();
                _rangeValues[slider] = 1.0;
                _editableControls[slider] = true;
                AccessTools.Field(typeof(CharacterAppearanceScreen), sliderField)!.SetValue(screen, slider);
            }

            foreach (var spinField in new[]
                     {
                         "_offsetX", "_offsetY",
                         "_healthBarOffsetX", "_healthBarOffsetY",
                         "_intentOffsetX", "_intentOffsetY",
                         "_selectionReticleOffsetX", "_selectionReticleOffsetY"
                     })
            {
                var spin = Bare<SpinBox>();
                _rangeValues[spin] = 0.0;
                _editableControls[spin] = true;
                AccessTools.Field(typeof(CharacterAppearanceScreen), spinField)!.SetValue(screen, spin);
            }

            foreach (var checkField in new[]
                     {
                         "_healthBarFollowScale", "_healthBarFollowMovement",
                         "_intentFollowScale", "_intentFollowMovement",
                         "_selectionReticleFollowScale", "_selectionReticleFollowMovement"
                     })
            {
                var check = Bare<CheckButton>();
                _pressedButtons[check] = true;
                AccessTools.Field(typeof(CharacterAppearanceScreen), checkField)!.SetValue(screen, check);
            }

            return screen;
        }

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
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)), nameof(MockGetInstanceId));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.HasMeta)), nameof(MockFalseResult));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetMeta)), nameof(MockGetMeta));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.SetMeta)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.Free)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.QueueFree)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Node), nameof(Node.IsInsideTree)), nameof(MockTrueResult));
            Prefix(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.IsVisibleInTree)), nameof(MockCanvasVisibleInTree));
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
            Prefix(AccessTools.PropertyGetter(typeof(Node), nameof(Node.Name)), nameof(MockGetName));
            Prefix(AccessTools.PropertySetter(typeof(Node), nameof(Node.Name)), nameof(MockSetName));
            Prefix(AccessTools.PropertyGetter(typeof(Node2D), nameof(Node2D.Position)), nameof(MockGetPosition));
            Prefix(AccessTools.PropertySetter(typeof(Node2D), nameof(Node2D.Position)), nameof(MockSetPosition));
            Prefix(AccessTools.PropertyGetter(typeof(Node2D), nameof(Node2D.Scale)), nameof(MockGetScale));
            Prefix(AccessTools.PropertySetter(typeof(Node2D), nameof(Node2D.Scale)), nameof(MockSetScale));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Visible)), nameof(MockGetVisible));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Visible)), nameof(MockSetVisible));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasLayer), nameof(CanvasLayer.Visible)), nameof(MockFalseResult));
            Prefix(AccessTools.PropertySetter(typeof(CanvasLayer), nameof(CanvasLayer.Visible)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)), nameof(MockGetModulate));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.Modulate)), nameof(MockSetModulate));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)), nameof(MockGetSelfModulate));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.SelfModulate)), nameof(MockSetSelfModulate));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.ZIndex)), nameof(MockGetZIndex));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.ZIndex)), nameof(MockSetZIndex));
            Prefix(AccessTools.PropertyGetter(typeof(CanvasItem), nameof(CanvasItem.ZAsRelative)), nameof(MockGetZAsRelative));
            Prefix(AccessTools.PropertySetter(typeof(CanvasItem), nameof(CanvasItem.ZAsRelative)), nameof(MockSetZAsRelative));
            Prefix(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.MoveToFront)), nameof(MockVoid));

            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.Size)), nameof(MockGetControlSize));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.AnchorLeft)), nameof(MockGetAnchorLeft));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.AnchorLeft)), nameof(MockSetAnchorLeft));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.AnchorRight)), nameof(MockGetAnchorRight));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.AnchorRight)), nameof(MockSetAnchorRight));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.AnchorTop)), nameof(MockGetAnchorTop));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.AnchorTop)), nameof(MockSetAnchorTop));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.AnchorBottom)), nameof(MockGetAnchorBottom));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.AnchorBottom)), nameof(MockSetAnchorBottom));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.OffsetLeft)), nameof(MockGetOffsetLeft));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.OffsetLeft)), nameof(MockSetOffsetLeft));
            Prefix(AccessTools.PropertyGetter(typeof(Control), nameof(Control.OffsetRight)), nameof(MockGetOffsetRight));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.OffsetRight)), nameof(MockSetOffsetRight));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.Scale)), nameof(MockVoid));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.GrowVertical)), nameof(MockSetGrowVertical));
            Prefix(AccessTools.PropertySetter(typeof(Control), nameof(Control.MouseDefaultCursorShape)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Control), nameof(Control.GrabFocus)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Control), nameof(Control.GrabClickFocus)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(NodeUtil), nameof(NodeUtil.TryGrabFocus)), nameof(MockVoid));

            Prefix(AccessTools.PropertyGetter(typeof(Godot.Range), nameof(Godot.Range.Value)), nameof(MockGetRangeValue));
            Prefix(AccessTools.PropertySetter(typeof(Godot.Range), nameof(Godot.Range.Value)), nameof(MockSetRangeValue));
            Prefix(AccessTools.PropertyGetter(typeof(Godot.Slider), nameof(Godot.Slider.Editable)), nameof(MockGetSliderEditable));
            Prefix(AccessTools.PropertySetter(typeof(Godot.Slider), nameof(Godot.Slider.Editable)), nameof(MockSetSliderEditable));
            Prefix(AccessTools.PropertyGetter(typeof(SpinBox), nameof(SpinBox.Editable)), nameof(MockGetSpinEditable));
            Prefix(AccessTools.PropertySetter(typeof(SpinBox), nameof(SpinBox.Editable)), nameof(MockSetSpinEditable));
            Prefix(AccessTools.PropertyGetter(typeof(BaseButton), nameof(BaseButton.Disabled)), nameof(MockGetButtonDisabled));
            Prefix(AccessTools.PropertySetter(typeof(BaseButton), nameof(BaseButton.Disabled)), nameof(MockSetButtonDisabled));
            Prefix(AccessTools.PropertyGetter(typeof(BaseButton), nameof(BaseButton.ButtonPressed)), nameof(MockGetButtonPressed));
            Prefix(AccessTools.PropertySetter(typeof(BaseButton), nameof(BaseButton.ButtonPressed)), nameof(MockSetButtonPressed));
            Prefix(AccessTools.PropertyGetter(typeof(Label), nameof(Label.Text)), nameof(MockGetLabelText));
            Prefix(AccessTools.PropertySetter(typeof(Label), nameof(Label.Text)), nameof(MockSetLabelText));
            Prefix(AccessTools.Method(typeof(Godot.Timer), nameof(Godot.Timer.IsStopped)), nameof(MockTrueResult));
            Prefix(AccessTools.Method(typeof(Godot.Timer), nameof(Godot.Timer.Stop)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(Godot.Timer), nameof(Godot.Timer.Start)), nameof(MockVoid));
            Prefix(AccessTools.Constructor(typeof(StringName), [typeof(string)]), nameof(MockStringNameCtor));
            Prefix(AccessTools.Method(typeof(StringName), "op_Implicit", [typeof(string)]), nameof(MockStringNameImplicit));
            Prefix(AccessTools.Method(typeof(StringName), nameof(StringName.ToString)), nameof(MockStringNameToString));
            Prefix(AccessTools.Constructor(typeof(NodePath), [typeof(string)]), nameof(MockNodePathCtor));
            Prefix(AccessTools.Method(typeof(NodePath), "op_Implicit", [typeof(string)]), nameof(MockNodePathImplicit));

            Prefix(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.Bounds)), nameof(MockGetBounds));
            Prefix(AccessTools.PropertyGetter(typeof(NCreatureVisuals), nameof(NCreatureVisuals.SpineBody)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.Hitbox)), nameof(MockGetBounds));
            Prefix(AccessTools.PropertyGetter(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.Player)), nameof(MockGetRestSitePlayer));
            Prefix(AccessTools.Method(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.FlipX)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.Create)), nameof(MockRestSiteCreate));
            Prefix(AccessTools.Method(typeof(NRestSiteRoom), nameof(NRestSiteRoom.GetCharacterForPlayer)), nameof(MockRestSiteGetCharacterForPlayer));

            Prefix(AccessTools.PropertyGetter(typeof(NRun), nameof(NRun.Instance)), nameof(MockRunInstance));
            Prefix(AccessTools.PropertyGetter(typeof(NMapScreen), nameof(NMapScreen.Instance)), nameof(MockVoid));
            Prefix(AccessTools.PropertyGetter(typeof(NCombatRoom), nameof(NCombatRoom.Instance)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(AncientRuntimeAppearance), nameof(AncientRuntimeAppearance.TryGetCurrent)), nameof(MockFalseResult));
            Prefix(AccessTools.PropertyGetter(typeof(NMerchantRoom), nameof(NMerchantRoom.Instance)), nameof(MockMerchantRoomInstance));
            Prefix(AccessTools.PropertyGetter(typeof(NRestSiteRoom), nameof(NRestSiteRoom.Instance)), nameof(MockRestSiteRoomInstance));
            Prefix(AccessTools.PropertyGetter(typeof(NEventRoom), nameof(NEventRoom.Instance)), nameof(MockEventRoomInstance));
            Prefix(AccessTools.PropertyGetter(typeof(NEventRoom), nameof(NEventRoom.CustomEventNode)), nameof(MockCustomEventNode));
            Prefix(AccessTools.Method(typeof(LocalContext), nameof(LocalContext.GetMe), [typeof(IRunState)]), nameof(MockLocalGetMeRunState));
            Prefix(AccessTools.Method(typeof(CharacterModel), nameof(CharacterModel.CreateVisuals)), nameof(MockCreateVisuals));
            Prefix(AccessTools.Method(typeof(MerchantRuntimeAppearance), "InstantiateMerchantCharacterVisual"), nameof(MockInstantiateShopVisual));

            Prefix(AccessTools.Method(typeof(LocString), nameof(LocString.GetFormattedText), Type.EmptyTypes), nameof(MockLocFormattedText));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.GetLocalPlayer)), nameof(MockGetLocalPlayer));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), nameof(CharacterAppearanceRuntime.CanApplySelectionImmediately)), nameof(MockTrueResult));
            Prefix(AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Saves.SaveManager), "Instance"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.EnsureRunCharacterResourcesReady)), nameof(MockVoid));
            foreach (var mountMethod in typeof(SkinService).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(m => m.Name is "MountOverlay" or "MountOverlayCore"))
            {
                Prefix(mountMethod, nameof(MockVoid));
            }
            Prefix(AccessTools.Method(typeof(SkinService).Assembly.GetType("STS2SkinChanger.Core.SkinConfig", true)!, "Save"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.RefreshSessionRuntimeProviders)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.Begin)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(RemoteRoomSceneLease), nameof(RemoteRoomSceneLease.RestoreCanonicalSceneFilePathIfNeeded)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginRuntimeResourceScope)), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BeginCharacterRuntimeResourceScope)), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(SkinService), "BeginRuntimeResourceScopeCore"), nameof(MockNoOpDisposable));
            Prefix(AccessTools.Method(typeof(SkinService), nameof(SkinService.BindModCharacterSkins)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ResolveVariantCombatPath"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(SkinService), "TryApplyModCharacterVisualPostfix"), nameof(MockFalseResult));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "HasCustomVisualsPath"), nameof(MockFalseResult));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ReplaceCreatedVisuals"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), "ApplySelectedProviderVisualPostfix"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ContextualSkinControls), nameof(ContextualSkinControls.RefreshMultiplayerPlayerIcons)), nameof(MockRefreshIcons));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.RestoreUnselectedNodeReadyBehaviors)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviors)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ManagedSkinModLoader), nameof(ManagedSkinModLoader.ReplaySelectedRoomReadyBehaviorForTarget)), nameof(MockEmptyReplay));
            Prefix(AccessTools.Method(typeof(TomJerryOstyCompat), nameof(TomJerryOstyCompat.TryIsolateOutgoingShopActor)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(TomJerryOstyCompat), nameof(TomJerryOstyCompat.CleanupRestSiteSlotActors)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(TomJerryOstyCompat), nameof(TomJerryOstyCompat.DeduplicateRestSiteRoom)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(RoomPlayerAppearance), "FindFakeMerchantRoomForNode"), nameof(MockFindFakeMerchantRoom));
            Prefix(AccessTools.Method(typeof(LjhcxSkinCompat), "RefreshMerchantRoomVisual"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(LjhcxSkinCompat), "RefreshFakeMerchantVisual"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(ManagedSlotVisibilityBridge), nameof(ManagedSlotVisibilityBridge.BindPlayerScene)), nameof(MockVoid));

            Prefix(AccessTools.Method(typeof(ModThemeRuntime), nameof(ModThemeRuntime.Bind)), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceScreen), "ResizePanelToContent"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceScreen), "ClearHotkeyTarget"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceRuntime), "GetCurrentCreature"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterAppearanceScreen), "RefreshDragHint"), nameof(MockVoid));
            Prefix(AccessTools.Method(typeof(CharacterDragSurface), nameof(CharacterDragSurface.TryGetNode2DTargetRect)), nameof(MockTryGetNode2DRect));
            Prefix(AccessTools.Method(typeof(CharacterDragSurface), nameof(CharacterDragSurface.TryGetCanvasRect)), nameof(MockTryGetCanvasRect));
        }

        private static bool MockModLog(string __0) { _current?.LoggedMessages.Add(__0); return false; }
        private static bool MockVoid() => false;
        private sealed class NoOpDisposable : IDisposable { public static readonly NoOpDisposable Instance = new(); public void Dispose() { } }
        private static bool MockNoOpDisposable(ref IDisposable? __result) { __result = NoOpDisposable.Instance; return false; }
        private static bool MockTrueResult(ref bool __result) { __result = true; return false; }
        private static bool MockFalseResult(ref bool __result) { __result = false; return false; }
        private static bool MockNullResult(ref object? __result) { __result = null; return false; }
        private static bool MockIsInstanceValidTrue(GodotObject __0, ref bool __result) { __result = __0 != null; return false; }
        private static bool MockGetInstanceId(GodotObject __instance, ref ulong __result) { __result = (ulong)(uint)RuntimeHelpers.GetHashCode(__instance); return false; }
        private static bool MockGetMeta(Variant __1, ref Variant __result) { __result = __1; return false; }
        private static bool MockCanvasVisibleInTree(CanvasItem __instance, ref bool __result)
        {
            __result = __instance != null && (!_current!._canvas.TryGetValue(__instance, out var c) || c.Visible);
            return false;
        }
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
                list.Insert(Math.Clamp(__1, 0, list.Count), __0);
            return false;
        }
        private static bool MockGetIndex(Node __instance, ref int __result)
        {
            var h = _current!;
            __result = h._parents.TryGetValue(__instance, out var p) && p != null && h._children.TryGetValue(p, out var list)
                ? list.IndexOf(__instance) : -1;
            return false;
        }
        private static bool MockGetChildren(Node __instance, ref Godot.Collections.Array<Node> __result)
        {
            var arr = (Godot.Collections.Array<Node>)RuntimeHelpers.GetUninitializedObject(typeof(Godot.Collections.Array<Node>));
            GC.SuppressFinalize(arr);
            var list = _current!._children.TryGetValue(__instance, out var existing) ? existing.ToList() : [];
            _current._childArrays.AddOrUpdate(arr, list);
            __result = arr;
            return false;
        }
        private static bool MockArrayGetEnumerator(Godot.Collections.Array<Node> __instance, ref IEnumerator<Node> __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list)) { __result = list.GetEnumerator(); return false; }
            return true;
        }
        private static bool MockArrayGetEnumeratorNonGeneric(Godot.Collections.Array<Node> __instance, ref IEnumerator __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list)) { __result = list.GetEnumerator(); return false; }
            return true;
        }
        private static bool MockArrayGetCount(Godot.Collections.Array<Node> __instance, ref int __result)
        {
            if (_current != null && _current._childArrays.TryGetValue(__instance, out var list)) { __result = list.Count; return false; }
            return true;
        }
        private static bool MockGetName(Node __instance, ref StringName __result)
        {
            var sn = Bare<StringName>();
            _current!._stringNames.AddOrUpdate(sn, _current._names.GetValueOrDefault(__instance, string.Empty));
            __result = sn;
            return false;
        }
        private static bool MockSetName(Node __instance, StringName __0)
        {
            _current!._names[__instance] = _current._stringNames.TryGetValue(__0, out var s) ? s : string.Empty;
            return false;
        }
        private static (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel) GetCanvas(Node n) =>
            _current!._canvas.GetValueOrDefault(n, (Vector2.Zero, Vector2.One, true, Colors.White, Colors.White, 0, true));
        private static void SetCanvas(Node n, (Vector2 Pos, Vector2 Scale, bool Visible, Color Modulate, Color SelfModulate, int ZIndex, bool ZRel) v) =>
            _current!._canvas[n] = v;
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
            __result = _current!._controls.TryGetValue(__instance, out var c) ? c.Size : new Vector2(100f, 100f);
            return false;
        }
        private static bool MockGetAnchorLeft(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).AnchorLeft; return false; }
        private static bool MockSetAnchorLeft(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.AnchorLeft = __0; _current._controls[__instance] = c; return false; }
        private static bool MockGetAnchorRight(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).AnchorRight; return false; }
        private static bool MockSetAnchorRight(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.AnchorRight = __0; _current._controls[__instance] = c; return false; }
        private static bool MockGetAnchorTop(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).AnchorTop; return false; }
        private static bool MockSetAnchorTop(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.AnchorTop = __0; _current._controls[__instance] = c; return false; }
        private static bool MockGetAnchorBottom(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).AnchorBottom; return false; }
        private static bool MockSetAnchorBottom(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.AnchorBottom = __0; _current._controls[__instance] = c; return false; }
        private static bool MockGetOffsetLeft(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).OffsetLeft; return false; }
        private static bool MockSetOffsetLeft(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.OffsetLeft = __0; _current._controls[__instance] = c; return false; }
        private static bool MockGetOffsetRight(Control __instance, ref float __result) { __result = _current!._controls.GetValueOrDefault(__instance).OffsetRight; return false; }
        private static bool MockSetOffsetRight(Control __instance, float __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.OffsetRight = __0; _current._controls[__instance] = c; return false; }
        private static bool MockSetGrowVertical(Control __instance, Control.GrowDirection __0) { var c = _current!._controls.GetValueOrDefault(__instance); c.GrowVertical = __0; _current._controls[__instance] = c; return false; }

        private static bool MockGetRangeValue(Godot.Range __instance, ref double __result) { __result = _current!._rangeValues.GetValueOrDefault(__instance, 0.0); return false; }
        private static bool MockSetRangeValue(Godot.Range __instance, double __0) { _current!._rangeValues[__instance] = __0; return false; }
        private static bool MockGetSliderEditable(Godot.Slider __instance, ref bool __result) { __result = _current!._editableControls.GetValueOrDefault(__instance, true); return false; }
        private static bool MockSetSliderEditable(Godot.Slider __instance, bool __0) { _current!._editableControls[__instance] = __0; return false; }
        private static bool MockGetSpinEditable(SpinBox __instance, ref bool __result) { __result = _current!._editableControls.GetValueOrDefault(__instance, true); return false; }
        private static bool MockSetSpinEditable(SpinBox __instance, bool __0) { _current!._editableControls[__instance] = __0; return false; }
        private static bool MockGetButtonDisabled(BaseButton __instance, ref bool __result) { __result = _current!._disabledButtons.GetValueOrDefault(__instance, false); return false; }
        private static bool MockSetButtonDisabled(BaseButton __instance, bool __0) { _current!._disabledButtons[__instance] = __0; return false; }
        private static bool MockGetButtonPressed(BaseButton __instance, ref bool __result) { __result = _current!._pressedButtons.GetValueOrDefault(__instance, true); return false; }
        private static bool MockSetButtonPressed(BaseButton __instance, bool __0) { _current!._pressedButtons[__instance] = __0; return false; }
        private static bool MockGetLabelText(Label __instance, ref string __result) { __result = _current!._labelText.GetValueOrDefault(__instance, string.Empty); return false; }
        private static bool MockSetLabelText(Label __instance, string __0) { _current!._labelText[__instance] = __0 ?? string.Empty; return false; }

        private static bool MockStringNameCtor(StringName __instance, string __0) { _current!._stringNames.AddOrUpdate(__instance, __0); return false; }
        private static bool MockStringNameImplicit(string __0, ref StringName __result)
        {
            var sn = Bare<StringName>();
            _current!._stringNames.AddOrUpdate(sn, __0);
            __result = sn;
            return false;
        }
        private static bool MockStringNameToString(StringName __instance, ref string __result)
        {
            __result = _current!._stringNames.TryGetValue(__instance, out var s) ? s : string.Empty;
            return false;
        }
        private static bool MockNodePathCtor(NodePath __instance, string __0) { _current!._nodePaths.AddOrUpdate(__instance, __0); return false; }
        private static bool MockNodePathImplicit(string __0, ref NodePath __result)
        {
            var np = Bare<NodePath>();
            _current!._nodePaths.AddOrUpdate(np, __0);
            __result = np;
            return false;
        }

        private static bool MockGetBounds(Node __instance, ref Control __result)
        {
            __result = _current!._bounds.TryGetValue(__instance, out var c) ? c : Bare<Control>();
            return false;
        }
        private static bool MockGetRestSitePlayer(NRestSiteCharacter __instance, ref Player? __result)
        {
            __result = _current!._restPlayers.TryGetValue(__instance, out var p) ? p : null;
            return false;
        }
        private static bool MockRestSiteCreate(Player __0, int __1, ref NRestSiteCharacter __result)
        {
            var q = _current!.PendingRestSiteCreations.GetValueOrDefault(__0.NetId);
            var created = q is { Count: > 0 } ? q.Dequeue() : _current.NewRestSiteVisual($"RestReplacement_{__0.NetId}", __0);
            _current.RestSiteCharacterMap[__0.NetId] = created;
            __result = created;
            return false;
        }
        private static bool MockRestSiteGetCharacterForPlayer(NRestSiteRoom __instance, Player __0, ref NRestSiteCharacter? __result)
        {
            __result = __0 != null && _current!.RestSiteCharacterMap.TryGetValue(__0.NetId, out var c) ? c : null;
            return false;
        }

        private static bool MockRunInstance(ref NRun? __result) { __result = _current?.ActiveRun; return false; }
        private static bool MockMerchantRoomInstance(ref NMerchantRoom? __result) { __result = _current?.ActiveMerchantRoom; return false; }
        private static bool MockRestSiteRoomInstance(ref NRestSiteRoom? __result) { __result = _current?.ActiveRestSiteRoom; return false; }
        private static bool MockEventRoomInstance(ref NEventRoom? __result) { __result = _current?.ActiveEventRoom; return false; }
        private static bool MockCustomEventNode(ref ICustomEventNode? __result) { __result = _current?.ActiveCustomEventRoom; return false; }

        private static bool MockLocalGetMeRunState(IRunState __0, ref Player? __result)
        {
            __result = __0?.Players.FirstOrDefault(p => p.NetId == _current!.LocalNetId);
            return false;
        }
        private static bool MockLocFormattedText(LocString __instance, ref string __result)
        {
            var entry = AccessTools.Field(typeof(LocString), "_locEntryKey")?.GetValue(__instance) as string;
            __result = string.IsNullOrWhiteSpace(entry) ? "Ironclad" : entry;
            return false;
        }
        private static bool MockGetLocalPlayer(ref Player? __result)
        {
            var runState = AccessTools.Field(typeof(NRun), "_state")?.GetValue(_current?.ActiveRun) as IRunState;
            __result = runState?.Players.FirstOrDefault(p => p.NetId == _current!.LocalNetId);
            return false;
        }
        private static bool MockCreateVisuals(ref NCreatureVisuals __result)
        {
            __result = _current!.PendingCreatureVisualsInstantiations.Count > 0
                ? _current.PendingCreatureVisualsInstantiations.Dequeue()
                : _current.NewCreatureVisual("CreatedFakeVisual");
            return false;
        }
        private static bool MockPreloadCache(ref AssetCache __result) { __result = Bare<AssetCache>(); return false; }
        private static bool MockAssetGetScene(ref PackedScene? __result) { __result = null; return false; }
        private static bool MockInstantiateShopVisual(ref NMerchantCharacter __result)
        {
            __result = _current!.PendingShopVisualInstantiations.Count > 0
                ? _current.PendingShopVisualInstantiations.Dequeue()
                : _current.NewShopVisual("ShopReplacement");
            return false;
        }
        private static bool MockRefreshIcons(ulong __0, ref bool __result)
        {
            _current!.RefreshedIconNetIds.Add(__0);
            __result = true;
            return false;
        }
        private static bool MockEmptyReplay(ref IReadOnlyList<(string ProviderId, IReadOnlyList<Node> AddedRoots)> __result)
        {
            __result = Array.Empty<(string ProviderId, IReadOnlyList<Node> AddedRoots)>();
            return false;
        }
        private static bool MockFindFakeMerchantRoom(ref NFakeMerchant? __result)
        {
            __result = _current?.ActiveCustomEventRoom;
            return false;
        }
        private static bool MockTryGetNode2DRect(Node2D __0, Rect2 __1, out Rect2 rect, ref bool __result)
        {
            rect = new Rect2(new Vector2(200f, 300f), new Vector2(180f, 320f));
            __result = __0 != null;
            return false;
        }
        private static bool MockTryGetCanvasRect(CanvasItem __0, float __1, out Rect2 rect, ref bool __result)
        {
            rect = new Rect2(new Vector2(220f, 320f), new Vector2(140f, 200f));
            __result = __0 != null;
            return false;
        }
    }

    private static Player MakeCustomThirdPartyPlayer(ulong netId, string entry)
    {
        var customType = typeof(AnimatorPatchDiscoveryTests).GetNestedType("AnimatorFixtureCharacter", BindingFlags.NonPublic)!;
        var ch = (CharacterModel)RuntimeHelpers.GetUninitializedObject(customType);
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(ch, new ModelId("CHARACTER", entry));
        var player = Harness.Bare<Player>();
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, ch);
        return player;
    }

    private class StubHostNetService : DispatchProxy
    {
        public ulong FixedNetId = 1001UL;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null) return null;
            return targetMethod.Name switch
            {
                "get_NetId" => FixedNetId,
                "get_Type" => NetGameType.Host,
                "get_IsConnected" => true,
                "get_Platform" => MegaCrit.Sts2.Core.Platform.PlatformType.Steam,
                _ => targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null
            };
        }
    }

    private class StubRunState : DispatchProxy
    {
        public IReadOnlyList<Player> FixedPlayers = Array.Empty<Player>();
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null) return null;
            if (targetMethod.Name == "get_Players") return FixedPlayers;
            return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
        }
    }

    public static void Run()
    {
        var sync = typeof(MultiplayerSkinSync);
        var service = typeof(SkinService);
        var screenType = typeof(CharacterAppearanceScreen);
        var configProp = AccessTools.Property(service, "Config")!;
        var catalogProp = AccessTools.Property(service, "Catalog")!;
        var configLoadedField = AccessTools.Field(service, "_configLoaded")!;

        var oldConfig = configProp.GetValue(null);
        var oldCatalog = catalogProp.GetValue(null);
        var oldConfigLoaded = configLoadedField.GetValue(null);
        var syncFieldNames = new[]
        {
            "_netService", "_inRun", "_hasActiveRunAppearanceState",
            "_activeRunIdentity", "_activeLocalPlayerId", "_activeRecordPath",
            "_suspendedRunIdentity", "_suspendedLocalPlayerId", "_activeRunEnded",
            "_pendingSavedRun", "_runtimeProvidersDirty", "_appearanceRetryCooldown"
        };
        var oldSyncFields = syncFieldNames.ToDictionary(n => n, n => AccessTools.Field(sync, n)!.GetValue(null));
        var oldPlayersResolver = MultiplayerSkinSync.ActiveRunPlayersResolverForTests;
        var oldRecordPathResolver = MultiplayerRunAppearanceStore.RecordPathResolverForTests;
        var oldLoadRunNetResolver = MultiplayerSkinSync.LoadRunNetServiceResolverForTests;
        var oldTeammateNameResolver = MultiplayerSkinSync.TeammateDisplayNameResolverForTests;

        var baseline = (IDictionary)AccessTools.Field(sync, "BaselineSelections")!.GetValue(null)!;
        var oldBaseline = baseline.Cast<DictionaryEntry>().ToArray();
        var suspendedBaseline = (IDictionary)AccessTools.Field(sync, "SuspendedBaselineSelections")!.GetValue(null)!;
        var oldSuspendedBaseline = suspendedBaseline.Cast<DictionaryEntry>().ToArray();
        var snapshots = (IDictionary)AccessTools.Field(sync, "TeammateBodySnapshots")!.GetValue(null)!;
        var oldSnapshots = snapshots.Cast<DictionaryEntry>().ToArray();
        var suspendedSnapshots = (IDictionary)AccessTools.Field(sync, "SuspendedTeammateBodySnapshots")!.GetValue(null)!;
        var oldSuspendedSnapshots = suspendedSnapshots.Cast<DictionaryEntry>().ToArray();
        var manual = (IDictionary)AccessTools.Field(sync, "ManualSelections")!.GetValue(null)!;
        var oldManual = manual.Cast<DictionaryEntry>().ToArray();
        var suspendedManual = (IDictionary)AccessTools.Field(sync, "SuspendedManualSelections")!.GetValue(null)!;
        var oldSuspendedManual = suspendedManual.Cast<DictionaryEntry>().ToArray();
        var sessionChars = (IDictionary)AccessTools.Field(sync, "SessionPlayerCharacters")!.GetValue(null)!;
        var oldSessionChars = sessionChars.Cast<DictionaryEntry>().ToArray();
        var selectionVersions = (IDictionary)AccessTools.Field(sync, "SelectionVersions")!.GetValue(null)!;
        var oldSelectionVersions = selectionVersions.Cast<DictionaryEntry>().ToArray();
        var localFallbackTransforms = (IDictionary)AccessTools.Field(sync, "LocalFallbackTransforms")!.GetValue(null)!;
        var oldLocalFallbackTransforms = localFallbackTransforms.Cast<DictionaryEntry>().ToArray();
        var pendingRefreshes = (HashSet<ulong>)AccessTools.Field(sync, "PendingRefreshes")!.GetValue(null)!;
        var oldPendingRefreshes = pendingRefreshes.ToArray();
        var pendingIcons = (HashSet<ulong>)AccessTools.Field(sync, "PendingIconRefreshes")!.GetValue(null)!;
        var oldPendingIcons = pendingIcons.ToArray();
        var pendingParts = (IDictionary)AccessTools.Field(sync, "PendingRefreshParts")!.GetValue(null)!;
        var oldPendingParts = pendingParts.Cast<DictionaryEntry>().ToArray();

        var root = Path.Combine(Path.GetTempPath(), "sc-noncombat-teammate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            using var catalog = BuildCatalog(root);
            configProp.SetValue(null, new SkinConfig());
            catalogProp.SetValue(null, catalog);
            configLoadedField.SetValue(null, true);

            // 1-6: Non-combat merchant / rest site / fake merchant teammate switching, pairing failures, transform guard, rebind, titles, persistence.
            VerifyNonCombatRoomsAndPersistence(root, catalog);

            // 7: Log convergence tests (D).
            VerifyLogConvergence(catalog);

            Console.WriteLine("NonCombatTeammateSkinAndLogConvergenceTests passed (merchant, rest site, fake merchant, trusted pairing, transform lock, rebind, persistence, and log convergence).");
        }
        finally
        {
            MultiplayerSkinSync.ActiveRunPlayersResolverForTests = oldPlayersResolver;
            MultiplayerRunAppearanceStore.RecordPathResolverForTests = oldRecordPathResolver;
            MultiplayerSkinSync.LoadRunNetServiceResolverForTests = oldLoadRunNetResolver;
            MultiplayerSkinSync.TeammateDisplayNameResolverForTests = oldTeammateNameResolver;
            RestoreDictionary(baseline, oldBaseline);
            RestoreDictionary(suspendedBaseline, oldSuspendedBaseline);
            RestoreDictionary(snapshots, oldSnapshots);
            RestoreDictionary(suspendedSnapshots, oldSuspendedSnapshots);
            RestoreDictionary(manual, oldManual);
            RestoreDictionary(suspendedManual, oldSuspendedManual);
            RestoreDictionary(sessionChars, oldSessionChars);
            RestoreDictionary(selectionVersions, oldSelectionVersions);
            RestoreDictionary(localFallbackTransforms, oldLocalFallbackTransforms);
            pendingRefreshes.Clear();
            foreach (var p in oldPendingRefreshes) pendingRefreshes.Add(p);
            pendingIcons.Clear();
            foreach (var p in oldPendingIcons) pendingIcons.Add(p);
            RestoreDictionary(pendingParts, oldPendingParts);

            foreach (var kv in oldSyncFields)
            {
                AccessTools.Field(sync, kv.Key)!.SetValue(null, kv.Value);
            }

            configProp.SetValue(null, oldConfig);
            catalogProp.SetValue(null, oldCatalog);
            configLoadedField.SetValue(null, oldConfigLoaded);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static SkinCatalog BuildCatalog(string root)
    {
        var gamePack = Path.Combine(root, "nc_game.pck");
        PckArchive.Write(gamePack, new Dictionary<string, byte[]>
        {
            ["res://scenes/creature_visuals/ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/creature_visuals/silent.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_ironclad.tscn"] = "[gd_scene]\n"u8.ToArray(),
            ["res://scenes/screens/char_select/char_select_bg_silent.tscn"] = "[gd_scene]\n"u8.ToArray()
        });

        string WritePack(string id, params string[] files)
        {
            var dir = Path.Combine(root, id);
            Directory.CreateDirectory(dir);
            var pck = Path.Combine(dir, id + ".pck");
            PckArchive.Write(pck, files.ToDictionary(f => f, _ => "[gd_scene]\n"u8.ToArray()));
            return pck;
        }

        var pckSuccubus = WritePack(SuccubusProviderId, "res://scenes/creature_visuals/ironclad.tscn");
        var pckSolovey = WritePack(SoloveyProviderId, "res://scenes/creature_visuals/ironclad.tscn");
        var pckMulti = WritePack(MultiHeroProviderId, "res://scenes/creature_visuals/ironclad.tscn", "res://scenes/creature_visuals/silent.tscn");
        var pckThird = WritePack(ThirdIroncladProviderId, "res://scenes/creature_visuals/ironclad.tscn");

        var catalog = SkinCatalog.Build(gamePack, [
            new SkinModDescriptor(SuccubusProviderId, SuccubusProviderId, pckSuccubus, false, Path.GetDirectoryName(pckSuccubus)!, false),
            new SkinModDescriptor(SoloveyProviderId, SoloveyProviderId, pckSolovey, false, Path.GetDirectoryName(pckSolovey)!, false),
            new SkinModDescriptor(MultiHeroProviderId, MultiHeroProviderId, pckMulti, false, Path.GetDirectoryName(pckMulti)!, false),
            new SkinModDescriptor(ThirdIroncladProviderId, ThirdIroncladProviderId, pckThird, false, Path.GetDirectoryName(pckThird)!, false)
        ]);

        var fullMap = (Dictionary<string, IReadOnlyList<string>>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviderGroups")!.GetValue(catalog)!;
        var fullSet = (HashSet<string>)AccessTools.Field(typeof(SkinCatalog), "_fullRuntimeProviders")!.GetValue(catalog)!;
        fullMap[SuccubusProviderId] = ["ironclad"];
        fullSet.Add(SuccubusProviderId);
        fullMap[MultiHeroProviderId] = ["ironclad", "silent"];
        fullSet.Add(MultiHeroProviderId);
        return catalog;
    }

    private static Player MakePlayer<TChar>(ulong netId, string entry, string? creatureName = null) where TChar : CharacterModel
    {
        var model = Harness.Bare<TChar>();
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField")!.SetValue(model, new ModelId(typeof(TChar).Name.ToUpperInvariant(), entry));
        var player = Harness.Bare<Player>();
        AccessTools.Field(typeof(Player), "<NetId>k__BackingField")!.SetValue(player, netId);
        AccessTools.Field(typeof(Player), "<Character>k__BackingField")!.SetValue(player, model);
        var creature = Harness.Bare<Creature>();
        AccessTools.Field(typeof(Creature), "<Player>k__BackingField")!.SetValue(creature, player);
        if (creatureName != null)
        {
            AccessTools.Field(typeof(Creature), "_name")?.SetValue(creature, creatureName);
        }
        AccessTools.Field(typeof(Player), "<Creature>k__BackingField")!.SetValue(player, creature);
        return player;
    }

    private static void VerifyNonCombatRoomsAndPersistence(string root, SkinCatalog catalog)
    {
        using var h = new Harness();
        var config = SkinService.Config;
        config.Selections["ironclad"] = SuccubusProviderId;
        config.Selections["silent"] = SkinCatalog.BaseOptionId;

        var hostNet = DispatchProxy.Create<INetHostGameService, StubHostNetService>();
        ((StubHostNetService)(object)hostNet).FixedNetId = 1001UL;

        var localA = MakePlayer<Ironclad>(1001UL, "IRONCLAD");
        var mateB = MakePlayer<Ironclad>(2002UL, "IRONCLAD");
        var customC = MakeCustomThirdPartyPlayer(3003UL, "CUSTOM");
        IReadOnlyList<Player> roster = [localA, mateB];

        var runState = Harness.Bare<RunState>();
        var runPlayers = new List<Player> { localA, mateB };
        AccessTools.Field(typeof(RunState), "_players")!.SetValue(runState, runPlayers);
        var restRunState = DispatchProxy.Create<IRunState, StubRunState>();
        ((StubRunState)(object)restRunState).FixedPlayers = roster;
        var run = Harness.Bare<NRun>();
        AccessTools.Field(typeof(NRun), "_state")!.SetValue(run, runState);
        h.ActiveRun = run;

        var seatRecordPath = Path.Combine(root, "seat-1001.json");
        MultiplayerRunAppearanceStore.RecordPathResolverForTests = id =>
            id == 1001UL ? seatRecordPath : Path.Combine(root, $"seat-{id}.json");
        MultiplayerSkinSync.ActiveRunPlayersResolverForTests = () => roster.Select(p => (p.NetId, (CharacterModel)p.Character)).ToArray();
        MultiplayerSkinSync.LoadRunNetServiceResolverForTests = () => hostNet;
        MultiplayerSkinSync.TeammateDisplayNameResolverForTests = p => p.NetId == 2002UL ? "Mate2002" : null;

        const string runIdentity = "noncombat-teammate-run-v1";
        MultiplayerSkinSync.OnMultiplayerRunStarting(
            runIdentity,
            hostNet,
            [(localA.NetId, localA.Character), (mateB.NetId, mateB.Character)],
            isSavedRun: false);

        var manual = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "ManualSelections")!.GetValue(null)!;
        var localFallbackTransforms = (IDictionary)AccessTools.Field(typeof(MultiplayerSkinSync), "LocalFallbackTransforms")!.GetValue(null)!;
        var pendingRefreshes = (HashSet<ulong>)AccessTools.Field(typeof(MultiplayerSkinSync), "PendingRefreshes")!.GetValue(null)!;
        var pendingIcons = (HashSet<ulong>)AccessTools.Field(typeof(MultiplayerSkinSync), "PendingIconRefreshes")!.GetValue(null)!;

        // Clear model titles fallback: make Character.Title return non-null LocString in tests if needed via GetFormattedText
        var titleCompareLocal = CharacterAppearanceScreen.FormatNonCombatPlayerTitle(localA, isShopTarget: true);
        var titleCompareMateNamed = CharacterAppearanceScreen.FormatNonCombatPlayerTitle(mateB, isShopTarget: true, resolvedTeammateName: "CloudMate");
        var titleCompareMateFallback = CharacterAppearanceScreen.FormatNonCombatPlayerTitle(mateB, isShopTarget: false, resolvedTeammateName: titleCompareLocal);
        Require(titleCompareLocal != titleCompareMateNamed &&
                titleCompareMateNamed.Contains("CloudMate", StringComparison.Ordinal) &&
                titleCompareMateFallback.Contains($"队友 #{mateB.NetId}", StringComparison.Ordinal),
            $"双同职业下队友标题必须能与本机区分（有昵称显示昵称，无昵称/同名回退 #NetId）；local='{titleCompareLocal}', named='{titleCompareMateNamed}', fallback='{titleCompareMateFallback}'。");

        // --- A.1 Regular Merchant room (NMerchantRoom) ---
        var merchantRoomType = typeof(NMerchantRoom).IsAbstract
            ? typeof(NMerchantRoom).Assembly.GetTypes()
                .FirstOrDefault(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t) && t.Name != "NBlitzMerchantRoom")
              ?? typeof(NMerchantRoom).Assembly.GetTypes()
                .First(t => !t.IsAbstract && typeof(NMerchantRoom).IsAssignableFrom(t))
            : typeof(NMerchantRoom);
        var merchantRoom = (NMerchantRoom)RuntimeHelpers.GetUninitializedObject(merchantRoomType);
        GC.SuppressFinalize(merchantRoom);
        var shopParent = Harness.Bare<Node>();
        var shopVisualA = h.NewShopVisual("ShopA");
        var shopVisualB = h.NewShopVisual("ShopB");
        var shopReplacementB = h.NewShopVisual("ShopReplacementB");
        h.AddChildDirect(shopParent, shopVisualA);
        h.AddChildDirect(shopParent, shopVisualB);
        var shopVisuals = new List<NMerchantCharacter> { shopVisualA, shopVisualB };
        var shopPlayers = new List<Player> { localA, mateB };
        AccessTools.Field(typeof(NMerchantRoom), "_playerVisuals")!.SetValue(merchantRoom, shopVisuals);
        AccessTools.Field(typeof(NMerchantRoom), "_players")!.SetValue(merchantRoom, shopPlayers);
        h.ActiveMerchantRoom = merchantRoom;

        var enumeratedShop = MerchantRuntimeAppearance.EnumerateSelectablePlayerVisuals(localA).ToArray();
        Require(enumeratedShop.Length == 2 &&
                ReferenceEquals(enumeratedShop[0].Player, localA) && ReferenceEquals(enumeratedShop[0].Visual, shopVisualA) &&
                ReferenceEquals(enumeratedShop[1].Player, mateB) && ReferenceEquals(enumeratedShop[1].Visual, shopVisualB),
            $"真商店可信配对下应枚举本机+队友 2 个可选目标，实际={enumeratedShop.Length}。");

        // Set non-zero local shop transform to verify teammate selection/transform controls NEVER touch local transform.
        var initialLocalTransform = new CharacterCombatTransform(1.25f, 42f, -18f);
        MerchantRuntimeAppearance.SetLocalPlayerTransform("ironclad", initialLocalTransform, save: false);

        var screen = h.CreateAppearanceScreen(localA);
        var selectMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "SelectShopPlayerTarget")!;
        var requestMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "RequestSkinSelection")!;
        var onTransformChangedMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "OnTransformChanged")!;
        var resetTransformMethod = AccessTools.Method(typeof(CharacterAppearanceScreen), "ResetModelTransform")!;
        var dragSurface = (CharacterDragSurface)AccessTools.Field(typeof(CharacterAppearanceScreen), "_dragSurface")!.GetValue(screen)!;
        var modelResetButton = (Button)AccessTools.Field(typeof(CharacterAppearanceScreen), "_modelResetButton")!.GetValue(screen)!;
        var scaleSlider = (HSlider)AccessTools.Field(typeof(CharacterAppearanceScreen), "_scaleSlider")!.GetValue(screen)!;

        Require(selectMethod.Invoke(screen, [shopVisualB, new Vector2(400f, 300f), mateB]) is true,
            "应能选中真商店队友目标。");
        Require(AccessTools.Field(typeof(CharacterAppearanceScreen), "_canEditTransform")!.GetValue(screen) is false &&
                !dragSurface.DragEnabled &&
                !scaleSlider.Editable &&
                modelResetButton.Disabled &&
                dragSurface.HitTest(new Vector2(260f, 360f)) == CharacterAppearanceDragTarget.None,
            "选中真商店队友时必须禁用位置/缩放控件与画布拖拽。");

        // Attempt to change/reset transform while teammate is selected -> local transform must stay untouched.
        scaleSlider.Value = 0.77;
        onTransformChangedMethod.Invoke(screen, [true]);
        resetTransformMethod.Invoke(screen, null);
        Require(MerchantRuntimeAppearance.GetLocalPlayerTransform("ironclad") == initialLocalTransform,
            "队友目标下触发变换/重置绝不能改写本机商店偏移或缩放。");

        h.PendingShopVisualInstantiations.Enqueue(shopReplacementB);
        h.RefreshedIconNetIds.Clear();
        requestMethod.Invoke(screen, [SoloveyProviderId]);

        Require(manual.Contains((mateB.NetId, "IRONCLAD")) &&
                Equals(manual[(mateB.NetId, "IRONCLAD")], ("ironclad", SoloveyProviderId)) &&
                ReferenceEquals(shopVisuals[0], shopVisualA) &&
                ReferenceEquals(shopVisuals[1], shopReplacementB) &&
                !ReferenceEquals(shopVisuals[1], shopVisualB),
            "真商店选中队友换肤后必须写入 ManualSelections 并仅刷新队友 PlayerVisuals[1]，本机 PlayerVisuals[0] 不变。");
        Require(ReferenceEquals(
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetShopPlayerVisual")!.GetValue(screen),
                    shopReplacementB),
            "真商店队友热刷后，面板目标引用必须自动重绑到替换后的新节点。");
        Require(h.RefreshedIconNetIds.SequenceEqual([mateB.NetId]),
            "真商店给队友换肤后应只刷新队友头像。");

        // Local merchant target preserves transform editing.
        Require(selectMethod.Invoke(screen, [shopVisualA, new Vector2(200f, 300f), localA]) is true &&
                AccessTools.Field(typeof(CharacterAppearanceScreen), "_canEditTransform")!.GetValue(screen) is true &&
                dragSurface.DragEnabled &&
                scaleSlider.Editable,
            "真商店选中本机目标必须保持可编辑变换与拖拽的既有行为。");

        // Pairing failures & custom character room fallback -> only local target remains, TryRefreshPlayer rejects.
        Require(selectMethod.Invoke(screen, [shopReplacementB, new Vector2(400f, 300f), mateB]) is true,
            "重新选中真商店队友目标应成功。");
        shopPlayers.Clear();
        shopPlayers.AddRange([localA, mateB, customC]); // unequal count
        Require(MerchantRuntimeAppearance.EnumerateSelectablePlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
            "真商店双表不等长时只能保留本机目标。");
        Require(!MerchantRuntimeAppearance.TryRefreshPlayer(mateB, out _),
            "真商店配对不可信时 TryRefreshPlayer 对队友必须拒绝。");
        Require(!screen.TryRebindNonCombatTargetVisual(exitOnMissing: true) &&
                AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionMode")!.GetValue(screen) is true &&
                AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetNonCombatPlayer")!.GetValue(screen) == null &&
                AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetShopPlayerVisual")!.GetValue(screen) == null &&
                !((PanelContainer)AccessTools.Field(typeof(CharacterAppearanceScreen), "_panel")!.GetValue(screen)!).Visible,
            "目标节点配对失效时，TryRebindNonCombatTargetVisual 必须退出编辑态并清空面板引用。");

        // Duplicate NetId & 3-player mixed custom character checks
        shopPlayers.Clear();
        shopPlayers.AddRange([mateB, mateB]);
        Require(MerchantRuntimeAppearance.EnumerateSelectablePlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
            "真商店存在重复 NetId 时只能保留本机目标。");

        var shopVisualC = h.NewShopVisual("ShopC");
        var shopReplacementMixedB = h.NewShopVisual("ShopReplacementMixedB");
        h.AddChildDirect(shopParent, shopVisualC);
        shopPlayers.Clear();
        shopPlayers.AddRange([localA, mateB, customC]);
        shopVisuals.Clear();
        shopVisuals.AddRange([shopVisualA, shopReplacementB, shopVisualC]);
        runPlayers.Add(customC);
        try
        {
            Require(MerchantRuntimeAppearance.EnumerateSelectablePlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
                "三人混合自定义角色局中，真商店枚举只能保留本机目标。");
            Require(!MerchantRuntimeAppearance.TryResolveTrustedPlayerVisual(merchantRoom, mateB, out _, out _),
                "三人混合自定义角色局中，面板重绑解析不得暴露队友目标。");

            Require(selectMethod.Invoke(screen, [shopReplacementB, new Vector2(400f, 300f), mateB]) is true,
                "三人混合局检查重绑前应可先构造选中 mateB 的面板状态。");
            Require(!screen.TryRebindNonCombatTargetVisual(exitOnMissing: true) &&
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_selectionMode")!.GetValue(screen) is true &&
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetNonCombatPlayer")!.GetValue(screen) == null &&
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetShopPlayerVisual")!.GetValue(screen) == null,
                "三人混合自定义角色局中，TryRebindNonCombatTargetVisual 必须拒绝并退出编辑态。");

            h.PendingShopVisualInstantiations.Enqueue(shopReplacementMixedB);
            var mixedRefreshStatus = CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(mateB.NetId);
            Require(mixedRefreshStatus == PlayerRoomRefreshStatus.Succeeded &&
                    ReferenceEquals(shopVisuals[0], shopVisualA) &&
                    ReferenceEquals(shopVisuals[1], shopReplacementMixedB) &&
                    ReferenceEquals(shopVisuals[2], shopVisualC),
                $"三人混合自定义角色局中，已有原版职业队友手选仍须可经非战斗刷新入口替换 shopVisuals[1] 且不动本机与自定义角色；status={mixedRefreshStatus}。");

            Require(CharacterAppearanceRuntime.RefreshNonCombatPlayerAppearanceWithStatus(customC.NetId) == PlayerRoomRefreshStatus.NotApplicable &&
                    !MerchantRuntimeAppearance.TryRefreshPlayer(customC, out _) &&
                    ReferenceEquals(shopVisuals[2], shopVisualC),
                "三人混合局中对自定义角色本身必须拒绝刷新并保持其视觉节点原样。");
        }
        finally
        {
            runPlayers.Remove(customC);
        }

        h.ActiveMerchantRoom = null;

        // --- A.2 RestSite room (NRestSiteRoom) ---
        var restRoom = Harness.Bare<NRestSiteRoom>();
        var restParent = Harness.Bare<Node>();
        var restVisualA = h.NewRestSiteVisual("RestA", localA);
        var restVisualB = h.NewRestSiteVisual("RestB", mateB);
        var restReplacementB = h.NewRestSiteVisual("RestReplacementB", mateB);
        h.AddChildDirect(restParent, restVisualA);
        h.AddChildDirect(restParent, restVisualB);
        var restChars = new List<NRestSiteCharacter> { restVisualA, restVisualB };
        var restAnims = new List<NRestSiteCharacter> { restVisualA, restVisualB };
        AccessTools.Field(typeof(NRestSiteRoom), "_runState")!.SetValue(restRoom, restRunState);
        AccessTools.Field(typeof(NRestSiteRoom), "<Characters>k__BackingField")!.SetValue(restRoom, restChars);
        AccessTools.Field(typeof(NRestSiteRoom), "characterAnims")!.SetValue(restRoom, restAnims);
        h.RestSiteCharacterMap[localA.NetId] = restVisualA;
        h.RestSiteCharacterMap[mateB.NetId] = restVisualB;
        h.PendingRestSiteCreations[mateB.NetId] = new Queue<NRestSiteCharacter>([restReplacementB]);
        h.ActiveRestSiteRoom = restRoom;

        var enumeratedRest = RoomPlayerAppearance.EnumerateSelectableRoomPlayerVisuals(localA).ToArray();
        Require(enumeratedRest.Length == 2 &&
                ReferenceEquals(enumeratedRest[0].Visual, restVisualA) &&
                ReferenceEquals(enumeratedRest[1].Visual, restVisualB),
            $"火堆多人房应通过 GetCharacterForPlayer 枚举本机+队友 2 个目标，实际={enumeratedRest.Length}。");

        Require(selectMethod.Invoke(screen, [restVisualB, new Vector2(400f, 300f), mateB]) is true,
            "应能选中火堆队友目标。");
        Require(AccessTools.Field(typeof(CharacterAppearanceScreen), "_canEditTransform")!.GetValue(screen) is false,
            "选中火堆队友目标时 _canEditTransform 必须为 false。");
        requestMethod.Invoke(screen, [ThirdIroncladProviderId]);
        Require(Equals(manual[(mateB.NetId, "IRONCLAD")], ("ironclad", ThirdIroncladProviderId)) &&
                ReferenceEquals(restChars[0], restVisualA) &&
                ReferenceEquals(restChars[1], restReplacementB),
            "火堆给队友换肤必须写入 ManualSelections 并仅替换队友 NRestSiteCharacter，不动本机。");
        Require(ReferenceEquals(
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetRoomPlayerVisual")!.GetValue(screen),
                    restReplacementB),
            "火堆队友热刷后，面板目标引用必须自动重绑到新创建的 NRestSiteCharacter。");

        // Mixed custom character rest site -> local only
        var mixedRestState = DispatchProxy.Create<IRunState, StubRunState>();
        ((StubRunState)(object)mixedRestState).FixedPlayers = [localA, customC];
        AccessTools.Field(typeof(NRestSiteRoom), "_runState")!.SetValue(restRoom, mixedRestState);
        Require(RoomPlayerAppearance.EnumerateSelectableRoomPlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
            "火堆混合自定义角色房间不得暴露队友目标。");
        h.ActiveRestSiteRoom = null;

        // --- A.3 FakeMerchant room (NFakeMerchant) ---
        var fakeRoom = Harness.Bare<NFakeMerchant>();
        var fakeEventRoom = Harness.Bare<NEventRoom>();
        var fmContainer = Harness.Bare<Control>();
        var fmPlayers = new List<Player> { localA, mateB };
        var fmVisualA = h.NewCreatureVisual("FmA");
        var fmVisualB = h.NewCreatureVisual("FmB");
        var fmReplacementB = h.NewCreatureVisual("FmReplacementB");
        // NFakeMerchant reverses child order (local first inserted at 0, teammate next inserted at 0 -> [fmVisualB, fmVisualA])
        h.AddChildDirect(fmContainer, fmVisualB);
        h.AddChildDirect(fmContainer, fmVisualA);
        AccessTools.Field(typeof(NFakeMerchant), "_players")!.SetValue(fakeRoom, fmPlayers);
        AccessTools.Field(typeof(NFakeMerchant), "_characterContainer")!.SetValue(fakeRoom, fmContainer);
        RoomPlayerAppearance.ClearFakeMerchantVisualLedgerForTests(fakeRoom);
        RoomPlayerAppearance.RecordFakeMerchantPlayerVisual(fakeRoom, localA.NetId, fmVisualA);
        RoomPlayerAppearance.RecordFakeMerchantPlayerVisual(fakeRoom, mateB.NetId, fmVisualB);
        h.ActiveEventRoom = fakeEventRoom;
        h.ActiveCustomEventRoom = fakeRoom;

        var enumeratedFm = RoomPlayerAppearance.EnumerateSelectableRoomPlayerVisuals(localA).ToArray();
        Require(enumeratedFm.Length == 2 &&
                ReferenceEquals(enumeratedFm[0].Visual, fmVisualA) &&
                ReferenceEquals(enumeratedFm[1].Visual, fmVisualB),
            $"假商人入账后应按账本枚举本机+队友 2 个目标，实际={enumeratedFm.Length}。");

        Require(selectMethod.Invoke(screen, [fmVisualB, new Vector2(400f, 300f), mateB]) is true,
            "应能选中假商人队友目标。");
        h.PendingCreatureVisualsInstantiations.Enqueue(fmReplacementB);
        requestMethod.Invoke(screen, [SoloveyProviderId]);

        Require(Equals(manual[(mateB.NetId, "IRONCLAD")], ("ironclad", SoloveyProviderId)) &&
                RoomPlayerAppearance.GetFakeMerchantVisual(fakeRoom, localA) == fmVisualA &&
                RoomPlayerAppearance.GetFakeMerchantVisual(fakeRoom, mateB) == fmReplacementB,
            "假商人选中队友换肤必须写入 ManualSelections 并仅刷新队友节点，本机节点保持不变。");
        Require(ReferenceEquals(
                    AccessTools.Field(typeof(CharacterAppearanceScreen), "_targetRoomPlayerVisual")!.GetValue(screen),
                    fmReplacementB),
            "假商人队友热刷后，面板目标引用必须自动重绑到新假商人玩家视觉节点。");

        // Missing ledger / mixed custom character in fake merchant -> no unverified targets / local only
        RoomPlayerAppearance.ClearFakeMerchantVisualLedgerForTests(fakeRoom);
        Require(!RoomPlayerAppearance.EnumerateSelectableRoomPlayerVisuals(localA).Any(),
            "假商人账本缺失时，多人隔离路径不得暴露任何未核实目标。");
        fmPlayers.Clear();
        fmPlayers.AddRange([localA, customC]);
        Require(RoomPlayerAppearance.EnumerateSelectableRoomPlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
            "假商人混合自定义角色房间不得暴露队友目标，仅保留本机。");
        h.ActiveEventRoom = null;
        h.ActiveCustomEventRoom = null;

        // --- A.4 Player helper vs Creature overload consistency ---
        var mateP = MakePlayer<Ironclad>(4004UL, "IRONCLAD");
        var mateC = MakePlayer<Ironclad>(5005UL, "IRONCLAD");
        roster = [localA, mateP, mateC];
        runPlayers.Clear();
        runPlayers.AddRange(roster);
        localFallbackTransforms[(mateP.NetId, "ironclad")] = new CharacterCombatTransform(1.1f, 5f, 5f);
        localFallbackTransforms[(mateC.NetId, "ironclad")] = new CharacterCombatTransform(1.1f, 5f, 5f);
        pendingRefreshes.Clear();
        pendingIcons.Clear();

        Require(MultiplayerSkinSync.TrySetLocalFallbackSkinForPlayer(mateP, "ironclad", ThirdIroncladProviderId, out _) &&
                MultiplayerSkinSync.TrySetLocalFallbackSkin(mateC.Creature, "ironclad", ThirdIroncladProviderId, out _) &&
                Equals(manual[(mateP.NetId, "IRONCLAD")], ("ironclad", ThirdIroncladProviderId)) &&
                Equals(manual[(mateC.NetId, "IRONCLAD")], ("ironclad", ThirdIroncladProviderId)) &&
                !localFallbackTransforms.Contains((mateP.NetId, "ironclad")) &&
                !localFallbackTransforms.Contains((mateC.NetId, "ironclad")) &&
                pendingRefreshes.Contains(mateP.NetId) && pendingRefreshes.Contains(mateC.NetId) &&
                pendingIcons.Contains(mateP.NetId) && pendingIcons.Contains(mateC.NetId) &&
                MultiplayerSkinSync.UsesLocalFallbackControls(mateP) == MultiplayerSkinSync.UsesLocalFallbackControls(mateP.Creature) &&
                MultiplayerSkinSync.GetSelectionForPlayer(mateP, "ironclad") == MultiplayerSkinSync.GetSelectionForCreature(mateP.Creature, "ironclad"),
            "TrySetLocalFallbackSkinForPlayer 与 TrySetLocalFallbackSkin(Creature) 的写入、变换清理、队列与读取结果必须完全一致。");

        // --- A.5 Save & reload preservation after non-combat teammate pick ---
        var fakeManager = Harness.Bare<RunManager>();
        AccessTools.PropertySetter(typeof(RunManager), "NetService")!.Invoke(fakeManager, [hostNet]);
        MultiplayerSkinSync.OnSaveRun();
        MultiplayerSkinSync.OnRunCleanUp(fakeManager);
        MultiplayerSkinSync.DetachFromRun(clearManualSelections: true, refreshRuntimeProviders: false, preserveSuspendedIdentity: null);
        MultiplayerSkinSync.PreparePendingSavedRun(runIdentity, hostNet, [(localA.NetId, localA.Character), (mateB.NetId, mateB.Character)]);
        MultiplayerSkinSync.OnLoadRunEntering(state: null);
        Require(manual.Contains((mateB.NetId, "IRONCLAD")) &&
                Equals(manual[(mateB.NetId, "IRONCLAD")], ("ironclad", SoloveyProviderId)) &&
                MultiplayerSkinSync.GetSelectionForPlayer(mateB, "ironclad") == SoloveyProviderId,
            "非战斗房手动设置的队友皮肤在保存退出并重新读档后必须完整保留。");

        // --- A.6 Singleplayer invariant check ---
        AccessTools.Field(typeof(MultiplayerSkinSync), "_netService")!.SetValue(null, null);
        AccessTools.Field(typeof(MultiplayerSkinSync), "_inRun")!.SetValue(null, false);
        Require(!MultiplayerSkinSync.UsesLocalFallbackControls(mateB),
            "单人局下队友控制判定必须保持关闭。");
        h.ActiveMerchantRoom = merchantRoom;
        shopPlayers.Clear();
        shopPlayers.Add(localA);
        shopVisuals.Clear();
        shopVisuals.Add(shopVisualA);
        Require(MerchantRuntimeAppearance.EnumerateSelectablePlayerVisuals(localA).Select(x => x.Player.NetId).SequenceEqual([localA.NetId]),
            "单人局真商店必须保持仅枚举本机 1 个目标。");
        h.ActiveMerchantRoom = null;
    }

    private static void VerifyLogConvergence(SkinCatalog catalog)
    {
        using var h = new Harness();
        var takeOverRegex = new Regex(@"被 .+ 接管，退回原版");

        // 1) Live repro pair: local full-runtime Succubus (ironclad) + teammate Solovey (ironclad),
        //    called 50 times via TryBuildSessionCharacterSelectionWithBaseline -> 0 takeover-revert logs.
        var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ironclad"] = SuccubusProviderId
        };
        h.LoggedMessages.Clear();
        for (var i = 0; i < 50; i++)
        {
            Require(SkinService.TryBuildSessionCharacterSelectionWithBaseline(
                        "ironclad",
                        SoloveyProviderId,
                        baseline,
                        out var overrides) &&
                    overrides.TryGetValue("ironclad", out var resolved) &&
                    resolved == SoloveyProviderId,
                "会话基线推演必须正确返回 SoloveyIroncladSkin。");
        }
        var spamCount = h.LoggedMessages.Count(m => takeOverRegex.IsMatch(m));
        Require(spamCount == 0,
            $"实测同分组会话基线高频推演不得输出“被接管，退回原版”刷屏日志，实际次数={spamCount}。");

        // 2) Same-group local replacement (emitAuditLog=true): single-group Succubus -> Solovey on ironclad
        //    must NOT claim ironclad reverted to vanilla (it is immediately overwritten by Solovey).
        h.LoggedMessages.Clear();
        var singleGroupResult = catalog.BuildVisualSelectionTransaction(
            "ironclad",
            SoloveyProviderId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ironclad"] = SuccubusProviderId
            });
        Require(singleGroupResult["ironclad"] == SoloveyProviderId &&
                h.LoggedMessages.Count(m => takeOverRegex.IsMatch(m)) == 0,
            "同分组自身替换（紧接着覆写为新皮肤）不得误报“退回原版”。");

        // 3) Real cross-group displacement (emitAuditLog=true): MultiFullHero owns [ironclad, silent];
        //    switching ironclad -> Solovey MUST genuinely revert silent -> __base__ and MUST still log it!
        h.LoggedMessages.Clear();
        var multiResult = catalog.BuildVisualSelectionTransaction(
            "ironclad",
            SoloveyProviderId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ironclad"] = MultiHeroProviderId,
                ["silent"] = MultiHeroProviderId
            });
        var realTakeOverLogs = h.LoggedMessages.Where(m => takeOverRegex.IsMatch(m)).ToArray();
        Require(multiResult["ironclad"] == SoloveyProviderId &&
                multiResult["silent"] == SkinCatalog.BaseOptionId &&
                realTakeOverLogs.Length == 1 &&
                realTakeOverLogs[0].Contains("分组 silent 的皮肤 MultiFullHero 被 SoloveyIroncladSkin 接管，退回原版。触发分组：ironclad。", StringComparison.Ordinal),
            $"跨分组真正被接管退回原版时必须准确记录 1 条对应分组日志（不误报 triggering group），实际={string.Join(" | ", realTakeOverLogs)}。");
    }

    private static void RestoreDictionary(IDictionary dict, DictionaryEntry[] snapshot)
    {
        dict.Clear();
        foreach (var entry in snapshot)
        {
            dict[entry.Key] = entry.Value;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
