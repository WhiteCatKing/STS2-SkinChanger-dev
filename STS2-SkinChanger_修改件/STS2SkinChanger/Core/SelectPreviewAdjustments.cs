using Godot;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

/// <summary>Author-approved offsets for select-screen previews, keyed by group and skin family IDs.</summary>
internal static class SelectPreviewAdjustments
{
    private readonly record struct Adjustment(int X, int Y, float Scale);

    private static readonly Dictionary<string, Adjustment> BySkin = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ironclad|succubusIroncladHpWear"] = new(-92, -75, 1.38f),
        ["ironclad|ironcladHpWear"] = new(50, -37, 1.19f),
        ["ironclad|战士哥 驼鹿NSFW全脱"] = new(50, -37, 1.19f),
        ["ironclad|ironcladSkin"] = new(-92, -75, 1.38f),
        ["osty|guwang"] = new(-45, 0, 1f),
    };

    internal static void ApplyTomPreview(Node2D model, Control panel)
    {
        model.Scale = Vector2.One * 0.4f;
        model.Position = panel.Size / 2f;
        Apply(new Adjustment(66, 121, 1.74f), model, panel);
    }

    internal static void Apply(string groupId, string skinId, Node2D model, Control panel)
    {
        var familyId = ProviderSettingsVariantOptions.FamilyBaseId(skinId);
        var manual = familyId.IndexOf("::manual:", StringComparison.OrdinalIgnoreCase);
        if (manual >= 0) familyId = familyId[..manual];
        if (BySkin.TryGetValue($"{groupId}|{familyId}", out var adjustment))
            Apply(adjustment, model, panel);
    }

    private static void Apply(Adjustment adjustment, Node2D model, Control panel)
    {
        if (model.GetParent() is not CanvasItem parent) return;

        var parentScreen = parent.GetScreenTransform();
        if (!parentScreen.IsFinite() || Mathf.IsZeroApprox(parentScreen.Determinant())) return;
        var inverse = parentScreen.AffineInverse();
        var delta = inverse * new Vector2(adjustment.X, adjustment.Y) - inverse.Origin;
        var pivot = inverse * (panel.GetScreenTransform() * (panel.Size * 0.5f));
        var original = model.Transform;
        model.Transform = new Transform2D(original.X * adjustment.Scale, original.Y * adjustment.Scale,
            pivot + (original.Origin - pivot) * adjustment.Scale + delta);
    }
}
