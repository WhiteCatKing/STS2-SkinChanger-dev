using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Orbs;

namespace STS2SkinChanger.Core;

internal static class MobileOrbs
{
    private const string Backing = "SkinChangerMobileOrb";
    private static readonly System.Reflection.FieldInfo? Sprite = AccessTools.Field(typeof(NOrb), "_sprite");
    private static readonly System.Reflection.FieldInfo? TweenField = AccessTools.Field(typeof(NOrb), "_curTween");

    internal static void Install(Harmony harmony)
    {
        try
        {
            harmony.Patch(AccessTools.Method(typeof(OrbModel), nameof(OrbModel.CreateSprite)),
                postfix: new HarmonyMethod(typeof(MobileOrbs), nameof(BackVanillaSprite)) { priority = Priority.Last });
        }
        catch (Exception ex)
        {
            ModLog.Warn("[移动端] 无法安装充能球底图，保留原特效。" + ex.GetBaseException().Message);
        }
    }

    internal static bool IsVanilla(string path, string expected, bool verified) =>
        verified && (path == expected || (path.StartsWith("res://__skin_changer_base/", StringComparison.Ordinal) &&
            path.EndsWith(expected[expected.LastIndexOf('/')..], StringComparison.Ordinal)));

    // Within the existing CreateSprite owner scope. Keep the animated layers and game labels,
    // but give transparent frames a visible center. Never replace an author's own orb scene.
    private static void BackVanillaSprite(OrbModel __instance, Node2D? __result)
    {
        try
        {
            if (__result == null || __instance.Owner?.Character == null ||
                __result.GetNodeOrNull<Node>("SpineSkeleton") == null ||
                __result.GetNodeOrNull<Node>(Backing) != null) return;
            var path = Ui.ContextualSkinControls.CanonicalScenePath(
                "orbs/orb_visuals/" + __instance.Id.Entry.ToLowerInvariant());
            if (!IsVanilla(__result.SceneFilePath, path,
                    SkinService.IsProvenBaseGameScene(path, PreloadManager.Cache.GetScene(path)))) return;
            var icon = __instance.Icon;
            if (icon == null || icon.GetWidth() <= 0 || icon.GetHeight() <= 0) return;
            // The stock visual container scales this child by 1.5 inside a 60-unit hitbox.
            __result.AddChild(new Sprite2D
            {
                Name = Backing, Texture = icon, ShowBehindParent = true,
                Scale = Vector2.One * (32f / Math.Max(icon.GetWidth(), icon.GetHeight()))
            });
        }
        catch (Exception ex)
        {
            ModLog.Warn("[移动端] 充能球保留原特效。" + ex.GetBaseException().Message);
        }
    }

    internal static bool IsLive(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static void Refresh(NOrb orb, OrbModel model)
    {
        var previous = TweenField?.GetValue(orb);
        orb.ReplaceOrb(model);
        // ReplaceOrb normally replays the zero-to-one entrance even for an occupied slot.
        // Finish only the fresh stock entrance. Leave layout and channel/evoke tweens alone.
        if (Sprite?.GetValue(orb) is Node2D sprite && sprite.GetNodeOrNull<Sprite2D>(Backing) != null &&
            TweenField?.GetValue(orb) is Tween tween && !ReferenceEquals(previous, tween) && tween.IsValid())
        {
            tween.Kill();
            sprite.Scale = Vector2.One;
        }
    }

    internal static Vector2 Anchor(Transform2D parentInverse, Vector2 marker, bool local,
        float? bodyTop, float layoutScale)
    {
        var point = parentInverse * marker;
        // Three native slots use a 225-unit radius. Reserve one slot diameter above
        // a tall replacement body, without letting a large transient VFX displace the ring.
        if (bodyTop is float top && float.IsFinite(top) && layoutScale > 0)
        {
            const float diameter = 60f, radius = 225f;
            point.Y = Mathf.Clamp(top + (radius - diameter) * layoutScale,
                point.Y - diameter * layoutScale, point.Y);
        }
        return local ? point : point + Vector2.Up * 50f;
    }

    internal static void Align(NCreature creature)
    {
        var manager = creature.OrbManager;
        if (manager?.GetParent() is not CanvasItem parent) return;
        var transform = parent.GetGlobalTransform();
        if (Mathf.IsZeroApprox(transform.Determinant())) return;
        var inverse = transform.AffineInverse();
        var visuals = creature.Visuals;
        float? top = null;
        // A skeleton-only skin inherits the game scene's IntentPos even if the new body
        // is taller. Respect dedicated OrbPos markers exactly.
        if (visuals.OrbPosition == visuals.IntentPosition &&
            visuals.SpineBody?.GetSkeleton()?.GetBounds() is { Size.Y: > 0 } rect)
            top = (inverse * visuals.Body.GetGlobalTransform() * rect).Position.Y;
        var pos = Anchor(inverse, visuals.OrbPosition.GlobalPosition, manager.IsLocal, top, manager.Scale.Y);
        if (pos.IsFinite()) manager.Position = pos;
    }
}
