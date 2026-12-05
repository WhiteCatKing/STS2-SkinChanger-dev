using System.Reflection;
using HarmonyLib;
using Godot;
using STS2SkinChanger.Ui;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;

namespace STS2SkinChanger.Core;

internal static class RedHoodCompanionCompat
{
    private const string Provider = "RedHoodNecrobinder";
    private static readonly Harmony Patcher = new(Entry.ModId + ".redhood-companion");

    internal static void ApplyInitialLocalAppearance(string providerId)
    {
        const string groupId = "necrobinder";
        if (providerId.Equals(Provider, StringComparison.OrdinalIgnoreCase) &&
            SkinService.GetSelectedRuntimeProvider(groupId) == providerId &&
            SkinService.GetDisplayedSelection(groupId) == SkinService.Config.GetSelection(groupId))
        {
            ManualCharacterVariantBridge.ApplyLocalChoice(groupId);
        }
    }

    internal static void Prepare(Assembly assembly)
    {
        if (assembly.GetName().Name != Provider) return;

        Patch(assembly, Provider + ".NativeCreatureVisuals", "Prefix",
            [typeof(Creature), typeof(NCreatureVisuals).MakeByRefType()], nameof(AllowVisualFactory),
            nameof(KeepNativeVisualFactoryResult));
        Patch(assembly, Provider + ".Mod", "AttachCombat", [typeof(NCreature)], nameof(AllowCombatActor));
        Patch(assembly, Provider + ".Mod", "Decorate", [typeof(Node), typeof(string)], nameof(AllowRestSiteActor));
    }

    private const string SelectScene = "res://RedHoodNecrobinder/portraits/selection.tscn";

    internal static void DecorateSelectBackground(Control background, string groupId)
    {
        if (background.SceneFilePath != SelectScene ||
            SkinService.GetSelectedRuntimeProvider(groupId) is not { } provider ||
            ManagedSkinModLoader.GetActiveProviderAssembly(provider) is not { } assembly ||
            assembly.GetName().Name != Provider)
            return;

        // The author's NodeAdded callback is deferred and may be suspended while the
        // provider is being switched. Use the same idempotent author callback on our rebuild.
        var decorate = AccessTools.DeclaredMethod(assembly.GetType(Provider + ".Mod"),
            "Decorate", [typeof(Node), typeof(string)]);
        decorate?.Invoke(null, [background, SelectScene]);
    }

    private static void Patch(Assembly assembly, string type, string name, Type[] arguments, string prefix, string? postfix = null)
    {
        var owner = assembly.GetType(type);
        var method = owner == null ? null : AccessTools.DeclaredMethod(owner, name, arguments);
        if (method == null || Harmony.GetPatchInfo(method)?.Owners.Contains(Patcher.Id) == true) return;
        Patcher.Patch(method, prefix: new HarmonyMethod(typeof(RedHoodCompanionCompat), prefix),
            postfix: postfix == null ? null : new HarmonyMethod(typeof(RedHoodCompanionCompat), postfix));
    }

    internal static bool UsesIndependentOsty(Creature creature) =>
        creature.Monster is Osty && creature.PetOwner is { } owner &&
        (MultiplayerSkinSync.GetScopedSelections() != null
            ? MultiplayerSkinSync.HasIndependentRemoteOsty(creature)
            : LocalContext.IsMe(owner) && SkinService.Config.CompanionSelectionDecoupled);

    private static bool AllowVisualFactory(Creature __0, ref bool __result)
    {
        if (!UsesIndependentOsty(__0)) return true;

        // This is the author's prefix, not Creature.CreateVisuals itself. Returning true from
        // the author callback leaves the game and the selected Osty provider's factory in charge.
        __result = true;
        return false;
    }

    private static void KeepNativeVisualFactoryResult(bool __result, NCreatureVisuals __1)
    {
        // The author's false return means it built the body itself. Reuse the existing
        // ownership marker so the final scoped Creature hook does not recreate the host scene.
        if (!__result && __1 != null)
            __1.SetMeta(ContextualSkinControls.ManagedCombatSceneMeta, true);
    }

    // A shared executor can stay active in another scope. The local camp actor still follows
    // the local Necrobinder selection, including a selection that delegates to this assembly.
    private static bool AllowRestSiteActor(Node __0, MethodBase __originalMethod)
    {
        if (__0 is not NRestSiteCharacter { Player: { } player } || !LocalContext.IsMe(player))
            return true;

        return SkinService.GetSelectedRuntimeProvider("necrobinder") is { } providerId &&
            ManagedSkinModLoader.IsProviderAssemblyFor(providerId, __originalMethod.DeclaringType!.Assembly);
    }

    private static bool AllowCombatActor(NCreature __0) => !UsesIndependentOsty(__0.Entity);
}
