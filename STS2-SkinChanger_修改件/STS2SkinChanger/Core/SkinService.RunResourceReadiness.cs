using System.Diagnostics;
using System.IO;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal sealed record RunCharacterResourceReadinessResult(
    string CharacterId,
    string GroupId,
    string RawOption,
    string EffectiveOption,
    string? BehaviorProviderId,
    bool BehaviorActive,
    string MountedSource,
    IReadOnlyList<string> MismatchedPaths,
    IReadOnlyList<string> RepairedGroups,
    bool Fallback,
    string FallbackReason,
    string Branch);

partial class SkinService
{
    internal static Func<IReadOnlySet<string>, IReadOnlyDictionary<string, ResourceFile>, int>?
        MountOverlayOverrideForTests;

    internal static Action<string>? RunReadinessDiagnosticSinkForTests;

    internal static Func<string, bool>? ActivateProviderOverrideForTests;

    internal static IReadOnlyList<RunCharacterResourceReadinessResult> EnsureRunCharacterResourcesReady(
        IEnumerable<(string CharacterId, string? ExplicitGroupId)> localCharacters,
        string? runIdentity,
        ulong? localNetId,
        string loadPath,
        IEnumerable<string>? additionalRequiredProviderIds = null)
    {
        var requestedCharacters = localCharacters
            .Where(item => !string.IsNullOrWhiteSpace(item.CharacterId))
            .GroupBy(item => item.CharacterId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        if (requestedCharacters.Length == 0)
        {
            return [];
        }

        lock (Sync)
        {
            var catalog = Catalog;
            if (catalog == null)
            {
                var uninitialized = new List<RunCharacterResourceReadinessResult>(requestedCharacters.Length);
                foreach (var (characterId, explicitGroupId) in requestedCharacters)
                {
                    var groupId = string.IsNullOrWhiteSpace(explicitGroupId)
                        ? characterId.ToLowerInvariant()
                        : explicitGroupId!;
                    var rawOption = Config.GetSelection(groupId);
                    var result = new RunCharacterResourceReadinessResult(
                        characterId,
                        groupId,
                        rawOption,
                        SkinCatalog.BaseOptionId,
                        BehaviorProviderId: null,
                        BehaviorActive: false,
                        MountedSource: "<catalog_uninitialized>",
                        MismatchedPaths: [],
                        RepairedGroups: [],
                        Fallback: true,
                        FallbackReason: "catalog_uninitialized",
                        Branch: "ProviderNotReady");
                    uninitialized.Add(result);
                    EmitReadinessLog(result, runIdentity, localNetId, loadPath);
                }

                return uninitialized;
            }

            var effectiveSelections = GetGlobalVisualSelections();
            var activeRuntimeProviders = GetActiveRuntimeProviders(catalog);
            var groupsToRepair = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var narrowRequiredProviders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var preChecks = new List<(
                string CharacterId,
                string GroupId,
                string RawOption,
                string EffectiveOption,
                string? BehaviorProviderId,
                Dictionary<string, ResourceFile> ExpectedFiles,
                IReadOnlyList<string> MismatchedPaths)>(requestedCharacters.Length);

            foreach (var (characterId, explicitGroupId) in requestedCharacters)
            {
                var group = ResolveCharacterGroupLocked(catalog, characterId, explicitGroupId);
                var groupId = group?.Id ??
                    (string.IsNullOrWhiteSpace(explicitGroupId)
                        ? characterId.ToLowerInvariant()
                        : explicitGroupId!);
                var rawOption = Config.GetSelection(groupId);
                var effectiveOption = NormalizeEffectiveCharacterOption(group, effectiveSelections.GetValueOrDefault(
                    groupId,
                    SkinCatalog.BaseOptionId));
                var behaviorProviderId = ResolveCharacterBehaviorProviderId(catalog, groupId, effectiveOption);
                if (!string.IsNullOrWhiteSpace(behaviorProviderId))
                {
                    narrowRequiredProviders.Add(behaviorProviderId);
                }

                if (catalog.IsRuntimeProviderOption(groupId, effectiveOption) &&
                    catalog.TryGetVisualProviderId(groupId, effectiveOption, out var visualProviderId) &&
                    !string.IsNullOrWhiteSpace(visualProviderId) &&
                    !visualProviderId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
                {
                    narrowRequiredProviders.Add(visualProviderId);
                }

                var expectedFiles = BuildExpectedCharacterGroupFiles(catalog, groupId, effectiveSelections);
                var mismatched = CollectMismatchedMountedPathsLocked(expectedFiles, effectiveOption);
                if (mismatched.Count > 0)
                {
                    groupsToRepair.Add(groupId);
                }

                preChecks.Add((
                    characterId,
                    groupId,
                    rawOption,
                    effectiveOption,
                    behaviorProviderId,
                    expectedFiles,
                    mismatched));
            }

            if (localNetId.HasValue && additionalRequiredProviderIds != null)
            {
                foreach (var providerId in additionalRequiredProviderIds)
                {
                    if (string.IsNullOrWhiteSpace(providerId) ||
                        providerId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    narrowRequiredProviders.Add(providerId);
                    var behaviorId = ManagedSkinModLoader.ResolveBehaviorProviderId(providerId);
                    if (!string.IsNullOrWhiteSpace(behaviorId))
                    {
                        narrowRequiredProviders.Add(behaviorId);
                    }
                }
            }

            var isSingleplayerLoad = !localNetId.HasValue;
            var allLocalBehaviorsReady = preChecks.All(check =>
                string.IsNullOrWhiteSpace(check.BehaviorProviderId) ||
                ManagedSkinModLoader.IsBehaviorActiveFor(check.BehaviorProviderId));

            var repairedGroupsList = new List<string>();
            var activatedAnyProvider = false;
            if (!isSingleplayerLoad || groupsToRepair.Count > 0 || !allLocalBehaviorsReady)
            {
                if (groupsToRepair.Count > 0)
                {
                    try
                    {
                        if (MountOverlayOverrideForTests is { } testMount)
                        {
                            var testFiles = catalog.BuildOverlay(effectiveSelections, groupsToRepair);
                            var count = testMount(groupsToRepair, testFiles);
                            if (count >= 0)
                            {
                                foreach (var pair in testFiles)
                                {
                                    MountedOverlayOwners[pair.Key] =
                                        new OverlayOwner(pair.Value.ArchivePath, pair.Value.Path);
                                }
                            }
                        }
                        else
                        {
                            MountOverlay(groupsToRepair, skipBlockedProviders: true);
                        }

                        repairedGroupsList.AddRange(groupsToRepair.OrderBy(id => id, StringComparer.OrdinalIgnoreCase));
                    }
                    catch (Exception exception)
                    {
                        ModLog.Warn(
                            $"读档/入局前精确补挂角色分组失败（{string.Join(",", groupsToRepair)}）：" +
                            exception.GetBaseException().Message);
                    }
                }

                // Narrow synchronous readiness strictly to first-room run-character providers (local +
                // multiplayer teammate characters) via the existing single-provider activation boundary
                // so unrelated monster/ancient/card/event packs stay on DeferredProviderActivator.
                foreach (var providerId in narrowRequiredProviders)
                {
                    if (!activeRuntimeProviders.Contains(providerId) ||
                        SkippedRuntimeProviders.ContainsKey(providerId) ||
                        ManagedSkinModLoader.IsBehaviorActiveFor(providerId))
                    {
                        continue;
                    }

                    try
                    {
                        var activated = ActivateProviderOverrideForTests != null
                            ? ActivateProviderOverrideForTests(providerId)
                            : TryActivateDeferredProvider(providerId);
                        activatedAnyProvider |= activated;
                    }
                    catch (Exception exception)
                    {
                        ModLog.Warn($"读档/入局前同步激活角色提供者 {providerId} 失败：{exception.GetBaseException().Message}");
                    }
                }
            }
            if (groupsToRepair.Count == 0 && activatedAnyProvider && MountOverlayOverrideForTests == null)
            {
                try
                {
                    var checkedPaths = preChecks
                        .SelectMany(check => check.ExpectedFiles.Keys)
                        .Distinct(StringComparer.OrdinalIgnoreCase);
                    RefreshCachedCreatureVisualScenes(checkedPaths);
                }
                catch (Exception exception)
                {
                    ModLog.Warn(
                        "读档/入局前刷新已缓存外观场景失败：" +
                        exception.GetBaseException().Message);
                }
            }

            var results = new List<RunCharacterResourceReadinessResult>(preChecks.Count);
            foreach (var check in preChecks)
            {
                var remainingMismatches = CollectMismatchedMountedPathsLocked(
                    check.ExpectedFiles,
                    check.EffectiveOption);
                var reportedMismatches = remainingMismatches.Count > 0
                    ? remainingMismatches
                    : check.MismatchedPaths;
                var behaviorActive = string.IsNullOrWhiteSpace(check.BehaviorProviderId) ||
                                     ManagedSkinModLoader.IsBehaviorActiveFor(check.BehaviorProviderId);
                var mountedSource = DescribeMountedSceneSourceLocked(
                    check.ExpectedFiles,
                    check.EffectiveOption,
                    check.BehaviorProviderId);
                var (branch, fallback, fallbackReason) = ClassifyReadinessOutcome(
                    check.RawOption,
                    check.EffectiveOption,
                    check.BehaviorProviderId,
                    behaviorActive,
                    remainingMismatches);

                var result = new RunCharacterResourceReadinessResult(
                    check.CharacterId,
                    check.GroupId,
                    check.RawOption,
                    check.EffectiveOption,
                    check.BehaviorProviderId,
                    behaviorActive,
                    mountedSource,
                    reportedMismatches,
                    repairedGroupsList,
                    fallback,
                    fallbackReason,
                    branch);
                results.Add(result);
                EmitReadinessLog(result, runIdentity, localNetId, loadPath);
            }

            return results;
        }
    }

    internal static string DescribeMountedSceneSourceForGroup(string characterId, string? explicitGroupId = null)
    {
        lock (Sync)
        {
            var catalog = Catalog;
            if (catalog == null)
            {
                return "<catalog_uninitialized>";
            }

            var group = ResolveCharacterGroupLocked(catalog, characterId, explicitGroupId);
            var groupId = group?.Id ??
                (string.IsNullOrWhiteSpace(explicitGroupId)
                    ? characterId.ToLowerInvariant()
                    : explicitGroupId!);
            var effectiveSelections = GetVisualSelections();
            var effectiveOption = NormalizeEffectiveCharacterOption(
                group,
                effectiveSelections.GetValueOrDefault(groupId, SkinCatalog.BaseOptionId));
            var behaviorProviderId = ResolveCharacterBehaviorProviderId(catalog, groupId, effectiveOption);
            var expectedFiles = BuildExpectedCharacterGroupFiles(catalog, groupId, effectiveSelections);
            return DescribeMountedSceneSourceLocked(expectedFiles, effectiveOption, behaviorProviderId);
        }
    }

    private static SkinGroup? ResolveCharacterGroupLocked(
        SkinCatalog catalog,
        string characterId,
        string? explicitGroupId)
    {
        if (!string.IsNullOrWhiteSpace(explicitGroupId))
        {
            var byExplicit = catalog.Groups.FirstOrDefault(group =>
                group.Id.Equals(explicitGroupId, StringComparison.OrdinalIgnoreCase));
            if (byExplicit != null)
            {
                return byExplicit;
            }
        }

        if (Ui.ContextualSkinControls.FindGroup(characterId, null) is { } resolved)
        {
            return resolved;
        }

        return catalog.Groups.FirstOrDefault(group =>
            group.Id.Equals(characterId, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeEffectiveCharacterOption(SkinGroup? group, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) ||
            candidate.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return SkinCatalog.BaseOptionId;
        }

        if (group == null)
        {
            return candidate;
        }

        var matched = group.Options.FirstOrDefault(option =>
            option.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        return matched != null ? matched.Id : SkinCatalog.BaseOptionId;
    }

    private static string? ResolveCharacterBehaviorProviderId(
        SkinCatalog catalog,
        string groupId,
        string effectiveOption)
    {
        if (effectiveOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
            catalog.GetModCharacterSkin(groupId, effectiveOption) != null)
        {
            return null;
        }

        if (!catalog.IsRuntimeProviderOption(groupId, effectiveOption) ||
            !catalog.TryGetVisualProviderId(groupId, effectiveOption, out var rawProviderId) ||
            string.IsNullOrWhiteSpace(rawProviderId) ||
            rawProviderId.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return ManagedSkinModLoader.ResolveBehaviorProviderId(rawProviderId);
    }

    private static Dictionary<string, ResourceFile> BuildExpectedCharacterGroupFiles(
        SkinCatalog catalog,
        string groupId,
        IReadOnlyDictionary<string, string> selections)
    {
        var onlyGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { groupId };
        var built = catalog.BuildOverlay(selections, onlyGroups);
        var result = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in built)
        {
            if (pair.Key.StartsWith("res://localization/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result[pair.Key] = pair.Value;
        }

        return result;
    }

    private static List<string> CollectMismatchedMountedPathsLocked(
        IReadOnlyDictionary<string, ResourceFile> expectedFiles,
        string effectiveOption)
    {
        var isBaseSelection = effectiveOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase);
        var mismatched = new List<string>();
        foreach (var pair in expectedFiles)
        {
            if (!MountedOverlayOwners.TryGetValue(pair.Key, out var owner))
            {
                if (!isBaseSelection)
                {
                    mismatched.Add(pair.Key);
                }

                continue;
            }

            if (!owner.Matches(pair.Value))
            {
                mismatched.Add(pair.Key);
            }
        }

        mismatched.Sort(StringComparer.OrdinalIgnoreCase);
        return mismatched;
    }

    private static string DescribeMountedSceneSourceLocked(
        IReadOnlyDictionary<string, ResourceFile> expectedFiles,
        string effectiveOption,
        string? behaviorProviderId)
    {
        var prioritizedPaths = expectedFiles.Keys
            .OrderByDescending(path => path.Contains("/creature_visuals/", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(path => path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                                       path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);

        var sources = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in prioritizedPaths)
        {
            if (!MountedOverlayOwners.TryGetValue(path, out var owner) ||
                string.IsNullOrWhiteSpace(owner.ArchivePath))
            {
                continue;
            }

            var label = FormatArchiveSourceLabel(owner.ArchivePath);
            if (seen.Add(label))
            {
                sources.Add(label);
                if (sources.Count >= 4)
                {
                    break;
                }
            }
        }

        if (sources.Count > 0)
        {
            return string.Join(",", sources);
        }

        if (!string.IsNullOrWhiteSpace(behaviorProviderId))
        {
            return $"provider:{behaviorProviderId}";
        }

        return effectiveOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase)
            ? "<vanilla_base>"
            : "<untracked>";
    }

    private static string FormatArchiveSourceLabel(string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
        {
            return "<empty>";
        }

        if (archivePath.StartsWith("<", StringComparison.Ordinal))
        {
            return archivePath;
        }

        return Path.GetFileName(archivePath);
    }

    private static (string Branch, bool Fallback, string FallbackReason) ClassifyReadinessOutcome(
        string rawOption,
        string effectiveOption,
        string? behaviorProviderId,
        bool behaviorActive,
        IReadOnlyList<string> remainingMismatches)
    {
        if (effectiveOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
            !rawOption.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return ("SelectionVanilla", true, "effective_selection_vanilla");
        }

        if (!string.IsNullOrWhiteSpace(behaviorProviderId) && !behaviorActive)
        {
            var reason = SkippedRuntimeProviders.ContainsKey(behaviorProviderId)
                ? "provider_skipped"
                : "provider_not_active";
            return ("ProviderNotReady", true, reason);
        }

        if (remainingMismatches.Count > 0)
        {
            return ("MountedOwnerMismatch", true, "mounted_owner_mismatch");
        }

        return ("Ready", false, "none");
    }

    private static void EmitReadinessLog(
        RunCharacterResourceReadinessResult result,
        string? runIdentity,
        ulong? localNetId,
        string loadPath)
    {
        var pid = System.Environment.ProcessId;
        var netIdText = localNetId?.ToString() ?? "-";
        var runSummary = MultiplayerSkinSync.FormatRunIdentitySummaryForDiagnostics(runIdentity);
        var mismatches = result.MismatchedPaths.Count == 0
            ? "none"
            : string.Join(",", result.MismatchedPaths.Take(6));
        var repaired = result.RepairedGroups.Count == 0
            ? "none"
            : string.Join(",", result.RepairedGroups);
        var line =
            $"[读档资源就绪] pid={pid} localNetId={netIdText} character={result.CharacterId} " +
            $"group={result.GroupId} runId={runSummary} loadPath={loadPath} " +
            $"rawOption={result.RawOption} effectiveOption={result.EffectiveOption} " +
            $"behaviorProvider={result.BehaviorProviderId ?? "<none>"} " +
            $"behaviorActive={result.BehaviorActive} mountedSource={result.MountedSource} " +
            $"mismatchedPaths={mismatches} repairedGroups={repaired} " +
            $"fallback={result.Fallback} fallbackReason={result.FallbackReason} branch={result.Branch}";

        RunReadinessDiagnosticSinkForTests?.Invoke(line);
        if (result.Fallback)
        {
            ModLog.Warn(line);
        }
        else
        {
            ModLog.Info(line);
        }
    }
}
