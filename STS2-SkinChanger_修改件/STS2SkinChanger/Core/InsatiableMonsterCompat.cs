using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using Timer = Godot.Timer;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Bestiary;
using MegaCrit.Sts2.Core.Nodes.Vfx.Backgrounds;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

internal static class InsatiableMonsterCompat
{
    private const string ProviderId = "InsatiableIdleTest";
    private const string CrabGroupId = "kaiser_crab";
    private const string LinkedPortrait = "InsatiableLinkedDecimillipede";
    private static readonly Harmony Patcher = new(Entry.ModId + ".insatiable-monsters");
    private static string? _root;
    private static MethodInfo? _ready;
    private static NCreature? _replaying;
    private const string PendingPortrait = "SkinChangerInsatiablePortraitPending";
    private static MethodInfo? _crabReady;
    private const string CrabTimer = "SkinChangerInsatiableCrabTimer";
    private const string CrabPortrait = "InsatiableKaiserCrabBody";
    private const string CrabCombatBackgroundPath =
        "res://scenes/backgrounds/kaiser_crab_boss/kaiser_crab_boss_background.tscn";
    private static (Vector2 Crusher, Vector2 Rocket)? _crabSlotOffsets;
    private const string CrabNativeColor = "SkinChangerInsatiableCrabNativeColor";

    internal static bool Matches(string? id) =>
        string.Equals(id, ProviderId, StringComparison.OrdinalIgnoreCase);

    internal static void Prepare(Mod mod)
    {
        if (_ready != null || !Matches(mod.manifest?.id) || mod.state != ModLoadState.Loaded) return;
        try
        {
            var assembly = mod.assemblies.FirstOrDefault(candidate => Matches(candidate.GetName().Name));
            var boss = assembly?.GetType(ProviderId + ".BossVisual");
            if (boss == null) return;
            var ready = AccessTools.DeclaredMethod(boss, "Postfix", [typeof(NCreature)]);
            var mount = AccessTools.DeclaredMethod(boss, "MountPortrait");
            var linked = AccessTools.DeclaredMethod(boss, "MountLinkedDecimillipede");
            var crab = AccessTools.DeclaredMethod(AccessTools.Inner(boss, "CrabBodyReadyPatch"), "Postfix");
            var portrait = AccessTools.Inner(boss, "Portrait");
            if (ready == null || mount == null || linked == null || crab == null || portrait == null)
                throw new MissingMethodException("未找到怪物娘化的立绘入口。");

            var packPath = AccessTools.DeclaredMethod(boss, "GetPortraitPackPath", [typeof(string)]);
            var frame = AccessTools.Constructor(AccessTools.Inner(boss, "FrameStream"), [portrait]);
            var layers = AccessTools.Constructor(AccessTools.Inner(boss, "LayeredClip"), [typeof(AnimatedSprite2D), portrait]);
            if (packPath == null && (frame == null || layers == null))
                throw new MissingMethodException("未找到怪物娘化的资源读取入口。");

            _root = Path.GetFullPath(mod.path);
            var gate = new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(AllowCreature));
            Patcher.Patch(ready, prefix: new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(BeforeCreatureReady)));
            Patcher.Patch(mount, prefix: gate);
            Patcher.Patch(linked, prefix: gate);
            Patcher.Patch(crab,
                prefix: new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(BeforeCrab)),
                postfix: new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(AfterCrab)),
                transpiler: new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(EnableCrabBodyInBestiary)));
            var getPortrait = AccessTools.DeclaredMethod(boss, "GetPortrait", [typeof(NCreature)]);
            if (getPortrait != null)
                Patcher.Patch(getPortrait, postfix: new HarmonyMethod(
                    AccessTools.DeclaredMethod(typeof(InsatiableMonsterCompat), nameof(SupplyPreviewPortrait))
                        .MakeGenericMethod(getPortrait.ReturnType)));
            if (packPath != null)
            {
                Patcher.Patch(packPath, prefix: new HarmonyMethod(
                    typeof(InsatiableMonsterCompat), nameof(BeforeGetPortraitPackPath)));
            }
            else
            {
                var route = new HarmonyMethod(typeof(InsatiableMonsterCompat), nameof(RoutePackPath));
                Patcher.Patch(frame, transpiler: route);
                Patcher.Patch(layers, transpiler: route);
            }

            var readyTargets = new[]
            {
                (Target: AccessTools.Method(typeof(NCreature), "_Ready"), Callback: ready),
                (Target: AccessTools.Method(typeof(NKaiserCrabBossBackground), "_Ready"), Callback: crab)
            }.Where(pair => pair.Target != null &&
                Harmony.GetPatchInfo(pair.Target)?.Postfixes.Any(patch => patch.PatchMethod == pair.Callback) == true)
                .Select(pair => (MethodBase)pair.Target).ToArray();
            ManagedSkinModLoader.RebuildPatchedTargetWrappers(Patcher, readyTargets, "怪物娘化立绘");
            _crabReady = crab;
            _ready = ready;
            var streamed = AccessTools.DeclaredMethod(boss, "AddStreamedPortrait");
            if (streamed != null)
                Patcher.Patch(streamed, transpiler: new HarmonyMethod(
                    typeof(InsatiableMonsterCompat), nameof(RouteStreamedPortraitCleanup)));
        }
        catch (Exception exception)
        {
            ModLog.Warn("怪物娘化兼容初始化失败：" + exception.GetBaseException().Message);
        }
    }

    internal static IEnumerable<CodeInstruction> RouteStreamedPortraitCleanup(IEnumerable<CodeInstruction> instructions)
    {
        var subscribe = typeof(Node).GetEvent(nameof(Node.TreeExiting))!.GetAddMethod();
        var bind = AccessTools.DeclaredMethod(typeof(InsatiableMonsterCompat), nameof(BindStreamedPortraitCleanup));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(subscribe))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = bind;
            }
            yield return instruction;
        }
    }

    private static void BindStreamedPortraitCleanup(Node portrait, Action cleanup)
    {
        var disposed = false;
        var finishExit = Callable.From(() =>
        {
            if (disposed || (GodotObject.IsInstanceValid(portrait) && portrait.IsInsideTree())) return;
            disposed = true;
            cleanup();
        });

        // Moving the visuals into the defeat screen emits TreeExiting during reparent.
        // Check tree membership after the move before disposing the original animation.
        portrait.TreeExiting += () => finishExit.CallDeferred();
    }

    private static void SupplyPreviewPortrait<T>(NCreature __0, MethodBase __originalMethod, ref T? __result)
        where T : class
    {
        if (__result != null ||
            NBestiary.Instance?.Layout?.IsAncestorOf(__0) != true || !AllowCreature(__0)) return;
        var field = __0.Entity.Monster?.GetType().Name switch
        {
            "PhantasmalGardener" => "GardenerFirst",
            "Rocket" => "CrabRocket",
            "Crusher" => "CrabCrusher",
            _ => null
        };
        if (field != null)
            __result = AccessTools.DeclaredField(__originalMethod.DeclaringType!, field)?.GetValue(null) as T;
    }

    private static bool BeforeCreatureReady(NCreature __0)
    {
        if (!AllowCreature(__0)) return false;
        if (ReferenceEquals(__0, _replaying)) return true;
        SchedulePortrait(__0);
        return false;
    }

    private static void SchedulePortrait(NCreature creature)
    {
        var ready = _ready;
        var visuals = creature.Visuals;
        if (ready == null || !GodotObject.IsInstanceValid(visuals) ||
            visuals.HasMeta(PendingPortrait) ||
            visuals.GetNodeOrNull<Node>("InsatiableIdleTestSprite") != null) return;

        // Moving the visual tree into its transform wrapper triggers TreeExiting. The
        // provider disposes its layer images and rig on that signal, even during reparenting.
        visuals.SetMeta(PendingPortrait, true);
        DeferredDispatch.CallDeferred("InsatiableMonster.MountPortrait", creature, () =>
        {
            if (!GodotObject.IsInstanceValid(visuals)) return;
            if (!GodotObject.IsInstanceValid(creature) || !creature.IsInsideTree() ||
                !ReferenceEquals(creature.Visuals, visuals) || !AllowCreature(creature))
            {
                visuals.RemoveMeta(PendingPortrait);
                return;
            }

            if (creature.GetParent() is NBestiaryLayoutKaiserCrab layout)
            {
                if (!IsSelected(CrabGroupId) || !layout.GetCreatures().Contains(creature) ||
                    layout.GetNodeOrNull<NKaiserCrabBossBackground>("%KaiserCrab") is not { } background ||
                    background.GetNodeOrNull<Timer>(CrabTimer) is not { } bodyTimer)
                {
                    visuals.RemoveMeta(PendingPortrait);
                    return;
                }

                // The author's timer draws the body and clears the native crab in the
                // same callback. Only then let the focused claw mount its portrait.
                void MountWhenBodyIsReady()
                {
                    if (!GodotObject.IsInstanceValid(creature) || !GodotObject.IsInstanceValid(visuals) ||
                        !ReferenceEquals(creature.Visuals, visuals) || creature.IsQueuedForDeletion() ||
                        !layout.GetCreatures().Contains(creature) || !AllowCreature(creature))
                    {
                        bodyTimer.Timeout -= MountWhenBodyIsReady;
                        if (GodotObject.IsInstanceValid(visuals)) visuals.RemoveMeta(PendingPortrait);
                        return;
                    }

                    if (background.GetNodeOrNull<CanvasItem>(CrabPortrait) is not
                        { Visible: true, Modulate.A: > 0 }) return;

                    bodyTimer.Timeout -= MountWhenBodyIsReady;
                    visuals.RemoveMeta(PendingPortrait);
                    ReplayPortrait(creature, ready);
                }

                bodyTimer.Timeout += MountWhenBodyIsReady;
                MountWhenBodyIsReady();
                return;
            }

            visuals.RemoveMeta(PendingPortrait);
            ReplayPortrait(creature, ready);
        });
    }

    private static void ReplayPortrait(NCreature creature, MethodInfo ready)
    {
        var previous = _replaying;
        _replaying = creature;
        try { ready.Invoke(null, [creature]); }
        catch (Exception exception)
        {
            ModLog.Warn("怪物娘化立绘挂载失败：" + exception.GetBaseException().Message);
        }
        finally { _replaying = previous; }
    }

    private static bool AllowCreature(NCreature __0)
    {
        var monster = __0.Entity?.Monster;
        if (monster == null || SkinService.Catalog == null) return false;
        if (monster is Rocket or Crusher) return IsSelected(CrabGroupId);
        if (CultistHurtSkin.GetGroup(monster) is { } cultistGroup) return IsSelected(cultistGroup);
        var group = ContextualSkinControls.FindGroup(monster.Id.Entry, monster.GetType().Name);
        return group != null && IsSelected(group.Id);
    }

    private static IEnumerable<CodeInstruction> EnableCrabBodyInBestiary(IEnumerable<CodeInstruction> instructions)
    {
        // The author's body renderer already manages the native skeleton, artwork and tethers.
        // Skip its layout-name exclusion after BeforeCrab has verified the selected provider.
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldstr && Equals(instruction.operand, nameof(NBestiaryLayoutKaiserCrab)))
                instruction.operand = string.Empty;
            yield return instruction;
        }
    }

    internal static void ReplayBestiaryCrabBody(NKaiserCrabBossBackground background, NCreature? creature)
    {
        if (_crabReady == null || !IsSelected(CrabGroupId)) return;
        _crabReady.Invoke(null, [background]);

        if (background.GetNodeOrNull<Timer>(CrabTimer) is { } timer &&
            background.GetNodeOrNull<Node2D>("%Visuals") is { } native)
        {
            // Keep the skeleton processing while the author's timer loads the layers.
            var original = native.SelfModulate;
            native.SelfModulate = new Color(original.R, original.G, original.B, 0f);
            void RestoreNativeTint()
            {
                if (!timer.IsStopped() && background.GetNodeOrNull<Node>(CrabPortrait) == null) return;
                timer.Timeout -= RestoreNativeTint;
                if (GodotObject.IsInstanceValid(native)) native.SelfModulate = original;
            }
            timer.Timeout += RestoreNativeTint;
        }

        if (creature?.Entity?.Monster is not (Rocket or Crusher)) return;
        var slots = _crabSlotOffsets ??= ReadCrabCombatSlots();
        var offset = creature.Entity.Monster is Crusher ? slots.Crusher : slots.Rocket;
        creature.GlobalPosition = background.ToGlobal(offset);
    }

    private static (Vector2 Crusher, Vector2 Rocket) ReadCrabCombatSlots()
    {
        var scene = ModelDb.Encounter<KaiserCrabBoss>().CreateScene();
        Node? backdrop = null;
        try
        {
            backdrop = ResourceLoader.Load<PackedScene>(CrabCombatBackgroundPath).Instantiate();
            var crab = backdrop.GetNode<Node2D>("%KaiserCrab");
            // Combat places the encounter markers in its 1920 × 1080 design frame,
            // while the crab background scene uses that frame's center as its origin.
            var combatOrigin = new Vector2(1920, 1080) * 0.5f;
            var toCrab = crab.Transform.AffineInverse();
            return (toCrab * (scene.GetNode<Marker2D>("crusher").Position - combatOrigin),
                    toCrab * (scene.GetNode<Marker2D>("rocket").Position - combatOrigin));
        }
        finally
        {
            backdrop?.Free();
            scene.Free();
        }
    }

    private static bool BeforeCrab(NKaiserCrabBossBackground __0, out Node? __state)
    {
        __state = null;
        if (!IsSelected(CrabGroupId) || __0.GetNodeOrNull<Timer>(CrabTimer) != null) return false;
        __state = __0.GetChildCount() == 0 ? __0 : __0.GetChild(-1);
        return true;
    }

    private static void AfterCrab(NKaiserCrabBossBackground __0, Node? __state)
    {
        if (__state != null && __0.GetChildCount() > 0 &&
            __0.GetChild(-1) is Timer timer && timer != __state)
            timer.Name = CrabTimer;
    }

    internal static void RefreshCrabBackground()
    {
        if (_crabReady == null || NCombatRoom.Instance is not { } room) return;
        try
        {
            var selected = IsSelected(CrabGroupId);
            foreach (var background in room.FindChildren("*", "", true, false).OfType<NKaiserCrabBossBackground>())
            {
                var timer = background.GetNodeOrNull<Timer>(CrabTimer);
                if (timer == null)
                {
                    if (selected) _crabReady.Invoke(null, [background]);
                    continue;
                }

                timer.Paused = !selected;
                var art = background.GetNodeOrNull<CanvasItem>(CrabPortrait);
                if (art == null || art.Visible == selected) continue;
                art.Visible = selected;
                var native = background.GetNodeOrNull<Node2D>("%Visuals");
                if (native == null || !native.HasMethod("get_skeleton")) continue;
                using var skeletonValue = native.Call("get_skeleton");
                var skeleton = skeletonValue.AsGodotObject();
                if (skeleton == null || !skeleton.HasMethod("set_color")) continue;
                if (selected)
                {
                    using var colorValue = skeleton.Call("get_color");
                    var color = colorValue.AsColor();
                    background.SetMeta(CrabNativeColor, color);
                    color.A = 0;
                    using var ignored = skeleton.Call("set_color", color);
                }
                else
                {
                    using var color = background.GetMeta(CrabNativeColor, Colors.White);
                    using var ignored = skeleton.Call("set_color", color);
                }
            }
        }
        catch (Exception exception)
        {
            ModLog.Warn("怪物娘化帝皇蟹背景刷新失败：" + exception.GetBaseException().Message);
        }
    }

    private static bool IsSelected(string groupId) =>
        Matches(SkinService.Catalog?.ResolveGroupVisualProviderId(
            groupId, SkinService.GetDisplayedSelection(groupId)));

    private static bool BeforeGetPortraitPackPath(string __0, ref string __result)
    {
        __result = GetPackPath(__0 + ".pack");
        return false;
    }

    private static IEnumerable<CodeInstruction> RoutePackPath(IEnumerable<CodeInstruction> instructions)
    {
        var combine = AccessTools.Method(typeof(Path), nameof(Path.Combine), [typeof(ReadOnlySpan<string>)]);
        var replacement = AccessTools.Method(typeof(InsatiableMonsterCompat), nameof(ResolvePackPath));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(combine)) instruction.operand = replacement;
            yield return instruction;
        }
    }

    private static string ResolvePackPath(ReadOnlySpan<string> parts) => GetPackPath(parts[^1]);

    private static string GetPackPath(string fileName) =>
        Path.Combine(_root ?? throw new InvalidOperationException("怪物娘化目录尚未登记。"),
            "portraits-round2", Path.GetFileName(fileName));

    internal static void Replay(NCreature creature)
    {
        if (_ready == null || creature.Entity?.Monster == null) return;
        try
        {
            if (creature.Entity.Monster.GetType().Name.StartsWith("DecimillipedeSegment", StringComparison.Ordinal) &&
                creature.GetParent() is { } parent && parent.GetNodeOrNull<Node>(LinkedPortrait) is { } linked &&
                !AllowCreature(creature))
            {
                parent.RemoveChild(linked);
                linked.QueueFree();
            }

            if (AllowCreature(creature))
                SchedulePortrait(creature);
        }
        catch (Exception exception)
        {
            ModLog.Warn("怪物娘化立绘刷新失败：" + exception.GetBaseException().Message);
        }
    }
}
