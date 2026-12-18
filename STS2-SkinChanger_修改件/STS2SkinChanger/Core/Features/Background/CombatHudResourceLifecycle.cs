using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

using STS2SkinChanger.Core.Features;

namespace STS2SkinChanger.Core;

/// <summary>
/// A failing UI mod prefix must not strand the game's subscriptions on a freed combat UI.
/// Retain the exception for Godot's log; finish only the native cancellation/unsubscription.
/// </summary>
[FeaturePatch(FeatureIds.Background)]
[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi._ExitTree))]
internal static class CombatUiExitCleanupPatch
{
    [HarmonyFinalizer]
    private static Exception? Finalizer(NCombatUi __instance, Exception? __exception)
    {
        if (__exception == null) return null;
        try
        {
            (AccessTools.Field(typeof(NCombatUi), "_cts")?.GetValue(__instance) as CancellationTokenSource)?.Cancel();
        }
        catch (Exception exception)
        {
            ModLog.Warn("战斗界面退出异常后的任务取消失败：" + exception.GetBaseException().Message);
        }
        try
        {
            AccessTools.Method(typeof(NCombatUi), "DisconnectSignals")!.Invoke(__instance, null);
        }
        catch (Exception exception)
        {
            ModLog.Warn("战斗界面退出异常后的回调清理失败：" + exception.GetBaseException().Message);
        }
        ModLog.Warn("战斗界面扩展退出异常，已尝试补做原版任务取消和战斗回调清理，原始异常仍保留。");
        return __exception;
    }
}
