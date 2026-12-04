using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

/// <summary>
/// Lazy-created bilingual (ZH / EN) update announcement panel opened by left-clicking the
/// main-menu dice badge. Created on first click, freed via QueueFree() on close, and reads
/// embedded announcement Markdown only when opened. Uses game locale font substitution and
/// version tab pagination (only the active version's RichTextLabel is constructed).
/// Uses plain native Godot Controls and signals only (no Godot virtual method overrides).
/// </summary>
internal sealed class MainMenuAnnouncementPanel
{
    internal const string OverlayName = "STS2MainMenuAnnouncementOverlay";
    internal const string BackdropName = "STS2MainMenuAnnouncementBackdrop";
    internal const string DiceHitboxName = "STS2MainMenuAnnouncementDiceHitbox";
    internal const string PanelName = "STS2MainMenuAnnouncementPanel";

    private const string KreonRegularPath = "res://themes/kreon_regular_shared.tres";
    private const string KreonBoldPath = "res://themes/kreon_bold_shared.tres";

    private const int OuterMarginLeft = 16;
    private const int OuterMarginRight = 14;
    private const int OuterMarginTop = 14;
    private const int OuterMarginBottom = 14;
    private const int ScrollContentRightMargin = 10;

    // Aligned with main-menu font sizes (3 tiers: section 20, version 18, body/tabs/buttons 16).
    private const int SectionHeadingFontSize = 20;
    private const int VersionHeadingFontSize = 18;
    private const int BodyFontSize = 16;

    private static readonly ReloadingReferenceCache<Font> KreonRegularCache = new();
    private static readonly ReloadingReferenceCache<Font> KreonBoldCache = new();
    private static int _localeFontFallbackLogged;

    private static readonly Color PanelBgColor = new(0.08f, 0.08f, 0.11f, 0.94f);
    private static readonly Color PanelBorderColor = new(0.91f, 0.864f, 0.746f, 0.42f);
    private static readonly Color SectionHeadingColor = new(0.97f, 0.92f, 0.78f, 0.98f);
    private static readonly Color VersionHeadingColor = new(0.95f, 0.86f, 0.62f, 0.98f);
    private static readonly Color CategoryHeadingColor = new(0.84f, 0.77f, 0.60f, 0.96f);
    private static readonly Color BodyTextColor = new(0.92f, 0.89f, 0.82f, 0.94f);
    private static readonly Color BulletMarkColor = new(0.88f, 0.81f, 0.64f, 0.88f);
    private static readonly Color DividerColor = new(0.91f, 0.864f, 0.746f, 0.26f);
    private static readonly Color SubtleDividerColor = new(0.91f, 0.864f, 0.746f, 0.14f);

    private static readonly Color TabActiveBg = new(0.34f, 0.29f, 0.19f, 0.96f);
    private static readonly Color TabActiveBorder = new(0.98f, 0.90f, 0.66f, 0.95f);
    private static readonly Color TabActiveText = new(1f, 0.97f, 0.86f, 1f);
    private static readonly Color TabInactiveBg = new(0.13f, 0.12f, 0.17f, 0.90f);
    private static readonly Color TabInactiveHoverBg = new(0.21f, 0.19f, 0.25f, 0.95f);
    private static readonly Color TabInactiveBorder = new(0.91f, 0.864f, 0.746f, 0.30f);
    private static readonly Color TabInactiveHoverBorder = new(0.95f, 0.90f, 0.78f, 0.65f);
    private static readonly Color TabInactiveText = new(0.84f, 0.80f, 0.72f, 0.90f);

    private readonly NMainMenu _menu;
    private readonly Control _badgeRoot;
    private readonly Control _diceCanvas;
    private readonly Action _onDiceClicked;
    private readonly Action _onClosed;

    private readonly Control _overlay;
    private readonly Control _backdrop;
    private readonly Control _diceHitbox;
    private readonly PanelContainer _panel;
    private readonly VBoxContainer _headerBox;
    private readonly ScrollContainer _bodyScroll;
    private readonly VBoxContainer _versionBodyHost;
    private readonly List<Button> _tabButtons = [];
    private readonly AnnouncementPagedDocument _pages;

    private RichTextLabel? _currentVersionLabel;
    private int _selectedVersionIndex = -1;
    private bool _resetScrollOnNextFit;
    private Window? _window;
    private bool _closed;

    private bool Alive => !_closed && GodotObject.IsInstanceValid(_overlay) && _overlay.IsInsideTree();

    private static Font? KreonRegular => KreonRegularCache.Get(
        static () => ResourceLoader.Load<Font>(KreonRegularPath),
        static font => GodotObject.IsInstanceValid(font));

    private static Font? KreonBold => KreonBoldCache.Get(
        static () => ResourceLoader.Load<Font>(KreonBoldPath),
        static font => GodotObject.IsInstanceValid(font));

    private MainMenuAnnouncementPanel(
        NMainMenu menu,
        Control badgeRoot,
        Control diceCanvas,
        Action onDiceClicked,
        Action onClosed)
    {
        _menu = menu;
        _badgeRoot = badgeRoot;
        _diceCanvas = diceCanvas;
        _onDiceClicked = onDiceClicked;
        _onClosed = onClosed;

        var language = ResolveCurrentLanguage();
        var strings = AnnouncementPolicy.GetUiStrings(language);
        var markdown = AnnouncementPolicy.TryLoadForLanguage(typeof(MainMenuAnnouncementPanel).Assembly, language);
        var document = AnnouncementPolicy.ParseDocument(markdown);
        _pages = AnnouncementPolicy.SplitIntoPages(document, strings);

        _overlay = new Control
        {
            Name = OverlayName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            ZIndex = 40
        };
        _overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // Full-menu transparent backdrop catches and eats any click outside the panel.
        _backdrop = new Control
        {
            Name = BackdropName,
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None
        };
        _backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _overlay.AddChild(_backdrop);

        // Dedicated hotspot directly over the dice so clicking the dice again triggers fast-spin
        // and closes the panel without showing the hover tooltip or double-toggling.
        _diceHitbox = new Control
        {
            Name = DiceHitboxName,
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        _overlay.AddChild(_diceHitbox);

        _panel = new PanelContainer
        {
            Name = PanelName,
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None,
            ClipContents = true
        };
        _panel.AddThemeStyleboxOverride("panel", BuildPanelStyle());
        _overlay.AddChild(_panel);

        var outerMargin = new MarginContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        outerMargin.AddThemeConstantOverride("margin_left", OuterMarginLeft);
        outerMargin.AddThemeConstantOverride("margin_right", OuterMarginRight);
        outerMargin.AddThemeConstantOverride("margin_top", OuterMarginTop);
        outerMargin.AddThemeConstantOverride("margin_bottom", OuterMarginBottom);
        _panel.AddChild(outerMargin);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        rootVBox.AddThemeConstantOverride("separation", 8);
        outerMargin.AddChild(rootVBox);

        // Fixed top section: Author's Note (with action buttons) + Updates heading + version tabs.
        _headerBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        _headerBox.AddThemeConstantOverride("separation", 6);
        rootVBox.AddChild(_headerBox);

        _bodyScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        StyleScrollBar(_bodyScroll.GetVScrollBar());
        rootVBox.AddChild(_bodyScroll);

        var scrollPadding = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        scrollPadding.AddThemeConstantOverride("margin_right", ScrollContentRightMargin);
        _bodyScroll.AddChild(scrollPadding);

        _versionBodyHost = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        _versionBodyHost.AddThemeConstantOverride("separation", 6);
        scrollPadding.AddChild(_versionBodyHost);

        BuildHeaderAndInitialPage(document, strings);

        _backdrop.GuiInput += OnBackdropGuiInput;
        _diceHitbox.GuiInput += OnDiceHitboxGuiInput;
        _panel.GuiInput += OnPanelGuiInput;
        _overlay.TreeExiting += Cleanup;

        _menu.AddChild(_overlay);
        _window = _overlay.GetWindow();
        if (_window != null && GodotObject.IsInstanceValid(_window))
        {
            _window.WindowInput += OnWindowInput;
        }

        Reposition();
        Callable.From(FitPanelHeightDeferred).CallDeferred();
    }

    internal static MainMenuAnnouncementPanel? Open(
        NMainMenu menu,
        Control badgeRoot,
        Control diceCanvas,
        Action onDiceClicked,
        Action onClosed)
    {
        if (!GodotObject.IsInstanceValid(menu) || !GodotObject.IsInstanceValid(badgeRoot) ||
            !GodotObject.IsInstanceValid(diceCanvas))
        {
            return null;
        }

        try
        {
            var started = Stopwatch.GetTimestamp();
            var panel = new MainMenuAnnouncementPanel(menu, badgeRoot, diceCanvas, onDiceClicked, onClosed);
            ModLog.Info($"[更新公告] 同步构建 {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms。");
            return panel;
        }
        catch (Exception ex)
        {
            ModLog.Warn("[更新公告] 创建公告面板失败：" + ex.GetBaseException().Message);
            return null;
        }
    }

    internal static void ApplyLocaleFont(Control control, FontType fontType, string themeFontName = "font")
    {
        var baseFont = (fontType == FontType.Bold ? KreonBold : KreonRegular) ?? ContextualSkinControls.GameFont;
        if (baseFont != null)
        {
            control.AddThemeFontOverride(themeFontName, baseFont);
        }

        try
        {
            FontControlUtils.ApplyLocaleFontSubstitution(control, fontType, themeFontName);
        }
        catch (Exception ex)
        {
            if (baseFont == null && ContextualSkinControls.GameFont is { } fallback)
            {
                control.AddThemeFontOverride(themeFontName, fallback);
            }

            if (Interlocked.Exchange(ref _localeFontFallbackLogged, 1) == 0)
            {
                ModLog.Warn("[更新公告] 区域字体替换失败，已保留基础字体：" + ex.GetBaseException().Message);
            }
        }
    }

    private static void ApplyLocaleRichTextFonts(RichTextLabel label)
    {
        ApplyLocaleFont(label, FontType.Regular, "normal_font");
        ApplyLocaleFont(label, FontType.Bold, "bold_font");
        ApplyLocaleFont(label, FontType.Italic, "italics_font");
        ApplyLocaleFont(label, FontType.Bold, "bold_italics_font");
    }

    internal void Reposition()
    {
        if (!Alive || !GodotObject.IsInstanceValid(_menu) || !GodotObject.IsInstanceValid(_badgeRoot))
        {
            return;
        }

        var menuSize = _menu.Size;
        if (!menuSize.IsFinite() || menuSize.X <= 1f || menuSize.Y <= 1f)
        {
            return;
        }

        var badgePos = ReadMenuLocalPosition(_badgeRoot);
        var bounds = AnnouncementPolicy.ComputePanelBounds(menuSize.X, menuSize.Y, badgePos.X, badgePos.Y);
        _panel.Position = new Vector2(bounds.Left, bounds.Top);
        _panel.Size = new Vector2(bounds.Width, bounds.MaxHeight);

        PositionDiceHitbox();
    }

    internal void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        Cleanup();
        if (GodotObject.IsInstanceValid(_overlay))
        {
            _overlay.Visible = false;
            _overlay.QueueFree();
        }

        _onClosed();
    }

    private void BuildHeaderAndInitialPage(AnnouncementDocument document, AnnouncementUiStrings strings)
    {
        if (document.Sections.Count == 0)
        {
            _headerBox.AddChild(CreateWrappedLabel(strings.LoadFailed, BodyFontSize, BodyTextColor, FontType.Regular));
            _bodyScroll.Visible = false;
            return;
        }

        // 1. Fixed Author's Note + action buttons.
        _headerBox.AddChild(CreateWrappedLabel(_pages.AuthorHeading, SectionHeadingFontSize, SectionHeadingColor, FontType.Bold));
        foreach (var element in _pages.AuthorElements)
        {
            _headerBox.AddChild(CreateWrappedLabel(element.Text, BodyFontSize, BodyTextColor, FontType.Regular));
        }

        _headerBox.AddChild(CreateSpacer(2));
        _headerBox.AddChild(BuildActionButtons(strings));
        _headerBox.AddChild(CreateSpacer(4));
        _headerBox.AddChild(CreateDivider(DividerColor));
        _headerBox.AddChild(CreateSpacer(2));

        // 2. Updates heading + wrapping row of version tabs (newest first).
        _headerBox.AddChild(CreateWrappedLabel(_pages.UpdatesHeading, SectionHeadingFontSize, SectionHeadingColor, FontType.Bold));

        if (_pages.Versions.Count == 0)
        {
            _bodyScroll.Visible = false;
            return;
        }

        var tabFlow = new HFlowContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        tabFlow.AddThemeConstantOverride("h_separation", 6);
        tabFlow.AddThemeConstantOverride("v_separation", 6);
        _headerBox.AddChild(tabFlow);

        for (var i = 0; i < _pages.Versions.Count; i++)
        {
            var versionIndex = i;
            var tabButton = CreateVersionTabButton(_pages.Versions[i].TabLabel, () => SelectVersion(versionIndex));
            tabFlow.AddChild(tabButton);
            _tabButtons.Add(tabButton);
        }

        _headerBox.AddChild(CreateSpacer(2));
        _headerBox.AddChild(CreateDivider(SubtleDividerColor));

        // 3. Build ONLY the newest version initially.
        SelectVersion(0, deferHeightFit: false);
    }

    private void SelectVersion(int index, bool deferHeightFit = true)
    {
        if (index < 0 || index >= _pages.Versions.Count || index == _selectedVersionIndex)
        {
            return;
        }

        // Free previous version body nodes before building the newly selected version.
        foreach (var child in _versionBodyHost.GetChildren())
        {
            _versionBodyHost.RemoveChild(child);
            child.QueueFree();
        }
        _currentVersionLabel = null;

        _selectedVersionIndex = index;
        var versionLabel = CreateVersionLabel(_pages.Versions[index].Elements);
        _versionBodyHost.AddChild(versionLabel);
        _currentVersionLabel = versionLabel;

        UpdateTabStyles();
        _bodyScroll.ScrollVertical = 0;
        _resetScrollOnNextFit = true;

        if (deferHeightFit && Alive)
        {
            Callable.From(FitPanelHeightDeferred).CallDeferred();
        }
    }

    private void UpdateTabStyles()
    {
        for (var i = 0; i < _tabButtons.Count; i++)
        {
            var button = _tabButtons[i];
            if (!GodotObject.IsInstanceValid(button))
            {
                continue;
            }

            var active = i == _selectedVersionIndex;
            ApplyVersionTabVisual(button, active);
        }
    }

    private void FitPanelHeightDeferred()
    {
        if (!Alive || !GodotObject.IsInstanceValid(_menu) || !GodotObject.IsInstanceValid(_badgeRoot) ||
            !GodotObject.IsInstanceValid(_panel) || !GodotObject.IsInstanceValid(_headerBox))
        {
            return;
        }

        var menuSize = _menu.Size;
        if (!menuSize.IsFinite() || menuSize.X <= 1f || menuSize.Y <= 1f)
        {
            return;
        }

        var badgePos = ReadMenuLocalPosition(_badgeRoot);
        var bounds = AnnouncementPolicy.ComputePanelBounds(menuSize.X, menuSize.Y, badgePos.X, badgePos.Y);

        var headerHeight = _headerBox.GetCombinedMinimumSize().Y;
        var bodyHeight = 0f;
        if (_bodyScroll.Visible)
        {
            var labelHeight = _currentVersionLabel != null && GodotObject.IsInstanceValid(_currentVersionLabel)
                ? _currentVersionLabel.GetContentHeight()
                : 0f;
            var hostHeight = GodotObject.IsInstanceValid(_versionBodyHost)
                ? _versionBodyHost.GetCombinedMinimumSize().Y
                : 0f;
            bodyHeight = MathF.Max(labelHeight, hostHeight);
        }

        var naturalHeight = headerHeight + bodyHeight + OuterMarginTop + OuterMarginBottom + 24f;
        if (naturalHeight > 40f && float.IsFinite(naturalHeight))
        {
            var (top, height) = AnnouncementPolicy.FitHeight(bounds, badgePos.Y, naturalHeight, menuSize.Y);
            _panel.Position = new Vector2(bounds.Left, top);
            _panel.Size = new Vector2(bounds.Width, height);
        }

        if (_resetScrollOnNextFit && GodotObject.IsInstanceValid(_bodyScroll))
        {
            _resetScrollOnNextFit = false;
            _bodyScroll.ScrollVertical = 0;
        }

        PositionDiceHitbox();
    }

    private void PositionDiceHitbox()
    {
        if (!GodotObject.IsInstanceValid(_diceHitbox) || !GodotObject.IsInstanceValid(_diceCanvas))
        {
            return;
        }

        var dicePos = ReadMenuLocalPosition(_diceCanvas);
        var diceSize = _diceCanvas.Size;
        if (!diceSize.IsFinite() || diceSize.X <= 1f || diceSize.Y <= 1f)
        {
            diceSize = new Vector2(64f, 64f);
        }

        _diceHitbox.Position = dicePos;
        _diceHitbox.Size = diceSize;
    }

    private Vector2 ReadMenuLocalPosition(Control control)
    {
        var menuTransform = _menu.GetGlobalTransformWithCanvas();
        if (menuTransform.IsFinite() && !Mathf.IsZeroApprox(menuTransform.Determinant()))
        {
            var xform = menuTransform.AffineInverse() * control.GetGlobalTransformWithCanvas();
            var pos = xform * Vector2.Zero;
            if (pos.IsFinite())
            {
                return pos;
            }
        }

        return control.Position;
    }

    private HBoxContainer BuildActionButtons(AnnouncementUiStrings strings)
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        row.AddThemeConstantOverride("separation", 10);

        Button? copyButton = null;
        copyButton = CreateActionButton(strings.CopyEmail, () => OnCopyEmailPressed(copyButton!, strings));
        row.AddChild(copyButton);

        var openLogsButton = CreateActionButton(strings.OpenLogsFolder, OnOpenLogsPressed);
        row.AddChild(openLogsButton);

        return row;
    }

    private void OnCopyEmailPressed(Button button, AnnouncementUiStrings strings)
    {
        try
        {
            DisplayServer.ClipboardSet(AnnouncementPolicy.AuthorEmail);
            button.Text = strings.EmailCopied;
            var tree = _overlay.GetTree();
            if (tree != null)
            {
                tree.CreateTimer(1.5, true, false, true).Timeout += () =>
                {
                    if (!Alive || !GodotObject.IsInstanceValid(button) || button.IsQueuedForDeletion())
                    {
                        return;
                    }

                    button.Text = strings.CopyEmail;
                };
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("[更新公告] 复制邮箱失败：" + ex.GetBaseException().Message);
        }
    }

    private static void OnOpenLogsPressed()
    {
        try
        {
            var userDataDir = OS.GetUserDataDir();
            var targetDir = AnnouncementPolicy.ResolveLogsFolder(userDataDir, Directory.Exists);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                var openPath = Path.IsPathRooted(targetDir) ? Path.GetFullPath(targetDir) : targetDir;
                OS.ShellOpen(openPath);
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("[更新公告] 打开日志文件夹失败：" + ex.GetBaseException().Message);
        }
    }

    private void OnBackdropGuiInput(InputEvent inputEvent)
    {
        if (!Alive)
        {
            return;
        }

        if (inputEvent is InputEventMouseButton mouseButton)
        {
            if (mouseButton.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or
                MouseButton.WheelLeft or MouseButton.WheelRight)
            {
                _backdrop.AcceptEvent();
                return;
            }

            if (mouseButton.Pressed && mouseButton.ButtonIndex is MouseButton.Left or MouseButton.Right or MouseButton.Middle)
            {
                if (GodotObject.IsInstanceValid(_panel) &&
                    _panel.GetGlobalRect().HasPoint(_panel.GetGlobalMousePosition()))
                {
                    return;
                }

                _backdrop.AcceptEvent();
                _overlay.GetViewport()?.SetInputAsHandled();
                Close();
            }
        }
    }

    private void OnDiceHitboxGuiInput(InputEvent inputEvent)
    {
        if (!Alive)
        {
            return;
        }

        if (inputEvent is InputEventMouseButton { Pressed: true } mouseButton)
        {
            if (mouseButton.ButtonIndex == MouseButton.Left)
            {
                _diceHitbox.AcceptEvent();
                _overlay.GetViewport()?.SetInputAsHandled();
                _onDiceClicked();
                Close();
            }
            else if (mouseButton.ButtonIndex is MouseButton.Right or MouseButton.Middle)
            {
                _diceHitbox.AcceptEvent();
                _overlay.GetViewport()?.SetInputAsHandled();
                Close();
            }
        }
    }

    private void OnPanelGuiInput(InputEvent inputEvent)
    {
        if (!Alive)
        {
            return;
        }

        if (inputEvent is InputEventMouseButton { Pressed: true })
        {
            _panel.AcceptEvent();
        }
    }

    private void OnWindowInput(InputEvent inputEvent)
    {
        if (!Alive)
        {
            return;
        }

        if (MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer.Instance?.OpenModal != null)
        {
            Close();
            return;
        }

        var isEscape =
            inputEvent is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } ||
            (inputEvent.IsActionPressed("ui_cancel") && !inputEvent.IsEcho());

        if (isEscape)
        {
            if (GodotObject.IsInstanceValid(_window))
            {
                _window!.SetInputAsHandled();
            }
            _overlay.GetViewport()?.SetInputAsHandled();
            Close();
        }
    }

    private void Cleanup()
    {
        if (GodotObject.IsInstanceValid(_window))
        {
            _window!.WindowInput -= OnWindowInput;
        }
        _window = null;

        if (GodotObject.IsInstanceValid(_backdrop))
        {
            _backdrop.GuiInput -= OnBackdropGuiInput;
        }
        if (GodotObject.IsInstanceValid(_diceHitbox))
        {
            _diceHitbox.GuiInput -= OnDiceHitboxGuiInput;
        }
        if (GodotObject.IsInstanceValid(_panel))
        {
            _panel.GuiInput -= OnPanelGuiInput;
        }
        if (GodotObject.IsInstanceValid(_overlay))
        {
            _overlay.TreeExiting -= Cleanup;
        }

        _tabButtons.Clear();
        _currentVersionLabel = null;
    }

    private static string ResolveCurrentLanguage()
    {
        try
        {
            var raw = LocManager.Instance?.Language;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return raw;
            }
        }
        catch
        {
            // Fall through to ModLocalization.CurrentLanguage.
        }

        return ModLocalization.CurrentLanguage;
    }

    private static Label CreateWrappedLabel(string text, int fontSize, Color color, FontType fontType)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(1f, 0f)
        };
        ApplyLocaleFont(label, fontType);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static RichTextLabel CreateVersionLabel(IReadOnlyList<AnnouncementElement> elements)
    {
        var label = new RichTextLabel
        {
            BbcodeEnabled = false,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(1f, 0f),
            TabSize = 2
        };
        ApplyLocaleRichTextFonts(label);
        label.AddThemeFontSizeOverride("normal_font_size", BodyFontSize);
        label.AddThemeFontSizeOverride("bold_font_size", BodyFontSize);
        label.AddThemeFontSizeOverride("italics_font_size", BodyFontSize);
        label.AddThemeFontSizeOverride("bold_italics_font_size", BodyFontSize);
        label.AddThemeColorOverride("default_color", BodyTextColor);
        label.AddThemeConstantOverride("line_separation", 6);

        var inList = false;
        for (var index = 0; index < elements.Count; index++)
        {
            var element = elements[index];
            var isBullet = element.Kind == AnnouncementElementKind.Bullet;
            if (inList && !isBullet)
            {
                label.Pop();
                label.Pop();
                inList = false;
            }

            if (index > 0)
            {
                label.Newline();
            }

            if (isBullet && !inList)
            {
                label.PushColor(BulletMarkColor);
                label.PushList(1, RichTextLabel.ListType.Dots, false, "•");
                inList = true;
            }

            var isVersion = element.Kind == AnnouncementElementKind.VersionHeading;
            var isCategory = element.Kind == AnnouncementElementKind.CategoryHeading;
            if (isVersion)
            {
                label.PushBold();
                label.PushFontSize(VersionHeadingFontSize);
            }
            else if (isCategory)
            {
                label.PushBold();
            }

            label.PushColor(element.Kind switch
            {
                AnnouncementElementKind.VersionHeading => VersionHeadingColor,
                AnnouncementElementKind.CategoryHeading => CategoryHeadingColor,
                _ => BodyTextColor
            });
            label.AddText(element.Text);
            label.Pop();

            if (isVersion)
            {
                label.Pop();
                label.Pop();
            }
            else if (isCategory)
            {
                label.Pop();
            }
        }

        if (inList)
        {
            label.Pop();
            label.Pop();
        }

        return label;
    }

    private static Button CreateVersionTabButton(string text, Action pressed)
    {
        var button = new Button
        {
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(0f, 30f)
        };
        button.AddThemeFontSizeOverride("font_size", BodyFontSize);
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        ApplyVersionTabVisual(button, active: false);
        button.Pressed += pressed;
        return button;
    }

    private static void ApplyVersionTabVisual(Button button, bool active)
    {
        ApplyLocaleFont(button, active ? FontType.Bold : FontType.Regular);
        if (active)
        {
            button.AddThemeColorOverride("font_color", TabActiveText);
            button.AddThemeColorOverride("font_hover_color", TabActiveText);
            button.AddThemeColorOverride("font_pressed_color", TabActiveText);
            var activeStyle = BuildTabStyle(TabActiveBg, TabActiveBorder, borderWidth: 2);
            button.AddThemeStyleboxOverride("normal", activeStyle);
            button.AddThemeStyleboxOverride("hover", activeStyle);
            button.AddThemeStyleboxOverride("pressed", activeStyle);
        }
        else
        {
            button.AddThemeColorOverride("font_color", TabInactiveText);
            button.AddThemeColorOverride("font_hover_color", TabActiveText);
            button.AddThemeColorOverride("font_pressed_color", TabActiveText);
            button.AddThemeStyleboxOverride("normal", BuildTabStyle(TabInactiveBg, TabInactiveBorder, borderWidth: 1));
            button.AddThemeStyleboxOverride("hover", BuildTabStyle(TabInactiveHoverBg, TabInactiveHoverBorder, borderWidth: 1));
            button.AddThemeStyleboxOverride("pressed", BuildTabStyle(TabActiveBg, TabActiveBorder, borderWidth: 1));
        }
    }

    private static Button CreateActionButton(string text, Action pressed)
    {
        var button = new Button
        {
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(0f, 32f)
        };
        ApplyLocaleFont(button, FontType.Regular);
        button.AddThemeFontSizeOverride("font_size", BodyFontSize);
        button.AddThemeColorOverride("font_color", new Color(0.95f, 0.91f, 0.81f, 0.96f));
        button.AddThemeColorOverride("font_hover_color", new Color(1f, 0.96f, 0.86f, 1f));
        button.AddThemeColorOverride("font_pressed_color", new Color(0.90f, 0.85f, 0.72f, 0.96f));

        button.AddThemeStyleboxOverride("normal", BuildButtonStyle(
            new Color(0.15f, 0.14f, 0.19f, 0.94f),
            new Color(0.91f, 0.864f, 0.746f, 0.42f)));
        button.AddThemeStyleboxOverride("hover", BuildButtonStyle(
            new Color(0.23f, 0.21f, 0.27f, 0.96f),
            new Color(0.96f, 0.91f, 0.79f, 0.78f)));
        button.AddThemeStyleboxOverride("pressed", BuildButtonStyle(
            new Color(0.11f, 0.10f, 0.14f, 0.98f),
            new Color(0.96f, 0.91f, 0.79f, 0.90f)));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        button.Pressed += pressed;
        return button;
    }

    private static StyleBoxFlat BuildPanelStyle() => new()
    {
        BgColor = PanelBgColor,
        BorderColor = PanelBorderColor,
        BorderWidthLeft = 1,
        BorderWidthTop = 1,
        BorderWidthRight = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 8,
        CornerRadiusTopRight = 8,
        CornerRadiusBottomLeft = 8,
        CornerRadiusBottomRight = 8
    };

    private static StyleBoxFlat BuildButtonStyle(Color bg, Color border) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = 1,
        BorderWidthTop = 1,
        BorderWidthRight = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 5,
        CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 5,
        CornerRadiusBottomRight = 5,
        ContentMarginLeft = 12,
        ContentMarginRight = 12,
        ContentMarginTop = 5,
        ContentMarginBottom = 5
    };

    private static StyleBoxFlat BuildTabStyle(Color bg, Color border, int borderWidth) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = 5,
        CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 5,
        CornerRadiusBottomRight = 5,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 4,
        ContentMarginBottom = 4
    };

    private static void StyleScrollBar(VScrollBar? scrollBar)
    {
        if (scrollBar == null || !GodotObject.IsInstanceValid(scrollBar))
        {
            return;
        }

        scrollBar.CustomMinimumSize = new Vector2(8f, 0f);
        scrollBar.AddThemeStyleboxOverride("scroll", new StyleBoxFlat
        {
            BgColor = new Color(0.91f, 0.864f, 0.746f, 0.08f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        });
        scrollBar.AddThemeStyleboxOverride("grabber", new StyleBoxFlat
        {
            BgColor = new Color(0.91f, 0.864f, 0.746f, 0.34f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        });
        scrollBar.AddThemeStyleboxOverride("grabber_highlight", new StyleBoxFlat
        {
            BgColor = new Color(0.95f, 0.91f, 0.80f, 0.56f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        });
        scrollBar.AddThemeStyleboxOverride("grabber_pressed", new StyleBoxFlat
        {
            BgColor = new Color(0.97f, 0.93f, 0.83f, 0.74f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        });
    }

    private static ColorRect CreateDivider(Color color) => new()
    {
        Color = color,
        CustomMinimumSize = new Vector2(0f, 1f),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        FocusMode = Control.FocusModeEnum.None
    };

    private static Control CreateSpacer(float height) => new()
    {
        CustomMinimumSize = new Vector2(0f, height),
        MouseFilter = Control.MouseFilterEnum.Ignore,
        FocusMode = Control.FocusModeEnum.None
    };
}
