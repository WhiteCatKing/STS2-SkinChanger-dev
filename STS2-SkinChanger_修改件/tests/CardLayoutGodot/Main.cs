using Godot;
using System.Text.RegularExpressions;
using STS2SkinChanger.Ui;

// Standalone Godot test. No game assemblies, mods or player configuration are loaded.
internal static class ModThemeRuntime
{
    internal static (float FontScale, int Outline) Current = (1f, 2);
}

public partial class Main : Node
{
    private static Dictionary<string, string[]> Captions(string name, string file = "ModLocalization")
    {
        var path = ProjectSettings.GlobalizePath($"res://../../STS2SkinChanger/Core/{file}.cs");
        var pack = File.ReadAllText(path).Split($" {name} =")[1].Split("};")[0];
        return Regex.Matches(pack, @"\[""(\w+)""\]\s*=\s*new\((.*?)\)(?=,?\s*(?:\[|$))", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m => Regex.Matches(m.Groups[2].Value, @"""([^""]*)""")
                .Select(v => v.Groups[1].Value).ToArray());
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Button Add(HBoxContainer row, string text, int width, int size, bool expand = false,
        bool checkbox = false, string hint = "", bool adapt = true)
    {
        Button button = checkbox ? new CheckBox() : new Button();
        button.CustomMinimumSize = new(width, 40);
        button.Text = text;
        button.TooltipText = hint;
        if (expand) button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        button.AddThemeStyleboxOverride("normal", new StyleBoxFlat { ContentMarginLeft = 12, ContentMarginRight = 12 });
        button.AddThemeConstantOverride("outline_size", ModThemeRuntime.Current.Outline);
        button.AddThemeFontSizeOverride("font_size", size);
        if (adapt) CardTextLayout.Bind(button, size);
        row.AddChild(button);
        return button;
    }

    private async Task Layout()
    {
        for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try
        {
            var priority = Captions("CardPriorityPacks");
            var presets = Captions("CardPresetPacks");
            var extra = Captions("CardIndividualPriorityTexts", "ModLocalization.CardIndividualPriority");
            var common = Captions("Packs");
            Check(extra.Count == 15, $"Expected all languages, got {extra.Count}");
            var total = 0;
            foreach (var scale in new[] { 1f, 1.5f, .75f })
            {
                ModThemeRuntime.Current = (scale, scale == 1.5f ? 8 : 2);
                var parent = new Control();
                AddChild(parent);
                var rows = new List<(string Lang, HBoxContainer Row, int Width)>();
                HBoxContainer Row(string lang, int width, int gap = 4)
                {
                    var row = new HBoxContainer { Size = new(width, 48) };
                    row.AddThemeConstantOverride("separation", gap);
                    parent.AddChild(row);
                    rows.Add((lang, row, width));
                    return row;
                }
                foreach (var (lang, x) in extra)
                {
                    var a = priority[lang];
                    var b = presets[lang];
                    var caption = string.Format(a[1], 2);
                    var toolbar = Row(lang, 256);
                    Add(toolbar, caption, 154, 19, true);
                    Add(toolbar, b[0], 94, 18);
                    var selector = Row(lang, 480);
                    selector.AddChild(new Control { CustomMinimumSize = new(24, 48) });
                    selector.AddChild(new Control { CustomMinimumSize = new(268, 48) });
                    Add(selector, x[2], 104, 18);
                    selector.AddChild(new Control { CustomMinimumSize = new(48, 48) });
                    var copy = Row(lang, 656, 10);
                    Add(copy, "← " + caption, 190, 17, hint: x[1]);
                    Add(copy, string.Format(x[12], 1234), 240, 17, true, hint: x[1]);
                    Add(copy, a[6], 118, 18);
                    var order = Row(lang, 656, 10);
                    Add(order, x[0], 190, 17);
                    Add(order, a[0], 145, 17, checkbox: true);
                    Add(order, a[6], 118, 18);
                    var actions = Row(lang, 512, 8);
                    foreach (var i in new[] { 4, 5, 6, 8 }) Add(actions, b[i], i is 4 or 8 ? 112 : 100, 17);
                    var locked = Row(lang, 756, 8);
                    locked.AddChild(new Control { CustomMinimumSize = new(24, 24) });
                    Add(locked, x[4], 0, 18, true, true, x[6]);
                    var footer = Row(lang, 756, 12);
                    Add(footer, x[9], 300, 18);
                    Add(footer, a[6], 150, 18);
                    foreach (var text in new[] { string.Format(x[3], new string('W', 150)), string.Format(x[11], 100),
                        string.Format(x[13], 987, 876, 111), string.Format(x[14], 876, 111), b[10] })
                    {
                        var label = new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                        CardTextLayout.Bind(label, 24);
                        Row(lang, 656).AddChild(label);
                    }
                    foreach (var text in new[] { common[lang][4], x[8] })
                    {
                        var filter = new Control { CustomMinimumSize = new(240, 42) };
                        var label = new Label { Name = "Label", Text = text };
                        filter.AddChild(label);
                        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                        label.OffsetLeft = 44;
                        CardTextLayout.FitFilter(filter, text);
                        Row(lang, 256).AddChild(filter);
                        Check(label.ClipText && label.TooltipText == text, $"{lang}: missing filter text");
                    }
                }
                await Layout();
                foreach (var (lang, row, width) in rows)
                {
                    Check(row.Size.X <= width && row.GetCombinedMinimumSize().X <= width,
                        $"{lang} scale={scale} row {row.GetIndex()} grew to {row.Size.X}, limit={width}");
                    foreach (var control in row.GetChildren().OfType<Control>())
                    {
                        Check(control.Position.X >= 0 && control.Position.X + control.Size.X <= width,
                            $"{lang}: control outside row");
                        if (control is not Button && control is not Label) continue;
                        var text = control is Button btn ? btn.Text : ((Label)control).Text;
                        var size = control.GetThemeFontSize("font_size");
                        var measured = control.GetThemeFont("font").GetStringSize(text, fontSize: size).X;
                        if (measured > control.Size.X - (control is Button ? control.GetMinimumSize().X : 0))
                            Check(control.TooltipText.Contains(text), $"{lang}: missing full caption for {text}");
                    }
                    total++;
                }
                if (scale == 1f)
                {
                    var original = Row("rus", 256);
                    Add(original, string.Format(priority["rus"][1], 2), 154, 19, true, adapt: false);
                    Add(original, presets["rus"][0], 94, 18, adapt: false);
                    var adapted = rows.First(r => r.Lang == "rus").Row;
                    var target = adapted.GetChild<Button>(0);
                    await Layout();
                    GD.Print($"Russian toolbar before={original.Size.X} after={adapted.Size.X} font={target.GetThemeFontSize("font_size")}");
                    Check(original.Size.X > 256 && target.GetThemeFontSize("font_size") < 19, "Russian repro failed");
                    var longName = new string('W', 120);
                    CardTextLayout.Set(target, longName, 19);
                    await Layout();
                    Check(target.TooltipText == longName && target.GetThemeFontSize("font_size") == 14, "Long label fallback failed");
                    CardTextLayout.Set(target, "短", 19);
                    await Layout();
                    Check(target.TooltipText == "" && target.GetThemeFontSize("font_size") == 19, "Stale font or tooltip");
                    ModThemeRuntime.Current = (1.5f, 8);
                    target.AddThemeConstantOverride("outline_size", 8);
                    await Layout();
                    Check(target.GetThemeFontSize("font_size") == 28, "Live theme change was ignored");
                    ModThemeRuntime.Current = (1f, 2);
                    target.AddThemeConstantOverride("outline_size", 2);
                    adapted.Hide();
                    CardTextLayout.Set(target, string.Format(priority["rus"][1], 123), 19);
                    adapted.Show();
                    await Layout();
                    Check(adapted.Size.X == 256 && target.TooltipText.Contains("123"), "Reopening a pool lost caption or width");
                    adapted.Size = new(800, 48);
                    await Layout();
                    Check(target.GetThemeFontSize("font_size") == 19 && target.TooltipText.Length == 0,
                        "Wider control did not restore preferred font");
                    adapted.Size = new(256, 48);
                    await Layout();
                    Check(target.GetThemeFontSize("font_size") == 14 && target.TooltipText.Contains("123"),
                        "Narrowing the row did not restore the tooltip");
                }
                parent.QueueFree();
                await Layout();
            }
            GD.Print($"PASS: {extra.Count} languages, 3 font scales, {total} Godot rows");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex.ToString());
            GetTree().Quit(1);
        }
    }
}
