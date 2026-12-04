using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core.Features;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

// Carry the actual rendered shop figure across the transition. The duplicate has no room
// script or signals and does not take over any of the combat creature's gameplay nodes.
internal static class FakeMerchantBattleFigure
{
    private static Node2D? _shopFigure;
    private static string? _selection;
    private static string? _spineSkin;

    internal static bool HasPendingShopFigure => _shopFigure != null;

    internal static void Capture(NFakeMerchant __instance)
    {
        _shopFigure?.Free();
        _shopFigure = null;
        _spineSkin = null;
        _selection = SkinService.GetDisplayedSelection(MerchantRuntimeAppearance.FakeMerchantGroupId);
        if (_selection == SkinCatalog.BaseOptionId || __instance.MerchantButton is not { } button) return;

        var figure = FindShopFigure(button);
        if (figure == null || (figure.GetClass() == "SpineSprite" &&
            HasNativeCombatClips(new MegaSprite(figure)))) return;

        _shopFigure = CopyArtwork(figure);
        _spineSkin = ReadSkin(figure);
    }

    internal static void Apply(NCreature creature)
    {
        if (creature.Entity.Monster is not FakeMerchantMonster || _shopFigure is not { } figure) return;
        _shopFigure = null;
        if (SkinService.GetDisplayedSelection(MerchantRuntimeAppearance.FakeMerchantGroupId) != _selection ||
            !NeedsShopFigure(creature))
        {
            figure.Free();
            return;
        }

        Attach(creature, figure, _spineSkin);
    }

    internal static void RefreshAfterSelection(NCreature creature)
    {
        if (creature.Entity.Monster is FakeMerchantMonster && NeedsShopFigure(creature))
            _ = RebuildFromShopPreviewAsync(creature, creature.Visuals);
    }

    internal static bool ShouldUseShopFigure(
        bool isBaseSelection,
        bool providesNativeMonsterScene,
        bool hasNativeCombatSpine,
        bool hasExistingVisualReplacement,
        bool bestiary) =>
        !isBaseSelection &&
        !providesNativeMonsterScene &&
        !hasExistingVisualReplacement &&
        (bestiary || !hasNativeCombatSpine);

    private static bool HasExistingVisualReplacement(NCreatureVisuals visuals)
    {
        if (Descendants(visuals).Any(node => node.HasMeta("NpcFeminization2Visual") &&
                node is CanvasItem { Visible: true }))
            return true;

        var body = visuals.Body;
        return GodotObject.IsInstanceValid(body) && !body.Visible &&
            Descendants(visuals).Any(node =>
                !ReferenceEquals(node, body) &&
                !body.IsAncestorOf(node) &&
                node is CanvasItem { Visible: true } item &&
                (item is Sprite2D or AnimatedSprite2D or TextureRect ||
                 item.GetClass() is "SpineSprite" or "SubViewportContainer"));
    }

    private static bool NeedsShopFigure(NCreature creature, bool bestiary = false)
    {
        const string group = MerchantRuntimeAppearance.FakeMerchantGroupId;
        var selection = SkinService.GetDisplayedSelection(group);
        var isBase = selection == SkinCatalog.BaseOptionId;
        if (isBase) return false;

        var providesNativeMonsterScene = SkinService.SelectedSkinProvidesResource(
            group,
            ContextualSkinControls.CanonicalScenePath("creature_visuals/fake_merchant_monster"));
        var hasNativeCombatSpine = !bestiary &&
            creature.Visuals.SpineBody is { } spine &&
            HasNativeCombatClips(spine) &&
            SkinService.SelectedSkinProvidesResource(
                group,
                "res://animations/backgrounds/fake_merchant_room/top/fake_merchant_top.tres");
        return ShouldUseShopFigure(
            isBase,
            providesNativeMonsterScene,
            hasNativeCombatSpine,
            HasExistingVisualReplacement(creature.Visuals),
            bestiary);
    }

    internal static void RefreshBestiaryPreview(NCreature creature)
    {
        if (creature.Entity.Monster is FakeMerchantMonster &&
            NeedsShopFigure(creature, bestiary: true) &&
            !creature.Visuals.HasMeta("SkinChangerBestiaryShopFigure"))
        {
            creature.Visuals.SetMeta("SkinChangerBestiaryShopFigure", true);
            _ = RebuildFromShopPreviewAsync(creature, creature.Visuals, bestiary: true);
        }
    }

    private static async Task RebuildFromShopPreviewAsync(NCreature creature, NCreatureVisuals visuals, bool bestiary = false)
    {
        // The shop skin may apply its skeleton from a room callback on a later frame. Let it
        // finish in a hidden native preview, then copy only the rendered figure into combat.
        var selection = SkinService.GetDisplayedSelection(MerchantRuntimeAppearance.FakeMerchantGroupId);
        Control? host = null;
        try
        {
            var preview = MerchantRuntimeAppearance.InstantiateMerchantPreviewScene(
                MerchantRuntimeAppearance.FakeMerchantGroupId).Scene;
            host = new Control { Visible = false, Size = new Vector2(1920, 1080) };
            var tree = creature.GetTree();
            creature.AddChild(host);
            host.AddChild(preview);
            var button = ((NFakeMerchant)preview).MerchantButton;
            var native = button.GetNodeOrNull<Node2D>("%MerchantVisual");
            // [延迟调度/ProcessFrame] 原触发时机：战斗内换假商人皮肤后拉起隐藏预览并逐帧轮询最终售货精灵；
            // 最早可执行帧：入队下一 ProcessFrame 起每帧一次；顺序依赖：须等隐藏预览内第三方房间回调替换完骨骼后再复制；
            // 能否合并：由 creature.Visuals 与 selection 校验淘汰旧选择；重试上限：30 帧；
            // 取消条件：!IsInstanceValid(creature) || !creature.IsInsideTree() || creature.Visuals != visuals || selection 变更 || !NeedsShopFigure(creature) 或已安装完成。
            var startFrame = DeferredDispatch.CurrentFrame();
            for (var frame = 0; frame < 30; frame++)
            {
                await host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (!GodotObject.IsInstanceValid(creature) || !creature.IsInsideTree() ||
                    creature.Visuals != visuals || selection != SkinService.GetDisplayedSelection(
                        MerchantRuntimeAppearance.FakeMerchantGroupId) || !NeedsShopFigure(creature, bestiary)) return;

                var done = false;
                DeferredDispatch.RunTrackedPoll(
                    "FakeMerchantBattleFigure.ProbeStep",
                    creature,
                    () =>
                    {
                        var figure = FindShopFigure(button);
                        if (figure == null) return false;
                        if (!bestiary && figure.GetClass() == "SpineSprite" && HasNativeCombatClips(new MegaSprite(figure)))
                        {
                            done = true;
                            return true;
                        }

                        if (ReferenceEquals(native, figure) && frame < 29 &&
                            SkinService.GetSelectedRuntimeProvider(MerchantRuntimeAppearance.FakeMerchantGroupId) != null)
                            return false;
                        var result = CopyArtwork(figure);
                        if (result == null) return false;
                        Attach(creature, result, ReadSkin(figure), bestiary);
                        done = true;
                        return true;
                    },
                    DeferredDispatchRisk.Normal,
                    startFrame);
                if (done) return;
            }
        }
        catch (Exception error)
        {
            ModLog.Warn("假商人战斗外观预览重建失败：" + error.GetBaseException().Message);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(host)) host.QueueFree();
        }
    }

    private static bool HasNativeCombatClips(MegaSprite spine) =>
        spine.HasAnimation("combat_idle_loop") && spine.HasAnimation("attack") &&
        spine.HasAnimation("hurt") && spine.HasAnimation("die");

    private static Node2D? FindShopFigure(Node button) =>
        Descendants(button).OfType<Node2D>().FirstOrDefault(node =>
            node.Visible && node.GetClass() == "SpineSprite" && node.HasMeta("NpcFeminization2Visual")) ??
        button.GetNodeOrNull<Node2D>("%MerchantVisual");

    private static Node2D? CopyArtwork(Node2D figure)
    {
        if (figure.GetClass() == "SpineSprite")
        {
            using var data = figure.Get("skeleton_data_res");
            if (data.AsGodotObject() is not Resource skeletonData) return null;
            // Neow's shop Spine has an attached viewport and presentation controls.
            // Copy the skeleton resource, not those children or their viewport textures.
            using var created = ClassDB.Instantiate("SpineSprite");
            var spine = (Node2D)created.AsGodotObject();
            spine.Set("skeleton_data_res", skeletonData);
            return spine;
        }

        return figure is Sprite2D { Texture: { } texture } image
            ? new Sprite2D { Texture = texture, Centered = image.Centered, Offset = image.Offset }
            : null;
    }

    private static string? ReadSkin(Node2D figure)
    {
        if (figure.GetClass() != "SpineSprite" || new MegaSprite(figure).GetSkeleton() is not { } skeleton)
            return null;

        using var skin = skeleton.BoundObject.Call("get_skin");
        using var name = skin.AsGodotObject()?.Call("get_name") ?? default;
        return name.AsString();
    }

    private static void Attach(NCreature creature, Node2D figure, string? skinName, bool bestiary = false)
    {
        var body = creature.Visuals.Body;
        figure.Hide();
        creature.Visuals.AddChild(figure);
        var nativeBounds = creature.Visuals.SpineBody?.GetSkeleton()?.GetBounds();
        var targetHeight = nativeBounds is { Size.Y: > 0 } bounds
            ? bounds.Size.Y * Math.Abs(body.Scale.Y)
            : creature.Visuals.Bounds.Size.Y;
        if (figure.GetClass() == "SpineSprite")
        {
            var spine = new MegaSprite(figure);
            // [延迟调度/HighRiskEnterOnly] 原触发时机：Attach 挂上复制出的假商人 SpineSprite 后经 RunWhenSpineReady 等待骨架就绪；
            // 最早可执行帧：Spine 骨架就绪帧；顺序依赖：须待原生 Spine 建骨完成后设皮肤/待机动作并按包围盒缩放（仅落盘 ENTER）；
            // 能否合并：单实例单次回调；重试上限：1 次（由游戏 RunWhenSpineReady 驱动）；
            // 取消条件：skeleton == null 或节点失效。
            var enqueueFrame = DeferredDispatch.CurrentFrame();
            figure.RunWhenSpineReady(spine, state =>
            {
                DeferredDispatch.RunTracked(
                    "FakeMerchantBattleFigure.AttachSpineReady",
                    creature,
                    () =>
                    {
                        var skeleton = spine.GetSkeleton();
                        if (skeleton == null)
                        {
                            figure.QueueFree();
                            return;
                        }
                        if (!string.IsNullOrEmpty(skinName))
                        {
                            skeleton.SetSkinByName(skinName);
                            skeleton.SetSlotsToSetupPose();
                        }
                        var idle = new[] { "idle_loop", "idle", "relaxed_loop" }.FirstOrDefault(spine.HasAnimation);
                        if (idle != null) state.SetAnimation(idle, loop: true);
                        if (bestiary) state.Apply(skeleton);
                        FitAndFloat(creature, figure, body, skeleton.GetBounds(), targetHeight, bestiary);
                    },
                    DeferredDispatchRisk.HighRiskEnterOnly,
                    enqueueFrame);
            });
        }
        else if (figure is Sprite2D image)
        {
            FitAndFloat(creature, figure, body, image.GetRect(), targetHeight, bestiary);
        }

        ModLog.Info($"假商人战斗沿用售货骨骼：{SkinService.GetDisplayedSelection(MerchantRuntimeAppearance.FakeMerchantGroupId)}。");
    }

    private static void FitAndFloat(
        NCreature creature, Node2D figure, Node2D body, Rect2 bounds, float targetHeight, bool bestiary)
    {
        if (!GodotObject.IsInstanceValid(body) || !GodotObject.IsInstanceValid(creature.Visuals) ||
            bounds.Size.Y <= 0 || targetHeight <= 0 ||
            HasExistingVisualReplacement(creature.Visuals))
        {
            figure.QueueFree();
            return;
        }

        var scale = targetHeight / bounds.Size.Y;
        figure.Scale = new Vector2(scale, scale);
        var anchor = bestiary
            ? creature.Visuals.ToLocal(creature.GetBottomOfHitbox())
            : body.Position;
        figure.Position = anchor - new Vector2(bounds.GetCenter().X, bounds.End.Y) * scale;
        body.Hide();
        figure.Show();
        var tween = figure.CreateTween().SetLoops().SetTrans(Tween.TransitionType.Sine);
        var position = figure.Position;
        tween.TweenProperty(figure, "position", position + Vector2.Up * 16f, 1.1);
        tween.TweenProperty(figure, "position", position, 1.1);
    }

    private static IEnumerable<Node> Descendants(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}


[FeaturePatch(FeatureIds.Merchant)]
[HarmonyPatch(typeof(NFakeMerchant), nameof(NFakeMerchant.FoulPotionThrown))]
internal static class FakeMerchantBattleFigureCapturePatch
{
    private static void Prefix(NFakeMerchant __instance)
    {
        try
        {
            FakeMerchantBattleFigure.Capture(__instance);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("假商人售货骨骼抓取", error);
        }
    }
}

[FeaturePatch(FeatureIds.Merchant)]
[HarmonyPatch(typeof(NCreature), nameof(NCreature._Ready))]
internal static class FakeMerchantBattleFigureReadyPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NCreature __instance)
    {
        if (!FakeMerchantBattleFigure.HasPendingShopFigure)
        {
            return;
        }

        try
        {
            FakeMerchantBattleFigure.Apply(__instance);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("假商人战斗外观", error);
        }
    }
}
