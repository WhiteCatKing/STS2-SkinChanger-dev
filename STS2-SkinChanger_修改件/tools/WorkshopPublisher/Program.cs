using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Steamworks;

bool validateOnly = args.Length == 2 && args[1] == "--validate-only";
bool verifyPreviews = args.Length == 2 && args[1] == "--verify-previews";
if (args.Length != 1 && !validateOnly && !verifyPreviews)
{
    Console.Error.WriteLine("Usage: WorkshopPublisher <config.json> [--validate-only|--verify-previews]");
    return 2;
}

var configPath = Path.GetFullPath(args[0]);
var jsonOptions = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};
var config = JsonSerializer.Deserialize<WorkshopConfig>(
    File.ReadAllText(configPath), jsonOptions)
    ?? throw new InvalidDataException("Workshop config is empty.");

var configDir = Path.GetDirectoryName(configPath)!;
var contentFolder = Path.GetFullPath(Path.Combine(configDir, config.ContentFolder));
var previewFile = Path.GetFullPath(Path.Combine(configDir, config.PreviewFile));
var additionalPreviewFiles = (config.PreviewFiles ?? [])
    .Select(path => Path.GetFullPath(Path.Combine(configDir, path)))
    .ToArray();

if (!Directory.Exists(contentFolder))
    throw new DirectoryNotFoundException(contentFolder);
var contentManifestPath = Path.Combine(contentFolder, "SkinChanger.json");
if (!File.Exists(contentManifestPath))
    throw new FileNotFoundException(
        "Workshop content manifest not found.",
        contentManifestPath);
using (var contentManifest = JsonDocument.Parse(File.ReadAllText(contentManifestPath)))
{
    if (!contentManifest.RootElement.TryGetProperty("version", out var contentVersionElement) ||
        contentVersionElement.ValueKind != JsonValueKind.String)
    {
        throw new InvalidDataException(
            $"Workshop content manifest has no string version: {contentManifestPath}");
    }

    var contentVersion = contentVersionElement.GetString();
    if (!string.Equals(contentVersion, config.Version, StringComparison.Ordinal))
    {
        throw new InvalidDataException(
            $"Workshop page version {config.Version} does not match content manifest " +
            $"version {contentVersion}: {contentManifestPath}");
    }
}
var contentDllPath = Path.Combine(contentFolder, "Gurio.SkinChanger.dll");
if (!File.Exists(contentDllPath))
    throw new FileNotFoundException("Workshop content DLL not found.", contentDllPath);
Console.WriteLine(
    $"Verified workshop package version {config.Version}; DLL SHA256=" +
    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(contentDllPath))));
if (!File.Exists(previewFile))
    throw new FileNotFoundException("Workshop preview image not found.", previewFile);
if (new FileInfo(previewFile).Length >= 1_000_000)
    throw new InvalidDataException(
        $"Workshop primary preview image must be under 1 MB: {previewFile}");
foreach (var additionalPreviewFile in additionalPreviewFiles)
{
    if (!File.Exists(additionalPreviewFile))
        throw new FileNotFoundException(
            "Workshop additional preview image not found.",
            additionalPreviewFile);
    if (new FileInfo(additionalPreviewFile).Length >= 1_000_000)
        throw new InvalidDataException(
            $"Workshop additional preview image must be under 1 MB: {additionalPreviewFile}");
}

List<WorkshopLocalization> localizations = [];
if (!string.IsNullOrWhiteSpace(config.LocalizationsFile))
{
    var localizationsPath = Path.GetFullPath(
        Path.Combine(configDir, config.LocalizationsFile));
    localizations = JsonSerializer.Deserialize<List<WorkshopLocalization>>(
        File.ReadAllText(localizationsPath), jsonOptions)
        ?? throw new InvalidDataException("Workshop localizations are empty.");
}

// Validate every generated description before making the first Steam update so a
// malformed localization cannot leave the Workshop item only partly updated.
ValidatePublicText("title", config.Title);
ValidatePublicText("changeNote", config.ChangeNote);
ValidateWorkshopDescription(
    "english",
    ComposeDescription(
        config.Description,
        config.StatementHeading,
        config.Limitations,
        config.Version,
        JoinFeatureUpdates(
            config.FeatureUpdate,
            config.CardPriorityUpdate,
            config.MultiplayerUpdate)));
foreach (var localization in localizations)
{
    ValidatePublicText($"{localization.Language} title", localization.Title);
    ValidateWorkshopDescription(
        localization.Language,
        ComposeDescription(
            localization.Description,
            localization.StatementHeading,
            localization.Limitations,
            localization.Version,
            JoinFeatureUpdates(
                localization.FeatureUpdate,
                localization.CardPriorityUpdate,
                localization.MultiplayerUpdate)));
}

var announcementFolder = Path.GetFullPath(Path.Combine(configDir, "..", "STS2SkinChanger", "Announcements"));
if (Directory.Exists(announcementFolder))
{
    foreach (var path in Directory.EnumerateFiles(announcementFolder, "announcement.*.md"))
        ValidatePublicText(Path.GetFileName(path), File.ReadAllText(path));
}

if (validateOnly)
{
    Console.WriteLine($"Validated {localizations.Count + 1} Workshop languages and change notes. No upload.");
    return 0;
}

Environment.SetEnvironmentVariable("SteamAppId", config.AppId.ToString());
Environment.SetEnvironmentVariable("SteamGameId", config.AppId.ToString());

if (!SteamAPI.Init())
{
    Console.Error.WriteLine("SteamAPI.Init failed. Make sure Steam is running and the account owns the game.");
    return 3;
}

try
{
    if (!SteamUser.BLoggedOn())
    {
        Console.Error.WriteLine("Steam is not logged on.");
        return 4;
    }

    if (verifyPreviews)
    {
        if (config.PublishedFileId == 0)
            throw new InvalidDataException("Cannot verify previews before publication.");
        var (count, matches) = InspectPreviews(new PublishedFileId_t(config.PublishedFileId), additionalPreviewFiles);
        Console.WriteLine($"Preview files matching by position and SHA-1: {matches.Count}/{additionalPreviewFiles.Length}, Steam slots: {count}. No upload.");
        return count == additionalPreviewFiles.Length && matches.Count == count ? 0 : 5;
    }

    var appId = new AppId_t(config.AppId);
    PublishedFileId_t publishedFileId;
    if (config.PublishedFileId == 0)
    {
        publishedFileId = CreateItem(appId);
        config.PublishedFileId = publishedFileId.m_PublishedFileId;
        File.WriteAllText(
            configPath,
            JsonSerializer.Serialize(config, jsonOptions) + Environment.NewLine,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"Saved the new workshop item ID to {configPath}");
    }
    else
    {
        publishedFileId = new PublishedFileId_t(config.PublishedFileId);
    }

    Console.WriteLine($"Publishing workshop item {publishedFileId.m_PublishedFileId}...");
    var update = SteamUGC.StartItemUpdate(appId, publishedFileId);
    Require(SteamUGC.SetItemTitle(update, config.Title), "SetItemTitle");
    Require(
        SteamUGC.SetItemDescription(
            update,
            ComposeDescription(
                config.Description,
                config.StatementHeading,
                config.Limitations,
                config.Version,
                JoinFeatureUpdates(
                    config.FeatureUpdate,
                    config.CardPriorityUpdate,
                    config.MultiplayerUpdate))),
        "SetItemDescription");
    Require(SteamUGC.SetItemVisibility(update, config.Visibility), "SetItemVisibility");
    Require(SteamUGC.SetItemContent(update, contentFolder), "SetItemContent");
    Require(SteamUGC.SetItemPreview(update, previewFile), "SetItemPreview");
    SyncAdditionalPreviews(update, publishedFileId, additionalPreviewFiles);

    var result = WaitForCallResult<SubmitItemUpdateResult_t>(
        SteamUGC.SubmitItemUpdate(update, config.ChangeNote));
    if (result.m_eResult != EResult.k_EResultOK)
        throw new InvalidOperationException($"SubmitItemUpdate failed: {result.m_eResult}");

    foreach (var localization in localizations)
        PublishLocalization(appId, publishedFileId, localization);

    VerifyPublishedLocalization(
        publishedFileId,
        "english",
        config.Title,
        ComposeDescription(
            config.Description,
            config.StatementHeading,
            config.Limitations,
            config.Version,
            JoinFeatureUpdates(
                config.FeatureUpdate,
                config.CardPriorityUpdate,
                config.MultiplayerUpdate)));
    foreach (var localization in localizations)
    {
        VerifyPublishedLocalization(
            publishedFileId,
            localization.Language,
            localization.Title,
            ComposeDescription(
                localization.Description,
                localization.StatementHeading,
                localization.Limitations,
                localization.Version,
                JoinFeatureUpdates(
                    localization.FeatureUpdate,
                    localization.CardPriorityUpdate,
                    localization.MultiplayerUpdate)));
    }

    Console.WriteLine($"PUBLISHED_FILE_ID={publishedFileId.m_PublishedFileId}");
    Console.WriteLine($"LEGAL_AGREEMENT_REQUIRED={result.m_bUserNeedsToAcceptWorkshopLegalAgreement}");
}
finally
{
    SteamAPI.Shutdown();
}

return 0;

static PublishedFileId_t CreateItem(AppId_t appId)
{
    Console.WriteLine("Creating a new workshop item...");
    var result = WaitForCallResult<CreateItemResult_t>(
        SteamUGC.CreateItem(appId, EWorkshopFileType.k_EWorkshopFileTypeCommunity));
    if (result.m_eResult != EResult.k_EResultOK)
        throw new InvalidOperationException($"CreateItem failed: {result.m_eResult}");

    Console.WriteLine($"CREATED_FILE_ID={result.m_nPublishedFileId.m_PublishedFileId}");
    Console.WriteLine($"LEGAL_AGREEMENT_REQUIRED={result.m_bUserNeedsToAcceptWorkshopLegalAgreement}");
    return result.m_nPublishedFileId;
}

static void SyncAdditionalPreviews(
    UGCUpdateHandle_t update,
    PublishedFileId_t publishedFileId,
    IReadOnlyList<string> previewFiles)
{
    var (existingCount, unchanged) = InspectPreviews(publishedFileId, previewFiles);
    var sharedCount = Math.Min(existingCount, (uint)previewFiles.Count);
    for (uint index = 0; index < sharedCount; index++)
    {
        if (unchanged.Contains(index))
            continue;
        Require(
            SteamUGC.UpdateItemPreviewFile(update, index, previewFiles[(int)index]),
            $"UpdateItemPreviewFile({index})");
    }

    for (var index = (int)sharedCount; index < previewFiles.Count; index++)
    {
        Require(
            SteamUGC.AddItemPreviewFile(
                update,
                previewFiles[index],
                EItemPreviewType.k_EItemPreviewType_Image),
            $"AddItemPreviewFile({index})");
    }

    for (var index = existingCount; index > previewFiles.Count; index--)
    {
        Require(
            SteamUGC.RemoveItemPreview(update, index - 1),
            $"RemoveItemPreview({index - 1})");
    }

    Console.WriteLine(
        $"Processed {previewFiles.Count} preview image(s), kept {unchanged.Count} unchanged." +
        (existingCount == previewFiles.Count ? string.Empty : $" Previous count: {existingCount}."));
}

static (uint Count, HashSet<uint> Unchanged) InspectPreviews(
    PublishedFileId_t publishedFileId, IReadOnlyList<string> previewFiles)
{
    var query = SteamUGC.CreateQueryUGCDetailsRequest([publishedFileId], 1);
    if (query == UGCQueryHandle_t.Invalid)
        throw new InvalidOperationException("CreateQueryUGCDetailsRequest failed.");

    try
    {
        Require(
            SteamUGC.SetReturnAdditionalPreviews(query, true),
            "SetReturnAdditionalPreviews");
        Require(SteamUGC.SetAllowCachedResponse(query, 0), "SetAllowCachedResponse");
        var result = WaitForCallResult<SteamUGCQueryCompleted_t>(
            SteamUGC.SendQueryUGCRequest(query));
        if (result.m_eResult != EResult.k_EResultOK || result.m_unNumResultsReturned == 0)
            throw new InvalidOperationException(
                $"Workshop preview query failed: {result.m_eResult}");

        uint count = SteamUGC.GetQueryUGCNumAdditionalPreviews(query, 0);
        var unchanged = new HashSet<uint>();
        for (uint index = 0; index < count && index < previewFiles.Count; index++)
        {
            Require(SteamUGC.GetQueryUGCAdditionalPreview(query, 0, index,
                out var url, 4096, out _, 512, out var type), $"Read preview {index}");
            // Steam image URLs carry the content hash. Replacing identical images can
            // leave the Workshop with filenames but no retrievable image URLs.
            if (type != EItemPreviewType.k_EItemPreviewType_Image ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                continue;
            var hash = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(previewFiles[(int)index])));
            if (uri.AbsolutePath.TrimEnd('/').EndsWith("/" + hash, StringComparison.OrdinalIgnoreCase))
                unchanged.Add(index);
        }
        return (count, unchanged);
    }
    finally
    {
        SteamUGC.ReleaseQueryUGCRequest(query);
    }
}

static void PublishLocalization(
    AppId_t appId,
    PublishedFileId_t publishedFileId,
    WorkshopLocalization localization)
{
    Console.WriteLine($"Publishing localization: {localization.Language}");
    var update = SteamUGC.StartItemUpdate(appId, publishedFileId);
    Require(
        SteamUGC.SetItemUpdateLanguage(update, localization.Language),
        $"SetItemUpdateLanguage({localization.Language})");
    Require(
        SteamUGC.SetItemTitle(update, localization.Title),
        $"SetItemTitle({localization.Language})");
    Require(
        SteamUGC.SetItemDescription(
            update,
            ComposeDescription(
                localization.Description,
                localization.StatementHeading,
                localization.Limitations,
                localization.Version,
                JoinFeatureUpdates(
                    localization.FeatureUpdate,
                    localization.CardPriorityUpdate,
                    localization.MultiplayerUpdate))),
        $"SetItemDescription({localization.Language})");

    var result = WaitForCallResult<SubmitItemUpdateResult_t>(
        SteamUGC.SubmitItemUpdate(update, string.Empty));
    if (result.m_eResult != EResult.k_EResultOK)
        throw new InvalidOperationException(
            $"Localization update failed for {localization.Language}: {result.m_eResult}");
}

static void VerifyPublishedLocalization(
    PublishedFileId_t publishedFileId,
    string language,
    string expectedTitle,
    string expectedDescription)
{
    const int attempts = 12;
    string actualTitle = string.Empty;
    string actualDescription = string.Empty;

    for (var attempt = 1; attempt <= attempts; attempt++)
    {
        var query = SteamUGC.CreateQueryUGCDetailsRequest([publishedFileId], 1);
        if (query == UGCQueryHandle_t.Invalid)
            throw new InvalidOperationException("CreateQueryUGCDetailsRequest failed.");

        try
        {
            Require(SteamUGC.SetLanguage(query, language), $"SetLanguage({language})");
            Require(
                SteamUGC.SetReturnLongDescription(query, true),
                $"SetReturnLongDescription({language})");
            Require(
                SteamUGC.SetAllowCachedResponse(query, 0),
                $"SetAllowCachedResponse({language})");

            var result = WaitForCallResult<SteamUGCQueryCompleted_t>(
                SteamUGC.SendQueryUGCRequest(query));
            if (result.m_eResult != EResult.k_EResultOK || result.m_unNumResultsReturned == 0)
                throw new InvalidOperationException(
                    $"Workshop localization query failed for {language}: {result.m_eResult}");
            if (!SteamUGC.GetQueryUGCResult(query, 0, out var details))
                throw new InvalidOperationException(
                    $"GetQueryUGCResult failed for {language}.");

            actualTitle = details.m_rgchTitle;
            actualDescription = details.m_rgchDescription;
        }
        finally
        {
            SteamUGC.ReleaseQueryUGCRequest(query);
        }

        if (actualTitle == expectedTitle
            && NormalizeWorkshopText(actualDescription)
                == NormalizeWorkshopText(expectedDescription))
        {
            Console.WriteLine($"Verified localization: {language}");
            return;
        }

        if (attempt < attempts)
            Thread.Sleep(500);
    }

    throw new InvalidOperationException(
        $"Workshop localization verification failed for {language}. "
        + $"Expected title '{expectedTitle}', received '{actualTitle}'. "
        + $"Expected description length {expectedDescription.Length}, "
        + $"received {actualDescription.Length}.");
}

static string NormalizeWorkshopText(string value) =>
    value.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

// Only scan player-facing copy. Steam IDs in configuration and links in author docs are intentional.
static void ValidatePublicText(string field, string text)
{
    const string linkOrId =
        @"[a-z][a-z0-9+.-]*://|www\.|\[/?url\b|\[img\]|(?<![\w@.-])(?:[a-z0-9-]+\.)+(?:com|cn|org|net|io|gg|dev|me|co|tv|app|ru|xyz|cc)\b|[0-9]{9,}";
    if (Regex.IsMatch(text, linkOrId, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        throw new InvalidDataException(
            $"Workshop {field} contains a link or long numeric ID. Use the mod's display name instead.");
}

static void ValidateWorkshopDescription(string language, string description)
{
    ValidatePublicText($"{language} description", description);
    var utf8Bytes = Encoding.UTF8.GetByteCount(description);
    if (utf8Bytes >= Constants.k_cchPublishedDocumentDescriptionMax)
    {
        throw new InvalidDataException(
            $"Workshop description for {language} is {utf8Bytes} UTF-8 bytes; "
            + $"Steam allows at most {Constants.k_cchPublishedDocumentDescriptionMax - 1}.");
    }
}

static T WaitForCallResult<T>(SteamAPICall_t call) where T : struct
{
    if (call == SteamAPICall_t.Invalid)
        throw new InvalidOperationException($"Steam returned an invalid API call for {typeof(T).Name}.");

    T value = default;
    bool finished = false;
    bool ioFailure = false;
    using var result = CallResult<T>.Create((data, failure) =>
    {
        value = data;
        ioFailure = failure;
        finished = true;
    });
    result.Set(call);

    var deadline = DateTime.UtcNow.AddMinutes(10);
    while (!finished && DateTime.UtcNow < deadline)
    {
        SteamAPI.RunCallbacks();
        Thread.Sleep(50);
    }

    if (!finished)
        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    if (ioFailure)
        throw new IOException($"Steam I/O failure while waiting for {typeof(T).Name}.");
    return value;
}

static string ComposeDescription(
    string description,
    string? statementHeading,
    string? limitations,
    string? version,
    string? featureUpdate)
{
    var composed = description.TrimEnd();
    if (!string.IsNullOrWhiteSpace(version))
    {
        var versionPattern = new Regex(
            @"(?m)^\d+\.\d+\.\d+$",
            RegexOptions.CultureInvariant);
        if (versionPattern.Matches(composed).Count != 1)
            throw new InvalidDataException(
                "The Workshop description must contain exactly one standalone semantic version line.");

        composed = versionPattern.Replace(composed, version.Trim(), 1);
    }

    if (!string.IsNullOrWhiteSpace(featureUpdate))
    {
        const string sectionMarker = "\n\n[h2]";
        var firstSection = composed.IndexOf(sectionMarker, StringComparison.Ordinal);
        var insertionPoint = firstSection < 0
            ? -1
            : composed.IndexOf(
                sectionMarker,
                firstSection + sectionMarker.Length,
                StringComparison.Ordinal);
        if (insertionPoint < 0)
        {
            insertionPoint = !string.IsNullOrWhiteSpace(statementHeading)
                ? composed.LastIndexOf("\n\n", StringComparison.Ordinal)
                : composed.Length;
        }

        if (insertionPoint < 0)
            throw new InvalidDataException(
                "Could not find a safe insertion point for the Workshop feature description.");

        composed = composed[..insertionPoint]
            + "\n\n"
            + featureUpdate.Trim()
            + composed[insertionPoint..];
    }

    if (!string.IsNullOrWhiteSpace(statementHeading))
    {
        var statementStart = composed.LastIndexOf("\n\n", StringComparison.Ordinal);
        if (statementStart < 0)
            throw new InvalidDataException(
                "A statement heading requires the statement to be the final description paragraph.");

        composed = composed[..statementStart]
            + $"\n\n[h2]{statementHeading.Trim()}[/h2]\n"
            + composed[(statementStart + 2)..];
    }

    return string.IsNullOrWhiteSpace(limitations)
        ? composed
        : composed + "\n\n" + limitations.Trim();
}

static string? JoinFeatureUpdates(params string?[] sections)
{
    var populated = sections
        .Where(section => !string.IsNullOrWhiteSpace(section))
        .Select(section => section!.Trim())
        .ToArray();
    return populated.Length == 0 ? null : string.Join("\n\n", populated);
}

static void Require(bool success, string operation)
{
    if (!success)
        throw new InvalidOperationException($"{operation} failed.");
}

internal sealed class WorkshopConfig
{
    public uint AppId { get; init; }
    public ulong PublishedFileId { get; set; }
    public required string Title { get; init; }
    public string? StatementHeading { get; init; }
    public required string Description { get; init; }
    public string? Limitations { get; init; }
    public string? Version { get; init; }
    public string? FeatureUpdate { get; init; }
    public string? CardPriorityUpdate { get; init; }
    public string? MultiplayerUpdate { get; init; }
    public ERemoteStoragePublishedFileVisibility Visibility { get; init; }
    public required string ContentFolder { get; init; }
    public required string PreviewFile { get; init; }
    public IReadOnlyList<string>? PreviewFiles { get; init; }
    public required string ChangeNote { get; init; }
    public string? LocalizationsFile { get; init; }
}

internal sealed class WorkshopLocalization
{
    public required string Language { get; init; }
    public required string Title { get; init; }
    public string? StatementHeading { get; init; }
    public required string Description { get; init; }
    public string? Limitations { get; init; }
    public string? Version { get; init; }
    public string? FeatureUpdate { get; init; }
    public string? CardPriorityUpdate { get; init; }
    public string? MultiplayerUpdate { get; init; }
}
