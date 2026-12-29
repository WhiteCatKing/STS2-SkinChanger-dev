using STS2SkinChanger.Pck;

namespace STS2SkinChanger.Core;

// Probe and catalog construction reopen the same files. Cache just the parsed target
// names across those two passes, never ResourceAsset, archive handles or skin payloads.
internal sealed class MobileStartupRemaps
{
    private const int MaxRecords = 16384;
    private const int MaxChars = 2 * 1024 * 1024;
    private readonly Dictionary<Key, string[]> _targets = new();
    private int _chars;
    private readonly record struct Key(CardFileStamp Stamp, string Path, Guid EntryStamp);
    internal int Hits { get; private set; }
    internal int Count => _targets.Count;

    internal string[]? Find(PckArchive archive, string path)
    {
        var stamp = new Guid(archive.GetFileMd5(path));
        if (stamp == Guid.Empty) return null;
        lock (_targets)
        {
            if (!_targets.TryGetValue(new Key(archive.Stamp, path, stamp), out var targets)) return null;
            Hits++;
            return targets;
        }
    }

    internal void Remember(PckArchive archive, string path, List<string> parsed)
    {
        if (parsed.Count > 32) return;
        var stamp = new Guid(archive.GetFileMd5(path));
        if (stamp == Guid.Empty) return;
        var chars = path.Length + parsed.Sum(target => target.Length);
        lock (_targets)
        {
            if (_targets.Count < MaxRecords && chars <= MaxChars - _chars &&
                _targets.TryAdd(new Key(archive.Stamp, path, stamp), parsed.ToArray()))
                _chars += chars;
        }
    }
}
