using Godot;

namespace STS2SkinChanger.Ui;

// Card library controls share a fixed-width sidebar with native filters. Text must never
// participate in the horizontal minimum, even for the first frame after a locale change.
internal static class CardTextLayout
{
    public static void Bind(Control control, int preferredSize)
    {
        if (control is Button button)
        {
            button.ClipText = true;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }
        else if (control is Label label)
        {
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            if (label.MouseFilter == Control.MouseFilterEnum.Ignore)
                label.MouseFilter = Control.MouseFilterEnum.Pass;
        }

        var hint = control.TooltipText;
        var pending = false;
        void QueueFit()
        {
            if (pending || !control.IsInsideTree()) return;
            pending = true;
            Callable.From(() =>
            {
                pending = false;
                if (GodotObject.IsInstanceValid(control) && control.IsInsideTree() && !control.IsQueuedForDeletion())
                    Fit(control, preferredSize, hint);
            }).CallDeferred();
        }

        control.TreeEntered += QueueFit;
        control.Resized += QueueFit;
        control.ThemeChanged += QueueFit;
        QueueFit();
    }

    // A populated selector or a confirmation button can change its text without resizing.
    public static void Set(Button button, string text, int preferredSize)
    {
        if (button.Text == text) return;
        button.Text = text;
        Fit(button, preferredSize, string.Empty);
    }

    private static void Fit(Control control, int preferredSize, string hint)
    {
        var text = control is Button button ? button.Text : ((Label)control).Text;
        if (string.IsNullOrEmpty(text)) return;
        var width = control.Size.X;
        // With ClipText enabled GetMinimumSize excludes the caption, but includes the
        // current style margins and, on a CheckBox, the native indicator and spacing.
        if (control is Button) width -= control.GetMinimumSize().X;
        width -= 2 * control.GetThemeConstant("outline_size") + 2;
        if (width <= 0 || !control.IsInsideTree()) return;

        var font = control.GetThemeFont("font");
        var size = Math.Max(10, (int)MathF.Round(preferredSize * ModThemeRuntime.Current.FontScale));
        var minimum = Math.Min(size, 14);
        // Search in whole pixels, always starting from the requested size so a shorter
        // translation or a wider container can restore the full-size caption.
        var measured = font.GetStringSize(text, fontSize: size).X;
        while (size > minimum && measured > width)
            measured = font.GetStringSize(text, fontSize: --size).X;
        if (control.GetThemeFontSize("font_size") != size)
            control.AddThemeFontSizeOverride("font_size", size);

        var clipped = measured > width;
        var tooltip = clipped && !hint.Contains(text, StringComparison.Ordinal)
            ? string.IsNullOrEmpty(hint) ? text : text + "\n" + hint
            : hint;
        if (control.TooltipText != tooltip) control.TooltipText = tooltip;
    }

    public static void FitFilter(Control filter, string text)
    {
        filter.TooltipText = text;
        if (filter.GetNodeOrNull<Label>("Label") is not { } label) return;
        // MegaLabel handles font sizing. Leave space for the native 1.1x focus animation.
        label.OffsetRight = -20;
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.TooltipText = text;
    }
}
