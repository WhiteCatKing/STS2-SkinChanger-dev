using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Core.Features;

namespace STS2SkinChanger.Core;

internal static class HornetLooseSkin
{
    internal const string ProviderId = "HornetPortraitBg";
    private const string SpriteName = "HornetSpineVisual";
    private static bool _reportedClips;

    internal static Node2D? FindSprite(NCreatureVisuals visuals) =>
        visuals.FindChild(SpriteName, recursive: true, owned: false) as Node2D;

    internal static void ReportClips(NCreatureVisuals visuals)
    {
        if (_reportedClips || FindSprite(visuals) is not { } sprite) return;
        try
        {
            var clips = new MegaSprite(sprite).GetSkeleton()?.GetData()?.GetAnimationNames();
            if (clips == null || clips.Count == 0) return;
            _reportedClips = true;
            ModLog.Info($"[大黄蜂娘化] 皮肤实际动画：{string.Join("、", clips)}。");
        }
        catch (Exception error)
        {
            ModLog.Warn($"[大黄蜂娘化] 读取皮肤动画失败：{error.GetBaseException().Message}");
        }
    }

    internal static void ReplayHit(NCreature creature)
    {
        if (creature.Entity?.Player is not { } player || creature.Visuals is not { } visuals ||
            FindSprite(visuals) is not { } sprite || !sprite.IsInsideTree()) return;
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var skin = SkinService.GetSelectedModCharacterSkin(player.Character.Id.Entry);
        if (skin?.ProviderId != ProviderId || skin.CharacterType != player.Character.GetType().FullName ||
            skin.CharacterAssembly != player.Character.GetType().Assembly.GetName().Name)
            return;

        try
        {
            // Replay just the audited hit callback. The author's initializer also installs a
            // repeating body-replacement timer, which would undo a switch back to vanilla.
            if (ManagedSkinModLoader.TryGetProviderAssemblyForInspection(ProviderId, out var assembly) &&
                assembly.GetType("HornetHitAnimPatch") is { } patch)
                AccessTools.DeclaredMethod(patch, "Postfix", [typeof(NCreature), typeof(string)])
                    ?.Invoke(null, [creature, "Hit"]);
        }
        catch (Exception error)
        {
            ModLog.Warn($"[大黄蜂娘化] 播放受击动作失败：{error.GetBaseException().Message}");
        }
    }
}

[FeaturePatch(FeatureIds.Character)]
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
internal static class HornetLooseSkinHitPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NCreature __instance, string trigger)
    {
        if (trigger == "Hit") HornetLooseSkin.ReplayHit(__instance);
    }
}
