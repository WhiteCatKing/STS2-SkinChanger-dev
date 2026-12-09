using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

/// <summary>
/// Inserts two native-styled tickbox rows directly above the Credits row (falling back to the
/// bottom of the game's General settings tab if Credits cannot be located) so players can restore
/// or hide the pause-menu Appearance and Background entries without relying solely on the hidden
/// corner checkboxes.
/// </summary>
internal static class SettingsScreenEntryToggles
{
    internal const string AppearanceDividerName = "SkinChangerPauseAppearanceDivider";
    internal const string AppearanceRowName = "SkinChangerPauseAppearanceEntry";
    internal const string BackgroundDividerName = "SkinChangerPauseBackgroundDivider";
    internal const string BackgroundRowName = "SkinChangerPauseBackgroundEntry";
    internal const string CreditsRowName = "Credits";
    internal const string LabelNodeName = "Label";
    internal const string TickboxNodeName = "SettingsTickbox";
    internal const string TickboxVisualsNodeName = "TickboxVisuals";
    internal const string SelectionReticleNodeName = "SelectionReticle";

    private static readonly string[] MarginThemeConstants =
    [
        "margin_left",
        "margin_top",
        "margin_right",
        "margin_bottom"
    ];

    private static readonly MethodInfo? RefreshPanelSizeMethod =
        AccessTools.Method(typeof(NSettingsPanel), "RefreshSize");

    private static readonly MethodInfo? UpdatePanelNavigationMethod =
        AccessTools.Method(typeof(NSettingsPanel), "UpdateNavigation");

    internal static void Attach(NSettingsScreen? settingsScreen)
    {
        if (settingsScreen == null)
        {
            return;
        }

        try
        {
            var generalPanel = settingsScreen.GetNodeOrNull<NSettingsPanel>("%GeneralSettings");
            var content = generalPanel?.Content ?? generalPanel?.GetNodeOrNull<VBoxContainer>("VBoxContainer");
            if (generalPanel == null || content == null)
            {
                ModLog.Warn("[游戏设置] 未找到 %GeneralSettings 或其 VBoxContainer，跳过注入暂停菜单入口开关。");
                return;
            }

            var existingAppearance = content.GetNodeOrNull<Control>(AppearanceRowName);
            var existingBackground = content.GetNodeOrNull<Control>(BackgroundRowName);
            if (existingAppearance != null && existingBackground != null)
            {
                SyncRow(existingAppearance);
                SyncRow(existingBackground);
                if (EnsureOrder(content, warnIfAnchorMissing: false))
                {
                    RefreshPanelLayout(generalPanel);
                }

                return;
            }

            if (!TryFindTemplate(content, out var template))
            {
                ModLog.Warn("[游戏设置] 未找到可用的原生勾选行模板，跳过注入暂停菜单入口开关。");
                return;
            }

            var createdAny = false;
            createdAny |= EnsureRow(
                settingsScreen,
                content,
                template,
                AppearanceDividerName,
                AppearanceRowName,
                ModText.SettingsShowPauseAppearanceEntry,
                isAppearance: true);
            createdAny |= EnsureRow(
                settingsScreen,
                content,
                template,
                BackgroundDividerName,
                BackgroundRowName,
                ModText.SettingsShowPauseBackgroundEntry,
                isAppearance: false);

            var reordered = EnsureOrder(content, warnIfAnchorMissing: createdAny);
            if (createdAny || reordered)
            {
                RefreshPanelLayout(generalPanel);
            }
        }
        catch (Exception exception)
        {
            ModLog.Error("添加或刷新游戏设置页暂停菜单入口开关失败：" + exception);
        }
    }

    private static bool EnsureRow(
        NSettingsScreen settingsScreen,
        VBoxContainer content,
        TickboxRowTemplate template,
        string dividerName,
        string rowName,
        ModText labelText,
        bool isAppearance)
    {
        var existingRow = content.GetNodeOrNull<Control>(rowName);
        if (existingRow != null)
        {
            SyncRow(existingRow);
            return false;
        }

        if (template.Divider != null && content.GetNodeOrNull<Control>(dividerName) == null)
        {
            var divider = DuplicateControl(template.Divider);
            divider.Name = dividerName;
            divider.UniqueNameInOwner = false;
            divider.Visible = true;
            content.AddChild(divider);
        }

        // Build a clean MarginContainer with the template's sizing and margins rather than
        // duplicating the template container itself, because vanilla setting rows attach
        // setting-specific hover-tip scripts (e.g. NFastModeHoverTip) to their MarginContainer.
        var row = CreateRowContainer();
        row.Name = rowName;
        CopyRowContainerLayout(template.Row, row);

        var label = DuplicateLabel(template.Label);
        label.Name = LabelNodeName;
        label.UniqueNameInOwner = false;
        label.Modulate = Colors.White;
        row.AddChild(label);
        ModLocalization.Bind(label, () => label.Text = ModLocalization.Get(labelText));

        var tickbox = BuildTickbox(settingsScreen, template, isAppearance);
        row.AddChild(tickbox);

        content.AddChild(row);
        tickbox.SyncFromConfig();
        return true;
    }

    private static SettingsScreenEntryTickbox BuildTickbox(
        NSettingsScreen settingsScreen,
        TickboxRowTemplate template,
        bool isAppearance)
    {
        var tickbox = CreateTickboxInstance();
        tickbox.Name = TickboxNodeName;
        tickbox.Configure(settingsScreen, isAppearance);
        CopyTickboxLayout(template.Tickbox, tickbox);

        var visuals = DuplicateControl(template.Visuals);
        visuals.Name = TickboxVisualsNodeName;
        visuals.UniqueNameInOwner = false;
        visuals.Scale = Vector2.One;
        if (visuals.Material is ShaderMaterial shaderMaterial)
        {
            var clonedMaterial = (ShaderMaterial)shaderMaterial.Duplicate();
            clonedMaterial.SetShaderParameter("v", 1.0f);
            visuals.Material = clonedMaterial;
        }

        tickbox.AddChild(visuals);
        visuals.Owner = tickbox;
        visuals.UniqueNameInOwner = true;

        var reticle = DuplicateControl(template.Reticle);
        reticle.Name = SelectionReticleNodeName;
        reticle.UniqueNameInOwner = false;
        tickbox.AddChild(reticle);

        return tickbox;
    }

    private static bool TryFindTemplate(VBoxContainer content, out TickboxRowTemplate template)
    {
        template = default;
        Control? lastDivider = null;
        Control? foundRow = null;
        RichTextLabel? foundLabel = null;
        NSettingsTickbox? foundTickbox = null;
        Control? foundVisuals = null;
        Control? foundReticle = null;
        Control? matchedDivider = null;

        foreach (var child in EnumerateChildren(content))
        {
            if (child is ColorRect divider && !IsOwnNodeName(divider.Name))
            {
                lastDivider = divider;
                continue;
            }

            // Vanilla setting rows are MarginContainer nodes in settings_screen.tscn whose
            // attached hover-tip C# scripts inherit from Control rather than MarginContainer,
            // so match Control here instead of MarginContainer.
            if (foundRow != null || child is not Control row || IsOwnNodeName(row.Name))
            {
                continue;
            }

            var label = row.GetNodeOrNull<RichTextLabel>(LabelNodeName);
            var tickbox = FindNativeTickboxChild(row);
            if (label == null || tickbox == null)
            {
                continue;
            }

            var visuals = tickbox.GetNodeOrNull<Control>("%" + TickboxVisualsNodeName)
                ?? tickbox.GetNodeOrNull<Control>(TickboxVisualsNodeName);
            var ticked = visuals?.GetNodeOrNull<Control>("Ticked");
            var notTicked = visuals?.GetNodeOrNull<Control>("NotTicked");
            var reticle = tickbox.GetNodeOrNull<Control>(SelectionReticleNodeName);
            if (visuals == null || ticked == null || notTicked == null || reticle == null)
            {
                continue;
            }

            foundRow = row;
            foundLabel = label;
            foundTickbox = tickbox;
            foundVisuals = visuals;
            foundReticle = reticle;
            matchedDivider = lastDivider;
        }

        if (foundRow == null || foundLabel == null || foundTickbox == null ||
            foundVisuals == null || foundReticle == null)
        {
            return false;
        }

        template = new TickboxRowTemplate(
            foundRow,
            foundLabel,
            foundTickbox,
            foundVisuals,
            foundReticle,
            matchedDivider ?? lastDivider);
        return true;
    }

    private static NSettingsTickbox? FindNativeTickboxChild(Node row)
    {
        foreach (var child in EnumerateChildren(row))
        {
            if (child is NSettingsTickbox tickbox && tickbox is not SettingsScreenEntryTickbox)
            {
                return tickbox;
            }
        }

        return null;
    }

    private static bool IsOwnNodeName(StringName name)
    {
        var value = name.ToString();
        return value is AppearanceDividerName or AppearanceRowName
            or BackgroundDividerName or BackgroundRowName;
    }

    private static void SyncRow(Control row)
    {
        var tickbox = row.GetNodeOrNull<SettingsScreenEntryTickbox>(TickboxNodeName);
        if (tickbox == null)
        {
            foreach (var child in EnumerateChildren(row))
            {
                if (child is SettingsScreenEntryTickbox candidate)
                {
                    tickbox = candidate;
                    break;
                }
            }
        }

        tickbox?.SyncFromConfig();
    }

    private static void CopyRowContainerLayout(Control source, MarginContainer target)
    {
        target.CustomMinimumSize = source.CustomMinimumSize;
        target.SizeFlagsHorizontal = source.SizeFlagsHorizontal;
        target.SizeFlagsVertical = source.SizeFlagsVertical;
        target.Theme = source.Theme;
        target.MouseFilter = source.MouseFilter;
        foreach (var constantName in MarginThemeConstants)
        {
            if (source.HasThemeConstantOverride(constantName))
            {
                target.AddThemeConstantOverride(constantName, source.GetThemeConstant(constantName));
            }
        }
    }

    private static void CopyTickboxLayout(NSettingsTickbox source, SettingsScreenEntryTickbox target)
    {
        target.CustomMinimumSize = source.CustomMinimumSize;
        target.SizeFlagsHorizontal = source.SizeFlagsHorizontal;
        target.SizeFlagsVertical = source.SizeFlagsVertical;
        target.FocusMode = Control.FocusModeEnum.All;
        target.MouseFilter = source.MouseFilter;
        target.ProcessMode = source.ProcessMode;
    }

    private static bool EnsureOrder(VBoxContainer content, bool warnIfAnchorMissing)
    {
        var ownNodes = CollectOwnNodesInOrder(content);
        if (ownNodes.Count == 0)
        {
            return false;
        }

        var anchor = FindInsertionAnchor(content);
        if (anchor == null)
        {
            if (warnIfAnchorMissing)
            {
                ModLog.Warn("[游戏设置] 未找到「制作者名单」（Credits）行，暂停菜单入口开关回落追加到游戏设置末尾。");
            }

            return MoveNodesToEnd(content, ownNodes);
        }

        var moved = false;
        var targetAnchor = anchor;
        for (var index = ownNodes.Count - 1; index >= 0; index--)
        {
            moved |= MoveNodeImmediatelyBefore(content, ownNodes[index], targetAnchor);
            targetAnchor = ownNodes[index];
        }

        return moved;
    }

    private static Node? FindInsertionAnchor(VBoxContainer content)
    {
        var creditsRow = FindCreditsRow(content);
        if (creditsRow == null)
        {
            return null;
        }

        Node? previousNonOwn = null;
        foreach (var child in EnumerateChildren(content))
        {
            if (ReferenceEquals(child, creditsRow))
            {
                break;
            }

            if (!IsOwnNodeName(child.Name))
            {
                previousNonOwn = child;
            }
        }

        // Insert ahead of the divider directly preceding Credits (CreditsDivider in vanilla) so
        // the native "divider -> row" cadence stays intact with no double or missing dividers.
        return previousNonOwn is ColorRect ? previousNonOwn : creditsRow;
    }

    private static Control? FindCreditsRow(VBoxContainer content)
    {
        Control? byName = null;
        foreach (var child in EnumerateChildren(content))
        {
            if (child is not Control row || IsOwnNodeName(row.Name))
            {
                continue;
            }

            if (HasCreditsButtonChild(row))
            {
                return row;
            }

            if (byName == null && string.Equals(row.Name.ToString(), CreditsRowName, StringComparison.Ordinal))
            {
                byName = row;
            }
        }

        return byName;
    }

    private static bool HasCreditsButtonChild(Node row)
    {
        foreach (var child in EnumerateChildren(row))
        {
            if (child is NCreditsButton)
            {
                return true;
            }
        }

        return false;
    }

    private static List<Node> CollectOwnNodesInOrder(VBoxContainer content)
    {
        var ordered = new List<Node>(4);
        AddIfPresent(content, AppearanceDividerName, ordered);
        AddIfPresent(content, AppearanceRowName, ordered);
        AddIfPresent(content, BackgroundDividerName, ordered);
        AddIfPresent(content, BackgroundRowName, ordered);
        return ordered;
    }

    private static void AddIfPresent(Node parent, string childName, List<Node> target)
    {
        var node = parent.GetNodeOrNull<Node>(childName);
        if (node != null)
        {
            target.Add(node);
        }
    }

    private static bool MoveNodesToEnd(VBoxContainer content, List<Node> nodes)
    {
        var moved = false;
        var lastIndex = content.GetChildCount() - 1;
        if (lastIndex < 0)
        {
            return false;
        }

        var tail = nodes[^1];
        var tailIndex = IndexOfChild(content, tail);
        if (tailIndex >= 0 && tailIndex != lastIndex)
        {
            content.MoveChild(tail, lastIndex);
            moved = true;
        }

        var targetAnchor = tail;
        for (var index = nodes.Count - 2; index >= 0; index--)
        {
            moved |= MoveNodeImmediatelyBefore(content, nodes[index], targetAnchor);
            targetAnchor = nodes[index];
        }

        return moved;
    }

    private static bool MoveNodeImmediatelyBefore(Node parent, Node node, Node anchor)
    {
        var nodeIndex = IndexOfChild(parent, node);
        var anchorIndex = IndexOfChild(parent, anchor);
        if (nodeIndex < 0 || anchorIndex < 0 || nodeIndex == anchorIndex)
        {
            return false;
        }

        var desiredIndex = nodeIndex < anchorIndex ? anchorIndex - 1 : anchorIndex;
        if (nodeIndex == desiredIndex)
        {
            return false;
        }

        parent.MoveChild(node, desiredIndex);
        return true;
    }

    private static int IndexOfChild(Node parent, Node target)
    {
        var count = parent.GetChildCount();
        for (var index = 0; index < count; index++)
        {
            if (ReferenceEquals(parent.GetChild(index), target))
            {
                return index;
            }
        }

        return -1;
    }

    private static void RefreshPanelLayout(NSettingsPanel generalPanel)
    {
        TryRefreshPanelLayout(generalPanel);
        if (generalPanel.IsInsideTree())
        {
            Callable.From(() => TryRefreshPanelLayout(generalPanel)).CallDeferred();
        }
    }

    private static void TryRefreshPanelLayout(NSettingsPanel generalPanel)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(generalPanel))
            {
                return;
            }

            UpdatePanelNavigationMethod?.Invoke(generalPanel, null);
            RefreshPanelSizeMethod?.Invoke(generalPanel, null);
        }
        catch (Exception exception)
        {
            ModLog.Warn("[游戏设置] 刷新游戏设置面板布局或焦点导航失败：" + exception.GetBaseException().Message);
        }
    }

    internal static void SyncSiblingPauseMenus(NSettingsScreen? settingsScreen, bool isAppearance)
    {
        if (settingsScreen == null || !GodotObject.IsInstanceValid(settingsScreen))
        {
            return;
        }

        var parent = settingsScreen.GetParent();
        if (parent == null || !GodotObject.IsInstanceValid(parent))
        {
            return;
        }

        foreach (var sibling in EnumerateChildren(parent))
        {
            if (sibling is not NPauseMenu pauseMenu || !GodotObject.IsInstanceValid(pauseMenu))
            {
                continue;
            }

            if (isAppearance)
            {
                CharacterAppearancePauseMenu.Attach(pauseMenu);
            }
            else
            {
                BackgroundAppearancePauseMenu.Attach(pauseMenu);
            }

            PauseMenuEntryToggles.Attach(pauseMenu);
        }
    }

    private static IEnumerable<Node> EnumerateChildren(Node parent)
    {
        var count = parent.GetChildCount();
        for (var index = 0; index < count; index++)
        {
            yield return parent.GetChild(index);
        }
    }

    private const int SafeDuplicateFlags = (int)(
        Node.DuplicateFlags.Groups |
        Node.DuplicateFlags.Scripts |
        Node.DuplicateFlags.UseInstantiation);

    private static MarginContainer CreateRowContainer() => new();

    private static SettingsScreenEntryTickbox CreateTickboxInstance() => new();

    private static Control DuplicateControl(Control template) => (Control)template.Duplicate(SafeDuplicateFlags);

    private static RichTextLabel DuplicateLabel(RichTextLabel template) =>
        (RichTextLabel)template.Duplicate(SafeDuplicateFlags);

    private readonly record struct TickboxRowTemplate(
        Control Row,
        RichTextLabel Label,
        NSettingsTickbox Tickbox,
        Control Visuals,
        Control Reticle,
        Control? Divider);
}

internal partial class SettingsScreenEntryTickbox : NSettingsTickbox
{
    private WeakReference<NSettingsScreen>? _settingsScreen;
    private bool _isAppearance;
    private bool _signalsConnected;

    internal void Configure(NSettingsScreen settingsScreen, bool isAppearance)
    {
        _settingsScreen = new WeakReference<NSettingsScreen>(settingsScreen);
        _isAppearance = isAppearance;
    }

    public override void _Ready()
    {
        // NTickbox._Ready() throws for subclasses; vanilla NSettingsTickbox subclasses call
        // ConnectSignals() directly instead of base._Ready().
        ConnectSignals();
        SyncFromConfig();
    }

    protected override void ConnectSignals()
    {
        base.ConnectSignals();
        _signalsConnected = true;
    }

    internal void SyncFromConfig()
    {
        if (!_signalsConnected)
        {
            return;
        }

        IsTicked = ReadConfigValue();
    }

    protected override void OnTick() => ApplyToggle(enabled: true);

    protected override void OnUntick() => ApplyToggle(enabled: false);

    internal void ApplyToggle(bool enabled)
    {
        try
        {
            ModLog.Info($"游戏设置页暂停菜单入口开关：{(_isAppearance ? "外观" : "背景")} = {enabled}");
            if (_isAppearance)
            {
                SkinService.SetShowInRunAppearanceEntry(enabled);
            }
            else
            {
                SkinService.SetShowInRunBackgroundEntry(enabled);
            }

            NSettingsScreen? screen = null;
            _settingsScreen?.TryGetTarget(out screen);
            SettingsScreenEntryToggles.SyncSiblingPauseMenus(screen, _isAppearance);
        }
        catch (Exception exception)
        {
            ModLog.Error("切换游戏设置页暂停菜单入口显示失败：" + exception);
        }
    }

    private bool ReadConfigValue() =>
        _isAppearance
            ? SkinService.ShouldShowInRunAppearanceEntry()
            : SkinService.ShouldShowInRunBackgroundEntry();
}

[HarmonyPatch]
internal static class SettingsScreenEntryTogglesPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(NSettingsScreen), nameof(NSettingsScreen._Ready)),
        AccessTools.Method(typeof(NSettingsScreen), nameof(NSettingsScreen.OnSubmenuOpened))
    ];

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NSettingsScreen __instance) =>
        UiInjectionGuard.Run("SettingsScreenEntryTogglesPatch.Postfix", () =>
            SettingsScreenEntryToggles.Attach(__instance));
}
