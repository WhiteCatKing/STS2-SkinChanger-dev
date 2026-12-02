using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;

internal static class RuntimeSafetyTests
{
    private static void CheckNativeCharacterResourcesUnderPressure()
    {
        const string groupId = "ironclad";
        const string combat = "res://scenes/creature_visuals/ironclad.tscn";
        const string background = "res://scenes/screens/char_select/char_select_bg_ironclad.tscn";
        const string portrait = "res://images/packed/character_select/char_select_ironclad.png";
        const string lockedPortrait = "res://images/packed/character_select/char_select_ironclad_locked.png";
        const string privateScene = "res://code_only/body.tscn";
        var temp = Directory.CreateTempSubdirectory("sc-native-pressure-");
        var originalWriter = PckArchive.WriteOutput;
        var log = AuditLogSilencer.Install();
        try
        {
            PckArchive.WriteOutput = null;
            var game = Path.Combine(temp.FullName, "game.pck");
            var codePack = Path.Combine(temp.FullName, "code_only.pck");
            var overridePack = Path.Combine(temp.FullName, "scene_override.pck");
            var scene = "[gd_scene format=3]\n[node name=\"Body\" type=\"Node2D\"]\n"u8.ToArray();
            PckArchive.Write(game, new Dictionary<string, byte[]>
            {
                [combat] = scene, [background] = scene, [portrait] = [0], [lockedPortrait] = [0]
            });
            PckArchive.Write(codePack, new Dictionary<string, byte[]>
            {
                [privateScene] = scene, [portrait] = [1], [lockedPortrait] = [1]
            });
            PckArchive.Write(overridePack, new Dictionary<string, byte[]> { [combat] = scene });
            using var catalog = SkinCatalog.Build(game,
                [new("code_only", "Code only", codePack, false), new("scene_override", "Override", overridePack, false)]);
            var group = catalog.Groups.Single(group => group.Id == groupId);
            group.Options.Add(new SkinOption("code_only", "Code only", new Dictionary<string, ResourceAsset>(),
                IsRuntimeProvider: true));
            // The option omits the combat scene, but its own PCK still claims the canonical path.
            group.Options.RemoveAll(option => option.Id == "scene_override");
            group.Options.Add(new SkinOption("scene_override", "Override", new Dictionary<string, ResourceAsset>(),
                IsRuntimeProvider: true));
            group.Options.Add(new SkinOption("mapped", "Mapped background",
                new Dictionary<string, ResourceAsset> { [background] = new ResourceAsset(background) },
                IsRuntimeProvider: true, ProviderId: "code_only"));

            var pressure = new AppearanceResourceUnavailableException("pressure", isMemoryPressure: true);
            bool CanUse(Exception error, string selection, string local, string[] paths, bool mounted = true) =>
                SkinService.CanUseNativeCharacterResources(error, catalog, groupId, selection, local, paths,
                    _ => mounted);

            Require(CanUse(pressure, "code_only", "code_only", [combat, background]),
                "Mounted code-only selection should retain native roots and behavior under memory pressure.");
            Require(!CanUse(pressure, "scene_override", "scene_override", [combat, background]),
                "Any requested root present in the selected provider index must block native reuse.");
            Require(!CanUse(pressure, "mapped", "mapped", [combat, background]),
                "A selection's own mapped asset must block native reuse even with no canonical file in the PCK.");
            Require(!CanUse(pressure, "code_only", "scene_override", [combat]),
                "A remote selection different from the locally mounted choice must stay isolated.");
            Require(!CanUse(new InvalidOperationException("bad scene"), "code_only", "code_only", [combat]),
                "Ordinary resource errors must keep the existing failure behavior.");
            Require(!CanUse(pressure, "code_only", "code_only", [combat], mounted: false) &&
                    !CanUse(pressure, "code_only", "code_only", [privateScene]),
                "Unconfirmed mounts and explicitly requested private roots must stay isolated.");
            Require(!CanUse(pressure, "code_only", "code_only", [background, portrait, lockedPortrait]),
                "Shipped portrait roots cannot be served as native resources.");
            CheckCachedCharacterSelectPressure(catalog, groupId, "code_only", codePack,
                background, [background, portrait, lockedPortrait]);
        }
        finally
        {
            log.UnpatchAll(log.Id);
            PckArchive.WriteOutput = originalWriter;
            temp.Delete(recursive: true);
        }
    }

    private static void CheckCachedCharacterSelectPressure(SkinCatalog catalog, string groupId, string selection,
        string pack, string background, string[] paths)
    {
        var service = typeof(SkinService);
        var setCatalog = AccessTools.PropertySetter(service, nameof(SkinService.Catalog));
        var setConfig = AccessTools.PropertySetter(service, nameof(SkinService.Config));
        var oldCatalog = SkinService.Catalog;
        var oldConfig = SkinService.Config;
        var config = new SkinConfig();
        config.Selections[groupId] = selection;
        var prepared = (IDictionary)AccessTools.Field(service, "PreparedRuntimeOverlays").GetValue(null)!;
        var last = (IDictionary)AccessTools.Field(service, "LastPreparedRuntimeOverlays").GetValue(null)!;
        var decoded = (IDictionary)AccessTools.Field(service, "RuntimeResourceBundles").GetValue(null)!;
        var failures = (ResourceFailureCircuit)AccessTools.Field(service, "RuntimeFailures").GetValue(null)!;
        var failureTimes = (IDictionary)AccessTools.Field(typeof(ResourceFailureCircuit), "_failures").GetValue(failures)!;
        var mounted = (HashSet<string>)AccessTools.Field(service, "MountedScopedRuntimeProviderPacks").GetValue(null)!;
        var notices = (Dictionary<string, long>)AccessTools.Field(service, "NativeCharacterResourceLogTimes").GetValue(null)!;
        var cleanup = AccessTools.Field(service, "_runtimePressureCleanupPending");
        var cleanupWasPending = cleanup.GetValue(null);
        var hadPreviousNotice = notices.TryGetValue(groupId, out var previousNotice);
        var previous = last[groupId];
        var newlyMounted = mounted.Add(pack);
        var guard = new Harmony("sc.tests.cached-character-select-pressure");
        var key = (string)AccessTools.Method(service, "RuntimeOverlayKey").Invoke(null,
            [groupId, selection, paths.Order(StringComparer.OrdinalIgnoreCase).ToArray(), true,
                catalog.ProviderRequiresCoherentRuntimePackage(selection), false])!;
        var requireHeadroom = AccessTools.Method(typeof(RuntimeLoadSafety), "RequireHeadroom");
        try
        {
            setCatalog.Invoke(null, [catalog]);
            setConfig.Invoke(null, [config]);
            var overlay = Activator.CreateInstance(AccessTools.Inner(service, "PreparedRuntimeOverlay"),
                key, "cached-select", null,
                new Dictionary<string, string>(), new HashSet<string>(), new HashSet<string>(), 0, 0L, 0L,
                false, Array.Empty<string>(), new Dictionary<string, long>(), true)!;
            prepared.Add(key, overlay);
            guard.Patch(AccessTools.Method(typeof(RuntimeLoadSafety), "RequirePreparationHeadroom"),
                prefix: new HarmonyMethod(typeof(RuntimeSafetyTests), nameof(UnexpectedPreparation)));
            SetDecodeGuard(nameof(DenySelectDecode));

            var fallbackCalls = 0;
            var rebuilt = RebuildBackground();
            Require(rebuilt == 1 && fallbackCalls == 1 && ReferenceEquals(last[groupId], overlay),
                "A cached overlay with cold textures must rebuild its native background exactly once without loading portraits.");

            // The provider owns both portraits, so a request requiring all roots cannot use the
            // native path. Both attempts must still reach the actual memory guard.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var error = ExpectUnavailable(() => LoadIsolated(() =>
                    throw new InvalidOperationException("The decode estimate should reject the request.")));
                Require(RuntimeLoadSafety.IsMemoryPressureException(error) && !failures.IsBlocked(key, DateTime.UtcNow),
                    "Decode pressure must allow an immediate retry even without a native fallback.");
            }

            SetDecodeGuard(nameof(Skip));
            var callbackPressure = new AppearanceResourceUnavailableException("callback under pressure", isMemoryPressure: true);
            Require(ReferenceEquals(ExpectUnavailable(() => LoadIsolated(() => throw callbackPressure)), callbackPressure),
                "Memory pressure raised inside the resource callback must propagate.");
            var badResource = new AppearanceResourceUnavailableException("ordinary resource failure");
            Require(ReferenceEquals(ExpectUnavailable(() => LoadIsolated(() => throw badResource)), badResource) &&
                    failures.IsBlocked(key, DateTime.UtcNow),
                "After callback pressure, ordinary loading can retry immediately and a real failure still opens the circuit.");
            var blocked = ExpectUnavailable(() => RebuildBackground());
            Require(blocked.Message.Contains("30 秒", StringComparison.Ordinal) && fallbackCalls == 1,
                "With enough memory, a real failure must still block the isolated load.");

            SetDecodeGuard(nameof(DenySelectDecode));
            Require(RebuildBackground() == 2 && failures.IsBlocked(key, DateTime.UtcNow),
                "Under memory pressure, an eligible background may bypass a blocked isolated bundle.");

            int RebuildBackground() => SkinService.WithCharacterSelectBackgroundResources(groupId, background, paths,
                _ => throw new InvalidOperationException("The isolated callback should be skipped."),
                () => ++fallbackCalls);

            bool LoadIsolated(Func<bool> load) => SkinService.WithCharacterRuntimeResources(groupId, paths,
                _ => load(), includeProviderDependencies: true);
        }
        finally
        {
            guard.UnpatchAll(guard.Id);
            prepared.Remove(key);
            decoded.Remove(key);
            failureTimes.Remove(key);
            if (previous == null) last.Remove(groupId);
            else last[groupId] = previous;
            if (newlyMounted) mounted.Remove(pack);
            if (hadPreviousNotice) notices[groupId] = previousNotice;
            else notices.Remove(groupId);
            cleanup.SetValue(null, cleanupWasPending);
            setConfig.Invoke(null, [oldConfig]);
            setCatalog.Invoke(null, [oldCatalog]);
        }

        void SetDecodeGuard(string method)
        {
            guard.Unpatch(requireHeadroom, HarmonyPatchType.Prefix, guard.Id);
            guard.Patch(requireHeadroom, prefix: new HarmonyMethod(typeof(RuntimeSafetyTests), method));
        }

        static AppearanceResourceUnavailableException ExpectUnavailable(Action load)
        {
            try { load(); }
            catch (AppearanceResourceUnavailableException error) { return error; }
            throw new InvalidOperationException("Expected the resource load to fail.");
        }
    }

    internal static void Run()
    {
        CheckNativeCharacterResourcesUnderPressure();
        var texture = new byte[52];
        "GST2"u8.CopyTo(texture);
        BinaryPrimitives.WriteUInt16LittleEndian(texture.AsSpan(40), 4096);
        BinaryPrimitives.WriteUInt16LittleEndian(texture.AsSpan(42), 2048);
        Require(RuntimeLoadSafety.EstimateTextureBytes(new Dictionary<string, byte[]> { ["a.ctex"] = texture }) == 4096L * 2048 * 8,
            "Budget must use decoded dimensions, not compressed file length.");
        var png = new byte[24]; png[0] = 0x89; "PNG"u8.CopyTo(png.AsSpan(1)); "IHDR"u8.CopyTo(png.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 1024); BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), 512);
        Require(RuntimeLoadSafety.EstimateTextureBytes(new Dictionary<string, byte[]> { ["raw.png"] = png }) == 1024L * 512 * 8,
            "Raw provider PNG bypassed the memory estimate.");
        var overlay = new Dictionary<string, byte[]>
        {
            ["res://raw.png"] = png,
            ["res://raw.png.import"] = System.Text.Encoding.UTF8.GetBytes("[remap]\npath=\"res://decoded.ctex\"\n"),
            ["res://decoded.ctex"] = texture
        };
        Require(RuntimeLoadSafety.EstimateOverlayTextureBytes(overlay) == 4096L * 2048 * 8 &&
                RuntimeLoadSafety.EstimateOverlayTextureBytes(overlay, ["res://raw.png", "res://decoded.ctex"]) == 4096L * 2048 * 8,
            "The same imported texture must not be charged again for its source PNG.");
        overlay["res://raw.png.import"] = System.Text.Encoding.UTF8.GetBytes("[remap]\npath=\"res://missing.ctex\"\n");
        Require(RuntimeLoadSafety.EstimateOverlayTextureBytes(overlay) == (4096L * 2048 + 1024L * 512) * 8,
            "Unknown or missing imports must not exempt source bytes.");
        try
        {
            RuntimeLoadSafety.EstimateTextureBytes(new Dictionary<string, byte[]> { ["broken.ctex"] = "GST2"u8.ToArray() });
            throw new Exception("Truncated texture was accepted.");
        }
        catch (InvalidDataException) { }
        Require(!RuntimeLoadSafety.HasHeadroom(400L * 1024 * 1024, 1), "Native reserve missing.");
        Require(!RuntimeLoadSafety.HasHeadroom(600L * 1024 * 1024, 200L * 1024 * 1024), "Expected decode must fit after reserve.");
        Require(RuntimeLoadSafety.HasHeadroom(1024L * 1024 * 1024, 32L * 1024 * 1024), "Normal loading blocked.");
        const long mib = 1024 * 1024;
        Require(RuntimeLoadSafety.HasPreparationHeadroom(520 * mib, 1024 * mib) &&
                !RuntimeLoadSafety.HasHeadroom(520 * mib, 64 * mib),
            "Overlay staging can use available commit while native decoding still needs physical memory.");
        Require(!RuntimeLoadSafety.HasPreparationHeadroom(511 * mib, 1024 * mib) &&
                !RuntimeLoadSafety.HasPreparationHeadroom(1024 * mib, 575 * mib) &&
                RuntimeLoadSafety.HasPreparationHeadroom(512 * mib, 576 * mib),
            "Staging must keep the physical floor and enough commit for both reserve and managed buffers.");
        // 1.0.41.35 Bestiary preview budget: only <= 64 MiB requests inside the scope use 128 MiB.
        Require(!RuntimeLoadSafety.AllowsLoad(520 * mib, 192 * mib, RuntimeLoadSafety.OverlayPreparationBytes, preparingOverlay: true) &&
                !RuntimeLoadSafety.AllowsLoad(200 * mib, 200 * mib, 64 * mib, preparingOverlay: false),
            "Card art staging and decoding outside the Bestiary preview keep the 512 MiB reserve.");
        using (RuntimeLoadSafety.BeginSmallBestiaryPreview())
        {
            Require(RuntimeLoadSafety.AllowsLoad(520 * mib, 192 * mib, RuntimeLoadSafety.OverlayPreparationBytes, preparingOverlay: true) &&
                    !RuntimeLoadSafety.AllowsLoad(511 * mib, 1024 * mib, RuntimeLoadSafety.OverlayPreparationBytes, preparingOverlay: true),
                "Small Bestiary staging needs 128 + 64 MiB commit and still keeps the 512 MiB physical floor.");
            Require(RuntimeLoadSafety.AllowsLoad(200 * mib, 200 * mib, 64 * mib, preparingOverlay: false) &&
                    !RuntimeLoadSafety.AllowsLoad(560 * mib, 560 * mib, 65 * mib, preparingOverlay: false),
                "Small Bestiary decoding uses 128 MiB; anything above 64 MiB returns to the normal reserve.");
            using (RuntimeLoadSafety.BeginSmallBestiaryPreview()) { }
            Require(RuntimeLoadSafety.AllowsLoad(200 * mib, 200 * mib, 64 * mib, preparingOverlay: false),
                "Leaving a nested preview scope must restore the outer scope.");
        }
        Require(!RuntimeLoadSafety.AllowsLoad(200 * mib, 200 * mib, 64 * mib, preparingOverlay: false),
            "Leaving the Bestiary preview scope must restore the normal reserve.");
        var circuit = new ResourceFailureCircuit();
        var now = DateTime.UtcNow;
        circuit.Fail("broken", now);
        Require(circuit.IsBlocked("broken", now.AddSeconds(29)) && !circuit.IsBlocked("broken", now.AddSeconds(31)), "Failure retry interval wrong.");
        for (var i = 0; i < 1000; i++) circuit.Fail("bad-" + i, now);
        Require(((IDictionary)AccessTools.Field(typeof(ResourceFailureCircuit), "_failures").GetValue(circuit)!).Count <= 256,
            "Failure ledger is unbounded.");
        var first = new Link();
        var second = new Link();
        first.Next = second; second.Next = first;
        Require(BoundedTraversal.Walk(first, node => node.Next == null ? [] : new[] { node.Next }).Count() == 2,
            "Traversal failed to break a cycle.");
        var tail = first;
        for (var i = 0; i < 20000; i++) { tail.Next = new Link(); tail = tail.Next; }
        try
        {
            _ = BoundedTraversal.Walk(first, node => node.Next == null ? [] : new[] { node.Next }).Count();
            throw new Exception("Deep graph ignored its limit.");
        }
        catch (AppearanceResourceUnavailableException) { }

        var bundles = (IDictionary)AccessTools.Field(typeof(SkinService), "RuntimeResourceBundles").GetValue(null)!;
        var cache = (IDictionary)AccessTools.Field(typeof(SkinService), "RuntimeResourceCache").GetValue(null)!;
        var bundleType = typeof(SkinService).GetNestedType("RuntimeResourceBundleState", BindingFlags.NonPublic)!;
        for (var i = 0; i < 12; i++)
        {
            var resource = (Resource)RuntimeHelpers.GetUninitializedObject(typeof(Resource));
            GC.SuppressFinalize(resource);
            cache.Add("test-" + i, resource);
            bundles.Add("test-" + i, Activator.CreateInstance(bundleType,
                [new Dictionary<string, Resource> { ["root"] = resource }, 256L * 1024 * 1024])!);
        }
        AccessTools.Method(typeof(SkinService), "TrimRuntimeResidency").Invoke(null, ["test-11"]);
        Require(bundles.Contains("test-11") && bundles.Count == 2 && cache.Count == 2,
            "Byte budget must evict old bundle and secondary references while keeping current root.");
        bundles.Clear();
        cache.Clear();

        var guard = new Harmony("sc.tests.runtime-safety");
        try
        {
            guard.Patch(AccessTools.Method(typeof(RuntimeLoadSafety), "RequireHeadroom"), prefix: new HarmonyMethod(typeof(RuntimeSafetyTests), nameof(Skip)));
            var load = typeof(ResourceLoader).GetMethods().Single(m => m.Name == "Load" && m.IsGenericMethodDefinition);
            guard.Patch(load.MakeGenericMethod(typeof(Resource)), prefix: new HarmonyMethod(typeof(RuntimeSafetyTests), nameof(MissingResource)));
            try
            {
                AccessTools.Method(typeof(SkinService), "LoadCheckedRuntimeResource").Invoke(null, ["res://missing.tres", false, 0L]);
                throw new Exception("Missing resource continued to native model creation.");
            }
            catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { }
            var refresh = AccessTools.Method(typeof(STS2SkinChanger.Ui.ContextualSkinControls), "RebuildCharacterDisplay");
            Require(refresh.GetMethodBody()!.ExceptionHandlingClauses.Any(clause => clause.Flags == ExceptionHandlingClauseOptions.Clause &&
                clause.CatchType == typeof(AppearanceResourceUnavailableException)), "Native failure must not fall through to a second load path.");
            Require((double)AccessTools.Field(typeof(SkinPreloader), "StartupGateTimeoutSeconds").GetRawConstantValue()! == 60 &&
                (int)AccessTools.Field(typeof(SkinPreloader), "MaxInFlight").GetRawConstantValue()! == 1,
                "Startup timeout or native request serialization changed.");
            var file = Path.Combine(Path.GetTempPath(), "sc-prefetch-" + Guid.NewGuid().ToString("N") + ".pck");
            try
            {
                File.WriteAllBytes(file, new byte[128 * 1024]);
                CharacterPackPrefetch.Schedule([file]);
                for (var i = 0; i < 200 && !CharacterPackPrefetch.IsWarm(file); i++) Thread.Sleep(10);
                Require(CharacterPackPrefetch.IsWarm(file), "Background prefetch did not finish bounded file work.");
                File.AppendAllText(file, "changed");
                Require(!CharacterPackPrefetch.IsWarm(file), "Changed package incorrectly kept its warm hint.");
                CharacterPackPrefetch.Cancel();
                CharacterPackPrefetch.Schedule([file]);
                Require(!CharacterPackPrefetch.IsWarm(file), "Exit cancellation allowed new background work.");
            }
            finally { File.Delete(file); }
        }
        finally { guard.UnpatchAll(guard.Id); }
        QuitBoundaryTests.Run();
        CacheWriteFallbackTests.Run();
        Console.WriteLine("Runtime safety passed: decoded texture budgets, reserve, bounded circuit, weighted eviction and missing-resource fail-fast.");
    }

    private static bool Skip() => false;
    private static void UnexpectedPreparation() =>
        throw new InvalidOperationException("The select overlay must already be prepared.");
    private static void DenySelectDecode(long __0)
    {
        Require(__0 == 32L * 1024 * 1024, "The cached select overlay must reach the decode estimate guard.");
        throw new AppearanceResourceUnavailableException("select decode under pressure", isMemoryPressure: true);
    }

    private sealed class Link { internal Link? Next; }
    private static bool MissingResource(ref Resource? __result) { __result = null; return false; }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
