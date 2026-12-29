using Godot;
using STS2SkinChanger.Pck;
using System.Globalization;
using Environment = System.Environment;

namespace STS2SkinChanger.Core;

// No engine calls in type initializers. Desktop tools and the game's pre-initialization
// reflection pass must be able to inspect every type without a live Godot instance.
internal static class MobileRuntime
{
    internal const long MiB = 1024L * 1024;
    internal const long Reserve = 192 * MiB;
    internal const long ResidentBudget = 128 * MiB;
    internal const long CardBudget = 160 * MiB; // includes a complete 4096² atlas at 8 B/pixel
    internal const long StageBudget = 192 * MiB;
    private static readonly object MemoryLock = new();
    private static long _sampleUntil, _pressureUntil;
    private static long? _available;
    private static Func<long?>? _readAvailable;
    private static int _warnedAboutStorage;
    private static MobileStartupRemaps? _remaps;
    internal static MobileStartupRemaps? Remaps => Volatile.Read(ref _remaps);
    internal static bool Enabled { get; private set; }
    internal static string? ModsDirectory { get; private set; }
    internal static MobilePackLocator? Packs { get; private set; }

    internal static bool IsMobile(string platform, bool android, bool ios, bool androidSandbox) =>
        android || ios || platform.Equals("Android", StringComparison.OrdinalIgnoreCase) ||
        platform.Equals("iOS", StringComparison.OrdinalIgnoreCase) ||
        (platform.Equals("Linux", StringComparison.OrdinalIgnoreCase) && androidSandbox);

    internal static void Initialize()
    {
        var platform = Probe(OS.GetName) ?? "";
        var android = OperatingSystem.IsAndroid() || Probe(() => OS.HasFeature("android"));
        var ios = OperatingSystem.IsIOS() || Probe(() => OS.HasFeature("ios"));
        // CoreCLR can report Linux. Neither ARM alone nor the mobile renderer identifies a phone.
        var sandbox = OperatingSystem.IsLinux() && Directory.Exists("/system/framework") &&
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANDROID_DATA"));
        if (!IsMobile(platform, android, ios, sandbox)) return;

        var useProc = android || sandbox || platform.Equals("Android", StringComparison.OrdinalIgnoreCase);
        var args = GameCommandLine.Arguments();
        var gameAssembly = Probe(() => typeof(MegaCrit.Sts2.Core.Modding.ModManager).Assembly.Location);
        var executable = Probe(OS.GetExecutablePath);
        var resources = Probe(() => ProjectSettings.GlobalizePath("res://"));
        var packs = new MobilePackLocator(args,
            [DirectoryOf(gameAssembly), Probe(() => AppContext.BaseDirectory), resources,
             Probe(OS.GetUserDataDir), Probe(Directory.GetCurrentDirectory), DirectoryOf(executable)]);
        Activate(packs, Probe(() => FindModsDirectory(typeof(Entry).Assembly.Location)),
            () => (useProc ? Probe(() => ParseAvailable(File.ReadLines("/proc/meminfo"))) : null)
                ?? Probe(EngineAvailable));
        var free = AvailableBytes();
        ModLog.Info($"[移动端] 平台={platform} 可用内存={(free.HasValue ? free / MiB + " MiB" : "未知")} " +
            $"按需加载，卡图单池={CardBudget / MiB} MiB，模型缓存目标={ModelBudget(free, false) / MiB} MiB。");
    }

    internal static void Activate(MobilePackLocator packs, string? modsDirectory, Func<long?> readAvailable)
    {
        Packs = packs;
        ModsDirectory = modsDirectory;
        _readAvailable = readAvailable;
        Catalog.MobileAssemblyScan.Enabled = true;
        _remaps = new MobileStartupRemaps();
        PckArchive.ReuseCopyBuffer = true;
        PckArchive.BeforeLargeRead = RequireMemory;
        Enabled = true;
    }

    // An app executable can be in "/" or a read-only APK. Only use an existing mods
    // ancestor of this installed DLL, never a guessed system path for installs/removals.
    internal static string? FindModsDirectory(string location)
    {
        if (!Path.IsPathFullyQualified(location) || !File.Exists(location)) return null;
        for (var dir = Directory.GetParent(location); dir != null && dir.Parent != null; dir = dir.Parent)
            if (dir.Name.Equals("mods", StringComparison.OrdinalIgnoreCase) &&
                !GamePackLocator.IsFileSystemRoot(dir.Parent.FullName)) return dir.FullName;
        return null;
    }

    internal static void CheckRaster(byte[] data, string path)
    {
        var decoded = RuntimeLoadSafety.EstimateTextureBytes([KeyValuePair.Create(path, data)]);
        RequireMemory(Math.Max(16 * MiB, decoded) + data.LongLength);
    }

    private static string? DirectoryOf(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Probe(() => Path.GetDirectoryName(path));

    private static T? Probe<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return default; }
    }

    internal static long? ParseAvailable(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            if (!line.StartsWith("MemAvailable:", StringComparison.Ordinal)) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && parts[2] == "kB" &&
                long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var kb) &&
                kb <= long.MaxValue / 1024) return kb * 1024;
            break;
        }
        return null;
    }

    private static long? EngineAvailable()
    {
        using var info = OS.GetMemoryInfo();
        // Unsupported engines can return zero or -1. "free" excludes reclaimable pages.
        if (!info.TryGetValue("available", out var value)) return null;
        var bytes = value.AsInt64();
        return bytes is > 0 and < long.MaxValue ? bytes : null;
    }

    internal static long? AvailableBytes(bool fresh = false)
    {
        lock (MemoryLock)
        {
            var now = Environment.TickCount64;
            if (!fresh && now < _sampleUntil) return _available;
            _available = _readAvailable == null ? null : Probe(_readAvailable);
            _sampleUntil = now + 150;
            return _available;
        }
    }

    internal static bool UnderPressure => Environment.TickCount64 < Interlocked.Read(ref _pressureUntil);

    internal static void ReleaseStartupRemaps()
    {
        var cache = Interlocked.Exchange(ref _remaps, null);
        if (cache != null)
            ModLog.Info($"[移动端] 已释放启动索引，记录={cache.Count}，复用={cache.Hits}。");
    }

    // The 128 MiB pool could discard a preview on the very next icon request.
    // Give recently used models a little more room only with ample system headroom.
    internal static long ModelBudget(long? available, bool pressure) =>
        !pressure && available >= 4096 * MiB ? 384 * MiB : ResidentBudget;

    internal static void OnMemoryWarning()
    {
        Interlocked.Exchange(ref _pressureUntil, Environment.TickCount64 + 5000);
        lock (MemoryLock) _sampleUntil = 0;
        ReleaseStartupRemaps();
        SkinService.RequestRuntimePressureCleanup();
        ModLog.Warn("[移动端] 收到系统内存警告，将释放闲置外观缓存。");
    }

    internal static bool AllowsLoad(long? available, long estimate, bool warning) =>
        !warning && estimate >= 0 && (available.HasValue
            ? estimate <= available.Value - Reserve
            : estimate <= 384 * MiB);

    internal static void RequireMemory(long estimate)
    {
        // A multi-page skin can decode several large textures within a single frame.
        var available = AvailableBytes(fresh: estimate >= 32 * MiB);
        var pressure = UnderPressure;
        if (AllowsLoad(available, estimate, pressure)) return;
        SkinService.RequestRuntimePressureCleanup();
        var reason = pressure ? "系统内存警告" : available.HasValue
            ? $"可用内存 {available / MiB} MiB，预留 {Reserve / MiB} MiB"
            : "可用内存未知，超出单次安全上限";
        throw new AppearanceResourceUnavailableException(
            $"[移动端] {reason}，跳过约 {estimate / MiB} MiB 的外观加载。", isMemoryPressure: true);
    }

    internal static long? CacheSpace(string path)
    {
        var directory = Path.GetDirectoryName(path);
        while (directory != null && !Directory.Exists(directory)) directory = Path.GetDirectoryName(directory);
        if (directory != null && !GamePackLocator.IsFileSystemRoot(directory))
        {
            // Unix DriveInfo accepts a directory and reports its mount, unlike the read-only "/" partition.
            var free = Probe(() => (long?)new DriveInfo(directory).AvailableFreeSpace);
            if (free is >= 0) return free;
            var engineFree = Probe(() =>
            {
                using var dir = DirAccess.Open(directory);
                return dir?.GetSpaceLeft();
            });
            if (engineFree is > 0 and <= long.MaxValue) return (long)engineFree.Value;
        }
        if (Interlocked.Exchange(ref _warnedAboutStorage, 1) == 0)
            ModLog.Warn("[移动端] 无法查询缓存目录剩余空间，保留缓存总量限制和写入失败回退。");
        return null;
    }
}
