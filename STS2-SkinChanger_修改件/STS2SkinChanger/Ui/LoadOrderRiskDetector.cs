using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;

namespace STS2SkinChanger.Ui.LoadOrderWarning;

[Flags]
internal enum LoadOrderRiskReasons
{
    None = 0,
    CardPatch = 1,
    SharedGameAsset = 2
}

internal sealed record DangerousLoadOrderProvider(
    Mod Mod,
    string DisplayName,
    LoadOrderRiskReasons Reasons);

internal enum LoadOrderPromptKind
{
    None,
    FirstInstallAutoMoved,
    OrderChoice,
    ManualWithExternalManager,
    AutoMoveFailedManual
}

internal sealed record LoadOrderPromptPlan(
    LoadOrderPromptKind Kind,
    ModText? MessageKey,
    int ProviderCount,
    IReadOnlyList<Mod> ProvidersAboveSelf,
    bool ShowRestartButton,
    bool ShouldAutoMove,
    bool SaveSnapshotOnSchedule,
    string? FailureDetail = null);

internal static class LoadOrderRiskDetector
{
    internal const string ExternalLoadOrderManagerId = "LoadOrderManager";

    internal static bool IsExternalLoadOrderManagerLoaded(IEnumerable<Mod> mods) =>
        mods.Any(mod =>
            mod.state == ModLoadState.Loaded &&
            string.Equals(mod.manifest?.id, ExternalLoadOrderManagerId, StringComparison.OrdinalIgnoreCase));

    internal static IReadOnlyList<DangerousLoadOrderProvider> DetectDangerousProviders(
        IEnumerable<Mod> providersBeforeSelf,
        SkinCatalog? catalog)
    {
        var providers = providersBeforeSelf.ToArray();
        if (providers.Length == 0)
        {
            return [];
        }

        var patchedMethods = CaptureAllPatchedMethods();
        var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
        var results = new List<DangerousLoadOrderProvider>();
        foreach (var mod in providers)
        {
            var reasons = LoadOrderRiskReasons.None;
            var modId = mod.manifest?.id;
            var assemblies = ResolveLoadedModAssemblies(mod, loadedAssemblies);
            if (HasCardPatchRiskForAssemblies(assemblies, modId, patchedMethods))
            {
                reasons |= LoadOrderRiskReasons.CardPatch;
            }

            if (HasSharedGameAssetRisk(mod, catalog))
            {
                reasons |= LoadOrderRiskReasons.SharedGameAsset;
            }

            if (reasons != LoadOrderRiskReasons.None)
            {
                results.Add(new DangerousLoadOrderProvider(
                    mod,
                    GetDisplayName(mod),
                    reasons));
            }
        }

        return results;
    }

    internal static bool HasCardPatchRisk(
        Assembly? modAssembly,
        string? modId,
        IEnumerable<(MethodBase Target, Patches? PatchInfo)> patchedMethods) =>
        HasCardPatchRiskForAssemblies(
            modAssembly == null ? [] : [modAssembly],
            modId,
            patchedMethods);

    internal static bool HasCardPatchRiskForAssemblies(
        IReadOnlyList<Assembly> modAssemblies,
        string? modId,
        IEnumerable<(MethodBase Target, Patches? PatchInfo)> patchedMethods)
    {
        if (modAssemblies.Count == 0 && string.IsNullOrWhiteSpace(modId))
        {
            return false;
        }

        foreach (var (target, patchInfo) in patchedMethods)
        {
            if (patchInfo == null || !IsRiskyCardPatchTarget(target))
            {
                continue;
            }

            foreach (var patch in EnumeratePatches(patchInfo))
            {
                if (PatchBelongsToMod(patch, modAssemblies, modId))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool IsRiskyCardPatchTarget(MethodBase target)
    {
        var declaringType = target.DeclaringType;
        if (declaringType == null)
        {
            return false;
        }

        if (typeof(NCard).IsAssignableFrom(declaringType))
        {
            return target.Name is "_EnterTree"
                or "_Ready"
                or "UpdateVisuals"
                or "Reload"
                or "UpdateVisualsFromModel";
        }

        if (typeof(CardModel).IsAssignableFrom(declaringType))
        {
            return target.Name is "get_PortraitPath"
                or "get_Portrait"
                or "get_BetaPortraitPath"
                or "get_PackedPortraitPath"
                or "get_HasPortrait"
                or "GetPortraitPath";
        }

        return false;
    }

    internal static bool HasSharedGameAssetRisk(IEnumerable<string> pckPaths, SkinCatalog? catalog) =>
        pckPaths.Any(path => catalog != null
            ? catalog.ProtectGlobalCanonicalPackFile(path)
            : SkinCatalog.IsSharedGameAtlasPath(path));

    internal static string FormatProvidersAboveSelfLogLine(IReadOnlyList<Mod> providersAboveSelf)
    {
        var items = providersAboveSelf.Select(mod =>
        {
            var displayName = GetDisplayName(mod);
            var id = mod.manifest?.id;
            return !string.IsNullOrWhiteSpace(id) &&
                   !string.Equals(displayName, id, StringComparison.OrdinalIgnoreCase)
                ? $"{displayName} ({id})"
                : displayName;
        });
        return $"[加载顺序] 排在皮肤切换器之前的皮肤 Mod（共 {providersAboveSelf.Count} 个）: " +
               string.Join("、", items);
    }

    internal static string FormatRiskLogLine(IReadOnlyList<DangerousLoadOrderProvider> dangerousProviders)
    {
        var items = dangerousProviders.Select(item => $"{item.DisplayName}({FormatReasonTag(item.Reasons)})");
        return "[加载顺序] 提前加载的危险提供者: " + string.Join("、", items);
    }

    internal static string FormatReasonTag(LoadOrderRiskReasons reasons) => reasons switch
    {
        LoadOrderRiskReasons.CardPatch | LoadOrderRiskReasons.SharedGameAsset => "原因a/b",
        LoadOrderRiskReasons.CardPatch => "原因a",
        LoadOrderRiskReasons.SharedGameAsset => "原因b",
        _ => "未知"
    };

    internal static LoadOrderPromptPlan ResolvePromptPlan(
        bool hasExternalLoadOrderManager,
        bool isFirstInstall,
        bool isUpgradeBaselineOrLegacySnapshot,
        bool orderChanged,
        bool shouldShowWarning,
        IReadOnlyList<Mod> providersAboveSelf,
        IReadOnlyList<DangerousLoadOrderProvider> dangerousProviders)
    {
        _ = isUpgradeBaselineOrLegacySnapshot;
        _ = orderChanged;
        _ = shouldShowWarning;
        _ = dangerousProviders;

        if (providersAboveSelf.Count == 0)
        {
            return new LoadOrderPromptPlan(
                LoadOrderPromptKind.None,
                MessageKey: null,
                ProviderCount: 0,
                ProvidersAboveSelf: [],
                ShowRestartButton: false,
                ShouldAutoMove: false,
                SaveSnapshotOnSchedule: true);
        }

        if (hasExternalLoadOrderManager)
        {
            return new LoadOrderPromptPlan(
                LoadOrderPromptKind.ManualWithExternalManager,
                ModText.LoadOrderWithManagerMessage,
                ProviderCount: providersAboveSelf.Count,
                ProvidersAboveSelf: providersAboveSelf,
                ShowRestartButton: false,
                ShouldAutoMove: false,
                SaveSnapshotOnSchedule: true);
        }

        if (isFirstInstall)
        {
            return new LoadOrderPromptPlan(
                LoadOrderPromptKind.FirstInstallAutoMoved,
                ModText.LoadOrderMessage,
                ProviderCount: providersAboveSelf.Count,
                ProvidersAboveSelf: providersAboveSelf,
                ShowRestartButton: true,
                ShouldAutoMove: true,
                SaveSnapshotOnSchedule: false);
        }

        return new LoadOrderPromptPlan(
            LoadOrderPromptKind.OrderChoice,
            ModText.LoadOrderChoiceMessage,
            ProviderCount: providersAboveSelf.Count,
            ProvidersAboveSelf: providersAboveSelf,
            ShowRestartButton: true,
            ShouldAutoMove: false,
            SaveSnapshotOnSchedule: true);
    }

    internal static LoadOrderPromptPlan ResolveAutoMoveFailureFallbackPlan(
        IReadOnlyList<Mod> providersAboveSelf,
        string? failureDetail = null) =>
        new(
            LoadOrderPromptKind.AutoMoveFailedManual,
            ModText.LoadOrderFailure,
            ProviderCount: providersAboveSelf.Count,
            ProvidersAboveSelf: providersAboveSelf,
            ShowRestartButton: false,
            ShouldAutoMove: false,
            SaveSnapshotOnSchedule: true,
            FailureDetail: failureDetail);

    internal static string GetDisplayName(Mod mod) =>
        !string.IsNullOrWhiteSpace(mod.manifest?.name)
            ? mod.manifest!.name!
            : !string.IsNullOrWhiteSpace(mod.manifest?.id)
                ? mod.manifest!.id!
                : mod.path;

    private static bool HasSharedGameAssetRisk(Mod mod, SkinCatalog? catalog)
    {
        var modId = mod.manifest?.id;
        if (string.IsNullOrWhiteSpace(mod.path) || string.IsNullOrWhiteSpace(modId))
        {
            return false;
        }

        var pckPath = SkinPackagePaths.Resolve(mod.path, modId, ".pck");
        if (!File.Exists(pckPath))
        {
            return false;
        }

        try
        {
            using var archive = PckArchive.Open(pckPath);
            return HasSharedGameAssetRisk(archive.Paths, catalog);
        }
        catch (Exception exception)
        {
            ModLog.Warn($"读取提前加载提供者 {GetDisplayName(mod)} 的 PCK 失败，跳过共享资源风险检查：" +
                        exception.GetBaseException().Message);
            return false;
        }
    }

    private static (MethodBase Target, Patches? PatchInfo)[] CaptureAllPatchedMethods()
    {
        try
        {
            return Harmony.GetAllPatchedMethods()
                .Select(target => (target, (Patches?)Harmony.GetPatchInfo(target)))
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static IEnumerable<Patch> EnumeratePatches(Patches patchInfo) =>
        patchInfo.Prefixes
            .Concat(patchInfo.Postfixes)
            .Concat(patchInfo.Transpilers)
            .Concat(patchInfo.Finalizers);

    private static bool PatchBelongsToMod(
        Patch patch,
        IReadOnlyList<Assembly> modAssemblies,
        string? modId)
    {
        var declaringAssembly = patch.PatchMethod?.DeclaringType?.Assembly;
        if (declaringAssembly != null)
        {
            foreach (var modAssembly in modAssemblies)
            {
                if (ReferenceEquals(declaringAssembly, modAssembly))
                {
                    return true;
                }
            }
        }

        return !string.IsNullOrWhiteSpace(modId) &&
               string.Equals(patch.owner, modId, StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<Assembly> ResolveLoadedModAssemblies(
        Mod mod,
        Assembly[] loadedAssemblies)
    {
        var direct = ModAssemblyLookup.GetAssemblies(mod);
        if (direct.Count > 0)
        {
            return direct;
        }

        var modId = mod.manifest?.id;
        if (string.IsNullOrWhiteSpace(mod.path) || string.IsNullOrWhiteSpace(modId))
        {
            return [];
        }

        var dllPath = SkinPackagePaths.Resolve(mod.path, modId, ".dll");
        if (!File.Exists(dllPath))
        {
            return [];
        }

        var fullDllPath = Path.GetFullPath(dllPath);
        foreach (var candidate in loadedAssemblies)
        {
            if (candidate.IsDynamic)
            {
                continue;
            }

            try
            {
                var location = candidate.Location;
                if (!string.IsNullOrWhiteSpace(location) &&
                    string.Equals(Path.GetFullPath(location), fullDllPath, StringComparison.OrdinalIgnoreCase))
                {
                    return [candidate];
                }
            }
            catch
            {
                // Ignore assemblies without a filesystem location.
            }
        }

        return [];
    }
}
