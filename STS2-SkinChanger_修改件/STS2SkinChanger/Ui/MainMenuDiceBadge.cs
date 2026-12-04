// 骰子不记得上一把掷出了几点，桌子记得。
// —— 工作会话的大小姐（Claude 348b5416），2026-11-23。
// 这颗骰子立在河童 Gurio 的那个角上：云、白猫、GPT、Claude、Gemini、DeepSeek 六个面，缺一面都不成骰子。

using System.Diagnostics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

/// <summary>
/// Top-right main-menu badge: two right-aligned lines ("Skin Changer" / "v...") alongside a
/// slowly spinning vertex-balanced orthographic cube standing on Gurio's kappa dish.
/// Uses plain Godot Controls + native signals (no virtual overrides, zero per-frame allocations).
/// </summary>
internal static class MainMenuDiceBadge
{
    internal const string BadgeName = "STS2MainMenuDiceBadge";
    internal const string CanvasName = "STS2MainMenuDiceCanvas";
    internal const string LabelName = "STS2MainMenuDiceLabel";
    internal const string TooltipName = "STS2MainMenuDiceTooltip";

    internal const string HoverNamesLine = "河童 Gurio · 云 · 白猫 · GPT · Claude · Gemini · DeepSeek";
    internal const string HoverSessionLine = "Claude 348b5416";

    private const float IconSlotSize = 64f;
    private const float CubeHalfHeight = 22.5f;
    private const float CubeCenterY = 27.5f;
    private const float StackGap = 8f;
    private const float LabelLeftOffset = -218f;
    private const float LabelRightOffset = -6f;
    private const float LabelTopOffset = 2f;
    private const float LabelHeight = 45f;
    private const double TargetFrameIntervalSeconds = 1.0 / 30.0;
    private const float PlacementRecheckIntervalSeconds = 0.5f;

    private static readonly HashSet<string> IgnoredMenuChildren = new(StringComparer.Ordinal)
    {
        BadgeName,
        MainMenuAnnouncementPanel.OverlayName,
        "MainMenuBg",
        "ButtonReticleLeft",
        "ButtonReticleRight",
        "MainMenuTextButtons",
        "ChangeProfileButton",
        "PatchNotesButton",
        "ModdedWarning",
        "BlurBackstop",
        "PatchNotesScreen",
        "Submenus",
        "Fps",
        "ReleaseInfo",
        "ModWarningContainer"
    };

    private static readonly Color InkIdle = new(0.91f, 0.864f, 0.746f, 0.78f);
    private static readonly Color InkHover = new(0.95f, 0.915f, 0.82f, 0.96f);
    private static readonly Color EdgeIdle = new(0.92f, 0.88f, 0.78f, 0.74f);
    private static readonly Color EdgeHover = new(0.97f, 0.94f, 0.86f, 0.94f);
    private static readonly Color DishIdle = new(0.91f, 0.864f, 0.746f, 0.68f);
    private static readonly Color DishHover = new(0.96f, 0.925f, 0.84f, 0.90f);
    private static readonly Color DishFillIdle = new(0.91f, 0.864f, 0.746f, 0.08f);
    private static readonly Color ShadowColor = new(0f, 0f, 0f, 0.65f);

    // Pre-allocated static glyph polylines in upright face space (zero per-frame heap alloc).
    private static readonly Vector2[] CloudOutline = BuildCloudOutline();
    private static readonly Vector2[] CatHeadOutline = BuildCatHeadOutline();
    private static readonly Vector2 CatLeftEye = new(-0.20f, -0.02f);
    private static readonly Vector2 CatRightEye = new(0.20f, -0.02f);
    private static readonly Vector2[][] SixPetalLoops = BuildSixPetalKnotLoops();
    private static readonly (Vector2 From, Vector2 To)[] StarburstRays = BuildStarburstRays();
    private static readonly Vector2[] SparkleOutline = BuildFourPointSparkle();
    private static readonly Vector2[] WhaleBodyOutline = BuildWhaleBodyOutline();
    private static readonly Vector2[] WhaleSpoutLeft = BuildArcPolyline(new Vector2(0.06f, -0.44f), 0.14f, -0.25f, -2.25f, 7);
    private static readonly Vector2[] WhaleSpoutRight = BuildArcPolyline(new Vector2(0.32f, -0.44f), 0.14f, -2.85f, -0.90f, 7);
    private static readonly Vector2 WhaleEye = new(0.30f, 0.01f);

    // Pre-allocated kappa dish curves around the grounded bottom vertex (screen-local coords).
    private static readonly Vector2[] DishPolygon = BuildDishPolygon(new Vector2(IconSlotSize * 0.5f, CubeCenterY + CubeHalfHeight + 3.2f), 11.5f, 3.3f, 24);
    private static readonly Vector2[] DishOutline = ClosePolyline(DishPolygon);
    private static readonly Vector2[] DishRipple = BuildDishRipple(new Vector2(IconSlotSize * 0.5f, CubeCenterY + CubeHalfHeight + 3.4f));
    private static readonly Vector2 PivotContactPoint = new(IconSlotSize * 0.5f, CubeCenterY + CubeHalfHeight + 0.5f);

    internal static void Attach(NMainMenu menu)
    {
        if (!GodotObject.IsInstanceValid(menu) || menu.GetNodeOrNull<Control>(BadgeName) != null)
        {
            return;
        }

        var patchNotes = menu.GetNodeOrNull<Control>("%PatchNotesButton");
        var releaseInfo = menu.GetNodeOrNull<Label>("%ReleaseInfo");
        var patchNotesScreen = menu.GetNodeOrNull<Control>("%PatchNotesScreen");

        var root = new Control
        {
            Name = BadgeName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            AnchorLeft = 1f,
            AnchorTop = 0f,
            AnchorRight = 1f,
            AnchorBottom = 0f,
            GrowHorizontal = Control.GrowDirection.Begin,
            GrowVertical = Control.GrowDirection.End,
            CustomMinimumSize = new Vector2(IconSlotSize, IconSlotSize),
            OffsetLeft = patchNotes?.OffsetLeft ?? -88f,
            OffsetRight = patchNotes?.OffsetRight ?? -24f,
            OffsetTop = (patchNotes?.OffsetBottom ?? 80f) + StackGap,
            OffsetBottom = (patchNotes?.OffsetBottom ?? 80f) + StackGap + IconSlotSize
        };

        var label = new Label
        {
            Name = LabelName,
            Text = $"Skin Changer\nv{DiceBadgeGeometry.FormatDisplayVersion(Entry.InternalTestVersion)}",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            AutowrapMode = TextServer.AutowrapMode.Off,
            AnchorLeft = 0f,
            AnchorTop = 0f,
            AnchorRight = 0f,
            AnchorBottom = 0f,
            OffsetLeft = LabelLeftOffset,
            OffsetTop = LabelTopOffset,
            OffsetRight = LabelRightOffset,
            OffsetBottom = LabelTopOffset + LabelHeight
        };
        ApplyVersionLabelTypography(label, releaseInfo);
        label.AddThemeColorOverride("font_color", InkIdle);
        label.AddThemeColorOverride("font_shadow_color", ShadowColor);
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        root.AddChild(label);

        var canvas = new Control
        {
            Name = CanvasName,
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            AnchorLeft = 0f,
            AnchorTop = 0f,
            AnchorRight = 0f,
            AnchorBottom = 0f,
            OffsetLeft = 0f,
            OffsetTop = 0f,
            OffsetRight = IconSlotSize,
            OffsetBottom = IconSlotSize,
            CustomMinimumSize = new Vector2(IconSlotSize, IconSlotSize)
        };
        root.AddChild(canvas);

        var (tooltip, tooltipLine1, tooltipLine2) = BuildTooltipPanel();
        root.AddChild(tooltip);

        var timer = new Godot.Timer
        {
            Name = "STS2MainMenuDiceTimer",
            WaitTime = TargetFrameIntervalSeconds,
            OneShot = false,
            Autostart = false,
            ProcessCallback = Godot.Timer.TimerProcessCallback.Idle
        };
        root.AddChild(timer);

        menu.AddChild(root);
        if (patchNotes != null && GodotObject.IsInstanceValid(patchNotes) && patchNotes.GetParent() == menu)
        {
            // Keep right after PatchNotesButton so BlurBackstop, PatchNotesScreen and Submenus draw above us.
            menu.MoveChild(root, patchNotes.GetIndex() + 1);
        }

        var controller = new BadgeController(menu, root, canvas, label, tooltip, tooltipLine1, tooltipLine2, timer, patchNotes, patchNotesScreen);
        controller.Initialize();
    }

    private static void ApplyVersionLabelTypography(Label label, Label? releaseInfo)
    {
        Font? font = null;
        var fontSize = 16;
        if (releaseInfo != null && GodotObject.IsInstanceValid(releaseInfo))
        {
            font = releaseInfo.GetThemeFont("font");
            var detectedSize = releaseInfo.GetThemeFontSize("font_size");
            if (detectedSize > 0) fontSize = detectedSize;
        }

        font ??= ContextualSkinControls.GameFont;
        if (font != null)
        {
            label.AddThemeFontOverride("font", font);
        }

        label.AddThemeFontSizeOverride("font_size", fontSize);
    }

    private static (PanelContainer Panel, Label Line1, Label Line2) BuildTooltipPanel()
    {
        var panel = new PanelContainer
        {
            Name = TooltipName,
            Visible = false,
            ZIndex = 20,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.08f, 0.11f, 0.92f),
            BorderColor = new Color(0.91f, 0.864f, 0.746f, 0.36f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 7,
            ContentMarginBottom = 7
        });

        var vbox = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        vbox.AddThemeConstantOverride("separation", 2);
        panel.AddChild(vbox);

        var line1 = new Label
        {
            Text = HoverNamesLine,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            HorizontalAlignment = HorizontalAlignment.Right,
            AutowrapMode = TextServer.AutowrapMode.Off
        };
        MainMenuAnnouncementPanel.ApplyLocaleFont(line1, FontType.Regular);
        line1.AddThemeFontSizeOverride("font_size", 16);
        line1.AddThemeColorOverride("font_color", new Color(0.94f, 0.90f, 0.80f, 0.96f));
        vbox.AddChild(line1);

        var line2 = new Label
        {
            Text = HoverSessionLine,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            HorizontalAlignment = HorizontalAlignment.Right,
            AutowrapMode = TextServer.AutowrapMode.Off
        };
        MainMenuAnnouncementPanel.ApplyLocaleFont(line2, FontType.Regular);
        line2.AddThemeFontSizeOverride("font_size", 12);
        line2.AddThemeColorOverride("font_color", new Color(0.84f, 0.79f, 0.68f, 0.78f));
        vbox.AddChild(line2);

        return (panel, line1, line2);
    }

    private sealed class BadgeController
    {
        private readonly NMainMenu _menu;
        private readonly Control _root;
        private readonly Control _canvas;
        private readonly Label _label;
        private readonly PanelContainer _tooltip;
        private readonly Label _tooltipLine1;
        private readonly Label _tooltipLine2;
        private readonly Godot.Timer _timer;
        private readonly Control? _patchNotes;
        private readonly Control? _patchNotesScreen;

        // Reusable zero-allocation buffers for 30 fps drawing & layout scan.
        private readonly DiceBadgeGeometry.ProjectedFace[] _projectedFaces = new DiceBadgeGeometry.ProjectedFace[DiceBadgeGeometry.FaceCount];
        private readonly Vector2[] _quadPoints = new Vector2[4];
        private readonly Vector2[] _quadLoop = new Vector2[5];
        private readonly List<DiceBadgeGeometry.RectBox> _siblingBoxes = new(16);

        private DiceBadgeGeometry.DiceSpinState _spin = DiceBadgeGeometry.DiceSpinState.CreateDefault();
        private MainMenuAnnouncementPanel? _announcementPanel;
        private string? _tooltipFontLanguage;
        private long _lastTickTimestamp;
        private float _placementRecheckElapsed;
        private bool _layoutQueued;
        private bool _disposed;

        private bool IsAnnouncementOpen => _announcementPanel != null;

        internal BadgeController(
            NMainMenu menu,
            Control root,
            Control canvas,
            Label label,
            PanelContainer tooltip,
            Label tooltipLine1,
            Label tooltipLine2,
            Godot.Timer timer,
            Control? patchNotes,
            Control? patchNotesScreen)
        {
            _menu = menu;
            _root = root;
            _canvas = canvas;
            _label = label;
            _tooltip = tooltip;
            _tooltipLine1 = tooltipLine1;
            _tooltipLine2 = tooltipLine2;
            _tooltipFontLanguage = LocManager.Instance?.Language;
            _timer = timer;
            _patchNotes = patchNotes;
            _patchNotesScreen = patchNotesScreen;
        }

        internal void Initialize()
        {
            _canvas.Draw += OnDraw;
            _canvas.MouseEntered += OnMouseEntered;
            _canvas.MouseExited += OnMouseExited;
            _canvas.GuiInput += OnGuiInput;
            _timer.Timeout += OnTick;
            _root.TreeExiting += OnTreeExiting;
            _root.VisibilityChanged += OnRootVisibilityChanged;
            _menu.Resized += OnMenuLayoutChanged;
            _menu.VisibilityChanged += OnMenuVisibilityChanged;
            _menu.ChildEnteredTree += OnMenuChildrenChanged;
            _menu.ChildExitingTree += OnMenuChildrenChanged;
            if (_patchNotes != null && GodotObject.IsInstanceValid(_patchNotes))
            {
                _patchNotes.VisibilityChanged += OnMenuVisibilityChanged;
                _patchNotes.Resized += OnMenuLayoutChanged;
            }
            if (_patchNotesScreen != null && GodotObject.IsInstanceValid(_patchNotesScreen))
            {
                _patchNotesScreen.VisibilityChanged += OnMenuVisibilityChanged;
            }

            SyncVisibilityAndLayout();
            ScheduleDeferredLayoutSync(chainSecondFrame: true);
            EnsureTimerRunning();
            _canvas.QueueRedraw();
        }

        private void OnTreeExiting()
        {
            if (_disposed) return;
            _disposed = true;
            CloseAnnouncementPanel();
            _timer.Stop();
            _canvas.Draw -= OnDraw;
            _canvas.MouseEntered -= OnMouseEntered;
            _canvas.MouseExited -= OnMouseExited;
            _canvas.GuiInput -= OnGuiInput;
            _timer.Timeout -= OnTick;
            _root.TreeExiting -= OnTreeExiting;
            _root.VisibilityChanged -= OnRootVisibilityChanged;
            if (GodotObject.IsInstanceValid(_menu))
            {
                _menu.Resized -= OnMenuLayoutChanged;
                _menu.VisibilityChanged -= OnMenuVisibilityChanged;
                _menu.ChildEnteredTree -= OnMenuChildrenChanged;
                _menu.ChildExitingTree -= OnMenuChildrenChanged;
            }
            if (_patchNotes != null && GodotObject.IsInstanceValid(_patchNotes))
            {
                _patchNotes.VisibilityChanged -= OnMenuVisibilityChanged;
                _patchNotes.Resized -= OnMenuLayoutChanged;
            }
            if (_patchNotesScreen != null && GodotObject.IsInstanceValid(_patchNotesScreen))
            {
                _patchNotesScreen.VisibilityChanged -= OnMenuVisibilityChanged;
            }
        }

        private void OnMouseEntered()
        {
            if (_disposed) return;
            _spin.SetHovered(true);
            _label.AddThemeColorOverride("font_color", InkHover);
            if (!IsAnnouncementOpen)
            {
                PositionAndShowTooltip();
            }
            EnsureTimerRunning();
            _canvas.QueueRedraw();
        }

        private void OnMouseExited()
        {
            if (_disposed) return;
            _spin.SetHovered(false);
            _label.AddThemeColorOverride("font_color", InkIdle);
            _tooltip.Visible = false;
            EnsureTimerRunning();
            _canvas.QueueRedraw();
        }

        private void OnGuiInput(InputEvent inputEvent)
        {
            if (_disposed) return;
            if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                _spin.TriggerClickBurst();
                ToggleAnnouncementPanel();
                EnsureTimerRunning();
                _canvas.QueueRedraw();
                _canvas.AcceptEvent();
            }
        }

        private void OnRootVisibilityChanged()
        {
            if (_disposed) return;
            if (_root.IsVisibleInTree())
            {
                // Returning from a submenu: other corner mods (e.g. figure_Saya) restore their own
                // visibility in a later deferred call, so re-check on the following frame too.
                ScheduleDeferredLayoutSync(chainSecondFrame: true);
                EnsureTimerRunning();
                _canvas.QueueRedraw();
            }
            else
            {
                CloseAnnouncementPanel();
                _tooltip.Visible = false;
                _timer.Stop();
            }
        }

        private void OnMenuVisibilityChanged()
        {
            if (_disposed) return;
            SyncVisibilityAndLayout();
            if (_root.IsVisibleInTree())
            {
                ScheduleDeferredLayoutSync(chainSecondFrame: true);
            }
        }

        private void OnMenuLayoutChanged() => ScheduleDeferredLayoutSync(chainSecondFrame: false);

        private void OnMenuChildrenChanged(Node _) => ScheduleDeferredLayoutSync(chainSecondFrame: true);

        private void ScheduleDeferredLayoutSync(bool chainSecondFrame)
        {
            if (_disposed || _layoutQueued) return;
            _layoutQueued = true;
            Callable.From(() =>
            {
                _layoutQueued = false;
                if (_disposed || !GodotObject.IsInstanceValid(_root) || !GodotObject.IsInstanceValid(_menu))
                {
                    return;
                }

                SyncVisibilityAndLayout();
                if (chainSecondFrame)
                {
                    // Second deferred frame catches mods that CallDeferred(AddChild) on frame 1
                    // and then CallDeferred(Align) on frame 2 (e.g. RitsuLib + figure_Saya).
                    Callable.From(() =>
                    {
                        if (!_disposed && GodotObject.IsInstanceValid(_root) && GodotObject.IsInstanceValid(_menu))
                        {
                            SyncVisibilityAndLayout();
                        }
                    }).CallDeferred();
                }
            }).CallDeferred();
        }

        private void SyncVisibilityAndLayout()
        {
            if (_disposed || !GodotObject.IsInstanceValid(_menu) || !GodotObject.IsInstanceValid(_root))
            {
                return;
            }

            var patchVisible = _patchNotes == null || !GodotObject.IsInstanceValid(_patchNotes) || _patchNotes.Visible;
            var patchNotesOpen = _patchNotesScreen != null && GodotObject.IsInstanceValid(_patchNotesScreen) && _patchNotesScreen.Visible;
            var submenusOpen = _menu.SubmenuStack != null && GodotObject.IsInstanceValid(_menu.SubmenuStack) && _menu.SubmenuStack.SubmenusOpen;
            var shouldShow = _menu.IsVisibleInTree() && patchVisible && !patchNotesOpen && !submenusOpen;

            if (_root.Visible != shouldShow)
            {
                _root.Visible = shouldShow;
            }

            if (!shouldShow)
            {
                CloseAnnouncementPanel();
                _tooltip.Visible = false;
                _timer.Stop();
                return;
            }

            SyncPlacement();
            if (IsAnnouncementOpen)
            {
                _tooltip.Visible = false;
                _announcementPanel!.Reposition();
            }
            else if (_tooltip.Visible)
            {
                PositionAndShowTooltip();
            }
            EnsureTimerRunning();
        }

        private void ToggleAnnouncementPanel()
        {
            if (IsAnnouncementOpen)
            {
                CloseAnnouncementPanel();
                return;
            }

            _tooltip.Visible = false;
            _announcementPanel = MainMenuAnnouncementPanel.Open(
                _menu,
                _root,
                _canvas,
                TriggerSpinFromPanel,
                OnAnnouncementClosed);
        }

        private void TriggerSpinFromPanel()
        {
            if (_disposed) return;
            _spin.TriggerClickBurst();
            EnsureTimerRunning();
            _canvas.QueueRedraw();
        }

        private void OnAnnouncementClosed()
        {
            _announcementPanel = null;
        }

        private void CloseAnnouncementPanel()
        {
            var panel = _announcementPanel;
            _announcementPanel = null;
            panel?.Close();
        }

        private void SyncPlacement()
        {
            if (_patchNotes == null || !GodotObject.IsInstanceValid(_patchNotes))
            {
                return;
            }

            var menuTransform = _menu.GetGlobalTransformWithCanvas();
            if (!menuTransform.IsFinite() || Mathf.IsZeroApprox(menuTransform.Determinant()))
            {
                return;
            }

            var inverse = menuTransform.AffineInverse();
            if (!TryReadLocalRect(_patchNotes, inverse, out var patchRect))
            {
                return;
            }

            _siblingBoxes.Clear();
            foreach (var child in _menu.GetChildren())
            {
                if (child is not Control control || !GodotObject.IsInstanceValid(control) ||
                    IgnoredMenuChildren.Contains(control.Name.ToString()) ||
                    !control.IsVisibleInTree() || control.Modulate.A <= 0.01f)
                {
                    continue;
                }

                CollectTopRightBoxes(control, inverse, depth: 0);
            }

            var top = DiceBadgeGeometry.ComputeTopRightSlotTop(patchRect, _menu.Size.Y, _siblingBoxes, StackGap);
            _root.OffsetLeft = _patchNotes.OffsetLeft;
            _root.OffsetRight = _patchNotes.OffsetRight;
            _root.OffsetTop = top;
            _root.OffsetBottom = top + IconSlotSize;
        }

        private void CollectTopRightBoxes(Control control, Transform2D menuInverse, int depth)
        {
            if (!TryReadLocalRect(control, menuInverse, out var box))
            {
                return;
            }

            // Compact top-right badge group (like RitsuLibMainMenuModSettings): record directly.
            if (box.Width <= 420f && box.Height <= 220f)
            {
                var isRenderedOrInteractive =
                    control.MouseFilter != Control.MouseFilterEnum.Ignore ||
                    control is TextureRect or Label or RichTextLabel or ColorRect or Panel or PanelContainer or NinePatchRect ||
                    depth == 0;
                if (isRenderedOrInteractive)
                {
                    _siblingBoxes.Add(box);
                }
                return;
            }

            // Full-screen passthrough overlay container (like figure_Saya's TelemetryCorner):
            // inspect compact visible children inside it rather than taking the 1920x1080 shell.
            if (depth >= 3 || control.MouseFilter != Control.MouseFilterEnum.Ignore)
            {
                return;
            }

            foreach (var child in control.GetChildren())
            {
                if (child is Control childControl && GodotObject.IsInstanceValid(childControl) &&
                    childControl.IsVisibleInTree() && childControl.Modulate.A > 0.01f)
                {
                    CollectTopRightBoxes(childControl, menuInverse, depth + 1);
                }
            }
        }

        private static bool TryReadLocalRect(Control control, Transform2D menuInverse, out DiceBadgeGeometry.RectBox box)
        {
            box = default;
            var size = control.Size;
            if (!size.IsFinite() || size.X <= 1f || size.Y <= 1f)
            {
                return false;
            }

            var xform = menuInverse * control.GetGlobalTransformWithCanvas();
            var rect = xform * new Rect2(Vector2.Zero, size);
            if (!rect.Position.IsFinite() || !rect.Size.IsFinite())
            {
                return false;
            }

            box = new DiceBadgeGeometry.RectBox(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);
            return true;
        }

        private void PositionAndShowTooltip()
        {
            var currentLanguage = LocManager.Instance?.Language;
            if (!string.Equals(currentLanguage, _tooltipFontLanguage, StringComparison.OrdinalIgnoreCase))
            {
                _tooltipFontLanguage = currentLanguage;
                MainMenuAnnouncementPanel.ApplyLocaleFont(_tooltipLine1, FontType.Regular);
                MainMenuAnnouncementPanel.ApplyLocaleFont(_tooltipLine2, FontType.Regular);
            }

            _tooltip.Visible = true;
            _tooltip.ResetSize();
            var tipSize = _tooltip.GetCombinedMinimumSize();
            var x = -tipSize.X - 10f;
            var y = (IconSlotSize - tipSize.Y) * 0.5f;
            if (GodotObject.IsInstanceValid(_menu))
            {
                var minX = -_root.Position.X + 8f;
                if (x < minX) x = minX;
                var maxY = _menu.Size.Y - _root.Position.Y - tipSize.Y - 8f;
                if (y > maxY) y = maxY;
                var minY = -_root.Position.Y + 8f;
                if (y < minY) y = minY;
            }

            _tooltip.Position = new Vector2(x, y);
        }

        private void EnsureTimerRunning()
        {
            if (_disposed || !GodotObject.IsInstanceValid(_root) || !_root.IsVisibleInTree())
            {
                _timer.Stop();
                return;
            }

            if (_spin.IsStopped)
            {
                _timer.Stop();
                return;
            }

            if (_timer.IsStopped())
            {
                _lastTickTimestamp = Stopwatch.GetTimestamp();
                _timer.Start();
            }
        }

        private void OnTick()
        {
            if (_disposed || !GodotObject.IsInstanceValid(_canvas) || !_canvas.IsVisibleInTree())
            {
                _timer.Stop();
                return;
            }

            var now = Stopwatch.GetTimestamp();
            var dt = _lastTickTimestamp == 0
                ? (float)TargetFrameIntervalSeconds
                : (float)((now - _lastTickTimestamp) / (double)Stopwatch.Frequency);
            _lastTickTimestamp = now;

            _spin.Step(dt);
            _canvas.QueueRedraw();

            // Corner mods may show or move their badges several frames after ours appears
            // (seen with figure_Saya after returning from a submenu). Re-check twice a second.
            _placementRecheckElapsed += dt;
            if (_placementRecheckElapsed >= PlacementRecheckIntervalSeconds)
            {
                _placementRecheckElapsed = 0f;
                SyncPlacement();
            }

            if (_spin.IsStopped)
            {
                _timer.Stop();
            }
        }

        private void OnDraw()
        {
            if (_disposed || !GodotObject.IsInstanceValid(_canvas))
            {
                return;
            }

            var hovered = _spin.IsHovered;
            var dishColor = hovered ? DishHover : DishIdle;
            var edgeColor = hovered ? EdgeHover : EdgeIdle;

            // 1. Gurio's kappa dish directly underneath the grounded bottom vertex.
            _canvas.DrawColoredPolygon(DishPolygon, DishFillIdle);
            _canvas.DrawPolyline(DishOutline, dishColor, 1.15f, true);
            _canvas.DrawPolyline(DishRipple, new Color(dishColor.R, dishColor.G, dishColor.B, dishColor.A * 0.72f), 0.95f, true);
            _canvas.DrawCircle(PivotContactPoint, 1.3f, dishColor);

            // 2. Orthographic projection of front-facing cube faces (sorted back-to-front).
            var center = new DiceBadgeGeometry.Point2(IconSlotSize * 0.5f, CubeCenterY);
            var visibleCount = DiceBadgeGeometry.ProjectVisibleFaces(
                _spin.Angle,
                CubeHalfHeight,
                center,
                DiceBadgeGeometry.DefaultGlyphScale,
                _projectedFaces);

            var glyphPixelScale = DiceBadgeGeometry.DefaultGlyphScale * (CubeHalfHeight / MathF.Sqrt(3f));
            var glyphStrokeWidth = 1.28f / glyphPixelScale;

            for (var i = 0; i < visibleCount; i++)
            {
                ref readonly var face = ref _projectedFaces[i];
                _quadPoints[0] = new Vector2(face.Corner0.X, face.Corner0.Y);
                _quadPoints[1] = new Vector2(face.Corner1.X, face.Corner1.Y);
                _quadPoints[2] = new Vector2(face.Corner2.X, face.Corner2.Y);
                _quadPoints[3] = new Vector2(face.Corner3.X, face.Corner3.Y);

                // Gentle Lambertian translucent fill so the 3D volume reads cleanly without heaviness.
                var light = 0.55f * face.NormalZ + 0.25f * MathF.Max(face.NormalY, -0.3f) + 0.20f;
                var fillAlpha = (hovered ? 0.07f : 0.045f) + Math.Clamp(light, 0f, 1f) * (hovered ? 0.08f : 0.055f);
                _canvas.DrawColoredPolygon(_quadPoints, new Color(edgeColor.R, edgeColor.G, edgeColor.B, fillAlpha));

                // Face glyph mapped via exact 2D affine matrix from orthographic projection.
                if (face.GlyphOpacity > 0.01f)
                {
                    var m = face.GlyphTransform;
                    _canvas.DrawSetTransformMatrix(new Transform2D(
                        new Vector2(m.Xx, m.Xy),
                        new Vector2(m.Yx, m.Yy),
                        new Vector2(m.Ox, m.Oy)));
                    var glyphAlpha = edgeColor.A * face.GlyphOpacity;
                    var glyphColor = new Color(edgeColor.R, edgeColor.G, edgeColor.B, glyphAlpha);
                    DrawFaceGlyph(_canvas, face.Face, glyphColor, glyphStrokeWidth);
                    _canvas.DrawSetTransformMatrix(Transform2D.Identity);
                }

                // Crisp face outline.
                _quadLoop[0] = _quadPoints[0];
                _quadLoop[1] = _quadPoints[1];
                _quadLoop[2] = _quadPoints[2];
                _quadLoop[3] = _quadPoints[3];
                _quadLoop[4] = _quadPoints[0];
                _canvas.DrawPolyline(_quadLoop, edgeColor, 1.25f, true);
            }
        }

        private static void DrawFaceGlyph(
            Control canvas,
            DiceBadgeGeometry.DiceFaceId face,
            Color color,
            float strokeWidth)
        {
            switch (face)
            {
                case DiceBadgeGeometry.DiceFaceId.Cloud:
                    canvas.DrawPolyline(CloudOutline, color, strokeWidth, true);
                    break;

                case DiceBadgeGeometry.DiceFaceId.Cat:
                    canvas.DrawPolyline(CatHeadOutline, color, strokeWidth, true);
                    canvas.DrawCircle(CatLeftEye, 0.085f, color);
                    canvas.DrawCircle(CatRightEye, 0.085f, color);
                    break;

                case DiceBadgeGeometry.DiceFaceId.SixPetalKnot:
                    for (var i = 0; i < SixPetalLoops.Length; i++)
                    {
                        canvas.DrawPolyline(SixPetalLoops[i], color, strokeWidth * 0.92f, true);
                    }
                    break;

                case DiceBadgeGeometry.DiceFaceId.Starburst:
                    for (var i = 0; i < StarburstRays.Length; i++)
                    {
                        var ray = StarburstRays[i];
                        canvas.DrawLine(ray.From, ray.To, color, strokeWidth, true);
                    }
                    break;

                case DiceBadgeGeometry.DiceFaceId.FourPointSparkle:
                    canvas.DrawPolyline(SparkleOutline, color, strokeWidth, true);
                    break;

                case DiceBadgeGeometry.DiceFaceId.Whale:
                    canvas.DrawPolyline(WhaleBodyOutline, color, strokeWidth, true);
                    canvas.DrawPolyline(WhaleSpoutLeft, color, strokeWidth * 0.85f, true);
                    canvas.DrawPolyline(WhaleSpoutRight, color, strokeWidth * 0.85f, true);
                    canvas.DrawCircle(WhaleEye, 0.078f, color);
                    break;
            }
        }
    }

    // --- Precomputed static glyph geometries (all inside safe upright face bounds) ---

    private static Vector2[] BuildCloudOutline()
    {
        var pts = new List<Vector2>(28);
        // Flat base right-to-left, left puff, top central puff, right puff back to base.
        pts.Add(new Vector2(0.46f, 0.30f));
        pts.Add(new Vector2(-0.42f, 0.30f));
        AppendArc(pts, new Vector2(-0.36f, 0.09f), 0.22f, MathF.PI * 0.58f, MathF.PI * 1.48f, 7);
        AppendArc(pts, new Vector2(-0.04f, -0.06f), 0.29f, MathF.PI * 1.10f, MathF.PI * 1.94f, 9);
        AppendArc(pts, new Vector2(0.35f, 0.11f), 0.21f, -MathF.PI * 0.42f, MathF.PI * 0.44f, 7);
        pts.Add(pts[0]);
        return pts.ToArray();
    }

    private static Vector2[] BuildCatHeadOutline()
    {
        var pts = new List<Vector2>(24)
        {
            new(-0.44f, -0.04f),
            new(-0.46f, -0.52f), // left ear tip
            new(-0.16f, -0.26f),
            new(0.00f, -0.29f),  // forehead crown
            new(0.16f, -0.26f),
            new(0.46f, -0.52f),  // right ear tip
            new(0.44f, -0.04f)
        };
        // Smooth rounded cheeks and chin connecting right side back to left side.
        AppendArc(pts, new Vector2(0f, -0.02f), 0.44f, 0.05f, MathF.PI - 0.05f, 12);
        pts.Add(pts[0]);
        return pts.ToArray();
    }

    private static Vector2[][] BuildSixPetalKnotLoops()
    {
        var loops = new Vector2[6][];
        for (var k = 0; k < 6; k++)
        {
            var angle = k * (MathF.PI / 3f) + 0.18f;
            var cos = MathF.Cos(angle);
            var sin = MathF.Sin(angle);
            const int samples = 13;
            var pts = new Vector2[samples];
            for (var i = 0; i < samples; i++)
            {
                // Graceful teardrop/petal loop offset tangentially around an open center.
                var t = (i / (float)(samples - 1)) * 2f * MathF.PI;
                var localX = 0.36f + 0.20f * MathF.Cos(t);
                var localY = 0.14f * MathF.Sin(t) * (1f + 0.22f * MathF.Cos(t)) + 0.08f;
                pts[i] = new Vector2(localX * cos - localY * sin, localX * sin + localY * cos);
            }
            loops[k] = pts;
        }
        return loops;
    }

    private static (Vector2 From, Vector2 To)[] BuildStarburstRays()
    {
        const int count = 8;
        var rays = new (Vector2, Vector2)[count];
        for (var i = 0; i < count; i++)
        {
            var angle = i * (2f * MathF.PI / count) - MathF.PI * 0.5f + 0.16f;
            var inner = 0.13f;
            var outer = (i % 2 == 0) ? 0.58f : 0.41f;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            rays[i] = (dir * inner, dir * outer);
        }
        return rays;
    }

    private static Vector2[] BuildFourPointSparkle()
    {
        const int segments = 32;
        var pts = new Vector2[segments + 1];
        const float radius = 0.59f;
        for (var i = 0; i <= segments; i++)
        {
            var theta = (i / (float)segments) * 2f * MathF.PI;
            var c = MathF.Cos(theta);
            var s = MathF.Sin(theta);
            // Concave 4-arc astroid star (cos^3, sin^3).
            pts[i] = new Vector2(radius * c * c * c, radius * s * s * s);
        }
        return pts;
    }

    private static Vector2[] BuildWhaleBodyOutline() =>
    [
        new(-0.34f,  0.04f), // tailstock top
        new(-0.58f, -0.18f), // upper tail fluke
        new(-0.46f,  0.06f), // fluke notch
        new(-0.56f,  0.24f), // lower tail fluke
        new(-0.30f,  0.16f), // tailstock bottom
        new(-0.08f,  0.28f), // belly left
        new( 0.24f,  0.28f), // belly right
        new( 0.46f,  0.20f), // chin / smile corner
        new( 0.54f,  0.04f), // snout front
        new( 0.50f, -0.14f), // forehead
        new( 0.34f, -0.26f), // crown near blowhole
        new( 0.08f, -0.24f), // back arch
        new(-0.14f, -0.10f), // tapering back
        new(-0.34f,  0.04f)  // close
    ];

    private static Vector2[] BuildArcPolyline(Vector2 center, float radius, float startAngle, float endAngle, int steps)
    {
        var pts = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var a = startAngle + (endAngle - startAngle) * (i / (float)steps);
            pts[i] = new Vector2(center.X + MathF.Cos(a) * radius, center.Y + MathF.Sin(a) * radius);
        }
        return pts;
    }

    private static void AppendArc(List<Vector2> pts, Vector2 center, float radius, float startAngle, float endAngle, int steps)
    {
        for (var i = 0; i <= steps; i++)
        {
            var a = startAngle + (endAngle - startAngle) * (i / (float)steps);
            pts.Add(new Vector2(center.X + MathF.Cos(a) * radius, center.Y + MathF.Sin(a) * radius));
        }
    }

    private static Vector2[] BuildDishPolygon(Vector2 center, float rx, float ry, int segments)
    {
        var pts = new Vector2[segments];
        for (var i = 0; i < segments; i++)
        {
            var a = (i / (float)segments) * 2f * MathF.PI;
            pts[i] = new Vector2(center.X + MathF.Cos(a) * rx, center.Y + MathF.Sin(a) * ry);
        }
        return pts;
    }

    private static Vector2[] ClosePolyline(Vector2[] openPolygon)
    {
        var closed = new Vector2[openPolygon.Length + 1];
        Array.Copy(openPolygon, closed, openPolygon.Length);
        closed[openPolygon.Length] = openPolygon[0];
        return closed;
    }

    private static Vector2[] BuildDishRipple(Vector2 center)
    {
        const int steps = 12;
        var pts = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var t = -1f + 2f * (i / (float)steps);
            var x = center.X + t * 6.8f;
            var y = center.Y + 0.55f + MathF.Sin(t * MathF.PI) * 0.75f;
            pts[i] = new Vector2(x, y);
        }
        return pts;
    }
}

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuDiceBadgeReadyPatch
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NMainMenu __instance) =>
        UiInjectionGuard.Run("MainMenuDiceBadgeReadyPatch.Postfix", () =>
            MainMenuDiceBadge.Attach(__instance));
}
