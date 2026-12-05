using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

/// <summary>Selection contract for LJHcX's native, DLL-backed character presentations.</summary>
internal static class LjhcxSkinCompat
{
    internal const string GroupId = "ironclad";
    private const string ProviderId = "SoloveyIroncladSkin";
    private static readonly Harmony Patches = new(Entry.ModId + ".ljhcx");
    private static readonly HashSet<Assembly> BoundAssemblies = [];
    private static object? _disabledProfile;
    private static Action<Control>? _refreshScreen;
    private static Func<bool>? _authorEnabled;
    private static Func<Texture2D, Texture2D>? _portrait;
    private static Action? _loadPreviewArt;
    private static ConstructorInfo? _previewConstructor;
    private static FieldInfo? _previewHeight;
    private static readonly ConditionalWeakTable<Node, object> SelectionPreviews = new();

    internal static bool Matches(SkinModDescriptor mod) =>
        mod.HasDll && mod.PckPath == null &&
        mod.ResourceNamespaceId.Equals(ProviderId, StringComparison.OrdinalIgnoreCase);

    internal static void Install()
    {
        AppDomain.CurrentDomain.AssemblyLoad += (_, args) => Bind(args.LoadedAssembly);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) Bind(assembly);
    }

    private static void Bind(Assembly assembly)
    {
        if (assembly.GetName().Name != ProviderId || !BoundAssemblies.Add(assembly)) return;
        try
        {
            Type Type(string name) => assembly.GetType(ProviderId + "." + name, throwOnError: true)!;
            var profile = Type("PlayerSkinProfile");
            var profileEnabled = AccessTools.PropertyGetter(profile, "Enabled");
            var localEnabled = AccessTools.PropertyGetter(Type("SkinOptions"), "Enabled");
            var forPlayer = AccessTools.DeclaredMethod(Type("PlayerSkin"), "For", [typeof(Player)]);
            var refresh = AccessTools.DeclaredMethod(Type("SkinVisibility"), "RefreshScreen", [typeof(Control)]);
            var constructor = AccessTools.Constructor(profile, [typeof(bool)]);
            if (profileEnabled == null || localEnabled == null || forPlayer?.ReturnType != profile ||
                refresh == null || constructor == null)
                throw new MissingMethodException("LJHcX skin selection contract");

            _disabledProfile = constructor.Invoke([false]);
            _refreshScreen = refresh.CreateDelegate<Action<Control>>();
            Patches.Patch(profileEnabled, prefix: Callback(nameof(AllowProfile)));
            Patches.Patch(localEnabled, postfix: Callback(nameof(FilterLocalAppearance)));
            Patches.Patch(forPlayer, postfix: Callback(nameof(FilterPlayerProfile)));
            _authorEnabled = localEnabled.CreateDelegate<Func<bool>>();
            _portrait = AccessTools.DeclaredMethod(Type("Entry"), "Portrait", [typeof(Texture2D)])
                ?.CreateDelegate<Func<Texture2D, Texture2D>>();
            _loadPreviewArt = AccessTools.DeclaredMethod(Type("SoloveyCombatIdle"), "Load", System.Type.EmptyTypes)
                ?.CreateDelegate<Action>();
            var preview = Type("SoloveyShopIdle");
            _previewConstructor = AccessTools.Constructor(preview, System.Type.EmptyTypes);
            _previewHeight = AccessTools.DeclaredField(preview, "Height");
            if (AccessTools.DeclaredMethod(preview, "_Process", [typeof(double)]) is { } updatePreview)
                Patches.Patch(updatePreview, transpiler: Callback(nameof(UseCombatIdleForSelectionPreview)));
            ModLog.Info("已接入苏罗薇的本机和逐玩家皮肤选择。");
        }
        catch (Exception exception)
        {
            Patches.UnpatchAll(Patches.Id);
            _disabledProfile = null;
            _refreshScreen = null;
            _authorEnabled = null;
            _portrait = null;
            _loadPreviewArt = null;
            _previewConstructor = null;
            _previewHeight = null;
            ModLog.Warn("苏罗薇皮肤接口未能安装：" + exception.GetBaseException().Message);
        }
    }

    private static HarmonyMethod Callback(string name) => new(typeof(LjhcxSkinCompat), name);

    private static bool AllowsSelection(string selection) =>
        selection.Equals(ProviderId, StringComparison.OrdinalIgnoreCase);

    private static void FilterLocalAppearance(ref bool __result) =>
        __result &= AllowsSelection(SkinService.GetDisplayedSelection(GroupId));

    private static void FilterPlayerProfile(Player? __0, ref object __result)
    {
        if (__0 == null) return;
        if (__0.Character is not Ironclad ||
            !AllowsSelection(MultiplayerSkinSync.GetSelectionForCreature(__0.Creature, GroupId)))
            __result = _disabledProfile!;
    }

    private static bool AllowProfile(object __instance, ref bool __result)
    {
        if (!ReferenceEquals(__instance, _disabledProfile)) return true;
        __result = false;
        return false;
    }

    private static bool ShowsSelection(string? groupId) =>
        groupId == GroupId && AllowsSelection(SkinService.GetDisplayedSelection(GroupId)) &&
        _authorEnabled?.Invoke() == true;

    internal static Texture2D? GetSelectionPortrait(string groupId, string characterId, bool locked)
    {
        if (locked || _portrait == null || !ShowsSelection(groupId)) return null;
        var original = SkinService.LoadCharacterSelectIcon(characterId, locked: false);
        return original == null ? null : _portrait(original);
    }

    internal static void ApplySelectionPreview(NCreatureVisuals visuals, string? groupId)
    {
        if (_loadPreviewArt == null || _previewConstructor == null || _previewHeight == null ||
            !ShowsSelection(groupId)) return;

        // Use the author's ambient actor. It owns its mesh and lifetime without joining
        // combat, creating attack effects, or requiring a real Player.RunState.
        _loadPreviewArt();
        var actor = (Node2D)_previewConstructor.Invoke(null);
        try
        {
            var bounds = visuals.Bounds;
            actor.Name = "SoloveyShopIdle";
            actor.Position = new Vector2(bounds.Position.X + bounds.Size.X * 0.5f,
                bounds.Position.Y + bounds.Size.Y);
            _previewHeight.SetValue(actor, bounds.Size.Y / 1.3f);
            SelectionPreviews.Add(actor, new object());
            visuals.AddChild(actor);
        }
        catch
        {
            actor.QueueFree();
            throw;
        }
    }

    // The author uses the same renderer in shops. Change only the clip for an instance
    // created by the selection preview, preserving the author's shop pose and draw code.
    private static IEnumerable<CodeInstruction> UseCombatIdleForSelectionPreview(
        IEnumerable<CodeInstruction> instructions)
    {
        var resolve = AccessTools.DeclaredMethod(typeof(LjhcxSkinCompat), nameof(ResolvePreviewClip));
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.opcode != OpCodes.Ldstr || !Equals(instruction.operand, "DAMAGE_STUN")) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, resolve);
        }
    }

    private static string ResolvePreviewClip(string clip, Node actor) =>
        SelectionPreviews.TryGetValue(actor, out _) ? "ASTAND" : clip;

    internal static void ClearPreviousSelectionPresentation(Control screen, string groupId)
    {
        if (groupId != GroupId || AllowsSelection(SkinService.GetDisplayedSelection(GroupId))) return;
        // Run the author's deactivation before the new skin restores its own title and scene.
        try { _refreshScreen?.Invoke(screen); }
        catch (Exception exception) { ModLog.Warn("清理苏罗薇选角外观失败：" + exception.GetBaseException().Message); }
    }
}

