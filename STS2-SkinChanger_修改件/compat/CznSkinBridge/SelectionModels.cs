using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using Api = STS2SkinChanger.Core.SkinPresentationApi;

namespace WhiteCat.Czn;

// Menu only. These actors depend on a live combat owner or a private animation
// clock. Build an isolated Spine node from the provider's own resources instead.
internal static class SelectionModels
{
    internal const string Narja = "CznNecrobinderNarjaSkin";
    internal const string Elysion = "res://CznNecrobinderNarjaSkin/animations/elysion_legacy_osty_animset/elysion_legacy_osty_animset_skel_data.tres";
    internal sealed record Actor(string Data, string? Material, string Idle);
    private static readonly Actor NarjaActor = new("res://CznNecrobinderNarjaSkin/animations/body/narja_body_skel_data.tres",
        "res://CznNecrobinderNarjaSkin/materials/narja_premultiplied_alpha.tres", "idle");
    private static readonly Actor Arabella = new("res://arabella/animations/characters/Arabella/30115_skel_data.tres",
        "res://arabella/animations/characters/Arabella/Shader_pma.tres", "idle");
    private static readonly Actor Veronica = new("res://VeronicaMod/spine/1033_a50bf11dd3e4.tres", null, "idle_30_0");
    private static Func<bool> _follow = null!;

    internal static void Install(Assembly sc)
    {
        Bridge.Optional("preview", h => h.Patch(
            AccessTools.Method(sc.GetType("STS2SkinChanger.Core.FrameworkModelPreview", true), "TryRefresh",
                [typeof(Node), typeof(CharacterModel)]),
            prefix: new HarmonyMethod(typeof(SelectionModels), nameof(Preview))));
        Bridge.Optional("elysion", h =>
        {
            _follow = AccessTools.PropertyGetter(sc.GetType("STS2SkinChanger.Core.SkinService", true), "CompanionAutoFollow")
                .CreateDelegate<Func<bool>>();
            var controls = sc.GetType("STS2SkinChanger.Ui.OstyModelPreviewControls", true);
            h.Patch(AccessTools.Method(controls, "TryLoadSceneForCurrentSelection"),
                prefix: new HarmonyMethod(typeof(SelectionModels), nameof(PreferSkeleton)));
            h.Patch(AccessTools.Method(controls, "LoadSkeletonForCurrentSelection"),
                prefix: new HarmonyMethod(typeof(SelectionModels), nameof(Companion)));
        });
    }

    internal static Actor? Resolve(string? group, string? provider, string? character)
    {
        if (group == "necrobinder" && Narja.Equals(provider, StringComparison.OrdinalIgnoreCase)) return NarjaActor;
        if (group == "ironclad" && "arabella".Equals(provider, StringComparison.OrdinalIgnoreCase)) return Arabella;
        if (character == "VeronicaMod.VeronicaCharacter" &&
            (string.IsNullOrEmpty(provider) || provider == "__base__" || provider.Equals("VeronicaMod", StringComparison.OrdinalIgnoreCase)))
            return Veronica;
        return null;
    }

    internal static bool Follow(string group, bool follow, string? provider) =>
        group == "osty" && follow && Narja.Equals(provider, StringComparison.OrdinalIgnoreCase);

    private static bool UseElysion(string group) => Api.Ready &&
        Follow(group, _follow(), Api.CreatureProvider("necrobinder"));

    private static bool PreferSkeleton(string __0, ref PackedScene? __1, ref string __2, ref bool __result)
    {
        if (!UseElysion(__0)) return true;
        __1 = null;
        __2 = string.Empty;
        __result = false;
        return false;
    }

    private static bool Companion(string __0, ref string __1, ref Resource? __result)
    {
        if (!UseElysion(__0)) return true;
        try
        {
            var data = Api.RuntimeResource("necrobinder", Elysion, true);
            if (data.GetClass().ToString() != "SpineSkeletonDataResource") return true;
            __1 = Elysion;
            __result = data;
            return false;
        }
        catch (Exception e) { BridgeLog.Warn("Elysion preview: " + e.GetBaseException().Message); return true; }
    }

    private static bool Preview(Node __0, CharacterModel __1, ref bool __result)
    {
        if (__0 is not Control panel || !Api.Ready || panel.GetNodeOrNull<Node2D>("VisualContainer") is not { } host)
            return true;
        Node2D? sprite = null;
        try
        {
            SelectionVoice.Reconcile(__1);
            var group = Api.GroupId(__1);
            var provider = group == null ? null : Api.CreatureProvider(group) ?? Api.DisplayedProvider(string.Empty, __1);
            var actor = Resolve(group, provider, __1.GetType().FullName);
            if (actor == null) return true;
            Resource Load(string path) => actor == Veronica ? ResourceLoader.Load<Resource>(path)
                : Api.RuntimeResource(group!, path, true);
            var data = Load(actor.Data);
            if (data?.GetClass().ToString() != "SpineSkeletonDataResource") return true;
            using var created = ClassDB.Instantiate("SpineSprite");
            sprite = created.AsGodotObject() as Node2D;
            if (sprite == null) return true;
            sprite.Set("skeleton_data_res", data);
            if (actor.Material != null)
            {
                if (Load(actor.Material) is not Material material) return true;
                sprite.Set("normal_material", material);
            }
            host.AddChild(sprite);
            var model = sprite;
            var initialized = false;
            bool Start()
            {
                if (!initialized)
                {
                    using var ready = model.Call("update_skeleton", 0f);
                    using var state = model.Call("get_animation_state");
                    if (state.AsGodotObject() is not { } animation) return false;
                    using var track = animation.Call("set_animation", actor.Idle, true, 0);
                    initialized = true;
                }
                using var update = model.Call("update_skeleton", 0f);
                return Fit(panel, model);
            }
            if (!Start())
            {
                // Keep this instance alive while Spine creates its first vertices.
                // Stop on replacement, menu exit or after a bounded wait.
                var tree = panel.GetTree();
                var frames = 0;
                // Start off transparent, but keep the renderer active during setup.
                model.Modulate = new Color(1f, 1f, 1f, 0f);
                void Retry()
                {
                    if (!GodotObject.IsInstanceValid(model) || !model.IsInsideTree() || model.IsQueuedForDeletion())
                    {
                        tree.ProcessFrame -= Retry;
                        return;
                    }
                    try
                    {
                        if (!Start() && ++frames < 30) return;
                        model.Modulate = Colors.White;
                        if (frames >= 30)
                        {
                            model.Scale = Vector2.One * .4f;
                            model.Position = panel.Size * new Vector2(.5f, .85f);
                            BridgeLog.Warn("Spine preview fallback framing: " + actor.Data);
                        }
                    }
                    catch (Exception ex) { BridgeLog.Warn("Spine preview: " + ex.GetBaseException().Message); }
                    tree.ProcessFrame -= Retry;
                }
                tree.ProcessFrame += Retry;
                model.TreeExiting += () => tree.ProcessFrame -= Retry;
            }
            void Resize() { if (GodotObject.IsInstanceValid(model) && model.IsInsideTree()) Fit(panel, model); }
            panel.Resized += Resize;
            model.TreeExiting += () => panel.Resized -= Resize;
            if (host.GetNodeOrNull<Node>("PreviewSprite") is { } old)
            {
                host.RemoveChild(old);
                old.QueueFree();
            }
            model.Name = "PreviewSprite";
            sprite = null;
            __result = true;
            return false;
        }
        catch (Exception e) { BridgeLog.Warn("Model preview fallback: " + e.GetBaseException().Message); return true; }
        finally
        {
            if (sprite != null)
            {
                sprite.GetParent()?.RemoveChild(sprite);
                sprite.QueueFree();
            }
        }
    }

    private static bool Fit(Control panel, Node2D model)
    {
        using var skeleton = model.Call("get_skeleton");
        if (skeleton.AsGodotObject() is not { } current) return false;
        using var raw = current.Call("get_bounds");
        var bounds = raw.AsRect2();
        var area = new Rect2(13, 0, panel.Size.X - 13, panel.Size.Y);
        if (!bounds.HasArea() || !bounds.Position.IsFinite() || !bounds.Size.IsFinite() || !area.HasArea()) return false;
        var scale = .89f * Math.Min(area.Size.X / bounds.Size.X, area.Size.Y / bounds.Size.Y);
        model.Scale = Vector2.One * scale;
        model.Position = area.GetCenter() - bounds.GetCenter() * scale;
        return true;
    }
}
