using System.Reflection;
using System.Text;

namespace STS2SkinChanger.Core;

internal enum AnnouncementElementKind
{
    VersionHeading,
    CategoryHeading,
    Bullet,
    Paragraph
}

internal readonly record struct AnnouncementElement(AnnouncementElementKind Kind, string Text);

internal sealed record AnnouncementSection(string Heading, IReadOnlyList<AnnouncementElement> Elements);

internal sealed record AnnouncementDocument(IReadOnlyList<AnnouncementSection> Sections);

internal sealed record AnnouncementVersionPage(
    string Heading,
    string TabLabel,
    IReadOnlyList<AnnouncementElement> Elements);

internal sealed record AnnouncementPagedDocument(
    string AuthorHeading,
    IReadOnlyList<AnnouncementElement> AuthorElements,
    string UpdatesHeading,
    IReadOnlyList<AnnouncementVersionPage> Versions);

internal sealed record AnnouncementUiStrings(
    string DefaultAuthorHeading,
    string DefaultUpdatesHeading,
    string CopyEmail,
    string EmailCopied,
    string OpenLogsFolder,
    string LoadFailed);

internal readonly record struct AnnouncementPanelBounds(
    float Left,
    float Top,
    float Width,
    float MaxHeight)
{
    internal float Right => Left + Width;
    internal float Bottom => Top + MaxHeight;
}

/// <summary>
/// Pure engine-free policy for the main-menu update announcement panel:
/// bilingual (ZH / EN) language selection, embedded Markdown resource loading and parsing,
/// logs directory fallback resolution, and down-left viewport-clamped layout math.
/// </summary>
internal static class AnnouncementPolicy
{
    internal const string AuthorEmail = "WhiteCatKing@outlook.com";
    internal const string ZhResourceName = "STS2SkinChanger.Announcements.announcement.zh.md";
    internal const string EnResourceName = "STS2SkinChanger.Announcements.announcement.en.md";

    internal const float DefaultPanelWidth = 520f;
    internal const float MinPanelWidth = 260f;
    internal const float BadgeGap = 10f;
    internal const float ScreenMargin = 16f;
    internal const float MaxViewportHeightRatio = 0.70f;

    private static readonly AnnouncementUiStrings ZhStrings = new(
        DefaultAuthorHeading: "作者的话",
        DefaultUpdatesHeading: "更新公告",
        CopyEmail: "复制邮箱",
        EmailCopied: "已复制邮箱",
        OpenLogsFolder: "打开日志文件夹",
        LoadFailed: "未能读取公告内容。");

    private static readonly AnnouncementUiStrings EnStrings = new(
        DefaultAuthorHeading: "Note from the Authors",
        DefaultUpdatesHeading: "Update Notes",
        CopyEmail: "Copy Email",
        EmailCopied: "Email Copied",
        OpenLogsFolder: "Open Logs Folder",
        LoadFailed: "Failed to load update notes.");

    internal static bool IsChineseLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return false;
        }

        var normalized = language.Trim();
        return normalized.Equals("zhs", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("zht", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("zh-", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("zh_", StringComparison.OrdinalIgnoreCase);
    }

    internal static string GetResourceName(string? language) =>
        IsChineseLanguage(language) ? ZhResourceName : EnResourceName;

    internal static AnnouncementUiStrings GetUiStrings(string? language) =>
        IsChineseLanguage(language) ? ZhStrings : EnStrings;

    internal static string? TryLoadEmbeddedResource(Assembly assembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (string.IsNullOrWhiteSpace(resourceName))
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static string? TryLoadForLanguage(Assembly assembly, string? language) =>
        TryLoadEmbeddedResource(assembly, GetResourceName(language));

    internal static AnnouncementDocument ParseDocument(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return new AnnouncementDocument([]);
        }

        var sections = new List<AnnouncementSection>();
        string? currentHeading = null;
        List<AnnouncementElement>? currentElements = null;

        void EnsureSection(string heading)
        {
            if (currentElements == null)
            {
                currentHeading = heading;
                currentElements = [];
            }
        }

        void FlushSection()
        {
            if (currentElements != null)
            {
                sections.Add(new AnnouncementSection(currentHeading ?? string.Empty, currentElements));
                currentHeading = null;
                currentElements = null;
            }
        }

        using var reader = new StringReader(markdown);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("#### ", StringComparison.Ordinal))
            {
                EnsureSection(string.Empty);
                var text = line[5..].Trim();
                if (text.Length > 0)
                {
                    currentElements!.Add(new AnnouncementElement(AnnouncementElementKind.CategoryHeading, text));
                }
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                EnsureSection(string.Empty);
                var text = line[4..].Trim();
                if (text.Length > 0)
                {
                    currentElements!.Add(new AnnouncementElement(AnnouncementElementKind.VersionHeading, text));
                }
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushSection();
                currentHeading = line[3..].Trim();
                currentElements = [];
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                EnsureSection(string.Empty);
                var text = line[2..].Trim();
                if (text.Length > 0)
                {
                    currentElements!.Add(new AnnouncementElement(AnnouncementElementKind.Bullet, text));
                }
                continue;
            }

            EnsureSection(string.Empty);
            currentElements!.Add(new AnnouncementElement(AnnouncementElementKind.Paragraph, line));
        }

        FlushSection();
        return new AnnouncementDocument(sections);
    }

    internal static AnnouncementPagedDocument SplitIntoPages(
        AnnouncementDocument document,
        AnnouncementUiStrings fallbackStrings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(fallbackStrings);

        if (document.Sections.Count == 0)
        {
            return new AnnouncementPagedDocument(
                fallbackStrings.DefaultAuthorHeading,
                [],
                fallbackStrings.DefaultUpdatesHeading,
                []);
        }

        var authorSection = document.Sections[0];
        var authorHeading = string.IsNullOrWhiteSpace(authorSection.Heading)
            ? fallbackStrings.DefaultAuthorHeading
            : authorSection.Heading;

        var updatesHeading = fallbackStrings.DefaultUpdatesHeading;
        var versions = new List<AnnouncementVersionPage>();

        for (var sectionIndex = 1; sectionIndex < document.Sections.Count; sectionIndex++)
        {
            var section = document.Sections[sectionIndex];
            if (sectionIndex == 1 && !string.IsNullOrWhiteSpace(section.Heading))
            {
                updatesHeading = section.Heading;
            }

            AppendVersionPages(section.Elements, versions);
        }

        return new AnnouncementPagedDocument(
            authorHeading,
            authorSection.Elements,
            updatesHeading,
            versions);
    }

    internal static string FormatVersionTabLabel(string heading)
    {
        if (string.IsNullOrWhiteSpace(heading))
        {
            return string.Empty;
        }

        var trimmed = heading.Trim();
        var (openIdx, closeIdx) = FindTrailingParenthetical(trimmed);
        if (openIdx > 0 && closeIdx == trimmed.Length - 1)
        {
            var inside = trimmed[(openIdx + 1)..closeIdx].Trim();
            if (IsIsoDate(inside))
            {
                var before = trimmed[..openIdx].TrimEnd();
                if (before.Length > 0)
                {
                    return before;
                }
            }
        }

        return trimmed;
    }

    private static void AppendVersionPages(
        IReadOnlyList<AnnouncementElement> elements,
        List<AnnouncementVersionPage> versions)
    {
        string? currentHeading = null;
        List<AnnouncementElement>? currentElements = null;

        void Flush()
        {
            if (currentHeading != null && currentElements != null)
            {
                versions.Add(new AnnouncementVersionPage(
                    currentHeading,
                    FormatVersionTabLabel(currentHeading),
                    currentElements));
            }
        }

        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (element.Kind == AnnouncementElementKind.VersionHeading)
            {
                Flush();
                currentHeading = element.Text;
                currentElements = [element];
            }
            else if (currentElements != null)
            {
                currentElements.Add(element);
            }
        }

        Flush();
    }

    private static (int OpenIdx, int CloseIdx) FindTrailingParenthetical(string text)
    {
        if (text.Length < 4)
        {
            return (-1, -1);
        }

        var last = text[^1];
        if (last == '）')
        {
            var open = text.LastIndexOf('（');
            return open >= 0 ? (open, text.Length - 1) : (-1, -1);
        }

        if (last == ')')
        {
            var open = text.LastIndexOf('(');
            return open >= 0 ? (open, text.Length - 1) : (-1, -1);
        }

        return (-1, -1);
    }

    private static bool IsIsoDate(string value)
    {
        if (value.Length != 10 || value[4] != '-' || value[7] != '-')
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            if (i is 4 or 7) continue;
            if (value[i] < '0' || value[i] > '9') return false;
        }

        return true;
    }

    internal static string? ResolveLogsFolder(string? userDataDir, Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        if (string.IsNullOrWhiteSpace(userDataDir))
        {
            return null;
        }

        var trimmed = userDataDir.Trim();
        var logsDir = Path.Combine(trimmed, "logs");
        return directoryExists(logsDir) ? logsDir : trimmed;
    }

    internal static AnnouncementPanelBounds ComputePanelBounds(
        float menuWidth,
        float menuHeight,
        float badgeLeft,
        float badgeTop,
        float desiredWidth = DefaultPanelWidth,
        float gapFromBadge = BadgeGap,
        float screenMargin = ScreenMargin,
        float maxHeightRatio = MaxViewportHeightRatio)
    {
        var safeMenuWidth = MathF.Max(menuWidth, 320f);
        var safeMenuHeight = MathF.Max(menuHeight, 240f);
        var availableRight = badgeLeft - gapFromBadge;
        var availableWidth = availableRight - screenMargin;

        float width;
        float left;
        if (availableWidth >= MinPanelWidth)
        {
            width = MathF.Min(desiredWidth, availableWidth);
            left = availableRight - width;
        }
        else
        {
            width = MathF.Max(160f, MathF.Min(desiredWidth, safeMenuWidth - 2f * screenMargin));
            left = MathF.Max(screenMargin, MathF.Min(availableRight - width, safeMenuWidth - screenMargin - width));
        }

        var maxAllowedHeight = MathF.Min(
            safeMenuHeight * maxHeightRatio,
            MathF.Max(120f, safeMenuHeight - 2f * screenMargin));
        var top = ClampTop(badgeTop, maxAllowedHeight, safeMenuHeight, screenMargin);

        return new AnnouncementPanelBounds(left, top, width, maxAllowedHeight);
    }

    internal static (float Top, float Height) FitHeight(
        AnnouncementPanelBounds bounds,
        float preferredBadgeTop,
        float naturalContentHeight,
        float menuHeight,
        float screenMargin = ScreenMargin)
    {
        var height = Math.Clamp(naturalContentHeight, 120f, bounds.MaxHeight);
        var top = ClampTop(preferredBadgeTop, height, MathF.Max(menuHeight, 240f), screenMargin);
        return (top, height);
    }

    private static float ClampTop(float preferredTop, float panelHeight, float menuHeight, float screenMargin)
    {
        var maxTop = MathF.Max(screenMargin, menuHeight - screenMargin - panelHeight);
        return Math.Clamp(preferredTop, screenMargin, maxTop);
    }
}
