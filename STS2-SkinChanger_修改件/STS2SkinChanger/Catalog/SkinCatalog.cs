using System.Globalization;
using System.Runtime.CompilerServices;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using STS2SkinChanger.Core;
using STS2SkinChanger.Pck;

namespace STS2SkinChanger.Catalog;

internal sealed partial class SkinCatalog : IDisposable
{
    public const string BaseOptionId = "__base__";
    private static readonly IReadOnlySet<string> EmptyStringSet =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    // Game ownership, not provider identity: unrelated creatures from the same skin pack
    // must remain independent. Add other actual owner/companion relationships here.
    private static readonly (string Owner, string Companion)[] CompanionGroups =
        [("necrobinder", "osty")];

    /// <summary>随从组（目前只有奥斯提）：用于给"随从专属下拉"取选项，所有角色共用同一份。</summary>
    public IReadOnlyList<string> CompanionGroupIds =>
        CompanionGroups.Select(pair => pair.Companion).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>是否是随从分组（奥斯提等）。随从的选择与主人完全独立，不参与全量提供者的原子联动。</summary>
    /// <summary>随从分组对应的主人分组 id（osty → necrobinder）。</summary>
    public string? CompanionOwnerGroup(string companionGroupId) =>
        CompanionGroups
            .Where(pair => pair.Companion.Equals(companionGroupId, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Owner)
            .FirstOrDefault();

    public bool IsCompanionGroup(string groupId) =>
        CompanionGroups.Any(pair => pair.Companion.Equals(groupId, StringComparison.OrdinalIgnoreCase));
    /// <summary>
    /// 不看当前选择、只看声明：这个 provider 是否只被随从分组的选项引用。
    /// 下拉过滤用它，避免把随从专用条目挂到主人页面（选到后会占用主人的选人槽位并卡死）。
    /// </summary>
    public bool IsCompanionOnlyProvider(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        var seen = false;
        foreach (var group in _groups)
        {
            foreach (var option in group.Options)
            {
                if (!string.Equals(option.EffectiveProviderId, providerId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                seen = true;
                if (!IsCompanionGroup(group.Id))
                {
                    return false;
                }
            }
        }

        return seen;
    }

    /// <summary>
    /// 是否仍按主人皮肤自动推导随从外观。默认 true（老行为）；
    /// 玩家在随从下拉里手动选过一次之后由 SkinService 置为 false。
    /// </summary>
    public bool CompanionAutoFollow { get; set; } = true;
    private static readonly JsonSerializerOptions CardReplacementJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly object RuntimeAncientImageCacheSync = new();
    // An index owns a stable open PCK snapshot. Cache dependency paths, not loaded textures;
    // rebuilding the catalog creates new indexes and naturally invalidates this weak cache.
    private static readonly ConditionalWeakTable<PckResourceIndex,
        Dictionary<string, IReadOnlyCollection<ResourceFile>>> ProviderNamespaceFiles = new();
    private static readonly Dictionary<string, RuntimeAncientImageCacheEntry> RuntimeAncientImageCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ManagedScriptCountCacheSync = new();
    private static readonly Dictionary<string, ManagedScriptCountCacheEntry> ManagedScriptCountCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CharacterVisualPatchCacheSync = new();
    private static readonly Dictionary<string, CharacterVisualPatchCacheEntry> CharacterVisualPatchCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly PckArchive _gameArchive;
    private readonly List<PckResourceIndex> _baselineIndexes;
    private readonly List<PckResourceIndex> _cosmeticIndexes;
    private readonly List<SkinGroup> _groups;
    private readonly IReadOnlyList<CardSkinGroup> _configuredCardGroups;
    private readonly IReadOnlyList<CardSkinOption> _pckCardOptions;
    private readonly List<CardSkinGroup> _cardGroups;
    private List<CardSkinGroup>? _localCardGroupsSnapshot;
    private CardCatalogEntry[] _cardCatalogEntries = [];
    private Dictionary<string, List<CardSkinOption>>? _externalCardSignatureOptionsByModel =
        new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, CardSkinOption>? _externalCardSignatureOptionsById =
        new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Dictionary<string, List<string>>>? _externalLegacyRawIdToPackagesByGroup =
        new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _knownCardGroups;
    private HashSet<string>? _cardTypesSharedAcrossPools;
    internal bool IsCardTypeSharedAcrossPools(string cardType) => _cardTypesSharedAcrossPools?.Contains(cardType) == true;
    private HashSet<string>? _knownCardPoolGroups;
    internal IReadOnlySet<string>? KnownCardGroups => _knownCardGroups;
    internal IReadOnlySet<string>? KnownCardPoolGroups => _knownCardPoolGroups;
    private static readonly ConditionalWeakTable<IReadOnlyList<CardCatalogEntry>, CardStemResolutionContext>
        CardStemResolutionCache = new();
    // Card-art packs are discovered after the models exist, so their options arrive later than
    // the PCK-derived ones and are merged into the same final group list.
    private readonly Dictionary<string, CardSkinGroup> _artPackCardGroups =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlySet<string> _managedGodotScriptProviders;
    private readonly IReadOnlySet<string> _cosmeticLocalizationProviders;
    private readonly IReadOnlySet<string> _cosmeticLocalizationPaths;
    private readonly ILookup<string, CharacterDialogueLocalization> _characterDialogueLocalization;
    private readonly IReadOnlyDictionary<string, ResourceFile> _passthroughLocalizationFiles;
    private readonly IReadOnlySet<string> _fullRuntimeProviders;
    private readonly IReadOnlySet<string> _directCharacterRuntimeProviders;
    private readonly IReadOnlySet<string> _noPckDirectCharacterRuntimeProviders;
    private readonly IReadOnlySet<string> _scopedMonsterRuntimeProviders;
    private readonly IReadOnlySet<string> _interactiveRuntimeProviders;
    private readonly IReadOnlySet<string> _instanceAnimationProviders;
    private readonly IReadOnlySet<string> _characterAppearanceGroupIds;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _fullRuntimeProviderGroups;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _scopedMonsterRuntimeProviderGroups;
    private readonly IReadOnlyDictionary<string, string> _resourceGroupIds;
    private readonly IReadOnlyList<ProviderInstanceIdentity> _providerInstanceIdentities;
    private readonly Dictionary<string, IReadOnlyDictionary<string, ResourceFile>>
        _fullRuntimeProviderBaselineOverlays = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyDictionary<string, ScopedRelicAsset>>
        _providerRelicAssets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyDictionary<string, ResourceAsset>>
        _providerEpochPortraits = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlySet<string>>
        _isolatedRelicProviderPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?>
        _relicOwnerGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BaselineRelicTextureDefinition?>
        _baselineRelicTextureDefinitions = new(StringComparer.OrdinalIgnoreCase);

    private SkinCatalog(
        PckArchive gameArchive,
        List<PckResourceIndex> baselineIndexes,
        List<PckResourceIndex> cosmeticIndexes,
        IReadOnlyList<SkinGroup> groups,
        IReadOnlyList<CardSkinGroup> cardGroups,
        IReadOnlyList<CardSkinOption> pckCardOptions,
        IReadOnlyList<SkinModDescriptor> mods,
        IReadOnlySet<string> noPckDirectCharacterRuntimeProviders,
        Lazy<GlobalWriteProtection> globalWriteProtection)
    {
        _gameArchive = gameArchive;
        _globalWriteProtection = globalWriteProtection;
        _workshopSourceIds = mods.Where(mod => WorkshopSourceId(mod.RootPath) != 0)
            .ToDictionary(mod => mod.Id, mod => WorkshopSourceId(mod.RootPath), StringComparer.OrdinalIgnoreCase);
        _baselineIndexes = baselineIndexes;
        _cosmeticIndexes = cosmeticIndexes;
        _groups = groups.ToList();
        _modCharacterSkins = ScanModCharacterSkins(mods);
        _characterAppearanceGroupIds = baselineIndexes
            .SelectMany(index => index.Assets.Keys)
            .Select(TryGetUnambiguousCharacterGroup)
            .Where(identity => identity != null)
            .Select(identity => identity!.Id)
            .Concat(_groups
                .Where(group => group.Options.Any(IsCharacterAppearanceOption))
                .Select(group => group.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _resourceGroupIds = _groups
            .SelectMany(group => group.Options
                .SelectMany(option => option.Assets.Keys)
                .Select(path => (Path: NormalizeTakeoverPath(path), GroupId: group.Id)))
            .GroupBy(pair => pair.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Path = group.Key,
                GroupIds = group.Select(pair => pair.GroupId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
            })
            .Where(entry => entry.GroupIds.Length == 1)
            .ToDictionary(
                entry => entry.Path,
                entry => entry.GroupIds[0],
                StringComparer.OrdinalIgnoreCase);
        _configuredCardGroups = cardGroups;
        _pckCardOptions = pckCardOptions;
        _cardGroups = cardGroups.ToList();
        _providerInstanceIdentities = mods
            .Select(mod => new ProviderInstanceIdentity(
                mod.ResourceNamespaceId,
                mod.Id,
                mod.Name))
            .ToArray();
        // External image routers must be merged before runtime-bundle ownership is calculated.
        // Otherwise a DLL that independently supplies several Ancient pictures looks like one
        // inseparable multi-group runtime merely because its PCK also contains per-Ancient icons.
        foreach (var mod in mods.Where(mod => IndependentFoolSkinContract.Matches(mod) && IsGameCharacterGroup("fool", baselineIndexes)))
        {
            var group = _groups.FirstOrDefault(g => g.Id == "fool");
            if (group == null) { group = new SkinGroup("fool", DisplayName("fool")); _groups.Add(group); }
            var existing = group.Options.FindIndex(o => o.Id == mod.Id);
            if (existing >= 0) group.Options[existing] = group.Options[existing] with
                { IsRuntimeProvider = true, IsDirectCharacterRuntimeProvider = true, IsCharacterIconOnly = false };
            else group.Options.Add(new SkinOption(mod.Id, mod.Name,
                new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                IsRuntimeProvider: true, IsDirectCharacterRuntimeProvider: true));
        }
        foreach (var mod in mods.Where(LjhcxSkinCompat.CanSelect))
        {
            if (!IsGameCharacterGroup(LjhcxSkinCompat.GroupId, baselineIndexes)) continue;
            var group = _groups.FirstOrDefault(candidate => candidate.Id == LjhcxSkinCompat.GroupId);
            if (group == null)
            {
                group = new SkinGroup(LjhcxSkinCompat.GroupId, DisplayName(LjhcxSkinCompat.GroupId));
                _groups.Add(group);
            }

            // The game loader owns the executable and its embedded art. This option only
            // selects the author's presentation; it has no canonical files to mount.
            group.Options.Add(new SkinOption(mod.Id, mod.Name,
                new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        }
        AddImageRuntimeProviderOptions(mods);
        AddInsatiableMonsterOptions(mods);
        AddVakuuVanillaArtOption();
        // A provider can ship both character text and global UI or gameplay tables.
        // Only tables with character ownership follow the selected appearance.
        var characterVisualProviderIds = _groups.SelectMany(group => group.Options)
            .Where(option => !option.IsCharacterIconOnly && IsCharacterAppearanceOption(option))
            .Select(option => option.EffectiveProviderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var providerLocalizationFiles = cosmeticIndexes
            .SelectMany(index => index.Archive.Paths
                .Where(path => IsProviderLocalizationFile(path, index.Mod.ResourceNamespaceId))
                .Select(path => (Index: index, Path: path)))
            .ToArray();
        var dialogueFiles = providerLocalizationFiles
            .Where(file => file.Path.EndsWith("/ancients.json", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var dialogueProviders = dialogueFiles.Select(file => file.Index.Mod.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool IsDialogueProviderOption(SkinOption option) =>
            dialogueProviders.Contains(option.EffectiveProviderId) && !option.IsCharacterIconOnly &&
            (option.IsDirectCharacterRuntimeProvider || IsCharacterAppearanceOption(option));
        var characterGroupsByProvider = _groups
            .Where(group => group.Options.Any(IsDialogueProviderOption) && IsGameCharacterGroup(group.Id, baselineIndexes))
            .SelectMany(group => group.Options.Where(IsDialogueProviderOption)
                .Select(option => (ProviderId: option.EffectiveProviderId, GroupId: group.Id)))
            .ToLookup(pair => pair.ProviderId, pair => pair.GroupId, StringComparer.OrdinalIgnoreCase);
        _characterDialogueLocalization = dialogueFiles
            .Where(file => characterGroupsByProvider.Contains(file.Index.Mod.Id))
            .Select(file => ClassifyCharacterDialogueLocalization(
                file.Index, file.Path, characterGroupsByProvider[file.Index.Mod.Id]))
            .OfType<CharacterDialogueLocalization>()
            .ToLookup(table => table.File.Path, StringComparer.OrdinalIgnoreCase);
        _cosmeticLocalizationPaths = providerLocalizationFiles
            .Where(file => characterVisualProviderIds.Contains(file.Index.Mod.Id) &&
                           IsCharacterLocalizationFile(file.Path))
            .Select(file => file.Path)
            .Concat(_characterDialogueLocalization.Select(tables => tables.Key))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _cosmeticLocalizationProviders = providerLocalizationFiles
            .Where(file => _cosmeticLocalizationPaths.Contains(file.Path))
            .Select(file => file.Index.Mod.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _passthroughLocalizationFiles = providerLocalizationFiles
            .Where(file => !_cosmeticLocalizationPaths.Contains(file.Path))
            .GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => new ResourceFile(group.Last().Index.Archive, group.Last().Path),
                StringComparer.OrdinalIgnoreCase);
        _managedGodotScriptProviders = cosmeticIndexes
            .Where(index => index.Mod.HasDll && CountManagedGodotScripts(index.Archive) > 0)
            .Select(index => index.Mod.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _interactiveRuntimeProviders = cosmeticIndexes
            .Where(index => index.Mod.HasDll &&
                            _managedGodotScriptProviders.Contains(index.Mod.Id) &&
                            ContainsInteractiveScene(index.Archive))
            .Select(index => index.Mod.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The animation DLL binds these exact private texture paths. A repack can
        // rename the files and manifest ID without changing that resource contract.
        _instanceAnimationProviders = cosmeticIndexes
            .Where(index => index.Mod.HasDll &&
                new[] { "front", "middle", "back" }.All(segment => index.Archive.Contains(
                    $"res://dmotion/private/decimillipede_segment_{segment}_motion.png.import")))
            .Select(index => index.Mod.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visualGroupsByProvider = _groups.Where(group => !EventSkinPolicy.IsEventGroup(group.Id))
            .SelectMany(group => group.Options
                .Where(option => !option.IsCharacterIconOnly && !option.IsMerchantVariantFallback)
                .Select(option =>
                    (GroupId: group.Id, ProviderId: option.EffectiveProviderId)))
            .GroupBy(pair => pair.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(pair => pair.GroupId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var cardProviderIds = _pckCardOptions
            .Where(option => option.Assets.Count > 0 || option.CardPresentations.Count > 0)
            .Select(option => option.ProviderId ?? option.Id)
            .Concat(_configuredCardGroups.SelectMany(group => group.Options)
                .Where(option => option.Assets.Count > 0 || option.CardPresentations.Count > 0)
                .Select(option => option.ProviderId ?? option.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var characterVisualGroupsByProvider = _groups
            .SelectMany(group => group.Options
                .Where(OptionOwnsCharacterRuntimeAssets)
                .Select(option => (GroupId: group.Id, ProviderId: option.EffectiveProviderId)))
            .GroupBy(pair => pair.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(pair => pair.GroupId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var singleCharacterBundleGroupsByProvider = characterVisualGroupsByProvider
            .Where(pair => pair.Value
                .Select(CharacterRuntimeFamilyId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() == 1)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
        var independentManagedAncientProviders = visualGroupsByProvider
            .Where(pair => pair.Value.All(KnownAncientIds.Contains))
            .Where(pair => pair.Value.All(groupId =>
                _groups.First(group => group.Id.Equals(
                        groupId,
                        StringComparison.OrdinalIgnoreCase))
                    .Options.Any(option =>
                        option.EffectiveProviderId.Equals(pair.Key, StringComparison.OrdinalIgnoreCase) &&
                        (option.RuntimeImagePath != null ||
                         OptionUsesManagedAncientLayers(groupId, option)))))
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _scopedMonsterRuntimeProviderGroups = visualGroupsByProvider
            .Where(pair => pair.Value.All(groupId =>
                _groups.First(group => group.Id.Equals(
                        groupId,
                        StringComparison.OrdinalIgnoreCase))
                    .Options.Any(option =>
                        option.EffectiveProviderId.Equals(pair.Key, StringComparison.OrdinalIgnoreCase) &&
                        option.IsManagedMonsterRuntimeProfile)))
            .ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<string>)pair.Value,
                StringComparer.OrdinalIgnoreCase);
        _scopedMonsterRuntimeProviders = _scopedMonsterRuntimeProviderGroups.Keys
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // A direct character runtime provider exposes one independently addressable target
        // per character (for example a Spine registry keyed by Ironclad/Silent/...).  It is not
        // an inseparable all-character bundle: selecting it for one group must not rewrite every
        // other character's selection.  Keep this marker separate from IsRuntimeProvider because
        // monster and full-package runtime options use the same flag for different semantics.
        _directCharacterRuntimeProviders = _groups
            .SelectMany(group => group.Options)
            .Where(option => option.IsDirectCharacterRuntimeProvider)
            .Select(option => option.EffectiveProviderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _noPckDirectCharacterRuntimeProviders = noPckDirectCharacterRuntimeProviders
            .Where(providerId => _directCharacterRuntimeProviders.Contains(providerId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Card ownership and runtime behaviour are two independent concerns. A character skin can
        // bundle selectable card art while still relying on its DLL for voice, character-select
        // animation and battle presentation nodes. Keep such a provider's character bundle active,
        // but do not turn unrelated Ancient/monster groups from a mixed card pack into a linked
        // full-runtime selection.
        _fullRuntimeProviders = cosmeticIndexes
            .Where(index => index.Mod.HasDll)
            .Select(index => index.Mod.Id)
            .Where(providerId =>
                visualGroupsByProvider.ContainsKey(providerId) &&
                !_directCharacterRuntimeProviders.Contains(providerId) &&
                !independentManagedAncientProviders.Contains(providerId) &&
                !_scopedMonsterRuntimeProviders.Contains(providerId) &&
                !_instanceAnimationProviders.Contains(providerId) &&
                (!cardProviderIds.Contains(providerId) ||
                 singleCharacterBundleGroupsByProvider.ContainsKey(providerId)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _fullRuntimeProviderGroups = visualGroupsByProvider
            .Where(pair => _fullRuntimeProviders.Contains(pair.Key))
            .ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<string>)(cardProviderIds.Contains(pair.Key)
                    ? singleCharacterBundleGroupsByProvider[pair.Key]
                    : pair.Value),
                StringComparer.OrdinalIgnoreCase);

        static bool OptionOwnsCharacterRuntimeAssets(SkinOption option) =>
            !option.IsCharacterIconOnly && option.Assets.Keys.Any(path =>
            {
                var canonicalPath = NormalizeTakeoverPath(path);
                return CharacterPathRegex().IsMatch(canonicalPath) ||
                       CharacterSelectSceneRegex().IsMatch(canonicalPath) ||
                       MerchantCharacterSceneRegex().IsMatch(canonicalPath) ||
                       RestSiteCharacterSceneRegex().IsMatch(canonicalPath) ||
                       CharacterSelectIconRegex().IsMatch(canonicalPath) ||
                       CharacterUiTextureRegex().IsMatch(canonicalPath) ||
                       CharacterIconSceneRegex().IsMatch(canonicalPath) ||
                       CharacterMapMarkerRegex().IsMatch(canonicalPath);
            });

        static bool OptionUsesManagedAncientLayers(string groupId, SkinOption option) =>
            option.Assets.Keys.Any(path =>
            {
                var match = AncientLayerImageRegex().Match(NormalizeTakeoverPath(path));
                return match.Success &&
                       match.Groups["id"].Value.Equals(
                           groupId,
                           StringComparison.OrdinalIgnoreCase) &&
                       match.Groups["kind"].Value.Equals(
                           "character",
                           StringComparison.OrdinalIgnoreCase);
            });

        static string CharacterRuntimeFamilyId(string groupId) =>
            groupId.EndsWith("_b", StringComparison.OrdinalIgnoreCase)
                ? groupId[..^2]
                : groupId;
    }

    public IReadOnlyList<SkinGroup> Groups => _groups;
    public IReadOnlyList<CardSkinGroup> CardGroups => _cardGroups;
    public IReadOnlyList<CardSkinOption> PckCardOptions => _pckCardOptions;

    public IReadOnlyList<SkinOption> GetRawCharacterOptions(string groupId)
    {
        var group = _groups.FirstOrDefault(candidate => candidate.Id.Equals(
            groupId,
            StringComparison.OrdinalIgnoreCase));
        return group == null || !IsCharacterAppearanceGroup(groupId)
            ? []
            : group.Options.Where(option => !option.IsComposition).ToArray();
    }

    public IReadOnlyList<string> GetCompositionSourceOptionIds(
        string groupId,
        string optionId)
    {
        if (optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var option = _groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate => candidate.Id.Equals(
                optionId,
                StringComparison.OrdinalIgnoreCase));
        return option == null
            ? []
            : option.IsComposition
                ? option.CompositionSourceOptionIds
                : [option.Id];
    }

    public IReadOnlyList<string> GetSelectionProviderIds(
        string groupId,
        string optionId)
    {
        if (optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var option = _groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate => candidate.Id.Equals(
                optionId,
                StringComparison.OrdinalIgnoreCase));
        return option == null || option.IsTextOnly
            ? []
            : option.IsComposition
                ? option.CompositionSourceProviderIds
                : [option.EffectiveProviderId];
    }

    public void SynchronizeCharacterSkinCompositions(
        IReadOnlyList<CharacterSkinComposition> compositions)
    {
        foreach (var group in _groups)
        {
            group.Options.RemoveAll(option => option.IsComposition && !option.IsSessionComposition);
        }

        foreach (var composition in compositions)
        {
            var group = _groups.FirstOrDefault(candidate => candidate.Id.Equals(
                composition.GroupId,
                StringComparison.OrdinalIgnoreCase));
            if (group == null || !IsCharacterAppearanceGroup(group.Id) ||
                !TryBuildCompositionOption(group, composition, session: false, out var option))
            {
                continue;
            }

            group.Options.Add(option);
        }

        // Rebuilding saved compositions also rebuilds their derived companion choices.
        // Otherwise editing an unrelated composition could remove the active pet option.
        foreach (var (ownerId, companionId) in CompanionGroups)
        {
            var owner = _groups.FirstOrDefault(group => group.Id.Equals(ownerId, StringComparison.OrdinalIgnoreCase));
            var companion = _groups.FirstOrDefault(group => group.Id.Equals(companionId, StringComparison.OrdinalIgnoreCase));
            if (owner == null || companion == null) continue;
            foreach (var option in owner.Options.Where(option => option.IsComposition))
                ResolveCompanionSelection(owner, option.Id, companion);
        }

        SortGroupsAndOptions();
    }

    public IReadOnlySet<string> CardProviderRoots => _cardGroups
        .SelectMany(group => group.Options)
        .Select(option => option.ProviderRootPath)
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Cast<string>()
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool TryGetVisualProviderId(string groupId, string optionId, out string providerId)
    {
        var option = _groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate => candidate.Id.Equals(
                optionId,
                StringComparison.OrdinalIgnoreCase));
        providerId = option?.EffectiveProviderId ?? string.Empty;
        return option != null && !optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase);
    }

    public bool TryGetVisualProviderSource(
        string groupId,
        string optionId,
        out string providerId,
        out string pckPath,
        out IReadOnlyList<string> safeResourceRoots,
        out IReadOnlyDictionary<string, VisualResourceBinding> resourceBindings)
    {
        providerId = string.Empty;
        pckPath = string.Empty;
        safeResourceRoots = [];
        resourceBindings = new Dictionary<string, VisualResourceBinding>(
            StringComparer.OrdinalIgnoreCase);
        var option = _groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate => candidate.Id.Equals(
                optionId,
                StringComparison.OrdinalIgnoreCase));
        if (option == null || optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Runtime registrations can expose an option ID chosen by the skin DLL instead of the
        // manifest ID. Resolve the PCK from the actual archive that owns the option's files
        // rather than guessing a loaded Mod by name.
        var indexes = _cosmeticIndexes.Concat(_baselineIndexes.Skip(1)).ToArray();
        var index = indexes.FirstOrDefault(candidate => candidate.Mod.Id.Equals(
                        option.EffectiveProviderId,
                        StringComparison.OrdinalIgnoreCase)) ??
                    indexes.FirstOrDefault(candidate => option.Assets.Values
                        .SelectMany(asset => asset.Files)
                        .Any(file => ReferenceEquals(file.Archive, candidate.Archive)));
        if (index?.Mod.PckPath == null || !File.Exists(index.Mod.PckPath))
        {
            return false;
        }

        providerId = index.Mod.Id;
        pckPath = index.Mod.PckPath;
        resourceBindings = option.Assets
            .Select(pair => new
            {
                TargetPath = pair.Key,
                SourcePath = pair.Value.SourcePath,
                Paths = (IReadOnlyList<string>)pair.Value.Files
                    .Where(file => ReferenceEquals(file.Archive, index.Archive))
                    .Select(file => file.Path)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
            })
            .Where(binding => binding.Paths.Count > 0)
            .ToDictionary(
                binding => binding.TargetPath,
                binding => new VisualResourceBinding(binding.SourcePath, binding.Paths),
                StringComparer.OrdinalIgnoreCase);
        safeResourceRoots = resourceBindings.Values
            .SelectMany(binding => binding.Files)
            .Concat(option.ManagedMonsterScene?.Files
                .Where(file => ReferenceEquals(file.Archive, index.Archive))
                .Select(file => file.Path) ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return true;
    }

    internal static bool IsSafeOnlineResourceRootForGroup(string resourcePath, string groupId)
    {
        var sourcePath = resourcePath;
        if (sourcePath.EndsWith(".remap", StringComparison.OrdinalIgnoreCase))
        {
            sourcePath = sourcePath[..^6];
        }
        else if (sourcePath.EndsWith(".import", StringComparison.OrdinalIgnoreCase))
        {
            sourcePath = sourcePath[..^7];
        }

        var normalizedPath = NormalizeTakeoverPath(sourcePath);
        var identity = TryGetPrimaryGroup(normalizedPath);
        return identity != null && identity.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsCharacterImageResourceForProvider(string providerId, string resourcePath) =>
        TryGetPrimaryGroup(NormalizeTakeoverPath(resourcePath)) != null ||
        TryGetRuntimeProviderAsset(providerId, NormalizeTakeoverPath(resourcePath)) != null;

    private readonly Lazy<GlobalWriteProtection> _globalWriteProtection;
    internal GlobalWriteProtection GlobalWriteProtection => _globalWriteProtection.Value;

    private static IEnumerable<string> EnumerateGlobalWriteDependencies(PckArchive archive, string path)
    {
        if (!IsDependencyGraphTextResource(path)) return [];
        var file = new ResourceFile(archive, path);
        return path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)
            ? EnumerateDependencyPaths(file)
            : EnumerateCardDependencyPaths(file, path);
    }

    public bool IsBaseGameResource(string resourcePath) => _gameArchive.Contains(resourcePath);

    public bool TryReadBaseGameResource(string resourcePath, out byte[] bytes)
    {
        if (!_gameArchive.Contains(resourcePath))
        {
            bytes = [];
            return false;
        }

        bytes = _gameArchive.ReadFile(resourcePath);
        return true;
    }

    public IReadOnlySet<string> GetSelectedLocalizationProviderIds(
        IReadOnlyDictionary<string, string> selections) =>
        GetSelectedLocalizationProviderPriority(selections)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> GetSelectedLocalizationProviderPriority(
        IReadOnlyDictionary<string, string> selections)
    {
        var providers = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in Groups)
        {
            selections.TryGetValue(group.Id, out var selectedId);
            var selected = group.Options.FirstOrDefault(option => option.Id.Equals(
                selectedId,
                StringComparison.OrdinalIgnoreCase));
            if (selected == null)
            {
                continue;
            }

            var sources = selected.IsComposition
                ? selected.CompositionSourceOptionIds
                    .Select(sourceId => group.Options.FirstOrDefault(option =>
                        !option.IsComposition &&
                        option.Id.Equals(sourceId, StringComparison.OrdinalIgnoreCase)))
                    .Where(option => option != null)
                    .Cast<SkinOption>()
                : [selected];
            foreach (var source in sources)
            {
                if (_cosmeticLocalizationProviders.Contains(source.EffectiveProviderId) &&
                    seen.Add(source.EffectiveProviderId))
                {
                    providers.Add(source.EffectiveProviderId);
                }
            }
        }

        return providers;
    }

    public IReadOnlyList<string> FilterModdedLocalizationTables(
        IEnumerable<string> localizationPaths,
        IReadOnlyDictionary<string, string> selections)
    {
        var paths = localizationPaths.ToArray();
        if (_cosmeticLocalizationProviders.Count == 0)
        {
            return paths;
        }

        var selectedProviderPriority = GetSelectedLocalizationProviderPriority(selections);
        var passthrough = paths.Where(path => !_cosmeticLocalizationPaths.Contains(path));
        var selectedCosmetic = selectedProviderPriority
            .Reverse()
            .SelectMany(providerId => paths.Where(path =>
                _cosmeticLocalizationPaths.Contains(path) &&
                LocalizationOwnerMatches(path, providerId, selections)));
        return passthrough.Concat(selectedCosmetic)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool IsManagedCosmeticLocalizationPath(string path) =>
        _cosmeticLocalizationPaths.Contains(path);

    private static bool TryGetLocalizationProviderId(string path, out string providerId)
    {
        providerId = string.Empty;
        if (!path.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = path[6..];
        var separator = relative.IndexOf('/');
        if (separator <= 0 ||
            !relative[(separator + 1)..].StartsWith("localization/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        providerId = relative[..separator];
        return true;
    }

    public static SkinCatalog Build(string gamePckPath, IEnumerable<SkinModDescriptor> mods) =>
        BuildCatalog(gamePckPath, mods, warmGlobalWrites: false);

    internal static SkinCatalog BuildWithGlobalWriteAudit(string gamePckPath, IEnumerable<SkinModDescriptor> mods) =>
        BuildCatalog(gamePckPath, mods, warmGlobalWrites: true);

    private static SkinCatalog BuildCatalog(string gamePckPath, IEnumerable<SkinModDescriptor> mods, bool warmGlobalWrites)
    {
        // CznStyleUI is a UI application, including frames/icons that resemble card art.
        // Its initializer and entire PCK must stay owned by the native loader.
        // Match manifest identity so duplicate installations keep the same boundary.
        var modList = DeduplicateModDescriptors(AssignProviderInstanceIdentities(mods.Select(IndependentFoolSkinContract.Normalize)))
            .Where(mod => !string.Equals(mod.ResourceNamespaceId, "CznStyleUI", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var excludedPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var gameArchive = PckArchive.Open(gamePckPath);
        var globalWriteProtection = new Lazy<GlobalWriteProtection>(() =>
            new GlobalWriteProtection(gameArchive, path => EnumerateGlobalWriteDependencies(gameArchive, path)));
        if (warmGlobalWrites)
        {
            _ = Task.Run(() =>
            {
                try { _ = globalWriteProtection.Value; }
                catch (Exception) { /* If this read fails, each later observation is marked incomplete. */ }
            });
        }
        var baselineIndexes = new List<PckResourceIndex>();
        var cosmeticIndexes = new List<PckResourceIndex>();
        try
        {
            // importedToSource 有意跨索引共享：皮肤 Mod 的 PCK 常常只携带
            // .godot/imported/ 载荷而不带 .import/.remap，需要借助游戏 PCK
            // 先登记的 remap 映射把载荷归到正确源路径。相同哈希的导入文件内容
            // 标识源路径，不代表不同包里的像素一致。
            var importedToSource = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            baselineIndexes.Add(PckResourceIndex.Build(
                new SkinModDescriptor("game", "游戏原版", gamePckPath, true),
                gameArchive,
                importedToSource,
                IsAnimationRemap));

            var noPckCosmeticMods = new List<SkinModDescriptor>();
            foreach (var mod in modList)
            {
                if (IndependentFoolSkinContract.Matches(mod) && !IsGameCharacterGroup("fool", baselineIndexes)) continue;
                if (mod.PckPath == null || !File.Exists(mod.PckPath))
                {
                    if (!mod.AffectsGameplay && mod.HasDll)
                    {
                        noPckCosmeticMods.Add(mod);
                    }

                    continue;
                }

                PckArchive? archive = null;
                try
                {
                    archive = PckArchive.Open(mod.PckPath);
                    var index = PckResourceIndex.Build(mod, archive, importedToSource, remapFilter: null);
                    (mod.AffectsGameplay ? baselineIndexes : cosmeticIndexes).Add(index);
                }
                catch (Exception error) when (error is InvalidDataException or IOException or
                    UnauthorizedAccessException or OverflowException)
                {
                    archive?.Dispose();
                    excludedPacks.Add(mod.Id);
                    ModLog.Warn($"跳过无法读取的 Mod 资源包 {mod.Id}（{mod.PckPath}）：{error.Message}。继续扫描其它皮肤。");
                }
                catch
                {
                    archive?.Dispose();
                    throw;
                }
            }

            IReadOnlySet<string> modCharacterProviderIds = noPckCosmeticMods.Count > 0
                ? ScanModCharacterSkins(modList)
                    .Select(skin => skin.ProviderId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                : EmptyStringSet;
            var noPckDirectCharacterRuntimeProviders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = BuildGroups(
                cosmeticIndexes,
                baselineIndexes,
                noPckCosmeticMods,
                modCharacterProviderIds,
                noPckDirectCharacterRuntimeProviders);
            if (baselineIndexes[0].TryBuildAsset("res://scenes/creature_visuals/wuppy.tscn") != null &&
                cosmeticIndexes.Concat(baselineIndexes).FirstOrDefault(index =>
                    index.Mod.HasDll && index.Mod.ResourceNamespaceId == WhaleGirlWuppyCompat.ProviderId &&
                    index.Archive.Paths.Contains("res://WhaleGirlWuppy/art/animations.json")) is { } whale)
            {
                var group = groups.FirstOrDefault(candidate => candidate.Id == "wuppy") ??
                    new SkinGroup("wuppy", DisplayName("wuppy"));
                group.Options.Add(new SkinOption(WhaleGirlWuppyCompat.ProviderId, whale.Mod.Name,
                    new Dictionary<string, ResourceAsset>()));
                if (!groups.Contains(group)) groups = [..groups, group];
            }
            var cardGroups = BuildCardGroups(cosmeticIndexes);
            var pckCardOptions = BuildPckCardOptions(cosmeticIndexes, baselineIndexes);
            var catalog = new SkinCatalog(
                gameArchive,
                baselineIndexes,
                cosmeticIndexes,
                groups,
                cardGroups,
                pckCardOptions,
                modList.Where(mod => !excludedPacks.Contains(mod.Id)).ToList(),
                noPckDirectCharacterRuntimeProviders,
                globalWriteProtection);
            catalog.SortGroupsAndOptions();
            return catalog;
        }
        catch
        {
            foreach (var index in baselineIndexes.Skip(1).Concat(cosmeticIndexes))
            {
                index.Dispose();
            }

            gameArchive.Dispose();
            throw;
        }
    }

    public static IReadOnlyList<SkinProviderProbe> ProbeSkinProviders(
        IEnumerable<SkinModDescriptor> mods,
        string? gamePckPath = null)
    {
        // CznStyleUI is a UI application, including frames/icons that resemble card art.
        // Its initializer and entire PCK must stay owned by the native loader.
        // Match manifest identity so duplicate installations keep the same boundary.
        var modList = DeduplicateModDescriptors(AssignProviderInstanceIdentities(mods.Select(IndependentFoolSkinContract.Normalize)))
            .Where(mod => !string.Equals(mod.ResourceNamespaceId, "CznStyleUI", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var providers = new List<SkinProviderProbe>();
        var modCharacterProviderIds = ScanModCharacterSkins(modList)
            .Select(skin => skin.ProviderId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var importedToSource = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var baselineIndexes = new List<PckResourceIndex>();
        try
        {
            if (gamePckPath != null && File.Exists(gamePckPath))
            {
                TryAddProbeBaselineIndex(
                    new SkinModDescriptor("game", "游戏原版", gamePckPath, true),
                    importedToSource,
                    baselineIndexes,
                    IsAnimationRemap);
            }

            foreach (var baselineMod in modList.Where(mod =>
                         mod.AffectsGameplay &&
                         mod.PckPath != null &&
                         File.Exists(mod.PckPath) &&
                         !string.Equals(mod.PckPath, gamePckPath, StringComparison.OrdinalIgnoreCase)))
            {
                TryAddProbeBaselineIndex(
                    baselineMod,
                    importedToSource,
                    baselineIndexes,
                    remapFilter: null);
            }

            // 与 BuildGroups 同一口径：从基线反推已知角色组 id。整包运行时外观的静态识别要用它
            // 校验作者声明的目标角色，避免把普通字符串字段误当成角色声明。
            var knownCharacterGroupIds = baselineIndexes
                .SelectMany(index => index.Assets.Keys)
                .Select(TryGetUnambiguousCharacterGroup)
                .Where(group => group != null)
                .Cast<GroupIdentity>()
                .Select(group => group.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var mod in modList.Where(mod => !mod.AffectsGameplay))
            {
                if (IndependentFoolSkinContract.Matches(mod))
                {
                    if (!IsGameCharacterGroup("fool", baselineIndexes)) continue;
                    providers.Add(new SkinProviderProbe(mod.Id, mod.RootPath, 1, 0, 0, 0, 1, false,
                        mod.ResourceNamespaceId, HasResourceBackedCosmetics: true, ServedGroupIds: ["fool"]));
                    continue;
                }

                // A content pack that defines its own card pool / character / monster models only
                // ships art for that new content. Isolating its PCK makes it look "hidden": the new
                // cards lose their art and its scenes never load. Such a pack is never a skin.
                // Framework hosts are excluded: they are handled by their own compatibility path.
                if (mod.HasDll &&
                    !FrameworkCompatibilityLayer.IsKnownFrameworkHost(mod.Id) &&
                    STS2SkinChanger.Core.ProviderGameplayContentPolicy.DefinesNewContent(
                        mod.RootPath,
                        mod.ResourceNamespaceId))
                {
                    ModLog.Info(
                        $"未按皮肤接管 {mod.Name ?? mod.Id}：其 DLL 定义了新的游戏内容模型（卡池/角色/怪物等），" +
                        "属于内容 Mod 而非外观包；已交回游戏原加载器，DLL 与 PCK 按作者原意全局加载。");
                    continue;
                }

                var visualGroups = 0;
                if (modCharacterProviderIds.Contains(mod.Id))
                {
                    providers.Add(new SkinProviderProbe(mod.Id, mod.RootPath, 1, 0, 0, 0, 0, false,
                        mod.ResourceNamespaceId));
                    continue;
                }
                var cardAssets = 0;
                var cardPresentations = 0;
                var managedScriptCount = 0;
                var hasInteractiveScenes = false;
                var packResourceCount = 0;
                var servedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var servedGroupIds = new List<string>();
                var partGroupIds = new List<string>();
                if (mod.PckPath != null && File.Exists(mod.PckPath))
                {
                    PckArchive? archive = null;
                    PckResourceIndex? index = null;
                    try
                    {
                        archive = PckArchive.Open(mod.PckPath);
                        index = PckResourceIndex.Build(
                            mod,
                            archive,
                            importedToSource,
                            remapFilter: null);
                        managedScriptCount = mod.HasDll
                            ? CountManagedGodotScripts(archive)
                            : 0;
                        hasInteractiveScenes = managedScriptCount > 0 && ContainsInteractiveScene(archive);
                        packResourceCount = index.Assets.Count;
                        var probeGroups = CountProbeVisualGroups(index, baselineIndexes);
                        visualGroups = probeGroups.AnchoredGroupCount;
                        partGroupIds.AddRange(probeGroups.PartGroupIds);
                        servedSources.UnionWith(probeGroups.ServedSources);
                        servedGroupIds.AddRange(probeGroups.AnchoredGroupIds);
                        servedGroupIds.AddRange(probeGroups.PartGroupIds);

                        var frameworkContracts = FrameworkSkinContractScanner.Scan(
                                mod.RootPath,
                                mod.ResourceNamespaceId)
                            .Where(contract => FrameworkContractClosureOrLog(
                                index,
                                baselineIndexes,
                                contract,
                                mod))
                            .ToArray();
                        foreach (var contract in frameworkContracts)
                        {
                            servedGroupIds.Add(contract.TargetGroupId);
                            foreach (var path in contract.ResourcePaths)
                            {
                                servedSources.Add(NormalizeTakeoverPath(path));
                            }
                        }

                        visualGroups = Math.Max(
                            visualGroups,
                            frameworkContracts
                                .Select(contract => contract.TargetGroupId)
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .Count());
                        var configuredCardGroups = BuildCardGroups([index]);
                        cardAssets = configuredCardGroups
                            .Sum(group => group.Options.Sum(option =>
                                option.NormalPortraits.Count + option.AncientPortraits.Count));
                        cardPresentations = configuredCardGroups
                            .Sum(group => group.Options.Sum(option => option.CardPresentations.Count));
                        var pckCardOptions = BuildPckCardOptions([index]);
                        cardAssets += pckCardOptions.Sum(option =>
                            option.Assets.Count +
                            option.NormalPortraits.Count +
                            option.AncientPortraits.Count);
                        cardPresentations += pckCardOptions.Sum(option => option.CardPresentations.Count);
                    }
                    catch (Exception exception)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"无法探测皮肤提供者 {mod.Id}: {exception.Message}");
                    }
                    finally
                    {
                        if (index != null)
                        {
                            index.Dispose();
                        }
                        else
                        {
                            archive?.Dispose();
                        }
                    }
                }

                // A framework content registry can declare a character's appearance even when every
                // resource lives in the provider's own namespace and no path can be anchored to the
                // game. That declaration is evidence, but only for a character this build actually
                // ships: an unknown or misspelled target is never promoted into a skin.
                if (mod.HasDll && mod.RootPath != null)
                {
                    var registeredReplacements = ManagedCharacterAssetReplacementScanner
                        .Scan(mod.RootPath, mod.ResourceNamespaceId)
                        .Where(replacement => IsGameCharacterGroup(replacement.TargetGroupId, baselineIndexes))
                        .ToArray();
                    foreach (var replacement in registeredReplacements)
                    {
                        servedGroupIds.Add(replacement.TargetGroupId);
                        servedSources.UnionWith(replacement.CanonicalPathsByProviderPath.Values);
                    }

                    visualGroups = Math.Max(
                        visualGroups,
                        registeredReplacements
                            .Select(replacement => replacement.TargetGroupId)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .Count());
                }

                var runtimeImages = 0;
                var hasResourceBackedCosmetics = visualGroups > 0 || cardAssets > 0 || cardPresentations > 0 ||
                                                 partGroupIds.Count > 0;
                var unservablePackWithVisualPatches = false;
                var handBackToGameLoader = false;
                if (mod.RootPath != null)
                {
                    // A pure-asset *.cardartpack.json bundle may ship beside a fallback .pck
                    // containing raw .godot/imported/ shared atlas payloads (such as
                    // card_atlas_0.png-<hash>.bptc.ctex) without standard .import entries.
                    // Isolate the mod's PCK so the game never mounts it globally; RegisterCardArtPacks
                    // still discovers and serves the bundle when the player selects it.
                    var sidecarCardArtPacks = CardArtPackScanner.Describe(mod.RootPath);
                    if (sidecarCardArtPacks.Count > 0)
                    {
                        cardAssets = Math.Max(cardAssets, sidecarCardArtPacks.Count);
                        hasResourceBackedCosmetics = true;
                    }

                    runtimeImages = DiscoverRuntimeAncientImages(mod).Count;
                    hasResourceBackedCosmetics |= runtimeImages > 0;

                    // 骨架路径型整包（CznCore 角色框架）自带的外观由它自己的代码写进角色模型，
                    // 包里没有可覆盖的角色场景；接管它的呈现入口只会让游戏继续画原皮。
                    handBackToGameLoader = AppliesSkeletonThroughCharacterModel(mod) &&
                        !ManagedCharacterAssetReplacementScanner.Scan(mod.RootPath, mod.ResourceNamespaceId)
                            .Any(r => r.CanonicalPathsByProviderPath.Values.Contains(
                                $"res://animations/characters/{r.TargetGroupId}/{r.TargetGroupId}_skel_data.tres",
                                StringComparer.OrdinalIgnoreCase));
                    if (handBackToGameLoader)
                    {
                        unservablePackWithVisualPatches = true;
                        ModLog.Info(
                            $"未按皮肤接管 {mod.Name ?? mod.Id}：它把外观接在角色模型的骨架路径上" +
                            "（BodySkeletonDataPath/NonCombatBodySkeletonPaths），包里没有可覆盖的角色场景；" +
                            "按皮肤接管只会让游戏继续显示原皮。已交回游戏原加载器，其 DLL 与 PCK 按作者原意完整加载。");
                    }

                    if (!handBackToGameLoader)
                    {
                        var explicitNoPckTargets = ResolveNoPckExplicitDirectCharacterTargets(
                            mod,
                            knownCharacterGroupIds,
                            modCharacterProviderIds);
                        if (explicitNoPckTargets.Count > 0)
                        {
                            visualGroups = Math.Max(visualGroups, explicitNoPckTargets.Count);
                            servedGroupIds.AddRange(explicitNoPckTargets);
                        }
                    }

                    if (!handBackToGameLoader && mod.HasDll && visualGroups == 0 && cardAssets == 0 && cardPresentations == 0 &&
                        LooksLikeDllSkinProvider(mod))
                    {
                        // 只读取 PE 字符串，不把程序集载入运行时。补丁外观入口但没有资源可呈现
                        // 的包必须交回游戏原加载器：隔离它会让作者的全部内容失效。整包皮肤之外
                        // 的风格/UI 包是这种情况，完全不带自己外观资源的附加视觉包（同伴、特效）
                        // 也是——它只能添加由本体或别的 Mod 资源拼出来的东西，本 Mod 一项也呈现
                        // 不了，隔离它同样只会让它停止工作。
                        var bringsOwnAppearance = SkinProviderPatchEvidencePolicy.BringsOwnAppearance(
                            packResourceCount,
                            runtimeImages,
                            ReplacesCharacterVisualsAtRuntime(mod),
                            HasLooseAppearanceResource(mod.RootPath));
                        if (LooksLikeAssetPipelineTool(mod))
                        {
                            // Custom Skeleton Loader and similar packs patch the asset pipeline
                            // itself (AssetCache.LoadAsset / AssetLoadingSession.AddToCache) to
                            // inject their own external files. They present no skin of their own,
                            // so isolating them neither serves a dropdown entry nor lets the tool
                            // work: only the game's own loader may run them.
                            unservablePackWithVisualPatches = true;
                            ModLog.Info(
                                $"未按皮肤接管 {mod.Name ?? mod.Id}：它的补丁接管的是资源加载管线" +
                                "（AssetCache/AssetLoadingSession），属于资源替换工具而不是外观包；" +
                                "已交回游戏原加载器，其 DLL 与 PCK 按作者原意完整加载。");
                        }
                        else if (DeclaresDirectCharacterRuntimeTarget(
                                     mod,
                                     knownCharacterGroupIds))
                        {
                            // 自绘角色的整包皮肤（例如私有的 actor.tscn + 网格动画 + 自定义 shader）：
                            // DLL 补丁 CharacterModel.CreateVisuals 自己实例化角色，包里一套规范资源
                            // 都不覆盖。只要静态能确认它替换的是哪个角色，就按皮肤接管——被选中时挂载
                            // 它的 PCK 并启用其补丁，未选中时角色走原皮或其他皮肤。
                            visualGroups = 1;
                        }
                        else if (packResourceCount >= SubstantialPackResourceCount)
                        {
                            unservablePackWithVisualPatches = true;
                            ModLog.Info(
                                $"未按皮肤接管 {mod.Name ?? mod.Id}：其 {packResourceCount} 项资源中没有可呈现的皮肤资源，" +
                                "但 DLL 会补丁外观入口；按皮肤隔离会让整个包失效。" +
                                "已交回游戏原加载器，其 DLL 与 PCK 按作者原意完整加载。");
                        }
                        else if (!bringsOwnAppearance)
                        {
                            unservablePackWithVisualPatches = true;
                            ModLog.Info(
                                $"未按皮肤接管 {mod.Name ?? mod.Id}：它不带任何自己的外观资源" +
                                $"（包资源 {packResourceCount} 项、运行时图片 {runtimeImages} 张、目录内无外观文件），" +
                                "也没有替换角色自己的外观创建入口；它只能添加由本体或别的 Mod 资源拼出来的东西，" +
                                "按皮肤隔离只会让它停止工作。已交回游戏原加载器，其 DLL 按作者原意完整加载。");
                        }
                        else
                        {
                            visualGroups = 1;
                        }
                    }
                }

                var servedResourceCount = servedSources.Count + cardAssets + cardPresentations;
                if (!handBackToGameLoader && (visualGroups > 0 || cardAssets > 0 || cardPresentations > 0 ||
                                              runtimeImages > 0 || partGroupIds.Count > 0))
                {
                    providers.Add(new SkinProviderProbe(
                        mod.Id,
                        mod.RootPath,
                        visualGroups,
                        cardAssets,
                        cardPresentations,
                        runtimeImages,
                        managedScriptCount,
                        hasInteractiveScenes,
                        mod.ResourceNamespaceId,
                        HasResourceBackedCosmetics: hasResourceBackedCosmetics,
                        PackResourceCount: packResourceCount,
                        ServedResourceCount: servedResourceCount,
                        ServedGroupIds: [.. servedGroupIds.Distinct(StringComparer.OrdinalIgnoreCase)],
                        ServedSourcePaths: [.. servedSources.Order(StringComparer.OrdinalIgnoreCase).Take(64)],
                        BaselinePartGroupCount: partGroupIds.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        BaselinePartGroupIds: [.. partGroupIds.Distinct(StringComparer.OrdinalIgnoreCase)]));
                }
                else if (unservablePackWithVisualPatches)
                {
                    // Not a skin: the reason and the log line are emitted where the DLL heuristic
                    // is rejected, so that a package is never retried for a second explanation.
                }
            }
        }
        finally
        {
            foreach (var baselineIndex in baselineIndexes)
            {
                baselineIndex.Dispose();
            }
        }

        return providers;
    }

    /// <summary>
    /// A skin folder may contain two manifests (for example the pack's own "name.json" plus a stray
    /// "mod_manifest.json"). The game then reports that provider twice, both descriptors resolve to
    /// the same instance identity, and every <c>ToDictionary</c> keyed by it threw
    /// "An item with the same key has already been added" — which aborted the whole catalog and left
    /// the Skin Changer dead. Keep exactly one descriptor per identity; a duplicate manifest must
    /// never disable the mod.
    /// </summary>
    private static SkinModDescriptor[] DeduplicateModDescriptors(SkinModDescriptor[] mods)
    {
        var byId = new Dictionary<string, SkinModDescriptor>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<SkinModDescriptor>(mods.Length);
        foreach (var mod in mods)
        {
            if (!byId.TryGetValue(mod.Id, out var existing))
            {
                byId[mod.Id] = mod;
                ordered.Add(mod);
                continue;
            }

            var replace = HasUsablePck(mod) && !HasUsablePck(existing);
            var keep = replace ? mod : existing;
            byId[mod.Id] = keep;
            if (replace)
            {
                ordered[ordered.IndexOf(existing)] = mod;
            }

            ModLog.Warn(
                $"同一皮肤提供了不止一份清单，只保留一份：{mod.Id}" +
                $"（{existing.RootPath ?? "?"} / {mod.RootPath ?? "?"}）");
        }

        return ordered.ToArray();
    }

    private static bool HasUsablePck(SkinModDescriptor mod) =>
        mod.PckPath != null && File.Exists(mod.PckPath);

    private static SkinModDescriptor[] AssignProviderInstanceIdentities(
        IEnumerable<SkinModDescriptor> mods)
    {
        var modList = mods.ToArray();
        var identities = ProviderInstanceIdentityPolicy.Resolve(modList
            .Select(mod => new ProviderInstanceCandidate(
                mod.ResourceNamespaceId,
                mod.Name,
                mod.RootPath))
            .ToArray());
        return modList
            .Select((mod, index) => mod with
            {
                Id = identities[index].InstanceId,
                Name = identities[index].DisplayName,
                ManifestId = identities[index].ManifestId
            })
            .ToArray();
    }

    private static void TryAddProbeBaselineIndex(
        SkinModDescriptor mod,
        Dictionary<string, string> importedToSource,
        ICollection<PckResourceIndex> baselineIndexes,
        Func<string, bool>? remapFilter)
    {
        if (mod.PckPath == null)
        {
            return;
        }

        PckArchive? archive = null;
        try
        {
            archive = PckArchive.Open(mod.PckPath);
            var index = PckResourceIndex.Build(mod, archive, importedToSource, remapFilter);
            baselineIndexes.Add(index);
            archive = null;
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"无法建立皮肤探测基线 {mod.Id}: {exception.Message}");
        }
        finally
        {
            archive?.Dispose();
        }
    }

    private static (int AnchoredGroupCount, IReadOnlyList<string> AnchoredGroupIds, int PartGroupCount,
        IReadOnlyList<string> PartGroupIds, HashSet<string> ServedSources)
        CountProbeVisualGroups(
            PckResourceIndex index,
            IReadOnlyCollection<PckResourceIndex> baselineIndexes)
    {
        var servedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (baselineIndexes.Count > 0)
        {
            // Merchant-family fallback copies (1.0.34.3) only make a package selectable in the other
            // merchant room; they carry no art of their own and must not count as a served group.
            var groups = BuildGroups([index], baselineIndexes)
                .Where(group => group.Options.Any(option => !option.IsMerchantVariantFallback))
                .ToArray();
            AddGroupSources(groups, servedSources);
            // A group this package only serves through a baseline part override is not an
            // appearance of its own: it must not make the package look like a skin provider.
            var anchored = groups
                .Where(group => group.Options.Any(option =>
                    !option.IsMerchantVariantFallback && !option.IsBaselinePartOverride))
                .ToArray();
            var parts = groups
                .Where(group => group.Options.Where(option => !option.IsMerchantVariantFallback)
                    .All(option => option.IsBaselinePartOverride))
                .ToArray();
            var anchoredIds = CollapseMerchantAppearanceGroups(anchored);
            var partIds = CollapseMerchantAppearanceGroups(parts);
            return (
                anchoredIds.Length,
                anchoredIds,
                partIds.Length,
                partIds,
                servedSources);
        }

        // Without the game baseline there is nothing to compare against, so only the paths the
        // catalog itself recognizes as game presentation resources can be served.
        var groupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in index.Assets.Keys)
        {
            var group = TryGetPrimaryGroup(path);
            if (group == null || !IsGroupAnchorResource(path, group))
            {
                continue;
            }

            groupIds.Add(group.Id);
            servedSources.Add(path);
        }

        var fallbackGroups = BuildGroups([index]).Where(group => group.Options.Count > 0).ToArray();
        AddGroupSources(fallbackGroups, servedSources);
        foreach (var group in fallbackGroups)
        {
            groupIds.Add(group.Id);
        }

        return (groupIds.Count, [.. groupIds], 0, [], servedSources);

        static void AddGroupSources(
            IEnumerable<SkinGroup> groups,
            HashSet<string> sources)
        {
            foreach (var option in groups.SelectMany(group => group.Options))
            {
                foreach (var source in option.Assets.Keys)
                {
                    sources.Add(source);
                }
            }
        }

        // 三个商人分屋（普通/闪电/假商人）现在共用同一套选中的外观，闪电分屋的分组只是
        // 普通商人分组的镜像。它们同属一套商人外观：一份外观只能算一次，否则只覆盖商人
        // 房间手部的风格包会被数成"覆盖了两个分组"，从而被当成完整的商人皮肤。
        static string[] CollapseMerchantAppearanceGroups(SkinGroup[] groups)
        {
            var merchant = groups.Where(group => IsMerchantAppearanceGroup(group.Id)).ToArray();
            if (merchant.Length <= 1)
                return [.. groups.Select(group => group.Id)];
            var representative = new[] { "merchant", "fake_merchant_monster", "blitz_merchant" }
                .FirstOrDefault(id => merchant.Any(group => group.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                ?? merchant[0].Id;
            return
            [
                .. groups.Where(group => !IsMerchantAppearanceGroup(group.Id)).Select(group => group.Id),
                representative
            ];
        }
    }

    /// <summary>
    /// A package this size ships real content. When none of it is cosmetic the package is not a
    /// skin, and the DLL-patch heuristic must not claim it: isolating it would drop everything.
    /// </summary>
    private const int SubstantialPackResourceCount = 24;

    /// <summary>
    /// Whether a resource is what the game presents a group with, rather than one part of it.
    /// The merchant room is assembled from a body and a separate hand spine; a pack that only
    /// replaces the hand is not a merchant appearance, and treating it as one would unmount the
    /// rest of that pack (its UI, audio and fonts) from the game.
    /// </summary>
    private static bool IsGroupAnchorResource(string sourcePath, GroupIdentity group)
    {
        if (!group.Id.Equals("merchant", StringComparison.OrdinalIgnoreCase) &&
            !group.Id.Equals("fake_merchant_monster", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !MerchantHandPartPathRegex().IsMatch(NormalizeTakeoverPath(sourcePath));
    }

    private static int CountManagedGodotScripts(PckArchive archive)
    {
        var info = new FileInfo(archive.Path);
        lock (ManagedScriptCountCacheSync)
        {
            if (ManagedScriptCountCache.TryGetValue(archive.Path, out var cached) &&
                cached.Length == info.Length &&
                cached.LastWriteTimeUtc == info.LastWriteTimeUtc)
            {
                return cached.Count;
            }
        }

        var scriptPaths = archive.Paths
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var resourcePath in archive.Paths.Where(path =>
                     path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)))
        {
            var text = Encoding.UTF8.GetString(archive.ReadFile(resourcePath));
            foreach (Match match in EmbeddedResourcePathRegex().Matches(text))
            {
                if (match.Value.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    scriptPaths.Add(match.Value);
                }
            }
        }

        var count = scriptPaths.Count;
        lock (ManagedScriptCountCacheSync)
        {
            ManagedScriptCountCache[archive.Path] = new ManagedScriptCountCacheEntry(
                info.Length,
                info.LastWriteTimeUtc,
                count);
        }

        return count;
    }

    private static bool ContainsInteractiveScene(PckArchive archive)
    {
        foreach (var path in archive.Paths.Where(path =>
                     path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)))
        {
            string text;
            try
            {
                text = Encoding.UTF8.GetString(archive.ReadFile(path));
            }
            catch
            {
                continue;
            }

            // Do not match a mod name. These are Godot scene/input markers and work for any
            // provider that expresses click/drag behaviour through exported scene metadata.
            var hasHitRegion = text.Contains("Touch_Box_", StringComparison.OrdinalIgnoreCase) ||
                               text.Contains("InputEventMouse", StringComparison.OrdinalIgnoreCase) ||
                               text.Contains("GuiInput", StringComparison.OrdinalIgnoreCase);
            var hasInteractionData = text.Contains("ClickAnim", StringComparison.OrdinalIgnoreCase) ||
                                     text.Contains("DragSpeed", StringComparison.OrdinalIgnoreCase) ||
                                     text.Contains("MaxDragRadius", StringComparison.OrdinalIgnoreCase) ||
                                     text.Contains("IsAbsoluteDrag", StringComparison.OrdinalIgnoreCase);
            if (hasHitRegion && hasInteractionData)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the package folder holds a file the game could draw with. Read lazily: the first
    /// appearance file is enough, so a large pack is not enumerated to the end.
    /// </summary>
    private static bool HasLooseAppearanceResource(string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return false;
        }

        try
        {
            foreach (var path in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
            {
                if (AppearanceResourceFilePolicy.IsAppearanceResourceFile(path))
                {
                    return true;
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// Whether a package patches the engine's asset pipeline instead of presenting a skin:
    /// replacing <c>AssetCache.LoadAsset</c> or the <c>AssetLoadingSession</c> cache means "I inject
    /// my own files at load time", which is a resource-replacement tool (Custom Skeleton Loader and
    /// similar), never a pickable appearance. Metadata only, the DLL is not loaded.
    /// </summary>
    private static bool LooksLikeAssetPipelineTool(SkinModDescriptor mod)
    {
        if (mod.RootPath == null)
        {
            return false;
        }

        var assemblyPath = SkinPackagePaths.Resolve(mod.RootPath, mod.ResourceNamespaceId, ".dll");
        try
        {
            if (!File.Exists(assemblyPath))
            {
                return false;
            }

            using var stream = File.OpenRead(assemblyPath);
            using var peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!peReader.HasMetadata)
            {
                return false;
            }

            var reader = peReader.GetMetadataReader();
            foreach (var typeHandle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(typeHandle);
                var patchMetadata = new StringBuilder();
                AppendHarmonyPatchMetadata(reader, type.GetCustomAttributes(), patchMetadata);
                foreach (var methodHandle in type.GetMethods())
                {
                    AppendHarmonyPatchMetadata(
                        reader,
                        reader.GetMethodDefinition(methodHandle).GetCustomAttributes(),
                        patchMetadata);
                }

                if (patchMetadata.Length == 0)
                {
                    continue;
                }

                var value = patchMetadata.ToString();
                if (value.Contains("AssetLoadingSession", StringComparison.Ordinal) ||
                    (value.Contains("AssetCache", StringComparison.Ordinal) &&
                     value.Contains("LoadAsset", StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"无法检查 {mod.Id} 是否接管资源管线：{exception.Message}");
        }

        return false;
    }

    /// <summary>
    /// 包是否把外观接在角色模型的骨架路径上（<c>BodySkeletonDataPath</c> /
    /// <c>NonCombatBodySkeletonPaths</c>：CznCore 角色框架的成员，游戏本体没有）。这类包是整包
    /// 角色替换，外观由它自己的代码在装载时写进模型，包里不带可覆盖的角色场景；接管它的呈现
    /// 入口只会让游戏继续画原皮。只读 PE 元数据，不把程序集载入运行时。
    /// </summary>
    private static bool AppliesSkeletonThroughCharacterModel(SkinModDescriptor mod)
    {
        if (mod.RootPath == null || !mod.HasDll)
        {
            return false;
        }

        string assemblyPath;
        try
        {
            assemblyPath = SkinPackagePaths.Resolve(mod.RootPath, mod.ResourceNamespaceId, ".dll");
        }
        catch (ArgumentException)
        {
            return false;
        }

        try
        {
            if (!File.Exists(assemblyPath))
            {
                return false;
            }

            using var stream = File.OpenRead(assemblyPath);
            using var peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!peReader.HasMetadata)
            {
                return false;
            }

            var reader = peReader.GetMetadataReader();
            foreach (var memberHandle in reader.MemberReferences)
            {
                var name = reader.GetString(reader.GetMemberReference(memberHandle).Name);
                if (name is "set_BodySkeletonDataPath" or "set_NonCombatBodySkeletonPaths")
                {
                    return true;
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }

        return false;
    }

    private static bool LooksLikeDllSkinProvider(SkinModDescriptor mod)
    {
        if (mod.RootPath == null)
        {
            return false;
        }

        var assemblyPath = SkinPackagePaths.Resolve(mod.RootPath, mod.ResourceNamespaceId, ".dll");
        try
        {
            var info = new FileInfo(assemblyPath);
            if (!info.Exists || info.Length <= 0 || info.Length > 32 * 1024 * 1024)
            {
                return false;
            }

            var bytes = File.ReadAllBytes(assemblyPath);
            var metadata = Encoding.Latin1.GetString(bytes);
            var unicodeMetadata = Encoding.Unicode.GetString(bytes);
            var usesPatchMechanism = ContainsMetadata("HarmonyLib") ||
                                     ContainsMetadata("HarmonyPatch") ||
                                     ContainsMetadata("PatchAll");
            if (!usesPatchMechanism)
            {
                return false;
            }

            var hasSkinResourcePath = new[]
            {
                "scenes/creature_visuals",
                "spineskins/",
                "screens/char_select",
                "packed/character_select",
                "events/background_scenes",
                "card_portraits",
                "card_atlas.sprites",
                "map_marker_",
                "ui/run_history"
            }.Any(path => ContainsMetadata(path, StringComparison.OrdinalIgnoreCase));
            var hasDirectCharacterPresentationPatch = HasDirectVisualHarmonyPatch(assemblyPath);
            if (!hasSkinResourcePath && !hasDirectCharacterPresentationPatch)
            {
                return false;
            }

            // References alone are not enough for the broad CardModel/AssetCache APIs: card UI
            // libraries naturally mention those names without replacing a skin. Prefer actual
            // HarmonyPatch attribute targets, which can be inspected without loading the DLL.
            // Keep a narrow string fallback for dynamically resolved creature visual patches.
            return hasDirectCharacterPresentationPatch ||
                   HasTarget("CharacterModel", "CreateVisuals") ||
                   HasTarget("MonsterModel", "CreateVisuals") ||
                   HasTarget("EventModel", "CreateBackgroundScene");

            bool HasTarget(string typeName, params string[] methodNames) =>
                ContainsMetadata(typeName) &&
                methodNames.Any(methodName => ContainsMetadata(methodName));

            bool ContainsMetadata(
                string value,
                StringComparison comparison = StringComparison.Ordinal) =>
                metadata.Contains(value, comparison) ||
                unicodeMetadata.Contains(value, comparison);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a provider replaces the character's own visual creation with the art it ships in its
    /// own package. Such a package draws the character at runtime, so the canonical files it also
    /// contains are supplements rather than the whole of what it presents. Only the patch targets an
    /// assembly declares are read; no Mod name, Workshop ID or author namespace is involved, and the
    /// assembly is never loaded or executed.
    /// </summary>
    internal static bool ReplacesCharacterVisualsAtRuntime(SkinModDescriptor mod) =>
        ReadCharacterVisualPatchEvidence(mod)?.ReplacesCharacterVisuals == true;

    /// <summary>
    /// Whether a provider draws a pickable character itself at runtime, so the canonical icons it
    /// also ships must not turn it into an icon-only supplement. Replacing the character's own
    /// visual creation counts; so does the pairing <see cref="SkinProviderPatchEvidencePolicy"/>
    /// already treats as a pickable character: a creature lifecycle hook (NCreature._Ready /
    /// SetAnimationTrigger) together with a character-select presentation patch. A package that
    /// builds its fighter on NCreature._Ready and its stage on SelectCharacter ships only the
    /// top-panel / character-select / map icons as canonical files; reducing it to an icon pack
    /// never activates its code or mounts its own files, so the player sees an empty model
    /// (Hcxmmx_TomAndJerry_Skin 1.0.1, 2026-11-30: "场景实例化 … 资源数=5" followed by
    /// "保留 0 个当前场景需要的 DLL 皮肤提供者"). Only metadata is read.
    /// </summary>
    internal static bool PresentsCharacterAtRuntime(SkinModDescriptor mod) =>
        ReadCharacterVisualPatchEvidence(mod) is { } evidence &&
        (evidence.ReplacesCharacterVisuals || evidence.DrawsPickableCharacterThroughLifecycle);

    private static CharacterVisualPatchCacheEntry? ReadCharacterVisualPatchEvidence(SkinModDescriptor mod)
    {
        if (mod.RootPath == null || !mod.HasDll)
        {
            return null;
        }

        string assemblyPath;
        try
        {
            assemblyPath = SkinPackagePaths.Resolve(mod.RootPath, mod.ResourceNamespaceId, ".dll");
        }
        catch (ArgumentException)
        {
            return null;
        }

        FileInfo info;
        try
        {
            info = new FileInfo(assemblyPath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }

        if (!info.Exists || info.Length <= 0)
        {
            return null;
        }

        lock (CharacterVisualPatchCacheSync)
        {
            if (CharacterVisualPatchCache.TryGetValue(assemblyPath, out var cached) &&
                cached.Length == info.Length &&
                cached.LastWriteTimeUtc == info.LastWriteTimeUtc)
            {
                return cached;
            }
        }

        var (replacesCharacterVisuals, drawsThroughLifecycle) = ScanCharacterVisualPatches(assemblyPath);
        var entry = new CharacterVisualPatchCacheEntry(
            info.Length,
            info.LastWriteTimeUtc,
            replacesCharacterVisuals,
            drawsThroughLifecycle);
        lock (CharacterVisualPatchCacheSync)
        {
            CharacterVisualPatchCache[assemblyPath] = entry;
        }

        return entry;
    }

    private static (bool ReplacesCharacterVisuals, bool DrawsPickableCharacterThroughLifecycle)
        ScanCharacterVisualPatches(string assemblyPath)
    {
        try
        {
            using var stream = File.OpenRead(assemblyPath);
            using var peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!peReader.HasMetadata)
            {
                return (false, false);
            }

            var reader = peReader.GetMetadataReader();
            var replacesCharacterVisuals = false;
            var hooksCreatureLifecycle = false;
            var patchesCharacterSelect = false;
            foreach (var typeHandle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(typeHandle);
                var patchMetadata = new StringBuilder();
                AppendHarmonyPatchMetadata(reader, type.GetCustomAttributes(), patchMetadata);
                foreach (var methodHandle in type.GetMethods())
                {
                    AppendHarmonyPatchMetadata(
                        reader,
                        reader.GetMethodDefinition(methodHandle).GetCustomAttributes(),
                        patchMetadata);
                }

                if (patchMetadata.Length == 0)
                {
                    continue;
                }

                var value = patchMetadata.ToString();
                replacesCharacterVisuals |= HasPatchTarget(value, "CharacterModel", "CreateVisuals");
                hooksCreatureLifecycle |= HasPatchTarget(value, "NCreature", "_Ready", "SetAnimationTrigger");
                patchesCharacterSelect |=
                    HasPatchTarget(value, "NCharacterSelectScreen", "SelectCharacter") ||
                    HasPatchTarget(value, "NCharacterSelectButton", "Init");
            }

            // A Harmony class may choose its target in TargetMethod(s) instead of the attribute
            // (Hcxmmx_TomAndJerry_Skin: AccessTools.DeclaredMethod(typeof(NCharacterSelectScreen),
            // "SelectCharacter")). The attribute then names no target, but the assembly still
            // references the screen type and names the method.
            patchesCharacterSelect |= hooksCreatureLifecycle &&
                                      ReferencesType(reader, "NCharacterSelectScreen") &&
                                      ContainsUserString(reader, "SelectCharacter");
            return (
                replacesCharacterVisuals,
                SkinProviderPatchEvidencePolicy.IsSkinEvidence(
                    replacesCharacterVisualCreation: false,
                    hooksCreatureLifecycle,
                    patchesCharacterSelect));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return (false, false);
        }

        static bool HasPatchTarget(string metadata, string typeName, params string[] members) =>
            metadata.Contains(typeName, StringComparison.Ordinal) &&
            members.Any(member => metadata.Contains(member, StringComparison.Ordinal));

        static bool ReferencesType(MetadataReader reader, string typeName) =>
            reader.TypeReferences.Any(handle =>
                reader.GetString(reader.GetTypeReference(handle).Name)
                    .Equals(typeName, StringComparison.Ordinal));

        static bool ContainsUserString(MetadataReader reader, string value)
        {
            var handle = System.Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle(1);
            while (!handle.IsNil)
            {
                if (reader.GetUserString(handle).Equals(value, StringComparison.Ordinal))
                {
                    return true;
                }

                handle = System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetNextHandle(reader, handle);
            }

            return false;
        }
    }

    private static bool HasDirectVisualHarmonyPatch(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (!peReader.HasMetadata)
        {
            return false;
        }

        var reader = peReader.GetMetadataReader();
        var hasDirectVisualTarget = false;
        var hasCreatureLifecyclePatch = false;
        var hasCharacterSelectPatch = false;
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            var patchMetadata = new StringBuilder();
            AppendHarmonyPatchMetadata(reader, type.GetCustomAttributes(), patchMetadata);
            foreach (var methodHandle in type.GetMethods())
            {
                AppendHarmonyPatchMetadata(
                    reader,
                    reader.GetMethodDefinition(methodHandle).GetCustomAttributes(),
                    patchMetadata);
            }

            if (patchMetadata.Length == 0)
            {
                continue;
            }

            var value = patchMetadata.ToString();
            hasDirectVisualTarget |= HasDirectVisualPatchTargetMetadata(value);
            // Creatures and rooms are where every additive visual Mod attaches its own actors, so
            // room hooks are not skin evidence: see SkinProviderPatchEvidencePolicy for the entry
            // point that separates a pickable character from an added companion or effect.
            hasCreatureLifecyclePatch |=
                HasPatchTarget(value, "NCreature", "_Ready", "SetAnimationTrigger");
            hasCharacterSelectPatch |=
                HasPatchTarget(value, "NCharacterSelectScreen", "SelectCharacter") ||
                HasPatchTarget(value, "NCharacterSelectButton", "Init");
        }

        if (SkinProviderPatchEvidencePolicy.IsSkinEvidence(
                hasDirectVisualTarget,
                hasCreatureLifecyclePatch,
                hasCharacterSelectPatch))
        {
            return true;
        }

        // A few framework-independent Spine packs emit the Harmony patches through a
        // reflection helper, so the target arguments are not present as HarmonyPatch metadata.
        // Keep the fallback generic: require the actual Spine skin resource namespace plus at
        // least two concrete lifecycle entry points. This does not match ordinary VFX patches
        // that only hook NCreature._Ready, and it does not depend on a provider name or ID.
        return HasRuntimeSpineSkinPatchMetadata(assemblyPath);

        static bool HasPatchTarget(string metadata, string typeName, params string[] members) =>
            metadata.Contains(typeName, StringComparison.Ordinal) &&
            members.Any(member => metadata.Contains(member, StringComparison.Ordinal));
    }

    private static bool HasRuntimeSpineSkinPatchMetadata(string assemblyPath)
    {
        try
        {
            var bytes = File.ReadAllBytes(assemblyPath);
            if (!ContainsBinaryString(bytes, "Harmony", StringComparison.OrdinalIgnoreCase) ||
                !ContainsBinaryString(bytes, "spineskins/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var lifecycleHooks = 0;
            if (ContainsBinaryString(bytes, "NCreature", StringComparison.Ordinal) &&
                ContainsBinaryString(bytes, "_Ready", StringComparison.Ordinal))
            {
                lifecycleHooks++;
            }

            if (ContainsBinaryString(bytes, "NRestSiteCharacter", StringComparison.Ordinal) &&
                ContainsBinaryString(bytes, "_Ready", StringComparison.Ordinal))
            {
                lifecycleHooks++;
            }

            if (ContainsBinaryString(bytes, "NMerchantRoom", StringComparison.Ordinal) &&
                ContainsBinaryString(bytes, "AfterRoomIsLoaded", StringComparison.Ordinal))
            {
                lifecycleHooks++;
            }

            return lifecycleHooks >= 2;
        }
        catch
        {
            return false;
        }

        static bool ContainsBinaryString(
            byte[] bytes,
            string value,
            StringComparison comparison)
        {
            var ascii = Encoding.Latin1.GetString(bytes);
            if (ascii.Contains(value, comparison))
            {
                return true;
            }

            // User strings in some third-party assemblies are UTF-16 blobs at an odd byte
            // offset, so decoding the entire file as UTF-16 can miss them. Search the encoded
            // byte sequence directly as well.
            var utf16 = Encoding.Unicode.GetBytes(value);
            return bytes.AsSpan().IndexOf(utf16) >= 0;
        }
    }

    internal static bool HasDirectVisualPatchTargetMetadata(string value)
    {
        return HasPatchTarget(value, "CharacterModel", "CreateVisuals", "CharacterSelectIcon", "IconTexture") ||
               HasPatchTarget(value, "MonsterModel", "CreateVisuals") ||
               HasPatchTarget(value, "EventModel", "CreateBackgroundScene", "MapIcon", "RunHistoryIcon") ||
               HasPatchTarget(value, "NMerchantButton", "_Ready", "MerchantVisual", "SetSkin") ||
               HasPatchTarget(value, "NMerchantHand", "_Ready", "skeleton") ||
               HasPatchTarget(value, "CardModel", "Portrait", "PortraitPath") ||
               HasPatchTarget(value, "AssetCache", "GetScene", "GetTexture2D", "GetAsset") ||
               HasPatchTarget(value, "AtlasManager", "GetSprite", "LoadAtlas");

        static bool HasPatchTarget(string metadata, string typeName, params string[] members) =>
            metadata.Contains(typeName, StringComparison.Ordinal) &&
            members.Any(member => metadata.Contains(member, StringComparison.Ordinal));
    }

    private static void AppendHarmonyPatchMetadata(
        MetadataReader reader,
        CustomAttributeHandleCollection attributes,
        StringBuilder destination)
    {
        foreach (var attributeHandle in attributes)
        {
            var attribute = reader.GetCustomAttribute(attributeHandle);
            if (!GetAttributeTypeName(reader, attribute.Constructor)
                    .Equals("HarmonyPatch", StringComparison.Ordinal))
            {
                continue;
            }

            var bytes = reader.GetBlobBytes(attribute.Value);
            destination.Append(Encoding.UTF8.GetString(bytes));
            destination.Append('\n');
        }
    }

    private static string GetAttributeTypeName(MetadataReader reader, EntityHandle constructor)
    {
        EntityHandle typeHandle;
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                typeHandle = reader.GetMemberReference((MemberReferenceHandle)constructor).Parent;
                break;
            case HandleKind.MethodDefinition:
                typeHandle = reader.GetMethodDefinition((MethodDefinitionHandle)constructor)
                    .GetDeclaringType();
                break;
            default:
                return string.Empty;
        }

        return typeHandle.Kind switch
        {
            HandleKind.TypeDefinition => reader.GetString(
                reader.GetTypeDefinition((TypeDefinitionHandle)typeHandle).Name),
            HandleKind.TypeReference => reader.GetString(
                reader.GetTypeReference((TypeReferenceHandle)typeHandle).Name),
            _ => string.Empty
        };
    }

    public bool IsRuntimeProviderOption(string groupId, string optionId)
    {
        return Groups.FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase))?
            .IsRuntimeProvider == true;
    }

    public bool TryGetSelectedFrameworkContract(
        string groupId,
        string? optionId,
        out FrameworkCharacterSkinContract contract)
    {
        contract = Groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option => option.Id.Equals(
                optionId,
                StringComparison.OrdinalIgnoreCase))?
            .FrameworkContract!;
        return contract != null;
    }

    public bool ProviderUsesManagedCharacterScene(string groupId, string optionId)
    {
        var providerId = ResolveVisualProviderId(optionId);
        if (!_managedGodotScriptProviders.Contains(providerId))
        {
            return false;
        }

        var option = Groups.FirstOrDefault(group =>
                group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate =>
                candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        return option?.Assets.Keys.Any(path =>
        {
            var scene = CreatureVisualSceneRegex().Match(path);
            return scene.Success &&
                   scene.Groups[1].Value.Equals(groupId, StringComparison.OrdinalIgnoreCase);
        }) == true;
    }

    public bool ProviderUsesManagedGodotScripts(string optionId) =>
        _managedGodotScriptProviders.Contains(ResolveVisualProviderId(optionId));

    /// <summary>
    /// A provider can contain selectable cards and still have an independently useful scene
    /// behaviour layer (for example a Spine scene with click/drag hit boxes).  This is separate
    /// from the full-runtime classification: card resources remain owned by Skin Changer, while
    /// the provider's input/animation scripts are enabled only while one of its visual groups is
    /// selected.
    /// </summary>
    public bool ProviderUsesInteractiveRuntime(string optionId) =>
        _interactiveRuntimeProviders.Contains(ResolveVisualProviderId(optionId));

    public bool ProviderUsesDirectCharacterRuntime(string optionId) =>
        _directCharacterRuntimeProviders.Contains(ResolveVisualProviderId(optionId));

    public bool ProviderUsesNoPckDirectCharacterRuntime(string optionId) =>
        _noPckDirectCharacterRuntimeProviders.Contains(ResolveVisualProviderId(optionId));

    internal IReadOnlySet<string> NoPckDirectCharacterRuntimeProviders =>
        _noPckDirectCharacterRuntimeProviders;

    public IReadOnlySet<string> GetSelectedDirectCharacterRuntimeProviders(
        IReadOnlyDictionary<string, string> selections) =>
        _directCharacterRuntimeProviders
            .Where(providerId => _groups.Any(group =>
                selections.TryGetValue(group.Id, out var selectedId) &&
                SelectionUsesProvider(group.Id, selectedId, providerId)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Providers with scene behaviour or managed Godot scripts must keep their exported package
    /// intact. Splitting only the selected scene into an alias overlay can strand public atlas,
    /// skeleton and script references that are resolved dynamically at runtime.
    /// </summary>
    public bool ProviderRequiresCoherentRuntimePackage(string providerId) =>
        ProviderUsesFullRuntime(providerId) ||
        ProviderUsesInteractiveRuntime(providerId) ||
        ProviderUsesManagedGodotScripts(providerId) ||
        ProviderUsesDirectCharacterRuntime(providerId);

    public IReadOnlySet<string> GetSelectedInteractiveRuntimeProviders(
        IReadOnlyDictionary<string, string> selections) =>
        _groups
            .Where(group => selections.TryGetValue(group.Id, out var selectedId))
            .Select(group => ResolveGroupVisualProviderId(group.Id, selections[group.Id]))
            .Where(providerId => ProviderUsesInteractiveRuntime(providerId) ||
                ProviderUsesInstanceAnimation(providerId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // This package only animates sprites already created from its private textures.
    // Its scenes belong to the selected model's runtime alias, including in the Bestiary.
    internal bool ProviderUsesInstanceAnimation(string optionId) =>
        _instanceAnimationProviders.Contains(ResolveVisualProviderId(optionId));

    /// <summary>
    /// Some DLL providers expose one statically discoverable replacement profile per monster.
    /// Skin Changer can keep their shared behaviour layer active while routing the provider's own
    /// IsEnabled(profile) decision back to the independently selected monster group.
    /// </summary>
    public bool ProviderUsesScopedMonsterRuntime(string optionId) =>
        _scopedMonsterRuntimeProviders.Contains(ResolveVisualProviderId(optionId));

    /// <summary>
    /// Every layered combat background a package ships: a shell scene plus its layer scenes.
    /// CZN keeps them under its private <c>battlefields/</c> folders; other packs may ship the
    /// game's canonical <c>scenes/backgrounds/&lt;title&gt;/</c> layout. BackgroundSkinService lists
    /// all of them so one act can borrow any other act's or pack's background.
    /// </summary>
    public IReadOnlyList<BackgroundPackCandidate> FindBackgroundPackCandidates()
    {
        var result = new List<BackgroundPackCandidate>();
        foreach (var index in _cosmeticIndexes)
        {
            if (index.Mod.HasDll is false && index.Mod.PckPath == null)
            {
                continue;
            }

            var paths = index.Archive.Paths;
            var shells = new List<BackgroundPackShell>();
            foreach (var rawShellPath in paths.Where(path =>
                         IsScenePath(path, "_background.tscn")))
            {
                // Combat backgrounds can live in the game's canonical folder or in the mod's own
                // namespace (LibraryOfRuina/scenes/backgrounds, ArknightsBoss/scenes/backgrounds,
                // CZN battlefields). Ancient/merchant/event art uses animations/backgrounds or
                // scenes/events, which must not be treated as a battle background.
                if (!IsBattleBackgroundLocation(rawShellPath))
                {
                    continue;
                }

                var shellPath = StripRemap(rawShellPath);
                var title = Path.GetFileNameWithoutExtension(shellPath);
                if (!title.EndsWith("_background", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                title = title[..^"_background".Length];
                var directory = shellPath[..shellPath.LastIndexOf('/')];
                var layers = paths
                    .Where(path => path.StartsWith(
                            directory + "/layers/",
                            StringComparison.OrdinalIgnoreCase) &&
                        IsScenePath(path, ".tscn"))
                    .Select(StripRemap)
                    .ToArray();
                if (layers.Length == 0)
                {
                    continue;
                }

                shells.Add(new BackgroundPackShell(title, shellPath, layers));
            }

            if (shells.Count == 0)
            {
                continue;
            }

            result.Add(new BackgroundPackCandidate(index.Mod.Id, index.Mod.Name, shells));
        }

        return result;
    }

    /// <summary>
    /// Exported packages may store a scene as <c>name.tscn.remap</c> (plus the compiled .scn)
    /// instead of the source .tscn, so scene checks must accept both forms.
    /// </summary>
    /// <summary>
    /// Any folder named "backgrounds" can hold a battle backdrop; providers use very different
    /// layouts (TheShame/backgrounds, Mod/scenes/backgrounds, CZN/battlefields). Exclude the
    /// non-combat art trees that also contain "background".
    /// </summary>
    internal static bool IsBattleBackgroundLocation(string path)
    {
        var lower = path.ToLowerInvariant();
        foreach (var excluded in NonCombatBackgroundSegments)
        {
            if (lower.Contains(excluded, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return lower.Contains("/backgrounds/", StringComparison.Ordinal) ||
               lower.Contains("/battlefields/", StringComparison.Ordinal);
    }

    private static readonly string[] NonCombatBackgroundSegments =
    [
        "/animations/",
        "/events/",
        "/event/",
        "merchant",
        "ancient",
        "neow",
        "/ui/",
        "map_bgs",
        "/map/",
        "icon",
        "portrait",
        "/cards/",
        "treasure",
        "chest",
        "/rest/",
        "rest_site"
    ];

    internal static bool IsScenePath(string path, string suffix) =>
        path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(suffix + ".remap", StringComparison.OrdinalIgnoreCase);

    internal static string StripRemap(string path) =>
        path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)
            ? path[..^".remap".Length]
            : path;

    public IReadOnlyList<string> GetProviderResourcePackPaths(string optionId) =>
        GetIndexedProviderResourcePackPaths(optionId).Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal IReadOnlyList<string> GetIndexedProviderResourcePackPaths(string optionId)
    {
        var providerId = ResolveVisualProviderId(optionId);
        return _cosmeticIndexes
            .Where(index => index.Mod.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase))
            .Select(index => index.Archive.Path)
            .ToArray();
    }

    internal bool ProviderArchiveContainsFiles(
        string groupId, string optionId, string firstPath, string secondPath) =>
        TryGetVisualProviderId(groupId, optionId, out var providerId) &&
        _cosmeticIndexes.Any(index => index.Mod.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase) &&
            index.Archive.Contains(firstPath) && index.Archive.Contains(secondPath));

    public IReadOnlyList<string> GetRuntimeProviderGroups(string optionId)
    {
        var providerId = ResolveVisualProviderId(optionId);
        return _groups
            .Where(group => group.Options.Any(option =>
                option.EffectiveProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase)))
            .Select(group => group.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// 被选中在"玩家一进游戏就会看到的界面"上的运行时提供者——也就是主角与随从的外观。
    /// 启动阶段只同步初始化这一批（角色选人界面紧跟着就要画出来）；怪物、先古、事件和卡牌
    /// 的提供者等到进入它们所属的场景时再由场景范围激活，或在菜单出来以后后台预热，
    /// 见 <see cref="Core.ProviderActivationSchedulePolicy"/>。
    /// </summary>
    public IReadOnlySet<string> GetFirstScreenRuntimeProviders()
    {
        var providers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in _groups)
        {
            if (!IsCompanionGroup(group.Id) && !IsCharacterAppearanceGroup(group.Id))
            {
                continue;
            }

            foreach (var option in group.Options)
            {
                if (option.IsRuntimeProvider)
                {
                    providers.Add(ResolveVisualProviderId(option.EffectiveProviderId));
                }
            }
        }

        return providers;
    }

    public IReadOnlyList<string> GetScopedMonsterRuntimeProviderGroups(string optionId) =>
        _scopedMonsterRuntimeProviderGroups.GetValueOrDefault(optionId) ?? [];

    public IReadOnlySet<string> GetSelectedScopedMonsterRuntimeProviders(
        IReadOnlyDictionary<string, string> selections) =>
        _scopedMonsterRuntimeProviders
            .Where(providerId => _scopedMonsterRuntimeProviderGroups[providerId].Any(groupId =>
                selections.TryGetValue(groupId, out var selectedId) &&
                SelectionUsesProvider(groupId, selectedId, providerId)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public string? ResolveManagedMonsterGroupId(string monsterId)
    {
        var monsterToken = NormalizeResourceToken(monsterId);
        return _groups.FirstOrDefault(group =>
            NormalizeResourceToken(group.Id).Equals(monsterToken, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>
    /// A DLL-backed provider that owns visual groups is an inseparable cosmetic runtime bundle.
    /// Its selectable card resources remain independently owned by Skin Changer; only the
    /// non-resource behaviour layer is enabled. A provider that spans several visual groups is
    /// activated only when all of those groups select it, so its original callbacks cannot force a
    /// partially selected character, companion or monster skin.
    /// </summary>
    public bool ProviderUsesFullRuntime(string optionId) =>
        _fullRuntimeProviders.Contains(ResolveVisualProviderId(optionId));

    public IReadOnlyList<string> GetFullRuntimeProviderGroups(string optionId) =>
        _fullRuntimeProviderGroups.GetValueOrDefault(ResolveVisualProviderId(optionId)) ?? [];

    /// <summary>
    /// True when a provider is currently chosen only through companion (summon) groups, i.e. every
    /// non-companion group it can serve is drawn by another provider.
    ///
    /// Such a pack may still be required for the summon's own private assets, but its complete PCK
    /// must never be promoted to the top of Godot's pack stack: skin packs that cover a summon
    /// usually ship the owner character's resources too, and promoting the pack made the summon's
    /// skin shadow whatever the player selected for the character (choosing the Orchis Osty turned
    /// every Necrobinder skin into Orchis). The group's own asset mapping still mounts exactly the
    /// summon files through the correction overlay.
    /// </summary>
    public bool IsCompanionOnlyProviderSelection(
        string providerId,
        IReadOnlyDictionary<string, string> selections) =>
        IsCompanionOnlyProviderSelection(providerId, [selections]);

    /// <summary>
    /// Evaluates companion-only status across all active player selection maps (local config plus
    /// any manually overridden teammates). If this machine uses pack B only as a companion while
    /// manually assigning pack B to a teammate's body, pack B has a non-companion owner and must
    /// remain eligible for runtime activation.
    /// </summary>
    public bool IsCompanionOnlyProviderSelection(
        string providerId,
        IEnumerable<IReadOnlyDictionary<string, string>> selectionSets)
    {
        var maps = selectionSets as IReadOnlyCollection<IReadOnlyDictionary<string, string>> ??
                   selectionSets.ToArray();
        // Derived from the selections themselves rather than from the provider's owned-group list:
        // some packs (Orchis) advertise only the owner character in their runtime group table while
        // still shipping summon assets, and that made this check return false exactly when the pack
        // was chosen through the summon only.
        var usedByCompanion = Groups
            .Where(group => IsCompanionGroup(group.Id))
            .Any(group => maps.Any(selections =>
                selections.TryGetValue(group.Id, out var companionSelection) &&
                SelectionUsesProvider(group.Id, companionSelection, providerId)));
        if (!usedByCompanion)
        {
            return false;
        }

        return Groups
            .Where(group => !IsCompanionGroup(group.Id))
            .All(group => maps.All(selections =>
                !selections.TryGetValue(group.Id, out var selectedId) ||
                !SelectionUsesProvider(group.Id, selectedId, providerId)));
    }

    public bool IsCharacterAppearanceGroup(string groupId)
    {
        var group = Groups.FirstOrDefault(candidate =>
            candidate.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        return group != null && (CharacterSkinCompositionPolicy.CanComposeCharacterGroup(
            _characterAppearanceGroupIds.Contains(group.Id),
            group.Options.Any(IsCharacterAppearanceOption),
            group.Options.Any(option => option.IsRuntimeProvider)) || HasModCharacterSkins(group.Id));
    }

    public bool IsFullRuntimeProviderFullySelected(
        string optionId,
        IReadOnlyDictionary<string, string> selections)
    {
        var providerId = ResolveVisualProviderId(optionId);
        if (!_fullRuntimeProviderGroups.TryGetValue(providerId, out var groupIds) || groupIds.Count == 0)
        {
            return false;
        }

        if (groupIds.All(IsMerchantAppearanceGroup))
            return groupIds.Any(groupId => selections.TryGetValue(groupId, out var id) && SelectionUsesProvider(groupId, id, providerId));

        return groupIds.All(groupId =>
            selections.TryGetValue(groupId, out var selectedId) &&
            SelectionUsesProvider(groupId, selectedId, providerId));
    }

    public IReadOnlySet<string> GetFullySelectedFullRuntimeProviders(
        IReadOnlyDictionary<string, string> selections) =>
        _fullRuntimeProviders
            .Where(providerId => IsFullRuntimeProviderFullySelected(providerId, selections))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 与 <see cref="GetFullySelectedFullRuntimeProviders"/> 相同，但把随从分组视为"不需要"。
    ///
    /// 只给"要不要激活这个提供者的运行时行为"用（例如 Orchis 的选人背景动画）：
    /// 玩家把骨妹皮肤设成 Orchis、奥斯提用别的皮肤时，它的背景动画也应该播。
    /// **不要**用它做选项过滤/选择事务，那个必须按原判定，否则会把角色皮肤选项清空。
    /// </summary>
    public IReadOnlySet<string> GetFullySelectedFullRuntimeProvidersIgnoringCompanions(
        IReadOnlyDictionary<string, string> selections) =>
        _fullRuntimeProviders
            .Where(providerId => IsFullRuntimeProviderSelectedIgnoringCompanions(providerId, selections))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool IsFullRuntimeProviderSelectedIgnoringCompanions(
        string providerId,
        IReadOnlyDictionary<string, string> selections)
    {
        if (!_fullRuntimeProviderGroups.TryGetValue(providerId, out var groupIds) || groupIds.Count == 0)
        {
            return false;
        }

        if (groupIds.All(IsMerchantAppearanceGroup))
            return IsFullRuntimeProviderFullySelected(providerId, selections);

        var relevant = groupIds.Where(groupId => !IsCompanionGroup(groupId)).ToArray();
        return relevant.Length > 0 && relevant.All(groupId =>
            selections.TryGetValue(groupId, out var selectedId) &&
            SelectionUsesProvider(groupId, selectedId, providerId));
    }

    /// <summary>
    /// Resolves the visual provider ID for a specific (group, option) choice. A text-only event
    /// option has no visual ownership in that event group even when the same mod is a full-runtime
    /// DLL provider elsewhere, so it returns <see cref="BaseOptionId"/> for visual linking/swapping.
    /// </summary>
    public string ResolveGroupVisualProviderId(string groupId, string? optionId) =>
        string.IsNullOrWhiteSpace(optionId) ||
        optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
        IsEventOptionTextOnly(groupId, optionId)
            ? BaseOptionId
            : ResolveVisualProviderId(optionId);

    public IReadOnlyDictionary<string, string> BuildVisualSelectionTransaction(
        string groupId,
        string optionId,
        IReadOnlyDictionary<string, string> selections) =>
        BuildVisualSelectionTransaction(groupId, optionId, selections, emitAuditLog: true);

    internal IReadOnlyDictionary<string, string> BuildVisualSelectionTransaction(
        string groupId,
        string optionId,
        IReadOnlyDictionary<string, string> selections,
        bool emitAuditLog)
    {
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (IsMerchantAppearanceGroup(groupId) || CultistHurtSkin.IsIndividualGroup(groupId))
        {
            updates[groupId] = optionId;
            return updates;
        }

        var requestedProviderId = ResolveGroupVisualProviderId(groupId, optionId);
        var isCompanion = IsCompanionGroup(groupId);
        var targetGroupIds = RuntimeProviderScopePolicy.ResolveCharacterSelectionTargets(
            ProviderUsesFullRuntime(requestedProviderId),
            GetFullRuntimeProviderGroups(requestedProviderId),
            groupId);
        var displacedProviders = targetGroupIds
            .Select(targetGroupId => selections.TryGetValue(targetGroupId, out var selectedId)
                ? ResolveGroupVisualProviderId(targetGroupId, selectedId)
                : null)
            .Where(providerId =>
                providerId != null &&
                ProviderUsesFullRuntime(providerId) &&
                !providerId.Equals(requestedProviderId, StringComparison.OrdinalIgnoreCase))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
        List<(string OwnedGroupId, string DisplacedProviderId)>? displacedAuditEntries = null;
        foreach (var displacedProviderId in displacedProviders)
        {
            foreach (var ownedGroupId in GetFullRuntimeProviderGroups(displacedProviderId))
            {
                // 随从分组不参与全量提供者的"整包退回"：切主人皮肤不能顺带重置奥斯提。
                if (IsCompanionGroup(ownedGroupId) || IsMerchantAppearanceGroup(ownedGroupId))
                {
                    continue;
                }

                if (selections.TryGetValue(ownedGroupId, out var selectedId) &&
                    SelectionUsesProvider(ownedGroupId, selectedId, displacedProviderId))
                {
                    // 全量运行时提供者是原子选择：被接管的提供者必须在它拥有的每个分组退回，
                    // 否则它的激活门槛（所有分组同时选中）永远满足不了。同分组自身替换随后会
                    // 被 updates[groupId] = optionId 覆写，因此只记录非触发分组的真实退回日志。
                    updates[ownedGroupId] = BaseOptionId;
                    if (emitAuditLog && !ownedGroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase))
                    {
                        displacedAuditEntries ??= [];
                        displacedAuditEntries.Add((ownedGroupId, displacedProviderId));
                    }
                }
            }
        }

        updates[groupId] = optionId;
        // 随从是独立选择：选随从绝不联动主人；选主人也绝不联动随从。
        if (!isCompanion && ProviderUsesFullRuntime(requestedProviderId))
        {
            foreach (var ownedGroupId in GetFullRuntimeProviderGroups(requestedProviderId))
            {
                if (ownedGroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase) ||
                    IsCompanionGroup(ownedGroupId) || IsMerchantAppearanceGroup(ownedGroupId))
                {
                    continue;
                }

                var ownedOption = _groups.First(group => group.Id.Equals(
                        ownedGroupId,
                        StringComparison.OrdinalIgnoreCase))
                    .Options.FirstOrDefault(candidate =>
                        !candidate.IsComposition &&
                        candidate.EffectiveProviderId.Equals(
                            requestedProviderId,
                            StringComparison.OrdinalIgnoreCase));
                if (ownedOption != null)
                {
                    if (emitAuditLog)
                    {
                        ModLog.Info(
                            $"全量运行时提供者 {requestedProviderId} 同步应用到分组 {ownedGroupId}（选择 {groupId} 时）。");
                    }
                    updates[ownedGroupId] = ownedOption.Id;
                }
            }
        }

        if (displacedAuditEntries != null)
        {
            foreach (var (ownedGroupId, displacedProviderId) in displacedAuditEntries)
            {
                if (updates.TryGetValue(ownedGroupId, out var finalOptionId) &&
                    finalOptionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
                {
                    ModLog.Info(
                        $"分组 {ownedGroupId} 的皮肤 {displacedProviderId} 被 {requestedProviderId} 接管，退回原版。触发分组：{groupId}。");
                }
            }
        }

        // A shared-animation family (decimillipede / kaiser_crab / bowlbug) is stored as one
        // canonical directory group, but the game also exposes per-model placeholder groups.
        // Selecting the canonical group must drive every sibling group atomically; otherwise the
        // bestiary switches one segment (or the tiny rocket/crusher scene) and leaves the rest
        // on the old skin.
        if (SharedAnimationSiblingGroups.TryGetValue(groupId, out var siblingGroupIds))
        {
            var selectedOption = _groups
                .FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
                .Options.FirstOrDefault(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            foreach (var siblingGroupId in siblingGroupIds)
            {
                if (siblingGroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase) ||
                    updates.ContainsKey(siblingGroupId))
                {
                    continue;
                }

                var sibling = _groups.FirstOrDefault(group =>
                    group.Id.Equals(siblingGroupId, StringComparison.OrdinalIgnoreCase));
                if (sibling == null)
                {
                    continue;
                }

                if (optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
                {
                    updates[sibling.Id] = BaseOptionId;
                    continue;
                }

                var siblingOption = sibling.Options.FirstOrDefault(option =>
                    !option.IsComposition &&
                    (option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase) ||
                     (selectedOption != null &&
                      option.EffectiveProviderId.Equals(
                          selectedOption.EffectiveProviderId,
                          StringComparison.OrdinalIgnoreCase) &&
                      option.Name.Equals(selectedOption.Name, StringComparison.Ordinal))));
                if (siblingOption != null)
                {
                    updates[sibling.Id] = siblingOption.Id;
                    ModLog.Info($"共享骨骼分组 {groupId} 的 {optionId} 同步应用到 {sibling.Id}。");
                }
            }
        }

        if (!CompanionGroups.Any(pair => updates.ContainsKey(pair.Owner) || updates.ContainsKey(pair.Companion)))
            return updates;

        var workingSelections = new Dictionary<string, string>(selections, StringComparer.OrdinalIgnoreCase);
        foreach (var update in updates) workingSelections[update.Key] = update.Value;
        foreach (var update in BuildCompanionSelectionUpdates(workingSelections, updates.Keys))
            updates[update.Key] = update.Value;

        return updates;
    }

    public IReadOnlyDictionary<string, string> BuildCompanionSelectionUpdates(
        IReadOnlyDictionary<string, string> selections,
        IEnumerable<string>? affectedGroups = null)
    {
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!CompanionAutoFollow)
        {
            // 玩家已经手动选过随从外观：随从与主人彻底解耦，不再互相推导。
            return updates;
        }
        var affected = affectedGroups?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (ownerId, companionId) in CompanionGroups)
        {
            if (affected != null && !affected.Contains(ownerId) && !affected.Contains(companionId)) continue;
            var owner = _groups.FirstOrDefault(group => group.Id.Equals(ownerId, StringComparison.OrdinalIgnoreCase));
            var companion = _groups.FirstOrDefault(group => group.Id.Equals(companionId, StringComparison.OrdinalIgnoreCase));
            if (owner == null || companion == null) continue;
            updates[companion.Id] = ResolveCompanionSelection(
                owner, selections.GetValueOrDefault(owner.Id) ?? BaseOptionId, companion);
        }
        return updates;
    }

    internal string ResolveCompanionOptionForOwner(
        string ownerGroupId,
        string ownerOptionId,
        string companionGroupId)
    {
        var owner = _groups.FirstOrDefault(group =>
            group.Id.Equals(ownerGroupId, StringComparison.OrdinalIgnoreCase));
        var companion = _groups.FirstOrDefault(group =>
            group.Id.Equals(companionGroupId, StringComparison.OrdinalIgnoreCase));
        if (owner == null || companion == null)
        {
            return BaseOptionId;
        }

        return ResolveCompanionSelection(owner, ownerOptionId, companion);
    }

    private string ResolveCompanionSelection(SkinGroup owner, string ownerOptionId, SkinGroup companion)
    {
        var ownerOption = owner.Options.FirstOrDefault(option => option.Id.Equals(
            ownerOptionId, StringComparison.OrdinalIgnoreCase));
        if (ownerOption == null || ownerOptionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
            return BaseOptionId;

        var sourceIds = GetCompositionSourceOptionIds(owner.Id, ownerOptionId)
            .Select(sourceId => owner.Options.FirstOrDefault(option => !option.IsComposition &&
                option.Id.Equals(sourceId, StringComparison.OrdinalIgnoreCase)))
            .Where(option => option != null)
            .Select(source => companion.Options.FirstOrDefault(option => !option.IsComposition &&
                                  option.Id.Equals(source!.Id, StringComparison.OrdinalIgnoreCase)) ??
                              companion.Options.FirstOrDefault(option => !option.IsComposition &&
                                  option.EffectiveProviderId.Equals(source!.EffectiveProviderId, StringComparison.OrdinalIgnoreCase)))
            .Where(option => option != null)
            .Select(option => option!.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (sourceIds.Count == 0) return BaseOptionId;
        if (sourceIds.Count == 1) return sourceIds[0];

        // Use the same priority/asset merge as the owner, without persisting a second editable
        // composition. Its lifetime follows the owner (saved versus multiplayer session).
        var id = (ownerOption.IsSessionComposition ? "companion:session:" : "companion:saved:") +
                 CharacterSkinCompositionPolicy.CreateSessionId(companion.Id, sourceIds);
        if (companion.Options.Any(option => option.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) return id;
        var composition = new CharacterSkinComposition
        {
            Id = id, GroupId = companion.Id, Name = ownerOption.Name, SourceOptionIds = sourceIds
        };
        if (!TryBuildCompositionOption(companion, composition, ownerOption.IsSessionComposition, out var merged))
            return BaseOptionId;
        companion.Options.Add(merged);
        return id;
    }

    public string ResolveVisualProviderId(string optionOrProviderId)
    {
        if (string.IsNullOrWhiteSpace(optionOrProviderId))
        {
            return optionOrProviderId;
        }

        return _groups.SelectMany(group => group.Options)
                   .FirstOrDefault(option => option.Id.Equals(
                       optionOrProviderId,
                       StringComparison.OrdinalIgnoreCase))?
                   .EffectiveProviderId ?? optionOrProviderId;
    }

    public string ResolveStoredVisualSelectionId(string groupId, string selectionId)
    {
        var group = _groups.FirstOrDefault(candidate => candidate.Id.Equals(
            groupId,
            StringComparison.OrdinalIgnoreCase));
        if (group == null || group.Options.Any(option => option.Id.Equals(
                selectionId,
                StringComparison.OrdinalIgnoreCase)))
        {
            return selectionId;
        }

        foreach (var option in group.Options)
        {
            var identity = FindProviderIdentity(option.EffectiveProviderId);
            if (identity != null && ProviderInstanceIdentityPolicy.IsOptionSelectionAlias(
                    identity.ManifestId,
                    identity.InstanceId,
                    option.Id,
                    selectionId))
            {
                return option.Id;
            }
        }

        return selectionId;
    }

    public string ResolveStoredCardSelectionId(string groupId, string selectionId)
    {
        var group = _cardGroups.FirstOrDefault(candidate => candidate.Id.Equals(
            groupId,
            StringComparison.OrdinalIgnoreCase));
        if (group == null || group.Options.Any(option => option.Id.Equals(
                selectionId,
                StringComparison.OrdinalIgnoreCase)))
        {
            return selectionId;
        }

        foreach (var option in group.Options)
        {
            if (option.IsExternalSignature)
            {
                continue;
            }

            var identity = FindProviderIdentity(option.ProviderId ?? option.Id);
            if (identity != null && ProviderInstanceIdentityPolicy.IsOptionSelectionAlias(
                    identity.ManifestId,
                    identity.InstanceId,
                    option.Id,
                    selectionId))
            {
                return option.Id;
            }
        }

        return selectionId;
    }

    public string ResolveStoredProviderId(
        string providerId,
        IReadOnlySet<string>? allowedProviderIds = null)
    {
        if (_providerInstanceIdentities.Any(identity =>
                identity.InstanceId.Equals(providerId, StringComparison.OrdinalIgnoreCase) &&
                (allowedProviderIds == null || allowedProviderIds.Contains(identity.InstanceId))))
        {
            return providerId;
        }

        foreach (var identity in _providerInstanceIdentities)
        {
            if (allowedProviderIds != null && !allowedProviderIds.Contains(identity.InstanceId))
            {
                continue;
            }

            if (ProviderInstanceIdentityPolicy.IsOptionSelectionAlias(
                    identity.ManifestId,
                    identity.InstanceId,
                    identity.InstanceId,
                    providerId))
            {
                return identity.InstanceId;
            }
        }

        return providerId;
    }

    private ProviderInstanceIdentity? FindProviderIdentity(string providerId) =>
        _providerInstanceIdentities.FirstOrDefault(identity => identity.InstanceId.Equals(
            providerId,
            StringComparison.OrdinalIgnoreCase));

    private bool SelectionUsesProvider(
        string groupId,
        string selectionId,
        string providerId) =>
        _groups.FirstOrDefault(group => group.Id.Equals(
                groupId,
                StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option => option.Id.Equals(
                selectionId,
                StringComparison.OrdinalIgnoreCase))?
            .EffectiveProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase) == true;

    public bool SelectionUsesVisualProvider(
        string groupId,
        string selectionId,
        string providerId) =>
        SelectionUsesProvider(
            groupId,
            selectionId,
            ResolveVisualProviderId(providerId));

    public bool IsResourceBackedOption(string groupId, string optionId)
    {
        var option = Groups.FirstOrDefault(group =>
                group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option =>
                option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        return option is { Assets.Count: > 0 } || option?.ManagedMonsterScene != null;
    }

    /// <summary>
    /// True when the option ships its own file for this canonical resource path. A code-driven
    /// (framework) provider patches the game's getters instead of shipping canonical files, so it
    /// has no entry here - which is exactly what tells the Skin Changer that it has nothing to take
    /// over and must leave the provider's own result in place.
    /// </summary>
    public bool SelectedOptionProvidesResource(
        string groupId,
        string optionId,
        string resourcePath)
    {
        if (string.IsNullOrWhiteSpace(resourcePath))
        {
            return false;
        }

        var option = Groups.FirstOrDefault(group =>
                group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate =>
                candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (option == null || option.Assets.Count == 0)
        {
            return false;
        }

        if (option.Assets.ContainsKey(resourcePath))
        {
            return true;
        }

        var normalized = NormalizeTakeoverPath(resourcePath);
        return option.Assets.Keys.Any(key =>
            key.Equals(resourcePath, StringComparison.OrdinalIgnoreCase) ||
            NormalizeTakeoverPath(key).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Reads one file out of the package's own PCK by its path relative to the resource root (for
    /// example <c>portrait_palettes/1/s1_run_icon.png</c>). Used for per-variant portraits, which are
    /// raw PNGs inside the pack and may not exist under the mounted <c>res://</c> namespace.
    /// </summary>
    /// <summary>
    /// True only when the selected provider's own pack ships <paramref name="relativePath"/>.
    /// Unlike <see cref="ReadProviderFile"/> this ignores the game's own archives and our cached
    /// overlay packs: those contain the canonical <c>char_select_bg_&lt;character&gt;.tscn</c> for every
    /// character, so using them as evidence would make every skin look like it ships a background.
    /// </summary>
    public bool ProviderShipsFile(string groupId, string optionId, string relativePath)
    {
        try
        {
            var option = Groups.FirstOrDefault(group =>
                    group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
                .Options.FirstOrDefault(candidate =>
                    candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            var root = GetAssetRootDirectory(groupId, optionId);
            if (option == null || string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            var archivePath = root.TrimEnd('/') + "/" + relativePath.TrimStart('/');
            if (archivePath.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            {
                archivePath = archivePath["res://".Length..];
            }

            foreach (var asset in option.Assets.Values)
            {
                foreach (var file in asset.Files)
                {
                    if (file.IsInline || !file.Archive.Contains(archivePath))
                    {
                        continue;
                    }

                    var archivePathOnDisk = file.Archive.Path ?? string.Empty;
                    if (archivePathOnDisk.EndsWith("SlayTheSpire2.pck", StringComparison.OrdinalIgnoreCase) ||
                        archivePathOnDisk.Contains("\\cache\\", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public byte[]? ReadProviderFile(string groupId, string optionId, string relativePath)
    {
        try
        {
            var option = Groups.FirstOrDefault(group =>
                    group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
                .Options.FirstOrDefault(candidate =>
                    candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            var root = GetAssetRootDirectory(groupId, optionId);
            if (option == null || string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var archivePath = root.TrimEnd('/') + "/" + relativePath.TrimStart('/');
            if (archivePath.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            {
                archivePath = archivePath["res://".Length..];
            }

            foreach (var asset in option.Assets.Values)
            {
                foreach (var file in asset.Files)
                {
                    if (file.IsInline)
                    {
                        continue;
                    }

                    if (file.Archive.Contains(archivePath))
                    {
                        return file.Archive.ReadFile(archivePath);
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    public string? GetRuntimeImagePath(string groupId, string optionId)
    {
        return Groups.FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase))?
            .RuntimeImagePath;
    }

    /// <summary>
    /// The package's own resource root for one option (for example
    /// <c>res://joanofarcironcladhpwear</c>), derived from any asset it ships for stage 1. Used to find
    /// the per-variant portrait folders (<c>portrait_palettes/&lt;variant&gt;/s&lt;stage&gt;_*_icon.png</c>)
    /// that the pack itself would have used.
    /// </summary>
    public string? GetAssetRootDirectory(string groupId, string optionId)
    {
        var option = Groups.FirstOrDefault(group =>
                group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate =>
                candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (option == null)
        {
            return null;
        }

        foreach (var asset in option.Assets.Values)
        {
            var path = asset.SourcePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var slash = path.LastIndexOf('/');
            var name = slash >= 0 ? path[(slash + 1)..] : path;
            if (!name.StartsWith("s1_", StringComparison.OrdinalIgnoreCase) || slash <= 0)
            {
                continue;
            }

            return path[..slash];
        }

        return null;
    }

    public RuntimeMonsterVisualMode? GetRuntimeMonsterVisualMode(string groupId, string optionId)
    {
        return Groups.FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(option => option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase))?
            .RuntimeMonsterVisualMode;
    }

    public AncientLayeredImagePaths? GetAncientLayeredImagePaths(string groupId, string optionId)
    {
        var option = Groups.FirstOrDefault(group =>
                group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate =>
                candidate.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (option == null)
        {
            return null;
        }

        string? character = null;
        string? backgroundCover = null;
        string? mask = null;
        string? sleepingCharacter = null;
        foreach (var sourcePath in option.Assets.Keys)
        {
            var match = AncientLayerImageRegex().Match(NormalizeTakeoverPath(sourcePath));
            if (!match.Success ||
                !match.Groups["id"].Value.Equals(groupId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (match.Groups["kind"].Value.ToLowerInvariant())
            {
                case "character":
                    character = sourcePath;
                    break;
                case "background_cover":
                    backgroundCover = sourcePath;
                    break;
                case "character_mask":
                    mask = sourcePath;
                    break;
                case "character_sleeping":
                    sleepingCharacter = sourcePath;
                    break;
            }
        }

        return character == null
            ? null
            : new AncientLayeredImagePaths(character, backgroundCover, mask, sleepingCharacter);
    }

    public string? FindGroupIdForResourcePath(string resourcePath)
    {
        if (Core.MerchantVariantScenes.HasBlitz &&
            IsBlitzMerchantOwnedRoot(resourcePath) &&
            Groups.Any(group => group.Id.Equals(
                Core.MerchantVariantScenes.BlitzEntryId,
                StringComparison.OrdinalIgnoreCase)))
        {
            return Core.MerchantVariantScenes.BlitzEntryId;
        }

        if (_resourceGroupIds.TryGetValue(NormalizeTakeoverPath(resourcePath), out var assignedGroupId))
        {
            return assignedGroupId;
        }

        var eventId = !EventSkinPolicy.CouldOwnResource(resourcePath) ? null : EventSkinPolicy.FindResourceOwner(resourcePath,
            Groups.Where(group => EventSkinPolicy.IsEventGroup(group.Id))
                .Select(group => group.Id[EventSkinPolicy.Prefix.Length..]));
        if (eventId != null) return EventSkinPolicy.GroupId(eventId);

        var identity = TryGetPrimaryGroup(resourcePath) ??
                       TryGetCharacterSupplementGroup(resourcePath) ??
                       TryGetCharacterSelectIconGroup(resourcePath) ??
                       TryGetCharacterUiTextureGroup(resourcePath) ??
                       TryGetCharacterMapMarkerGroup(resourcePath) ??
                       TryGetCharacterIconSceneGroup(resourcePath) ??
                       TryGetAncientIconGroup(resourcePath);
        return identity != null && Groups.Any(group =>
            group.Id.Equals(identity.Id, StringComparison.OrdinalIgnoreCase))
            ? identity.Id
            : null;
    }

    private const string LegacyAncientCardTemplateRoot =
        "res://images/atlases/compressed.sprites/card_template/";
    private const string AncientCardTemplateRoot =
        "res://images/atlases/compressed_atlas.sprites/";
    private static readonly (string Legacy, string Current)[] AncientCardTemplatePaths =
    [
        (LegacyAncientCardTemplateRoot + "ancient_card_border.tres", AncientCardTemplateRoot + "ancient_card_border.tres"),
        (LegacyAncientCardTemplateRoot + "ancient_card_text_bg_attack.tres", AncientCardTemplateRoot + "ancient_text_bg_attack.tres"),
        (LegacyAncientCardTemplateRoot + "ancient_card_text_bg_skill.tres", AncientCardTemplateRoot + "ancient_text_bg_skill.tres"),
        (LegacyAncientCardTemplateRoot + "ancient_card_text_bg_power.tres", AncientCardTemplateRoot + "ancient_text_bg_power.tres")
    ];

    internal string? ResolveCardPresentationBaselinePath(string path)
    {
        foreach (var (legacy, current) in AncientCardTemplatePaths)
        {
            var other = path.Equals(legacy, StringComparison.OrdinalIgnoreCase) ? current
                : path.Equals(current, StringComparison.OrdinalIgnoreCase) ? legacy : null;
            if (other == null) continue;

            // Match the active game archive, independent of the assembly used to build the
            // Mod. Loading an obsolete atlas path returns the game's NOPE debug texture.
            if (HasGameFile(path)) return path;
            return HasGameFile(other) ? other : null;
        }

        return path;

        bool HasGameFile(string candidate) =>
            _gameArchive.Contains(candidate) || _gameArchive.Contains(candidate + ".remap");
    }

    public ResourceAsset? ResolveBaseline(string sourcePath)
    {
        for (var i = _baselineIndexes.Count - 1; i >= 0; i--)
        {
            var index = _baselineIndexes[i];
            if (index.Assets.TryGetValue(sourcePath, out var known))
            {
                return known;
            }

            var lazy = index.TryBuildAsset(sourcePath);
            if (lazy != null)
            {
                return lazy;
            }
        }

        return null;
    }

    public Dictionary<string, ResourceFile> BuildOverlay(
        IReadOnlyDictionary<string, string> selections,
        IReadOnlySet<string>? onlyGroups = null)
    {
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        // Skin providers are mounted through generated overlays instead of their original PCKs.
        // Keep global UI and gameplay tables visible even when the provider's cosmetic assets
        // are deselected.
        foreach (var file in _passthroughLocalizationFiles)
        {
            files[file.Key] = file.Value;
        }

        var includedGroups = Groups
            .Where(group => onlyGroups == null || onlyGroups.Contains(group.Id))
            .ToArray();
        var selectedProviders = includedGroups
            .Select(group =>
            {
                selections.TryGetValue(group.Id, out var selectedId);
                return group.Options.FirstOrDefault(option =>
                    option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            })
            .Where(option => option?.IsRuntimeProvider == true &&
                !ProviderUsesInstanceAnimation(option.EffectiveProviderId))
            .Cast<SkinOption>()
            .GroupBy(option => option.Id, StringComparer.OrdinalIgnoreCase)
            .Select(options =>
            {
                var first = options.First();
                var assets = options
                    .SelectMany(option => option.Assets)
                    .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        pairs => pairs.Key,
                        pairs => pairs.Last().Value,
                        StringComparer.OrdinalIgnoreCase);
                return first with { Assets = assets };
            })
            .ToArray();
        var selectableProviderFiles = Groups
            .SelectMany(group => group.Options)
            .Where(option => option.IsRuntimeProvider)
            .SelectMany(option => option.Assets.Values)
            .SelectMany(asset => asset.Files)
            .Concat(_pckCardOptions
                .SelectMany(option => option.Assets.Values)
                .SelectMany(asset => asset.Files))
            .Concat(_configuredCardGroups
                .SelectMany(group => group.Options)
                .SelectMany(option => option.Assets.Values)
                .SelectMany(asset => asset.Files))
            .Select(file => NormalizeTakeoverPath(file.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // "普通选项"里那些本身就是一整条场景的（例如某个随从分组只有规范路径上的场景，帧图
        // 留在包的私有目录）：它们不走运行时提供者的挂载路径，所以需要在分组映射之后再补一遍
        // 依赖闭包，否则场景引用的贴图一个都不在覆盖包里。
        var selectedSceneOptions = includedGroups
            .Select(group =>
            {
                selections.TryGetValue(group.Id, out var selectedId);
                return group.Options.FirstOrDefault(option =>
                    option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            })
            .Where(option => option is { IsRuntimeProvider: false } &&
                             !ProviderUsesInstanceAnimation(option.EffectiveProviderId) &&
                             option.Assets.Values.Any(asset =>
                                 asset.SourcePath.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                                 asset.SourcePath.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
            .Cast<SkinOption>()
            .GroupBy(
                option => option.EffectiveProviderId + "\n" + option.Id,
                StringComparer.OrdinalIgnoreCase)
            .Select(options =>
            {
                var first = options.First();
                if (!options.Skip(1).Any())
                {
                    return first;
                }

                var assets = options
                    .SelectMany(option => option.Assets)
                    .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        pairs => pairs.Key,
                        pairs => pairs.Last().Value,
                        StringComparer.OrdinalIgnoreCase);
                return first with { Assets = assets };
            })
            .ToArray();
        var isolatedRelicProviderPaths = selectedProviders.ToDictionary(
            option => option.Id,
            GetIsolatedRelicProviderPaths,
            StringComparer.OrdinalIgnoreCase);

        // Resource packs cannot be unloaded. Before an affected runtime bundle is selected or
        // deselected, restore every canonical game/mod resource that any of its full packages can
        // shadow. The selected package and explicit group mappings below then win in that order.
        // Private provider namespaces have no baseline and are harmless after the callbacks stop.
        var relevantFullRuntimeProviders = includedGroups
            .SelectMany(group => group.Options)
            .Select(option => option.EffectiveProviderId)
            .Where(ProviderUsesFullRuntime)
            // Keep restoring the baseline for every provider whose full package may still sit on
            // top of Godot's pack stack, including a pack that is only selected for a summon now:
            // an already promoted pack cannot be unloaded, so the correction overlay is the only
            // thing that keeps its canonical paths from shadowing the current selection.
            .Distinct(StringComparer.OrdinalIgnoreCase);
        // 极速商人与普通商人之间仅重挂一侧时，不刷回另一侧独占的规范根基线及其关联文件，
        // 避免单侧部分重挂把对侧手部或极速商店顶回原版。
        HashSet<string>? suppressedMerchantBaselineFiles = null;
        if (Core.MerchantVariantScenes.HasBlitz && onlyGroups != null)
        {
            var hasMerchant = onlyGroups.Contains("merchant");
            var hasBlitz = onlyGroups.Contains(Core.MerchantVariantScenes.BlitzEntryId);
            if (hasMerchant != hasBlitz)
            {
                var includedMerchantId = hasBlitz ? Core.MerchantVariantScenes.BlitzEntryId : "merchant";
                var partnerMerchantId = hasBlitz ? "merchant" : Core.MerchantVariantScenes.BlitzEntryId;
                var includedMerchantRoots = (Groups.FirstOrDefault(group =>
                        group.Id.Equals(includedMerchantId, StringComparison.OrdinalIgnoreCase))?.Options ?? [])
                    .SelectMany(option => option.Assets.Keys)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var partnerRoots = (Groups.FirstOrDefault(group =>
                        group.Id.Equals(partnerMerchantId, StringComparison.OrdinalIgnoreCase))?.Options ?? [])
                    .SelectMany(option => option.Assets.Keys)
                    .Where(root => !includedMerchantRoots.Contains(root))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                suppressedMerchantBaselineFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in partnerRoots)
                {
                    var baseline = ResolveBaseline(root);
                    if (baseline == null)
                    {
                        continue;
                    }

                    foreach (var baselineFile in baseline.Files)
                    {
                        var mapped = MapAssetFilePath(root, baseline.SourcePath, baselineFile.Path);
                        suppressedMerchantBaselineFiles.Add(mapped);
                        var mappedTakeover = NormalizeTakeoverPath(mapped);
                        if (!mappedTakeover.Equals(mapped, StringComparison.OrdinalIgnoreCase))
                        {
                            suppressedMerchantBaselineFiles.Add(mappedTakeover);
                        }
                    }
                }
            }
        }

        foreach (var providerId in relevantFullRuntimeProviders)
        {
            var suppressMerchantPartner = suppressedMerchantBaselineFiles is { Count: > 0 } &&
                                          _fullRuntimeProviderGroups.TryGetValue(providerId, out var providerGroups) &&
                                          providerGroups.All(IsMerchantAppearanceGroup);
            foreach (var file in CollectFullRuntimeProviderBaselineOverlay(providerId))
            {
                if (suppressMerchantPartner && suppressedMerchantBaselineFiles!.Contains(file.Key))
                {
                    continue;
                }

                files[file.Key] = file.Value;
            }
        }

        // 基线恢复阶段的键集合：选中项带来的 `X.remap` 有权把这里的同名 `X` 顶掉（见末尾）。
        var baselineOnlyKeys = new HashSet<string>(files.Keys, StringComparer.OrdinalIgnoreCase);

        // Full runtime providers can legitimately contain canonical support paths in addition to
        // private files. Mount them only for a coherent all-groups selection; explicit group
        // mapping below remains the final authority for every catalog-owned resource.
        foreach (var selected in selectedProviders.Where(option =>
                     ProviderUsesFullRuntime(option.Id) &&
                     IsFullRuntimeProviderFullySelected(option.Id, selections)))
        {
            foreach (var file in CollectSelectedProviderOverlayDependencies(selected))
            {
                if (isolatedRelicProviderPaths[selected.Id].Contains(
                        NormalizeTakeoverPath(file.Key)))
                {
                    continue;
                }

                if (!ShouldMountProviderDependency(selected, file.Key, selectableProviderFiles))
                {
                    continue;
                }

                files[file.Key] = file.Value;
            }
        }

        foreach (var group in includedGroups)
        {
            selections.TryGetValue(group.Id, out var selectedId);
            var selected = FrameworkRegistryCooperation.FilterAssets(group.Options.FirstOrDefault(option =>
                option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase) &&
                !ProviderUsesInstanceAnimation(option.EffectiveProviderId)));
            var sourcePaths = group.Options
                .SelectMany(option => option.Assets.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var sourcePath in sourcePaths)
            {
                // 先古事件会在线程预加载阶段先验证原背景场景。复杂皮肤场景若直接
                // 覆盖这个路径，任何脚本或 Spine 依赖加载失败都会中断整个事件
                // 布局，连玩法选项也无法创建。先古场景已有独立运行时加载与最终
                // 结果接管，因此这里始终保留游戏原场景供预加载使用。
                var takeoverSourcePath = NormalizeTakeoverPath(sourcePath);
                if (AncientBackgroundSceneRegex().IsMatch(takeoverSourcePath))
                {
                    continue;
                }

                // A character skin may replace one character-specific relic slice while bundling
                // the entire (often older) shared relic atlas. Keep every public atlas resource
                // on the game baseline; the selected slice is loaded through an isolated alias by
                // the RelicModel getter patch instead. Timeline epoch portraits and epoch atlases
                // are also served via isolated runtime overrides so unselected packs stay vanilla
                // and Beta/Stable atlas layouts never collide.
                // A different character's getter may borrow this game's icon path. The
                // owner gets the selected texture through its model-aware private loader.
                var asset = !IsCanonicalCharacterSelectPortrait(takeoverSourcePath) &&
                            !ProtectSharedGameImportedPayloadFile(takeoverSourcePath) &&
                            !IsRelicAtlasSpritePath(takeoverSourcePath) &&
                            !IsRelicBigIconPath(takeoverSourcePath) &&
                            !IsEpochPortraitPath(takeoverSourcePath) &&
                            !IsEpochAtlasPath(takeoverSourcePath) &&
                            selected != null &&
                            selected.Assets.TryGetValue(sourcePath, out var selectedAsset)
                    ? selectedAsset
                    : ResolveBaseline(sourcePath);
                if (asset == null)
                {
                    continue;
                }

                var isProviderAsset = selected != null &&
                                      selected.Assets.TryGetValue(sourcePath, out var providerSelectedAsset) &&
                                      ReferenceEquals(asset, providerSelectedAsset);
                foreach (var file in asset.Files)
                {
                    var targetPath = MapAssetFilePath(sourcePath, asset.SourcePath, file.Path);
                    if (isProviderAsset && ProtectGlobalCanonicalPackFile(targetPath))
                    {
                        continue;
                    }

                    files[targetPath] = file;
                    var takeoverPath = NormalizeTakeoverPath(targetPath);
                    if (!takeoverPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        if (isProviderAsset && ProtectGlobalCanonicalPackFile(takeoverPath))
                        {
                            continue;
                        }

                        files[takeoverPath] = file;
                    }
                }
            }

        }

        // Older builds could already have mounted a provider's shared relic atlas during this
        // session. Reassert the current game's atlas whenever an affected character group is
        // rebuilt, including when the skin is deselected.
        var relicAtlasPaths = includedGroups
            .SelectMany(group => group.Options)
            .SelectMany(option => option.Assets
                .Where(pair => IsRelicAtlasSpritePath(pair.Key))
                .SelectMany(pair => EnumerateDependencyPaths(pair.Value)))
            .Where(IsRelicAtlasTexturePath)
            .Concat(includedGroups
                .SelectMany(group => group.Options)
                .SelectMany(GetIsolatedRelicProviderPaths)
                .Where(IsRelicAtlasTexturePath))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var relicAtlasPath in relicAtlasPaths)
        {
            var baseline = ResolveBaseline(relicAtlasPath);
            if (baseline == null)
            {
                continue;
            }

            foreach (var file in baseline.Files)
            {
                files[file.Path] = file;
            }
        }

        // 代码型外观 Mod 常把场景、骨骼和贴图放在自己的 res://<ModId>/
        // 命名空间，再由 DLL 把游戏资源入口路由过去。接管 DLL 路由以后仍需把
        // 当前所选提供者的私有依赖一起挂载，否则主场景能替换但内部引用会丢失。
        //
        // 只在部分分组上选中的"完整运行时提供者"也必须走这一条：它这次只贡献了一个分组
        // （典型是一套角色皮肤自带的随从），整包不能挂（会把主人角色一起串成同款），但那个
        // 分组的场景依赖必须挂。此前的判断把这类提供者整个跳过，导致随从场景能进覆盖包、
        // 它的帧图却进不去，游戏实例化时贴图缺失又退回原版。
        foreach (var selected in selectedProviders.Where(option =>
                     !ProviderUsesFullRuntime(option.Id) ||
                     !IsFullRuntimeProviderFullySelected(option.Id, selections)))
        {
            foreach (var file in CollectSelectedProviderOverlayDependencies(
                         selected,
                         includeRuntimePackage: !ProviderUsesFullRuntime(selected.Id)))
            {
                if (isolatedRelicProviderPaths[selected.Id].Contains(
                        NormalizeTakeoverPath(file.Key)))
                {
                    continue;
                }

                if (!ShouldMountProviderDependency(selected, file.Key, selectableProviderFiles))
                {
                    continue;
                }

                files[file.Key] = file.Value;
            }
        }

        // 普通（非运行时提供者）选项也可能是一整个场景：作者只把场景本身放在规范路径，帧图、
        // 帧表或贴图留在包的私有目录里。分组映射只搬"选项自己的文件"，不会顺着场景的
        // ext_resource 去取这些依赖，于是覆盖包里只有一个引用不到任何贴图的场景——实例化时
        // 贴图缺失，游戏又退回原版。这里对"含场景的普通选项"补一遍依赖闭包，只补真正属于
        // 这个选项的依赖（别的分组的可选文件仍然让位）。
        foreach (var selected in selectedSceneOptions)
        {
            foreach (var file in CollectSelectedProviderOverlayDependencies(
                         selected,
                         includeRuntimePackage: false))
            {
                if (GetIsolatedRelicProviderPaths(selected).Contains(
                        NormalizeTakeoverPath(file.Key)))
                {
                    continue;
                }

                if (!ShouldMountProviderDependency(selected, file.Key, selectableProviderFiles))
                {
                    continue;
                }

                files[file.Key] = file.Value;
            }
        }

        // 窄入口：仅当测试版存在且当前包含已选中的非运行时 blitz_merchant 选项时，
        // 以它实际持有的极速骨架 .tres/.res 根补全跨根依赖与导入载荷，不改变其它分组行为。
        if (Core.MerchantVariantScenes.HasBlitz &&
            includedGroups.FirstOrDefault(group =>
                group.Id.Equals(Core.MerchantVariantScenes.BlitzEntryId, StringComparison.OrdinalIgnoreCase)) is { } blitzGroup &&
            selections.TryGetValue(blitzGroup.Id, out var selectedBlitzId) &&
            blitzGroup.Options.FirstOrDefault(option =>
                option.Id.Equals(selectedBlitzId, StringComparison.OrdinalIgnoreCase)) is { IsRuntimeProvider: false } nonRuntimeBlitz &&
            !ProviderUsesInstanceAnimation(nonRuntimeBlitz.EffectiveProviderId))
        {
            var blitzSkeletonRoots = nonRuntimeBlitz.Assets
                .Where(pair => pair.Value.SourcePath.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
                               pair.Value.SourcePath.EndsWith(".res", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            if (blitzSkeletonRoots.Count > 0)
            {
                var skeletonOption = nonRuntimeBlitz with { Assets = blitzSkeletonRoots };
                foreach (var file in CollectSelectedProviderOverlayDependencies(
                             skeletonOption,
                             includeRuntimePackage: false))
                {
                    if (GetIsolatedRelicProviderPaths(skeletonOption).Contains(
                            NormalizeTakeoverPath(file.Key)))
                    {
                        continue;
                    }

                    if (!ShouldMountProviderDependency(skeletonOption, file.Key, selectableProviderFiles))
                    {
                        continue;
                    }

                    files[file.Key] = file.Value;
                }
            }
        }

        // 选中的提供者用导出重定向（`X.remap` → `res://.godot/exported/...`）表示某个规范路径时，
        // 同一份覆盖包里为"别的包可能压住这个路径"而恢复的基线 `X` 必须让位：否则原版资源与
        // 选中资源会在同一层资源包里争同一个路径，实机表现出来就是"选了没变"。
        foreach (var shadowed in PromotedPackOverlayPolicy.FindBaselinePathsShadowingSelectedRemaps(
                     files.Keys,
                     files.Keys.Where(key =>
                         key.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) &&
                         !baselineOnlyKeys.Contains(key))))
        {
            files.Remove(shadowed);
        }

        // The fake merchant event's own art is not a selectable group: mount it after everything
        // else so an installed event pack (NSFW化原版事件…) paints the tent it authored while the
        // selected merchant skin still paints the merchant figure inside it.
        AddFakeMerchantEventPresentation(files);
        ApplyCharacterDialogueLocalization(files, selections);

        return files;
    }

    internal IReadOnlySet<string> GetIsolatedRelicProviderPaths(SkinOption selected)
    {
        if (!selected.IsComposition &&
            _isolatedRelicProviderPaths.TryGetValue(
                selected.EffectiveProviderId,
                out var cached))
        {
            return cached;
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in GetSelectionProviderIndexes(selected))
        {
            foreach (var asset in index.Assets.Where(pair =>
                         IsRelicAtlasSpritePath(pair.Key) ||
                         IsRelicAtlasTexturePath(pair.Key) ||
                         IsRelicBigIconPath(pair.Key)))
            {
                paths.Add(NormalizeTakeoverPath(asset.Key));
                foreach (var file in asset.Value.Files)
                {
                    paths.Add(NormalizeTakeoverPath(file.Path));
                }
            }
        }

        if (!selected.IsComposition)
        {
            _isolatedRelicProviderPaths[selected.EffectiveProviderId] = paths;
        }

        return paths;
    }

    internal IReadOnlyList<string> GetProviderRelicSpritePaths(SkinOption selected) =>
        GetProviderRelicSpritePaths(groupId: null, selected);

    internal IReadOnlyList<string> GetProviderRelicSpritePaths(string? groupId, SkinOption selected) =>
        selected.Assets.Keys
            .Where(IsRelicAtlasSpritePath)
            .Concat(GetOptionProviderIds(selected)
                .SelectMany(providerId => GetProviderRelicAssets(providerId)
                    .Where(pair => IsRelicAtlasSpritePath(pair.Key) &&
                                   RelicAssetMatchesGroup(pair.Value.OwnerGroupId, groupId))
                    .Select(pair => pair.Key)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal IReadOnlyList<string> GetProviderRelicResourcePaths(string? groupId, SkinOption selected) =>
        selected.Assets.Keys
            .Where(path => IsRelicAtlasSpritePath(path) || IsRelicBigIconPath(path))
            .Concat(GetOptionProviderIds(selected)
                .SelectMany(providerId => GetProviderRelicAssets(providerId)
                    .Where(pair => (IsRelicAtlasSpritePath(pair.Key) || IsRelicBigIconPath(pair.Key)) &&
                                   RelicAssetMatchesGroup(pair.Value.OwnerGroupId, groupId))
                    .Select(pair => pair.Key)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal bool IsSelectedCharacterStandaloneTexture(
        string resourcePath,
        IReadOnlyDictionary<string, string> selections)
    {
        if (string.IsNullOrWhiteSpace(resourcePath) || IsRelicAtlasTexturePath(resourcePath) ||
            !new[] { ".png", ".jpg", ".webp", ".ctex" }.Any(ext =>
                resourcePath.EndsWith(ext, StringComparison.OrdinalIgnoreCase))) return false;
        foreach (var group in Groups)
        {
            if (!IsCharacterAppearanceGroup(group.Id) ||
                !selections.TryGetValue(group.Id, out var selection)) continue;
            var option = group.Options.FirstOrDefault(o => o.Id.Equals(selection, StringComparison.OrdinalIgnoreCase));
            if (option == null || option.Id.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase)) continue;
            if (GetSelectionProviderIndexes(option).Any(index =>
                    index.Archive.Contains(resourcePath) || index.Archive.Contains(resourcePath + ".import")))
                return true;
        }
        return false;
    }

    public string? FindSelectedRelicIconGroup(
        string resourcePath,
        IReadOnlyDictionary<string, string> selections,
        IReadOnlyList<string> providerPriority)
    {
        var normalizedPath = NormalizeTakeoverPath(resourcePath);
        if (!IsRelicAtlasSpritePath(normalizedPath) && !IsRelicBigIconPath(normalizedPath))
        {
            return null;
        }

        var candidates = new List<(SkinGroup Group, SkinOption Option, string ProviderId)>();
        foreach (var group in Groups)
        {
            if (!selections.TryGetValue(group.Id, out var selectedId))
            {
                continue;
            }

            var selected = group.Options.FirstOrDefault(option =>
                option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            // Relic art is not tied to character appearance: an Ancient/event pack ships the relic
            // icons of the relics it introduces, and those must be servable from the group that
            // provides them (AncientWaifus' orobas relics were dropped here only because its group
            // is not a character-appearance group). Multi-Ancient packs that scope assets under
            // res://waifu_assets/<ancient>/... only own the relics matching that Ancient's group.
            var providerRelic = selected != null &&
                                TryGetProviderRelicAsset(
                                    selected.EffectiveProviderId,
                                    group.Id,
                                    normalizedPath,
                                    out _);
            ResourceAsset? asset = null;
            var ownsAsset = selected != null &&
                            TryResolveProviderAsset(selected, normalizedPath, out asset, group.Id);
            if (selected != null && (providerRelic || ownsAsset))
            {
                var assetProviderId = providerRelic || !ownsAsset
                    ? selected.EffectiveProviderId
                    : asset!.Files
                        .Select(file => _cosmeticIndexes.FirstOrDefault(index =>
                            ReferenceEquals(index.Archive, file.Archive))?.Mod.Id)
                        .FirstOrDefault(providerId => providerId != null) ??
                      selected.EffectiveProviderId;
                candidates.Add((group, selected, assetProviderId));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        for (var i = providerPriority.Count - 1; i >= 0; i--)
        {
            var providerId = providerPriority[i];
            var prioritized = candidates.FirstOrDefault(candidate =>
                candidate.ProviderId.Equals(
                    providerId,
                    StringComparison.OrdinalIgnoreCase));
            if (prioritized.Group != null)
            {
                return prioritized.Group.Id;
            }
        }

        return candidates[^1].Group.Id;
    }

    public string? FindRelicIconOwnerGroup(string resourcePath)
    {
        var normalizedPath = NormalizeTakeoverPath(resourcePath);
        if (!IsRelicAtlasSpritePath(normalizedPath) && !IsRelicBigIconPath(normalizedPath))
        {
            return null;
        }

        if (_relicOwnerGroups.TryGetValue(normalizedPath, out var cached))
        {
            return cached;
        }

        var owner = Groups.FirstOrDefault(group => group.Options.Any(option =>
            TryResolveProviderAsset(option, normalizedPath, out _, group.Id) ||
            TryGetProviderRelicAsset(option.EffectiveProviderId, group.Id, normalizedPath, out _)))?.Id;
        _relicOwnerGroups[normalizedPath] = owner;
        return owner;
    }

    public bool TryGetBaselineRelicTextureDefinition(
        string resourcePath,
        out BaselineRelicTextureDefinition definition)
    {
        var normalizedPath = NormalizeTakeoverPath(resourcePath);
        if (_baselineRelicTextureDefinitions.TryGetValue(normalizedPath, out var cached))
        {
            definition = cached!;
            return cached != null;
        }

        BaselineRelicTextureDefinition? parsed = null;
        var baseline = ResolveBaseline(normalizedPath);
        var directFile = baseline == null ? null : FindDirectFile(baseline, normalizedPath);
        if (directFile != null)
        {
            var text = Encoding.UTF8.GetString(directFile.Read());
            var atlasPath = EmbeddedResourcePathRegex()
                .Matches(text)
                .Select(match => match.Value)
                .FirstOrDefault(IsRelicAtlasTexturePath);
            var region = ParseAtlasTextureRect(text, "region");
            if (atlasPath != null && region != null)
            {
                parsed = new BaselineRelicTextureDefinition(
                    atlasPath,
                    region.Value,
                    ParseAtlasTextureRect(text, "margin") ?? default,
                    AtlasTextureFilterClipRegex().IsMatch(text));
            }
        }

        _baselineRelicTextureDefinitions[normalizedPath] = parsed;
        definition = parsed!;
        return parsed != null;
    }

    private static RelicTextureRect? ParseAtlasTextureRect(string text, string property)
    {
        var match = AtlasTextureRectRegex().Match(text);
        while (match.Success)
        {
            if (match.Groups["property"].Value.Equals(property, StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(match.Groups["x"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                float.TryParse(match.Groups["y"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                float.TryParse(match.Groups["width"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var width) &&
                float.TryParse(match.Groups["height"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
            {
                return new RelicTextureRect(x, y, width, height);
            }

            match = match.NextMatch();
        }

        return null;
    }

    internal bool TryResolveProviderAsset(
        SkinOption selected,
        string sourcePath,
        out ResourceAsset asset,
        string? groupId = null)
    {
        var normalizedPath = NormalizeTakeoverPath(sourcePath);
        if (selected.Assets.TryGetValue(normalizedPath, out asset!) ||
            selected.Assets.TryGetValue(sourcePath, out asset!))
        {
            return true;
        }

        foreach (var providerId in GetOptionProviderIds(selected))
        {
            if (TryGetProviderRelicAsset(providerId, groupId, normalizedPath, out asset!))
            {
                return true;
            }
        }

        asset = null!;
        return false;
    }

    private static IReadOnlyList<string> GetOptionProviderIds(SkinOption selected) =>
        selected.IsComposition
            ? selected.CompositionSourceProviderIds
            : [selected.EffectiveProviderId];

    private IReadOnlyList<PckResourceIndex> GetSelectionProviderIndexes(SkinOption selected)
    {
        return GetOptionProviderIds(selected)
            .SelectMany(providerId => _cosmeticIndexes.Where(index => index.Mod.Id.Equals(
                providerId,
                StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    private bool TryGetProviderRelicAsset(
        string providerId,
        string? groupId,
        string normalizedPath,
        out ResourceAsset asset)
    {
        if (GetProviderRelicAssets(providerId).TryGetValue(normalizedPath, out var scoped) &&
            RelicAssetMatchesGroup(scoped.OwnerGroupId, groupId))
        {
            asset = scoped.Asset;
            return true;
        }

        asset = null!;
        return false;
    }

    private static bool RelicAssetMatchesGroup(string? ownerGroupId, string? targetGroupId) =>
        ownerGroupId == null ||
        (targetGroupId != null && ownerGroupId.Equals(targetGroupId, StringComparison.OrdinalIgnoreCase));

    private static string? TryGetScopedRelicOwnerGroupId(string rawPath, ResourceAsset asset)
    {
        var owner = TryGetWaifuAssetOwnerGroupId(rawPath);
        if (owner != null)
        {
            return owner;
        }

        foreach (var file in asset.Files)
        {
            owner = TryGetWaifuAssetOwnerGroupId(file.Path);
            if (owner != null)
            {
                return owner;
            }
        }

        return null;
    }

    internal static string? TryGetWaifuAssetOwnerGroupId(string path)
    {
        var match = WaifuAssetsOwnerRegex().Match(path);
        if (!match.Success)
        {
            return null;
        }

        var owner = match.Groups["owner"].Value.ToLowerInvariant();
        if (owner.Equals("tezcatara_waifu", StringComparison.OrdinalIgnoreCase))
        {
            return "tezcatara";
        }

        return owner;
    }

    private IReadOnlyDictionary<string, ScopedRelicAsset> GetProviderRelicAssets(string providerId)
    {
        if (_providerRelicAssets.TryGetValue(providerId, out var cached))
        {
            return cached;
        }

        var assets = new Dictionary<string, ScopedRelicAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in _cosmeticIndexes.Where(index => index.Mod.Id.Equals(
                     providerId,
                     StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var pair in index.Assets.Where(pair =>
                         IsRelicAtlasSpritePath(pair.Key) || IsRelicBigIconPath(pair.Key)))
            {
                var normalized = NormalizeTakeoverPath(pair.Key);
                assets[normalized] = new ScopedRelicAsset(
                    pair.Value,
                    TryGetScopedRelicOwnerGroupId(pair.Key, pair.Value));
            }

            // 只替换图集切片或独立遗物图的包（.tres.remap / .png.import）不一定进 index.Assets：
            // 这里按归档路径补一遍，并保留 waifu_assets/<owner>/ 归属信息。
            foreach (var path in index.Archive.Paths)
            {
                var source = path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) ? path[..^6] :
                    path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ? path[..^7] : path;
                if (!IsRelicAtlasSpritePath(source) && !IsRelicBigIconPath(source)) continue;
                var normalized = NormalizeTakeoverPath(source);
                if (assets.ContainsKey(normalized)) continue;
                var built = index.TryBuildAsset(source);
                if (built != null)
                {
                    assets[normalized] = new ScopedRelicAsset(
                        built,
                        TryGetScopedRelicOwnerGroupId(source, built));
                }
            }
        }

        _providerRelicAssets[providerId] = assets;
        return assets;
    }

    private IReadOnlyDictionary<string, ResourceAsset> GetProviderEpochPortraits(string providerId)
    {
        if (_providerEpochPortraits.TryGetValue(providerId, out var cached))
        {
            return cached;
        }

        var portraits = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in _cosmeticIndexes.Where(index => index.Mod.Id.Equals(
                     providerId,
                     StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var pair in index.Assets.Where(pair => IsEpochPortraitPath(pair.Key)))
            {
                var epochId = TryGetEpochIdFromPortraitPath(pair.Key);
                if (epochId != null)
                {
                    portraits[epochId] = pair.Value;
                }
            }

            foreach (var path in index.Archive.Paths)
            {
                var source = path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) ? path[..^6] :
                    path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ? path[..^7] : path;
                var epochId = TryGetEpochIdFromPortraitPath(source);
                if (epochId == null || portraits.ContainsKey(epochId))
                {
                    continue;
                }

                var built = index.TryBuildAsset(source);
                if (built != null)
                {
                    portraits[epochId] = built;
                }
            }
        }

        _providerEpochPortraits[providerId] = portraits;
        return portraits;
    }

    internal SelectedEpochPortrait? FindSelectedEpochPortrait(
        string epochId,
        IReadOnlyDictionary<string, string> selections,
        IReadOnlyList<string> providerPriority)
    {
        if (string.IsNullOrWhiteSpace(epochId))
        {
            return null;
        }

        var normalizedEpochId = epochId.Trim().ToLowerInvariant();
        var candidates = new List<(SkinGroup Group, SkinOption Option, string ProviderId, ResourceAsset Asset)>();
        foreach (var group in Groups)
        {
            if (!selections.TryGetValue(group.Id, out var selectedId))
            {
                continue;
            }

            var selected = group.Options.FirstOrDefault(option =>
                option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            if (selected == null || selected.Id.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var providerId = selected.EffectiveProviderId;
            if (!GetProviderEpochPortraits(providerId).TryGetValue(normalizedEpochId, out var asset))
            {
                continue;
            }

            var expectedOwner = ResolveEpochPortraitOwnerGroupId(normalizedEpochId, providerId);
            if (expectedOwner != null &&
                !group.Id.Equals(expectedOwner, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            candidates.Add((group, selected, providerId, asset));
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        for (var i = providerPriority.Count - 1; i >= 0; i--)
        {
            var providerId = providerPriority[i];
            var prioritized = candidates.FirstOrDefault(candidate =>
                candidate.ProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase));
            if (prioritized.Group != null)
            {
                return new SelectedEpochPortrait(
                    prioritized.Group.Id,
                    prioritized.Option.Id,
                    NormalizeTakeoverPath(prioritized.Asset.SourcePath));
            }
        }

        var chosen = candidates[^1];
        return new SelectedEpochPortrait(
            chosen.Group.Id,
            chosen.Option.Id,
            NormalizeTakeoverPath(chosen.Asset.SourcePath));
    }

    internal string? ResolveEpochPortraitOwnerGroupId(string epochId, string providerId)
    {
        var normalizedEpochId = epochId.Trim().ToLowerInvariant();
        var providerGroups = Groups
            .Where(group => group.Options.Any(option =>
                option.EffectiveProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase)))
            .Select(group => group.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (normalizedEpochId.EndsWith("_epoch", StringComparison.OrdinalIgnoreCase))
        {
            var stem = normalizedEpochId[..^6];
            if (providerGroups.Contains(stem))
            {
                return stem;
            }

            // Character-numbered epochs such as silent7_epoch (Tezcatara's Soup) or
            // defect7_epoch (Darv's Ooh Shiny!) may be provided either by a character pack
            // (which owns "silent"/"defect") or by an Ancient pack (which owns "tezcatara"/"darv").
            var prefix = new string(stem.TakeWhile(char.IsLetter).ToArray());
            if (prefix.Length > 0 && providerGroups.Contains(prefix))
            {
                return prefix;
            }

            if (KnownAncientEpochOwners.TryGetValue(normalizedEpochId, out var ancientOwner) &&
                providerGroups.Contains(ancientOwner))
            {
                return ancientOwner;
            }
        }

        return null;
    }

    internal RuntimeResourceOverlay BuildIsolatedEpochPortraitOverlay(
        string groupId,
        string selectionId,
        string epochId,
        string aliasToken)
    {
        var group = Groups.First(g => g.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var selected = group.Options.FirstOrDefault(option =>
            option.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase));
        if (selected == null ||
            !GetProviderEpochPortraits(selected.EffectiveProviderId).TryGetValue(
                epochId.Trim().ToLowerInvariant(),
                out var asset))
        {
            return new RuntimeResourceOverlay(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        var canonicalPath = NormalizeTakeoverPath(asset.SourcePath);
        var resource = CreateRuntimeResource(canonicalPath, asset, baseline: null);
        var overlay = BuildAliasedResourceOverlay(
            [resource],
            [canonicalPath],
            aliasToken,
            redirectDirectScenesAtCanonicalPath: false);
        var files = overlay.Files
            .Where(pair => !overlay.CanonicalDependencyPaths.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return new RuntimeResourceOverlay(
            overlay.ResourcePaths,
            files,
            overlay.SourceAliases,
            overlay.PayloadAliases,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private static readonly Dictionary<string, string> KnownAncientEpochOwners =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["orobas_epoch"] = "orobas",
            ["darv_epoch"] = "darv",
            ["neow_epoch"] = "neow",
            ["silent7_epoch"] = "tezcatara",
            ["defect7_epoch"] = "darv",
        };

    private static bool IsCharacterAppearanceOption(SkinOption option) =>
        option.Assets.Keys.Any(path =>
            CharacterPathRegex().IsMatch(path) ||
            CharacterSelectSceneRegex().IsMatch(path) ||
            AnyCharacterSelectSceneRegex().IsMatch(path) ||
            MerchantCharacterSceneRegex().IsMatch(path) ||
            RestSiteCharacterSceneRegex().IsMatch(path) ||
            CharacterSelectIconRegex().IsMatch(path) ||
            CharacterUiTextureRegex().IsMatch(path) ||
            CharacterIconSceneRegex().IsMatch(path) ||
            CharacterMapMarkerRegex().IsMatch(path));

    internal static bool IsCanonicalCharacterSelectPortrait(string path) =>
        path.StartsWith("res://images/packed/character_select/", StringComparison.OrdinalIgnoreCase) &&
        CharacterSelectIconRegex().IsMatch(StripResourceRedirectSuffix(path));

    internal bool ProtectCanonicalSelectPortraitFile(string path) =>
        GlobalWriteProtection.Decide(path, fromGame: false, GlobalWriteScope.SelectPortraitFilter) != ForbiddenGlobalWrite.None;

    internal static bool IsSharedGameAtlasPath(string path)
    {
        var stripped = StripResourceRedirectSuffix(NormalizeTakeoverPath(path));
        return SharedGameCardAtlasRegex().IsMatch(stripped) ||
               RelicAtlasTextureRegex().IsMatch(stripped) ||
               EpochAtlasRegex().IsMatch(stripped);
    }

    /// <summary>
    /// Shared game atlas pages (card_atlas_N, relic_atlas, epoch_atlas, ui_atlas, etc.) and
    /// vanilla card portrait imported payloads (<c>res://.godot/imported/...</c>) must never be
    /// published globally from a provider PCK: overwriting one shared atlas page replaces every
    /// unrelated card/icon drawn from that page even when set to game default.
    /// </summary>
    internal bool ProtectSharedGameImportedPayloadFile(string path) =>
        GlobalWriteProtection.Decide(path, fromGame: false, GlobalWriteScope.SharedPayloadFilter) != ForbiddenGlobalWrite.None;

    internal bool ProtectGlobalCanonicalPackFile(string path) =>
        GlobalWriteProtection.Decide(path, fromGame: false, GlobalWriteScope.SafePackFilter) != ForbiddenGlobalWrite.None;

    private static bool IsCharacterIconSourcePath(string sourcePath) =>
        TryGetCharacterIconGroup(NormalizeTakeoverPath(sourcePath)) != null;

    private static GroupIdentity? TryGetCharacterIconGroup(string sourcePath) =>
        TryGetCharacterSelectIconGroup(sourcePath) ??
        TryGetCharacterUiTextureGroup(sourcePath) ??
        TryGetCharacterIconSceneGroup(sourcePath) ??
        TryGetCharacterMapMarkerGroup(sourcePath);

    internal static bool IsRelicAtlasSpritePath(string path) =>
        RelicAtlasSpriteRegex().IsMatch(NormalizeTakeoverPath(path));

    internal static bool IsRelicAtlasTexturePath(string path) =>
        RelicAtlasTextureRegex().IsMatch(NormalizeTakeoverPath(path));

    internal static bool IsRelicBigIconPath(string path)
    {
        var normalized = NormalizeTakeoverPath(path);
        return RelicBigIconRegex().IsMatch(normalized) &&
               !normalized.EndsWith("_outline.png", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsEpochPortraitPath(string path) =>
        EpochPortraitRegex().IsMatch(NormalizeTakeoverPath(path));

    internal static string? TryGetEpochIdFromPortraitPath(string path)
    {
        var match = EpochPortraitRegex().Match(NormalizeTakeoverPath(path));
        return match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null;
    }

    internal static bool IsEpochAtlasPath(string path) =>
        EpochAtlasRegex().IsMatch(NormalizeTakeoverPath(path));

    private IReadOnlyDictionary<string, ResourceFile> CollectFullRuntimeProviderBaselineOverlay(
        string providerId)
    {
        providerId = ResolveVisualProviderId(providerId);
        if (_fullRuntimeProviderBaselineOverlays.TryGetValue(providerId, out var cached))
        {
            return cached;
        }

        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        var sourcePaths = _cosmeticIndexes
            .Where(index => index.Mod.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase))
            .SelectMany(index =>
            {
                var namespaceToken = NormalizeResourceToken(index.Mod.ResourceNamespaceId);
                return index.Archive.Paths
                    .Where(path => !IsProviderProjectControlFile(path))
                    .Select(NormalizeTakeoverPath)
                    .Concat(index.Assets.Keys)
                    .Where(path => !IsProviderNamespacePath(path, namespaceToken));
            })
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var sourcePath in sourcePaths)
        {
            var baseline = ResolveBaseline(sourcePath);
            if (baseline == null)
            {
                continue;
            }

            foreach (var file in baseline.Files)
            {
                var targetPath = MapAssetFilePath(sourcePath, baseline.SourcePath, file.Path);
                files[targetPath] = file;
                var takeoverPath = NormalizeTakeoverPath(targetPath);
                if (!takeoverPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    files[takeoverPath] = file;
                }
            }
        }

        _fullRuntimeProviderBaselineOverlays[providerId] = files;
        return files;
    }

    private bool ShouldMountProviderDependency(
        SkinOption selected,
        string dependencyPath,
        IReadOnlySet<string> selectableProviderFiles)
    {
        var takeoverPath = NormalizeTakeoverPath(dependencyPath);
        var strippedTakeoverPath = StripResourceRedirectSuffix(takeoverPath);
        if (ProtectGlobalCanonicalPackFile(takeoverPath) ||
            AncientBackgroundSceneRegex().IsMatch(strippedTakeoverPath) ||
            IsEpochPortraitPath(strippedTakeoverPath) ||
            IsEpochAtlasPath(strippedTakeoverPath))
        {
            return false;
        }

        if (!selectableProviderFiles.Contains(takeoverPath))
        {
            return true;
        }

        // A provider may contain many independently selectable creatures. Its scene dependency
        // graph can also contain stale or prefix-compressed references to another creature. Never
        // let selecting one group globally mount files owned by a different group; merged options
        // above still allow every group from the same provider that is actually selected together.
        return selected.Assets.Values
            .SelectMany(asset => asset.Files)
            .Select(file => NormalizeTakeoverPath(file.Path))
            .Contains(takeoverPath, StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string, ResourceFile> BuildCardOverlay(
        IReadOnlyDictionary<string, string> selections,
        IReadOnlyDictionary<string, IReadOnlyList<string>> priorityStacks,
        IReadOnlySet<string>? onlyGroups = null)
    {
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        var selectedProviderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in CardGroups)
        {
            if (onlyGroups != null && !onlyGroups.Contains(group.Id))
            {
                continue;
            }

            var selectedOptions = priorityStacks.TryGetValue(group.Id, out var priorityIds)
                ? priorityIds
                    .Select(id => group.Options.FirstOrDefault(option =>
                        option.Id.Equals(id, StringComparison.OrdinalIgnoreCase) &&
                        !option.IsExternalSignature))
                    .Where(option => option != null)
                    .Cast<CardSkinOption>()
                    .ToArray()
                : [];
            if (selectedOptions.Length == 0 &&
                selections.TryGetValue("cards:" + group.Id, out var selectedId))
            {
                var legacySelected = group.Options.FirstOrDefault(option =>
                    option.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase) &&
                    !option.IsExternalSignature);
                if (legacySelected != null)
                {
                    selectedOptions = [legacySelected];
                }
            }

            foreach (var selected in selectedOptions)
            {
                selectedProviderIds.Add(selected.ProviderId ?? selected.Id);
            }

            var sourcePaths = group.Options
                .SelectMany(option => option.Assets.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var sourcePath in sourcePaths)
            {
                // Keep canonical game paths neutral. The effective provider is resolved once per
                // card at runtime, then its portrait and presentation resources are loaded through
                // an isolated alias. Mounting the first provider that happens to own each path here
                // would independently compose a portrait from one mod, a frame from another, and
                // an Ancient layout from a third before the card node is even refreshed.
                var asset = ResolveBaseline(sourcePath);
                if (asset == null)
                {
                    continue;
                }

                foreach (var file in asset.Files)
                {
                    var targetPath = MapAssetFilePath(sourcePath, asset.SourcePath, file.Path);
                    files[targetPath] = file;
                    var takeoverPath = NormalizeTakeoverPath(targetPath);
                    if (!takeoverPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        files[takeoverPath] = file;
                    }
                }
            }
        }

        foreach (var selection in selections
                     .Where(pair => pair.Key.StartsWith("cards:item:", StringComparison.OrdinalIgnoreCase))
                     .Select(pair => pair.Value)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var option = CardGroups.SelectMany(group => group.Options)
                .FirstOrDefault(candidate =>
                    candidate.Id.Equals(selection, StringComparison.OrdinalIgnoreCase) &&
                    !candidate.IsExternalSignature);
            if (option != null)
            {
                selectedProviderIds.Add(option.ProviderId ?? option.Id);
            }
        }

        foreach (var file in BuildCardProviderNamespaceOverlay(selectedProviderIds))
        {
            files[file.Key] = file.Value;
        }

        return files;
    }

    public Dictionary<string, ResourceFile> BuildCardProviderNamespaceOverlay(
        IEnumerable<string> providerIds) =>
        BuildProviderNamespaceOverlay(providerIds);

    private Dictionary<string, ResourceFile> BuildProviderNamespaceOverlay(
        IEnumerable<string> providerIds)
    {
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var providerId in providerIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var index in _cosmeticIndexes.Where(index =>
                         index.Mod.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var file in CollectProviderNamespaceFiles(
                             index,
                             index.Mod.ResourceNamespaceId))
                {
                    if (ProtectGlobalCanonicalPackFile(file.Path))
                    {
                        continue;
                    }

                    files[file.Path] = file;
                }
            }
        }

        return files;
    }

    private static IReadOnlyCollection<ResourceFile> CollectProviderNamespaceFiles(
        PckResourceIndex index,
        string providerId)
    {
        var idToken = NormalizeResourceToken(providerId);
        var cache = ProviderNamespaceFiles.GetValue(index, static _ => new(StringComparer.OrdinalIgnoreCase));
        lock (cache)
        {
            if (cache.TryGetValue(idToken, out var cached)) return cached;
            var files = ScanProviderNamespaceFiles(index, idToken);
            cache.Add(idToken, files);
            return files;
        }
    }

    private static IReadOnlyCollection<ResourceFile> ScanProviderNamespaceFiles(PckResourceIndex index, string idToken)
    {
        var paths = index.Archive.Paths
            .Where(path => IsProviderNamespacePath(path, idToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(paths);
        while (queue.TryDequeue(out var path))
        {
            if (!MayContainResourceReferences(path))
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(index.Archive.ReadFile(path));
            foreach (Match reference in ResourcePathRegex().Matches(text))
            {
                var referencedPath = reference.Groups[1].Value;
                if (index.Archive.Contains(referencedPath) && paths.Add(referencedPath))
                {
                    queue.Enqueue(referencedPath);
                }
            }
        }

        return paths.Select(path => new ResourceFile(index.Archive, path)).ToArray();
    }

    // 临时性能优化：每个"完整运行时提供者"的依赖闭包要顺着场景文本里的 ext_resource 递归取文件，
    // 一次全量重建要对二十多个提供者各走一遍（本机实测「选中项覆盖」≈2.1 s，主要就是这里）。
    // 闭包只取决于"这个选项自己挂了哪些文件"，而目录在被重建前是不可变的，所以按选项指纹缓存。
    private readonly Dictionary<string, IReadOnlyDictionary<string, ResourceFile>>
        _overlayDependencyCache = new(StringComparer.Ordinal);
    private const int OverlayDependencyCacheLimit = 256;

    private IReadOnlyDictionary<string, ResourceFile> CollectSelectedProviderOverlayDependencies(
        SkinOption selected,
        bool includeRuntimePackage = true)
    {
        var cacheKey = OverlayDependencyCacheKey(selected, includeRuntimePackage);
        if (_overlayDependencyCache.TryGetValue(cacheKey, out var cachedDependencies))
        {
            return cachedDependencies;
        }

        var dependencies = CollectSelectedProviderOverlayDependenciesCore(
            selected,
            includeRuntimePackage);
        if (_overlayDependencyCache.Count < OverlayDependencyCacheLimit)
        {
            _overlayDependencyCache[cacheKey] = dependencies;
        }

        return dependencies;
    }

    /// <summary>
    /// 依赖闭包的缓存键：提供者 + 选项 + 是否整包 + 该选项实际持有的每个文件。
    /// 合成选项（组合/捆绑）的资产会变，所以必须把文件名一起算进去，不能只用选项 id。
    /// </summary>
    private static string OverlayDependencyCacheKey(SkinOption selected, bool includeRuntimePackage)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Append(string value)
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(value));
            hash.AppendData([0]);
        }

        Append(selected.EffectiveProviderId);
        Append(selected.Id);
        Append(includeRuntimePackage ? "full" : "partial");
        foreach (var asset in selected.Assets
                     .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            Append(asset.Key);
            Append(asset.Value.SourcePath);
            foreach (var file in asset.Value.Files)
            {
                Append(file.Path);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private IReadOnlyDictionary<string, ResourceFile> CollectSelectedProviderOverlayDependenciesCore(
        SkinOption selected,
        bool includeRuntimePackage = true)
    {
        var runtimeIndexes = _cosmeticIndexes
            .Where(index => index.Mod.Id.Equals(
                selected.EffectiveProviderId,
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var assetIndexes = selected.Assets.Values
            .SelectMany(asset => asset.Files)
            .Select(file => _cosmeticIndexes.FirstOrDefault(index =>
                ReferenceEquals(index.Archive, file.Archive)))
            .Where(index => index != null)
            .Cast<PckResourceIndex>();
        var indexes = runtimeIndexes
            .Concat(assetIndexes)
            .Distinct()
            .ToArray();
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        if (includeRuntimePackage && ProviderUsesFullRuntime(selected.Id))
        {
            // A full DLL skin is one inseparable visual bundle. Its binary scenes can store
            // resource paths in prefix-compressed form (for example "res://img/attack/" followed by
            // hundreds of frame names), so text-reference walking can never reconstruct the whole
            // dependency graph. Mount the provider package at its original paths while selected,
            // excluding only project/editor metadata that must never replace the running game.
            foreach (var file in runtimeIndexes
                         .SelectMany(index => index.Archive.Paths
                    .Where(path => !IsProviderProjectControlFile(path))
                    .Select(path => new ResourceFile(index.Archive, path)))
                         .GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                         .Select(group => group.Last()))
            {
                files[file.Path] = file;
            }
        }

        var queue = new Queue<(PckResourceIndex Index, ResourceFile File)>();
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // LocManager discovers character localization tables outside the scene dependency graph.
        // BuildOverlay finalizes character dialogue tables using the active character selections.
        foreach (var index in indexes)
        {
            foreach (var path in index.Archive.Paths.Where(path =>
                         _cosmeticLocalizationPaths.Contains(path)))
            {
                files[path] = new ResourceFile(index.Archive, path);
            }
        }

        foreach (var assetFile in selected.Assets.Values.SelectMany(asset => asset.Files))
        {
            var index = indexes.FirstOrDefault(candidate =>
                ReferenceEquals(candidate.Archive, assetFile.Archive));
            if (index != null)
            {
                // 当前选项自身的文件也保留一份原始路径。私有目录不一定以 Mod ID
                // 命名，也常见 res://custom、res://assets 或非英文顶层目录。
                Enqueue(index, assetFile, includeInOverlay: true);
            }
        }

        while (queue.TryDequeue(out var pending))
        {
            if (!MayContainResourceReferences(pending.File.Path))
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(pending.File.Read());
            foreach (Match match in EmbeddedResourcePathRegex().Matches(text))
            {
                var sourcePath = match.Value;
                // A merged skin may contain winning assets from several providers. Resolve each
                // scene's private dependencies only inside the provider that supplied that scene;
                // falling through to another source can mix skeletons, atlases or scripts.
                var candidates = new[] { pending.Index }
                    .Concat(indexes.Where(index =>
                        !ReferenceEquals(index, pending.Index) &&
                        index.Mod.Id.Equals(
                            pending.Index.Mod.Id,
                            StringComparison.OrdinalIgnoreCase)));
                ResourceAsset? dependency = null;
                PckResourceIndex? dependencyIndex = null;
                foreach (var candidate in candidates)
                {
                    dependency = candidate.Assets.GetValueOrDefault(sourcePath) ??
                                 candidate.TryBuildAsset(sourcePath);
                    if (dependency != null)
                    {
                        dependencyIndex = candidate;
                        break;
                    }
                }

                if (dependency == null || dependencyIndex == null)
                {
                    continue;
                }

                foreach (var dependencyFile in dependency.Files)
                {
                    Enqueue(dependencyIndex, dependencyFile, includeInOverlay: true);
                }

                // Spine atlas 内的页名通常只是相对文件名，不会以 res:// 形式
                // 出现在场景或资源里，因此上面的引用扫描看不到它们。按当前已
                // 引用 atlas 的所在目录补齐贴图资产，不依赖目录命名方式。
                foreach (var textureAsset in GetSiblingAtlasTextureAssets(
                             dependencyIndex,
                             sourcePath))
                {
                    foreach (var textureFile in textureAsset.Files)
                    {
                        Enqueue(dependencyIndex, textureFile, includeInOverlay: true);
                    }
                }
            }
        }

        return files;

        void Enqueue(PckResourceIndex index, ResourceFile file, bool includeInOverlay)
        {
            if (includeInOverlay)
            {
                files[file.Path] = file;
            }

            var key = index.Mod.Id + "\n" + file.Path;
            if (queued.Add(key))
            {
                queue.Enqueue((index, file));
            }
        }
    }

    private static bool IsProviderLocalizationFile(string path, string providerId)
    {
        return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
               TryGetLocalizationProviderId(path, out var ownerId) &&
               ownerId.Equals(providerId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCharacterLocalizationFile(string path) =>
        path.EndsWith("/characters.json", StringComparison.OrdinalIgnoreCase);

    private static bool IsProviderProjectControlFile(string path)
    {
        if (path.Equals("res://project.binary", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("res://project.godot", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("res://export_presets.cfg", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".gdextension", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return path.StartsWith("res://.godot/", StringComparison.OrdinalIgnoreCase) &&
               !path.StartsWith("res://.godot/imported/", StringComparison.OrdinalIgnoreCase) &&
               !path.StartsWith("res://.godot/exported/", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<ResourceAsset> GetSiblingAtlasTextureAssets(
        PckResourceIndex index,
        string atlasSourcePath)
    {
        if (!atlasSourcePath.EndsWith(".atlas", StringComparison.OrdinalIgnoreCase) &&
            !atlasSourcePath.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        var separator = atlasSourcePath.LastIndexOf('/');
        if (separator < 0)
        {
            yield break;
        }

        var directory = atlasSourcePath[..(separator + 1)];
        var sourcePaths = index.Assets.Keys
            .Concat(index.Archive.Paths.Select(NormalizeAtlasTextureCandidatePath))
            .Where(path => path != null)
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var sourcePath in sourcePaths)
        {
            if (!IsAtlasTextureSourcePath(sourcePath) ||
                !sourcePath.StartsWith(directory, StringComparison.OrdinalIgnoreCase) ||
                sourcePath[directory.Length..].Contains('/'))
            {
                continue;
            }

            var asset = index.Assets.GetValueOrDefault(sourcePath) ??
                        index.TryBuildAsset(sourcePath);
            if (asset != null)
            {
                yield return asset;
            }
        }
    }

    private static string? NormalizeAtlasTextureCandidatePath(string path)
    {
        if (path.EndsWith(".import", StringComparison.OrdinalIgnoreCase))
        {
            return path[..^7];
        }

        if (path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase))
        {
            return path[..^6];
        }

        return IsAtlasTextureSourcePath(path) ? path : null;
    }

    private static bool IsAtlasTextureSourcePath(string path) =>
        path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);

    private static bool IsProviderNamespacePath(string path, string idToken)
    {
        if (idToken.Length == 0 || !path.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = path[6..];
        var separator = relative.IndexOf('/');
        var topLevel = separator < 0 ? relative : relative[..separator];
        var topLevelToken = NormalizeResourceToken(topLevel);
        return topLevelToken.Equals(idToken, StringComparison.OrdinalIgnoreCase) ||
               topLevelToken.StartsWith(idToken, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeResourceToken(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>
    /// Registers pure asset card-art packs as first-class card options. A pack lists artwork
    /// per vanilla portrait path, so each card is matched through the game's own catalog entry
    /// instead of through any provider namespace or folder convention.
    /// </summary>
    /// <returns>The card types covered by at least one pack, and the packs that were used.</returns>
    public (IReadOnlySet<string> CardTypes, IReadOnlyList<CardArtPack> UsedPacks) AttachCardArtPacks(
        IEnumerable<CardArtPack> packs,
        IEnumerable<CardCatalogEntry> cards)
    {
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedPacks = new List<CardArtPack>();
        // A catalog built without its constructor (test fixtures) has nowhere to store options.
        if (_artPackCardGroups == null)
        {
            return (covered, usedPacks);
        }

        var cardEntries = cards
            .Where(card => !string.IsNullOrWhiteSpace(card.PortraitPath))
            .ToArray();

        foreach (var pack in packs)
        {
            var byGroup = new Dictionary<string, (Dictionary<string, ResourceAsset> Assets,
                Dictionary<string, string> Portraits, Dictionary<string, CardPresentationDefinition> Presentations)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var packCard in pack.Cards)
            {
                var card = FindCardForPackEntry(packCard, cardEntries);
                if (card == null ||
                    !packCard.SourcePath.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var groupId = card.CatalogGroupId;
                if (string.IsNullOrWhiteSpace(groupId))
                {
                    continue;
                }

                // Create the option lazily so a pack that matches nothing registers nothing.
                if (!byGroup.TryGetValue(groupId, out var bucket))
                {
                    bucket = (new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        new Dictionary<string, CardPresentationDefinition>(StringComparer.OrdinalIgnoreCase));
                    byGroup.Add(groupId, bucket);
                }

                var asset = new ResourceAsset(packCard.SourcePath);
                asset.AddInlineFile(packCard.SourcePath, packCard.Bytes, packCard.SourceStamp);
                bucket.Assets[packCard.SourcePath] = asset;
                bucket.Portraits[card.TypeName] = packCard.SourcePath;
                // Each card takes the canvas its artwork was composed for: a card-shaped image
                // covers the whole card, an art window crop keeps the game's framed layout.
                if (CardArtPackScanPolicy.BuildCardPresentation(packCard) is { } presentation)
                {
                    bucket.Presentations[card.TypeName] = presentation;
                }

                covered.Add(card.TypeName);
            }

            if (byGroup.Count == 0)
            {
                continue;
            }

            usedPacks.Add(pack);
            BindArtPackWorkshopSource(pack);
            foreach (var (groupId, bucket) in byGroup)
            {
                // Registered as one group per library category, matching how a PCK provider's
                // card option is scoped, so the pack appears on the same rows the player expects.
                AddCardOption(_artPackCardGroups, groupId, new CardSkinOption(
                    pack.Id,
                    pack.Name,
                    bucket.Portraits,
                    new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase),
                    PckAssets: bucket.Assets,
                    ProviderRootPath: pack.Root,
                    ProviderId: pack.Id,
                    Presentations: bucket.Presentations));
            }
        }

        return (covered, usedPacks);
    }

    /// <summary>
    /// A pack is published inside a Workshop item folder, so its artwork belongs to that item.
    /// The item's own manifest is not required to declare the same id, and a pure data pack has
    /// no PCK for the loader to register as a provider, so the export cannot rely on either:
    /// binding the folder here keeps the active-item state and submission candidates in step
    /// with the artwork that was actually taken over.
    /// </summary>
    private void BindArtPackWorkshopSource(CardArtPack pack)
    {
        var workshopId = WorkshopSourceId(pack.Root);
        if (workshopId == 0 || _workshopSourceIds == null)
        {
            return;
        }

        _workshopSourceIds[pack.Id] = workshopId;
    }

    /// <summary>
    /// Card types a pack supplies. A pack addresses cards by artwork path, so a covered card
    /// whose pool lives in another library category must still be listed there.
    /// </summary>
    public IReadOnlySet<string> GetArtPackCardTypes() =>
        (_artPackCardGroups?.Values ?? Enumerable.Empty<CardSkinGroup>())
            .SelectMany(group => group.Options)
            .SelectMany(option => option.NormalPortraits.Keys)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static CardCatalogEntry? FindCardForPackEntry(
        CardArtPackCard packCard,
        IReadOnlyList<CardCatalogEntry> cards) =>
        ResolveCardForPortraitStem(packCard.CardId, cards, packCard.SourcePath);

    /// <summary>
    /// Resolves the card a portrait file is named after. A bundle entry and a provider's own image
    /// file both identify their card by name, so both go through this single rule. An ambiguous
    /// name resolves to nothing: one name must never be routed to an arbitrary card.
    /// </summary>
    internal static CardCatalogEntry? ResolveCardForPortraitStem(
        string stem,
        IReadOnlyList<CardCatalogEntry> cards,
        string? sourcePath = null)
    {
        var token = NormalizeCardToken(stem);
        if (token.Length == 0)
        {
            return null;
        }

        var context = GetCardStemResolutionContext(cards);
        var sourceCategory = TryGetCardArtIdentity(sourcePath, knownPoolGroups: context.KnownPoolGroups)?.Category;
        CardCatalogEntry? best = null;
        var bestScore = -1;
        var tied = false;
        foreach (var entry in context.Entries)
        {
            if (!(entry.PortraitStem != null && CardStemsMatch(token, entry.PortraitStem)) &&
                !CardStemsMatch(token, entry.TypeStem))
            {
                continue;
            }

            var card = entry.Card;
            var sourceMatchesPool = !string.IsNullOrEmpty(sourceCategory) &&
                sourceCategory.Equals(card.PoolGroupId, StringComparison.OrdinalIgnoreCase);
            var score = !string.IsNullOrEmpty(sourceCategory) && context.KnownPoolGroups.Contains(sourceCategory)
                ? (sourceMatchesPool ? 2 : -1)
                : card.IsGameCard ? 1 : 0;
            if (score < 0 || score < bestScore) continue;
            if (score == bestScore)
            {
                tied = true;
                continue;
            }

            best = card;
            bestScore = score;
            tied = false;
        }

        return tied ? null : best;
    }

    private static CardStemResolutionContext GetCardStemResolutionContext(
        IReadOnlyList<CardCatalogEntry> cards)
    {
        if (CardStemResolutionCache.TryGetValue(cards, out var cached) &&
            cached.Count == cards.Count)
        {
            return cached;
        }

        var knownPoolGroups = cards
            .Select(card => card.PoolGroupId)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries = new PreparedStemCard[cards.Count];
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var identity = TryCreateCardMatchIdentity(
                card.TypeName,
                card.PortraitPath,
                card.PoolGroupId,
                knownCardGroups: null,
                knownPoolGroups);
            entries[i] = new PreparedStemCard(
                card,
                identity?.TypeStem ?? NormalizeCardToken(card.TypeName),
                identity is { HasForeignPortrait: false } resolved ? resolved.Portrait.Stem : null);
        }

        var built = new CardStemResolutionContext(cards.Count, entries, knownPoolGroups);
        CardStemResolutionCache.AddOrUpdate(cards, built);
        return built;
    }

    public void FinalizeCardGroups(IEnumerable<CardCatalogEntry> cards)
    {
        var cardEntries = cards
            .Where(card => !string.IsNullOrWhiteSpace(card.PortraitPath) &&
                           !string.IsNullOrWhiteSpace(card.CatalogGroupId) &&
                           !string.IsNullOrWhiteSpace(card.FilterGroupId))
            .ToArray();
        var cardsByType = cardEntries
            .GroupBy(card => card.TypeName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                entries => entries.Key,
                entries => entries.First(),
                StringComparer.OrdinalIgnoreCase);
        var knownPoolGroups = cardEntries
            .Select(card => card.PoolGroupId)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownCardGroups = cardEntries
            .SelectMany(card => new[]
            {
                card.CatalogGroupId,
                card.FilterGroupId,
                card.PoolGroupId,
                TryGetCardPortraitGroup(card.PortraitPath)
            })
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Cast<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _cardTypesSharedAcrossPools = cardEntries
            .GroupBy(card => card.TypeName, StringComparer.OrdinalIgnoreCase)
            .Where(entries => entries.Select(card => card.PoolGroupId)
                .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
            .Select(entries => entries.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _knownCardPoolGroups = knownPoolGroups;
        _knownCardGroups = knownCardGroups;
        var preparedCards = cardEntries
            .Select(card => new PreparedCard(
                card,
                TryCreateCardMatchIdentity(
                    card.TypeName,
                    card.PortraitPath,
                    card.PoolGroupId,
                    knownCardGroups,
                    knownPoolGroups)))
            .ToArray();
        var assetIdentityCache = new Dictionary<string, CardArtIdentity?>(StringComparer.OrdinalIgnoreCase);
        CardArtIdentity? ResolveAssetIdentity(string path)
        {
            if (!assetIdentityCache.TryGetValue(path, out var identity))
            {
                identity = TryGetCardArtIdentity(path, knownCardGroups, knownPoolGroups);
                assetIdentityCache[path] = identity;
            }

            return identity;
        }
        var uniqueCardTypesByStem = BuildUniqueCardTypesByStem(preparedCards);
        var groups = new Dictionary<string, CardSkinGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var configuredGroup in _configuredCardGroups)
        {
            foreach (var option in configuredGroup.Options)
            {
                AddCardOption(groups, configuredGroup.Id, option);

                var specialGroupIds = option.NormalPortraits.Keys
                    .Concat(option.AncientPortraits.Keys)
                    .Concat(option.CardPresentations.Keys)
                    .Select(cardType => cardsByType.GetValueOrDefault(cardType))
                    .Where(card => card != null &&
                                   !card.FilterGroupId.Equals(
                                       configuredGroup.Id,
                                       StringComparison.OrdinalIgnoreCase))
                    .Select(card => card!.FilterGroupId)
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var specialGroupId in specialGroupIds)
                {
                    var normal = option.NormalPortraits
                        .Where(pair => cardsByType.TryGetValue(pair.Key, out var card) &&
                                       card.FilterGroupId.Equals(
                                           specialGroupId,
                                           StringComparison.OrdinalIgnoreCase))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                    var ancient = option.AncientPortraits
                        .Where(pair => cardsByType.TryGetValue(pair.Key, out var card) &&
                                       card.FilterGroupId.Equals(
                                           specialGroupId,
                                           StringComparison.OrdinalIgnoreCase))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                    var presentations = option.CardPresentations
                        .Where(pair => cardsByType.TryGetValue(pair.Key, out var card) &&
                                       card.FilterGroupId.Equals(
                                           specialGroupId,
                                           StringComparison.OrdinalIgnoreCase))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                    AddCardOption(groups, specialGroupId, option with
                    {
                        NormalPortraits = normal,
                        AncientPortraits = ancient,
                        Assets = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                        CardPresentations = presentations
                    });
                }
            }
        }

        var unscopedCardOwners = new Dictionary<string, CardCatalogEntry?>(StringComparer.OrdinalIgnoreCase);
        CardCatalogEntry? ResolveUnscopedOwner(string stem)
        {
            if (!unscopedCardOwners.TryGetValue(stem, out var owner))
            {
                owner = ResolveCardForPortraitStem(stem, cardEntries);
                unscopedCardOwners[stem] = owner;
            }
            return owner;
        }

        foreach (var option in _pckCardOptions)
        {
            var preparedAssets = option.Assets
                .Select(pair => new PreparedCardAsset(pair.Key, pair.Value, ResolveAssetIdentity(pair.Key)))
                .ToArray();
            var assetsByGroup = new Dictionary<string, Dictionary<string, ResourceAsset>>(
                StringComparer.OrdinalIgnoreCase);
            var normalByGroup = new Dictionary<string, Dictionary<string, string>>(
                StringComparer.OrdinalIgnoreCase);
            var ancientByGroup = new Dictionary<string, Dictionary<string, AncientCardPortrait>>(
                StringComparer.OrdinalIgnoreCase);
            var presentationsByGroup =
                new Dictionary<string, Dictionary<string, CardPresentationDefinition>>(
                    StringComparer.OrdinalIgnoreCase);
            foreach (var preparedCard in preparedCards)
            {
                var card = preparedCard.Entry;
                var assets = preparedCard.Identity is { } cardIdentity
                    ? preparedAssets
                        .Where(asset => asset.Identity is { } assetIdentity &&
                                        CardArtMatches(assetIdentity, cardIdentity) &&
                                        (!string.IsNullOrEmpty(assetIdentity.Category) ||
                                         ReferenceEquals(ResolveUnscopedOwner(assetIdentity.Stem), card)))
                        .Select(asset => new KeyValuePair<string, ResourceAsset>(asset.Path, asset.Asset))
                        .ToArray()
                    : [];
                var hasPresentation = option.CardPresentations.TryGetValue(
                    card.TypeName,
                    out var presentation);
                var hasNormalPortrait = option.NormalPortraits.TryGetValue(
                    card.TypeName,
                    out var normalPortrait);
                if (option.StatefulArt != null)
                {
                    normalPortrait = option.StatefulArt.DefaultPortrait(card, option.Assets);
                    hasNormalPortrait = normalPortrait != null;
                    assets = hasNormalPortrait
                        ? new[] { new KeyValuePair<string, ResourceAsset>(normalPortrait!, option.Assets[normalPortrait!]) }
                        : [];
                }
                var hasAncientPortrait = option.AncientPortraits.TryGetValue(
                    card.TypeName,
                    out var ancientPortrait);
                if (assets.Length == 0 &&
                    !hasNormalPortrait &&
                    !hasAncientPortrait &&
                    preparedCard.Identity is { } sharedCardIdentity &&
                    TryGetUniqueSharedPoolPortrait(
                        preparedAssets,
                        card,
                        sharedCardIdentity,
                        uniqueCardTypesByStem,
                        out var sharedPoolPortrait))
                {
                    // Some character-skin authors store generated/token cards under their
                    // character directory (for example silent/shiv) even though the game owns
                    // that card through a shared pool (token/shiv). Route an exact, globally
                    // unambiguous stem as an explicit per-card portrait. Keeping it out of the
                    // group's broad asset matcher prevents the cross-character/card-type leaks
                    // that a blanket category bypass would reintroduce.
                    hasNormalPortrait = true;
                    normalPortrait = sharedPoolPortrait;
                }
                if (assets.Length == 0 &&
                    !hasNormalPortrait &&
                    !hasAncientPortrait &&
                    !hasPresentation)
                {
                    continue;
                }

                var groupId = card.FilterGroupId.Equals(
                    card.CatalogGroupId,
                    StringComparison.OrdinalIgnoreCase)
                    ? card.CatalogGroupId
                    : card.FilterGroupId;
                if (!assetsByGroup.TryGetValue(groupId, out var groupAssets))
                {
                    groupAssets = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
                    assetsByGroup.Add(groupId, groupAssets);
                }

                foreach (var asset in assets)
                {
                    groupAssets[asset.Key] = asset.Value;
                }
                if (hasNormalPortrait && normalPortrait != null)
                {
                    if (!normalByGroup.TryGetValue(groupId, out var groupPortraits))
                    {
                        groupPortraits = new Dictionary<string, string>(
                            StringComparer.OrdinalIgnoreCase);
                        normalByGroup.Add(groupId, groupPortraits);
                    }
                    groupPortraits[card.TypeName] = normalPortrait;
                }
                if (hasAncientPortrait && ancientPortrait != null)
                {
                    if (!ancientByGroup.TryGetValue(groupId, out var groupPortraits))
                    {
                        groupPortraits = new Dictionary<string, AncientCardPortrait>(
                            StringComparer.OrdinalIgnoreCase);
                        ancientByGroup.Add(groupId, groupPortraits);
                    }
                    groupPortraits[card.TypeName] = ancientPortrait;
                }
                if (hasPresentation && presentation != null)
                {
                    if (!presentationsByGroup.TryGetValue(groupId, out var groupPresentations))
                    {
                        groupPresentations = new Dictionary<string, CardPresentationDefinition>(
                            StringComparer.OrdinalIgnoreCase);
                        presentationsByGroup.Add(groupId, groupPresentations);
                    }
                    groupPresentations[card.TypeName] = presentation;
                }
            }

            foreach (var groupId in assetsByGroup.Keys
                         .Union(normalByGroup.Keys, StringComparer.OrdinalIgnoreCase)
                         .Union(ancientByGroup.Keys, StringComparer.OrdinalIgnoreCase)
                         .Union(presentationsByGroup.Keys, StringComparer.OrdinalIgnoreCase))
            {
                AddCardOption(groups, groupId, option with
                {
                    NormalPortraits = normalByGroup.GetValueOrDefault(groupId) ??
                                      new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    AncientPortraits = ancientByGroup.GetValueOrDefault(groupId) ??
                                       new Dictionary<string, AncientCardPortrait>(
                                           StringComparer.OrdinalIgnoreCase),
                    Assets = assetsByGroup.GetValueOrDefault(groupId) ??
                             new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                    CardPresentations = presentationsByGroup.GetValueOrDefault(groupId) ??
                                        new Dictionary<string, CardPresentationDefinition>(
                                            StringComparer.OrdinalIgnoreCase)
                });
            }
        }

        // Merge bundles after PCK providers so a provider that declares the same id keeps its
        // own definition, and a pack-only card still reaches the library listing below.
        // A catalog built without its constructor (test fixtures) simply has no packs.
        foreach (var artPackGroup in _artPackCardGroups?.Values ?? Enumerable.Empty<CardSkinGroup>())
        {
            foreach (var option in artPackGroup.Options)
            {
                AddCardOption(groups, artPackGroup.Id, option);
            }
        }

        // A character's Ancient cards appear in both library filters. Mirror only each
        // matching card's complete provider definition, not the whole Ancient pack. The
        // canonical Ancient group remains intact for existing presets and resource paths.
        foreach (var preparedCard in preparedCards.Where(prepared => prepared.Entry.IsCharacterPool &&
                     prepared.Entry.FilterGroupId.Equals("ancients", StringComparison.OrdinalIgnoreCase)))
        {
            var card = preparedCard.Entry;
            var options = groups.Values.Where(group =>
                    group.Id.Equals(card.PoolGroupId, StringComparison.OrdinalIgnoreCase) ||
                    group.Id.Equals("ancients", StringComparison.OrdinalIgnoreCase))
                .SelectMany(group => group.Options)
                .GroupBy(option => option.Id, StringComparer.OrdinalIgnoreCase)
                .Select(options => options.Aggregate((left, right) => left.Merge(right)))
                .ToArray();
            foreach (var option in options)
            {
                var normal = option.NormalPortraits.Where(pair => pair.Key.Equals(card.TypeName,
                    StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);
                var ancient = option.AncientPortraits.Where(pair => pair.Key.Equals(card.TypeName,
                    StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);
                var presentations = option.CardPresentations.Where(pair => pair.Key.Equals(card.TypeName,
                    StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);
                var assets = preparedCard.Identity is { } cardIdentity
                    ? option.Assets
                        .Where(pair => ResolveAssetIdentity(pair.Key) is { } assetIdentity &&
                                       CardArtMatches(assetIdentity, cardIdentity))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
                // Bundle paths are private and may have no recognizable card-pool directory.
                // The explicit binding is enough to carry the exact resource into both groups.
                foreach (var path in normal.Values)
                {
                    if (option.Assets.TryGetValue(path, out var asset)) assets[path] = asset;
                }
                if (normal.Count + ancient.Count + presentations.Count + assets.Count == 0) continue;
                var scoped = option with
                {
                    NormalPortraits = normal, AncientPortraits = ancient,
                    CardPresentations = presentations, Assets = assets,
                    CardNames = option.CardNames.Where(pair => pair.Key.Equals(card.TypeName,
                        StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value,
                        StringComparer.OrdinalIgnoreCase)
                };
                AddCardOption(groups, card.PoolGroupId, scoped);
                AddCardOption(groups, "ancients", scoped);
            }
        }

        // Every card a pack addresses is listed under its own library filters, including cards
        // whose baseline portrait lives in another category (a token inside a character pack).
        foreach (var coveredType in GetArtPackCardTypes())
        {
            if (!cardsByType.TryGetValue(coveredType, out var coveredCard))
            {
                continue;
            }

            foreach (var groupId in new[] { coveredCard.CatalogGroupId, coveredCard.FilterGroupId }
                         .Where(id => !string.IsNullOrWhiteSpace(id))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!groups.TryGetValue(groupId, out var coveredGroup))
                {
                    continue;
                }

                foreach (var option in coveredGroup.Options.ToArray())
                {
                    if (!option.NormalPortraits.ContainsKey(coveredType) &&
                        !option.CardPresentations.ContainsKey(coveredType))
                    {
                        continue;
                    }

                    AddCardOption(groups, groupId, option with
                    {
                        NormalPortraits = option.NormalPortraits
                            .Where(pair => pair.Key.Equals(coveredType, StringComparison.OrdinalIgnoreCase))
                            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
                        AncientPortraits = new Dictionary<string, AncientCardPortrait>(
                            StringComparer.OrdinalIgnoreCase),
                        CardPresentations = option.CardPresentations
                            .Where(pair => pair.Key.Equals(coveredType, StringComparison.OrdinalIgnoreCase))
                            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
                        Assets = option.Assets
                            .Where(pair => pair.Key.Equals(
                                option.NormalPortraits.GetValueOrDefault(coveredType),
                                StringComparison.OrdinalIgnoreCase))
                            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
                    });
                }
            }
        }

        _cardGroups.Clear();
        _cardGroups.AddRange(groups.Values
            .Where(group => group.Options.Count > 0)
            .OrderBy(group => GroupSortOrder(group.Id))
            .ThenBy(group => group.DisplayName, StringComparer.CurrentCultureIgnoreCase));
        foreach (var group in _cardGroups)
        {
            group.Options.Sort((left, right) =>
                string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        _cardCatalogEntries = cardEntries;
        _localCardGroupsSnapshot = _cardGroups.Select(CloneCardGroup).ToList();
    }

    public IReadOnlyList<CardSkinOption> GetExternalCardSignatureOptionsForModel(string cardModelId) =>
        !string.IsNullOrWhiteSpace(cardModelId) &&
        _externalCardSignatureOptionsByModel?.TryGetValue(cardModelId, out var options) == true
            ? options
            : [];

    public CardSkinOption? FindExternalCardSignatureOption(string optionId) =>
        !string.IsNullOrWhiteSpace(optionId) &&
        _externalCardSignatureOptionsById?.TryGetValue(optionId, out var option) == true
            ? option
            : null;

    public IReadOnlyList<string> GetExternalPackageIdsForLegacyRawId(string groupId, string rawId) =>
        !string.IsNullOrWhiteSpace(groupId) &&
        !string.IsNullOrWhiteSpace(rawId) &&
        _externalLegacyRawIdToPackagesByGroup?.TryGetValue(groupId, out var byRawId) == true &&
        byRawId.TryGetValue(rawId, out var packages)
            ? packages
            : [];

    public string? ResolveCardPortraitPathForOption(string groupId, CardSkinOption option, string resourcePath)
    {
        if (option.IsExternalSignature || string.IsNullOrWhiteSpace(resourcePath))
        {
            return null;
        }

        if (ResolveCardProviderAsset(option, resourcePath) != null)
        {
            return resourcePath;
        }

        if (TryGetCardArtIdentity(resourcePath) is not { } pathIdentity)
        {
            return null;
        }

        var preferAncient = groupId.Equals("ancients", StringComparison.OrdinalIgnoreCase) ||
                            resourcePath.Contains("ancient", StringComparison.OrdinalIgnoreCase);
        foreach (var pair in option.AncientPortraits)
        {
            if (!CardStemsMatch(NormalizeCardToken(pair.Key), pathIdentity.Stem))
            {
                continue;
            }

            var first = preferAncient ? pair.Value.AncientPortrait : pair.Value.NormalPortrait;
            var second = preferAncient ? pair.Value.NormalPortrait : pair.Value.AncientPortrait;
            if (!string.IsNullOrWhiteSpace(first) && ResolveCardProviderAsset(option, first) != null)
            {
                return first;
            }

            if (!string.IsNullOrWhiteSpace(second) && ResolveCardProviderAsset(option, second) != null)
            {
                return second;
            }
        }

        foreach (var pair in option.NormalPortraits)
        {
            if (CardStemsMatch(NormalizeCardToken(pair.Key), pathIdentity.Stem) &&
                !string.IsNullOrWhiteSpace(pair.Value) &&
                ResolveCardProviderAsset(option, pair.Value) != null)
            {
                return pair.Value;
            }
        }

        foreach (var assetPath in option.Assets.Keys)
        {
            if (TryGetCardArtIdentity(assetPath) is { } assetIdentity &&
                (string.IsNullOrEmpty(assetIdentity.Category) ||
                 assetIdentity.Category.Equals(pathIdentity.Category, StringComparison.OrdinalIgnoreCase) ||
                 assetIdentity.Category.Equals(groupId, StringComparison.OrdinalIgnoreCase)) &&
                CardStemsMatch(assetIdentity.Stem, pathIdentity.Stem) &&
                ResolveCardProviderAsset(option, assetPath) != null)
            {
                return assetPath;
            }
        }

        return null;
    }

    public void ReplaceExternalCardSignatureOptions(
        IReadOnlyList<ExternalSignatureCatalogEntry> externalEntries)
    {
        var baseGroups = _localCardGroupsSnapshot ??
                         _cardGroups
                             .Select(group =>
                             {
                                 var clone = new CardSkinGroup(group.Id, group.DisplayName);
                                 clone.Options.AddRange(group.Options.Where(option => !option.IsExternalSignature));
                                 return clone;
                             })
                             .Where(group => group.Options.Count > 0)
                             .ToList();

        var groups = baseGroups.ToDictionary(
            group => group.Id,
            CloneCardGroup,
            StringComparer.OrdinalIgnoreCase);

        var externalByModel = _externalCardSignatureOptionsByModel ??= new(StringComparer.OrdinalIgnoreCase);
        var externalById = _externalCardSignatureOptionsById ??= new(StringComparer.OrdinalIgnoreCase);
        var legacyByGroup = _externalLegacyRawIdToPackagesByGroup ??= new(StringComparer.OrdinalIgnoreCase);
        externalByModel.Clear();
        externalById.Clear();
        legacyByGroup.Clear();

        if (externalEntries.Count > 0 && _cardCatalogEntries.Length > 0)
        {
            var cardsByKey = new Dictionary<string, List<CardCatalogEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var card in _cardCatalogEntries)
            {
                var key = !string.IsNullOrWhiteSpace(card.ModelId) ? card.ModelId : card.TypeName;
                if (!cardsByKey.TryGetValue(key, out var list))
                {
                    list = [];
                    cardsByKey.Add(key, list);
                }

                list.Add(card);
            }

            var emptyNormal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var emptyAncient = new Dictionary<string, AncientCardPortrait>(StringComparer.OrdinalIgnoreCase);
            var packageModelsByGroup =
                new Dictionary<string, Dictionary<string, (string DisplayName, Dictionary<string, string> ModelNames)>>(
                    StringComparer.OrdinalIgnoreCase);
            var seenConcreteByModel =
                new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var external in externalEntries)
            {
                var packageOptionId = !string.IsNullOrWhiteSpace(external.PackageOptionId)
                    ? external.PackageOptionId
                    : SignatureCardPresentation.ExternalUnattributedPackageOptionId;
                var packageDisplayName = !string.IsNullOrWhiteSpace(external.PackageDisplayName)
                    ? external.PackageDisplayName
                    : ModLocalization.ExternalSignatureUnattributedMarker;

                var byGroup = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in external.CoveredModelNames)
                {
                    if (!cardsByKey.TryGetValue(pair.Key, out var matchedCards))
                    {
                        continue;
                    }

                    foreach (var card in matchedCards)
                    {
                        var modelKey = !string.IsNullOrWhiteSpace(card.ModelId) ? card.ModelId : card.TypeName;
                        var primaryGroupId = card.FilterGroupId.Equals(
                            card.CatalogGroupId,
                            StringComparison.OrdinalIgnoreCase)
                            ? card.CatalogGroupId
                            : card.FilterGroupId;
                        AddExternalCoverage(byGroup, primaryGroupId, modelKey, pair.Value);

                        if (card.IsCharacterPool &&
                            card.FilterGroupId.Equals("ancients", StringComparison.OrdinalIgnoreCase))
                        {
                            AddExternalCoverage(byGroup, card.PoolGroupId, modelKey, pair.Value);
                            AddExternalCoverage(byGroup, "ancients", modelKey, pair.Value);
                        }

                        if (!seenConcreteByModel.TryGetValue(modelKey, out var seenRawIds))
                        {
                            seenRawIds = new HashSet<string>(StringComparer.Ordinal);
                            seenConcreteByModel.Add(modelKey, seenRawIds);
                        }

                        if (seenRawIds.Add(external.RawSignatureId))
                        {
                            var concreteOption = new CardSkinOption(
                                external.OptionId,
                                external.DisplayName,
                                emptyNormal,
                                emptyAncient)
                            {
                                ExternalSignatureRawId = external.RawSignatureId,
                                ExternalSignaturePackageId = packageOptionId,
                                ExternalSignatureModelNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                                {
                                    [modelKey] = pair.Value
                                }
                            };
                            if (!_externalCardSignatureOptionsByModel.TryGetValue(modelKey, out var modelOptions))
                            {
                                modelOptions = [];
                                _externalCardSignatureOptionsByModel.Add(modelKey, modelOptions);
                            }

                            modelOptions.Add(concreteOption);
                            _externalCardSignatureOptionsById.TryAdd(concreteOption.Id, concreteOption);
                        }
                    }
                }

                foreach (var groupPair in byGroup)
                {
                    if (!packageModelsByGroup.TryGetValue(groupPair.Key, out var byPackage))
                    {
                        byPackage = new Dictionary<string, (string DisplayName, Dictionary<string, string> ModelNames)>(
                            StringComparer.OrdinalIgnoreCase);
                        packageModelsByGroup.Add(groupPair.Key, byPackage);
                    }

                    if (!byPackage.TryGetValue(packageOptionId, out var packageEntry))
                    {
                        packageEntry = (
                            packageDisplayName,
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                        byPackage.Add(packageOptionId, packageEntry);
                    }

                    foreach (var modelPair in groupPair.Value)
                    {
                        if (!packageEntry.ModelNames.ContainsKey(modelPair.Key))
                        {
                            packageEntry.ModelNames[modelPair.Key] = modelPair.Value;
                        }
                    }

                    if (!_externalLegacyRawIdToPackagesByGroup.TryGetValue(groupPair.Key, out var byRawId))
                    {
                        byRawId = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                        _externalLegacyRawIdToPackagesByGroup.Add(groupPair.Key, byRawId);
                    }

                    if (!byRawId.TryGetValue(external.RawSignatureId, out var pkgList))
                    {
                        pkgList = [];
                        byRawId.Add(external.RawSignatureId, pkgList);
                    }

                    if (!pkgList.Contains(packageOptionId, StringComparer.OrdinalIgnoreCase))
                    {
                        pkgList.Add(packageOptionId);
                    }
                }
            }

            foreach (var groupPair in packageModelsByGroup)
            {
                foreach (var packagePair in groupPair.Value)
                {
                    var packageOption = new CardSkinOption(
                        packagePair.Key,
                        packagePair.Value.DisplayName,
                        emptyNormal,
                        emptyAncient)
                    {
                        ExternalSignaturePackageId = packagePair.Key,
                        ExternalSignatureModelNames = packagePair.Value.ModelNames
                    };
                    AddCardOption(groups, groupPair.Key, packageOption);
                }
            }

            foreach (var modelOptions in _externalCardSignatureOptionsByModel.Values)
            {
                modelOptions.Sort((left, right) =>
                {
                    var cmp = string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
                    return cmp != 0
                        ? cmp
                        : string.CompareOrdinal(left.ExternalSignatureRawId, right.ExternalSignatureRawId);
                });
            }

            foreach (var byRawId in _externalLegacyRawIdToPackagesByGroup.Values)
            {
                foreach (var pkgList in byRawId.Values)
                {
                    pkgList.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
        }

        _cardGroups.Clear();
        _cardGroups.AddRange(groups.Values
            .Where(group => group.Options.Count > 0)
            .OrderBy(group => GroupSortOrder(group.Id))
            .ThenBy(group => group.DisplayName, StringComparer.CurrentCultureIgnoreCase));
        foreach (var group in _cardGroups)
        {
            group.Options.Sort((left, right) =>
                string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
        }
    }

    private static void AddExternalCoverage(
        IDictionary<string, Dictionary<string, string>> byGroup,
        string groupId,
        string modelId,
        string localizedName)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return;
        }

        if (!byGroup.TryGetValue(groupId, out var models))
        {
            models = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byGroup.Add(groupId, models);
        }

        if (!models.ContainsKey(modelId))
        {
            models[modelId] = localizedName;
        }
    }

    private static CardSkinGroup CloneCardGroup(CardSkinGroup source)
    {
        var clone = new CardSkinGroup(source.Id, source.DisplayName);
        clone.Options.AddRange(source.Options);
        return clone;
    }

    private static IReadOnlyDictionary<string, string> BuildUniqueCardTypesByStem(
        IReadOnlyList<PreparedCard> cards)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var prepared in cards)
        {
            var card = prepared.Entry;
            var typeStem = prepared.Identity?.TypeStem ?? NormalizeCardToken(card.TypeName);
            var portraitStem = prepared.Identity is { HasForeignPortrait: false } identity
                ? identity.Portrait.Stem
                : null;
            var stems = new[]
                {
                    typeStem,
                    portraitStem
                }
                .Where(stem => !string.IsNullOrWhiteSpace(stem))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var stem in stems)
            {
                if (ambiguous.Contains(stem))
                {
                    continue;
                }

                if (owners.TryGetValue(stem, out var owner) &&
                    !owner.Equals(card.TypeName, StringComparison.OrdinalIgnoreCase))
                {
                    owners.Remove(stem);
                    ambiguous.Add(stem);
                    continue;
                }

                owners[stem] = card.TypeName;
            }
        }

        return owners;
    }

    private static bool TryGetUniqueSharedPoolPortrait(
        IReadOnlyList<PreparedCardAsset> preparedAssets,
        CardCatalogEntry card,
        CardMatchIdentity cardIdentity,
        IReadOnlyDictionary<string, string> uniqueCardTypesByStem,
        out string portraitPath)
    {
        portraitPath = string.Empty;
        if (card.PoolGroupId.Equals(card.FilterGroupId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidates = preparedAssets
            .Where(candidate => candidate.Identity is { } assetIdentity &&
                                !string.IsNullOrWhiteSpace(assetIdentity.Category) &&
                                !assetIdentity.Category.Equals(
                                    card.PoolGroupId,
                                    StringComparison.OrdinalIgnoreCase) &&
                                !assetIdentity.Category.Equals(
                                    cardIdentity.Portrait.Category,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (assetIdentity.Stem.Equals(
                                     cardIdentity.TypeStem,
                                     StringComparison.OrdinalIgnoreCase) ||
                                 (!cardIdentity.HasForeignPortrait && assetIdentity.Stem.Equals(
                                     cardIdentity.Portrait.Stem,
                                     StringComparison.OrdinalIgnoreCase))) &&
                                uniqueCardTypesByStem.TryGetValue(
                                    assetIdentity.Stem,
                                    out var owner) &&
                                owner.Equals(card.TypeName, StringComparison.OrdinalIgnoreCase))
            .Select(candidate => candidate.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => SharedPoolPortraitScore(path))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (candidates.Length == 0)
        {
            return false;
        }

        portraitPath = candidates[0];
        return true;
    }

    private static int SharedPoolPortraitScore(string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        return extension.Equals(".tres", StringComparison.OrdinalIgnoreCase) ? 0 :
            extension.Equals(".res", StringComparison.OrdinalIgnoreCase) ? 1 :
            extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
    }

    private static void AddCardOption(
        IDictionary<string, CardSkinGroup> groups,
        string groupId,
        CardSkinOption option)
    {
        if (!groups.TryGetValue(groupId, out var group))
        {
            group = new CardSkinGroup(groupId, DisplayName(groupId));
            groups.Add(groupId, group);
        }

        var existingIndex = group.Options.FindIndex(existing =>
            existing.Id.Equals(option.Id, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            group.Options[existingIndex] = group.Options[existingIndex].Merge(option);
        }
        else
        {
            group.Options.Add(option);
        }
    }

    public IReadOnlySet<string> GetAffectedSourcePaths(string groupId)
    {
        var group = Groups.First(group =>
            group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var affected = group.Options
            .SelectMany(option => option.Assets.Keys)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var index in _baselineIndexes)
        {
            foreach (var sourcePath in index.Assets.Keys)
            {
                var identity = TryGetPrimaryGroup(sourcePath);
                if (identity?.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase) == true &&
                    sourcePath.EndsWith(".tres", StringComparison.OrdinalIgnoreCase))
                {
                    affected.Add(sourcePath);
                }
            }
        }

        return affected;
    }

    public IReadOnlySet<string> GetRuntimeDependencyRestoreGroups(
        string loadedGroupId,
        IEnumerable<string> dependencyPaths)
    {
        var mountedPaths = dependencyPaths
            .Select(NormalizeTakeoverPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mountedPaths.Count == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var affectedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in Groups.Where(group =>
                     !group.Id.Equals(loadedGroupId, StringComparison.OrdinalIgnoreCase)))
        {
            var overlaps = group.Options
                .SelectMany(option => option.Assets)
                .Any(pair =>
                    mountedPaths.Contains(NormalizeTakeoverPath(pair.Key)) ||
                    pair.Value.Files.Any(file =>
                        mountedPaths.Contains(NormalizeTakeoverPath(file.Path))));
            if (overlaps)
            {
                affectedGroups.Add(group.Id);
            }
        }

        return affectedGroups;
    }

    public Dictionary<string, ResourceFile> BuildBaselineDependencyOverlay(
        IEnumerable<string> dependencyPaths)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        var sourcePaths = dependencyPaths
            .Select(NormalizeTakeoverPath)
            .Select(StripResourceRedirectSuffix)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var sourcePath in sourcePaths)
        {
            var baseline = ResolveBaseline(sourcePath);
            if (baseline == null)
            {
                continue;
            }

            foreach (var file in baseline.Files)
            {
                var targetPath = MapAssetFilePath(sourcePath, baseline.SourcePath, file.Path);
                files[targetPath] = file;
                var takeoverPath = NormalizeTakeoverPath(targetPath);
                if (!takeoverPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    files[takeoverPath] = file;
                }
            }
        }

        // 临时性能探针：这条路径最容易被"提权过的完整包"撑大（几千个规范路径逐个回查基线）。
        PerfTrace.Report(
            $"BuildBaselineDependencyOverlay {sourcePaths.Length} 路径",
            watch.Elapsed.TotalMilliseconds,
            files.Count);
        return files;
    }

    /// <summary>
    /// 只从游戏原包还原规范路径。提权挂载的完整皮肤包也会登记进基线索引，直接走
    /// <see cref="ResolveBaseline"/> 会把提供者自己的文件当成「游戏原样」写回校正包
    /// （midori_black 那个 247 字节的 osty.tscn 壳就是这样把奥斯提分身身体换成了猫）。
    /// 这里限定在游戏归档内：提供者私有资源（游戏里没有的路径）不还原，继续由被挂载的包提供。
    /// </summary>
    public Dictionary<string, ResourceFile> BuildGameBaselineOverlay(
        IEnumerable<string> resourcePaths)
    {
        var files = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        if (_baselineIndexes.Count == 0)
        {
            return files;
        }

        // 索引 0 永远是游戏本体（Build 里第一个加入），后面的都是皮肤/框架包。
        var gameIndex = _baselineIndexes[0];
        var sourcePaths = resourcePaths
            .Select(NormalizeTakeoverPath)
            .Select(StripResourceRedirectSuffix)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var sourcePath in sourcePaths)
        {
            var baseline = gameIndex.Assets.GetValueOrDefault(sourcePath) ??
                           gameIndex.TryBuildAsset(sourcePath);
            if (baseline == null)
            {
                continue;
            }

            foreach (var file in baseline.Files)
            {
                var targetPath = MapAssetFilePath(sourcePath, baseline.SourcePath, file.Path);
                files[targetPath] = file;
                var takeoverPath = NormalizeTakeoverPath(targetPath);
                if (!takeoverPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    files[takeoverPath] = file;
                }
            }
        }

        return files;
    }

    public RuntimeResourceOverlay BuildRuntimeResourceOverlay(
        string groupId,
        string selectionId,
        IReadOnlyCollection<string> resourcePaths,
        string aliasToken,
        bool includeProviderDependencies = false,
        bool reuseMountedPrivateDependencies = false)
    {
        var group = Groups.First(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        var selected = FrameworkRegistryCooperation.FilterAssets(group.Options.FirstOrDefault(option =>
            option.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase)));
        // Runtime callers ask for the exact resources needed by the current screen/context.
        // Pulling every asset in the group made a character-select icon request also copy the
        // combat, merchant and rest-site scenes into a new PCK. Dependencies of the requested
        // roots are collected below, so unrelated top-level assets must stay lazy.
        var sourcePaths = resourcePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        IncludeAtlasTexturePages(selected, sourcePaths);

        var resources = new List<RuntimeResource>();
        foreach (var sourcePath in sourcePaths)
        {
            var baseline = ResolveBaseline(sourcePath);
            var providerRelic = selected != null &&
                                (IsRelicAtlasSpritePath(sourcePath) || IsRelicBigIconPath(sourcePath)) &&
                                TryResolveProviderAsset(selected, sourcePath, out var providerRelicAsset, groupId)
                ? providerRelicAsset
                : null;
            // A provider may override a canonical scene the character option never declares:
            // orb visuals (scenes/orbs/orb_visuals/*), UI scenes, or any other game path packed
            // with the same canonical name. Look the requested path up in the selection's own
            // PCK before falling back to the game baseline, so "a teammate's skin also changes
            // orbs / frames / panels" works for every pack with the same layout, not only for
            // full-runtime ones.
            var providerCanonical = selected == null ||
                                    IsRelicAtlasSpritePath(sourcePath) ||
                                    IsRelicBigIconPath(sourcePath)
                ? null
                : GetSelectionProviderIndexes(selected)
                    .Select(index => index.Assets.GetValueOrDefault(sourcePath))
                    .FirstOrDefault(asset => asset != null);
            var primary = providerRelic ??
                          (selected != null && selected.Assets.TryGetValue(sourcePath, out var selectedAsset)
                ? selectedAsset
                : providerCanonical ??
                  (selected?.ManagedMonsterScene != null &&
                  sourcePath.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase)
                    ? selected.ManagedMonsterScene
                    : baseline));
            // Ready-time character skins can supply only a private skeleton path, without
            // replacing a canonical scene. An explicitly requested private root must come
            // from the selected provider and enter the same skeleton/atlas isolation chain.
            // Do not override game baselines or widen ordinary resource replacement ownership.
            if (primary == null && selected?.IsDirectCharacterRuntimeProvider == true)
            {
                primary = GetSelectionProviderIndexes(selected)
                    // Stage 2/3 resources may only be auxiliary files: no canonical scene
                    // references them until a click. Build this explicit root from the exact
                    // selected package instead of returning an empty isolation overlay.
                    .Select(index => index.Assets.GetValueOrDefault(sourcePath) ?? index.TryBuildAsset(sourcePath))
                    .FirstOrDefault(asset => asset != null);
            }
            if (primary == null)
            {
                continue;
            }

            resources.Add(CreateRuntimeResource(sourcePath, primary, baseline));
        }

        var usesInstanceAnimation = selected != null && ProviderUsesInstanceAnimation(selected.EffectiveProviderId);
        var externalUi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mountedPrivate = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IncludeAliasedDependencyChain(
            selected,
            resources,
            reuseMountedPrivateDependencies,
            isolateBinaryDependencies: usesInstanceAnimation,
            externalUi: externalUi, mountedPrivate: mountedPrivate);

        var overlay = BuildAliasedResourceOverlay(
            resources,
            resourcePaths,
            aliasToken,
            redirectDirectScenesAtCanonicalPath: !usesInstanceAnimation,
            isolateBinaryDependencies: usesInstanceAnimation,
            externalUi: externalUi, mountedPrivate: mountedPrivate);
        if (usesInstanceAnimation)
        {
            return ValidateSpinePages(overlay);
        }

        if (selected == null ||
            !includeProviderDependencies ||
            reuseMountedPrivateDependencies ||
            ProviderUsesFullRuntime(selected.Id))
        {
            // A coherent full-runtime selection is mounted once by BuildOverlay before any
            // preview/combat scene is rebuilt. Copying the same complete provider package into
            // every per-monster alias PCK is redundant and, for large animated packs, can create
            // hundreds of multi-hundred-megabyte cache files while browsing the Bestiary.
            return ValidateSpinePages(overlay);
        }

        var dependencyFiles = CollectSelectedProviderDependencies(
            selected,
            resources,
            overlay.SourceAliases,
            overlay.PayloadAliases);
        if (dependencyFiles.Count == 0)
        {
            return ValidateSpinePages(overlay);
        }

        var files = overlay.Files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
        var canonicalDependencyPaths = overlay.CanonicalDependencyPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in dependencyFiles)
        {
            // Canonical redirect files emitted by the alias overlay deliberately point binary
            // scene dependencies at their fresh payload aliases. Do not replace those bridges
            // with the provider's original .remap/.import file.
            if (ProtectGlobalCanonicalPackFile(dependency.Key) &&
                !GlobalWriteProtection.MatchesGameEntry(dependency.Key, dependency.Value)) continue;
            files.TryAdd(dependency.Key, dependency.Value);
            canonicalDependencyPaths.Add(dependency.Key);
        }

        return ValidateSpinePages(overlay with { Files = files, CanonicalDependencyPaths = canonicalDependencyPaths });
    }

    private static RuntimeResourceOverlay ValidateSpinePages(RuntimeResourceOverlay overlay) =>
        overlay with { SpinePages = SpineAtlasPagePolicy.ValidateOverlay(overlay.Files) };

    internal RuntimeResourceOverlay BuildIsolatedRelicResourceOverlay(
        string groupId,
        string selectionId,
        IReadOnlyCollection<string> resourcePaths,
        string aliasToken)
    {
        if (resourcePaths.Any(path =>
                !IsRelicAtlasSpritePath(path) &&
                !IsRelicAtlasTexturePath(path) &&
                !IsRelicBigIconPath(path)))
        {
            throw new ArgumentException(
                "遗物私有资源包只能包含遗物图集、切片或独立遗物图标。",
                nameof(resourcePaths));
        }

        var overlay = BuildRuntimeResourceOverlay(
            groupId,
            selectionId,
            resourcePaths,
            aliasToken);

        // Binary AtlasTexture payloads keep the atlas' canonical res:// path internally. The
        // ordinary runtime overlay therefore emits temporary canonical .remap/.import bridges.
        // A provider-wide relic bundle must never emit those bridges: mounting its atlas at the
        // game's public path poisons Godot's shared atlas cache, so icons loaded after switching
        // away can retain the previous provider's texture and use incompatible regions. The
        // private slice initially resolves against the game's public atlas and is immediately
        // rebound to the provider's private atlas by SkinService.
        var files = overlay.Files
            .Where(pair => !overlay.CanonicalDependencyPaths.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return new RuntimeResourceOverlay(
            overlay.ResourcePaths,
            files,
            overlay.SourceAliases,
            overlay.PayloadAliases,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase))
        {
            RelicSpriteTextures = overlay.RelicSpriteTextures
        };
    }

    private RuntimeResource CreateRuntimeResource(
        string sourcePath,
        ResourceAsset primary,
        ResourceAsset? baseline = null)
    {
        baseline ??= ResolveBaseline(sourcePath);
        var directFile = FindDirectFile(primary, sourcePath);
        var remapFile = FindRemapFile(primary, sourcePath);
        var payloadFiles = GetImportedPayloadFiles(primary, sourcePath);
        if (directFile == null && remapFile == null && baseline != null && !ReferenceEquals(primary, baseline))
        {
            directFile = FindDirectFile(baseline, sourcePath);
            remapFile = FindRemapFile(baseline, sourcePath);
            if (payloadFiles.Length == 0)
            {
                payloadFiles = GetImportedPayloadFiles(baseline, sourcePath);
            }
        }

        return new RuntimeResource(sourcePath, directFile, remapFile, payloadFiles);
    }

    private void IncludeAliasedDependencyChain(
        SkinOption? selected,
        List<RuntimeResource> resources,
        bool reuseMountedPrivateDependencies = false,
        IReadOnlySet<string>? availableSourcePaths = null,
        bool isolateBinaryDependencies = false,
        HashSet<string>? externalUi = null, HashSet<string>? mountedPrivate = null)
    {
        IReadOnlyList<PckResourceIndex> selectedIndexes = selected == null
            ? []
            : GetSelectionProviderIndexes(selected);
        var selectedProviderIds = selected == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : GetOptionProviderIds(selected).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var aliasedPaths = resources.Select(resource => resource.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var discoveredResourcePaths = new HashSet<string>(aliasedPaths, StringComparer.OrdinalIgnoreCase);
        if (availableSourcePaths != null)
        {
            discoveredResourcePaths.UnionWith(availableSourcePaths);
        }
        var queue = new Queue<RuntimeResource>(resources);
        var selectableProviderFiles = reuseMountedPrivateDependencies
            ? Groups
                .SelectMany(group => group.Options)
                .Where(option => option.IsRuntimeProvider)
                .SelectMany(option => option.Assets.Values)
                .SelectMany(asset => asset.Files)
                .Concat(_pckCardOptions
                    .SelectMany(option => option.Assets.Values)
                    .SelectMany(asset => asset.Files))
                .Concat(_configuredCardGroups
                    .SelectMany(group => group.Options)
                    .SelectMany(option => option.Assets.Values)
                    .SelectMany(asset => asset.Files))
                .Select(file => NormalizeTakeoverPath(file.Path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        IReadOnlySet<string> isolatedRelicProviderPaths = selected == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : GetIsolatedRelicProviderPaths(selected);

        var traversedDependencies = 0;
        while (queue.TryDequeue(out var resource))
        {
            if (++traversedDependencies > 8192)
                throw new AppearanceResourceUnavailableException("皮肤资源依赖超过 8192 项，已停止展开。");
            // Exported Godot scenes/resources are commonly binary .scn/.res payloads behind a
            // text .remap file. Their external resource paths remain readable in the binary
            // string table, so scan both the source and every payload instead of stopping at the
            // outer .tscn/.tres entry. Otherwise only the scene name is isolated while its Spine
            // skeleton/atlas silently binds to the skin that occupied the canonical cache first.
            var dependencyFiles = new[] { resource.DirectFile, resource.RemapFile }
                .Where(file => file != null)
                .Cast<ResourceFile>()
                .Concat(resource.PayloadFiles);
            foreach (var dependencyFile in dependencyFiles)
            {
                // Text resources can safely be rewritten to private copies of their imported
                // Spine/texture payloads. Binary .scn/.res files cannot: their embedded strings
                // must keep resolving through the temporary canonical bridge instead.
                if (aliasedPaths.Contains(resource.SourcePath) && SpineAtlasPagePolicy.IsAtlas(dependencyFile.Path))
                {
                    foreach (var page in SpineAtlasPagePolicy.PagePaths(resource.SourcePath, dependencyFile.Read()))
                    {
                        if (TryResolveSelected(page, null, out var texture, out var textureIndex))
                            IncludeResource(page, texture, textureIndex, requiresAliasedLocation: true);
                        else if (ResolveBaseline(page) is { } baselineTexture)
                            IncludeResource(page, baselineTexture, FindOwningIndex(baselineTexture), requiresAliasedLocation: true);
                    }
                }
                var allowImportedPayloadAlias = IsRewritableTextResource(dependencyFile.Path);
                var dependencies = isolateBinaryDependencies
                    ? EnumerateCardDependencyPaths(dependencyFile, resource.SourcePath)
                    : EnumerateDependencyPaths(dependencyFile);
                foreach (var sourcePath in dependencies)
                {
                    if (discoveredResourcePaths.Contains(sourcePath) ||
                        !CanAliasDependency(sourcePath, allowImportedPayloadAlias) ||
                        ReferenceEquals(dependencyFile, resource.RemapFile) &&
                        ImportedTexturePathPolicy.SourceKey(sourcePath) != null &&
                        MatchImportedFile(sourcePath, resource.PayloadFiles) != null)
                    {
                        continue;
                    }

                    var dependencyOwner = selectedIndexes.FirstOrDefault(candidate =>
                        ReferenceEquals(candidate.Archive, dependencyFile.Archive));
                    if (TryResolveSelected(
                            sourcePath,
                            dependencyOwner,
                            out var selectedAsset,
                            out var selectedIndex))
                    {
                        IncludeResource(sourcePath, selectedAsset, selectedIndex);
                        continue;
                    }

                    var baseline = ResolveBaseline(sourcePath);
                    if (baseline != null)
                    {
                        // Do not recreate public UI from disk. Keep the live, localized object
                        // even when the consumer is a card, an event or a modded character.
                        if (externalUi != null && GlobalWriteProtection.IsExternalUi(sourcePath))
                        {
                            externalUi.Add(sourcePath);
                            discoveredResourcePaths.Add(sourcePath);
                            continue;
                        }
                        IncludeResource(sourcePath, baseline, FindOwningIndex(baseline));
                    }
                }
            }
        }

        return;

        void IncludeResource(
            string sourcePath,
            ResourceAsset asset,
            PckResourceIndex? index,
            bool requiresAliasedLocation = false)
        {
            if (discoveredResourcePaths.Contains(sourcePath) &&
                (!requiresAliasedLocation || aliasedPaths.Contains(sourcePath)))
            {
                return;
            }

            var runtimeResource = CreateRuntimeResource(sourcePath, asset);
            if (runtimeResource.DirectFile == null && runtimeResource.RemapFile == null)
            {
                return;
            }

            if (discoveredResourcePaths.Add(sourcePath)) queue.Enqueue(runtimeResource);

            // The globally mounted visual overlay already exposes the selected provider's
            // dependency graph. Keep provider-exclusive paths there to avoid copying a large
            // private animation package into every temporary PCK. Public game paths and paths
            // shared by multiple providers must still be copied below: native Godot/Spine caches
            // can retain the first provider's object even when the mounted bytes have changed.
            if (reuseMountedPrivateDependencies &&
                CanReuseMountedPrivateDependency(
                    sourcePath,
                    asset,
                    index,
                    requiresAliasedLocation))
            {
                mountedPrivate?.Add(sourcePath);
                return;
            }

            resources.Add(runtimeResource);
            aliasedPaths.Add(sourcePath);

            if (index == null)
            {
                return;
            }

            foreach (var textureAsset in GetSiblingAtlasTextureAssets(index, sourcePath))
            {
                // Spine resolves every page name relative to the atlas resource. Once the atlas
                // lives in this fresh alias namespace, all of its sibling pages must live there
                // too; a canonical page from the mounted provider cannot satisfy that path.
                // A skin may replace the page and skeleton while keeping the game's atlas.
                // The atlas owner then supplies only the page name, not the selected page bytes.
                // Resolve the same logical texture in the selection before freezing this dependency.
                var selectedTexture = textureAsset;
                var textureIndex = index;
                if (TryResolveSelected(textureAsset.SourcePath, null, out var overrideTexture, out var overrideIndex))
                {
                    selectedTexture = overrideTexture;
                    textureIndex = overrideIndex;
                }
                IncludeResource(
                    textureAsset.SourcePath,
                    selectedTexture,
                    textureIndex,
                    requiresAliasedLocation: true);
            }
        }

        PckResourceIndex? FindOwningIndex(ResourceAsset asset)
        {
            return _cosmeticIndexes
                       .Concat(_baselineIndexes)
                       .FirstOrDefault(candidate => asset.Files.Any(file =>
                           ReferenceEquals(candidate.Archive, file.Archive)));
        }

        bool TryResolveSelected(
            string sourcePath,
            PckResourceIndex? preferredIndex,
            out ResourceAsset asset,
            out PckResourceIndex? index)
        {
            if (selected != null && selected.Assets.TryGetValue(sourcePath, out var configured))
            {
                asset = configured;
                index = selectedIndexes.FirstOrDefault(candidate => configured.Files.Any(file =>
                    ReferenceEquals(candidate.Archive, file.Archive)));
                return true;
            }

            var candidates = preferredIndex == null
                ? selectedIndexes
                : selectedIndexes.Where(candidate => candidate.Mod.Id.Equals(
                    preferredIndex.Mod.Id,
                    StringComparison.OrdinalIgnoreCase));
            foreach (var candidate in candidates)
            {
                var dependency = candidate.Assets.GetValueOrDefault(sourcePath) ??
                                 candidate.TryBuildAsset(sourcePath);
                if (dependency == null)
                {
                    continue;
                }

                asset = dependency;
                index = candidate;
                return true;
            }

            asset = null!;
            index = null;
            return false;
        }

        bool CanReuseMountedPrivateDependency(
            string sourcePath,
            ResourceAsset asset,
            PckResourceIndex? index,
            bool requiresAliasedLocation)
        {
            var belongsToSelectedProvider =
                selected != null &&
                index != null &&
                selectedProviderIds.Contains(index.Mod.Id) &&
                asset.Files.Any(file => ReferenceEquals(file.Archive, index.Archive));

            var providerFiles = asset.Files
                .Where(file => index != null && ReferenceEquals(file.Archive, index.Archive))
                .ToArray();
            var isMountedBySelectedOverlay = selected != null &&
                providerFiles.Length > 0 &&
                providerFiles.All(file =>
                    !isolatedRelicProviderPaths.Contains(NormalizeTakeoverPath(file.Path)) &&
                    ShouldMountProviderDependency(selected!, file.Path, selectableProviderFiles));

            // A logical game path, or a provider-only path supplied by more than one skin Mod,
            // can already be owned by a previously mounted pack and by Godot/Spine's native
            // resource cache. Such paths must be copied into this selection's fresh alias PCK.
            // Only paths unique to the selected provider are safe to reuse from its complete pack;
            // this preserves the large-provider optimization without letting the first skin win.
            var normalizedSourcePath = NormalizeTakeoverPath(sourcePath);
            var isProviderExclusivePath =
                ResolveBaseline(sourcePath) == null &&
                !_cosmeticIndexes.Any(candidate =>
                    (index == null || !candidate.Mod.Id.Equals(
                        index.Mod.Id,
                        StringComparison.OrdinalIgnoreCase)) &&
                    (candidate.Assets.ContainsKey(sourcePath) ||
                     candidate.Assets.ContainsKey(normalizedSourcePath) ||
                     candidate.Archive.Contains(sourcePath) ||
                     candidate.Archive.Contains(normalizedSourcePath)));

            // Mirror BuildOverlay's filtering exactly. Provider resources excluded there (for
            // example another independently selectable creature or an isolated relic atlas)
            // cannot be reused canonically and therefore stay in this private alias package.
            return RuntimeDependencyIsolationPolicy.CanReuseMountedProviderDependency(
                belongsToSelectedProvider,
                isProviderExclusivePath,
                isMountedBySelectedOverlay,
                requiresAliasedLocation);
        }
    }

    private static IEnumerable<string> EnumerateCardDependencyPaths(ResourceFile file, string sourcePath) =>
        IsDependencyGraphTextResource(file.Path) && CardBinaryResource.Parse(file.Read()) is { } binary
            ? binary.Dependencies(sourcePath)
            : EnumerateDependencyPaths(file);

    private static IEnumerable<string> EnumerateDependencyPaths(ResourceAsset asset) =>
        asset.Files
            .Where(file => IsDependencyGraphTextResource(file.Path))
            .SelectMany(EnumerateDependencyPaths)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> EnumerateDependencyPaths(ResourceFile? file)
    {
        if (file == null || !IsDependencyGraphTextResource(file.Path))
        {
            return [];
        }

        var text = Encoding.UTF8.GetString(file.Read());
        return EmbeddedResourcePathRegex()
            .Matches(text)
            .Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsDependencyGraphTextResource(string path) =>
        path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".res", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdshader", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase);

    private static bool CanAliasDependency(string path, bool allowImportedPayloadAlias) =>
        (allowImportedPayloadAlias ||
         !path.StartsWith("res://.godot/imported/", StringComparison.OrdinalIgnoreCase)) &&
        !path.StartsWith("res://.godot/exported/", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".gd", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".gdc", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private Dictionary<string, byte[]> CollectSelectedProviderDependencies(
        SkinOption selected,
        IReadOnlyCollection<RuntimeResource> resources,
        IReadOnlyDictionary<string, string> sourceAliases,
        IReadOnlyDictionary<string, string> payloadAliases)
    {
        var indexes = GetSelectionProviderIndexes(selected);
        if (indexes.Count == 0)
        {
            return new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(PckResourceIndex? Index, ResourceFile File)>();
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in resources
                     .SelectMany(resource => new[] { resource.DirectFile, resource.RemapFile }
                         .Where(file => file != null)
                         .Cast<ResourceFile>()
                         .Concat(resource.PayloadFiles)))
        {
            var index = indexes.FirstOrDefault(candidate => ReferenceEquals(candidate.Archive, file.Archive));
            // 基线场景本身也必须参与扫描：它可能引用提供者中没有角色 ID 的
            // 辅助贴图或脚本，而这些资源无法靠文件名归入皮肤分组。
            Enqueue(index, file);
        }

        while (queue.TryDequeue(out var pending))
        {
            if (!MayContainResourceReferences(pending.File.Path))
            {
                continue;
            }

            // 扫描始终用原始文本（提供者索引按原始路径登记），写入时才做别名重写。
            var bytes = pending.File.Read();
            var text = Encoding.UTF8.GetString(bytes);
            foreach (Match match in EmbeddedResourcePathRegex().Matches(text))
            {
                var sourcePath = match.Value;
                if (sourceAliases.ContainsKey(sourcePath) || payloadAliases.ContainsKey(sourcePath))
                {
                    continue;
                }

                PckResourceIndex? dependencyIndex = null;
                ResourceAsset? dependency = null;
                var candidates = pending.Index == null
                    ? indexes
                    : indexes.Where(index => index.Mod.Id.Equals(
                        pending.Index.Mod.Id,
                        StringComparison.OrdinalIgnoreCase));
                foreach (var candidate in candidates)
                {
                    dependency = candidate.Assets.GetValueOrDefault(sourcePath) ??
                                 candidate.TryBuildAsset(sourcePath);
                    if (dependency != null)
                    {
                        dependencyIndex = candidate;
                        break;
                    }
                }

                if (dependency == null || dependencyIndex == null)
                {
                    continue;
                }

                IncludeAsset(dependencyIndex, dependency);
                foreach (var textureAsset in GetSiblingAtlasTextureAssets(dependencyIndex, sourcePath))
                {
                    IncludeAsset(dependencyIndex, textureAsset);
                }
            }
        }

        return result;

        void IncludeAsset(PckResourceIndex index, ResourceAsset asset)
        {
            foreach (var file in asset.Files)
            {
                // 挂在原始路径上的依赖副本同样重写文本引用：二进制资源
                // (.scn/.res) 内部无法重写，其回退引用会落到这些原始路径副本，
                // 重写后整条链都指向别名空间的新鲜副本，避免命中游戏缓存的
                // 原版贴图导致预览图混用资源。
                var dependencyBytes = file.Read();
                if (IsRewritableTextResource(file.Path) &&
                    (GlobalWriteProtection.Decide(file.Path, fromGame: false) == ForbiddenGlobalWrite.None ||
                     !GlobalWriteProtection.MatchesGameEntry(file.Path, dependencyBytes)))
                {
                    dependencyBytes = RewriteTextResource(
                        dependencyBytes,
                        sourceAliases,
                        payloadAliases);
                }

                result[file.Path] = dependencyBytes;
                var takeoverPath = NormalizeTakeoverPath(file.Path);
                if (!takeoverPath.Equals(file.Path, StringComparison.OrdinalIgnoreCase))
                {
                    result[takeoverPath] = dependencyBytes;
                }

                Enqueue(index, file);
            }
        }

        void Enqueue(PckResourceIndex? index, ResourceFile file)
        {
            var key = (index?.Mod.Id ?? file.ArchivePath) + "\n" + file.Path;
            if (queued.Add(key))
            {
                queue.Enqueue((index, file));
            }
        }
    }

    private static bool IsRewritableTextResource(string path) =>
        path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gd", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase);

    private static bool MayContainResourceReferences(string path) =>
        path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".res", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gd", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdc", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase);

    public RuntimeResourceOverlay BuildIsolatedCardResource(
        string groupId,
        string selectionId,
        string resourcePath,
        bool useSelectedProvider,
        string aliasToken)
    {
        var overlay = BuildIsolatedCardResources(
            groupId,
            selectionId,
            [resourcePath],
            useSelectedProvider,
            aliasToken);
        if (!overlay.ResourcePaths.ContainsKey(resourcePath))
        {
            throw new InvalidOperationException($"找不到独立卡牌资源：{resourcePath}");
        }

        return overlay;
    }

    /// <summary>
    /// Reads a provider's original raster card image without going through Godot's imported
    /// resource loader.  Exported card projects are allowed to ship a plain PNG/JPEG/WebP with
    /// no .import/.ctex pair; those files are valid card sources but cannot be loaded from a
    /// generated PCK via ResourceLoader.Load&lt;Texture2D&gt;.
    /// </summary>
    public bool TryReadCardImageBytes(
        string groupId,
        string selectionId,
        string resourcePath,
        bool useSelectedProvider,
        out byte[] bytes)
    {
        var file = FindCardImageFile(groupId, selectionId, resourcePath, useSelectedProvider);
        bytes = file?.Read() ?? [];
        return bytes.Length > 0;
    }

    internal ResourceFile? FindCardImageFile(string groupId, string selectionId, string resourcePath,
        bool useSelectedProvider)
    {
        ResourceAsset? asset;
        if (useSelectedProvider)
        {
            var option = CardGroups
                .FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
                .Options.FirstOrDefault(candidate =>
                    candidate.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase));
            option ??= _pckCardOptions.FirstOrDefault(candidate =>
                candidate.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase));
            asset = option == null ? null : ResolveCardProviderAsset(option, resourcePath);
        }
        else
        {
            asset = ResolveBaseline(resourcePath);
        }

        var directFile = asset == null ? null : FindDirectFile(asset, resourcePath);
        if (directFile == null || !IsRasterImagePath(directFile.Path)) return null;
        var nonempty = directFile.InlineBytes is { } bytes ? bytes.Length > 0 :
            directFile.Archive.GetFileSize(directFile.Path) > 0;
        return nonempty ? directFile : null;
    }

    private static bool IsRasterImagePath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
    }

    public RuntimeResourceOverlay BuildIsolatedCardResources(
        string groupId,
        string selectionId,
        IEnumerable<string> resourcePaths,
        bool useSelectedProvider,
        string aliasToken,
        IReadOnlyDictionary<string, string>? existingResourcePaths = null)
    {
        CardSkinOption? option = null;
        if (useSelectedProvider)
        {
            option = CardGroups
                .FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
                .Options.FirstOrDefault(candidate =>
                    candidate.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase));
            option ??= _pckCardOptions.FirstOrDefault(candidate =>
                candidate.Id.Equals(selectionId, StringComparison.OrdinalIgnoreCase));
        }

        var resources = new List<RuntimeResource>();
        foreach (var resourcePath in resourcePaths
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var asset = useSelectedProvider
                ? option == null ? null : ResolveCardProviderAsset(option, resourcePath)
                : ResolveBaseline(resourcePath);
            if (asset == null)
            {
                continue;
            }

            resources.Add(new RuntimeResource(
                resourcePath,
                FindDirectFile(asset, resourcePath),
                FindRemapFile(asset, resourcePath),
                GetImportedPayloadFiles(asset, resourcePath)));
        }

        if (resources.Count == 0)
        {
            throw new InvalidOperationException("找不到任何可隔离的卡牌资源。");
        }

        var sharedUi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Include the complete dependency chain for both selected and baseline portraits. The
        // baseline AtlasTexture files share a large game atlas; without aliasing that atlas first,
        // IgnoreDeep decodes and uploads a separate copy for every visible card.
        IncludeAliasedDependencyChain(
            useSelectedProvider && option != null
                ? new SkinOption(
                    option.Id,
                    option.Name,
                    option.Assets,
                    ProviderId: option.ProviderId)
                : null,
            resources,
            availableSourcePaths: existingResourcePaths?.Keys.ToHashSet(
                StringComparer.OrdinalIgnoreCase),
            isolateBinaryDependencies: true, externalUi: sharedUi);

        var overlay = BuildAliasedResourceOverlay(
            resources,
            resources.Select(resource => resource.SourcePath).ToArray(),
            aliasToken,
            existingSourceAliases: existingResourcePaths,
            isolateBinaryDependencies: true, externalUi: sharedUi);
        if (!useSelectedProvider) return overlay;
        var privateFiles = new Dictionary<string, CardPrivateFile>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            var alias = overlay.SourceAliases[resource.SourcePath];
            if (resource.DirectFile is { } direct) Inspect(direct, alias);
            if (resource.RemapFile is { } remap) Inspect(remap, alias + Path.GetExtension(remap.Path).ToLowerInvariant());
            foreach (var payload in resource.PayloadFiles) Inspect(payload, overlay.PayloadAliases[payload.Path]);
        }
        return overlay with { CardFiles = privateFiles };

        void Inspect(ResourceFile file, string path)
        {
            if (privateFiles.TryGetValue(path, out var previous))
            {
                if (previous.Stamp != file.SourceStamp) privateFiles[path] = new(null, [], "");
                return;
            }
            privateFiles.Add(path, CardPrivateFile.Inspect(file, path, overlay.Files[path]));
        }
    }

    private ResourceAsset? ResolveCardProviderAsset(CardSkinOption option, string resourcePath)
    {
        if (option.Assets.TryGetValue(resourcePath, out var configured))
        {
            return configured;
        }

        foreach (var index in _cosmeticIndexes.Where(index =>
                     string.Equals(
                         index.Mod.RootPath,
                         option.ProviderRootPath,
                         StringComparison.OrdinalIgnoreCase)))
        {
            if (index.Assets.TryGetValue(resourcePath, out var known))
            {
                return known;
            }

            var lazy = index.TryBuildAsset(resourcePath);
            if (lazy != null)
            {
                return lazy;
            }
        }

        return null;
    }

    private RuntimeResourceOverlay BuildAliasedResourceOverlay(
        IReadOnlyCollection<RuntimeResource> resources,
        IReadOnlyCollection<string> resourcePaths,
        string aliasToken,
        bool redirectDirectScenesAtCanonicalPath = false,
        IReadOnlyDictionary<string, string>? existingSourceAliases = null,
        bool isolateBinaryDependencies = false,
        IReadOnlySet<string>? externalUi = null, IReadOnlySet<string>? mountedPrivate = null)
    {
        var sourceAliases = existingSourceAliases == null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(
                existingSourceAliases,
                StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources)
        {
            sourceAliases[resource.SourcePath] = BuildRuntimeSourceAlias(resource, aliasToken);
        }
        var payloadAliases = resources
            .SelectMany(resource => resource.PayloadFiles)
            .DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                file => file.Path,
                file => $"res://sts2_skin_runtime/{aliasToken}/_payload/{file.Path[6..]}",
                StringComparer.OrdinalIgnoreCase);
        var canReuseExternalDependencies =
            AliasedDependencyCachePolicy.CanReuseExternalDependencies(
                resources
                    .SelectMany(resource => new[] { resource.DirectFile, resource.RemapFile }
                        .Where(file => file != null)
                        .Cast<ResourceFile>()
                        .Concat(resource.PayloadFiles))
                    .DistinctBy(
                        file => file.ArchivePath + "\n" + file.Path,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(file => new AliasedDependencyReference(
                        IsRewritableTextResource(file.Path),
                        EnumerateDependencyPaths(file).ToArray())),
                sourceAliases.Keys.Concat(payloadAliases.Keys));

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var canonicalRedirectPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources)
        {
            if (resource.DirectFile != null)
            {
                var bytes = resource.DirectFile.Read();
                files[sourceAliases[resource.SourcePath]] = isolateBinaryDependencies &&
                    CardBinaryResource.Parse(bytes) is { } binaryDirect
                    ? binaryDirect.Rewrite(resource.SourcePath, sourceAliases, payloadAliases)
                    : RewriteAliasedResourceBytes(
                        resource.DirectFile.Path,
                        bytes,
                        sourceAliases,
                        payloadAliases);

                // A raw provider scene can coexist with a later-loaded Mod that supplies a
                // .tscn.remap for the same canonical path. Godot prefers the lingering remap,
                // so provider callbacks that load the canonical path after our initial rebuild
                // can silently receive another Mod's scene. Point the canonical scene at this
                // selection's isolated direct-file alias for the lifetime of the overlay too.
                if (redirectDirectScenesAtCanonicalPath &&
                    resource.SourcePath.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) &&
                    !FakeMerchantEventArtPolicy.SuppressesCanonicalRedirect(resource.SourcePath))
                {
                    var directCanonicalRemapPath = resource.SourcePath + ".remap";
                    files[directCanonicalRemapPath] = Encoding.UTF8.GetBytes(
                        $"[remap]\n\npath=\"{sourceAliases[resource.SourcePath]}\"\n");
                    canonicalRedirectPaths.Add(directCanonicalRemapPath);
                }
            }

            foreach (var payloadFile in resource.PayloadFiles)
            {
                var bytes = payloadFile.Read();
                files[payloadAliases[payloadFile.Path]] = isolateBinaryDependencies &&
                    CardBinaryResource.Parse(bytes) is { } binaryPayload
                    ? binaryPayload.Rewrite(resource.SourcePath, sourceAliases, payloadAliases)
                    : RewriteAliasedResourceBytes(
                        payloadFile.Path,
                        bytes,
                        sourceAliases,
                        payloadAliases,
                        rewriteOnlySpineAtlas: true,
                        stripUids: false);
            }

            if (resource.RemapFile == null)
            {
                continue;
            }

            var sourceRemap = resource.RemapFile.Read();
            var remapText = Encoding.UTF8.GetString(sourceRemap);
            var replacements = new Dictionary<string, string>(sourceAliases, StringComparer.OrdinalIgnoreCase);
            foreach (Match match in ResourcePathRegex().Matches(remapText))
            {
                var originalPath = match.Groups[1].Value;
                // Resolve an import against this resource's payload before any generic source alias.
                var payloadFile = MatchImportedFile(originalPath, resource.PayloadFiles);
                if (payloadFile != null)
                {
                    replacements[originalPath] = payloadAliases[payloadFile.Path];
                }
            }

            var remapSuffix = resource.RemapFile.Path.EndsWith(".import", StringComparison.OrdinalIgnoreCase)
                ? ".import"
                : ".remap";
            var rewrittenRemap =
                RewriteTextResource(Encoding.UTF8.GetBytes(remapText), replacements, null);
            files[sourceAliases[resource.SourcePath] + remapSuffix] = rewrittenRemap;

            // Binary .scn/.res payloads keep canonical external-resource strings internally and
            // cannot be safely rewritten byte-for-byte. While this runtime overlay is active,
            // make those canonical source paths resolve to the aliased payloads as well. This is
            // what makes the dependency isolation real when a different skin populated Godot's
            // cache before the hot switch.
            //
            // The fake merchant tent and its encounter scene are the exception: their canonical
            // paths are where an installed event pack shows its redrawn art, so redirecting them
            // would keep the fight on the vanilla tent even though the event showed the new one.
            var canonicalRemapPath = resource.SourcePath + remapSuffix;
            if (!isolateBinaryDependencies &&
                !IsCanonicalCharacterSelectPortrait(resource.SourcePath) &&
                !IsSharedGameAtlasPath(resource.SourcePath) &&
                !FakeMerchantEventArtPolicy.SuppressesCanonicalRedirect(resource.SourcePath))
            {
                // Preserve a byte-identical game redirect at its shared address. Its private
                // counterpart above still points at the isolated payload used by this skin.
                files[canonicalRemapPath] =
                    GlobalWriteProtection.Decide(canonicalRemapPath, fromGame: false) != ForbiddenGlobalWrite.None &&
                    GlobalWriteProtection.MatchesGameEntry(canonicalRemapPath, sourceRemap)
                        ? sourceRemap : rewrittenRemap;
                canonicalRedirectPaths.Add(canonicalRemapPath);
            }
        }

        // Return every discovered logical dependency, not just the requested roots. Runtime
        // callers can then explicitly rebind native resources (notably SpineSkeletonDataResource)
        // before a hot-swapped node enters the tree. Binary PackedScenes cannot have those paths
        // rewritten safely in-place.
        var aliasedResourcePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var resourcePath in resources
                     .Select(resource => resource.SourcePath)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!sourceAliases.TryGetValue(resourcePath, out var aliasedResourcePath) ||
                (!files.ContainsKey(aliasedResourcePath) &&
                 !files.ContainsKey(aliasedResourcePath + ".import") &&
                 !files.ContainsKey(aliasedResourcePath + ".remap")))
            {
                throw new InvalidOperationException($"无法为 {resourcePath} 创建独立皮肤资源。");
            }

            aliasedResourcePaths[resourcePath] = aliasedResourcePath;
        }

        var dependencies = resources.ToDictionary(resource => resource.SourcePath,
            resource => new[] { resource.DirectFile, resource.RemapFile }.Where(file => file != null)
                .Cast<ResourceFile>().Concat(resource.PayloadFiles).SelectMany(EnumerateDependencyPaths)
                .Where(path => !resource.PayloadFiles.Any(payload => payload.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                // Exported SpineAtlasResource stores its editor .atlas source name alongside
                // the actual .spatlas resource. Resolve that metadata to the packed resource.
                .Select(path => !sourceAliases.ContainsKey(path) && path.EndsWith(".atlas", StringComparison.OrdinalIgnoreCase) &&
                    sourceAliases.ContainsKey(Path.ChangeExtension(path, ".spatlas")) ? Path.ChangeExtension(path, ".spatlas") : path)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparer.OrdinalIgnoreCase);
        // Payload names are export/import implementation details, not independently bound
        // logical roots. A binary reference directly to one requires the deep-isolation path.
        var known = sourceAliases.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // These intentionally stay at their public paths. Other unresolved dependencies
        // must still trigger deep isolation, particularly private merchant skeletons.
        if (externalUi != null) known.UnionWith(externalUi);
        var unbound = dependencies.Values.SelectMany(paths => paths).Where(path => !known.Contains(path) &&
            !new[] { ".cs", ".gd", ".gdc" }.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var canBind = unbound.Length == 0;
        // IgnoreDeep would clone the live UI before controls initialize. Keep the graph
        // non-binding and rewrite compiled references to the same aliases as text scenes.
        // Unknown external paths or unsupported binaries still require deep isolation.
        if (!canBind && externalUi is { Count: > 0 } && mountedPrivate != null &&
            unbound.All(mountedPrivate.Contains) && !isolateBinaryDependencies)
        {
            canReuseExternalDependencies = TryIsolateCompiledReferences(mountedPrivate);
        }

        bool TryIsolateCompiledReferences(IReadOnlySet<string> mounted)
        {
            var rewritten = new Dictionary<string, byte[]>();
            foreach (var resource in resources)
            {
                foreach (var file in resource.PayloadFiles.Prepend(resource.DirectFile))
                {
                    if (file == null || !(file.Path.EndsWith(".res", StringComparison.OrdinalIgnoreCase) ||
                        file.Path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase))) continue;
                    var alias = file == resource.DirectFile ? sourceAliases[resource.SourcePath] : payloadAliases[file.Path];
                    try
                    {
                        var binary = CardBinaryResource.Parse(files[alias]);
                        if (binary == null || binary.Dependencies(resource.SourcePath).Any(path =>
                                !known.Contains(path) && !mounted.Contains(path) && !payloadAliases.ContainsKey(path)))
                            return false;
                        rewritten[alias] = binary.Rewrite(resource.SourcePath, sourceAliases, payloadAliases);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or OverflowException)
                    {
                        return false;
                    }
                }
            }
            foreach (var pair in rewritten) files[pair.Key] = pair.Value;
            return true;
        }

        var costs = resources.ToDictionary(resource => resource.SourcePath, resource =>
            RuntimeLoadSafety.EstimateOverlayTextureBytes(files,
                resource.PayloadFiles.Select(payload => payloadAliases[payload.Path]).Prepend(sourceAliases[resource.SourcePath])),
            StringComparer.OrdinalIgnoreCase);
        var relicSpriteTextures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in dependencies)
        {
            if (!IsRelicAtlasSpritePath(pair.Key))
            {
                continue;
            }

            var textureDep = pair.Value.FirstOrDefault(dep =>
                aliasedResourcePaths.ContainsKey(dep) &&
                (IsRelicAtlasTexturePath(dep) ||
                 dep.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                 dep.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
                 dep.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                 dep.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)));
            if (textureDep != null)
            {
                relicSpriteTextures[pair.Key] = textureDep;
            }
        }

        return new RuntimeResourceOverlay(
            aliasedResourcePaths,
            files,
            sourceAliases,
            payloadAliases,
            canonicalRedirectPaths,
            canReuseExternalDependencies)
        {
            LoadOrder = RuntimeDependencyPlan.Order(dependencies),
            RootBytes = costs,
            CanBindDependencies = canBind,
            UnboundDependencies = unbound,
            RelicSpriteTextures = relicSpriteTextures
        };
    }

    internal static byte[] RewriteAliasedResourceBytes(
        string path,
        byte[] bytes,
        IReadOnlyDictionary<string, string> sourceAliases,
        IReadOnlyDictionary<string, string> payloadAliases,
        bool rewriteOnlySpineAtlas = false,
        bool stripUids = true)
    {
        var shouldRewrite = rewriteOnlySpineAtlas
            ? path.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase)
            : IsRewritableTextResource(path);
        return shouldRewrite
            ? RewriteTextResource(bytes, sourceAliases, payloadAliases, stripUids)
            : bytes;
    }

    private static string BuildRuntimeSourceAlias(RuntimeResource resource, string aliasToken)
    {
        // Imported resources can contain both a raw source file and a .import redirect whose
        // casing differs (Defect.png.import beside defect.png). Godot/Spine resolves the logical
        // imported path case-sensitively, so the redirect path is authoritative whenever present.
        // Plain direct resources still retain their concrete exported casing.
        var concretePath = resource.RemapFile != null
            ? StripResourceRedirectSuffix(NormalizeTakeoverPath(resource.RemapFile.Path))
            : resource.DirectFile != null
                ? NormalizeTakeoverPath(resource.DirectFile.Path)
                : resource.SourcePath;
        if (!concretePath.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            concretePath = resource.SourcePath;
        }

        return $"res://sts2_skin_runtime/{aliasToken}/{concretePath[6..]}";
    }

    private static string StripResourceRedirectSuffix(string path)
    {
        if (path.EndsWith(".import", StringComparison.OrdinalIgnoreCase))
        {
            return path[..^7];
        }

        return path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)
            ? path[..^6]
            : path;
    }

    private void IncludeAtlasTexturePages(SkinOption? selected, HashSet<string> sourcePaths)
    {
        var atlasDirectories = sourcePaths
            .Where(path => path.EndsWith(".atlas", StringComparison.OrdinalIgnoreCase))
            .Select(path => path[..(path.LastIndexOf('/') + 1)])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (atlasDirectories.Length == 0)
        {
            return;
        }

        var candidates = _baselineIndexes
            .SelectMany(index => index.Assets.Keys)
            .Concat(selected?.Assets.Keys ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (!candidate.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                !candidate.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var directory in atlasDirectories)
            {
                if (!candidate.StartsWith(directory, StringComparison.OrdinalIgnoreCase) ||
                    candidate[directory.Length..].Contains('/'))
                {
                    continue;
                }

                sourcePaths.Add(candidate);
                break;
            }
        }
    }

    public void Dispose()
    {
        foreach (var index in _baselineIndexes.Skip(1).Concat(_cosmeticIndexes))
        {
            index.Dispose();
        }

        _gameArchive.Dispose();
    }

    private static IReadOnlyList<SkinGroup> BuildGroups(
        IEnumerable<PckResourceIndex> cosmeticIndexes,
        IEnumerable<PckResourceIndex>? baselineIndexes = null) =>
        BuildGroups(
            cosmeticIndexes,
            baselineIndexes,
            [],
            EmptyStringSet,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private static IReadOnlyList<SkinGroup> BuildGroups(
        IEnumerable<PckResourceIndex> cosmeticIndexes,
        IEnumerable<PckResourceIndex>? baselineIndexes,
        IReadOnlyList<SkinModDescriptor> noPckCosmeticMods,
        IReadOnlySet<string> modCharacterProviderIds,
        ISet<string> noPckDirectCharacterRuntimeProviders)
    {
        var indexes = cosmeticIndexes.ToArray();
        var baselines = (baselineIndexes ?? []).ToArray();
        var managedMonsterAssetGroups = BuildManagedMonsterAssetGroups(baselines);
        var knownGroupIds = baselines
            .SelectMany(index => index.Assets.Keys)
            .Select(TryGetDefinedBaselineGroup)
            .Where(group => group != null)
            .Cast<GroupIdentity>()
            .Select(group => group.Id)
            .Concat(managedMonsterAssetGroups.Values.Select(group => group.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownCharacterGroupIds = baselines
            .SelectMany(index => index.Assets.Keys)
            .Select(TryGetUnambiguousCharacterGroup)
            .Where(group => group != null)
            .Cast<GroupIdentity>()
            .Select(group => group.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, SkinGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in indexes)
        {
            var detectedPrimaryGroups = index.Assets.Keys
                .Select(path => (Path: path, Group: TryGetPrimaryGroup(path) ??
                                            managedMonsterAssetGroups.GetValueOrDefault(
                                                NormalizeTakeoverPath(path))))
                // A cosmetic provider may remap its private animation folders into ordinary
                // looking character/monster paths. Those folders are dependencies of a real
                // skin, not new game entities. Only IDs present in the game or a loaded gameplay
                // Mod baseline may create selectable groups; otherwise one complex provider can
                // leave phantom selections behind and keep its entire PCK active after switching
                // away, contaminating unrelated character and monster skins.
                .Where(candidate => candidate.Group != null && knownGroupIds.Contains(candidate.Group.Id))
                // A group also needs an anchor: the resource the game presents the group with.
                // Files around that anchor are parts of it, and a pack that only replaces one
                // part is not presenting the group (a style overhaul that happens to override
                // the merchant room's hand animation must not become a selectable merchant skin).
                .Where(candidate => IsGroupAnchorResource(candidate.Path, candidate.Group!))
                .Select(candidate => candidate.Group!)
                .DistinctBy(group => group.Id)
                .ToArray();
            var anchoredCharacterGroupIds = index.Assets.Keys
                .Select(path => TryGetCharacterVisualAnchorGroup(path, knownCharacterGroupIds))
                .Where(group => group != null)
                .Cast<GroupIdentity>()
                .Select(group => group.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var eligibleCharacterGroupIds = CharacterGroupEvidencePolicy.ResolveEligibleGroups(
                detectedPrimaryGroups
                    .Where(group => knownCharacterGroupIds.Contains(group.Id))
                    .Select(group => group.Id),
                anchoredCharacterGroupIds);
            var primaryGroups = detectedPrimaryGroups
                .Where(group =>
                    !knownCharacterGroupIds.Contains(group.Id) ||
                    eligibleCharacterGroupIds.Contains(group.Id))
                .ToArray();

            if (primaryGroups.Length == 0)
            {
                AddBaselinePartOptions(index, baselines, groups, knownGroupIds);
                AddLooseBaselineOptions(index, baselines, groups);
                continue;
            }

            var assigned = new Dictionary<string, Dictionary<string, ResourceAsset>>(StringComparer.OrdinalIgnoreCase);
            foreach (var identity in primaryGroups)
            {
                assigned[identity.Id] = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (var asset in index.Assets.Values)
            {
                if (IsCardArtSourcePath(asset.SourcePath))
                {
                    continue;
                }

                var identity = TryGetPrimaryGroup(asset.SourcePath) ??
                               managedMonsterAssetGroups.GetValueOrDefault(
                                   NormalizeTakeoverPath(asset.SourcePath));
                if (identity != null &&
                    knownGroupIds.Contains(identity.Id) &&
                    assigned.TryGetValue(identity.Id, out var primaryAssets))
                {
                    primaryAssets[asset.SourcePath] = asset;
                    continue;
                }

                var tokenMatches = primaryGroups
                    .Where(group => ContainsGroupToken(asset.SourcePath, group.Id))
                    .ToArray();
                if (tokenMatches.Length == 1)
                {
                    assigned[tokenMatches[0].Id][asset.SourcePath] = asset;
                }
            }

            foreach (var identity in primaryGroups)
            {
                var assets = assigned[identity.Id];
                if (assets.Count == 0)
                {
                    continue;
                }

                if (!groups.TryGetValue(identity.Id, out var group))
                {
                    group = new SkinGroup(identity.Id, identity.DisplayName);
                    groups.Add(identity.Id, group);
                }

                group.Options.Add(new SkinOption(
                    index.Mod.Id,
                    index.Mod.Name,
                    assets,
                    IsCharacterIconOnly: CharacterGroupEvidencePolicy.IsIconOnlySupplement(
                        knownCharacterGroupIds.Contains(identity.Id) &&
                        !anchoredCharacterGroupIds.Contains(identity.Id) &&
                        assets.Keys.Any(IsCharacterIconSourcePath),
                        PresentsCharacterAtRuntime(index.Mod))));
            }
        }

        AddPrivateMerchantRuntimeOptions(indexes, groups);
        AddPckRuntimeProviderOptions(indexes, baselines, groups, knownGroupIds, knownCharacterGroupIds);
        AddPrivateCompanionVisualOptions(indexes, groups, knownGroupIds);
        AddDirectCharacterRuntimeProviderOptions(
            indexes,
            groups,
            knownCharacterGroupIds);
        if (knownCharacterGroupIds.Count > 0)
        {
            foreach (var mod in noPckCosmeticMods)
            {
                var targets = ResolveNoPckExplicitDirectCharacterTargets(
                    mod,
                    knownCharacterGroupIds,
                    modCharacterProviderIds);
                if (targets.Count == 0)
                {
                    continue;
                }

                noPckDirectCharacterRuntimeProviders.Add(mod.Id);
                foreach (var targetGroupId in targets)
                {
                    AddOrMarkDirectCharacterRuntimeOption(
                        groups,
                        targetGroupId,
                        mod.Id,
                        mod.Name);
                }
            }
        }
        foreach (var index in indexes)
        {
            if (knownGroupIds.Contains("osty") && TomJerryOstyCompat.FindActor(index) is { } tom)
            {
                if (!groups.TryGetValue("osty", out var companion))
                    groups.Add("osty", companion = new SkinGroup("osty", DisplayName("osty")));
                companion.Options.RemoveAll(option =>
                    option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
                companion.Options.Add(new SkinOption(index.Mod.Id, index.Mod.Name,
                    new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase) { [tom.SourcePath] = tom },
                    IsRuntimeProvider: true) { ProviderRootPath = index.Mod.RootPath });
            }
            if (!knownGroupIds.Contains("osty") || BlueWitchHandCompat.FindAssets(index) is not { } hand)
                continue;
            var isLocalHand = BlueWitchHandCompat.IsHandProvider(index.Mod.ResourceNamespaceId);
            if (isLocalHand && groups.TryGetValue("necrobinder", out var owner))
                owner.Options.RemoveAll(option => option.EffectiveProviderId.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
            if (!groups.TryGetValue("osty", out var osty))
                groups.Add("osty", osty = new SkinGroup("osty", DisplayName("osty")));
            osty.Options.RemoveAll(option => option.EffectiveProviderId.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
            osty.Options.Add(new SkinOption(index.Mod.Id, isLocalHand ? "小魔女单独手部" : index.Mod.Name,
                hand, ProviderId: index.Mod.Id));
        }
        AddManagedMonsterSceneOptions(indexes, groups, knownGroupIds);
        AddRuntimeMonsterVisualModeOptions(indexes, groups);
        ManualCharacterVariantScanner.Expand(indexes, groups, knownCharacterGroupIds);
        ProviderVariantOptions.Expand(groups);
        // Packs that keep one scene and expose their palette/style variants through their own
        // settings (JoanofArcIroncladHpwear and similar) get one option per variant as well.
        ProviderSettingsVariantOptions.Expand(indexes, groups);
        AddEventSkinGroups(indexes, baselines, groups);
        AddFakeMerchantBackgroundProviders(indexes, baselines, groups);
        AddSharedMonsterOptions(groups);
        if (groups.TryGetValue("cultists", out var cultists))
        {
            foreach (var id in SharedAnimationModelIds["cultists"])
            {
                if (!groups.TryGetValue(id, out var individual))
                {
                    individual = new SkinGroup(id, DisplayName(id));
                    groups.Add(id, individual);
                }
                foreach (var option in cultists.Options)
                    if (individual.Options.All(existing => existing.Id != option.Id)) individual.Options.Add(option);
            }
        }
        AddPrivateFakeMerchantRuntimeOptions(indexes, groups);
        AddMerchantVariantFallbackOptions(groups);

        foreach (var group in groups.Values)
        {
            group.Options.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        return groups.Values
            .OrderBy(group => GroupSortOrder(group.Id))
            .ThenBy(group => group.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    // Copy options only to models declared to use the same artwork. A common ID stem
    // can also describe separate models, such as two sizes of the same monster.
    internal static void AddSharedMonsterOptions(IDictionary<string, SkinGroup> groups)
    {
        foreach (var (sharedId, modelIds) in SharedAnimationSiblingGroups)
        {
            if (!groups.TryGetValue(sharedId, out var shared)) continue;
            foreach (var modelId in modelIds)
            {
                if (!groups.TryGetValue(modelId, out var model)) continue;
                foreach (var option in shared.Options)
                {
                    if (model.Options.All(existing =>
                            !existing.Id.Equals(option.Id, StringComparison.OrdinalIgnoreCase)))
                        model.Options.Add(option);
                }
            }
        }
    }

    /// <summary>
    /// Registers the parts a non-skin package overrides as selectable options. The package itself
    /// keeps loading through the game's own loader; only paths the game baseline can hand back are
    /// taken over, so selecting another option — or the game's original — restores the shipped
    /// presentation instead of leaving the author's art behind.
    /// </summary>
    private static void AddBaselinePartOptions(
        PckResourceIndex index,
        IReadOnlyCollection<PckResourceIndex> baselines,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownGroupIds)
    {
        var partPaths = BaselinePartTakeoverPolicy.ResolveServablePartPaths(
            index.Assets.Keys,
            path => TryGetPrimaryGroup(path) is { } owner && knownGroupIds.Contains(owner.Id),
            path => TryGetPrimaryGroup(path) is not { } owner || IsGroupAnchorResource(path, owner),
            path => baselines.Any(baseline => ResourceExists(baseline, path)));
        foreach (var partGroup in partPaths
                     .GroupBy(path => TryGetPrimaryGroup(path)!.Id, StringComparer.OrdinalIgnoreCase))
        {
            var identity = TryGetPrimaryGroup(partGroup.First())!;
            if (!groups.TryGetValue(identity.Id, out var group))
            {
                group = new SkinGroup(identity.Id, identity.DisplayName);
                groups.Add(identity.Id, group);
            }

            group.Options.Add(new SkinOption(
                index.Mod.Id,
                index.Mod.Name,
                partGroup.ToDictionary(
                    path => path,
                    path => index.Assets[path],
                    StringComparer.OrdinalIgnoreCase),
                IsBaselinePartOverride: true)
            {
                ProviderRootPath = index.Mod.RootPath
            });
        }
    }

    /// <summary>
    /// Last-resort registration for a provider whose assets map to a real baseline path but whose
    /// group id is not present in the entity index (for example a shared monster folder such as
    /// animations/monsters/cultists used by two creature ids). Without this, the provider is
    /// discovered and isolated but never appears in the skin selector.
    /// </summary>
    private static void AddLooseBaselineOptions(
        PckResourceIndex index,
        IReadOnlyCollection<PckResourceIndex> baselines,
        IDictionary<string, SkinGroup> groups)
    {
        var loose = index.Assets.Values
            .Where(asset => baselines.Any(baseline =>
                ResourceExists(baseline, asset.SourcePath)))
            .Select(asset => (Asset: asset, Group: TryGetPrimaryGroup(asset.SourcePath)))
            .Where(pair => pair.Group != null)
            .GroupBy(pair => pair.Group!.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var groupAssets in loose)
        {
            var identity = groupAssets.First().Group!;
            if (!groups.TryGetValue(identity.Id, out var group))
            {
                group = new SkinGroup(identity.Id, identity.DisplayName);
                groups.Add(identity.Id, group);
            }

            if (group.Options.Any(option => option.EffectiveProviderId.Equals(
                    index.Mod.Id,
                    StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            group.Options.Add(new SkinOption(
                index.Mod.Id,
                index.Mod.Name,
                groupAssets.ToDictionary(
                    pair => pair.Asset.SourcePath,
                    pair => pair.Asset,
                    StringComparer.OrdinalIgnoreCase)));
            ModLog.Info(
                $"皮肤提供者 {index.Mod.Name} 的基础路径组 {identity.Id} " +
                "未出现在实体索引中，已按基线资源补入皮肤选项。");
        }
    }

    /// <summary>
    /// The selection a group starts with when the player never chose one. A part takeover is
    /// already rendered by the author's own mounted package, so it stays the default until the
    /// player selects something else for that group.
    /// </summary>
    internal static string? ResolvePartTakeoverDefault(IEnumerable<SkinOption> options) =>
        BaselinePartTakeoverPolicy.ResolveAdoptedDefault(
            [.. options.Where(option => option.IsBaselinePartOverride).Select(option => option.Id)]);

    /// <summary>
    /// Whether a package statically declares which character it replaces at runtime. Some full
    /// character skins ship a private actor scene (their own <c>actor.tscn</c>, mesh animation data
    /// and shaders) and instantiate it from a Harmony patch instead of overriding canonical game
    /// resources; then the declared character is the only evidence that the pack targets a
    /// pickable character. Only assembly metadata is read — the DLL is never loaded or executed.
    /// </summary>
    private static bool DeclaresDirectCharacterRuntimeTarget(
        SkinModDescriptor mod,
        IReadOnlySet<string> knownCharacterGroupIds)
    {
        if (mod.RootPath == null || !mod.HasDll || knownCharacterGroupIds.Count == 0)
        {
            return false;
        }

        if (!ReplacesCharacterVisualsAtRuntime(mod))
        {
            return false;
        }

        try
        {
            return DirectCharacterRuntimeTargetScanner
                .Scan(mod.RootPath, mod.ResourceNamespaceId, knownCharacterGroupIds)
                .Count > 0;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> ResolveNoPckExplicitDirectCharacterTargets(
        SkinModDescriptor mod,
        IReadOnlySet<string> knownCharacterGroupIds,
        IReadOnlySet<string> modCharacterProviderIds)
    {
        if (mod.AffectsGameplay ||
            !mod.HasDll ||
            mod.RootPath == null ||
            knownCharacterGroupIds.Count == 0 ||
            (mod.PckPath != null && File.Exists(mod.PckPath)) ||
            IndependentFoolSkinContract.Matches(mod) ||
            modCharacterProviderIds.Contains(mod.Id) ||
            FrameworkCompatibilityLayer.IsKnownFrameworkHost(mod.Id) ||
            STS2SkinChanger.Core.ProviderGameplayContentPolicy.DefinesNewContent(
                mod.RootPath,
                mod.ResourceNamespaceId) ||
            AppliesSkeletonThroughCharacterModel(mod) ||
            LooksLikeAssetPipelineTool(mod) ||
            !LooksLikeDllSkinProvider(mod) ||
            !ReplacesCharacterVisualsAtRuntime(mod))
        {
            return [];
        }

        return DirectCharacterRuntimeTargetScanner
            .ScanPrimaryExplicitConstants(mod.RootPath, mod.ResourceNamespaceId, knownCharacterGroupIds)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void AddDirectCharacterRuntimeProviderOptions(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownCharacterGroupIds)
    {
        foreach (var index in indexes.Where(index => index.Mod.HasDll && index.Mod.RootPath != null))
        {
            var primaryAssembly = SkinPackagePaths.Resolve(index.Mod.RootPath!, index.Mod.ResourceNamespaceId, ".dll");
            var assemblyPaths = File.Exists(primaryAssembly)
                ? [primaryAssembly]
                : Directory.EnumerateFiles(
                        index.Mod.RootPath!,
                        "*.dll",
                        SearchOption.TopDirectoryOnly)
                    .ToArray();
            if (!assemblyPaths.Any(HasDirectVisualHarmonyPatch))
            {
                continue;
            }

            var targetGroupIds = DirectCharacterRuntimeTargetScanner.Scan(
                index.Mod.RootPath,
                index.Mod.ResourceNamespaceId,
                knownCharacterGroupIds);
            foreach (var targetGroupId in targetGroupIds)
            {
                AddOrMarkDirectCharacterRuntimeOption(
                    groups,
                    targetGroupId,
                    index.Mod.Id,
                    index.Mod.Name);
            }
        }
    }

    private static void AddOrMarkDirectCharacterRuntimeOption(
        IDictionary<string, SkinGroup> groups,
        string targetGroupId,
        string optionId,
        string optionName)
    {
        if (!groups.TryGetValue(targetGroupId, out var group))
        {
            group = new SkinGroup(targetGroupId, DisplayName(targetGroupId));
            groups.Add(targetGroupId, group);
        }

        var existingIndex = group.Options.FindIndex(option =>
            option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            group.Options[existingIndex] = group.Options[existingIndex] with
            {
                IsRuntimeProvider = true,
                IsDirectCharacterRuntimeProvider = true,
                IsCharacterIconOnly = false
            };
            return;
        }

        // Some full character skins never replace a canonical game resource. Their DLL
        // hides the stock model and instantiates a private scene in combat, character
        // select, shops and rest sites. Keep an explicit zero-asset option so selection
        // still mounts the complete provider PCK (if present) and activates its original
        // presentation callbacks only for the declared target character.
        group.Options.Add(new SkinOption(
            optionId,
            optionName,
            new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
            IsRuntimeProvider: true,
            IsDirectCharacterRuntimeProvider: true));
    }

    private static IReadOnlyDictionary<string, GroupIdentity> BuildManagedMonsterAssetGroups(
        IEnumerable<PckResourceIndex> baselineIndexes)
    {
        var candidates = new Dictionary<string, List<GroupIdentity>>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in baselineIndexes.Where(index =>
                     index.Mod.AffectsGameplay && index.Mod.HasDll))
        {
            foreach (var declaration in ManagedMonsterSceneScanner.ScanDeclaredAssets(
                         index.Mod.RootPath,
                         index.Mod.ResourceNamespaceId))
            {
                var groupId = declaration.ModelTypeName.ToLowerInvariant();
                var identity = new GroupIdentity(groupId, DisplayName(groupId));
                foreach (var resourcePath in declaration.ResourcePaths)
                {
                    var path = NormalizeTakeoverPath(resourcePath);
                    if (!candidates.TryGetValue(path, out var owners))
                    {
                        owners = [];
                        candidates.Add(path, owners);
                    }

                    if (owners.All(owner => !owner.Id.Equals(identity.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        owners.Add(identity);
                    }
                }
            }
        }

        // If two gameplay monsters intentionally share the same canonical image, ownership is
        // ambiguous and the resource must not be assigned to either selectable skin group.
        return candidates
            .Where(pair => pair.Value.Count == 1)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value[0],
                StringComparer.OrdinalIgnoreCase);
    }

    private static void AddManagedMonsterSceneOptions(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownGroupIds)
    {
        foreach (var index in indexes.Where(index => index.Mod.HasDll))
        {
            var replacements = ManagedMonsterSceneScanner.Scan(
                index.Mod.RootPath,
                index.Mod.ResourceNamespaceId);
            foreach (var replacement in replacements)
            {
                var sceneAsset = index.Assets.GetValueOrDefault(replacement.ScenePath) ??
                                 index.TryBuildAsset(replacement.ScenePath);
                if (sceneAsset == null)
                {
                    continue;
                }

                var modelToken = NormalizeResourceToken(replacement.ModelTypeName);
                var group = groups.Values.FirstOrDefault(candidate =>
                    NormalizeResourceToken(candidate.Id).Equals(
                        modelToken,
                        StringComparison.OrdinalIgnoreCase));
                if (group == null)
                {
                    var groupId = replacement.ModelTypeName.ToLowerInvariant();
                    if (!knownGroupIds.Contains(groupId))
                    {
                        continue;
                    }

                    group = new SkinGroup(groupId, DisplayName(groupId));
                    groups.Add(groupId, group);
                }

                var existingIndex = group.Options.FindIndex(option =>
                    option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
                if (existingIndex >= 0)
                {
                    group.Options[existingIndex] = group.Options[existingIndex] with
                    {
                        IsRuntimeProvider = true,
                        ManagedMonsterScene = sceneAsset
                    };
                }
                else
                {
                    group.Options.Add(new SkinOption(
                        index.Mod.Id,
                        index.Mod.Name,
                        new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                        IsRuntimeProvider: true,
                        ManagedMonsterScene: sceneAsset));
                }
            }

            AddManagedMonsterRuntimeProfileOptions(index, groups, knownGroupIds);
        }
    }

    private static void AddManagedMonsterRuntimeProfileOptions(
        PckResourceIndex index,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownGroupIds)
    {
        var profiles = ManagedMonsterSceneScanner.ScanRuntimeProfiles(
            index.Mod.RootPath,
            index.Mod.ResourceNamespaceId);
        if (profiles.Count == 0)
        {
            return;
        }

        var routedProfiles = profiles
            .Select(profile =>
            {
                var identity = TryGetPrimaryGroup(profile.TargetScenePath);
                var assets = profile.ProviderResourcePaths
                    .Select(index.TryBuildAsset)
                    .Where(asset => asset != null)
                    .Cast<ResourceAsset>()
                    .DistinctBy(asset => asset.SourcePath, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                return (Profile: profile, Identity: identity, Assets: assets);
            })
            // The private visual resource is the second independent signal that this is a real
            // data-driven skin profile rather than an unrelated reference to a game scene.
            .Where(entry => entry.Identity != null &&
                            knownGroupIds.Contains(entry.Identity.Id) &&
                            entry.Assets.Length > 0)
            .ToArray();
        if (routedProfiles.Length == 0)
        {
            return;
        }

        var targetGroupIds = routedProfiles
            .Select(entry => entry.Identity!.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var providerResourcePrefixes = routedProfiles
            .SelectMany(entry => entry.Profile.ProviderResourcePaths)
            .Select(GetProviderResourcePrefix)
            .Where(prefix => prefix != null)
            .Cast<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The ordinary path scanner sees folders such as animations/monsters/<foreign model id>
        // and would otherwise expose those source-model ids as phantom STS2 monsters. Once an
        // explicit runtime profile has mapped them to canonical creature scenes, remove only the
        // provider-private phantom options and leave canonical/data-only monster packs untouched.
        foreach (var group in groups.Values.Where(group => !targetGroupIds.Contains(group.Id)).ToArray())
        {
            group.Options.RemoveAll(option =>
                option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase) &&
                option.Assets.Count > 0 &&
                option.Assets.Values.All(asset => providerResourcePrefixes.Any(prefix =>
                    asset.SourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))));
            if (group.Options.Count == 0)
            {
                groups.Remove(group.Id);
            }
        }

        foreach (var entry in routedProfiles)
        {
            var identity = entry.Identity!;
            if (!groups.TryGetValue(identity.Id, out var group))
            {
                group = new SkinGroup(identity.Id, identity.DisplayName);
                groups.Add(identity.Id, group);
            }

            var profileAssets = entry.Assets.ToDictionary(
                asset => asset.SourcePath,
                StringComparer.OrdinalIgnoreCase);
            var existingIndex = group.Options.FindIndex(option =>
                option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                var existing = group.Options[existingIndex];
                var mergedAssets = new Dictionary<string, ResourceAsset>(
                    existing.Assets,
                    StringComparer.OrdinalIgnoreCase);
                foreach (var asset in profileAssets)
                {
                    mergedAssets[asset.Key] = asset.Value;
                }

                group.Options[existingIndex] = existing with
                {
                    Assets = mergedAssets,
                    IsRuntimeProvider = true,
                    IsManagedMonsterRuntimeProfile = true
                };
            }
            else
            {
                group.Options.Add(new SkinOption(
                    index.Mod.Id,
                    index.Mod.Name,
                    profileAssets,
                    IsRuntimeProvider: true,
                    IsManagedMonsterRuntimeProfile: true));
            }
        }

        static string? GetProviderResourcePrefix(string resourcePath)
        {
            const string prefix = "res://";
            if (!resourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var separator = resourcePath.IndexOf('/', prefix.Length);
            return separator < 0 ? null : resourcePath[..(separator + 1)];
        }
    }

    private static void AddRuntimeMonsterVisualModeOptions(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IDictionary<string, SkinGroup> groups)
    {
        // Never throw on a duplicate provider id: the catalog must survive a malformed mod folder.
        var indexesByProvider = new Dictionary<string, PckResourceIndex>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in indexes)
        {
            indexesByProvider.TryAdd(index.Mod.Id, index);
        }
        foreach (var group in groups.Values)
        {
            for (var optionIndex = group.Options.Count - 1; optionIndex >= 0; optionIndex--)
            {
                var option = group.Options[optionIndex];
                if (!indexesByProvider.TryGetValue(option.Id, out var index))
                {
                    continue;
                }

                var modes = RuntimeMonsterVisualModeScanner.Scan(
                    index,
                    index.Mod.Id,
                    option);
                if (modes.Count < 2)
                {
                    continue;
                }

                var defaultMode = modes.FirstOrDefault(mode =>
                                      mode.ModeName.Contains("Default", StringComparison.OrdinalIgnoreCase) ||
                                      mode.ModeName.Contains("Performance", StringComparison.OrdinalIgnoreCase)) ??
                                  modes[0];
                group.Options.RemoveAt(optionIndex);
                for (var modeIndex = modes.Count - 1; modeIndex >= 0; modeIndex--)
                {
                    var mode = modes[modeIndex];
                    var modeAssets = new Dictionary<string, ResourceAsset>(
                        option.Assets,
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var resourcePath in mode.ResourcePaths)
                    {
                        var asset = index.TryBuildAsset(resourcePath);
                        if (asset != null)
                        {
                            modeAssets[resourcePath] = asset;
                        }
                    }

                    // Keep the original provider id for the provider's default/performance mode so existing
                    // selections remain valid. Other modes are independent persistent choices.
                    var id = mode == defaultMode
                        ? option.Id
                        : $"{option.Id}::visual-mode:{mode.ModeName.ToLowerInvariant()}";
                    group.Options.Insert(optionIndex, option with
                    {
                        Id = id,
                        Name = option.Name + " · " + mode.DisplayName,
                        Assets = modeAssets,
                        RuntimeMonsterVisualMode = mode,
                        ProviderId = mode.ProviderId
                    });
                }
            }
        }
    }

    private static IReadOnlyList<CardSkinGroup> BuildCardGroups(IEnumerable<PckResourceIndex> cosmeticIndexes)
    {
        var groups = new Dictionary<string, CardSkinGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in cosmeticIndexes)
        {
            foreach (var configPath in index.Archive.Paths.Where(path =>
                         path.EndsWith("/card_replacements.json", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var config = DeserializeCardJson<CardReplacementConfig>(
                        index.Archive.ReadFile(configPath));
                    if (config == null)
                    {
                        continue;
                    }

                    // CardPortraitsCore treats differential and Ancient entries as optional,
                    // per-card modes. The PCK option builder below exposes those modes as
                    // independent SkinChanger sources. Letting this legacy path also fold the
                    // Ancient entry into the base provider would force its portrait/layout back
                    // onto the normal source when FinalizeCardGroups merges matching IDs.
                    if (config.AncientReplacements.Count > 0 ||
                        config.NormalReplacements.Any(entry =>
                            !string.IsNullOrWhiteSpace(entry.DifferentialPortrait)))
                    {
                        continue;
                    }

                    var groupIds = config.NormalReplacements
                        .Select(entry => TryGetCardPortraitGroup(entry.PortraitPath))
                        .Concat(config.AncientReplacements.SelectMany(entry => new[]
                        {
                            TryGetCardPortraitGroup(entry.NormalPortrait),
                            TryGetCardPortraitGroup(entry.AncientPortrait)
                        }))
                        .Where(id => id != null)
                        .Cast<string>()
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                    foreach (var groupId in groupIds)
                    {
                        var normal = config.NormalReplacements
                            .Where(entry => TryGetCardPortraitGroup(entry.PortraitPath)?.Equals(
                                groupId, StringComparison.OrdinalIgnoreCase) == true)
                            .Where(entry => !string.IsNullOrWhiteSpace(entry.CardType) &&
                                            !string.IsNullOrWhiteSpace(entry.PortraitPath))
                            .GroupBy(entry => entry.CardType, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(
                                entries => entries.Key,
                                entries => entries.Last().PortraitPath,
                                StringComparer.OrdinalIgnoreCase);
                        var ancient = config.AncientReplacements
                            .Where(entry => TryGetCardPortraitGroup(entry.PathForGrouping)?.Equals(
                                groupId, StringComparison.OrdinalIgnoreCase) == true)
                            .Where(entry => !string.IsNullOrWhiteSpace(entry.CardType))
                            .GroupBy(entry => entry.CardType, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(
                                entries => entries.Key,
                                entries => new AncientCardPortrait(
                                    entries.Last().NormalPortrait,
                                    entries.Last().AncientPortrait),
                                StringComparer.OrdinalIgnoreCase);
                        var presentations = config.AncientReplacements
                            .Where(entry => TryGetCardPortraitGroup(entry.PathForGrouping)?.Equals(
                                groupId, StringComparison.OrdinalIgnoreCase) == true)
                            .Where(entry => !string.IsNullOrWhiteSpace(entry.CardType))
                            .GroupBy(
                                entry => NormalizeCardPresentationType(entry.CardType),
                                StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(
                                entries => entries.Key,
                                _ => new CardPresentationDefinition(UseAncientLayout: true),
                                StringComparer.OrdinalIgnoreCase);
                        if (normal.Count == 0 && ancient.Count == 0)
                        {
                            continue;
                        }

                        if (!groups.TryGetValue(groupId, out var group))
                        {
                            group = new CardSkinGroup(groupId, DisplayName(groupId));
                            groups.Add(groupId, group);
                        }

                        var existingIndex = group.Options.FindIndex(option =>
                            option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
                        var option = new CardSkinOption(
                            index.Mod.Id,
                            index.Mod.Name,
                            normal,
                            ancient,
                            ProviderRootPath: index.Mod.RootPath,
                            ProviderId: index.Mod.Id,
                            Presentations: presentations);
                        if (existingIndex >= 0)
                        {
                            group.Options[existingIndex] = group.Options[existingIndex].Merge(option);
                        }
                        else
                        {
                            group.Options.Add(option);
                        }
                    }
                }
                catch (Exception exception)
                {
                    System.Diagnostics.Debug.WriteLine($"无法读取卡牌皮肤配置 {configPath}: {exception.Message}");
                }
            }
        }

        foreach (var group in groups.Values)
        {
            group.Options.Sort((left, right) =>
                string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        return groups.Values
            .OrderBy(group => GroupSortOrder(group.Id))
            .ThenBy(group => group.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<CardSkinOption> BuildPckCardOptions(
        IEnumerable<PckResourceIndex> cosmeticIndexes,
        IReadOnlyList<PckResourceIndex>? baselineIndexes = null)
    {
        var options = new List<CardSkinOption>();
        var knownCardGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 基线按“游戏原版 -> 玩法 Mod”的顺序建立。逐个扩充已知颜色，既能让
        // 后续玩法 Mod 添加新角色颜色，也不会把其前置画风目录误登记成颜色。
        foreach (var baselineIndex in baselineIndexes ?? [])
        {
            foreach (var path in baselineIndex.Archive.Paths
                         .Select(NormalizeIndexedSourcePath)
                         .Where(IsCardArtSourcePath))
            {
                var category = TryGetCardArtPathLayout(path, knownCardGroups)?.Category;
                if (!string.IsNullOrWhiteSpace(category))
                {
                    knownCardGroups.Add(category);
                }
            }
        }
        foreach (var index in cosmeticIndexes)
        {
            if (StatefulCardArtContract.Scan(index.Mod) is { } statefulArt)
            {
                var atlas = statefulArt.ReadAtlas(index);
                if (atlas.Count > 0)
                    options.Add(new CardSkinOption(index.Mod.Id, index.Mod.Name,
                        new Dictionary<string, string>(), new Dictionary<string, AncientCardPortrait>(),
                        atlas, index.Mod.RootPath, index.Mod.Id) { StatefulArt = statefulArt with
                        { AvailablePortraits = atlas.Keys.ToHashSet(StringComparer.Ordinal) } });
                continue;
            }
            var providerBehavior = ProviderCardBehaviorScanner.Scan(
                index.Mod.RootPath,
                index.Assets.Values);
            var exportedPortraits = LoadExportedCardPortraits(index);
            var exportedSurface = exportedPortraits.Normal.Count + exportedPortraits.Ancient.Count + exportedPortraits.Modes.Count > 0
                ? ManagedCardPresentationScanner.ScanExportedSurface(index.Mod.RootPath, index.Mod.ResourceNamespaceId)
                : null;
            var normalPortraits = new Dictionary<string, string>(
                exportedPortraits.Normal,
                StringComparer.OrdinalIgnoreCase);
            foreach (var pair in ManagedCardPortraitReplacementScanner.Scan(
                         index.Mod.RootPath,
                         index.Mod.ResourceNamespaceId))
            {
                // Only accept DLL declarations backed by this provider's own PCK. Besides
                // preventing stale paths from becoming blank card art, TryBuildAsset registers
                // private non-standard folders so isolated loading can resolve them later.
                if (index.TryBuildAsset(pair.Value) != null)
                {
                    normalPortraits[pair.Key] = pair.Value;
                }
            }
            var detectedPresentations = LoadCardPresentations(
                index,
                providerBehavior.Presentations,
                normalPortraits.Keys
                    .Concat(exportedPortraits.Ancient.Keys)
                    .Concat(exportedPortraits.Modes.SelectMany(mode => mode.Portraits.Keys))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
            var optionalAncientCards = exportedPortraits.Modes
                .Where(mode => mode.UseAncientLayout)
                .SelectMany(mode => mode.Portraits.Keys)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var presentations = detectedPresentations.ToDictionary(
                pair => pair.Key,
                pair => optionalAncientCards.Contains(pair.Key)
                    ? pair.Value with { UseAncientLayout = false }
                    : pair.Value,
                StringComparer.OrdinalIgnoreCase);
            var standardAssets = index.Assets.Values
                .Where(asset => IsCardArtSourcePath(asset.SourcePath))
                .ToArray();
            var looseCandidates = index.Assets.Values
                .Where(asset => IsLooseProviderCardArtPath(
                    index.Mod.ResourceNamespaceId,
                    asset.SourcePath))
                .ToArray();
            var looseAssets = IsBulkLooseCardPack(index.Mod.ResourceNamespaceId, looseCandidates)
                ? looseCandidates
                : [];
            var allAssets = standardAssets
                .Concat(looseAssets)
                .DistinctBy(asset => asset.SourcePath, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var changedAssets = baselineIndexes == null
                ? allAssets
                : allAssets.Where(asset => AssetDiffersFromBaseline(asset, baselineIndexes)).ToArray();
            if (changedAssets.Length == 0 &&
                presentations.Count == 0 &&
                normalPortraits.Count == 0 &&
                exportedPortraits.Ancient.Count == 0 &&
                exportedPortraits.Modes.Count == 0)
            {
                continue;
            }

            var originalVariantKeys = allAssets
                .Select(asset => GetCardVariantKey(asset.SourcePath, knownCardGroups))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var variants = changedAssets
                .GroupBy(
                    asset => GetCardVariantKey(asset.SourcePath, knownCardGroups),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => new CardArtVariant(
                    group.Key,
                    group.ToArray(),
                    group.Select(asset => TryGetCardArtIdentity(
                            asset.SourcePath,
                            knownCardGroups)?.Stem)
                        .Where(stem => !string.IsNullOrEmpty(stem))
                        .Cast<string>()
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)))
                .OrderBy(group => group.Key.Length == 0 ? 0 : 1)
                .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            // An exported project is already one intentional package. Its manifest is
            // authoritative, so filename-derived variant splitting must not fragment it.
            var splitVariants = normalPortraits.Count == 0 &&
                                exportedPortraits.Ancient.Count == 0 &&
                                variants.Length > 1 &&
                                VariantsOverlap(variants);
            var optionVariants = splitVariants
                ? variants
                :
                [
                    new CardArtVariant(
                        variants.Length == 1 ? variants[0].Key : string.Empty,
                        changedAssets,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase))
                ];
            var exposeVariants = splitVariants ||
                                 (optionVariants[0].Key.Length > 0 && originalVariantKeys.Length > 1);
            var optionCount = optionVariants.Length + exportedPortraits.Modes.Count;
            var unnamedOptionOrdinal = 0;
            foreach (var variant in optionVariants)
            {
                var variantId = optionVariants.Length == 1 || variant.Key.Length == 0
                    ? index.Mod.Id
                    : index.Mod.Id + "::variant:" + variant.Key.ToLowerInvariant();
                var namedVariant = exposeVariants && variant.Key.Length > 0
                    ? DisplayCardVariant(variant.Key)
                    : null;
                var variantName = CardSkinOptionNamingPolicy.Build(
                    index.Mod.Name,
                    namedVariant,
                    namedVariant == null ? ++unnamedOptionOrdinal : 0,
                    optionCount);
                var option = new CardSkinOption(
                    variantId,
                    variantName,
                    new Dictionary<string, string>(
                        normalPortraits,
                        StringComparer.OrdinalIgnoreCase),
                    MergeAncientPortraits(
                        providerBehavior.AncientPortraits,
                        exportedPortraits.Ancient)
                        .Where(pair => !splitVariants || variant.Stems.Contains(
                            NormalizeCardPresentationType(pair.Key)))
                        .ToDictionary(
                            pair => pair.Key,
                            pair => pair.Value,
                            StringComparer.OrdinalIgnoreCase),
                    variant.Assets.ToDictionary(
                        asset => asset.SourcePath,
                        asset => asset,
                        StringComparer.OrdinalIgnoreCase),
                    index.Mod.RootPath,
                    index.Mod.Id,
                    Presentations: presentations
                        .Where(pair => !splitVariants || variant.Stems.Contains(
                            NormalizeCardPresentationType(pair.Key)))
                        .ToDictionary(
                            pair => pair.Key,
                            pair => pair.Value,
                            StringComparer.OrdinalIgnoreCase))
                {
                    CardSurfaces = exportedSurface == null ? new Dictionary<string, CardSurfaceDefinition>() :
                        exportedPortraits.Normal.Keys.Concat(exportedPortraits.Ancient.Keys)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(key => key, _ => exportedSurface, StringComparer.OrdinalIgnoreCase)
                };
                options.AddRange(CardLayoutVariantPolicy.Expand(option, index.Mod.ResourceNamespaceId));
            }

            foreach (var mode in exportedPortraits.Modes)
            {
                var modePresentations = new Dictionary<string, CardPresentationDefinition>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var cardType in mode.Portraits.Keys)
                {
                    if (detectedPresentations.TryGetValue(cardType, out var detected))
                    {
                        modePresentations[cardType] = detected with
                        {
                            UseAncientLayout = mode.UseAncientLayout
                        };
                    }
                    else if (mode.UseAncientLayout)
                    {
                        modePresentations[cardType] = new CardPresentationDefinition(
                            UseAncientLayout: true);
                    }
                }

                var modeAssets = new Dictionary<string, ResourceAsset>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var portraitPath in mode.Portraits.Values)
                {
                    if (index.TryBuildAsset(portraitPath) is { } asset)
                    {
                        modeAssets[asset.SourcePath] = asset;
                    }
                }

                options.Add(new CardSkinOption(
                    index.Mod.Id + "::portrait-mode:" + mode.IdSuffix,
                    CardSkinOptionNamingPolicy.Build(
                        index.Mod.Name,
                        namedVariant: null,
                        ++unnamedOptionOrdinal,
                        optionCount),
                    new Dictionary<string, string>(
                        mode.Portraits,
                        StringComparer.OrdinalIgnoreCase),
                    new Dictionary<string, AncientCardPortrait>(
                        StringComparer.OrdinalIgnoreCase),
                    modeAssets,
                    index.Mod.RootPath,
                    index.Mod.Id,
                    Presentations: modePresentations)
                {
                    CardSurfaces = exportedSurface == null ? new Dictionary<string, CardSurfaceDefinition>() :
                        mode.Portraits.Keys.ToDictionary(key => key, _ => exportedSurface, StringComparer.OrdinalIgnoreCase)
                });
            }
        }

        return options;
    }

    private static IReadOnlyDictionary<string, AncientCardPortrait> MergeAncientPortraits(
        IReadOnlyDictionary<string, AncientCardPortrait> inferred,
        IReadOnlyDictionary<string, AncientCardPortrait> exported)
    {
        if (inferred.Count == 0)
        {
            return exported;
        }

        if (exported.Count == 0)
        {
            return inferred;
        }

        var merged = new Dictionary<string, AncientCardPortrait>(
            inferred,
            StringComparer.OrdinalIgnoreCase);
        foreach (var pair in exported)
        {
            if (merged.TryGetValue(pair.Key, out var existing))
            {
                merged[pair.Key] = new AncientCardPortrait(
                    pair.Value.NormalPortrait ?? existing.NormalPortrait,
                    pair.Value.AncientPortrait ?? existing.AncientPortrait);
            }
            else
            {
                merged[pair.Key] = pair.Value;
            }
        }

        return merged;
    }

    private static string NormalizeIndexedSourcePath(string path)
    {
        if (path.EndsWith(".import", StringComparison.OrdinalIgnoreCase))
        {
            return path[..^7];
        }

        return path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase)
            ? path[..^6]
            : path;
    }

    private static IReadOnlyDictionary<string, CardPresentationDefinition> LoadCardPresentations(
        PckResourceIndex index,
        IReadOnlyDictionary<string, CardPresentationDefinition>? providerBehavior = null,
        IEnumerable<string>? declaredCardTypes = null)
    {
        var presentations = new Dictionary<string, CardPresentationDefinition>(
            StringComparer.OrdinalIgnoreCase);
        var explicitUiModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configPath in index.Archive.Paths.Where(path =>
                     path.EndsWith("/frame_replacements.json", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith("/framed_card_project.json", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var document = DeserializeCardJson<CardFrameReplacementDocument>(
                    index.Archive.ReadFile(configPath));
                if (document == null)
                {
                    continue;
                }

                foreach (var entry in document.Entries.Where(entry =>
                             !string.IsNullOrWhiteSpace(entry.CardId)))
                {
                    var cardType = NormalizeCardPresentationType(entry.CardId);
                    presentations[cardType] =
                        new CardPresentationDefinition(
                            entry.UiMode.Equals("Ancient", StringComparison.OrdinalIgnoreCase),
                            EmptyToNull(entry.Frame),
                            EmptyToNull(entry.FrameMaterial),
                            EmptyToNull(entry.BannerTexture),
                            EmptyToNull(entry.BannerMaterial),
                            EmptyToNull(entry.PortraitBorder),
                            EmptyToNull(entry.PortraitBorderMaterial),
                            EmptyToNull(entry.AncientTextBg),
                            EmptyToNull(entry.TextBackgroundMaterial),
                            EmptyToNull(entry.EnergyIcon),
                            EmptyToNull(entry.Highlight),
                            EmptyToNull(entry.HighlightMaterial),
                            entry.FrameVisible,
                            entry.BannerVisible,
                            entry.TextBackgroundVisible,
                            entry.PortraitBorderVisible,
                            entry.EnergyIconVisible,
                            entry.HighlightVisible,
                            entry.TypePlaqueVisible,
                            entry.TypeLabelVisible,
                            entry.DescriptionVisible,
                            entry.InfectionOverlayVisible);
                    if (!string.IsNullOrWhiteSpace(entry.UiMode))
                    {
                        explicitUiModes.Add(cardType);
                    }
                }
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"无法读取卡牌呈现配置 {configPath}: {exception.Message}");
            }
        }

        var knownCardStems = index.Assets.Keys
            .Select(path => TryGetCardArtIdentity(path))
            .Where(identity => identity != null)
            .Select(identity => identity!.Value.Stem)
            .Concat(declaredCardTypes ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var inferred in ManagedCardPresentationScanner.Scan(
                     index.Mod.RootPath,
                     knownCardStems,
                     declaredCardTypes?.ToArray()))
        {
            if (presentations.TryGetValue(inferred.Key, out var configured))
            {
                configured = configured with
                {
                    BuiltInOverlayVisible = configured.BuiltInOverlayVisible ?? inferred.Value.BuiltInOverlayVisible
                };
                presentations[inferred.Key] = configured;
                // An omitted uiMode is not an explicit request for the normal layout. Exported
                // card managers commonly keep frame visibility in JSON while routing the same
                // declared portraits to AncientPortrait from their disabled DLL patch. Preserve
                // the inferred Ancient-vs-expanded intent; a non-empty uiMode remains
                // authoritative because it is the provider's explicit layout declaration.
                if (!explicitUiModes.Contains(inferred.Key) &&
                    (inferred.Value.UseAncientLayout ||
                     inferred.Value.UseExpandedPortraitLayout))
                {
                    presentations[inferred.Key] = configured with
                    {
                        UseAncientLayout = inferred.Value.UseAncientLayout,
                        UseExpandedPortraitLayout = inferred.Value.UseExpandedPortraitLayout
                    };
                }
            }
            else
            {
                presentations.Add(inferred.Key, inferred.Value);
            }
        }

        if (providerBehavior != null)
        {
            foreach (var inferred in providerBehavior)
            {
                // Exported declarative manifests remain authoritative. Sidecar behavior only
                // restores provider intent that would disappear with its patches disabled.
                presentations.TryAdd(inferred.Key, inferred.Value);
            }
        }

        return presentations;
    }

    private static T? DeserializeCardJson<T>(byte[] bytes)
    {
        return JsonSerializer.Deserialize<T>(
            StripUtf8Bom(bytes).Span,
            CardReplacementJsonOptions);
    }

    private static ReadOnlyMemory<byte> StripUtf8Bom(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)
            ? bytes.AsMemory(Encoding.UTF8.Preamble.Length)
            : bytes;

    private static ExportedCardPortraits LoadExportedCardPortraits(
        PckResourceIndex index)
    {
        var normalPortraits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ancientPortraits = new Dictionary<string, AncientCardPortrait>(
            StringComparer.OrdinalIgnoreCase);
        var differentialPortraits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ancientStylePortraits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ancientDifferentialPortraits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var configPath in index.Archive.Paths.Where(path =>
                     path.EndsWith("/card_replacements.json", StringComparison.OrdinalIgnoreCase)))
        {
            ReadExportedPortraitEntries(
                index,
                configPath,
                normalPortraits,
                ancientPortraits,
                ["image", "portrait"],
                ["ancientImage", "ancientPortrait"],
                requireStaticKind: true,
                overwrite: true);
            ReadCardPortraitsCoreEntries(
                index,
                configPath,
                normalPortraits,
                differentialPortraits,
                ancientStylePortraits,
                ancientDifferentialPortraits);
        }

        foreach (var configPath in index.Archive.Paths.Where(path =>
                     path.EndsWith("/framed_card_project.json", StringComparison.OrdinalIgnoreCase)))
        {
            ReadExportedPortraitEntries(
                index,
                configPath,
                normalPortraits,
                ancientPortraits,
                ["portrait", "image"],
                [],
                requireStaticKind: false,
                overwrite: true);
        }

        foreach (var configPath in index.Archive.Paths.Where(path =>
                     path.EndsWith("/animations/card_animations.json", StringComparison.OrdinalIgnoreCase)))
        {
            // SkinChanger does not play an isolated export's timeline yet, but its
            // declared fallback still gives the player a correct static portrait.
            ReadExportedPortraitEntries(
                index,
                configPath,
                normalPortraits,
                ancientPortraits,
                ["fallbackImage", "image", "portrait"],
                [],
                requireStaticKind: false,
                overwrite: false);
        }

        var modes = new List<ExportedCardPortraitMode>();
        if (differentialPortraits.Count > 0)
        {
            modes.Add(new ExportedCardPortraitMode(
                "differential",
                "{skin-changer-differential}",
                differentialPortraits,
                UseAncientLayout: false));
        }
        if (ancientStylePortraits.Count > 0)
        {
            modes.Add(new ExportedCardPortraitMode(
                "ancient",
                "{skin-changer-ancient-style}",
                ancientStylePortraits,
                UseAncientLayout: true));
        }
        if (ancientDifferentialPortraits.Count > 0)
        {
            modes.Add(new ExportedCardPortraitMode(
                "ancient-differential",
                "{skin-changer-ancient-differential}",
                ancientDifferentialPortraits,
                UseAncientLayout: true));
        }

        return new ExportedCardPortraits(normalPortraits, ancientPortraits, modes);
    }

    private static void ReadCardPortraitsCoreEntries(
        PckResourceIndex index,
        string configPath,
        IDictionary<string, string> normalPortraits,
        IDictionary<string, string> differentialPortraits,
        IDictionary<string, string> ancientStylePortraits,
        IDictionary<string, string> ancientDifferentialPortraits)
    {
        try
        {
            using var document = JsonDocument.Parse(StripUtf8Bom(
                index.Archive.ReadFile(configPath)));
            if (TryGetJsonProperty(document.RootElement, "normalReplacements", out var normalEntries) &&
                normalEntries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in normalEntries.EnumerateArray())
                {
                    var cardId = TryGetJsonString(entry, "cardType");
                    if (string.IsNullOrWhiteSpace(cardId))
                    {
                        continue;
                    }

                    var cardType = NormalizeCardPresentationType(cardId);
                    AddOwnedPortrait(index, entry, "portraitPath", cardType, normalPortraits);
                    AddOwnedPortrait(index, entry, "differentialPortrait", cardType, differentialPortraits);
                }
            }

            if (!TryGetJsonProperty(document.RootElement, "ancientReplacements", out var ancientEntries) ||
                ancientEntries.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var entry in ancientEntries.EnumerateArray())
            {
                var cardId = TryGetJsonString(entry, "cardType");
                if (string.IsNullOrWhiteSpace(cardId))
                {
                    continue;
                }

                var cardType = NormalizeCardPresentationType(cardId);
                AddOwnedPortrait(index, entry, "normalPortrait", cardType, normalPortraits);
                var hasAncientPortrait = AddOwnedPortrait(
                    index,
                    entry,
                    "ancientPortrait",
                    cardType,
                    ancientStylePortraits);
                if (hasAncientPortrait)
                {
                    AddOwnedPortrait(
                        index,
                        entry,
                        "differentialPortrait",
                        cardType,
                        ancientDifferentialPortraits);
                }
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"无法读取 CardPortraitsCore 配置 {configPath}: {exception.Message}");
        }

        static bool AddOwnedPortrait(
            PckResourceIndex index,
            JsonElement entry,
            string property,
            string cardType,
            IDictionary<string, string> portraits)
        {
            var path = TryGetJsonString(entry, property);
            if (string.IsNullOrWhiteSpace(path) ||
                !path.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ||
                index.TryBuildAsset(path) == null)
            {
                return false;
            }

            portraits[cardType] = path;
            return true;
        }
    }

    private static void ReadExportedPortraitEntries(
        PckResourceIndex index,
        string configPath,
        IDictionary<string, string> normalPortraits,
        IDictionary<string, AncientCardPortrait> ancientPortraits,
        IReadOnlyList<string> portraitProperties,
        IReadOnlyList<string> ancientPortraitProperties,
        bool requireStaticKind,
        bool overwrite)
    {
        try
        {
            using var document = JsonDocument.Parse(StripUtf8Bom(
                index.Archive.ReadFile(configPath)));
            if (!TryGetJsonProperty(document.RootElement, "entries", out var entries) ||
                entries.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var entry in entries.EnumerateArray())
            {
                var cardId = TryGetJsonString(entry, "cardId");
                if (string.IsNullOrWhiteSpace(cardId))
                {
                    continue;
                }

                if (requireStaticKind)
                {
                    var kind = TryGetJsonString(entry, "kind");
                    if (!string.IsNullOrWhiteSpace(kind) &&
                        !kind.Equals("image", StringComparison.OrdinalIgnoreCase) &&
                        !kind.Equals("static", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                var portrait = portraitProperties
                    .Select(property => TryGetJsonString(entry, property))
                    .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
                var ancientPortrait = ancientPortraitProperties
                    .Select(property => TryGetJsonString(entry, property))
                    .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
                if (string.IsNullOrWhiteSpace(portrait) && string.IsNullOrWhiteSpace(ancientPortrait))
                {
                    continue;
                }

                if (!IsResourceReference(portrait) || !IsResourceReference(ancientPortrait))
                {
                    continue;
                }

                var cardType = NormalizeCardPresentationType(cardId);
                if (!string.IsNullOrWhiteSpace(portrait))
                {
                    if (overwrite)
                    {
                        normalPortraits[cardType] = portrait;
                    }
                    else
                    {
                        normalPortraits.TryAdd(cardType, portrait);
                    }
                }

                if (!string.IsNullOrWhiteSpace(ancientPortrait))
                {
                    if (overwrite || !ancientPortraits.ContainsKey(cardType))
                    {
                        ancientPortraits[cardType] = new AncientCardPortrait(
                            portrait,
                            ancientPortrait);
                    }
                    else
                    {
                        var existing = ancientPortraits[cardType];
                        ancientPortraits[cardType] = new AncientCardPortrait(
                            existing.NormalPortrait ?? portrait,
                            existing.AncientPortrait ?? ancientPortrait);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"无法读取卡牌管理器导出配置 {configPath}: {exception.Message}");
        }

        static bool IsResourceReference(string? path) =>
            string.IsNullOrWhiteSpace(path) ||
            path.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("uid://", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetJsonString(JsonElement element, string propertyName) =>
        TryGetJsonProperty(element, propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool TryGetJsonProperty(
        JsonElement element,
        string propertyName,
        out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string NormalizeCardPresentationType(string cardId)
    {
        var separator = cardId.LastIndexOf('.');
        return separator >= 0 ? cardId[(separator + 1)..] : cardId;
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool IsBulkLooseCardPack(
        string providerId,
        IReadOnlyCollection<ResourceAsset> candidates)
    {
        if (candidates.Count < 20)
        {
            return false;
        }

        var directChildren = candidates.Count(asset =>
            IsDirectProviderChild(providerId, asset.SourcePath));
        return directChildren >= 20 && directChildren * 100 >= candidates.Count * 80;
    }

    private static bool IsDirectProviderChild(string providerId, string path)
    {
        if (!IsProviderNamespacePath(path, NormalizeResourceToken(providerId)))
        {
            return false;
        }

        var relative = path[6..];
        var firstSeparator = relative.IndexOf('/');
        return firstSeparator >= 0 && !relative[(firstSeparator + 1)..].Contains('/');
    }

    private static bool VariantsOverlap(IReadOnlyList<CardArtVariant> variants)
    {
        for (var left = 0; left < variants.Count; left++)
        {
            for (var right = left + 1; right < variants.Count; right++)
            {
                if (variants[left].Stems.Overlaps(variants[right].Stems))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool AssetDiffersFromBaseline(
        ResourceAsset asset,
        IReadOnlyList<PckResourceIndex> baselineIndexes)
    {
        ResourceAsset? baseline = null;
        for (var index = baselineIndexes.Count - 1; index >= 0 && baseline == null; index--)
        {
            baseline = baselineIndexes[index].Assets.GetValueOrDefault(asset.SourcePath) ??
                       baselineIndexes[index].TryBuildAsset(asset.SourcePath);
        }

        if (baseline == null)
        {
            return true;
        }

        foreach (var file in asset.Files)
        {
            var path = NormalizeTakeoverPath(file.Path);
            var baselineFile = baseline.Files.FirstOrDefault(candidate =>
                NormalizeTakeoverPath(candidate.Path).Equals(path, StringComparison.OrdinalIgnoreCase));
            // A card-art pack can supply exactly the bytes a mounted PCK already exposes.
            // Compare payloads so the identical portrait is not registered twice.
            if (baselineFile == null ||
                file.IsInline != baselineFile.IsInline ||
                !file.HasSameContentAs(baselineFile))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetCardVariantKey(
        string path,
        IReadOnlySet<string>? knownCardGroups = null)
    {
        var variant = TryGetCardArtPathLayout(path, knownCardGroups)?.Variant ?? string.Empty;
        return variant.Equals("beta", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : variant;
    }

    private static string DisplayCardVariant(string variant)
    {
        if (variant.Length == 0)
        {
            return "{skin-changer-default}";
        }

        return variant
            .Replace('/', ' ')
            .Replace('_', ' ')
            .Replace('-', ' ')
            .CapitalizeWords();
    }

    /// <summary>Card group that owns a card-portrait path, or null when the path is not one.</summary>
    public string? FindCardPortraitGroupForPath(string path) => TryGetCardPortraitGroup(path);

    private static string? TryGetCardPortraitGroup(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var match = CardPortraitGroupRegex().Match(path);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static bool IsCardArtSourcePath(string path)
    {
        if (!CardArtPathRegex().IsMatch(path) || !IsCardArtResourceExtension(path))
        {
            return false;
        }

        // A card-art root must be followed by at least one directory (normally the
        // card color/pool).  UI overhauls commonly put their generic card widgets in
        // a flat `images/cards/` folder; those files are not card portraits and must
        // not make the whole UI mod look like a skin provider.
        return TryGetCardArtPathLayout(path, knownCardGroups: null) != null;
    }

    private static bool IsCardArtResourceExtension(string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".svg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".tres", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".res", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLooseProviderCardArtPath(string providerId, string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".tres", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsProviderNamespacePath(path, NormalizeResourceToken(providerId));
    }

    private static readonly HashSet<string> BuiltInCardPoolCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "ironclad", "silent", "defect", "necrobinder", "regent",
        "colorless", "curse", "event", "quest", "status", "token", "deprived", "deprecated"
    };

    /// <summary>
    /// True when a card's reported baseline portrait path sits under a different card pool's
    /// folder (e.g. a Mod character card whose PortraitPath borrows Ironclad's strike/defend
    /// placeholder while drawing its own art from DLL resources). Such a borrowed path is a
    /// placeholder, not the card's own pool or stem identity.
    /// </summary>
    internal static bool IsForeignCardPoolPortrait(
        string? portraitCategory,
        string? cardPoolGroupId,
        IReadOnlySet<string>? knownPoolGroups = null)
    {
        if (string.IsNullOrWhiteSpace(portraitCategory) ||
            string.IsNullOrWhiteSpace(cardPoolGroupId) ||
            portraitCategory.Equals(cardPoolGroupId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return BuiltInCardPoolCategories.Contains(portraitCategory) ||
               (knownPoolGroups != null && knownPoolGroups.Contains(portraitCategory));
    }

    internal CardArtIdentity? TryGetCardArtIdentity(string? path) =>
        TryGetCardArtIdentity(path, _knownCardGroups, _knownCardPoolGroups);

    internal CardMatchIdentity? TryCreateCardMatchIdentity(
        string cardTypeName,
        string? portraitPath,
        string poolGroupId) =>
        TryCreateCardMatchIdentity(
            cardTypeName,
            portraitPath,
            poolGroupId,
            _knownCardGroups,
            _knownCardPoolGroups);

    internal static CardMatchIdentity? TryCreateCardMatchIdentity(
        string cardTypeName,
        string? portraitPath,
        string poolGroupId,
        IReadOnlySet<string>? knownCardGroups,
        IReadOnlySet<string>? knownPoolGroups)
    {
        if (TryGetCardArtIdentity(portraitPath, knownCardGroups, knownPoolGroups) is not { } portrait)
        {
            return null;
        }

        var foreignPortrait = IsForeignCardPoolPortrait(portrait.Category, poolGroupId, knownPoolGroups);
        return new CardMatchIdentity(
            poolGroupId,
            NormalizeCardToken(cardTypeName),
            portrait,
            foreignPortrait);
    }

    internal bool CardArtMatches(string assetPath, CardMatchIdentity card) =>
        TryGetCardArtIdentity(assetPath, _knownCardGroups, _knownCardPoolGroups) is { } asset &&
        CardArtMatches(asset, card);

    internal bool CardArtMatches(
        string assetPath,
        string cardTypeName,
        string? portraitPath,
        string poolGroupId) =>
        TryCreateCardMatchIdentity(cardTypeName, portraitPath, poolGroupId) is { } card &&
        CardArtMatches(assetPath, card);

    internal static bool CardArtMatches(
        CardArtIdentity asset,
        CardMatchIdentity card)
    {
        if (!string.IsNullOrEmpty(asset.Category) &&
            !asset.Category.Equals(card.PoolGroupId, StringComparison.OrdinalIgnoreCase) &&
            (card.HasForeignPortrait ||
             !asset.Category.Equals(card.Portrait.Category, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return (!card.HasForeignPortrait && CardStemsMatch(asset.Stem, card.Portrait.Stem)) ||
               CardStemsMatch(asset.Stem, card.TypeStem);
    }

    internal static CardArtIdentity? TryGetCardArtIdentity(
        string? path,
        IReadOnlySet<string>? knownCardGroups = null,
        IReadOnlySet<string>? knownPoolGroups = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var category = TryGetCardArtPathLayout(path, knownCardGroups, knownPoolGroups)?.Category ?? string.Empty;
        var fileName = path[(path.LastIndexOf('/') + 1)..];
        var extensionIndex = fileName.LastIndexOf('.');
        var rawStem = extensionIndex >= 0 ? fileName[..extensionIndex] : fileName;
        var typeSeparator = rawStem.LastIndexOf('.');
        if (typeSeparator >= 0)
        {
            rawStem = rawStem[(typeSeparator + 1)..];
        }

        foreach (var suffix in new[]
                 {
                     "_card_art", "-card-art", " card art", "card_art", "cardart"
                 })
        {
            if (rawStem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                rawStem = rawStem[..^suffix.Length];
                break;
            }
        }

        var stem = NormalizeCardToken(rawStem);
        return new CardArtIdentity(category, stem);
    }

    private static CardArtPathLayout? TryGetCardArtPathLayout(
        string path,
        IReadOnlySet<string>? knownCardGroups,
        IReadOnlySet<string>? knownPoolGroups = null)
    {
        var root = CardArtPathRegex().Match(path);
        var fileSeparator = path.LastIndexOf('/');
        if (!root.Success || fileSeparator < root.Index + root.Length)
        {
            return null;
        }

        var directories = path[(root.Index + root.Length)..fileSeparator]
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (directories.Length == 0)
        {
            return null;
        }

        // Prioritize an actual card pool segment (built-in or known pool) over incidental
        // wrapper folders like "default" or "variant", then fall back to knownCardGroups.
        var groupIndex = Array.FindIndex(directories, directory =>
            BuiltInCardPoolCategories.Contains(directory) ||
            (knownPoolGroups != null && knownPoolGroups.Contains(directory)));
        if (groupIndex < 0 && knownCardGroups is { Count: > 0 })
        {
            groupIndex = Array.FindIndex(directories, knownCardGroups.Contains);
        }
        if (groupIndex < 0)
        {
            groupIndex = 0;
        }

        var category = directories[groupIndex].ToLowerInvariant();
        var variant = string.Join('/', directories.Where((_, index) => index != groupIndex));
        return new CardArtPathLayout(category, variant);
    }

    private static bool CardStemsMatch(string candidate, string expected) =>
        candidate.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
        candidate.Equals(expected + "ancient", StringComparison.OrdinalIgnoreCase) ||
        candidate.Equals(expected + "normal", StringComparison.OrdinalIgnoreCase) ||
        candidate.Equals(expected + "portrait", StringComparison.OrdinalIgnoreCase) ||
        candidate.Equals(expected + "art", StringComparison.OrdinalIgnoreCase) ||
        IsNumberedCardVariant(candidate, expected);

    private static bool IsNumberedCardVariant(string candidate, string expected) =>
        candidate.StartsWith(expected, StringComparison.OrdinalIgnoreCase) &&
        candidate.Length > expected.Length &&
        candidate[expected.Length..].All(char.IsDigit);

    internal static string NormalizeCardStemToken(string value) => NormalizeCardToken(value);

    private static string NormalizeCardToken(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static bool IsDirectCharacterImagePath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddPckRuntimeProviderOptions(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IReadOnlyCollection<PckResourceIndex> baselineIndexes,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownGroupIds,
        IReadOnlySet<string> knownCharacterGroupIds)
    {
        foreach (var index in indexes)
        {
            if (StatefulCardArtContract.Scan(index.Mod) is { } statefulArt)
            {
                foreach (var (groupId, assets) in statefulArt.CharacterAssets(index))
                {
                    if (!knownCharacterGroupIds.Contains(groupId)) continue;
                    if (!groups.TryGetValue(groupId, out var group))
                        groups[groupId] = group = new SkinGroup(groupId, DisplayName(groupId));
                    group.Options.RemoveAll(option => option.EffectiveProviderId == index.Mod.Id);
                    group.Options.Add(new SkinOption(index.Mod.Id, index.Mod.Name, assets, ProviderId: index.Mod.Id));
                }
                continue;
            }
            var enabledGroupIds = ReadEnabledRuntimeGroupIds(index.Mod);
            var frameworkContracts = FrameworkSkinContractScanner.Scan(
                    index.Mod.RootPath,
                    index.Mod.ResourceNamespaceId)
                .Where(contract => FrameworkContractClosureOrLog(index, baselineIndexes, contract, index.Mod))
                .ToArray();
            var frameworkTargetIds = frameworkContracts
                .Select(contract => contract.TargetGroupId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var contract in frameworkContracts)
            {
                if (!knownGroupIds.Contains(contract.TargetGroupId))
                {
                    continue;
                }

                if (!groups.TryGetValue(contract.TargetGroupId, out var frameworkGroup))
                {
                    frameworkGroup = new SkinGroup(
                        contract.TargetGroupId,
                        DisplayName(contract.TargetGroupId));
                    groups.Add(contract.TargetGroupId, frameworkGroup);
                }

                var mappedAssets = new Dictionary<string, ResourceAsset>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var resource in contract.CharacterResources)
                {
                    var canonicalPath = GetFrameworkCharacterCanonicalPath(
                        resource.Key,
                        contract.TargetGroupId);
                    var asset = index.Assets.GetValueOrDefault(resource.Value) ??
                                index.TryBuildAsset(resource.Value);
                    if (canonicalPath != null && asset != null)
                    {
                        mappedAssets[canonicalPath] = asset;
                    }
                }

                // Remove a coarse Mod-level option for this same character. Framework contracts
                // are deliberately split by SkinData registration, so retaining the aggregate
                // option would mix the resources of two skins from one DLL.
                frameworkGroup.Options.RemoveAll(option =>
                    option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
                var frameworkOptionId = ProviderInstanceIdentityPolicy.ScopeOptionId(
                    index.Mod.ResourceNamespaceId,
                    index.Mod.Id,
                    contract.OptionId);
                var existingFrameworkIndex = frameworkGroup.Options.FindIndex(option =>
                    option.Id.Equals(frameworkOptionId, StringComparison.OrdinalIgnoreCase));
                var frameworkOption = new SkinOption(
                    frameworkOptionId,
                    DistinguishDuplicateProviderOptionName(
                        index.Mod,
                        contract.DisplayName),
                    mappedAssets,
                    IsRuntimeProvider: true,
                    ProviderId: index.Mod.Id,
                    FrameworkContract: contract);
                if (existingFrameworkIndex >= 0)
                {
                    frameworkGroup.Options[existingFrameworkIndex] = frameworkOption;
                }
                else
                {
                    frameworkGroup.Options.Add(frameworkOption);
                }
            }

            var managedCharacterReplacements = ManagedCharacterAssetReplacementScanner.Scan(
                index.Mod.RootPath,
                index.Mod.ResourceNamespaceId);
            var managedRuntimeMappings = managedCharacterReplacements
                .SelectMany(replacement => replacement.CanonicalPathsByProviderPath.Select(pair =>
                    new KeyValuePair<string, RuntimeProviderAsset>(
                        pair.Key,
                        new RuntimeProviderAsset(
                            new GroupIdentity(
                                replacement.TargetGroupId,
                                DisplayName(replacement.TargetGroupId)),
                            pair.Value))))
                .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    pairs => pairs.Key,
                    pairs => pairs.Last().Value,
                    StringComparer.OrdinalIgnoreCase);
            var managedDependencyPaths = CollectManagedCharacterDependencyPaths(
                index,
                managedRuntimeMappings.Keys);
            var frameworkDependencyPaths = CollectManagedCharacterDependencyPaths(
                index,
                frameworkContracts.SelectMany(contract => contract.ResourcePaths));
            var declarativeDependencyPaths = managedDependencyPaths
                .Concat(frameworkDependencyPaths)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var indexedAssets = index.Assets.Values.ToArray();
            // The lightweight PCK index eagerly registers canonical game animation/scene paths,
            // but a DLL provider may keep its routed scene below any private top-level folder.
            // Discover direct resources by their game-facing structure before building options;
            // this keeps arbitrary provider namespaces working without indexing every project file.
            var privateRuntimeAssets = index.Archive.Paths
                // Exported Godot projects commonly ship only `scene.tscn.remap` plus the
                // `.godot/exported/*.scn` payload. Normalize the remap source so private scenes
                // remain discoverable even when the source `.tscn` itself is absent from the PCK.
                // The same pass includes raw images mentioned by the managed replacement
                // scanner.  These are often private avatar/icon paths without a .import file;
                // they cannot be recognized from their filename alone, but the scanner has
                // already proved that the provider routes them to a character asset.
                .Where(path => path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                               path.EndsWith(".tscn.remap", StringComparison.OrdinalIgnoreCase) ||
                               IsDirectCharacterImagePath(path) ||
                               index.Mod.ResourceNamespaceId.Equals("FoolJesterSkin", StringComparison.OrdinalIgnoreCase) &&
                               path.EndsWith(".png.import", StringComparison.OrdinalIgnoreCase))
                .Select(path => path.EndsWith(".tscn.remap", StringComparison.OrdinalIgnoreCase)
                    ? path[..^6]
                    : path.EndsWith(".png.import", StringComparison.OrdinalIgnoreCase) ? path[..^7] : path)
                .Where(path =>
                    managedRuntimeMappings.ContainsKey(NormalizeTakeoverPath(path)) ||
                    TryGetRuntimeProviderAsset(index.Mod.ResourceNamespaceId, path) != null)
                .Select(index.TryBuildAsset)
                .Where(asset => asset != null)
                .Cast<ResourceAsset>()
                .ToArray();
            var runtimeAssets = indexedAssets
                .Concat(privateRuntimeAssets)
                .DistinctBy(asset => asset.SourcePath, StringComparer.OrdinalIgnoreCase)
                .Select(asset => (
                    Asset: asset,
                    Mapping: managedRuntimeMappings.TryGetValue(asset.SourcePath, out var managedMapping)
                        ? managedMapping
                        : declarativeDependencyPaths.Contains(asset.SourcePath)
                            ? null
                            : TryGetRuntimeProviderAsset(
                                index.Mod.ResourceNamespaceId,
                                asset.SourcePath)))
                .Where(pair => pair.Mapping != null)
                .Select(pair => (pair.Asset, Mapping: pair.Mapping!))
                .ToArray();

            // Framework registrations often name every private resource after the skin instead
            // of the replaced character. Remove the resulting phantom character option after the
            // explicit registration has routed those resources to the real character group.
            var managedTargetIds = managedCharacterReplacements
                .Select(replacement => replacement.TargetGroupId)
                .Concat(frameworkTargetIds)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Canonical/private resource mapping must honor the same character ownership
            // evidence as the initial PCK pass. Otherwise an unrelated portrait rejected there
            // gets re-added here as a full runtime skin. Include explicit registrations and
            // mapped model roots so genuine private/DLL skins still establish ownership.
            var anchoredCharacterGroupIds = index.Assets.Keys
                .Concat(runtimeAssets.Select(pair => pair.Mapping.CanonicalPath))
                .Select(path => TryGetCharacterVisualAnchorGroup(path, knownCharacterGroupIds))
                .Where(identity => identity != null)
                .Select(identity => identity!.Id)
                .Concat(managedTargetIds.Where(knownCharacterGroupIds.Contains))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var eligibleCharacterGroupIds = CharacterGroupEvidencePolicy.ResolveEligibleGroups(
                runtimeAssets.Select(pair => pair.Mapping.Identity.Id)
                    .Concat(managedTargetIds)
                    .Concat(groups.Values
                        .Where(group => group.Options.Any(option =>
                            option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase)))
                        .Select(group => group.Id))
                    .Where(knownCharacterGroupIds.Contains),
                anchoredCharacterGroupIds);
            foreach (var sourceGroup in groups.Values
                         .Where(group => !managedTargetIds.Contains(group.Id))
                         .ToArray())
            {
                sourceGroup.Options.RemoveAll(option =>
                    option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase) &&
                    option.Assets.Count > 0 &&
                    ((knownCharacterGroupIds.Contains(sourceGroup.Id) &&
                      !eligibleCharacterGroupIds.Contains(sourceGroup.Id)) ||
                     option.Assets.Values.Any(asset =>
                         declarativeDependencyPaths.Contains(asset.SourcePath))));
                if (sourceGroup.Options.Count == 0)
                {
                    groups.Remove(sourceGroup.Id);
                }
            }

            var identities = runtimeAssets
                .Select(pair => pair.Mapping.Identity)
                .Where(identity =>
                    knownGroupIds.Contains(identity.Id) &&
                    (!knownCharacterGroupIds.Contains(identity.Id) ||
                     eligibleCharacterGroupIds.Contains(identity.Id)) &&
                    !frameworkTargetIds.Contains(identity.Id) &&
                    (enabledGroupIds == null ||
                     enabledGroupIds.Contains(identity.Id) ||
                     managedTargetIds.Contains(identity.Id)))
                .DistinctBy(identity => identity.Id)
                .ToArray();
            foreach (var identity in identities)
            {
                if (!groups.TryGetValue(identity.Id, out var group))
                {
                    group = new SkinGroup(identity.Id, identity.DisplayName);
                    groups.Add(identity.Id, group);
                }

                var mappedAssets = runtimeAssets
                    .Where(pair => pair.Mapping.Identity.Id.Equals(identity.Id, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(pair => pair.Mapping.CanonicalPath, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        pairs => pairs.Key,
                        pairs => pairs.Last().Asset,
                        StringComparer.OrdinalIgnoreCase);
                var existingIndex = group.Options.FindIndex(option =>
                    option.Id.Equals(index.Mod.Id, StringComparison.OrdinalIgnoreCase));
                if (existingIndex >= 0)
                {
                    var existing = group.Options[existingIndex];
                    var mergedAssets = new Dictionary<string, ResourceAsset>(
                        existing.Assets, StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in mappedAssets)
                    {
                        mergedAssets[pair.Key] = pair.Value;
                    }

                    group.Options[existingIndex] = existing with
                    {
                        Assets = mergedAssets,
                        IsRuntimeProvider = true,
                        IsCharacterIconOnly = CharacterGroupEvidencePolicy.IsIconOnlySupplement(
                            existing.IsCharacterIconOnly &&
                            mappedAssets.Keys.All(IsCharacterIconSourcePath),
                            PresentsCharacterAtRuntime(index.Mod))
                    };
                    continue;
                }

                group.Options.Add(new SkinOption(
                    index.Mod.Id,
                    index.Mod.Name,
                    mappedAssets,
                    IsRuntimeProvider: true,
                    IsCharacterIconOnly: CharacterGroupEvidencePolicy.IsIconOnlySupplement(
                        knownCharacterGroupIds.Contains(identity.Id) &&
                        mappedAssets.Keys.All(IsCharacterIconSourcePath),
                        PresentsCharacterAtRuntime(index.Mod))));
            }
        }
    }

    /// <summary>
    /// 随从皮肤常常被作者放在提供者自己的私有目录里（`&lt;命名空间&gt;/animation/&lt;随从&gt;/&lt;随从&gt;.tscn`），
    /// 再靠 DLL 把随从场景路由过去。这种布局完全不覆盖游戏规范路径，因此随从分组里永远不会出现
    /// 这个包的选项——玩家看到的就是"检测不到"。
    ///
    /// 这里按"目录名等于随从 id、且场景文件名也等于随从 id"认出这类私有随从场景，为它注册一个
    /// 随从分组的独立选项：文本场景的情况下用规范路径作为键（让覆盖包把随从场景换成它），提供者
    /// 自己的文件一律保留原路径（场景内部引用的贴图/帧表仍然解析得到）。只作用于随从分组，
    /// 普通角色分组不受影响。
    /// </summary>
    private static void AddPrivateCompanionVisualOptions(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IDictionary<string, SkinGroup> groups,
        IReadOnlySet<string> knownGroupIds)
    {
        foreach (var (_, companionId) in CompanionGroups)
        {
            if (!knownGroupIds.Contains(companionId))
            {
                continue;
            }

            foreach (var index in indexes)
            {
                if (groups.TryGetValue(companionId, out var existing) &&
                    existing.Options.Any(option => option.EffectiveProviderId.Equals(
                        index.Mod.Id,
                        StringComparison.OrdinalIgnoreCase)))
                {
                    // 这个包已经通过规范路径出现在该分组里，不需要再补一份私有映射。
                    continue;
                }

                var scene = FindPrivateCompanionScene(index, companionId);
                if (scene == null)
                {
                    continue;
                }

                var folder = scene.SourcePath[..(scene.SourcePath.LastIndexOf('/') + 1)];
                var assets = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase)
                {
                    [scene.SourcePath] = scene
                };
                // 只有"真正的文本场景"才能顶替规范路径。导出包里常见的
                // `xxx.tscn.remap` → `res://.godot/exported/*.scn` 是二进制场景，根节点往往是作者
                // 自建的 Node2D；游戏按 NCreatureVisuals 实例化会直接抛 InvalidCastException，
                // 于是选完皮肤整只随从（连带主人）都消失。这类包只能由它自己的 DLL 渲染随从，
                // 本 Mod 只登记选项和私有资源，绝不改动规范场景。
                var canonicalPath = GetFrameworkCharacterCanonicalPath("CombatVisual", companionId)!;
                var isTextScene = scene.Files.Any(file =>
                    file.Path.Equals(scene.SourcePath, StringComparison.OrdinalIgnoreCase));
                if (isTextScene)
                {
                    assets[canonicalPath] = scene;
                }

                foreach (var asset in index.Assets.Values.Where(asset =>
                             asset.SourcePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
                {
                    assets[asset.SourcePath] = asset;
                }

                if (!groups.TryGetValue(companionId, out var group))
                {
                    group = new SkinGroup(companionId, DisplayName(companionId));
                    groups.Add(companionId, group);
                }

                group.Options.Add(new SkinOption(
                    index.Mod.Id,
                    index.Mod.Name,
                    assets,
                    IsRuntimeProvider: true)
                {
                    ProviderRootPath = index.Mod.RootPath
                });
                ModLog.Info(
                    $"随从皮肤 {index.Mod.Name} 的 {companionId} 资源位于私有目录 {folder}：" +
                    $"已作为该随从分组的独立选项登记（{assets.Count} 项资源）。");
            }
        }
    }

    /// <summary>
    /// 在包的私有目录里找"随从自己的场景"：父目录名与文件名都等于随从 id
    /// （`animation/osty/osty.tscn`）。同一随从目录里出现多个候选场景时不猜，宁可不登记，
    /// 以免把某个部件场景当成整只随从。
    /// </summary>
    private static ResourceAsset? FindPrivateCompanionScene(
        PckResourceIndex index,
        string companionId)
    {
        var matches = index.Assets.Values
            .Where(asset => asset.SourcePath.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
            .Where(asset =>
            {
                var nameEnd = asset.SourcePath.LastIndexOf('/');
                if (nameEnd <= "res://".Length)
                {
                    return false;
                }

                var fileName = asset.SourcePath[(nameEnd + 1)..^".tscn".Length];
                var parentEnd = asset.SourcePath.LastIndexOf('/', nameEnd - 1);
                var parent = asset.SourcePath[(parentEnd + 1)..nameEnd];
                return fileName.Equals(companionId, StringComparison.OrdinalIgnoreCase) &&
                       parent.Equals(companionId, StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    /// <summary>
    /// Keeps a framework skin contract only when every resource it names exists in the pack or in
    /// the baseline. A dropped contract is a silently missing dropdown entry — exactly the
    /// "skin is not recognized" report — so say which paths were missing.
    /// </summary>
    private static bool FrameworkContractClosureOrLog(
        PckResourceIndex index,
        IReadOnlyCollection<PckResourceIndex> baselineIndexes,
        FrameworkCharacterSkinContract contract,
        SkinModDescriptor mod)
    {
        if (FrameworkContractResourceClosureComplete(index, baselineIndexes, contract))
        {
            return true;
        }

        try
        {
            var missing = contract.ResourcePaths
                .Where(path => !ResourceExists(index, path) &&
                               !baselineIndexes.Any(baseline => ResourceExists(baseline, path)))
                .Take(4)
                .ToArray();
            ModLog.Info(
                $"未接受 {mod.Name ?? mod.Id} 的框架皮肤 {contract.SkinId}：" +
                (contract.ResourcePaths.Count == 0
                    ? "契约没有声明任何资源路径。"
                    : $"这些资源在包内与基线中都不存在：{string.Join("、", missing)}" +
                      (contract.ResourcePaths.Count > missing.Length ? " 等" : "。")));
        }
        catch
        {
            // Diagnostics only.
        }

        return false;
    }

    private static bool FrameworkContractResourceClosureComplete(
        PckResourceIndex index,
        IReadOnlyCollection<PckResourceIndex> baselineIndexes,
        FrameworkCharacterSkinContract contract) =>
        contract.ResourcePaths.Count > 0 &&
        contract.ResourcePaths.All(path =>
            ResourceExists(index, path) ||
            baselineIndexes.Any(baseline => ResourceExists(baseline, path)));

    private static bool ResourceExists(PckResourceIndex index, string path) =>
        index.Archive.Paths.Contains(path, StringComparer.OrdinalIgnoreCase) ||
        index.Archive.Paths.Contains(path + ".remap", StringComparer.OrdinalIgnoreCase) ||
        index.Archive.Paths.Contains(path + ".import", StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a character declared by a provider's own registration names a character of the
    /// running game. The evidence is the game's baseline resources, so a declaration can never
    /// invent a character group, and the check follows the same path conventions every other
    /// character asset uses.
    /// </summary>
    private static bool IsGameCharacterGroup(
        string groupId,
        IReadOnlyCollection<PckResourceIndex> baselineIndexes) =>
        !string.IsNullOrWhiteSpace(groupId) &&
        baselineIndexes.Count > 0 &&
        new[] { "CombatVisual", "CharacterSelectPortrait", "CharacterIcon" }
            .Select(propertyName => GetFrameworkCharacterCanonicalPath(propertyName, groupId))
            .OfType<string>()
            .Any(path => baselineIndexes.Any(baseline => ResourceExists(baseline, path)));

    internal static string? GetFrameworkCharacterCanonicalPath(
        string propertyName,
        string targetGroupId) => propertyName switch
        {
            "CombatVisual" => $"res://scenes/creature_visuals/{targetGroupId}.tscn",
            "MerchantVisual" => $"res://scenes/merchant/characters/{targetGroupId}_merchant.tscn",
            "RestVisual" => $"res://scenes/rest_site/characters/{targetGroupId}_rest_site.tscn",
            "CharacterSelectBg" => $"res://scenes/screens/char_select/char_select_bg_{targetGroupId}.tscn",
            "CharacterSelectPortrait" => $"res://images/packed/character_select/char_select_{targetGroupId}.png",
            "CharacterSelectTransition" => $"res://materials/transitions/{targetGroupId}_transition_mat.tres",
            "CharacterIcon" => $"res://images/ui/top_panel/character_icon_{targetGroupId}.png",
            "CharacterIconOutline" => $"res://images/ui/top_panel/character_icon_{targetGroupId}_outline.png",
            "CharacterIconScene" => $"res://scenes/ui/character_icons/{targetGroupId}_icon.tscn",
            "CharacterMapMarker" => $"res://images/packed/map/icons/map_marker_{targetGroupId}.png",
            "CardTrail" => $"res://scenes/vfx/card_trail_{targetGroupId}.tscn",
            "HandPoint" => $"res://images/ui/hands/multiplayer_hand_{targetGroupId}_point.png",
            "HandRock" => $"res://images/ui/hands/multiplayer_hand_{targetGroupId}_rock.png",
            "HandPaper" => $"res://images/ui/hands/multiplayer_hand_{targetGroupId}_paper.png",
            "HandScissors" => $"res://images/ui/hands/multiplayer_hand_{targetGroupId}_scissors.png",
            _ => null
        };

    private static IReadOnlySet<string> CollectManagedCharacterDependencyPaths(
        PckResourceIndex index,
        IEnumerable<string> roots)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<ResourceAsset>();
        foreach (var root in roots)
        {
            var asset = index.Assets.GetValueOrDefault(root) ?? index.TryBuildAsset(root);
            if (asset != null && result.Add(asset.SourcePath))
            {
                queue.Enqueue(asset);
            }
        }

        while (queue.TryDequeue(out var asset))
        {
            foreach (var file in asset.Files.Where(file => MayContainResourceReferences(file.Path)))
            {
                var text = Encoding.UTF8.GetString(file.Read());
                foreach (Match match in EmbeddedResourcePathRegex().Matches(text))
                {
                    Include(index.Assets.GetValueOrDefault(match.Value) ??
                            index.TryBuildAsset(match.Value));
                    foreach (var sibling in GetSiblingAtlasTextureAssets(index, match.Value))
                    {
                        Include(sibling);
                    }
                }
            }
        }

        return result;

        void Include(ResourceAsset? dependency)
        {
            if (dependency != null && result.Add(dependency.SourcePath))
            {
                queue.Enqueue(dependency);
            }
        }
    }

    private static HashSet<string>? ReadEnabledRuntimeGroupIds(SkinModDescriptor mod)
    {
        if (mod.RootPath == null || !Directory.Exists(mod.RootPath))
        {
            return null;
        }

        foreach (var configPath in Directory.EnumerateFiles(mod.RootPath, "*_config.cfg", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(configPath));
                var replacements = document.RootElement.EnumerateObject()
                    .FirstOrDefault(property =>
                        property.Name.Equals("template_replacements", StringComparison.OrdinalIgnoreCase));
                if (replacements.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                return replacements.Value.EnumerateObject()
                    .Where(property => property.Value.ValueKind == JsonValueKind.True)
                    .Select(property => property.Name.ToLowerInvariant())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine($"无法读取运行时皮肤配置 {configPath}: {exception.Message}");
            }
        }

        return null;
    }

    private void AddInsatiableMonsterOptions(IEnumerable<SkinModDescriptor> mods)
    {
        static string Token(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        foreach (var mod in mods.Where(mod => !mod.AffectsGameplay && mod.HasDll && mod.RootPath != null &&
                     InsatiableMonsterCompat.Matches(mod.ResourceNamespaceId)))
        {
            try
            {
                var assemblyPath = SkinPackagePaths.Resolve(mod.RootPath!, mod.ResourceNamespaceId, ".dll");
                var types = ManagedMonsterSceneScanner.ScanPortraitMonsterTypes(assemblyPath);
                if (types.Count == 0 || !Directory.Exists(Path.Combine(mod.RootPath!, "portraits-round2"))) continue;
                var targets = types.Select(Token).ToHashSet(StringComparer.Ordinal);
                if (types.Contains("DecimillipedeSegment") && SharedAnimationSiblingGroups.TryGetValue("decimillipede", out var segments))
                    targets.UnionWith(segments.Select(Token).Append("decimillipede"));
                if (types.Contains("Rocket") && types.Contains("Crusher")) targets.Add("kaisercrab");
                var known = _baselineIndexes.SelectMany(index => index.Assets.Keys)
                    .Select(TryGetPrimaryGroup).OfType<GroupIdentity>()
                    .Where(identity => targets.Contains(Token(identity.Id)))
                    .DistinctBy(identity => identity.Id, StringComparer.OrdinalIgnoreCase);
                foreach (var identity in known)
                {
                    var group = _groups.FirstOrDefault(group => group.Id == identity.Id);
                    if (group == null)
                    {
                        group = new SkinGroup(identity.Id, identity.DisplayName);
                        _groups.Add(group);
                    }
                    // These concrete cultist entries may first appear here, after the usual
                    // shared-folder merge has run. Keep the original cultist packs selectable.
                    if (identity.Id is "damp_cultist" or "calcified_cultist" &&
                        _groups.FirstOrDefault(candidate => candidate.Id == "cultists") is { } cultists)
                    {
                        foreach (var shared in cultists.Options)
                            if (group.Options.All(option => option.Id != shared.Id)) group.Options.Add(shared);
                    }
                    if (group.Options.All(option => option.Id != mod.Id))
                        group.Options.Add(new SkinOption(mod.Id, mod.Name,
                            new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
                            ProviderId: mod.Id, IsBaselinePartOverride: true));
                }
            }
            catch (Exception exception)
            {
                ModLog.Warn("怪物娘化选项扫描失败：" + exception.GetBaseException().Message);
            }
        }
    }

    private void AddImageRuntimeProviderOptions(IEnumerable<SkinModDescriptor> mods)
    {
        foreach (var mod in mods.Where(mod => !mod.AffectsGameplay && mod.RootPath != null))
        {
            var imagesByGroup = DiscoverRuntimeAncientImages(mod)
                .GroupBy(image => image.GroupId, StringComparer.OrdinalIgnoreCase);
            foreach (var groupImages in imagesByGroup)
            {
                var images = AncientRuntimeImagePolicy.OrderGroupImages(
                    groupImages,
                    image => image.Name,
                    image => image.RelativePath,
                    image => image.PixelArea);
                for (var index = 0; index < images.Count; index++)
                {
                    var image = images[index];
                    // Keep the original provider ID for the preferred/only image so selections
                    // written by older SkinChanger builds remain valid. Additional images receive
                    // path-qualified IDs, allowing any number of variants in the same provider.
                    var optionId = index == 0
                        ? mod.Id
                        : $"{mod.Id}:image:{image.RelativePath.ToLowerInvariant()}";
                    var optionName = AncientRuntimeImagePolicy.BuildOptionDisplayName(
                        mod.Name,
                        image,
                        images,
                        candidate => candidate.Name,
                        candidate => candidate.RelativePath);
                    AddRuntimeProviderOption(
                        image.GroupId,
                        optionId,
                        optionName,
                        image.Path,
                        mod.Id);
                }
            }
        }
    }

    private static IReadOnlyList<RuntimeAncientImage> DiscoverRuntimeAncientImages(SkinModDescriptor mod)
    {
        if (mod.RootPath == null || !Directory.Exists(mod.RootPath))
        {
            return [];
        }

        try
        {
            var rootPath = System.IO.Path.GetFullPath(mod.RootPath);
            var rootWriteTimeUtc = Directory.GetLastWriteTimeUtc(rootPath);
            lock (RuntimeAncientImageCacheSync)
            {
                if (RuntimeAncientImageCache.TryGetValue(rootPath, out var cached) &&
                    cached.RootWriteTimeUtc == rootWriteTimeUtc)
                {
                    return cached.Images;
                }
            }

            var images = new List<RuntimeAncientImage>();
            foreach (var path in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
            {
                var extension = System.IO.Path.GetExtension(path);
                if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (IsSpineAtlasTexture(path))
                {
                    continue;
                }

                var relativePath = System.IO.Path.GetRelativePath(rootPath, path)
                    .Replace('\\', '/');
                var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                var groupId = segments
                    .Reverse()
                    .Skip(1)
                    .FirstOrDefault(segment => KnownAncientIds.Contains(segment));
                if (groupId == null && KnownAncientIds.Contains(name))
                {
                    groupId = name;
                }

                if (groupId == null || name.Equals("vanilla", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var hasDimensions = AncientRuntimeImagePolicy.TryReadImageHeaderSize(
                    path,
                    out var width,
                    out var height);
                if (!AncientRuntimeImagePolicy.IsEligibleIllustrationSize(
                        width,
                        height,
                        hasDimensions))
                {
                    continue;
                }

                images.Add(new RuntimeAncientImage(
                    groupId.ToLowerInvariant(),
                    path,
                    relativePath,
                    name,
                    width,
                    height));
            }

            var discovered = images
                .DistinctBy(image => image.Path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            lock (RuntimeAncientImageCacheSync)
            {
                RuntimeAncientImageCache[rootPath] = new RuntimeAncientImageCacheEntry(
                    rootWriteTimeUtc,
                    discovered);
            }

            return discovered;
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"无法扫描外置先古图库 {mod.Id}: {exception.Message}");
            return [];
        }
    }

    private static bool IsSpineAtlasTexture(string imagePath)
    {
        var stemPath = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(imagePath) ?? string.Empty,
            System.IO.Path.GetFileNameWithoutExtension(imagePath));
        if (!File.Exists(stemPath + ".atlas"))
        {
            return false;
        }

        return new[] { ".spjson", ".skel", ".json" }
            .Any(extension => File.Exists(stemPath + extension));
    }

    private static string DistinguishDuplicateProviderOptionName(
        SkinModDescriptor mod,
        string optionName)
    {
        if (mod.Id.Equals(mod.ResourceNamespaceId, StringComparison.OrdinalIgnoreCase))
        {
            return optionName;
        }

        var rankMarker = mod.Name.LastIndexOf(" · ", StringComparison.Ordinal);
        var suffix = rankMarker >= 0
            ? mod.Name[rankMarker..]
            : " · " + mod.Name;
        return optionName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? optionName
            : optionName + suffix;
    }

    private void AddRuntimeProviderOption(
        string groupId,
        string optionId,
        string optionName,
        string runtimeImagePath,
        string providerId)
    {
        var group = _groups.FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase));
        if (group == null)
        {
            group = new SkinGroup(groupId, DisplayName(groupId));
            _groups.Add(group);
        }

        var existingIndex = group.Options.FindIndex(option =>
            option.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            var existing = group.Options[existingIndex];
            group.Options[existingIndex] = existing with
            {
                IsRuntimeProvider = true,
                RuntimeImagePath = runtimeImagePath,
                ProviderId = providerId
            };
            return;
        }

        group.Options.Add(new SkinOption(
            optionId,
            optionName,
            new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase),
            IsRuntimeProvider: true,
            RuntimeImagePath: runtimeImagePath,
            ProviderId: providerId));
    }

    private static RuntimeProviderAsset? TryGetRuntimeProviderAsset(
        string providerId,
        string sourcePath)
    {
        // The Workshop provider routes CharacterModel.CreateVisuals to this private scene.
        // Map it into the selected overlay before filtering the provider's original prefix.
        var canonicalPath = providerId.Equals("NecrobinderSkinMod", StringComparison.OrdinalIgnoreCase) &&
                            sourcePath.Equals("res://NecrobinderSkinMod/necrobinder_skin.tscn", StringComparison.OrdinalIgnoreCase)
            ? "res://scenes/creature_visuals/necrobinder.tscn"
            : CanonicalizeRuntimeProviderPath(providerId, sourcePath);
        var isFoolJester = providerId.Equals("FoolJesterSkin", StringComparison.OrdinalIgnoreCase);
        if (isFoolJester)
        {
            canonicalPath = sourcePath.ToLowerInvariant() switch
            {
                "res://jester_dd2/scenes/combat_jester.tscn" => "res://scenes/creature_visuals/fool.tscn",
                "res://jester_dd2/scenes/char_select_bg_jester.tscn" => "res://scenes/screens/char_select/char_select_bg_fool.tscn",
                "res://jester_dd2/images/charui/char_select_char_name.png" => "res://images/packed/character_select/char_select_fool.png",
                "res://jester_dd2/images/charui/char_select_char_name_locked.png" => "res://images/packed/character_select/char_select_fool_locked.png",
                "res://jester_dd2/images/charui/character_icon_char_name.png" => "res://images/ui/top_panel/character_icon_fool.png",
                "res://jester_dd2/images/charui/map_marker_char_name.png" => "res://images/packed/map/icons/map_marker_fool.png",
                _ => canonicalPath
            };
        }

        var identity = TryGetRuntimeProviderGroup(isFoolJester ? canonicalPath : sourcePath) ??
                       TryGetPrimaryGroup(canonicalPath) ??
                       TryGetCharacterSelectIconGroup(canonicalPath) ??
                       TryGetCharacterUiTextureGroup(canonicalPath) ??
                       TryGetCharacterMapMarkerGroup(canonicalPath) ??
                       TryGetCharacterIconSceneGroup(canonicalPath) ??
                       TryGetCharacterSupplementGroup(canonicalPath);
        // Every route into a group obeys the same anchor rule, including this runtime pass.
        if (identity == null || !IsGroupAnchorResource(canonicalPath, identity))
        {
            return null;
        }

        return new RuntimeProviderAsset(identity, canonicalPath);
    }

    private static string CanonicalizeRuntimeProviderPath(string providerId, string sourcePath)
    {
        if (sourcePath.StartsWith("res://custom/", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeRuntimeProviderCanonicalPath("res://" + sourcePath[13..]);
        }

        // 通用支持 res://<ModId>/<游戏原资源相对路径>。不匹配提供者自己的
        // 顶层目录时保持原路径，避免把普通资源目录误当成游戏入口。
        if (!IsProviderNamespacePath(sourcePath, NormalizeResourceToken(providerId)))
        {
            return NormalizeRuntimeProviderCanonicalPath(sourcePath);
        }

        var relative = sourcePath[6..];
        var separator = relative.IndexOf('/');
        return separator < 0
            ? sourcePath
            : NormalizeRuntimeProviderCanonicalPath("res://" + relative[(separator + 1)..]);
    }

    private static string NormalizeRuntimeProviderCanonicalPath(string path)
    {
        // Some providers keep a complete character-select scene in an arbitrary private
        // directory (for example res://<ModId>/animations/char_select/) and route to it from
        // a Harmony property patch. The file name is still the stable game-facing contract, so
        // recognize it independently of the provider's folder layout.
        var characterSelectMatch = AnyCharacterSelectSceneRegex().Match(path);
        if (characterSelectMatch.Success)
        {
            return "res://scenes/screens/char_select/char_select_bg_" +
                   characterSelectMatch.Groups[1].Value + ".tscn";
        }

        const string creatureTemplatePrefix = "res://scenes/creature_visuals/templates/";
        const string creatureTemplateSuffix = "_template.tscn";
        if (TryMapCharacterTemplatePath(
                path,
                creatureTemplatePrefix,
                creatureTemplateSuffix,
                "res://scenes/creature_visuals/",
                ".tscn",
                out var creaturePath))
        {
            return creaturePath;
        }

        const string merchantTemplatePrefix = "res://scenes/merchant/characters/templates/";
        const string merchantTemplateSuffix = "_merchant_template.tscn";
        if (TryMapCharacterTemplatePath(
                path,
                merchantTemplatePrefix,
                merchantTemplateSuffix,
                "res://scenes/merchant/characters/",
                "_merchant.tscn",
                out var merchantPath))
        {
            return merchantPath;
        }

        const string restTemplatePrefix = "res://scenes/rest_site/characters/templates/";
        const string restTemplateSuffix = "_rest_site_template.tscn";
        if (TryMapCharacterTemplatePath(
                path,
                restTemplatePrefix,
                restTemplateSuffix,
                "res://scenes/rest_site/characters/",
                "_rest_site.tscn",
                out var restPath))
        {
            return restPath;
        }

        const string privateCharacterSelectPrefix = "res://scenes/character_select/";
        const string shortCharacterSelectPrefix = "res://scenes/char_select/";
        const string gameCharacterSelectPrefix = "res://scenes/screens/char_select/";
        if (path.StartsWith(privateCharacterSelectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return gameCharacterSelectPrefix + path[privateCharacterSelectPrefix.Length..];
        }

        return path.StartsWith(shortCharacterSelectPrefix, StringComparison.OrdinalIgnoreCase)
            ? gameCharacterSelectPrefix + path[shortCharacterSelectPrefix.Length..]
            : path;
    }

    private static bool TryMapCharacterTemplatePath(
        string path,
        string templatePrefix,
        string templateSuffix,
        string canonicalPrefix,
        string canonicalSuffix,
        out string canonicalPath)
    {
        canonicalPath = string.Empty;
        if (!path.StartsWith(templatePrefix, StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(templateSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var characterId = path[templatePrefix.Length..^templateSuffix.Length];
        if (string.IsNullOrWhiteSpace(characterId) || characterId.Contains('/'))
        {
            return false;
        }

        canonicalPath = canonicalPrefix + characterId + canonicalSuffix;
        return true;
    }

    private static GroupIdentity? TryGetCharacterSupplementGroup(string sourcePath)
    {
        foreach (var regex in new[] { CharacterIconTemplateRegex(), MultiplayerHandRegex() })
        {
            var match = regex.Match(sourcePath);
            if (match.Success)
            {
                var id = match.Groups[1].Value.ToLowerInvariant();
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        return null;
    }

    private static string MapAssetFilePath(string targetSourcePath, string assetSourcePath, string filePath)
    {
        if (targetSourcePath.Equals(assetSourcePath, StringComparison.OrdinalIgnoreCase))
        {
            return filePath;
        }

        if (filePath.Equals(assetSourcePath, StringComparison.OrdinalIgnoreCase))
        {
            return targetSourcePath;
        }

        foreach (var suffix in new[] { ".import", ".remap" })
        {
            if (filePath.Equals(assetSourcePath + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return targetSourcePath + suffix;
            }
        }

        return filePath;
    }

    private void SortGroupsAndOptions()
    {
        foreach (var group in _groups)
        {
            group.Options.Sort((left, right) =>
                string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        _groups.Sort((left, right) =>
        {
            var order = GroupSortOrder(left.Id).CompareTo(GroupSortOrder(right.Id));
            return order != 0
                ? order
                : string.Compare(left.DisplayName, right.DisplayName, StringComparison.CurrentCultureIgnoreCase);
        });
    }

    private static void MergeCharacterSelectIconPacks(
        IReadOnlyCollection<PckResourceIndex> indexes,
        IReadOnlyDictionary<string, SkinGroup> groups)
    {
        foreach (var index in indexes)
        {
            var hasPrimaryAppearance = index.Assets.Keys.Any(path => TryGetPrimaryGroup(path) != null);
            if (hasPrimaryAppearance)
            {
                continue;
            }

            var iconGroups = index.Assets.Values
                .Select(asset => (Asset: asset, Group: TryGetCharacterSelectIconGroup(asset.SourcePath)))
                .Where(pair => pair.Group != null)
                .GroupBy(pair => pair.Group!.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var iconGroup in iconGroups)
            {
                if (!groups.TryGetValue(iconGroup.Key, out var group))
                {
                    continue;
                }

                var iconAssets = iconGroup.ToDictionary(
                    pair => pair.Asset.SourcePath,
                    pair => pair.Asset,
                    StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < group.Options.Count; i++)
                {
                    var option = group.Options[i];
                    var mergedAssets = new Dictionary<string, ResourceAsset>(option.Assets, StringComparer.OrdinalIgnoreCase);
                    foreach (var iconAsset in iconAssets)
                    {
                        mergedAssets.TryAdd(iconAsset.Key, iconAsset.Value);
                    }

                    group.Options[i] = option with { Assets = mergedAssets };
                }
            }
        }
    }

    private static bool TryBuildCompositionOption(
        SkinGroup group,
        CharacterSkinComposition composition,
        bool session,
        out SkinOption option)
    {
        option = null!;
        var rawOptions = group.Options
            .Where(candidate => !candidate.IsComposition)
            .ToDictionary(candidate => candidate.Id, StringComparer.OrdinalIgnoreCase);
        var sources = rawOptions.ToDictionary(
            pair => pair.Key,
            pair => new CharacterSkinCompositionSource<ResourceAsset>(
                pair.Key,
                pair.Value.IsRuntimeProvider,
                pair.Value.Assets),
            StringComparer.OrdinalIgnoreCase);
        var resolved = CharacterSkinCompositionPolicy.ResolveAssets(
            composition.SourceOptionIds,
            sources,
            NormalizeTakeoverPath);
        if (resolved.SourceOptionIds.Count == 0)
        {
            return false;
        }

        var dynamicSource = resolved.DynamicSourceId == null
            ? null
            : rawOptions[resolved.DynamicSourceId];
        option = new SkinOption(
            composition.Id,
            composition.Name,
            resolved.Assets,
            IsRuntimeProvider: dynamicSource?.IsRuntimeProvider == true,
            IsDirectCharacterRuntimeProvider: dynamicSource?.IsDirectCharacterRuntimeProvider == true,
            RuntimeImagePath: dynamicSource?.RuntimeImagePath,
            ManagedMonsterScene: dynamicSource?.ManagedMonsterScene,
            RuntimeMonsterVisualMode: dynamicSource?.RuntimeMonsterVisualMode,
            ProviderId: dynamicSource?.EffectiveProviderId,
            IsManagedMonsterRuntimeProfile: dynamicSource?.IsManagedMonsterRuntimeProfile == true,
            FrameworkContract: dynamicSource?.FrameworkContract,
            IsCharacterIconOnly: false)
        {
            CompositionSourceOptionIds = resolved.SourceOptionIds,
            CompositionSourceProviderIds = resolved.SourceOptionIds
                .Select(sourceId => rawOptions[sourceId].EffectiveProviderId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            IsSessionComposition = session,
            ManualCharacterVariant = dynamicSource?.ManualCharacterVariant
        };
        return true;
    }

    private static GroupIdentity? TryGetDefinedBaselineGroup(string sourcePath)
    {
        var characterDependency = CharacterPathRegex().Match(sourcePath);
        if (characterDependency.Success &&
            !sourcePath.StartsWith(
                "res://animations/characters/",
                StringComparison.OrdinalIgnoreCase))
        {
            // character_select, merchant and rest_site contain many helper animation folders
            // (for example liveevent or a provider's numeric Spine name). They may be assigned to
            // a character already proved elsewhere, but cannot define a character by themselves.
            return null;
        }

        return TryGetPrimaryGroup(sourcePath);
    }

    private static GroupIdentity? TryGetPrimaryGroup(string sourcePath)
    {
        // Character portraits and selection/map icons live under images/ rather than the
        // animation/scene directories. They still belong to the same character group and must
        // be accepted by the online-safe resource filter; otherwise remote players fall back to
        // the base avatar even though the provider supplied a valid canonical icon binding.
        foreach (var characterAssetRegex in new[]
                 {
                     CharacterSelectIconRegex(),
                     CharacterUiTextureRegex(),
                     CharacterIconSceneRegex(),
                     CharacterMapMarkerRegex()
                 })
        {
            var asset = characterAssetRegex.Match(sourcePath);
            if (asset.Success)
            {
                return new GroupIdentity(
                    asset.Groups[1].Value.ToLowerInvariant(),
                    DisplayName(asset.Groups[1].Value));
            }
        }

        var character = CharacterPathRegex().Match(sourcePath);
        if (character.Success)
        {
            var id = character.Groups[1].Value.ToLowerInvariant();
            foreach (var suffix in new[] { "_rest_site", "_merchant", "_character_select" })
            {
                if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    id = id[..^suffix.Length];
                    break;
                }
            }

            return new GroupIdentity(id, DisplayName(id));
        }

        var monster = MonsterPathRegex().Match(sourcePath);
        if (monster.Success)
        {
            var id = monster.Groups[1].Value.ToLowerInvariant();
            return new GroupIdentity(id, DisplayName(id));
        }

        // The merchant is a room presentation rather than a CreatureModel.  Cosmetic packs
        // therefore replace its room/background skeletons and shop scenes instead of a creature
        // scene. Keep those resources in one selectable runtime bundle; playable-character
        // merchant scenes are matched separately below and remain owned by their character.
        if (FakeMerchantAppearancePathRegex().IsMatch(NormalizeTakeoverPath(sourcePath)))
        {
            // The reverse merchant is both an event NPC and a no-HP creature. Keep all of its
            // presentation resources in the same group so a skin can be selected from Other
            // Compendium and from the event creature without splitting the provider's bundle.
            return new GroupIdentity("fake_merchant_monster", DisplayName("fake_merchant_monster"));
        }

        if (MerchantAppearancePathRegex().IsMatch(NormalizeTakeoverPath(sourcePath)))
        {
            return new GroupIdentity("merchant", DisplayName("merchant"));
        }

        foreach (var sceneRegex in new[]
                 {
                     CreatureVisualSceneRegex(),
                     CharacterSelectSceneRegex(),
                     MerchantCharacterSceneRegex(),
                     RestSiteCharacterSceneRegex()
                 })
        {
            var scene = sceneRegex.Match(sourcePath);
            if (!scene.Success)
            {
                continue;
            }

            var id = scene.Groups[1].Value.ToLowerInvariant();
            return new GroupIdentity(id, DisplayName(id));
        }

        var ancientScene = AncientBackgroundSceneRegex().Match(sourcePath);
        if (ancientScene.Success)
        {
            var id = ancientScene.Groups[1].Value.ToLowerInvariant();
            return new GroupIdentity(id, DisplayName(id));
        }

        var ancientAnimation = AncientBackgroundAnimationRegex().Match(sourcePath);
        if (ancientAnimation.Success)
        {
            var id = ancientAnimation.Groups[1].Value.ToLowerInvariant();
            if (id.EndsWith("_room", StringComparison.OrdinalIgnoreCase))
            {
                id = id[..^5];
            }

            if (KnownAncientIds.Contains(id))
            {
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        // Some data-only Ancient skins replace the game's static placeholder directly instead
        // of supplying a scene or animation directory. These are ordinary canonical resources
        // and should be isolated/selected like every other PCK-backed skin.
        var ancientStaticImage = AncientStaticImageRegex().Match(NormalizeTakeoverPath(sourcePath));
        if (ancientStaticImage.Success)
        {
            var id = ancientStaticImage.Groups["id"].Value.ToLowerInvariant();
            if (id.EndsWith("_placeholder", StringComparison.OrdinalIgnoreCase))
            {
                id = id[..^12];
            }

            if (KnownAncientIds.Contains(id))
            {
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        // 有些代码型先古皮肤不提供替换场景，而是在运行时把完整画布图层
        // 叠到原场景的占位图上。按通用的 <先古 ID>_character 等资源约定
        // 归组，随后由本 Mod 自己完成图层合成，无需执行提供者 DLL。
        var ancientLayer = AncientLayerImageRegex().Match(NormalizeTakeoverPath(sourcePath));
        if (ancientLayer.Success)
        {
            var id = ancientLayer.Groups["id"].Value.ToLowerInvariant();
            if (KnownAncientIds.Contains(id))
            {
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        // 商人 NPC 不纳入本 Mod 的管理范围（无切换界面，其呈现依赖提供者
        // 自身的代码补丁）。不识别 merchant 分组后，纯商人 Mod 不会被当作
        // 皮肤提供者，走游戏原加载器，表现与未安装本 Mod 时一致。
        return null;
    }

    private static GroupIdentity? TryGetUnambiguousCharacterGroup(string sourcePath)
    {
        var character = CharacterPathRegex().Match(sourcePath);
        if (character.Success)
        {
            var id = character.Groups[1].Value.ToLowerInvariant();
            foreach (var suffix in new[] { "_rest_site", "_merchant", "_character_select" })
            {
                if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    id = id[..^suffix.Length];
                    break;
                }
            }

            return new GroupIdentity(id, DisplayName(id));
        }

        foreach (var sceneRegex in new[]
                 {
                     CharacterSelectSceneRegex(),
                     MerchantCharacterSceneRegex(),
                     RestSiteCharacterSceneRegex()
                 })
        {
            var scene = sceneRegex.Match(sourcePath);
            if (scene.Success)
            {
                var id = scene.Groups[1].Value.ToLowerInvariant();
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        return null;
    }

    private static GroupIdentity? TryGetCharacterVisualAnchorGroup(
        string sourcePath,
        IReadOnlySet<string> knownCharacterGroupIds)
    {
        var direct = TryGetUnambiguousCharacterGroup(sourcePath);
        if (direct != null && knownCharacterGroupIds.Contains(direct.Id))
        {
            return direct;
        }

        var creatureScene = CreatureVisualSceneRegex().Match(sourcePath);
        if (!creatureScene.Success)
        {
            return null;
        }

        var id = creatureScene.Groups[1].Value.ToLowerInvariant();
        return knownCharacterGroupIds.Contains(id)
            ? new GroupIdentity(id, DisplayName(id))
            : null;
    }

    private static GroupIdentity? TryGetCharacterSelectIconGroup(string sourcePath)
    {
        var icon = CharacterSelectIconRegex().Match(sourcePath);
        if (!icon.Success)
        {
            return null;
        }

        var id = icon.Groups[1].Value.ToLowerInvariant();
        return new GroupIdentity(id, DisplayName(id));
    }

    private static GroupIdentity? TryGetCharacterUiTextureGroup(string sourcePath)
    {
        var match = CharacterUiTextureRegex().Match(sourcePath);
        if (!match.Success)
        {
            return null;
        }

        var id = match.Groups[1].Value.ToLowerInvariant();
        return new GroupIdentity(id, DisplayName(id));
    }

    private static GroupIdentity? TryGetCharacterIconSceneGroup(string sourcePath)
    {
        var match = CharacterIconSceneRegex().Match(sourcePath);
        if (!match.Success)
        {
            return null;
        }

        var id = match.Groups[1].Value.ToLowerInvariant();
        return new GroupIdentity(id, DisplayName(id));
    }

    private static GroupIdentity? TryGetCharacterMapMarkerGroup(string sourcePath)
    {
        var match = CharacterMapMarkerRegex().Match(sourcePath);
        if (!match.Success)
        {
            return null;
        }

        var id = match.Groups[1].Value.ToLowerInvariant();
        return new GroupIdentity(id, DisplayName(id));
    }

    private static GroupIdentity? TryGetAncientIconGroup(string sourcePath)
    {
        foreach (var regex in new[] { AncientMapIconRegex(), AncientRunHistoryIconRegex() })
        {
            var match = regex.Match(sourcePath);
            if (!match.Success)
            {
                continue;
            }

            var id = match.Groups[1].Value.ToLowerInvariant();
            if (KnownAncientIds.Contains(id))
            {
                return new GroupIdentity(id, DisplayName(id));
            }
        }

        return null;
    }

    private static GroupIdentity? TryGetRuntimeProviderGroup(string sourcePath)
    {
        foreach (var regex in new[]
                 {
                     AnyCharacterSelectSceneRegex(),
                     RuntimeCharacterSelectSceneRegex(),
                     RuntimeCharacterSelectIconRegex(),
                     RuntimeCreatureTemplateRegex(),
                     RuntimeMerchantTemplateRegex(),
                     RuntimeRestSiteTemplateRegex(),
                     RuntimeCharacterIconTemplateRegex()
                 })
        {
            var match = regex.Match(sourcePath);
            if (!match.Success)
            {
                continue;
            }

            var id = match.Groups[1].Value.ToLowerInvariant();
            return new GroupIdentity(id, DisplayName(id));
        }

        return null;
    }

    private static bool ContainsGroupToken(string path, string groupId)
    {
        return Regex.IsMatch(path, $"(?:^|[/_.-]){Regex.Escape(groupId)}(?:[/_.-]|$)", RegexOptions.IgnoreCase);
    }

    private static bool IsAnimationRemap(string path)
    {
        return path.StartsWith("res://animations/", StringComparison.OrdinalIgnoreCase) &&
               (path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase));
    }

    private static ResourceFile? FindDirectFile(ResourceAsset? asset, string sourcePath) =>
        asset?.Files.FirstOrDefault(file =>
            NormalizeTakeoverPath(file.Path).Equals(sourcePath, StringComparison.OrdinalIgnoreCase) ||
            NormalizeTakeoverPath(file.Path).Equals(asset.SourcePath, StringComparison.OrdinalIgnoreCase));

    private static ResourceFile? FindRemapFile(ResourceAsset? asset, string sourcePath) =>
        asset?.Files.FirstOrDefault(file =>
            NormalizeTakeoverPath(file.Path).Equals(sourcePath + ".import", StringComparison.OrdinalIgnoreCase) ||
            NormalizeTakeoverPath(file.Path).Equals(sourcePath + ".remap", StringComparison.OrdinalIgnoreCase) ||
            NormalizeTakeoverPath(file.Path).Equals(asset.SourcePath + ".import", StringComparison.OrdinalIgnoreCase) ||
            NormalizeTakeoverPath(file.Path).Equals(asset.SourcePath + ".remap", StringComparison.OrdinalIgnoreCase));

    private static ResourceFile[] GetImportedPayloadFiles(ResourceAsset asset, string sourcePath) =>
        asset.Files.Where(file =>
                !file.Path.Equals(sourcePath, StringComparison.OrdinalIgnoreCase) &&
                !file.Path.Equals(sourcePath + ".import", StringComparison.OrdinalIgnoreCase) &&
                !file.Path.Equals(sourcePath + ".remap", StringComparison.OrdinalIgnoreCase) &&
                IsImportedPayloadPath(file.Path))
            .ToArray();

    private static bool IsImportedPayloadPath(string path) =>
        path.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".spskel", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".ctex", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("res://.godot/exported/", StringComparison.OrdinalIgnoreCase) &&
        (path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".res", StringComparison.OrdinalIgnoreCase));

    // 临时性能优化：BuildOverlay 每次全量重建要过几万个资源路径，而 NormalizeTakeoverPath 是个
    // 纯函数（只做一次正则匹配），却被每个路径调用多次。缓存后字符串不再重复跑正则，
    // 全量重建的「选中项覆盖」从 ~2 s 降到毫秒级（路径集合有限，缓存自然收敛）。
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string>
        NormalizedTakeoverPathCache = new(StringComparer.Ordinal);
    private const int NormalizedTakeoverPathCacheLimit = 200_000;

    internal static string NormalizeTakeoverPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        if (NormalizedTakeoverPathCache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var match = WaifuAssetsPathRegex().Match(path);
        var normalized = match.Success ? "res://" + match.Groups[1].Value : path;
        if (NormalizedTakeoverPathCache.Count < NormalizedTakeoverPathCacheLimit)
        {
            NormalizedTakeoverPathCache[path] = normalized;
        }

        return normalized;
    }

    private static ResourceFile? MatchImportedFile(string targetPath, IReadOnlyList<ResourceFile> files)
    {
        var exact = files.FirstOrDefault(file => file.Path.Equals(targetPath, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            return exact;
        }

        if (ImportedTexturePathPolicy.SourceKey(targetPath) is { } sourceKey)
        {
            // A format-neutral export is preferable when the baseline uses another GPU format.
            var generic = files.FirstOrDefault(file => file.Path.Equals(sourceKey + ".ctex", StringComparison.OrdinalIgnoreCase));
            if (generic != null) return generic;
            if (targetPath.EndsWith(".s3tc.ctex", StringComparison.OrdinalIgnoreCase))
                return files.FirstOrDefault(file => file.Path.Equals(sourceKey + ".bptc.ctex", StringComparison.OrdinalIgnoreCase));
            if (targetPath.EndsWith(".bptc.ctex", StringComparison.OrdinalIgnoreCase))
                return files.FirstOrDefault(file => file.Path.Equals(sourceKey + ".s3tc.ctex", StringComparison.OrdinalIgnoreCase));
            return null;
        }

        var suffix = targetPath.EndsWith(".spatlas", StringComparison.OrdinalIgnoreCase) ? ".spatlas"
            : targetPath.EndsWith(".spskel", StringComparison.OrdinalIgnoreCase) ? ".spskel"
            : targetPath.EndsWith(".ctex", StringComparison.OrdinalIgnoreCase) ? ".ctex"
            : System.IO.Path.GetExtension(targetPath);
        var matches = files.Where(file => file.Path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static byte[] RewriteTextResource(
        byte[] bytes,
        IReadOnlyDictionary<string, string> replacements,
        IReadOnlyDictionary<string, string>? extraReplacements,
        bool stripUids = true)
    {
        var text = Encoding.UTF8.GetString(bytes);
        // 按 key 长度降序替换，避免短 key 是长 key 前缀时破坏后者；
        // 同时要求 key 后紧跟路径终止符，防止 ".gd" 误伤 ".gdc" 这类前缀引用。
        foreach (var replacement in replacements
                     .Concat(extraReplacements ?? new Dictionary<string, string>())
                     .OrderByDescending(pair => pair.Key.Length))
        {
            text = Regex.Replace(
                text,
                Regex.Escape(replacement.Key) + "(?=[\\x00\\\"'\\s,\\]\\[]|$)",
                replacement.Value.Replace("$", "$$"),
                RegexOptions.IgnoreCase);
        }

        if (stripUids)
        {
            text = UidLineRegex().Replace(text, string.Empty);
            text = UidAttributeRegex().Replace(text, string.Empty);
        }

        return Encoding.UTF8.GetBytes(text);
    }

    private static int GroupSortOrder(string id) => id switch
    {
        "ironclad" => 0,
        "silent" => 1,
        "regent" => 2,
        "necrobinder" => 3,
        "defect" => 4,
        "watcher" => 5,
        "colorless" => 6,
        "ancients" => 7,
        "misc" => 8,
        "neow" => 9,
        "merchant" => 10,
        _ => 100
    };

    private static string DisplayName(string id) => id switch
    {
        "ironclad" => "铁甲战士",
        "silent" => "静默猎手",
        "regent" => "储君",
        "necrobinder" => "亡灵契约师",
        "defect" => "故障机器人",
        "watcher" => "观者",
        "colorless" => "无色",
        "ancients" => "先古",
        "misc" => "其他",
        "neow" => "涅奥",
        "merchant" => "商人",
        "fake_merchant_monster" => "商人？？？",
        "byrdpip" => "异鸟宝宝",
        "cultists" => "邪教徒",
        _ => id.Replace('_', ' ').Trim().CapitalizeWords()
    };

    internal static readonly HashSet<string> KnownAncientIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "darv",
        "neow",
        "nonupeipe",
        "orobas",
        "pael",
        "tanx",
        "tezcatara",
        "vakuu"
    };

    // The game keeps some creatures' whole visual family in ONE shared animation directory
    // while the monster model ids stay per-variant: both cultists load the merged skeleton
    // animations/monsters/cultists, the decimillipede elite and its three segments share
    // animations/monsters/decimillipede, the boss crab loads kaiser_crab, and the four bowlbug
    // forms share bowlbug. Providers that follow the game's real layout therefore land in the
    // shared directory group; these variant model ids must still resolve to that group or the
    // bestiary shows no skin switch at all and the skins can never apply.
    internal static readonly IReadOnlyDictionary<string, string[]> SharedAnimationModelIds =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["cultists"] = ["calcified_cultist", "damp_cultist"],
            ["decimillipede"] =
            [
                "decimillipede_elite",
                "decimillipede_segment_back",
                "decimillipede_segment_front",
                "decimillipede_segment_middle"
            ],
            ["kaiser_crab"] = ["kaiser_crab_boss", "rocket", "crusher"],
            ["bowlbug"] = ["bowlbug_egg", "bowlbug_nectar", "bowlbug_rock", "bowlbug_silk"]
        };

    // The shared-directory group above owns the real artwork. The per-model groups that the
    // game also exposes (decimillipede_segment_*, rocket/crusher, bowlbug_*) are placeholder
    // creature scenes; selecting the shared group must also update those sibling groups or the
    // bestiary keeps showing the old segments/placeholder after a skin change.
    internal static readonly IReadOnlyDictionary<string, string[]> SharedAnimationSiblingGroups =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["decimillipede"] =
            [
                "decimillipede_segment_front",
                "decimillipede_segment_middle",
                "decimillipede_segment_back"
            ],
            ["kaiser_crab"] =
            [
                "kaiser_crab_boss",
                "kaiser_crab_boss_setup",
                "rocket",
                "crusher"
            ],
            ["bowlbug"] = ["bowlbug_egg", "bowlbug_nectar", "bowlbug_rock", "bowlbug_silk"]
        };

    // These exact groups are per-model placeholder scenes generated from the shared artwork
    // directory. They must yield to the canonical shared group; an unrelated same-name group
    // (for example a provider that really ships a damp_cultist directory) must still win.
    internal static readonly HashSet<string> SharedAnimationPlaceholderGroups =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "decimillipede_segment_front",
            "decimillipede_segment_middle",
            "decimillipede_segment_back",
            "kaiser_crab_boss",
            "kaiser_crab_boss_setup",
            "rocket",
            "crusher",
            "bowlbug_egg",
            "bowlbug_nectar",
            "bowlbug_rock",
            "bowlbug_silk"
        };

    [GeneratedRegex("^res://animations/(?:characters|character_select|merchant|rest_site)/([^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterPathRegex();

    [GeneratedRegex("(?:^|/)card_portraits/([^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex CardPortraitGroupRegex();

    [GeneratedRegex("/(?:card_portraits|[^/]*card[^/]*\\.sprites|cards?|card_art|cardart)/", RegexOptions.IgnoreCase)]
    private static partial Regex CardArtPathRegex();

    [GeneratedRegex("^res://animations/monsters/([^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex MonsterPathRegex();

    [GeneratedRegex(
        "^(?:res://animations/backgrounds/(?:blitz_)?merchant_room/|" +
        "res://animations/customs/merchant/|" +
        "res://animations/customs/merchant2cute_ii/blitz_merchant/|" +
        "res://scenes/rooms/(?:(?:blitz_)?merchant_button|(?:blitz_|standard_)?merchant_room)\\.tscn$|" +
        "res://scenes/merchant/(?!characters/)[^/]+\\.tscn$)",
        RegexOptions.IgnoreCase)]
    private static partial Regex MerchantAppearancePathRegex();

    [GeneratedRegex(
        "^(?:res://animations/backgrounds/fake_merchant_room/(?:top|hand)/.*|" +
        "res://scenes/backgrounds/fake_merchant_event_encounter/.*|" +
        "res://scenes/events/custom/fake_merchant(?:_button|_inventory)?\\.tscn)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex FakeMerchantAppearancePathRegex();

    // The hand is one part of the merchant room, not the merchant appearance itself.
    [GeneratedRegex(
        "^res://animations/backgrounds/(?:fake_)?merchant_room/hand/",
        RegexOptions.IgnoreCase)]
    private static partial Regex MerchantHandPartPathRegex();

    [GeneratedRegex("^res://scenes/creature_visuals/([^/.]+)\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex CreatureVisualSceneRegex();

    [GeneratedRegex("^res://scenes/screens/char_select/char_select_bg_([^/.]+)\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterSelectSceneRegex();

    [GeneratedRegex("(?:^|/)char_select_bg_([^/.]+)\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex AnyCharacterSelectSceneRegex();

    [GeneratedRegex("^res://scenes/merchant/characters/([^/.]+)_merchant\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex MerchantCharacterSceneRegex();

    [GeneratedRegex("^res://scenes/rest_site/characters/([^/.]+)_rest_site\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RestSiteCharacterSceneRegex();

    [GeneratedRegex("^res://scenes/events/background_scenes/([^/.]+)\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex AncientBackgroundSceneRegex();

    [GeneratedRegex("^res://animations/backgrounds/([^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex AncientBackgroundAnimationRegex();

    [GeneratedRegex(
        "^res://images/ancients/(?<id>.+?)_(?<kind>character|character_sleeping|character_mask|background_cover)\\.(?:png|webp|jpe?g|svg)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex AncientLayerImageRegex();

    [GeneratedRegex(
        "^res://images/(?:ancients/)?(?<id>[^/.]+?)(?:_placeholder)?\\.(?:png|webp|jpe?g|svg)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex AncientStaticImageRegex();

    [GeneratedRegex("^res://images/packed/character_select/char_select_([^/.]+?)(?:_locked)?\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterSelectIconRegex();

    [GeneratedRegex("^res://images/ui/top_panel/character_icon_([^/.]+?)(?:_outline)?\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterUiTextureRegex();

    [GeneratedRegex(
        "^res://images/atlases/card_atlas(?:_\\d+)?\\.(?:png|tpsheet)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex SharedGameCardAtlasRegex();

    [GeneratedRegex(
        "^res://images/atlases/relic(?:_outline)?_atlas\\.sprites/[^/]+\\.tres$",
        RegexOptions.IgnoreCase)]
    private static partial Regex RelicAtlasSpriteRegex();

    [GeneratedRegex(
        "^res://images/atlases/relic(?:_outline)?_atlas\\.png$",
        RegexOptions.IgnoreCase)]
    private static partial Regex RelicAtlasTextureRegex();

    [GeneratedRegex(
        "^res://images/relics/[^/]+\\.png$",
        RegexOptions.IgnoreCase)]
    private static partial Regex RelicBigIconRegex();

    [GeneratedRegex(
        "^res://images/timeline/epoch_portraits/(?:placeholder/)?(?<id>[^/.]+)\\.png$",
        RegexOptions.IgnoreCase)]
    private static partial Regex EpochPortraitRegex();

    [GeneratedRegex(
        "^res://images/atlases/epoch_atlas(?:_beta)?\\.(?:png|tpsheet)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex EpochAtlasRegex();

    [GeneratedRegex(
        "(?m)^\\s*(?<property>region|margin)\\s*=\\s*Rect2\\(\\s*(?<x>-?[0-9.]+)\\s*,\\s*(?<y>-?[0-9.]+)\\s*,\\s*(?<width>-?[0-9.]+)\\s*,\\s*(?<height>-?[0-9.]+)\\s*\\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex AtlasTextureRectRegex();

    [GeneratedRegex("(?m)^\\s*filter_clip\\s*=\\s*true\\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AtlasTextureFilterClipRegex();

    [GeneratedRegex("^res://scenes/ui/character_icons/([^/.]+?)_icon\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterIconSceneRegex();

    [GeneratedRegex("^res://images/packed/map/icons/map_marker_([^/.]+)\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterMapMarkerRegex();

    [GeneratedRegex("^res://images/packed/map/ancients/ancient_node_([^/.]+?)(?:_outline)?\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex AncientMapIconRegex();

    [GeneratedRegex("^res://images/ui/run_history/([^/.]+?)(?:_outline)?\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex AncientRunHistoryIconRegex();

    [GeneratedRegex("^res://custom/scenes/screens/char_select/char_select_bg_([^/.]+)\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeCharacterSelectSceneRegex();

    [GeneratedRegex("^res://custom/images/packed/character_select/char_select_([^/.]+?)(?:_locked)?\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeCharacterSelectIconRegex();

    [GeneratedRegex("^res://scenes/creature_visuals/templates/([^/.]+?)_template\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeCreatureTemplateRegex();

    [GeneratedRegex("^res://scenes/merchant/characters/templates/([^/.]+?)_merchant_template\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeMerchantTemplateRegex();

    [GeneratedRegex("^res://scenes/rest_site/characters/templates/([^/.]+?)_rest_site_template\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeRestSiteTemplateRegex();

    [GeneratedRegex("^res://custom/scenes/ui/character_icons/([^/.]+?)_icon\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeCharacterIconTemplateRegex();

    [GeneratedRegex("^res://scenes/ui/character_icons/templates/([^/.]+?)_icon\\.tscn$", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterIconTemplateRegex();

    [GeneratedRegex("^res://images/ui/hands/multiplayer_hand_([^/.]+?)_(?:paper|point|rock|scissors)\\.(?:png|tres)$", RegexOptions.IgnoreCase)]
    private static partial Regex MultiplayerHandRegex();

    [GeneratedRegex("^res://waifu_assets/[^/]+/(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WaifuAssetsPathRegex();

    [GeneratedRegex("^res://waifu_assets/(?<owner>[^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex WaifuAssetsOwnerRegex();

    [GeneratedRegex("\"(res://[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex ResourcePathRegex();

    // 路径字符类**不能**把空格当终止符：工坊里常见 `catimage/猫召唤 2/猫召唤 2_00000.png`
    // 这种目录名带空格的资源，排除空格会让依赖闭包整段漏掉（midori_black 因此丢了 24 帧）。
    // 终止判断仍保留空格，保证 `res://a.png 中文备注` 这类文本只匹配到路径本身。
    [GeneratedRegex(
        "res://[^\\x00\\\"'\\r\\n\\t\\]\\[(){}<>]+?\\.(?:spatlas|spskel|ctex|tscn|tres|cs|gdc|gd|gdshader|glb|scn|res|png|webp|jpe?g|svg|skel|atlas|json|ogg|wav|mp3)(?=[\\x00\\\"'\\r\\n\\t \\]\\[(){}<>]|$)",
        RegexOptions.IgnoreCase)]
    private static partial Regex EmbeddedResourcePathRegex();

    [GeneratedRegex("^uid=\"uid://[^\"]+\"\\r?\\n", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex UidLineRegex();

    [GeneratedRegex("\\s+uid=\"uid://[^\"]+\"", RegexOptions.IgnoreCase)]
    private static partial Regex UidAttributeRegex();

    private sealed record GroupIdentity(string Id, string DisplayName);
    private sealed record RuntimeProviderAsset(GroupIdentity Identity, string CanonicalPath);
    private sealed record CardArtPathLayout(string Category, string Variant);
    internal readonly record struct CardArtIdentity(string Category, string Stem);
    internal readonly record struct CardMatchIdentity(
        string PoolGroupId,
        string TypeStem,
        CardArtIdentity Portrait,
        bool HasForeignPortrait);
    private readonly record struct PreparedCard(CardCatalogEntry Entry, CardMatchIdentity? Identity);
    private readonly record struct PreparedCardAsset(string Path, ResourceAsset Asset, CardArtIdentity? Identity);
    private readonly record struct PreparedStemCard(CardCatalogEntry Card, string TypeStem, string? PortraitStem);
    private sealed record CardStemResolutionContext(int Count, PreparedStemCard[] Entries, IReadOnlySet<string> KnownPoolGroups);
    private sealed record CardArtVariant(string Key, ResourceAsset[] Assets, HashSet<string> Stems);
    private sealed record RuntimeResource(
        string SourcePath,
        ResourceFile? DirectFile,
        ResourceFile? RemapFile,
        IReadOnlyList<ResourceFile> PayloadFiles);
}

internal sealed record SkinModDescriptor(
    string Id,
    string Name,
    string? PckPath,
    bool AffectsGameplay,
    string? RootPath = null,
    bool HasDll = false,
    string? ManifestId = null)
{
    public IReadOnlyList<string>? Dependencies { get; init; }
    public string ResourceNamespaceId => ManifestId ?? Id;
}

internal sealed record SkinProviderProbe(
    string Id,
    string? RootPath,
    int VisualGroupCount,
    int CardAssetCount,
    int CardPresentationCount,
    int RuntimeImageCount,
    int ManagedScriptCount,
    bool HasInteractiveScenes,
    string? ManifestId = null,
    bool HasResourceBackedCosmetics = false,
    int PackResourceCount = 0,
    int ServedResourceCount = 0,
    IReadOnlyList<string>? ServedGroupIds = null,
    IReadOnlyList<string>? ServedSourcePaths = null,
    int BaselinePartGroupCount = 0,
    IReadOnlyList<string>? BaselinePartGroupIds = null)
{
    public string ResourceNamespaceId => ManifestId ?? Id;

    /// <summary>
    /// The package presents no group of its own but overrides parts of groups the game already
    /// ships. It is a style/UI package rather than a skin: it keeps loading through the game's own
    /// loader, and only those parts are selectable here.
    /// </summary>
    public bool IsBaselinePartTakeover => VisualGroupCount == 0 && BaselinePartGroupCount > 0;
}

internal sealed record AncientLayeredImagePaths(
    string Character,
    string? BackgroundCover,
    string? Mask,
    string? SleepingCharacter);

internal sealed record RuntimeAncientImage(
    string GroupId,
    string Path,
    string RelativePath,
    string Name,
    int Width = 0,
    int Height = 0)
{
    public long PixelArea => Width > 0 && Height > 0 ? (long)Width * Height : 0L;
}

internal sealed record RuntimeAncientImageCacheEntry(
    DateTime RootWriteTimeUtc,
    IReadOnlyList<RuntimeAncientImage> Images);

internal sealed record ManagedScriptCountCacheEntry(
    long Length,
    DateTime LastWriteTimeUtc,
    int Count);

internal sealed record CharacterVisualPatchCacheEntry(
    long Length,
    DateTime LastWriteTimeUtc,
    bool ReplacesCharacterVisuals,
    bool DrawsPickableCharacterThroughLifecycle);

internal sealed record BackgroundPackCandidate(
    string ProviderId,
    string DisplayName,
    IReadOnlyList<BackgroundPackShell> Shells);

internal sealed record BackgroundPackShell(
    string Title,
    string ShellPath,
    IReadOnlyList<string> LayerPaths);

internal sealed class SkinGroup(string id, string displayName)
{
    public string Id { get; } = id;
    public string DisplayName { get; } = displayName;
    public List<SkinOption> Options { get; } = [];
}

internal sealed record SkinOption(
    string Id,
    string Name,
    IReadOnlyDictionary<string, ResourceAsset> Assets,
    bool IsRuntimeProvider = false,
    bool IsDirectCharacterRuntimeProvider = false,
    string? RuntimeImagePath = null,
    ResourceAsset? ManagedMonsterScene = null,
    RuntimeMonsterVisualMode? RuntimeMonsterVisualMode = null,
    string? ProviderId = null,
    bool IsManagedMonsterRuntimeProfile = false,
    FrameworkCharacterSkinContract? FrameworkContract = null,
    bool IsCharacterIconOnly = false,
    bool IsBaselinePartOverride = false)
{
    public string EffectiveProviderId =>
        ProviderId ?? RuntimeMonsterVisualMode?.ProviderId ?? Id;

    public IReadOnlyList<string> CompositionSourceOptionIds { get; init; } = [];

    public IReadOnlyList<string> CompositionSourceProviderIds { get; init; } = [];

    public bool IsSessionComposition { get; init; }

    public ManualCharacterVariant? ManualCharacterVariant { get; init; }

    public bool IsComposition => CompositionSourceOptionIds.Count > 0;

    /// <summary>
    /// The package folder an option's provider ships in. A part takeover needs it at runtime to
    /// recognize the package's own art and its own patches for that group.
    /// </summary>
    public string? ProviderRootPath { get; init; }
    public bool UsesPrivateMerchantRoomCallback { get; init; }
    public bool IsMerchantVariantFallback { get; init; }
    public bool IsTextOnly { get; init; }
}

internal sealed record RuntimeMonsterVisualMode(
    string ProviderId,
    string AssemblyPath,
    string ServiceTypeName,
    string EnumTypeName,
    string SetterName,
    string ModeName,
    string DisplayName)
{
    public IReadOnlyList<string> ResourcePaths { get; init; } = [];
}

internal sealed class CardSkinGroup(string id, string displayName)
{
    public string Id { get; } = id;
    public string DisplayName { get; } = displayName;
    public List<CardSkinOption> Options { get; } = [];
}

internal sealed record CardSkinOption(
    string Id,
    string Name,
    IReadOnlyDictionary<string, string> NormalPortraits,
    IReadOnlyDictionary<string, AncientCardPortrait> AncientPortraits,
    IReadOnlyDictionary<string, ResourceAsset>? PckAssets = null,
    string? ProviderRootPath = null,
    string? ProviderId = null,
    IReadOnlyDictionary<string, CardPresentationDefinition>? Presentations = null)
{
    public StatefulCardArtContract? StatefulArt { get; init; }
    public IReadOnlyDictionary<string, CardSurfaceDefinition> CardSurfaces { get; init; } =
        new Dictionary<string, CardSurfaceDefinition>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, ResourceAsset> Assets { get; init; } =
        PckAssets ?? new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, CardPresentationDefinition> CardPresentations { get; init; } =
        Presentations ?? new Dictionary<string, CardPresentationDefinition>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> CardNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string? ExternalSignatureRawId { get; init; }
    public string? ExternalSignaturePackageId { get; init; }
    public IReadOnlyDictionary<string, string> ExternalSignatureModelNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public bool IsExternalSignaturePackage =>
        !string.IsNullOrWhiteSpace(ExternalSignaturePackageId) &&
        string.IsNullOrWhiteSpace(ExternalSignatureRawId);
    public bool IsExternalSignature =>
        !string.IsNullOrWhiteSpace(ExternalSignatureRawId) ||
        !string.IsNullOrWhiteSpace(ExternalSignaturePackageId);

    public string GetNameForCard(string cardType) => CardNames.GetValueOrDefault(cardType) ?? Name;

    public CardSkinOption Merge(CardSkinOption other)
    {
        var normal = new Dictionary<string, string>(NormalPortraits, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.NormalPortraits)
        {
            normal[pair.Key] = pair.Value;
        }

        var ancient = new Dictionary<string, AncientCardPortrait>(AncientPortraits, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.AncientPortraits)
        {
            ancient[pair.Key] = pair.Value;
        }

        var assets = new Dictionary<string, ResourceAsset>(Assets, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.Assets)
        {
            assets[pair.Key] = pair.Value;
        }
        var presentations = new Dictionary<string, CardPresentationDefinition>(
            CardPresentations,
            StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.CardPresentations)
        {
            presentations[pair.Key] = pair.Value;
        }
        var names = new Dictionary<string, string>(CardNames, StringComparer.OrdinalIgnoreCase);
        var externalModelNames = new Dictionary<string, string>(
            ExternalSignatureModelNames,
            StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.ExternalSignatureModelNames)
        {
            externalModelNames[pair.Key] = pair.Value;
        }

        var surfaces = new Dictionary<string, CardSurfaceDefinition>(CardSurfaces, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in other.CardSurfaces) surfaces[pair.Key] = pair.Value;
        foreach (var pair in other.CardNames)
        {
            names[pair.Key] = pair.Value;
        }

        return this with
        {
            NormalPortraits = normal,
            AncientPortraits = ancient,
            Assets = assets,
            CardPresentations = presentations,
            CardNames = names,
            ExternalSignatureRawId = ExternalSignatureRawId ?? other.ExternalSignatureRawId,
            ExternalSignaturePackageId = ExternalSignaturePackageId ?? other.ExternalSignaturePackageId,
            ExternalSignatureModelNames = externalModelNames,
            CardSurfaces = surfaces,
            ProviderRootPath = ProviderRootPath ?? other.ProviderRootPath,
            ProviderId = ProviderId ?? other.ProviderId,
            StatefulArt = StatefulArt ?? other.StatefulArt
        };
    }

    public string? GetPortraitPath(string cardType, bool useAncientStyle)
    {
        if (AncientPortraits.TryGetValue(cardType, out var ancient))
        {
            var path = useAncientStyle ? ancient.AncientPortrait : ancient.NormalPortrait;
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path;
            }
        }

        return NormalPortraits.GetValueOrDefault(cardType);
    }
}

internal sealed record CardCatalogEntry(
    string TypeName,
    string PortraitPath,
    string PoolGroupId,
    string CatalogGroupId,
    string FilterGroupId)
{
    public bool IsCharacterPool { get; init; }
    public bool IsGameCard { get; init; }
    public string? ModelId { get; init; }
}

internal sealed record AncientCardPortrait(string? NormalPortrait, string? AncientPortrait);

internal sealed record ExportedCardPortraits(
    IReadOnlyDictionary<string, string> Normal,
    IReadOnlyDictionary<string, AncientCardPortrait> Ancient,
    IReadOnlyList<ExportedCardPortraitMode> Modes);

internal sealed record ExportedCardPortraitMode(
    string IdSuffix,
    string NameMarker,
    IReadOnlyDictionary<string, string> Portraits,
    bool UseAncientLayout);

internal sealed record CardPresentationDefinition(
    bool UseAncientLayout = false,
    string? Frame = null,
    string? FrameMaterial = null,
    string? BannerTexture = null,
    string? BannerMaterial = null,
    string? PortraitBorder = null,
    string? PortraitBorderMaterial = null,
    string? AncientTextBackground = null,
    string? TextBackgroundMaterial = null,
    string? EnergyIcon = null,
    string? Highlight = null,
    string? HighlightMaterial = null,
    bool? FrameVisible = null,
    bool? BannerVisible = null,
    bool? TextBackgroundVisible = null,
    bool? PortraitBorderVisible = null,
    bool? EnergyIconVisible = null,
    bool? HighlightVisible = null,
    bool? TypePlaqueVisible = null,
    bool? TypeLabelVisible = null,
    bool? DescriptionVisible = null,
    bool? InfectionOverlayVisible = null,
    bool UseFullFrameArt = false,
    bool UseExpandedPortraitLayout = false,
    string? FrameOverlay = null,
    bool? PortraitVisible = null,
    float? FrameOverlayOffsetTop = null,
    float? FrameOverlayOffsetBottom = null,
    float? FrameOverlayOffsetLeft = null,
    float? FrameOverlayOffsetRight = null,
    float? FrameOverlayScaleX = null,
    float? FrameOverlayScaleY = null,
    bool? BuiltInOverlayVisible = null)
{
    public IEnumerable<string> ResourcePaths => new[]
        {
            Frame,
            FrameMaterial,
            BannerTexture,
            BannerMaterial,
            PortraitBorder,
            PortraitBorderMaterial,
            AncientTextBackground,
            TextBackgroundMaterial,
            EnergyIcon,
            Highlight,
            HighlightMaterial,
            FrameOverlay
        }
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Cast<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase);
}

internal sealed class CardFrameReplacementDocument
{
    public List<CardFrameReplacementEntry> Entries { get; set; } = [];
}

internal sealed class CardFrameReplacementEntry
{
    public string CardId { get; set; } = string.Empty;
    public string UiMode { get; set; } = string.Empty;
    public string? Frame { get; set; }
    public string? FrameMaterial { get; set; }
    public string? BannerTexture { get; set; }
    public string? BannerMaterial { get; set; }
    public string? PortraitBorder { get; set; }
    public string? PortraitBorderMaterial { get; set; }
    public string? AncientTextBg { get; set; }
    public string? TextBackgroundMaterial { get; set; }
    public string? EnergyIcon { get; set; }
    public string? Highlight { get; set; }
    public string? HighlightMaterial { get; set; }
    public bool? FrameVisible { get; set; }
    public bool? BannerVisible { get; set; }
    public bool? TextBackgroundVisible { get; set; }
    public bool? PortraitBorderVisible { get; set; }
    public bool? EnergyIconVisible { get; set; }
    public bool? HighlightVisible { get; set; }
    public bool? TypePlaqueVisible { get; set; }
    public bool? TypeLabelVisible { get; set; }
    public bool? DescriptionVisible { get; set; }
    public bool? InfectionOverlayVisible { get; set; }
}

internal sealed class CardReplacementConfig
{
    public List<NormalCardReplacement> NormalReplacements { get; set; } = [];
    public List<AncientCardReplacement> AncientReplacements { get; set; } = [];
}

internal sealed class NormalCardReplacement
{
    public string CardType { get; set; } = string.Empty;
    public string PortraitPath { get; set; } = string.Empty;
    public string? DifferentialPortrait { get; set; }
}

internal sealed class AncientCardReplacement
{
    public string CardType { get; set; } = string.Empty;
    public string? NormalPortrait { get; set; }
    public string? AncientPortrait { get; set; }
    public string? DifferentialPortrait { get; set; }
    public string? ConfigKey { get; set; }
    public string? PathForGrouping =>
        !string.IsNullOrWhiteSpace(AncientPortrait) ? AncientPortrait : NormalPortrait;
}

internal sealed record ScopedRelicAsset(
    ResourceAsset Asset,
    string? OwnerGroupId);

internal sealed record SelectedEpochPortrait(
    string GroupId,
    string SelectionId,
    string CanonicalPortraitPath);

internal sealed record RuntimeResourceOverlay(
    IReadOnlyDictionary<string, string> ResourcePaths,
    IReadOnlyDictionary<string, byte[]> Files,
    IReadOnlyDictionary<string, string> SourceAliases,
    IReadOnlyDictionary<string, string> PayloadAliases,
    IReadOnlySet<string> CanonicalDependencyPaths,
    bool CanReuseExternalDependencies = false)
{
    internal IReadOnlyDictionary<string, CardPrivateFile>? CardFiles { get; init; }
    internal IReadOnlyList<string> LoadOrder { get; init; } = [];
    internal IReadOnlyDictionary<string, long> RootBytes { get; init; } = new Dictionary<string, long>();
    internal bool CanBindDependencies { get; init; }
    internal IReadOnlyList<string> UnboundDependencies { get; init; } = [];
    internal IReadOnlyList<string> SpinePages { get; init; } = [];
    internal IReadOnlyDictionary<string, string> RelicSpriteTextures { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

internal readonly record struct RelicTextureRect(float X, float Y, float Width, float Height);

internal sealed record BaselineRelicTextureDefinition(
    string AtlasPath,
    RelicTextureRect Region,
    RelicTextureRect Margin,
    bool FilterClip);

internal sealed record VisualResourceBinding(
    string SourcePath,
    IReadOnlyList<string> Files);

internal sealed class ResourceAsset(string sourcePath)
{
    public string SourcePath { get; } = sourcePath;
    public List<ResourceFile> Files { get; } = [];

    public void AddFile(PckArchive archive, string path)
    {
        if (Files.All(file => !file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            Files.Add(new ResourceFile(archive, path));
        }
    }

    // Card-art packs are plain JSON bundles rather than PCK archives, so their decoded
    // images have no archive behind them. They join the same asset chain as an already
    // materialised payload so every downstream consumer keeps working unchanged.
    public void AddInlineFile(string path, byte[] bytes, CardFileStamp? stamp = null)
    {
        if (Files.All(file => !file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            Files.Add(new ResourceFile(path, bytes) { InlineStamp = stamp });
        }
    }
}

internal sealed record ResourceFile
{
    private readonly PckArchive? _archive;

    public ResourceFile(PckArchive archive, string path)
    {
        _archive = archive;
        Path = path;
    }

    public ResourceFile(string path, byte[] inlineBytes)
    {
        Path = path;
        InlineBytes = inlineBytes;
    }

    public string Path { get; }

    /// <summary>
    /// Bytes carried outside any archive. Only set for inline pack payloads.
    /// </summary>
    public byte[]? InlineBytes { get; }

    /// <summary>
    /// The owning archive. Inline payloads have none, so callers that group files by
    /// archive must filter on <see cref="IsInline"/> first instead of relying on null.
    /// </summary>
    public PckArchive Archive => _archive ??
        throw new InvalidOperationException(
            $"资源 {Path} 由卡图包内联提供，没有对应的 PCK 归档。");

    public bool IsInline => InlineBytes != null;
    internal CardFileStamp? InlineStamp { get; init; }
    internal CardFileStamp? SourceStamp => _archive?.Stamp ?? InlineStamp;

    public byte[] Read() => InlineBytes ?? Archive.ReadFile(Path);

    /// <summary>
    /// Content comparison across both storage kinds. A card-art pack can supply the exact
    /// same bytes that a mounted provider PCK already exposes, so de-duplication must compare
    /// payloads rather than storage origins.
    /// </summary>
    public bool HasSameContentAs(ResourceFile other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        if (!SkinCatalog.NormalizeTakeoverPath(other.Path).Equals(
                SkinCatalog.NormalizeTakeoverPath(Path),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IsInline && other.IsInline)
        {
            return InlineBytes!.AsSpan().SequenceEqual(other.InlineBytes!);
        }

        var mine = Read();
        var theirs = other.Read();
        return mine.Length == theirs.Length &&
               System.Security.Cryptography.SHA256.HashData(mine).AsSpan()
                   .SequenceEqual(System.Security.Cryptography.SHA256.HashData(theirs));
    }

    /// <summary>
    /// Archive identity used for de-duplication and file-size comparison. Inline pack
    /// payloads share one synthetic identity because their bytes are held in memory.
    /// </summary>
    public string ArchivePath => IsInline ? InlineArchiveToken : Archive.Path;

    private const string InlineArchiveToken = "<inline-card-art-pack>";
}

internal sealed partial class PckResourceIndex : IDisposable
{
    private readonly Dictionary<string, string> _importedToSource;

    private PckResourceIndex(SkinModDescriptor mod, PckArchive archive, Dictionary<string, string> importedToSource)
    {
        Mod = mod;
        Archive = archive;
        _importedToSource = importedToSource;
    }

    public SkinModDescriptor Mod { get; }
    public PckArchive Archive { get; }
    public Dictionary<string, ResourceAsset> Assets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static PckResourceIndex Build(
        SkinModDescriptor mod,
        PckArchive archive,
        Dictionary<string, string> importedToSource,
        Func<string, bool>? remapFilter)
    {
        var index = new PckResourceIndex(mod, archive, importedToSource);
        var pendingRemaps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var remapPath in archive.Paths.Where(IsRemapPath))
        {
            if (remapFilter != null && !remapFilter(remapPath))
            {
                continue;
            }

            index.AddRemap(remapPath, pendingRemaps);
        }

        foreach (var path in archive.Paths.Where(IsDirectAnimationResource))
        {
            var sourcePath = SkinCatalog.NormalizeTakeoverPath(path);
            index.GetAsset(sourcePath).AddFile(archive, path);
        }

        Dictionary<string, string>? textureSources = null;
        foreach (var importedPath in archive.Paths.Where(IsImportedPath))
        {
            if (pendingRemaps.TryGetValue(importedPath, out var sourcePath) ||
                importedToSource.TryGetValue(importedPath, out sourcePath) ||
                (ImportedTexturePathPolicy.SourceKey(importedPath) is { } textureKey &&
                 (textureSources ??= ImportedTexturePathPolicy.UnambiguousSources(
                     importedToSource.Where(pair => !pendingRemaps.ContainsKey(pair.Key)).Concat(pendingRemaps)))
                     .TryGetValue(textureKey, out sourcePath)))
            {
                index.GetAsset(sourcePath).AddFile(archive, importedPath);
            }
        }

        // A few character providers ship their portraits/icons as raw image files without a
        // matching .import entry.  The old index only registered imported payloads, so those
        // files never reached the character option and could not be included in a multiplayer
        // safe package.  Keep this lazy and generic: only direct images that can be mapped to a
        // known character/runtime-provider group are indexed; card art and unrelated images stay
        // out of the catalog.
        foreach (var path in archive.Paths.Where(IsDirectCharacterImageResource))
        {
            var sourcePath = SkinCatalog.NormalizeTakeoverPath(path);
            if (!SkinCatalog.IsCharacterImageResourceForProvider(
                    mod.ResourceNamespaceId,
                    sourcePath))
            {
                continue;
            }

            index.GetAsset(sourcePath).AddFile(archive, path);
        }

        foreach (var (target, source) in pendingRemaps) importedToSource[target] = source;
        return index;
    }

    public ResourceAsset? TryBuildAsset(string sourcePath)
    {
        if (Assets.TryGetValue(sourcePath, out var existing))
        {
            return existing;
        }

        var normalizedSourcePath = SkinCatalog.NormalizeTakeoverPath(sourcePath);
        if (!normalizedSourcePath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase) &&
            Assets.TryGetValue(normalizedSourcePath, out existing))
        {
            return existing;
        }

        foreach (var suffix in new[] { ".import", ".remap" })
        {
            var remapPath = sourcePath + suffix;
            if (Archive.Contains(remapPath))
            {
                AddRemap(remapPath);
                return Assets.GetValueOrDefault(normalizedSourcePath);
            }
        }

        if (Archive.Contains(sourcePath))
        {
            var asset = GetAsset(normalizedSourcePath);
            asset.AddFile(Archive, sourcePath);
            return asset;
        }

        return null;
    }

    public void Dispose() => Archive.Dispose();

    private void AddRemap(string remapPath, Dictionary<string, string>? pendingRemaps = null)
    {
        var remaps = pendingRemaps ?? _importedToSource;
        var sourcePath = remapPath.EndsWith(".import", StringComparison.OrdinalIgnoreCase)
            ? remapPath[..^7]
            : remapPath[..^6];
        sourcePath = SkinCatalog.NormalizeTakeoverPath(sourcePath);
        var asset = GetAsset(sourcePath);
        asset.AddFile(Archive, remapPath);

        var text = Encoding.UTF8.GetString(Archive.ReadFile(remapPath));
        foreach (Match match in RemapTargetRegex().Matches(text))
        {
            var targetPath = match.Groups[1].Value;
            remaps[targetPath] = sourcePath;
            if (Archive.Contains(targetPath))
            {
                asset.AddFile(Archive, targetPath);
            }
        }

        // Godot 4 .import 的 [deps] dest_files 数组可能包含多个导入产物（音频/字体/3D 等），
        // 逐一登记，避免这些 payload 在覆盖包生成时丢失。
        var destFiles = DestFilesArrayRegex().Match(text);
        if (destFiles.Success)
        {
            foreach (Match pathMatch in QuotedPathRegex().Matches(destFiles.Value))
            {
                var targetPath = pathMatch.Groups[1].Value;
                remaps[targetPath] = sourcePath;
                if (Archive.Contains(targetPath))
                {
                    asset.AddFile(Archive, targetPath);
                }
            }
        }
    }

    private ResourceAsset GetAsset(string sourcePath)
    {
        if (!Assets.TryGetValue(sourcePath, out var asset))
        {
            asset = new ResourceAsset(sourcePath);
            Assets.Add(sourcePath, asset);
        }

        return asset;
    }

    private static bool IsRemapPath(string path) =>
        path.EndsWith(".import", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase);

    private static bool IsImportedPath(string path) =>
        path.StartsWith("res://.godot/imported/", StringComparison.OrdinalIgnoreCase);

    private static bool IsDirectAnimationResource(string path) =>
        (SkinCatalog.NormalizeTakeoverPath(path).StartsWith("res://animations/", StringComparison.OrdinalIgnoreCase) ||
         SkinCatalog.NormalizeTakeoverPath(path).StartsWith("res://backgrounds/", StringComparison.OrdinalIgnoreCase) ||
         SkinCatalog.NormalizeTakeoverPath(path).StartsWith("res://scenes/", StringComparison.OrdinalIgnoreCase)) &&
        (path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase));

    private static bool IsDirectCharacterImageResource(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("path(?:\\.[a-z0-9_]+)?\\s*=\\s*\"(res://[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex RemapTargetRegex();

    [GeneratedRegex("dest_files\\s*=\\s*\\[[^\\]]*\\]", RegexOptions.IgnoreCase)]
    private static partial Regex DestFilesArrayRegex();

    [GeneratedRegex("\"(res://[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex QuotedPathRegex();
}

internal static class DisplayTextExtensions
{
    public static string CapitalizeWords(this string value)
    {
        return string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
    }
}


