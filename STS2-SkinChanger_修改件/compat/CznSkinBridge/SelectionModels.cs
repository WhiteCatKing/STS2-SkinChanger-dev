using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using Api = STS2SkinChanger.Core.SkinPresentationApi;

namespace WhiteCat.Czn;

// Menu only. These actors depend on a live combat owner or a private animation
// clock. Build an isolated Spine node from the provider's own resources instead.
internal static class SelectionModels
{
    internal const string Narja = "CznNecrobinderNarjaSkin";
    internal const string Rei = "CznNecrobinderReiSkin";
    internal const string Coco = "res://CznNecrobinderReiSkin/coco/data.tres";
    internal const string Elysion = "res://CznNecrobinderNarjaSkin/animations/elysion_legacy_osty_animset/elysion_legacy_osty_animset_skel_data.tres";
    internal sealed record Actor(string Data, string? Material, string Idle);
    private static readonly Actor NarjaActor = new("res://CznNecrobinderNarjaSkin/animations/body/narja_body_skel_data.tres",
        "res://CznNecrobinderNarjaSkin/materials/narja_premultiplied_alpha.tres", "idle");
    private static readonly Actor ReiActor = new("res://CznNecrobinderReiSkin/animations/body/body_skel_data.tres", null, "idle");
    internal static readonly Actor Arabella = new("res://arabella/animations/characters/Arabella/30115_skel_data.tres",
        "res://arabella/animations/characters/Arabella/Shader_pma.tres", "idle");
    private static readonly Actor Veronica = new("res://VeronicaMod/spine/1033_a50bf11dd3e4.tres", null, "idle_30_0");
    private static Func<bool> _follow = null!;

    internal static void InstallExternal(Assembly sc)
    {
        Bridge.Optional("external-shop", RoomPresentation.InstallShop);
        Bridge.Optional("external-attributes", h =>
        {
            var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader");
            if (loader != null && AccessTools.DeclaredMethod(loader, "PatchAllTolerant",
                [typeof(Harmony), typeof(Assembly), typeof(string)]) is { } scan)
                h.Patch(scan, transpiler: new HarmonyMethod(typeof(SelectionModels), nameof(AllowRepeatedMarkers)));
        });
    }

    internal static void Install(Assembly sc)
    {
        Bridge.Optional("veronica-panel", h => h.Patch(
            AccessTools.Method(typeof(NCharacterSelectScreen), "InitializeSingleplayer"),
            prefix: new HarmonyMethod(typeof(SelectionModels), nameof(InstallPrivatePanelGuard))));
        Bridge.Optional("preview", h => h.Patch(
            AccessTools.Method(sc.GetType("STS2SkinChanger.Core.FrameworkModelPreview", true), "TryRefresh",
                [typeof(Node), typeof(CharacterModel)]),
            prefix: new HarmonyMethod(typeof(SelectionModels), nameof(Preview))));
        Bridge.Optional("coco", h =>
        {
            var panel = sc.GetType("STS2SkinChanger.Ui.OstyModelPreviewPanel", true);
            h.Patch(AccessTools.Method(panel, "PlayFirstAnimation"),
                prefix: new HarmonyMethod(typeof(SelectionModels), nameof(PrepareCoco)));
            h.Patch(AccessTools.Method(panel, "TryFrameModel"),
                postfix: new HarmonyMethod(typeof(SelectionModels), nameof(FrameCompanion)));
        });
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

    // Arabella uses stacked HarmonyPatch attributes. The loader only tests for
    // presence here. Leave Harmony's full class processor and unload path intact.
    private static IEnumerable<CodeInstruction> AllowRepeatedMarkers(IEnumerable<CodeInstruction> instructions)
    {
        Func<MemberInfo, HarmonyPatch?> original = CustomAttributeExtensions.GetCustomAttribute<HarmonyPatch>;
        return instructions.MethodReplacer(original.Method, AccessTools.Method(typeof(SelectionModels), nameof(PatchMarker)));
    }

    private static HarmonyPatch? PatchMarker(MemberInfo member) =>
        ExternalSkins.Providers.Contains(member.Module.Assembly.GetName().Name ?? "")
            ? member.GetCustomAttributes<HarmonyPatch>().FirstOrDefault()
            : member.GetCustomAttribute<HarmonyPatch>();

    private static bool _panelGuard;
    private static void InstallPrivatePanelGuard()
    {
        // Veronica loads after this mod. Its deferred panel copy duplicates the last
        // live SC SubViewport, then hides the real preview before it can refresh.
        if (_panelGuard || Bridge.Loaded("VeronicaMod")?.GetType("VeronicaMod.VeronicaSelectionEffects") is not { } effects)
            return;
        Bridge.Optional("veronica-info", h =>
        {
            h.Patch(AccessTools.Method(effects, "SetupPrivateInfo"),
                prefix: new HarmonyMethod(typeof(SelectionModels), nameof(KeepPreviewHost)));
            _panelGuard = true;
        });
    }

    private static bool KeepPreviewHost(Control __instance)
    {
        for (var parent = __instance.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is NCharacterSelectScreen screen)
                return !screen.HasNode("InfoPanel/STS2CharacterModelPreview");
        return true;
    }

    internal static Actor? Resolve(string? group, string? provider, string? character)
    {
        if (group == "necrobinder" && Narja.Equals(provider, StringComparison.OrdinalIgnoreCase)) return NarjaActor;
        if (group == "necrobinder" && Rei.Equals(provider, StringComparison.OrdinalIgnoreCase)) return ReiActor;
        if (group == "ironclad" && "arabella".Equals(provider, StringComparison.OrdinalIgnoreCase)) return Arabella;
        if (character == "VeronicaMod.VeronicaCharacter" &&
            (string.IsNullOrEmpty(provider) || provider == "__base__" || provider.Equals("VeronicaMod", StringComparison.OrdinalIgnoreCase)))
            return Veronica;
        return null;
    }

    internal static string? CompanionPath(string group, bool follow, string? provider)
    {
        if (group != "osty" || !follow) return null;
        if (Narja.Equals(provider, StringComparison.OrdinalIgnoreCase)) return Elysion;
        return Rei.Equals(provider, StringComparison.OrdinalIgnoreCase) ? Coco : null;
    }

    private static string? Linked(string group) => Api.Ready
        ? CompanionPath(group, _follow(), Api.CreatureProvider("necrobinder")) : null;

    // The character catalog indexes the main body. Named materials and companion
    // resources live in the selected provider's mounted PCK, outside that index.
    private static Resource? PrivateResource(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Resource>(path) : null;

    private static bool PreferSkeleton(string __0, ref PackedScene? __1, ref string __2, ref bool __result)
    {
        if (Linked(__0) is not { } path || !ResourceLoader.Exists(path)) return true;
        __1 = null;
        __2 = string.Empty;
        __result = false;
        return false;
    }

    private static bool Companion(string __0, ref string __1, ref Resource? __result)
    {
        if (Linked(__0) is not { } path) return true;
        try
        {
            var data = PrivateResource(path);
            if (data?.GetClass().ToString() != "SpineSkeletonDataResource") return true;
            __1 = path;
            __result = data;
            return false;
        }
        catch (Exception e) { BridgeLog.Warn("Companion preview: " + e.GetBaseException().Message); return true; }
    }

    internal static void PrepareCoco(Node2D __0, Resource __1)
    {
        if (__1.ResourcePath != Coco) return;
        using var skeleton = __0.Call("get_skeleton");
        if (skeleton.AsGodotObject() is not { } current) return;
        using var skin = current.Call("set_skin_by_name", "normal");
        using var setup = current.Call("set_slots_to_setup_pose");
        using var update = __0.Call("update_skeleton", 0f);
    }

    private static void FrameCompanion(Control __instance, Node2D __0, Rect2 __1, ref float __2, bool __result)
    {
        if (!__result || !__0.HasMethod("get_skeleton_data_res") ||
            __0.Get("skeleton_data_res").AsGodotObject() is not Resource data ||
            data.ResourcePath is not (Coco or Elysion) || !__1.HasArea()) return;
        // Leave room for animated fins and preserve the user's preview adjustments.
        var center = __0.Position + __1.GetCenter() * __0.Scale;
        var fit = .85f * Math.Min((__instance.Size.X - 13) / __1.Size.X, __instance.Size.Y / __1.Size.Y);
        if (fit <= 0 || __2 <= 0) return;
        var factor = Math.Min(1f, fit / __2);
        __2 *= factor;
        var facing = data.ResourcePath == Coco ? -1f : 1f;
        __0.Scale *= new Vector2(facing * factor, factor);
        __0.Position = center - __1.GetCenter() * __0.Scale;
    }

    private static WeakReference<Control>? _previewPanel;

    internal static void OutfitChanged(Type target, string group, string provider)
    {
        // The panel caches by SC selection. Invalidate just this panel and let
        // its own deferred refresh handle rapid clicks, visibility and docking.
        try
        {
            if (_previewPanel == null || !_previewPanel.TryGetTarget(out var panel) ||
                !GodotObject.IsInstanceValid(panel) || !panel.IsInsideTree() || panel.IsQueuedForDeletion() ||
                AccessTools.Field(panel.GetType(), "_character")?.GetValue(panel) is not CharacterModel character ||
                !target.IsInstanceOfType(character) || !Api.Ready ||
                !provider.Equals(Api.CreatureProvider(group), StringComparison.OrdinalIgnoreCase)) return;
            var queue = AccessTools.Method(panel.GetType(), "QueueRefresh", Type.EmptyTypes);
            if (queue == null || AccessTools.Field(panel.GetType(), "_boundAppearance") is not { } cache) return;
            cache.SetValue(panel, null);
            queue.Invoke(panel, null);
        }
        catch (Exception ex) { BridgeLog.Warn("Outfit refresh: " + ex.GetBaseException().Message); }
    }

    private static bool Preview(Node __0, CharacterModel __1, ref bool __result)
    {
        if (__0 is not Control panel || !Api.Ready || panel.GetNodeOrNull<Node2D>("VisualContainer") is not { } host)
            return true;
        if (panel.GetType().FullName == "STS2SkinChanger.Ui.CharacterModelPreviewPanel")
            _previewPanel = new(panel);
        Node2D? sprite = null;
        try
        {
            SelectionVoice.Reconcile(__1);
            var group = Api.GroupId(__1);
            var provider = group == null ? null : Api.CreatureProvider(group) ?? Api.DisplayedProvider(string.Empty, __1);
            var actor = Resolve(group, provider, __1.GetType().FullName);
            if (actor == null) return true;
            Resource? Load(string path) => actor == Veronica ? PrivateResource(path) :
                actor == Arabella ? Api.RuntimeResource(group!, path, true) :
                PrivateResource(path) ?? Api.RuntimeResource(group!, path, true);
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
                bool pending = true;
                void StopRetry()
                {
                    if (!pending) return;
                    pending = false;
                    tree.ProcessFrame -= Retry;
                }
                void Retry()
                {
                    if (!GodotObject.IsInstanceValid(model) || !model.IsInsideTree() || model.IsQueuedForDeletion())
                    {
                        StopRetry();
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
                    StopRetry();
                }
                tree.ProcessFrame += Retry;
                model.TreeExiting += StopRetry;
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
