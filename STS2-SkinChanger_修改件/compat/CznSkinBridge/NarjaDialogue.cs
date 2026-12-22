using Godot;
using HarmonyLib;
using Api = STS2SkinChanger.Core.SkinPresentationApi;

namespace WhiteCat.Czn;

internal static class NarjaDialogue
{
    internal static void Install(Harmony h, Type interaction) =>
        h.Patch(AccessTools.Method(interaction, "Bind"),
            postfix: new HarmonyMethod(typeof(NarjaDialogue), nameof(Bound)));

    private static void Bound(Control __0, object? __result)
    {
        var host = __0;
        if (__result == null || !host.HasMethod("mouth_anchor")) return;
        void Attach()
        {
            if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree()) return;
            // CznCore writes the canonical scene metadata after Bind. SC may have
            // loaded the scene itself through an opaque per-session resource alias.
            using var path = host.GetMeta("czn_character_select_loaded_scene_instance", host.SceneFilePath);
            if (!path.AsString().Contains("/narja_", StringComparison.OrdinalIgnoreCase)) return;
            using var dialogue = host.Get("_dialogue");
            if (dialogue.AsGodotObject() is not Control bubble || !bubble.HasMethod("_update_tail")) return;
            Control? screen = null;
            for (var parent = host.GetParent(); parent != null; parent = parent.GetParent())
                if (parent is Control control && Api.IsSelectionScreen(control)) { screen = control; break; }
            if (screen == null) return;
            var pending = false;
            void Schedule()
            {
                if (pending) return;
                pending = true;
                Callable.From(() =>
                {
                    pending = false;
                    if (!GodotObject.IsInstanceValid(bubble) || !bubble.IsVisibleInTree() ||
                        !GodotObject.IsInstanceValid(screen) || !GodotObject.IsInstanceValid(host)) return;
                    try { Align(screen, host, bubble); }
                    catch (Exception e) { BridgeLog.Warn("Narja dialogue: " + e.GetBaseException().Message); }
                }).CallDeferred();
            }
            bubble.VisibilityChanged += Schedule;
            bubble.Resized += Schedule;
            host.Resized += Schedule;
            foreach (var name in new[] { "STS2CharacterModelPreview", "STS2OstyModelPreview" })
            {
                if (screen.GetNodeOrNull<Control>("InfoPanel/" + name) is not { } panel) continue;
                panel.ItemRectChanged += Schedule;
                panel.VisibilityChanged += Schedule;
                bubble.TreeExiting += () =>
                {
                    if (!GodotObject.IsInstanceValid(panel)) return;
                    panel.ItemRectChanged -= Schedule;
                    panel.VisibilityChanged -= Schedule;
                };
            }
            Schedule();
        }
        Callable.From(Attach).CallDeferred();
    }

    private static void Align(Control screen, Control host, Control bubble)
    {
        var inverse = host.GetGlobalTransformWithCanvas().AffineInverse();
        var view = (inverse * host.GetViewportRect()).Intersection(new Rect2(Vector2.Zero, host.Size));
        if (!view.HasArea() || !bubble.Size.IsFinite() || bubble.Size.X <= 0 || bubble.Size.Y <= 0) return;
        var obstacles = new List<Rect2>();
        foreach (var name in new[] { "STS2CharacterModelPreview", "STS2OstyModelPreview" })
        {
            if (screen.GetNodeOrNull<Control>("InfoPanel/" + name) is { } panel &&
                panel.GetNodeOrNull<Node2D>("VisualContainer")?.IsVisibleInTree() == true)
                obstacles.Add(inverse * panel.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, panel.Size));
        }
        using var anchor = host.Call("mouth_anchor");
        var mouth = anchor.AsVector2();
        if (!mouth.IsFinite()) return;
        var position = Place(view, mouth, bubble.Size, obstacles);
        bubble.Position = position;
        bubble.Set("_side", position.X + bubble.Size.X / 2 < mouth.X ? -1 : 1);
        using var tail = bubble.Call("_update_tail");
    }

    internal static Vector2 Place(Rect2 view, Vector2 mouth, Vector2 size, IReadOnlyList<Rect2> panels)
    {
        var space = view.Grow(-view.Size.Y * .02f);
        var end = (space.End - size).Max(space.Position);
        var gap = view.Size.X * .04f;
        var y = mouth.Y + view.Size.Y * .04f;
        var left = mouth.X - gap - size.X;
        var right = mouth.X + gap;
        var candidates = new List<Vector2> { new(left, y), new(right, y) };
        foreach (var panel in panels)
        {
            candidates.Add(new(panel.End.X + 4, y));
            candidates.Add(new(left, panel.Position.Y - size.Y - 4));
            candidates.Add(new(left, panel.End.Y + 4));
        }
        float Cost(Vector2 p)
        {
            var rect = new Rect2(p, size);
            float overlap = panels.Sum(panel => rect.Intersection(panel).Area);
            var tip = p + new Vector2(size.X * (rect.GetCenter().X < mouth.X ? .88f : .12f), 0);
            return overlap * 100 + tip.DistanceSquaredTo(mouth) +
                (rect.HasPoint(mouth) ? view.Size.LengthSquared() : 0);
        }
        return candidates.Select(p => p.Clamp(space.Position, end)).MinBy(Cost);
    }
}
