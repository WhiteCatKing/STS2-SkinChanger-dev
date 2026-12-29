using STS2SkinChanger.Pck;

namespace STS2SkinChanger.Core;

// Only inspect files under the running game's own paths. A launcher can pass a bootstrap
// pack, move the game next to its managed runtime or change the imported file name.
internal sealed class MobilePackLocator(IReadOnlyList<string> arguments, IReadOnlyList<string?> roots)
{
    private readonly object _sync = new();
    private string? _resolved;

    internal string Resolve(Action<string> warn)
    {
        lock (_sync)
        {
            if (_resolved != null && File.Exists(_resolved)) return _resolved;
            var folders = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var path = GamePackLocator.MainPackPath(arguments)?.Trim('"');
            if (!string.IsNullOrWhiteSpace(path))
            {
                if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
                if (Matches(path)) return _resolved = Path.GetFullPath(path);
                AddFolder(Path.GetDirectoryName(path));
                if (!Path.IsPathRooted(path))
                    foreach (var root in roots)
                        if (root != null && Path.IsPathFullyQualified(root))
                        {
                            var relative = Path.Combine(root, path);
                            if (Matches(relative)) return _resolved = Path.GetFullPath(relative);
                        }
                warn("[移动端] 启动参数中的包不可读或不是游戏本体，检查游戏目录。");
            }

            foreach (var root in roots) AddFolder(root);
            foreach (var folder in folders.ToArray()) AddFolder(Path.GetDirectoryName(folder));
            var matches = new List<string>();
            foreach (var folder in folders)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder))
                    {
                        if (!file.EndsWith(".pck", StringComparison.OrdinalIgnoreCase) || !Matches(file)) continue;
                        matches.Add(file);
                        if (matches.Count > 1)
                            throw new InvalidOperationException("[移动端] 找到多个游戏本体，需要启动器明确指定 --main-pack。");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warn("[移动端] 跳过无法枚举的游戏目录：" + ex.Message);
                }
            }
            if (matches.Count == 1) return _resolved = matches[0];
            throw new FileNotFoundException("[移动端] 未找到可读取的游戏主包，请确认已完成本体导入及 --main-pack 路径。");

            void AddFolder(string? folder)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) ||
                    !Directory.Exists(folder) || GamePackLocator.IsFileSystemRoot(folder)) return;
                folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                if (!folders.Contains(folder, StringComparer.Ordinal)) folders.Add(folder);
            }

            bool Matches(string candidate)
            {
                if (!File.Exists(candidate) || !seen.Add(Path.GetFullPath(candidate))) return false;
                try
                {
                    // PckArchive opens the directory only. Never read the multi-GB body into RAM.
                    using var pack = PckArchive.Open(candidate);
                    return (pack.Contains("project.binary") || pack.Contains("project.godot")) &&
                           (pack.Contains("scenes/game.tscn") || pack.Contains("scenes/game.tscn.remap") ||
                            (pack.Contains("localization/eng/cards.json") && pack.Contains("localization/eng/relics.json")));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or
                    UnauthorizedAccessException or OverflowException or NotSupportedException)
                {
                    warn("[移动端] 跳过不可用的候选包：" + Path.GetFileName(candidate));
                    return false;
                }
            }
        }
    }
}
