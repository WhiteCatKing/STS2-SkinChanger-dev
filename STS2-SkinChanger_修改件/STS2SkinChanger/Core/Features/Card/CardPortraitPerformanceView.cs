using System.Diagnostics;
using System.Globalization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core.Features.Card;

internal readonly record struct CardLibraryProbeMetrics(
    long? SystemAvailablePhysicalBytes,
    long? SystemAvailableCommitBytes,
    long? ProcessWorkingSetBytes,
    long? ProcessPrivateBytes,
    long? ManagedBytes,
    long? RendererTextureBytes);

internal static class CardPortraitPerformanceView
{
    private const double PostCloseProbeDelaySeconds = 1.0;
    private static readonly bool MemoryProbeEnabled = string.Equals(
        System.Environment.GetEnvironmentVariable("STS2SC_PROF")?.Trim(),
        "1",
        StringComparison.Ordinal);

    internal static bool? MemoryProbeEnabledOverride { get; set; }
    internal static Func<CardLibraryProbeMetrics>? ProbeMetricsSamplerOverride { get; set; }
    internal static Action<double, Action>? DelayedProbeSchedulerOverride { get; set; }

    private static bool IsMemoryProbeEnabled => MemoryProbeEnabledOverride ?? MemoryProbeEnabled;

    private static bool _libraryOpen;
    private static bool _waitingForInitialGrid;
    private static bool _initialGridReported;
    private static int _visit;
    private static int _lastPage;
    private static long _nextPageSample;
    private static long _openingStarted;

    internal static void OnLibraryOpening()
    {
        SkinService.BeginCardLibraryVisit();
        _visit++;
        _openingStarted = Stopwatch.GetTimestamp();
        _libraryOpen = true;
        _waitingForInitialGrid = true;
        _initialGridReported = false;
        _lastPage = 0;
        _nextPageSample = 0;
        if (IsMemoryProbeEnabled)
        {
            WriteProbeLine("library_begin", string.Empty, _visit, 0d);
        }
    }

    internal static void ObserveInitialGrid(Task initialization)
    {
        if (!_libraryOpen || !_waitingForInitialGrid) return;
        _waitingForInitialGrid = false;
        _ = ReportAfterInitialGrid(initialization, _visit);
    }

    private static async Task ReportAfterInitialGrid(Task initialization, int visit)
    {
        try { await initialization; }
        catch
        {
            // The game already owns this task and its errors. Keep waiting for the next init.
            if (_libraryOpen && visit == _visit) _waitingForInitialGrid = true;
            return;
        }

        if (!_libraryOpen || visit != _visit) return;
        _initialGridReported = true;
        var elapsed = Stopwatch.GetElapsedTime(_openingStarted).TotalMilliseconds;
        WriteSummary("library_open", FormattableString.Invariant($"elapsed_ms={elapsed:F2}"), visit, elapsed, string.Empty);
    }

    internal static void OnLibraryClosed()
    {
        if (!_libraryOpen) return;
        _libraryOpen = false;
        var visit = _visit;
        // 证据（2026-11-30 16G 玩家 godot.log L5448 / L5458 / L5539）：
        // 三次关闭图鉴均未释放图鉴期卡图缓存（reuse_evictions=0，reuse_bytes 持续 317-331 MiB）
        // 且残留低内存期失败负缓存。先释放再采样，让 library_close 日志直接反映回落结果。
        SkinService.EndCardLibraryVisit();
        WriteSummary("library_close", string.Empty, visit);
        if (IsMemoryProbeEnabled)
        {
            SchedulePostCloseProbe(visit);
        }
    }

    internal static bool ShouldSamplePage()
    {
        if (!_libraryOpen || !_initialGridReported) return false;
        var now = System.Environment.TickCount64;
        if (now < _nextPageSample) return false;
        _nextPageSample = now + 100;
        return true;
    }

    internal static int ScrollPage(float viewportHeight, float scrollTop, float scrollPosition)
    {
        if (!float.IsFinite(viewportHeight) || viewportHeight <= 0 ||
            !float.IsFinite(scrollTop) || !float.IsFinite(scrollPosition))
        {
            return 0;
        }

        return (int)Math.Clamp(Math.Floor(((double)scrollTop - scrollPosition) / viewportHeight), 0, int.MaxValue);
    }

    internal static void OnPageObserved(int page)
    {
        if (page == _lastPage) return;
        _lastPage = page;
        WriteSummary("library_page", (page + 1L).ToString(CultureInfo.InvariantCulture));
    }

    internal static void OnSelectionChanged(string group, string selection)
    {
        if (!_libraryOpen) return;
        var visit = _visit;
        // Wait until the selection handler has refreshed the visible card nodes.
        UiInjectionGuard.Run("CardPortraitPerformance.Selection", () =>
            Callable.From(() =>
            {
                if (_libraryOpen && visit == _visit)
                    WriteSummary("card_selection", group + "/" + selection, visit);
            }).CallDeferred());
    }

    private static void WriteSummary(
        string scene,
        string detail,
        int? visitOverride = null,
        double? elapsedMsOverride = null,
        string? probeDetailOverride = null)
    {
        long? textureBytes = null;
        long? managedBytes = null;
        var sampledRuntime = false;

        UiInjectionGuard.Run("CardPortraitPerformance.Report", () =>
        {
            var value = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
            textureBytes = double.IsFinite(value) && value >= 0 && value < long.MaxValue
                ? (long)value
                : null;
            var currentManagedBytes = GC.GetTotalMemory(false);
            managedBytes = currentManagedBytes;
            sampledRuntime = true;
            ModLog.Info(SkinService.TakeCardPortraitMetrics(scene, detail, textureBytes, currentManagedBytes));
        });

        if (IsMemoryProbeEnabled)
        {
            WriteProbeLine(
                scene,
                probeDetailOverride ?? detail,
                visitOverride ?? _visit,
                elapsedMsOverride ?? ElapsedSinceOpeningMs(),
                sampledRuntime,
                textureBytes,
                managedBytes);
        }
    }

    private static void SchedulePostCloseProbe(int visit)
    {
        try
        {
            var enqueueFrame = DeferredDispatch.CurrentFrame();
            var callback = DeferredDispatch.WrapCallback(
                "CardPortraitPerformance.PostCloseProbe",
                "CardLibrary",
                () => RunPostCloseProbe(visit),
                DeferredDispatchRisk.Normal,
                enqueueFrame);

            if (DelayedProbeSchedulerOverride is { } scheduler)
            {
                scheduler(PostCloseProbeDelaySeconds, callback);
                return;
            }

            if (Engine.GetMainLoop() is not SceneTree tree)
            {
                return;
            }

            var timer = tree.CreateTimer(PostCloseProbeDelaySeconds);
            timer.Timeout += callback;
        }
        catch
        {
            // Probe scheduling failure must never disrupt card library closing.
        }
    }

    private static void RunPostCloseProbe(int visit)
    {
        if (!IsMemoryProbeEnabled || _libraryOpen || visit != _visit)
        {
            return;
        }

        WriteProbeLine("library_close_1s", string.Empty, visit, ElapsedSinceOpeningMs());
    }

    private static void WriteProbeLine(
        string scene,
        string detail,
        int visit,
        double elapsedMs,
        bool hasPreSampledRuntime = false,
        long? preSampledTextureBytes = null,
        long? preSampledManagedBytes = null)
    {
        try
        {
            var metrics = ProbeMetricsSamplerOverride is { } sampler
                ? sampler()
                : SampleProbeMetrics(hasPreSampledRuntime, preSampledTextureBytes, preSampledManagedBytes);
            var snapshot = SkinService.GetCardLibraryMemorySnapshot();
            ModLog.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"[图鉴内存探针] visit={visit} scene={scene} detail={Quote(detail)} elapsed_ms={elapsedMs:F2} " +
                $"sys_avail_phys_mib={FormatMiB(metrics.SystemAvailablePhysicalBytes)} " +
                $"sys_avail_commit_mib={FormatMiB(metrics.SystemAvailableCommitBytes)} " +
                $"proc_ws_mib={FormatMiB(metrics.ProcessWorkingSetBytes)} " +
                $"proc_private_mib={FormatMiB(metrics.ProcessPrivateBytes)} " +
                $"gc_mib={FormatMiB(metrics.ManagedBytes)} " +
                $"gpu_tex_mib={FormatMiB(metrics.RendererTextureBytes)} " +
                $"cache_private_mib={FormatMiB(snapshot.PrivateCacheBytes)} " +
                $"cache_session_mib={FormatMiB(snapshot.SessionCacheBytes)} " +
                $"overlay_writes={snapshot.OverlayWrites} overlay_mounts={snapshot.OverlayMounts} " +
                $"cooldown={(snapshot.CooldownActive ? 1 : 0)}"));
        }
        catch
        {
            // Memory probe failure must never disrupt card library lifecycle or UI.
        }
    }

    private static CardLibraryProbeMetrics SampleProbeMetrics(
        bool hasPreSampledRuntime,
        long? preSampledTextureBytes,
        long? preSampledManagedBytes)
    {
        long? availPhys = null;
        long? availCommit = null;
        try
        {
            if (MobileRuntime.Enabled) availPhys = MobileRuntime.AvailableBytes();
            else if (RuntimeLoadSafety.TryReadSystemMemoryHeadroom(out var headroom))
            {
                availPhys = headroom.AvailablePhysicalBytes;
                availCommit = headroom.AvailableCommitBytes;
            }
        }
        catch { }

        long? workingSet = null;
        long? privateBytes = null;
        try
        {
            using var proc = Process.GetCurrentProcess();
            workingSet = proc.WorkingSet64;
            privateBytes = proc.PrivateMemorySize64;
        }
        catch { }

        var managedBytes = hasPreSampledRuntime ? preSampledManagedBytes : TryReadManagedBytes();
        var textureBytes = hasPreSampledRuntime ? preSampledTextureBytes : TryReadRendererTextureBytes();

        return new CardLibraryProbeMetrics(
            availPhys,
            availCommit,
            workingSet,
            privateBytes,
            managedBytes,
            textureBytes);
    }

    private static long? TryReadManagedBytes()
    {
        try { return GC.GetTotalMemory(false); }
        catch { return null; }
    }

    private static long? TryReadRendererTextureBytes()
    {
        try
        {
            var value = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
            return double.IsFinite(value) && value >= 0 && value < long.MaxValue
                ? (long)value
                : null;
        }
        catch { return null; }
    }

    private static double ElapsedSinceOpeningMs() =>
        _openingStarted == 0 ? 0d : Math.Max(0d, Stopwatch.GetElapsedTime(_openingStarted).TotalMilliseconds);

    private static string FormatMiB(long? bytes) =>
        bytes is { } value && value >= 0
            ? (value / (1024d * 1024d)).ToString("F1", CultureInfo.InvariantCulture)
            : "na";

    private static string Quote(string value) =>
        string.Concat('"', value.Replace('"', '’').Replace('\n', ' ').Replace('\r', ' '), '"');
}

[HarmonyPatch(typeof(NCardLibrary), nameof(NCardLibrary.OnSubmenuOpened))]
internal static class CardPortraitPerformanceOpenPatch
{
    private static void Prefix() =>
        UiInjectionGuard.Run("CardPortraitPerformance.Open", CardPortraitPerformanceView.OnLibraryOpening);
}

[HarmonyPatch(typeof(NCardLibrary), nameof(NCardLibrary.OnSubmenuClosed))]
internal static class CardPortraitPerformanceClosePatch
{
    private static void Postfix() =>
        UiInjectionGuard.Run("CardPortraitPerformance.Close", CardPortraitPerformanceView.OnLibraryClosed);
}

[HarmonyPatch(typeof(NCardGrid), "InitGrid", typeof(Task))]
internal static class CardPortraitPerformanceGridPatch
{
    private static void Postfix(NCardGrid __instance, Task __result) =>
        UiInjectionGuard.Run("CardPortraitPerformance.InitialGrid", () =>
        {
            if (__instance is NCardLibraryGrid)
                CardPortraitPerformanceView.ObserveInitialGrid(__result);
        });
}

[HarmonyPatch(typeof(NCardGrid), "UpdateScrollPosition")]
internal static class CardPortraitPerformanceScrollPatch
{
    private static readonly Func<NCardGrid, float>? ScrollTop =
        AccessTools.PropertyGetter(typeof(NCardGrid), "ScrollLimitTop")?.CreateDelegate<Func<NCardGrid, float>>();

    [HarmonyPrepare]
    private static bool Prepare() => ScrollTop != null && AccessTools.Field(typeof(NCardGrid), "_scrollContainer") != null;

    private static void Postfix(NCardGrid __instance, Control ____scrollContainer)
    {
        if (__instance is NCardLibraryGrid && CardPortraitPerformanceView.ShouldSamplePage())
            SamplePage(__instance, ____scrollContainer);
    }

    private static void SamplePage(NCardGrid grid, Control scrollContainer) =>
        UiInjectionGuard.Run("CardPortraitPerformance.Scroll", () =>
            CardPortraitPerformanceView.OnPageObserved(
                CardPortraitPerformanceView.ScrollPage(grid.Size.Y, ScrollTop!(grid), scrollContainer.Position.Y)));
}
