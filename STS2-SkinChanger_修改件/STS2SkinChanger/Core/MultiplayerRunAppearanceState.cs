using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Saves;

namespace STS2SkinChanger.Core;

internal sealed class TeammateBodySnapshotRecord
{
    public ulong PlayerId { get; set; }
    public string CharacterId { get; set; } = string.Empty;
    public string GroupId { get; set; } = string.Empty;
    public string OptionId { get; set; } = string.Empty;
}

internal sealed class TeammateManualBodyRecord
{
    public ulong PlayerId { get; set; }
    public string CharacterId { get; set; } = string.Empty;
    public string GroupId { get; set; } = string.Empty;
    public string OptionId { get; set; } = string.Empty;
}

internal sealed class TeammateCompanionRecord
{
    public ulong PlayerId { get; set; }
    public string CompanionGroupId { get; set; } = string.Empty;
    public string OptionId { get; set; } = string.Empty;
}

// Per-seat local multiplayer appearance sidecar (never merged into CharacterSkinBundleRunState,
// global SkinConfig, vanilla game saves, or network messages). Isolated by profile + local NetId,
// then verified against the full run identity before restoring.
internal sealed class MultiplayerRunAppearanceState
{
    public int Version { get; set; } = 1;
    public string RunIdentity { get; set; } = string.Empty;
    public ulong LocalPlayerId { get; set; }
    public Dictionary<string, string> BaselineSelections { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<TeammateBodySnapshotRecord> TeammateBodySnapshots { get; set; } = [];
    public List<TeammateManualBodyRecord> TeammateManualBodies { get; set; } = [];
    public List<TeammateCompanionRecord> TeammateCompanions { get; set; } = [];
}

internal static class MultiplayerRunAppearanceStore
{
    internal static Func<ulong, string?>? RecordPathResolverForTests;

    internal static string BuildSeatFileName(string profileScopedRoot, ulong localPlayerId)
    {
        var slot = $"{profileScopedRoot}:mp-appearance:{localPlayerId}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(slot)));
        return "mp_" + key + ".json";
    }

    internal static string? TryResolveRecordPath(ulong localPlayerId)
    {
        if (RecordPathResolverForTests is { } resolver)
        {
            return resolver(localPlayerId);
        }

        try
        {
            var saveManager = SaveManager.Instance;
            if (saveManager == null)
            {
                return null;
            }

            var profileScoped = saveManager.GetProfileScopedPath("skin-changer");
            if (string.IsNullOrWhiteSpace(profileScoped))
            {
                return null;
            }

            return SkinChangerPaths.Storage.RunRecordFile(BuildSeatFileName(profileScoped, localPlayerId));
        }
        catch (Exception exception)
        {
            ModLog.Warn("解析联机外观对局记录路径失败，将仅保留进程内状态：" + exception.GetBaseException().Message);
            return null;
        }
    }

    internal static MultiplayerRunAppearanceState? LoadMatching(string path, string expectedIdentity)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(expectedIdentity))
        {
            return null;
        }

        var backupPath = path + ".bak";
        if (!File.Exists(path) && !File.Exists(backupPath))
        {
            return null;
        }

        MultiplayerRunAppearanceState? state = null;
        if (File.Exists(path))
        {
            state = TryDeserialize(path);
        }

        if (state == null && File.Exists(backupPath))
        {
            state = TryDeserialize(backupPath);
            if (state != null)
            {
                ModLog.Warn("联机外观对局记录主文件不可读，已从 .bak 备份恢复。");
            }
        }

        if (state == null)
        {
            return null;
        }

        return string.Equals(state.RunIdentity, expectedIdentity, StringComparison.Ordinal)
            ? state
            : null;
    }

    internal static void Save(string path, MultiplayerRunAppearanceState state)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var json = JsonSerializer.Serialize(state);
        if (File.Exists(path))
        {
            try
            {
                if (File.ReadAllText(path) == json)
                {
                    return;
                }
            }
            catch (IOException)
            {
                // Rewrite cleanly if the existing file cannot be read.
            }
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
        try
        {
            File.Copy(path, path + ".bak", overwrite: true);
        }
        catch (IOException exception)
        {
            ModLog.Warn("联机外观对局记录已保存，但备份失败：" + exception.Message);
        }
    }

    internal static bool Delete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var removed = false;
        foreach (var target in new[] { path, path + ".bak", path + ".tmp" })
        {
            try
            {
                if (File.Exists(target))
                {
                    File.Delete(target);
                    removed = true;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ModLog.Warn($"清理联机外观对局记录失败（{Path.GetFileName(target)}）：{exception.Message}");
            }
        }

        return removed;
    }

    internal static bool DeleteIfMatching(string? path, string? expectedIdentity)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(expectedIdentity))
        {
            return false;
        }

        var existing = LoadMatching(path, expectedIdentity);
        return existing != null && Delete(path);
    }

    private static MultiplayerRunAppearanceState? TryDeserialize(string filePath)
    {
        try
        {
            var state = JsonSerializer.Deserialize<MultiplayerRunAppearanceState>(File.ReadAllText(filePath));
            if (state?.Version != 1 ||
                string.IsNullOrWhiteSpace(state.RunIdentity) ||
                state.BaselineSelections == null ||
                state.TeammateBodySnapshots == null ||
                state.TeammateManualBodies == null ||
                state.TeammateCompanions == null)
            {
                ModLog.Warn($"联机外观对局记录格式无效，已忽略：{Path.GetFileName(filePath)}。");
                return null;
            }

            // Ensure case-insensitive dictionary semantics after JSON deserialization.
            state.BaselineSelections = new Dictionary<string, string>(
                state.BaselineSelections,
                StringComparer.OrdinalIgnoreCase);
            return state;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            ModLog.Warn($"读取联机外观对局记录失败（{Path.GetFileName(filePath)}）：{exception.Message}");
            return null;
        }
    }
}
