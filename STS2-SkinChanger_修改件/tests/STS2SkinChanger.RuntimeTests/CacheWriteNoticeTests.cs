using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui;

internal static class CacheWriteNoticeTests
{
    private static NRun? _testRun;
    private static PanelContainer? _testBanner;
    private static Label? _testLabel;
    private static int _showCount;
    private static int _hideCount;
    private static string? _lastBannerText;
    private static bool _throwOnHide;

    internal static void Run()
    {
        var state = new CacheWriteNoticeState();
        var run = new object();
        state.SetRun(run);
        void Take(CacheWriteRejectionReason reason, bool first)
        {
            state.Report(reason);
            Require(state.TryTake(out var actual, out var show) && actual == reason && show == first,
                "Notice must retain status updates while deduplicating automatic banners by reason.");
        }
        Take(CacheWriteRejectionReason.Budget, true);
        Take(CacheWriteRejectionReason.Budget, false);
        Take(CacheWriteRejectionReason.DiskSpace, true);
        state.SetRun(run); // A directory/skin reload in the same run must not reset deduplication.
        Take(CacheWriteRejectionReason.Budget, false);
        state.SetRun(new object());
        Take(CacheWriteRejectionReason.Budget, true);
        Task.Run(() => state.Report(CacheWriteRejectionReason.DiskSpace)).GetAwaiter().GetResult();
        Require(state.TryTake(out var pending, out var fresh) && pending == CacheWriteRejectionReason.DiskSpace && fresh,
            "A background writer must safely queue a new reason for the UI thread.");
        Require(!state.TryTake(out _, out _), "Consumed failures must not create a per-frame warning loop.");

        var keys = new[] { ModText.CacheBudgetRejected, ModText.CacheDiskSpaceRejected, ModText.CacheWriteBlocked };
        Require(ModLocalization.SupportedLanguages.Count == 15, "Notice translation coverage changed.");
        var translations = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(typeof(ModLocalization),
            "CacheWriteTranslations").GetValue(null)!;
        Require(translations.Count == 15 && ModLocalization.SupportedLanguages.All(language => translations.Contains(language)),
            "Every published language must have its own cache notice translation.");
        foreach (var language in ModLocalization.SupportedLanguages)
        {
            var messages = keys.Select(key => ModLocalization.CacheWriteMessage(key, language)).ToArray();
            Require(messages.All(message => !string.IsNullOrWhiteSpace(message)) && messages.Distinct().Count() == 3,
                "Budget, disk and reserved-file refusals need separate translated explanations: " + language);
        }
        Require(ModLocalization.CacheWriteMessage(ModText.CacheBudgetRejected, "zhs").Contains("16 GiB") &&
                ModLocalization.CacheWriteMessage(ModText.CacheBudgetRejected, "unknown") ==
                ModLocalization.CacheWriteMessage(ModText.CacheBudgetRejected, "eng"), "Budget or language fallback missing.");

        var logging = AuditLogSilencer.Install();
        var root = Path.Combine(Path.GetTempPath(), "sc-notice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var budget = new CacheWriteBudget([root], availableBytes: _ => 0);
            var called = false;
            try
            {
                SkinChangerPaths.WritePckOutput(budget, Path.Combine(root, "blocked.pck"), 1, () => called = true);
                throw new InvalidOperationException("Low disk write was not rejected.");
            }
            catch (CacheWriteRejectedException error)
            {
                Require(!called && error.Reason == CacheWriteRejectionReason.DiskSpace &&
                        error.Message == CacheWriteNotice.Report(error.Reason),
                    "The production writer must attach the localized UI message to the rollback exception.");
            }
        }
        finally
        {
            logging.UnpatchAll(logging.Id);
            Directory.Delete(root);
        }

        VerifyFrameBannerLifecycle();
        Console.WriteLine("Cache write notices passed: per-run reasons, reload retention, background queue, 15 languages, single-hide deadline lifecycle and real writer rejection.");
    }

    private static void VerifyFrameBannerLifecycle()
    {
        var state = (CacheWriteNoticeState)AccessTools.Field(typeof(CacheWriteNotice), "State").GetValue(null)!;
        var treeField = AccessTools.Field(typeof(CacheWriteNotice), "_tree")!;
        var bannerField = AccessTools.Field(typeof(CacheWriteNotice), "_banner")!;
        var labelField = AccessTools.Field(typeof(CacheWriteNotice), "_label")!;
        var hideAtField = AccessTools.Field(typeof(CacheWriteNotice), "_hideAt")!;
        var languageField = AccessTools.Field(typeof(CacheWriteNotice), "_language")!;
        var lastMessageField = AccessTools.Field(typeof(CacheWriteNotice), "_lastMessage")!;

        var oldTree = treeField.GetValue(null);
        var oldBanner = bannerField.GetValue(null);
        var oldLabel = labelField.GetValue(null);
        var oldHideAt = hideAtField.GetValue(null);
        var oldLanguage = languageField.GetValue(null);
        var oldLastMessage = lastMessageField.GetValue(null);
        var oldTimestampProvider = CacheWriteNotice.TimestampProviderForTests;

        var duration = CacheWriteNotice.BannerDurationTicks;
        var half = duration / 2;
        var now = -duration; // First deadline lands on 0L to prove explicit null-state handling.
        var guardLogs = new List<string>();
        var harmony = new Harmony("sc-tests.cache-write-notice-frame");
        try
        {
            _testRun = Uninitialized<NRun>();
            _testBanner = Uninitialized<PanelContainer>();
            _testLabel = Uninitialized<Label>();
            _showCount = 0;
            _hideCount = 0;
            _lastBannerText = null;
            _throwOnHide = false;

            while (state.TryTake(out _, out _)) { }
            state.SetRun(_testRun);
            treeField.SetValue(null, Uninitialized<SceneTree>());
            bannerField.SetValue(null, _testBanner);
            labelField.SetValue(null, _testLabel);
            hideAtField.SetValue(null, null);
            languageField.SetValue(null, "eng");
            CacheWriteNotice.TimestampProviderForTests = () => now;
            UiInjectionGuard.ResetForTests();
            UiInjectionGuard.ErrorLoggerForTests = guardLogs.Add;

            harmony.Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid), [typeof(GodotObject)]),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(IsInstanceValidStub)));
            harmony.Patch(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.Hide), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(HideStub)));
            harmony.Patch(AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.Show), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(ShowStub)));
            harmony.Patch(AccessTools.PropertySetter(typeof(Label), nameof(Label.Text)),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(SetLabelTextStub)));
            if (AccessTools.PropertyGetter(typeof(NRun), nameof(NRun.Instance)) is { } getRunInstance)
                harmony.Patch(getRunInstance, prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(RunInstanceStub)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(ModLocalization), nameof(ModLocalization.CurrentLanguage)),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(CurrentLanguageStub)));
            harmony.Patch(AccessTools.Method(typeof(CharacterAppearanceScreen), nameof(CharacterAppearanceScreen.ShowCacheWriteWarning), [typeof(string)]),
                prefix: new HarmonyMethod(typeof(CacheWriteNoticeTests), nameof(ShowAppearanceWarningStub)));

            // Idle frame with no pending deadline must never hide the banner.
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 0 && _showCount == 0 && !CacheWriteNotice.HasPendingHideDeadline,
                "Idle frame with no active deadline must not hide or show the banner.");

            // 1. Expiry hides once and consumes the pending deadline.
            CacheWriteNotice.Report(CacheWriteRejectionReason.Budget);
            CacheWriteNotice.OnFrame();
            Require(_showCount == 1 && _hideCount == 0 && CacheWriteNotice.HasPendingHideDeadline &&
                    _lastBannerText == ModLocalization.CacheWriteMessage(ModText.CacheBudgetRejected, "eng"),
                "First notice must show the banner and arm a hide deadline.");
            now += duration - 1;
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 0 && CacheWriteNotice.HasPendingHideDeadline,
                "Banner must stay visible before reaching the hide deadline.");
            now += 1;
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 1 && !CacheWriteNotice.HasPendingHideDeadline,
                "Reaching the hide deadline must consume it and hide the banner once.");

            // 2. Subsequent idle frames after expiry must not call Hide() again.
            now += duration;
            CacheWriteNotice.OnFrame();
            now += duration;
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 1 && !CacheWriteNotice.HasPendingHideDeadline,
                "Idle frames after deadline consumption must not repeatedly call Hide().");

            // 3 & 4. Background-thread Report enqueues notice #2; main-thread frame resets deadline and hides once.
            Task.Run(() => CacheWriteNotice.Report(CacheWriteRejectionReason.DiskSpace)).GetAwaiter().GetResult();
            CacheWriteNotice.OnFrame();
            Require(_showCount == 2 && _hideCount == 1 && CacheWriteNotice.HasPendingHideDeadline &&
                    _lastBannerText == ModLocalization.CacheWriteMessage(ModText.CacheDiskSpaceRejected, "eng"),
                "Background-reported notice must be consumed on the main-thread frame tick and reset the deadline.");
            now += duration - 1;
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 1 && CacheWriteNotice.HasPendingHideDeadline,
                "Second notice must stay visible before its own deadline expires.");
            now += 1;
            CacheWriteNotice.OnFrame();
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 2 && !CacheWriteNotice.HasPendingHideDeadline,
                "Second notice must hide once upon expiry and stay idle afterward.");

            // Overlapping notice before expiry must extend the active deadline rather than hide early.
            CacheWriteNotice.Report(CacheWriteRejectionReason.ProtectedArchive);
            CacheWriteNotice.OnFrame();
            now += half;
            _testRun = Uninitialized<NRun>();
            CacheWriteNotice.Report(CacheWriteRejectionReason.Budget);
            CacheWriteNotice.OnFrame();
            now += half; // Reaches the previous deadline, still before the reset deadline.
            CacheWriteNotice.OnFrame();
            Require(_showCount == 4 && _hideCount == 2 && CacheWriteNotice.HasPendingHideDeadline,
                "A newer notice arriving before expiry must reset the deadline instead of hiding at the old timestamp.");
            now += half;
            CacheWriteNotice.OnFrame();
            Require(_hideCount == 3 && !CacheWriteNotice.HasPendingHideDeadline,
                "Extended deadline must hide once upon expiry.");

            // OnFrame exceptions are deduplicated by UiInjectionGuard without blocking later notices.
            _throwOnHide = true;
            CacheWriteNotice.Report(CacheWriteRejectionReason.DiskSpace);
            CacheWriteNotice.OnFrame();
            now += duration;
            CacheWriteNotice.OnFrame();
            Require(!CacheWriteNotice.HasPendingHideDeadline && guardLogs.Count == 1 &&
                    UiInjectionGuard.GetFailureCount("CacheWriteNotice.OnFrame") == 1,
                "First OnFrame exception must be logged once by UiInjectionGuard and still consume the deadline.");
            CacheWriteNotice.Report(CacheWriteRejectionReason.ProtectedArchive);
            CacheWriteNotice.OnFrame();
            now += duration;
            CacheWriteNotice.OnFrame();
            Require(guardLogs.Count == 1 && UiInjectionGuard.GetFailureCount("CacheWriteNotice.OnFrame") == 2,
                "Repeated OnFrame exceptions must increment UiInjectionGuard failure count without repeating logs.");
            _throwOnHide = false;
            _testRun = Uninitialized<NRun>();
            CacheWriteNotice.Report(CacheWriteRejectionReason.Budget);
            CacheWriteNotice.OnFrame();
            now += duration;
            CacheWriteNotice.OnFrame();
            Require(_showCount == 7 && _hideCount == 4 && !CacheWriteNotice.HasPendingHideDeadline,
                "Notices reported after an OnFrame failure must continue to be displayed and hidden cleanly.");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            UiInjectionGuard.ResetForTests();
            CacheWriteNotice.TimestampProviderForTests = oldTimestampProvider;
            while (state.TryTake(out _, out _)) { }
            state.SetRun(null);
            treeField.SetValue(null, oldTree);
            bannerField.SetValue(null, oldBanner);
            labelField.SetValue(null, oldLabel);
            hideAtField.SetValue(null, oldHideAt);
            languageField.SetValue(null, oldLanguage);
            lastMessageField.SetValue(null, oldLastMessage);
            _testRun = null;
            _testBanner = null;
            _testLabel = null;
            _throwOnHide = false;
        }
    }

    private static T Uninitialized<T>() where T : class
    {
        var instance = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(instance);
        return instance;
    }

    private static bool IsInstanceValidStub(GodotObject? __0, ref bool __result) { __result = __0 != null; return false; }
    private static bool HideStub(CanvasItem __instance)
    {
        if (!ReferenceEquals(__instance, _testBanner)) return true;
        if (_throwOnHide) throw new InvalidOperationException("synthetic banner hide failure");
        _hideCount++;
        return false;
    }
    private static bool ShowStub(CanvasItem __instance)
    {
        if (!ReferenceEquals(__instance, _testBanner)) return true;
        _showCount++;
        return false;
    }
    private static bool SetLabelTextStub(Label __instance, string __0)
    {
        if (!ReferenceEquals(__instance, _testLabel)) return true;
        _lastBannerText = __0;
        return false;
    }
    private static bool RunInstanceStub(ref NRun? __result) { __result = _testRun; return false; }
    private static bool CurrentLanguageStub(ref string __result) { __result = "eng"; return false; }
    private static bool ShowAppearanceWarningStub(ref bool __result) { __result = false; return false; }

    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
