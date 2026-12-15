using System.Globalization;
using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui.LoadOrderWarning;

internal static class LoadOrderWarningController
{
    private static bool _pending;
    private static bool _showingPopup;
    private static bool _restartRequested;
    private static bool _shownThisSession;
    private static bool _autoReorderedThisSession;
    private static LoadOrderPromptPlan? _pendingPlan;
    private static Mod[] _reorderTargets = [];

    internal static bool IsPending => _pending;
    internal static bool IsShowingOrPending => _pending || _showingPopup;
    internal static bool IsRestartRequested => _restartRequested;

    internal delegate bool AutoMoveAttempt(IReadOnlyList<Mod> providersAboveSelf, out string? errorMessage);

    public static void Schedule()
    {
        if (_shownThisSession)
        {
            return;
        }

        var currentOrder = BuildOrderSnapshot();
        var previousOrder = SkinService.GetLastKnownSkinProviderOrder();
        var providersAboveSelf = ManagedSkinModLoader.SkinProvidersBeforeSelf;
        var hasExternalManager = LoadOrderRiskDetector.IsExternalLoadOrderManagerLoaded(ModManager.Mods);
        IReadOnlyList<DangerousLoadOrderProvider> dangerousProviders = [];
        if (providersAboveSelf.Count > 0)
        {
            ModLog.Info(LoadOrderRiskDetector.FormatProvidersAboveSelfLogLine(providersAboveSelf));
            dangerousProviders = LoadOrderRiskDetector.DetectDangerousProviders(
                providersAboveSelf,
                SkinService.Catalog);
            if (dangerousProviders.Count > 0)
            {
                ModLog.Warn(LoadOrderRiskDetector.FormatRiskLogLine(dangerousProviders));
            }
        }

        var isFirstInstall = previousOrder == null && !SkinService.HasLoadOrderHistory();
        var isUpgradeBaseline = previousOrder == null && !isFirstInstall;
        var isLegacySnapshot = previousOrder != null && previousOrder.Any(Entry.IsSelfModId);
        var orderChanged = previousOrder != null &&
                           !isLegacySnapshot &&
                           !currentOrder.SequenceEqual(previousOrder, StringComparer.OrdinalIgnoreCase);

        var shouldShowWarning = SkinService.ShouldShowLoadOrderWarning(
            ManagedSkinModLoader.IsBeforeAllSkinProviders);
        var plan = LoadOrderRiskDetector.ResolvePromptPlan(
            hasExternalManager,
            isFirstInstall,
            isUpgradeBaseline || isLegacySnapshot,
            orderChanged,
            shouldShowWarning,
            providersAboveSelf,
            dangerousProviders);

        if (plan.Kind == LoadOrderPromptKind.None)
        {
            if (plan.SaveSnapshotOnSchedule)
            {
                SkinService.SetLastKnownSkinProviderOrder(currentOrder);
            }

            return;
        }

        var (effectivePlan, snapshotToSave) = PreparePlanForDisplay(
            plan,
            providersAboveSelf,
            currentOrder,
            TryAutoMoveFirstInstall);
        if (snapshotToSave != null)
        {
            SkinService.SetLastKnownSkinProviderOrder(snapshotToSave);
        }

        _pendingPlan = effectivePlan;
        _reorderTargets = providersAboveSelf.ToArray();
        _pending = true;
        ModLog.Info(DescribeScheduledPlan(effectivePlan, hasExternalManager));
        TryShow();
    }

    internal static (LoadOrderPromptPlan EffectivePlan, string[]? SnapshotToSave) PreparePlanForDisplay(
        LoadOrderPromptPlan plan,
        IReadOnlyList<Mod> providersAboveSelf,
        string[] currentOrder,
        AutoMoveAttempt tryAutoMove)
    {
        if (plan.ShouldAutoMove)
        {
            if (tryAutoMove(providersAboveSelf, out var errorMessage))
            {
                return (plan, []);
            }

            var fallbackPlan = LoadOrderRiskDetector.ResolveAutoMoveFailureFallbackPlan(
                providersAboveSelf,
                errorMessage);
            return (fallbackPlan, currentOrder);
        }

        return (plan, plan.SaveSnapshotOnSchedule ? currentOrder : null);
    }

    internal static LoadOrderPromptPlan? TryApplyPlayerRequestedReorder(
        IReadOnlyList<Mod> reorderTargets,
        Action<string[]> moveSelfBeforeSkinProviders,
        Action saveEmptySnapshot)
    {
        try
        {
            moveSelfBeforeSkinProviders(reorderTargets
                .Select(mod => mod.manifest?.id ?? string.Empty)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToArray());
            saveEmptySnapshot();
            return null;
        }
        catch (Exception exception)
        {
            var errorMessage = exception.GetBaseException().Message;
            ModLog.Error("按玩家请求调整皮肤 Mod 加载顺序失败：" + errorMessage);
            return LoadOrderRiskDetector.ResolveAutoMoveFailureFallbackPlan(reorderTargets, errorMessage);
        }
    }

    private static bool TryAutoMoveFirstInstall(
        IReadOnlyList<Mod> providersAboveSelf,
        out string? errorMessage)
    {
        if (_autoReorderedThisSession)
        {
            errorMessage = null;
            return true;
        }

        try
        {
            MoveSelfBeforeSkinProviders(providersAboveSelf
                .Select(mod => mod.manifest?.id ?? string.Empty)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToArray());
            _autoReorderedThisSession = true;
            errorMessage = null;
            ModLog.Info(
                "已自动将皮肤切换器-Skin Changer 移到排在前面的皮肤 Mod 之前；需要重启游戏后才能开始接管。");
            return true;
        }
        catch (Exception exception)
        {
            errorMessage = exception.GetBaseException().Message;
            ModLog.Error("自动调整皮肤 Mod 加载顺序失败：" + errorMessage);
            return false;
        }
    }

    private static string DescribeScheduledPlan(LoadOrderPromptPlan plan, bool hasExternalManager) =>
        plan.Kind switch
        {
            LoadOrderPromptKind.FirstInstallAutoMoved =>
                $"已自动调整首次安装顺序（前置皮肤={plan.ProviderCount}），准备显示重启提示。",
            LoadOrderPromptKind.ManualWithExternalManager =>
                $"检测到 LoadOrderManager 且有 {plan.ProviderCount} 个皮肤 Mod 排在本 Mod 前面，准备显示手动调整提示（不自动移动）。",
            LoadOrderPromptKind.AutoMoveFailedManual =>
                $"自动调整皮肤 Mod 顺序失败（前置皮肤={plan.ProviderCount}），已退回手动调整提示。",
            _ =>
                $"检测到 {plan.ProviderCount} 个皮肤 Mod 排在本 Mod 之前（LoadOrderManager={hasExternalManager}），准备显示加载顺序提醒。"
        };

    // Only the providers currently above SkinChanger matter. Ordering changes after SkinChanger
    // (or among unrelated mods) must not trigger the prompt; comparing the full mod list was
    // unstable because other mod managers also re-sort the tail on every launch.
    private static string[] BuildOrderSnapshot() =>
        ManagedSkinModLoader.SkinProvidersBeforeSelf
            .Select(mod => mod.manifest?.id ?? string.Empty)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static void TryShow()
    {
        var container = NModalContainer.Instance;
        if (!_pending || _shownThisSession || _pendingPlan == null ||
            container == null || container.OpenModal != null)
        {
            return;
        }

        _pending = false;
        _showingPopup = true;
        try
        {
            TaskHelper.RunSafely(ShowWarning(container, _pendingPlan));
        }
        catch
        {
            _showingPopup = false;
            throw;
        }
    }

    private static async Task ShowWarning(NModalContainer container, LoadOrderPromptPlan plan)
    {
        var scheduleFallbackPopup = false;
        try
        {
            var popup = NGenericPopup.Create();
            if (popup == null)
            {
                ModLog.Warn("游戏未能创建加载顺序提示框。");
                _pending = true; // 在下一个钩子重试
                return;
            }

            container.Add(popup);
            var confirmation = popup.WaitForConfirmation(
                new LocString("main_menu_ui", "MOD_NOT_LOADED_POPUP.description"),
                new LocString("main_menu_ui", "MOD_NOT_LOADED_POPUP.title"),
                new LocString("main_menu_ui", "GENERIC_POPUP.cancel"),
                new LocString("main_menu_ui", "GENERIC_POPUP.confirm"));
            var verticalPopup = popup.GetNodeOrNull<NVerticalPopup>("VerticalPopup");
            if (verticalPopup == null)
            {
                ModLog.Error("加载顺序提示框缺少 VerticalPopup 节点，无法显示。");
                popup.QueueFree();
                _pending = true;
                return;
            }

            verticalPopup.SetText(
                ModLocalization.Get(ModText.LoadOrderTitle),
                BuildPromptMessage(plan));
            if (plan.ShowRestartButton)
            {
                verticalPopup.YesButton.SetText(ModLocalization.Get(ModText.PrioritizeAndRestart));
                verticalPopup.NoButton.SetText(ModLocalization.Get(
                    plan.ShouldAutoMove ? ModText.Acknowledge : ModText.LoadOrderDecline));
            }
            else
            {
                verticalPopup.YesButton.SetText(ModLocalization.Get(ModText.Acknowledge));
                verticalPopup.NoButton.Hide();
            }

            _pendingPlan = null;
            _shownThisSession = true;
            ModLog.Info(plan.Kind switch
            {
                LoadOrderPromptKind.ManualWithExternalManager =>
                    "已显示 LoadOrderManager 加载顺序手动调整提示框。",
                LoadOrderPromptKind.AutoMoveFailedManual =>
                    "已显示自动排序失败的手动调整提示框。",
                LoadOrderPromptKind.OrderChoice =>
                    "已显示“重启并自动排序 / 先不了”加载顺序提示框。",
                _ =>
                    "已显示需要重启才能生效的加载顺序提示框。"
            });

            var confirmed = await confirmation;
            if (!plan.ShowRestartButton)
            {
                ModLog.Info("玩家确认已知晓加载顺序提示（未执行自动移动或重启）。");
                return;
            }

            if (!plan.ShouldAutoMove)
            {
                if (!confirmed)
                {
                    ModLog.Info("玩家选择“先不了”，保留当前 Mod 顺序（排好前下次启动仍会提醒）。");
                    return;
                }

                var fallbackPlan = TryApplyPlayerRequestedReorder(
                    _reorderTargets,
                    MoveSelfBeforeSkinProviders,
                    static () => SkinService.SetLastKnownSkinProviderOrder([]));
                if (fallbackPlan != null)
                {
                    _pendingPlan = fallbackPlan;
                    _pending = true;
                    _shownThisSession = false;
                    scheduleFallbackPopup = true;
                    return;
                }

                if (!RestartGame(verticalPopup, out var restartError))
                {
                    _pendingPlan = LoadOrderRiskDetector.ResolveAutoMoveFailureFallbackPlan(
                        _reorderTargets,
                        restartError);
                    _pending = true;
                    _shownThisSession = false;
                    scheduleFallbackPopup = true;
                }
                return;
            }

            if (confirmed)
            {
                if (!RestartGame(verticalPopup, out var restartError))
                {
                    _pendingPlan = LoadOrderRiskDetector.ResolveAutoMoveFailureFallbackPlan(
                        _reorderTargets,
                        restartError);
                    _pending = true;
                    _shownThisSession = false;
                    scheduleFallbackPopup = true;
                }
            }
            else
            {
                ModLog.Info("玩家选择“知道了”，已自动调整加载顺序；等待玩家手动重启后生效。");
            }
        }
        catch (Exception exception)
        {
            ModLog.Error("显示加载顺序提示框失败：" + exception.GetBaseException().Message);
            if (!_shownThisSession)
            {
                _pendingPlan = plan;
                _pending = true;
            }
        }
        finally
        {
            _showingPopup = false;
            if (scheduleFallbackPopup)
            {
                ScheduleTryShowFallbackAfterClose();
            }
            else if (!_restartRequested)
            {
                UiInjectionGuard.Run(
                    "MixedCardArtDirectoryNotice.ScheduleTryShowAfterClose.AfterLoadOrder",
                    MixedCardArtDirectoryNotice.ScheduleTryShowAfterClose);
            }
        }
    }

    private static void ScheduleTryShowFallbackAfterClose()
    {
        // [延迟调度] 原触发时机：ShowWarning 内玩家请求自动排序或重启失败后触发退回提示；
        // 最早可执行帧：本帧末 idle/下一帧（当前确认弹窗关闭与 OpenModal 清空后）；
        // 顺序依赖：需等原确认弹窗销毁、NModalContainer.OpenModal 释放，再显示退回的单个「知道了」手动调整提示；
        // 能否合并：可合并（TryShow 内部经 _pending / _shownThisSession 幂等防重）；
        // 重试上限：无自动重试循环（单次触发即止）；
        // 取消条件：已请求重启（_restartRequested）、无待显示退回计划（_pendingPlan == null）或本会话已展示。
        DeferredDispatch.CallDeferred(
            "LoadOrderWarningController.TryShowFallbackAfterClose",
            (object?)NModalContainer.Instance ?? "main_menu",
            static () => UiInjectionGuard.Run("LoadOrderWarningController.TryShow.Fallback", TryShow));
    }

    internal static string BuildPromptMessage(LoadOrderPromptPlan plan)
    {
        if (plan.MessageKey is not { } messageKey)
        {
            return string.Empty;
        }

        var message = ModLocalization.Get(messageKey)
            .Replace("{0}", plan.ProviderCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Trim();
        if (!string.IsNullOrWhiteSpace(plan.FailureDetail))
        {
            message += "\n\n" + EscapeBbCode(plan.FailureDetail.Trim());
        }

        return message;
    }

    private static bool RestartGame(NVerticalPopup popup, out string? errorMessage)
    {
        if (TryRequestRestart(
                static value => OS.SetRestartOnExit(value),
                () =>
                {
                    popup.QueueFree();
                    Callable.From(() =>
                    {
                        if (NGame.Instance != null)
                        {
                            NGame.Instance.Quit();
                        }
                        else
                        {
                            (Engine.GetMainLoop() as SceneTree)?.Quit();
                        }
                    }).CallDeferred();
                },
                out errorMessage))
        {
            _restartRequested = true;
            return true;
        }

        _restartRequested = false;
        return false;
    }

    internal static bool TryRequestRestart(
        Action<bool> setRestartOnExit,
        Action scheduleQuit,
        out string? errorMessage)
    {
        try
        {
            // Let Godot relaunch the same exported project after the game's normal shutdown
            // path completes. This is supported by both game versions and avoids depending on
            // PowerShell (which also made the button unusable on macOS).
            setRestartOnExit(true);
            _restartRequested = true;
            errorMessage = null;
            ModLog.Info("玩家选择“重启”，正在重启游戏以应用新的 Mod 加载顺序。");
            scheduleQuit();
            return true;
        }
        catch (Exception exception)
        {
            _restartRequested = false;
            try
            {
                setRestartOnExit(false);
            }
            catch (Exception revertException)
            {
                ModLog.Warn("撤销 OS.SetRestartOnExit 失败：" + revertException.GetBaseException().Message);
            }

            errorMessage = exception.GetBaseException().Message;
            ModLog.Error("按玩家请求重启游戏失败：" + errorMessage);
            return false;
        }
    }

    private static string EscapeBbCode(string value) => value
        .Replace('[', '(')
        .Replace(']', ')')
        .Replace('\r', ' ')
        .Replace('\n', ' ');

    internal static bool ShouldPromptForOrderChange(bool orderChanged, int providersAboveCount)
    {
        _ = orderChanged;
        return providersAboveCount > 0;
    }

    private static void MoveSelfBeforeSkinProviders(string[] actionableProviderIds)
    {
        var self = ModManager.Mods.FirstOrDefault(mod => Entry.IsSelfModId(mod.manifest?.id)) ??
                   throw new InvalidOperationException("当前 Mod 列表中找不到皮肤切换器-Skin Changer。");
        var actionableIds = actionableProviderIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skinProviders = ManagedSkinModLoader.SkinProvidersInLoadOrder
            .Where(provider => actionableIds.Contains(provider.manifest?.id ?? string.Empty))
            .ToArray();
        if (skinProviders.Length == 0)
        {
            throw new InvalidOperationException("当前 Mod 列表中找不到需要调整顺序的皮肤 Mod。");
        }

        var saveManager = SaveManager.Instance;
        var settings = saveManager.SettingsSave;
        var previousModSettings = settings.ModSettings;
        var modSettings = previousModSettings ?? new ModSettings();
        var previousOrder = modSettings.ModList;
        // Build the complete candidate before touching live settings. A stale/missing source
        // must not remove our entry from a list that other settings screens can later save.
        var modList = previousOrder.ToList();
        var wasEnabled = modList
            .FirstOrDefault(entry => Entry.IsSelfModId(entry.Id) && entry.Source == self.modSource)?
            .IsEnabled ?? true;
        modList.RemoveAll(entry => Entry.IsSelfModId(entry.Id));
        // MLM pins itself to the front of the saved list. Putting Skin Changer immediately
        // after it keeps both requirements true: MLM first, then Skin Changer, then the skin
        // providers. Without MLM fall back to inserting before the first provider.
        var managerIndex = modList.FindIndex(entry =>
            string.Equals(entry.Id, "ModLaunchManager", StringComparison.OrdinalIgnoreCase));
        var insertionIndex = managerIndex >= 0 ? managerIndex + 1 : -1;
        if (insertionIndex < 0)
        {
            insertionIndex = modList.FindIndex(entry => skinProviders.Any(provider =>
                string.Equals(entry.Id, provider.manifest?.id, StringComparison.OrdinalIgnoreCase) &&
                entry.Source == provider.modSource));
        }
        if (insertionIndex < 0)
        {
            // Older settings can omit the source on a retained entry. Fall back to the manifest
            // id while preserving every unrelated mod's relative position.
            insertionIndex = modList.FindIndex(entry => skinProviders.Any(provider =>
                string.Equals(entry.Id, provider.manifest?.id, StringComparison.OrdinalIgnoreCase)));
        }

        if (insertionIndex < 0)
        {
            throw new InvalidOperationException("无法在已保存的 Mod 顺序中定位皮肤 Mod。");
        }

        modList.Insert(insertionIndex, new SettingsSaveMod(self) { IsEnabled = wasEnabled });
        var persistence = AccessTools.Field(typeof(SaveManager), "_settingsSaveManager")?
            .GetValue(saveManager) as SettingsSaveManager ??
            throw new InvalidOperationException("无法取得游戏设置保存接口，保留原 Mod 加载顺序。");
        settings.ModSettings = modSettings;
        modSettings.ModList = modList;
        try
        {
            // SaveManager.SaveSettings catches IO failures and returns void. Use the same
            // native settings writer directly so Schedule only reports success after saving.
            persistence.SaveSettings();
            // MLM reads its own canonical file before the game loads mods. Keep that file in
            // sync with the order just saved, otherwise the next launch shows the old order,
            // writes it back, and the load-order prompt loops forever.
            MlmLaunchPlanSync.SyncFromSettings("重启前重排");
        }
        catch
        {
            modSettings.ModList = previousOrder;
            settings.ModSettings = previousModSettings;
            throw;
        }
    }

}

[HarmonyPatch(typeof(NModalContainer), nameof(NModalContainer._Ready))]
internal static class LoadOrderWarningModalReadyPatch
{
    private static void Postfix()
    {
        UiInjectionGuard.Run("LoadOrderWarningModalReadyPatch.Postfix", LoadOrderWarningController.TryShow);
        UiInjectionGuard.Run("MixedCardArtDirectoryNotice.TryShow.Ready", MixedCardArtDirectoryNotice.TryShow);
    }
}

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuLoadOrderWarningPatch
{
    private static void Postfix()
    {
        UiInjectionGuard.Run("MainMenuLoadOrderWarningPatch.Postfix", LoadOrderWarningController.Schedule);
        UiInjectionGuard.Run("MixedCardArtDirectoryNotice.OnMainMenuReady", MixedCardArtDirectoryNotice.OnMainMenuReady);
    }
}

[HarmonyPatch(typeof(NModalContainer), nameof(NModalContainer.Clear))]
internal static class LoadOrderWarningModalClosedPatch
{
    private static void Postfix()
    {
        UiInjectionGuard.Run("LoadOrderWarningModalClosedPatch.Postfix", LoadOrderWarningController.TryShow);
        UiInjectionGuard.Run("MixedCardArtDirectoryNotice.ScheduleTryShowAfterClose", MixedCardArtDirectoryNotice.ScheduleTryShowAfterClose);
    }
}
