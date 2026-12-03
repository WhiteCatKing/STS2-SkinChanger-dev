using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2SkinChanger.Core.Features;

namespace STS2SkinChanger.Core;

[FeaturePatch(FeatureIds.Monster)]
[HarmonyPatch(typeof(Creature), "set_CurrentHp")]
internal static class CultistHurtSkin
{
    private const string HurtResource = "res://animations/monsters/cultists/cultists_hurt.tres";
    private const string HurtProvider = "\u6c50\u306e\u96e8\u3044 \u534a\u8840\u7206\u8863 csxjt&ghxjt";
    private const string AppliedMeta = "SkinChangerCultistHurtApplied";

    internal static bool IsIndividualGroup(string groupId) =>
        groupId is "damp_cultist" or "calcified_cultist";

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Creature __instance)
    {
        if (__instance.Monster is DampCultist or CalcifiedCultist &&
            NCombatRoom.Instance?.GetCreatureNode(__instance) is { } creature)
            Refresh(creature);
    }

    internal static void Refresh(NCreature creature)
    {
        var entity = creature.Entity;
        var groupId = entity.Monster switch
        {
            DampCultist => "damp_cultist",
            CalcifiedCultist => "calcified_cultist",
            _ => null
        };
        if (groupId == null || entity.IsDead || entity.MaxHp <= 0 || entity.CurrentHp > entity.MaxHp / 2)
            return;

        try
        {
            var visuals = creature.Visuals;
            if (visuals?.SpineBody is not { } spine || visuals.HasMeta(AppliedMeta)) return;

            var selection = SkinService.GetDisplayedSelection(groupId);
            var provider = SkinService.Catalog?.ResolveGroupVisualProviderId(groupId, selection);
            if (!string.Equals(provider, HurtProvider, StringComparison.OrdinalIgnoreCase) ||
                !SkinService.SelectedSkinProvidesResource(groupId, HurtResource)) return;

            var data = SkinService.GetOrLoadRuntimeResource(groupId, HurtResource, includeProviderDependencies: true);
            spine.SetSkeletonDataRes(new MegaSkeletonDataResource(data));
            visuals.SetUpSkin(entity.Monster!);
            if (spine.HasAnimation("idle_loop")) spine.GetAnimationState().SetAnimation("idle_loop", loop: true);
            visuals.SetMeta(AppliedMeta, true);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("Cultist hurt appearance", error);
        }
    }
}
