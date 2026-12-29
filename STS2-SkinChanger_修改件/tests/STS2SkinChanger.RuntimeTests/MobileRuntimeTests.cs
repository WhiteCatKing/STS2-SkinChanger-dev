using STS2SkinChanger.Core;
using HarmonyLib;
using System.Runtime.CompilerServices;
using STS2SkinChanger.Catalog;
using System.Reflection.PortableExecutable;
using STS2SkinChanger.Pck;

internal static class MobileRuntimeTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Original(int value) => value * 2;
    private static bool Prefix(int value, ref int __result)
    {
        if (value > 0) return true;
        __result = 9;
        return false;
    }
    private static void Postfix(ref int __result) => __result++;
    private static void Other(ref int __result) => __result += 10;
    private static void Stateful(int __state) { }

    private static void TestBehaviorReuse()
    {
        const string id = "arbitrary-name";
        var owner = new Harmony("tests.mobile.restore");
        var other = new Harmony("tests.unrelated");
        var target = AccessTools.Method(typeof(MobileRuntimeTests), nameof(Original));
        var prefix = AccessTools.Method(typeof(MobileRuntimeTests), nameof(Prefix));
        var postfix = AccessTools.Method(typeof(MobileRuntimeTests), nameof(Postfix));
        if (MobileBehaviorCache.Eligible(AccessTools.Method(typeof(MobileRuntimeTests), nameof(Stateful)), false) ||
            MobileBehaviorCache.Eligible(prefix, false))
            throw new Exception("Unsafe callback accepted");
        other.Patch(target, postfix: new HarmonyMethod(typeof(MobileRuntimeTests), nameof(Other)));
        try
        {
            for (int i = 0; i < 12; i++)
            {
                if (!MobileBehaviorCache.TryResume(id, owner, target, prefix, true, new HarmonyMethod(prefix), out var a) ||
                    !MobileBehaviorCache.TryResume(id, owner, target, postfix, false, new HarmonyMethod(postfix), out var b) ||
                    a != (i != 0 && i != 6) || b != a || Original(2) != 15 || Original(-1) != 20)
                    throw new Exception($"Mobile callback resume {i}");
                MobileBehaviorCache.Suspend(id);
                if (Original(2) != 14 || Original(-1) != 8 || Harmony.GetPatchInfo(target).Postfixes.Count != 2)
                    throw new Exception($"Dormant callback {i}");
                if (i == 5) owner.Unpatch(target, HarmonyPatchType.All, owner.Id);
            }
        }
        finally
        {
            owner.Unpatch(target, HarmonyPatchType.All, owner.Id);
            other.Unpatch(target, HarmonyPatchType.All, other.Id);
        }
    }

    internal static void Run(string? body = null)
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Mobile: " + label);
        }
        var parent = new Godot.Transform2D(0.2f, new Godot.Vector2(60, 75))
            .Scaled(new Godot.Vector2(1.5f, 0.75f));
        var orbMarker = new Godot.Vector2(18, -300);
        foreach (bool local in new[] { true, false })
        {
            var offset = local ? Godot.Vector2.Zero : Godot.Vector2.Up * 50;
            foreach (var (top, lift) in new (float?, int)[] { (null, 0), (-280, 0), (-490, 25), (-1200, 60) })
                Check(MobileOrbs.Anchor(parent.AffineInverse(), parent * orbMarker, local, top, 1)
                    .IsEqualApprox(orbMarker + offset + Godot.Vector2.Up * lift), "orb parent space and headroom");
        }
        const string scene = "res://scenes/orbs/orb_visuals/example.tscn";
        Check(MobileOrbs.IsVanilla("res://__skin_changer_base/hash/example.tscn", scene, true) &&
            MobileOrbs.IsVanilla(scene, scene, true) && !MobileOrbs.IsVanilla(scene, scene, false) &&
            !MobileOrbs.IsVanilla("res://skin/example.tscn", scene, true) &&
            !MobileOrbs.IsVanilla("res://__skin_changer_base/hash/another.tscn", scene, true), "orb ownership");
        const long mib = MobileRuntime.MiB;
        Check(!MobileRuntime.Enabled && MobileRuntime.Packs == null && !PckArchive.ReuseCopyBuffer &&
              PckArchive.BeforeLargeRead == null, "desktop starts with all mobile hooks off");
        foreach (var desktop in new[] { "Windows", "Linux", "macOS", "FreeBSD", "" })
            Check(!MobileRuntime.IsMobile(desktop, false, false, false), desktop);
        Check(MobileRuntime.IsMobile("Android", false, false, false) &&
              MobileRuntime.IsMobile("iOS", false, false, false) &&
              MobileRuntime.IsMobile("Linux", false, false, true) &&
              MobileRuntime.IsMobile("Linux", true, false, false) &&
              MobileRuntime.IsMobile("", false, true, false), "platform signals");
        Check(MobileRuntime.ParseAvailable(["MemFree: 12 kB", "MemAvailable:  524288 kB"]) == 512 * mib,
            "reclaimable memory");
        foreach (var line in new[] { "MemFree: 0 kB", "MemAvailable: -1 kB", "MemAvailable: 12 B",
                     "MemAvailable: 9223372036854775807 kB", "" })
            Check(MobileRuntime.ParseAvailable([line]) == null, line);
        Check(MobileRuntime.AllowsLoad(null, 64 * mib, false) &&
              !MobileRuntime.AllowsLoad(null, 512 * mib, false) &&
              !MobileRuntime.AllowsLoad(null, 0, true) &&
              !MobileRuntime.AllowsLoad(0, 0, false) &&
              MobileRuntime.AllowsLoad(MobileRuntime.Reserve + mib, mib, false) &&
              !MobileRuntime.AllowsLoad(MobileRuntime.Reserve + mib - 1, mib, false), "unknown/low/threshold");

        Check(MobileRuntime.ModelBudget(null, false) == 128 * mib &&
              MobileRuntime.ModelBudget(4095 * mib, false) == 128 * mib &&
              MobileRuntime.ModelBudget(8079 * mib, true) == 128 * mib &&
              MobileRuntime.ModelBudget(8079 * mib, false) == 384 * mib, "preview cache headroom");
        Check(!MobileAssemblyScan.Enabled, "desktop assembly scans");
        var root = Path.Combine(Path.GetTempPath(), "mobile-sc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var old = PckArchive.WriteOutput;
        try
        {
            PckArchive.WriteOutput = null;
            var mods = Path.Combine(root, "mods");
            var dll = Path.Combine(mods, "skins", "sc", "mod.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
            File.WriteAllText(dll, "");
            Check(MobileRuntime.FindModsDirectory(dll) == mods, "installed mod location");
            var game = Path.Combine(root, "renamed 游戏.pck");
            var bootstrap = Path.Combine(root, "bootstrap.pck");
            PckArchive.Write(bootstrap, new Dictionary<string, byte[]> { ["project.binary"] = [0] });
            Check(MobileRuntime.FindModsDirectory(bootstrap) == null, "no guessed mods folder");
            var data = new byte[256 * 1024 + 3];
            new Random(123).NextBytes(data);
            PckArchive.Write(game, new Dictionary<string, byte[]>
            {
                ["project.binary"] = [1], ["scenes/game.tscn.remap"] = [2], ["payload"] = data
            });
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var locator = new MobilePackLocator(["--main-pack", bootstrap], [null, "", managed]);
            Check(locator.Resolve(_ => { }) == game, "bootstrap + managed directory");
            File.Copy(game, Path.Combine(root, "second.pck"));
            Check(new MobilePackLocator(["--main-pack=" + game], []).Resolve(_ => { }) == game, "explicit path");
            Check(new MobilePackLocator(["--main-pack", new Uri(game).AbsoluteUri], []).Resolve(_ => { }) == game,
                "file URI");
            var ambiguous = false;
            try { new MobilePackLocator([], [root]).Resolve(_ => { }); }
            catch (InvalidOperationException) { ambiguous = true; }
            Check(ambiguous, "ambiguous bodies");
            using var archive = PckArchive.Open(game);
            using var output = new MemoryStream();
            long MeasureCopy(bool pooled)
            {
                PckArchive.ReuseCopyBuffer = pooled;
                archive.CopyFileTo("payload", Stream.Null);
                var start = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 64; i++) archive.CopyFileTo("payload", Stream.Null);
                return GC.GetAllocatedBytesForCurrentThread() - start;
            }
            var baseline = MeasureCopy(false);
            var mobile = MeasureCopy(true);
            Check(mobile < baseline / 10, "scratch buffer reuse");
            Console.WriteLine($"Managed allocations for 64 archive copies: {baseline} -> {mobile} bytes.");
            archive.CopyFileTo("payload", output);
            Check(data.SequenceEqual(output.ToArray()), "pooled copy");
            var remaps = new MobileStartupRemaps();
            var paths = new List<string> { "res://a", "res://b" };
            remaps.Remember(archive, "payload", paths);
            paths.Clear();
            using (var other = PckArchive.Open(Path.Combine(root, "second.pck")))
                Check(remaps.Find(other, "payload") == null, "same content, different pack");
            using (var reopened = PckArchive.Open(game))
                Check(remaps.Find(reopened, "payload")?.SequenceEqual(["res://a", "res://b"]) == true,
                    "reopened directory reuses just paths");
            var marker = archive.GetFileMd5("payload");
            marker[0] ^= 1;
            Check(remaps.Find(archive, "payload") == null, "changed entry stamp");
            Array.Clear(marker);
            remaps.Remember(archive, "payload", paths);
            Check(remaps.Find(archive, "payload") == null, "unstamped entry");
            var cache = Path.Combine(root, "cache.pck");
            var budget = new CacheWriteBudget([root], availableBytes: _ => null);
            budget.Write(cache, 3, () => File.WriteAllBytes(cache, [1, 2, 3]));
            Check(File.Exists(cache), "unknown storage still writes");
            var low = new CacheWriteBudget([root], availableBytes: _ => 0);
            var refused = false;
            try { low.Write(cache, 4, () => throw new Exception("disk reserve bypassed")); }
            catch (CacheWriteRejectedException ex) { refused = ex.Reason == CacheWriteRejectionReason.DiskSpace; }
            Check(refused, "real storage shortage");
            if (body != null)
            {
                // This CLI runs alone. Exercise the actual runtime branches with injected signals,
                // without calling native Godot methods outside a running game.
                long? available = null;
                MobileRuntime.Activate(new MobilePackLocator(["--main-pack", body], []), mods, () => available);
                TestBehaviorReuse();
                Check(GameCommandLine.ResolvePack() == Path.GetFullPath(body), "real mobile pack");
                RuntimeLoadSafety.RequirePreparationHeadroom();
                RuntimeLoadSafety.RequireHeadroom(32 * mib);
                Check(!RuntimeLoadSafety.CanRetainStageBundles(0), "no speculative stage residency");
                Check(new CardPortraitSessionCache().Budget == MobileRuntime.CardBudget, "mobile LRU");
                SkinService.PreloadCardPortraits(ThrowIfEnumerated());
                available = 200 * mib;
                var caught = false;
                try { RuntimeLoadSafety.RequireHeadroom(32 * mib); }
                catch (AppearanceResourceUnavailableException ex) { caught = ex.IsMemoryPressure; }
                Check(caught, "low memory triggers recoverable fallback");
                available = 1024 * mib;
                RuntimeLoadSafety.RequireHeadroom(32 * mib);
                Check(RuntimeLoadSafety.CanRetainStageBundles(0), "headroom recovered");
                using (var large = new MemoryStream(new byte[1024 * 1024]))
                using (var small = new MemoryStream())
                    Check(MobileAssemblyScan.Options(large) == PEStreamOptions.Default &&
                          MobileAssemblyScan.Options(small) == PEStreamOptions.PrefetchEntireImage, "lazy PE scan");

                PckArchive.ReuseCopyBuffer = false;
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                using (var baselinePack = PckArchive.Open(body))
                {
                    var before = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    PckArchive.ReuseCopyBuffer = true;
                    allocated = GC.GetAllocatedBytesForCurrentThread();
                    using var optimized = PckArchive.Open(body);
                    var after = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    Check(optimized.Paths.SequenceEqual(baselinePack.Paths) && optimized.Paths.All(path =>
                        optimized.GetFileSize(path) == baselinePack.GetFileSize(path) &&
                        optimized.GetFileMd5(path).SequenceEqual(baselinePack.GetFileMd5(path))), "directory equivalence");
                    Console.WriteLine($"Directory: {optimized.Paths.Count} entries, allocated {before} -> {after} bytes.");
                }
                var first = Index(body);
                var second = Index(body);
                var hits = MobileRuntime.Remaps!.Hits;
                Check(first.SequenceEqual(second) && hits > 0, "same imported asset mapping");
                Console.WriteLine($"Startup index: {first.Length} mappings, {hits} reused remap files.");
                Console.WriteLine("Mobile game archive and memory fallback/recovery verified.");

                static KeyValuePair<string, string>[] Index(string pack)
                {
                    var imported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    using var index = PckResourceIndex.Build(new SkinModDescriptor("game", "game", pack, true),
                        PckArchive.Open(pack), imported, remapFilter: null);
                    return imported.ToArray();
                }

                static IEnumerable<MegaCrit.Sts2.Core.Models.CardModel> ThrowIfEnumerated()
                {
                    yield return Fail();
                    static MegaCrit.Sts2.Core.Models.CardModel Fail() =>
                        throw new InvalidOperationException("Unexpected card warmup");
                }
            }
        }
        finally
        {
            PckArchive.WriteOutput = old;
            PckArchive.ReuseCopyBuffer = false;
            Directory.Delete(root, true);
        }
        Console.WriteLine("Mobile runtime checks passed.");
    }
}
