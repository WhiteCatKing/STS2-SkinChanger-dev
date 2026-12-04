using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

internal static class JoanStagePaletteTests
{
    private static class FakePalette
    {
        private sealed class Page
        {
            internal string Key = string.Empty;
            internal ShaderMaterial? Material = null;
            internal bool Emissive = false;
        }

        private static readonly Dictionary<string, Page> Pages = new(StringComparer.Ordinal);
        private static bool _started;
        private static bool _failed;
        private static Vector4 _weights = new(1f, 0f, 0f, 0f);

        internal static void Reset(bool started, bool failed, Vector4 weights)
        {
            Pages.Clear();
            _started = started;
            _failed = failed;
            _weights = weights;
        }

        internal static IDictionary RawPages => Pages;
        internal static Type PageType => typeof(Page);
        internal static Vector4 Weights => _weights;
        internal static bool ReadEmissive(string key) => Pages[key].Emissive;
        internal static ShaderMaterial? ReadMaterial(string key) => Pages[key].Material;
    }

    private static readonly List<string> Warnings = [];
    private static bool CaptureWarn(string __0) { Warnings.Add(__0); return false; }

    internal static void RunOffline()
    {
        VerifyShaderParametersAndEmission();
        VerifyGameplayEnsureLifecycle();
        VerifyWiring();
        Console.WriteLine(
            "Joan gameplay palette offline tests passed: shader parameter names, emissive flag, mid-fade emission, startup guard, deduplication, missing-page skip and failure isolation.");
    }

    internal static void Run(string dll)
    {
        RunOffline();

        var assembly = Assembly.LoadFrom(dll); // Metadata and pure lookup methods only; no mod initializer.
        var palette = assembly.GetType("JoanofArcIroncladHpwear.Palette", true)!;
        var pageType = palette.GetNestedType("Page", BindingFlags.NonPublic)!;
        var emissiveField = AccessTools.Field(pageType, "Emissive")
            ?? throw new InvalidOperationException("Real Joan Palette+Page lost Emissive field.");
        var pages = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), pageType))!;
        var material = FakeMaterial();
        var created = 0;
        ShaderMaterial Create() { created++; return material; }
        foreach (var key in new[] { "s1_ironclad", "s2_ironclad", "s1_restsite", "s2_restsite",
                     "s1_charselect", "hand_paper", "hand_point", "hand_rock", "hand_scissors" })
            StagePalettePages.RegisterMissing(pages, pageType, key, Create);
        Require(pages.Count == 9, "Reproduce startup with only the first select stage exposed.");
        Require(Equals(emissiveField.GetValue(pages["s1_ironclad"]), true), "Real s1_ironclad page must be emissive.");
        Require(Equals(emissiveField.GetValue(pages["s2_ironclad"]), true), "Real s2_ironclad page must be emissive.");
        Require(Equals(emissiveField.GetValue(pages["s1_restsite"]), false), "Real s1_restsite page must not be emissive.");
        Require(Equals(emissiveField.GetValue(pages["s2_restsite"]), false), "Real s2_restsite page must not be emissive.");
        Require((string)AccessTools.Method(palette, "MapPage").Invoke(null, ["s2_ironclad_shop"])! == "s2_ironclad",
            "Stage-2 shop skeleton must map to s2_ironclad palette page.");

        var weights = new HashSet<Vector4>();
        for (var variant = 0; variant < 4; variant++)
        {
            weights.Add((Vector4)AccessTools.Method(palette, "PresetWeights").Invoke(null, [variant])!);
            foreach (var stage in new[] { 1, 2, 3, 1, 2, 3 })
            {
                var key = $"s{stage}_charselect";
                Require((string)AccessTools.Method(palette, "MapPage").Invoke(null, [key])! == key, "Native stage lookup lost its page.");
                StagePalettePages.RegisterMissing(pages, pageType, key, Create);
                Require(ReferenceEquals(AccessTools.Field(pageType, "Material").GetValue(pages[key]), material), "Native material registration failed.");
                Require(Equals(emissiveField.GetValue(pages[key]), false), "Charselect page must remain non-emissive.");
            }
        }
        Require(weights.Count == 4 && pages.Count == 11 && created == 11,
            "All variants need all three pages, with only two additional allocations.");
        var before = pages.Count;
        try { StagePalettePages.RegisterMissing(pages, pageType, "failed", () => throw new InvalidDataException()); }
        catch (InvalidDataException) { }
        Require(pages.Count == before && !pages.Contains("failed"), "Failed material creation published a partial page.");

        // Also exercise EnsureGameplayPagesCore directly against the real Palette static fields.
        var realPages = (IDictionary)AccessTools.Field(palette, "Pages").GetValue(null)!;
        var startedField = AccessTools.Field(palette, "_started")!;
        var failedField = AccessTools.Field(palette, "_failed")!;
        var oldStarted = startedField.GetValue(null);
        var oldFailed = failedField.GetValue(null);
        try
        {
            realPages.Clear();
            startedField.SetValue(null, false);
            failedField.SetValue(null, false);
            var realBuilt = 0;
            Require(StagePalettePages.EnsureGameplayPagesCore(palette, _ => true, _ => { realBuilt++; return material; }) == 0 && realBuilt == 0,
                "Real Palette must skip gameplay page backfill before _started is true.");

            startedField.SetValue(null, true);
            Require(StagePalettePages.EnsureGameplayPagesCore(palette, _ => true, _ => { realBuilt++; return material; }) == 2 && realBuilt == 2,
                "Real Palette must backfill s2_ironclad and s2_restsite once _started is true.");
            Require(Equals(emissiveField.GetValue(realPages["s2_ironclad"]), true), "Backfilled real s2_ironclad must set Emissive=true.");
            Require(Equals(emissiveField.GetValue(realPages["s2_restsite"]), false), "Backfilled real s2_restsite must set Emissive=false.");
            Require(StagePalettePages.EnsureGameplayPagesCore(palette, _ => true, _ => { realBuilt++; return material; }) == 0 && realBuilt == 2,
                "Second call on real Palette must not re-allocate existing pages.");
        }
        finally
        {
            realPages.Clear();
            startedField.SetValue(null, oldStarted);
            failedField.SetValue(null, oldFailed);
        }

        Console.WriteLine("Joan palette pages passed: real 9-page startup, four native variant weights, 24 stage switches, two lazy pages, gameplay s2 backfill and no partial publication.");
    }

    private static void VerifyShaderParametersAndEmission()
    {
        var combatFiles = StagePalettePages.RequiredPageFiles("s2_ironclad");
        Require(combatFiles.SequenceEqual(["index.png", "emission.png", "1.png", "2.png", "3.png"]),
            "s2_ironclad must load index, emission and palette 1..3.");
        var restFiles = StagePalettePages.RequiredPageFiles("s2_restsite");
        Require(restFiles.SequenceEqual(["index.png", "1.png", "2.png", "3.png"]),
            "s2_restsite must load index and palette 1..3 without emission.");

        Require(StagePalettePages.ResolveShaderParameterName("index.png") == "pixel_indices", "index.png must bind to pixel_indices.");
        Require(StagePalettePages.ResolveShaderParameterName("emission.png") == "emission_map", "emission.png must bind to emission_map (not palette_e).");
        Require(StagePalettePages.ResolveShaderParameterName("1.png") == "palette_1", "1.png must bind to palette_1.");
        Require(StagePalettePages.ResolveShaderParameterName("2.png") == "palette_2", "2.png must bind to palette_2.");
        Require(StagePalettePages.ResolveShaderParameterName("3.png") == "palette_3", "3.png must bind to palette_3.");

        Require(StagePalettePages.IsEmissivePage("s1_ironclad") && StagePalettePages.IsEmissivePage("s2_ironclad"),
            "Combat pages must be marked emissive.");
        Require(!StagePalettePages.IsEmissivePage("s2_restsite") && !StagePalettePages.IsEmissivePage("s2_charselect"),
            "Restsite and charselect pages must stay non-emissive.");

        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_ironclad", new Vector4(1f, 0f, 0f, 0f))) < 1e-6f,
            "Default preset must have zero emission on s2_ironclad.");
        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_ironclad", new Vector4(0f, 1f, 0f, 0f))) < 1e-6f,
            "Black Joan preset must have zero emission on s2_ironclad.");
        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_ironclad", new Vector4(0f, 0f, 0f, 1f)) - 0.26f) < 1e-6f,
            "Neon preset must initialize s2_ironclad emission to 0.26.");
        var midFade = new Vector4(0f, 0.35f, 0f, 0.65f);
        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_ironclad", midFade) - (0.65f * 0.26f)) < 1e-6f,
            "Mid-fade transition must initialize s2_ironclad emission from live weights.W * 0.26.");
        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_restsite", new Vector4(0f, 0f, 0f, 1f))) < 1e-6f,
            "Restsite page must keep emission at 0 even for Neon preset.");
        Require(MathF.Abs(StagePalettePages.ComputeInitialEmission("s2_restsite", midFade)) < 1e-6f,
            "Restsite page must keep emission at 0 during fade.");
    }

    private static void VerifyGameplayEnsureLifecycle()
    {
        var material = FakeMaterial();

        // 1. Before _started is true, skip without probing or marking anything missing; a later call in the same session succeeds.
        FakePalette.Reset(started: false, failed: false, weights: new Vector4(0f, 0f, 0f, 1f));
        var shipsChecks = 0;
        var built = new List<string>();
        var first = StagePalettePages.EnsureGameplayPagesCore(
            typeof(FakePalette),
            _ => { shipsChecks++; return true; },
            key => { built.Add(key); return material; });
        Require(first == 0 && shipsChecks == 0 && built.Count == 0 && FakePalette.RawPages.Count == 0,
            "Before _started is set, EnsureGameplayPagesCore must skip cleanly without probing or building.");

        // Flip _started to true in the same session: now both pages must build once.
        AccessTools.Field(typeof(FakePalette), "_started")!.SetValue(null, true);
        var second = StagePalettePages.EnsureGameplayPagesCore(
            typeof(FakePalette),
            _ => { shipsChecks++; return true; },
            key => { built.Add(key); return material; });
        Require(second == 2 && built.SequenceEqual(["s2_ironclad", "s2_restsite"]),
            "Once _started is true later in the same session, both gameplay pages must be backfilled.");
        Require(FakePalette.ReadEmissive("s2_ironclad") && !FakePalette.ReadEmissive("s2_restsite"),
            "Backfilled pages must carry Emissive=true for s2_ironclad and Emissive=false for s2_restsite.");
        Require(ReferenceEquals(FakePalette.ReadMaterial("s2_ironclad"), material) &&
                ReferenceEquals(FakePalette.ReadMaterial("s2_restsite"), material),
            "Backfilled pages must store the created ShaderMaterial.");

        // 2. Duplicate call must not probe or allocate again.
        var checksBeforeRepeat = shipsChecks;
        var repeat = StagePalettePages.EnsureGameplayPagesCore(
            typeof(FakePalette),
            _ => { shipsChecks++; return true; },
            key => { built.Add(key); return material; });
        Require(repeat == 0 && shipsChecks == checksBeforeRepeat && built.Count == 2,
            "Repeated calls after backfill must skip already-registered pages without re-reading or re-decoding.");

        // 3. _failed == true must skip completely.
        FakePalette.Reset(started: true, failed: true, weights: new Vector4(0f, 0f, 0f, 1f));
        built.Clear();
        Require(StagePalettePages.EnsureGameplayPagesCore(typeof(FakePalette), _ => true, key => { built.Add(key); return material; }) == 0 &&
                built.Count == 0,
            "When _failed is true, EnsureGameplayPagesCore must return without building.");

        // 4. SFW pack (ProviderShipsFile == false) must neither read nor decode.
        FakePalette.Reset(started: true, failed: false, weights: new Vector4(0f, 0f, 0f, 1f));
        built.Clear();
        var sfwResult = StagePalettePages.EnsureGameplayPagesCore(
            typeof(FakePalette),
            _ => false,
            key => { built.Add(key); return material; });
        Require(sfwResult == 0 && built.Count == 0 && FakePalette.RawPages.Count == 0,
            "When selected pack does not ship the page, EnsureGameplayPagesCore must neither read nor decode.");

        // 5. Failure on one page must not block the other page, must log a warning, and must not publish a partial entry.
        FakePalette.Reset(started: true, failed: false, weights: new Vector4(0f, 0f, 0f, 1f));
        built.Clear();
        Warnings.Clear();
        var harmony = new Harmony("sc-tests.joan-stage-palette");
        try
        {
            harmony.Patch(
                AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)),
                prefix: new HarmonyMethod(typeof(JoanStagePaletteTests), nameof(CaptureWarn))
                {
                    priority = Priority.First + 100
                });
            var partialResult = StagePalettePages.EnsureGameplayPagesCore(
                typeof(FakePalette),
                _ => true,
                key =>
                {
                    built.Add(key);
                    if (key == "s2_ironclad")
                        throw new AppearanceResourceUnavailableException("模拟显存不足", isMemoryPressure: true);
                    return material;
                });
            Require(partialResult == 1 && !FakePalette.RawPages.Contains("s2_ironclad") && FakePalette.RawPages.Contains("s2_restsite"),
                "Failure on s2_ironclad must leave s2_ironclad unpublished while still completing s2_restsite.");
            Require(Warnings.Any(message => message.Contains("s2_ironclad", StringComparison.Ordinal)),
                "Failure on s2_ironclad must emit a ModLog.Warn entry.");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    private static void VerifyWiring()
    {
        var applyActive = AccessTools.DeclaredMethod(
                typeof(ProviderSettingsVariantOptions),
                nameof(ProviderSettingsVariantOptions.ApplyActiveSelections))
            ?? throw new InvalidOperationException("找不到 ProviderSettingsVariantOptions.ApplyActiveSelections。");
        var applyCalls = PatchProcessor.GetOriginalInstructions(applyActive)
            .Select(instruction => instruction.operand)
            .OfType<MethodBase>()
            .ToArray();
        Require(applyCalls.Any(method =>
                method.DeclaringType == typeof(StagePalettePages) &&
                method.Name == nameof(StagePalettePages.EnsureGameplayPages)),
            "ProviderSettingsVariantOptions.ApplyActiveSelections 必须在变体应用后调用 StagePalettePages.EnsureGameplayPages。");

        var ensureGameplay = AccessTools.DeclaredMethod(
                typeof(StagePalettePages),
                nameof(StagePalettePages.EnsureGameplayPages))
            ?? throw new InvalidOperationException("找不到 StagePalettePages.EnsureGameplayPages。");
        var allStageMethods = typeof(StagePalettePages)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Concat(typeof(StagePalettePages)
                .GetNestedTypes(BindingFlags.NonPublic)
                .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
            .Where(method => method.GetMethodBody() != null)
            .ToArray();
        var allStageCalls = allStageMethods
            .SelectMany(method => PatchProcessor.GetOriginalInstructions(method))
            .Select(instruction => instruction.operand)
            .OfType<MethodBase>()
            .ToArray();
        Require(allStageCalls.Any(method =>
                method.DeclaringType == typeof(SkinCatalog) &&
                method.Name == nameof(SkinCatalog.ProviderShipsFile)),
            "StagePalettePages 必须通过 SkinCatalog.ProviderShipsFile 预判所选包是否包含该页。");
        Require(ensureGameplay != null &&
                !allStageCalls.Any(method => method.Name == "SetWeights"),
            "StagePalettePages 补页后不得额外调用全局 SetWeights。");
    }

    private static ShaderMaterial FakeMaterial()
    {
        var material = (ShaderMaterial)RuntimeHelpers.GetUninitializedObject(typeof(ShaderMaterial));
        GC.SuppressFinalize(material);
        return material;
    }

    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
}
