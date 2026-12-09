using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Core.Features;

namespace STS2SkinChanger.Core;

/// <summary>
/// A Mod-character skin is not initialised, so its own <see cref="NCreature.SetAnimationTrigger"/>
/// postfix does not run. Forward each trigger to the skin selected for the creature's player.
/// Only triggers the game actually raises are forwarded. StartDeathAnim raises "Dead" only for
/// native-Spine visuals, so a Mod character built on Sprite2D (e.g. Hornet) never sends it.
/// </summary>
internal static class ModCharacterCreatureCallbacks
{
    internal static void Forward(NCreature creature, MethodBase original, object?[] arguments)
    {
        if (creature.Entity?.Player is not { } player || original is not MethodInfo method) return;
        var character = player.Character;
        var type = character.GetType();
        if (type.Assembly == typeof(MegaCrit.Sts2.Core.Models.CharacterModel).Assembly) return;

        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, character);
        if (SkinService.GetSelectedModCharacterSkin(character.Id.Entry) is not { } skin ||
            skin.CharacterType != type.FullName ||
            skin.CharacterAssembly != type.Assembly.GetName().Name)
            return;

        ManagedSkinModLoader.ReplayModCharacterCreaturePostfixes(skin, method, creature, arguments);
    }
}

[FeaturePatch(FeatureIds.Character)]
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
internal static class ModCharacterAnimationTriggerPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NCreature __instance, MethodBase __originalMethod, object[] __args)
    {
        try
        {
            ModCharacterCreatureCallbacks.Forward(__instance, __originalMethod, __args);
        }
        catch (Exception exception)
        {
            ModLog.Warn($"转发新角色皮肤的 {__originalMethod.Name} 回调失败：{exception.GetBaseException().Message}");
        }
    }
}
