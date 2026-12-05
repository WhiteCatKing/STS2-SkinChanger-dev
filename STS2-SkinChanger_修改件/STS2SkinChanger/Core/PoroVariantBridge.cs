using HarmonyLib;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Pck;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace STS2SkinChanger.Core;

/// <summary>
/// 提供者自己画好的随从（魄罗/奥斯提）外观，单独做成一档可选项。
///
/// 有两件事必须守住：
///   * **只碰随从**——本体和它的预览小人绝不能被换成随从骨架（曾经把骨妹换成了魄罗）。
///   * **不跟角色皮肤绑定**——骨妹选任何皮肤，魄罗这两档都该在列表里，照样能选。
///
/// 从提供者的 PCK 找随从资源，按需挂载随从专用资源包，再实例化作者的骨骼工厂。
/// 随从判定使用游戏的「有主人 + 怪物是 Osty」结构。
/// </summary>
internal static class PoroVariantBridge
{
    internal const string OptionPrefix = "poro:";
    internal const string CombatBodyMeta = "sc_poro_combat_body";
    internal const string RestNode = "SkinChangerPoroRest";

    private const string CompanionGroupId = "osty";
    private const string FactoryRelativePath = "scripts/spine_factory.gd";
    private const string SpineFolder = "spine42";
    private const string RestAuthorPoroSavedVisible = "sts2sc_rest_author_poro_saved_visible";
    private const string RestSkinMeta = "sts2sc_rest_poro_skin";
    private const string AuthorRestPoroNode = "PoroRestSkin";

    internal readonly record struct PoroOption(string OptionId, string SkinId, string Name);
    internal readonly record struct RestSitePoroLayout(Vector2 Position, Vector2 Scale);

    private static Discovery? _discovery;
    private static SkinCatalog? _catalog;
    private static readonly Dictionary<string, GodotObject> ProviderFactories = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Discovery(string Pack, string ScriptPath, IReadOnlyList<PoroOption> Options)
    {
        internal GodotObject? Factory { get; set; }
    }

    internal static IReadOnlyList<PoroOption> Options => Resolve()?.Options ?? [];

    internal static bool IsPoroOption(string? optionId) =>
        !string.IsNullOrEmpty(optionId) &&
        optionId.StartsWith(OptionPrefix, StringComparison.OrdinalIgnoreCase);

    internal static bool TryParseOption(string? optionId, out PoroOption option)
    {
        option = default;
        if (!IsPoroOption(optionId))
        {
            return false;
        }

        foreach (var candidate in Options)
        {
            if (candidate.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase))
            {
                option = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>下拉里选中项对应的选项 id；没选过返回空串（下拉回到"游戏默认"）。</summary>
    internal static string CurrentOptionId
    {
        get
        {
            var skin = SkinService.Config.CompanionProviderVariantId;
            if (string.IsNullOrEmpty(skin))
            {
                return string.Empty;
            }

            foreach (var candidate in Options)
            {
                if (candidate.SkinId.Equals(skin, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate.OptionId;
                }
            }

            return string.Empty;
        }
    }

    /// <summary>装着的包里有没有"自己带随从"的那一类；跟角色当前选了什么皮肤无关。</summary>
    internal static bool Available => Resolve() != null;

    internal static bool AvailableFor(string companionGroupId) =>
        companionGroupId.Equals(CompanionGroupId, StringComparison.OrdinalIgnoreCase) && Available;

    /// <summary>随从视觉刚创建完：按当前选择覆盖一次。</summary>
    internal static void ApplyOnCreated(Creature creature, Node? visuals)
    {
        var individual = MultiplayerSkinSync.GetManualPetSkin(creature);
        if (visuals == null || (individual == null && !IsCompanion(creature)))
        {
            return;
        }

        var discovery = Resolve();
        var skinId = individual == null ? SkinService.Config.CompanionProviderVariantId :
            TryParseOption(individual, out var option) ? option.SkinId : null;
        if (discovery == null || string.IsNullOrEmpty(skinId))
        {
            return;
        }

        if (FindSpine(visuals) is { } spine && !spine.HasMeta(CombatBodyMeta))
        {
            ApplyTo(spine, discovery, skinId);
        }
    }

    /// <summary>游戏自己的随从结构：有主人，且怪物就是奥斯提。跟提供者是谁无关。</summary>
    private static bool IsCompanion(Creature? creature) =>
        creature?.Monster is Osty && creature.PetOwner is { } owner && LocalContext.IsMe(owner);

    /// <summary>随从的骨骼节点：先按作者用的名字找，再按能力找，最后放弃。</summary>
    private static Node2D? FindSpine(Node owner)
    {
        if (owner.GetNodeOrNull<Node2D>("Visuals") is { } named && named.HasMethod("set_skeleton_data_res"))
        {
            return named;
        }

        foreach (var node in owner.FindChildren("*", nameof(Node2D), recursive: true, owned: false))
        {
            if (node is Node2D candidate && candidate.HasMethod("set_skeleton_data_res"))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool ApplyTo(Node2D spine, Discovery discovery, string skinId)
    {
        try
        {
            using var result = GetFactory(discovery).Call("data_for", skinId);
            if (result.AsGodotObject() is not Resource data)
            {
                return false;
            }

            spine.Call("set_skeleton_data_res", data);
            // Match NativeVisuals.Create(pet: true) in the author pack. The parent still
            // handles the game's health-based scaling and the player's size adjustments.
            spine.Scale = Vector2.One * 0.45f;
            NativeCreatureEffects.HideOstyFlame(spine);
            spine.SetMeta(CombatBodyMeta, true);

            // 换骨骼后从头播待机，否则会停在旧骨架的最后一帧。
            if (spine.Call("get_animation_state").AsGodotObject() is { } state)
            {
                state.Call("set_animation", "idle_loop", true, 0);
            }

            return true;
        }
        catch (Exception exception)
        {
            ModLog.Warn($"魄罗外观切换失败：{exception.GetBaseException().Message}");
            return false;
        }
    }

    /// <summary>预览面板用：按皮肤 id 取提供者自己那套随从骨架。</summary>
    internal static bool TryLoadSkeleton(string? skinId, out Resource? skeleton, out string path)
    {
        skeleton = null;
        path = string.Empty;
        if (string.IsNullOrWhiteSpace(skinId) || Resolve() is not { } discovery)
        {
            return false;
        }

        try
        {
            using var result = GetFactory(discovery).Call("data_for", skinId);
            if (result.AsGodotObject() is not Resource data)
            {
                return false;
            }

            skeleton = data;
            path = "poro://" + skinId;
            return true;
        }
        catch (Exception exception)
        {
            ModLog.Warn($"魄罗外观：取骨架失败：{exception.GetBaseException().Message}");
            return false;
        }
    }

    /// <summary>
    /// 选人小预览「跟随角色皮肤」通用解析：当主人分组当前显示的皮肤包自带
    /// <c>scripts/spine_factory.gd</c> 与 <c>spine42/&lt;随从&gt;/</c>（无论封装在 PCK 还是散放目录）
    /// 时，解析出应展示的随从骨架 ID；仅在 <paramref name="companionAutoFollow"/> 为 true 时生效，
    /// 避免覆盖玩家手动解耦的“游戏默认”或独立随从皮肤。
    /// </summary>
    internal static bool TryResolveOwnerFollowCompanion(
        SkinCatalog? catalog,
        string ownerGroupId,
        string? ownerSelection,
        string companionGroupId,
        bool companionAutoFollow,
        out string providerId,
        out string skinId,
        out string? packPath,
        out string scriptPath,
        out IReadOnlyList<string> allCompanionSkins)
    {
        providerId = string.Empty;
        skinId = string.Empty;
        packPath = null;
        scriptPath = string.Empty;
        allCompanionSkins = [];

        if (!companionAutoFollow || catalog == null ||
            string.IsNullOrWhiteSpace(ownerGroupId) ||
            string.IsNullOrWhiteSpace(companionGroupId) ||
            string.IsNullOrWhiteSpace(ownerSelection) ||
            ownerSelection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var ownerGroup = catalog.Groups.FirstOrDefault(group =>
            group.Id.Equals(ownerGroupId, StringComparison.OrdinalIgnoreCase));
        var option = ownerGroup?.Options.FirstOrDefault(candidate =>
            !candidate.IsComposition &&
            candidate.Id.Equals(ownerSelection, StringComparison.OrdinalIgnoreCase)) ??
            ownerGroup?.Options.FirstOrDefault(candidate =>
                !candidate.IsComposition &&
                candidate.Id.Equals(ownerSelection.Split("::", 2)[0], StringComparison.OrdinalIgnoreCase));
        if (option == null)
        {
            return false;
        }

        var resolvedProvider = string.IsNullOrWhiteSpace(option.EffectiveProviderId)
            ? option.Id.Split("::", 2)[0]
            : option.EffectiveProviderId;
        if (string.IsNullOrWhiteSpace(resolvedProvider))
        {
            return false;
        }

        var resourceNamespace = resolvedProvider.Split("::", 2)[0];
        var preferredScript = $"res://{resourceNamespace}/{FactoryRelativePath}";

        // 1. Prefer PCK-archived factory + companion folders (covers Workshop and local PCK packs).
        foreach (var pack in catalog.GetProviderResourcePackPaths(resolvedProvider))
        {
            if (string.IsNullOrWhiteSpace(pack) || !File.Exists(pack))
            {
                continue;
            }

            try
            {
                using var archive = PckArchive.Open(pack);
                var matchedScript = archive.Contains(preferredScript)
                    ? preferredScript
                    : archive.Paths.FirstOrDefault(entry =>
                        entry.StartsWith("res://", StringComparison.Ordinal) &&
                        entry.EndsWith("/" + FactoryRelativePath, StringComparison.OrdinalIgnoreCase));
                if (matchedScript == null)
                {
                    continue;
                }

                var scriptRoot = matchedScript[..^FactoryRelativePath.Length];
                var prefix = $"{scriptRoot}{SpineFolder}/";
                var names = archive.Paths
                    .Where(entry => entry.StartsWith(prefix, StringComparison.Ordinal) &&
                                    entry.EndsWith(".spine-json", StringComparison.Ordinal))
                    .Select(entry => entry[prefix.Length..].Split('/')[0])
                    .Where(name => LooksLikeCompanionFor(name, companionGroupId))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name.Length)
                    .ThenBy(name => name, StringComparer.Ordinal)
                    .ToArray();
                if (names.Length == 0)
                {
                    continue;
                }

                providerId = resolvedProvider;
                skinId = SelectFollowCompanionSkinId(names, ownerSelection);
                packPath = pack;
                scriptPath = matchedScript;
                allCompanionSkins = names;
                return true;
            }
            catch (Exception exception)
            {
                ModLog.Warn($"奥斯提预览：扫描提供者包 {pack} 失败：{exception.GetBaseException().Message}");
            }
        }

        // 2. Loose-file fallback when the provider ships unpacked scripts/spine_factory.gd + spine42/.
        if (!string.IsNullOrWhiteSpace(option.ProviderRootPath) &&
            catalog.ProviderShipsFile(ownerGroupId, option.Id, FactoryRelativePath))
        {
            var spineRoot = Path.Combine(option.ProviderRootPath, SpineFolder);
            if (Directory.Exists(spineRoot))
            {
                var names = Directory.GetDirectories(spineRoot)
                    .Select(directory => Path.GetFileName(directory) ?? string.Empty)
                    .Where(name => name.Length > 0 && LooksLikeCompanionFor(name, companionGroupId))
                    .OrderBy(name => name.Length)
                    .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (names.Length > 0)
                {
                    providerId = resolvedProvider;
                    skinId = SelectFollowCompanionSkinId(names, ownerSelection);
                    packPath = null;
                    scriptPath = preferredScript;
                    allCompanionSkins = names;
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool TryLoadOwnerFollowSkeleton(
        SkinCatalog? catalog,
        string ownerGroupId,
        string? ownerSelection,
        string companionGroupId,
        bool companionAutoFollow,
        out Resource? skeleton,
        out string path)
    {
        skeleton = null;
        path = string.Empty;

        if (!TryResolveOwnerFollowCompanion(
                catalog,
                ownerGroupId,
                ownerSelection,
                companionGroupId,
                companionAutoFollow,
                out var providerId,
                out var skinId,
                out var packPath,
                out var scriptPath,
                out var allCompanionSkins))
        {
            return false;
        }

        try
        {
            var factory = packPath != null
                ? GetOrCreatePackFactory(packPath, scriptPath, allCompanionSkins)
                : LoadLooseFactory(scriptPath);
            if (factory == null)
            {
                return false;
            }

            using var result = factory.Call("data_for", skinId);
            if (result.AsGodotObject() is not Resource data)
            {
                return false;
            }

            skeleton = data;
            path = scriptPath + "#" + skinId;
            ModLog.Info($"奥斯提预览：跟随主人 {providerId} 加载自绘随从骨架 {skinId}。");
            return true;
        }
        catch (Exception exception)
        {
            ModLog.Warn($"奥斯提预览：跟随主人加载提供者 {providerId} 自绘随从失败：{exception.GetBaseException().Message}");
            return false;
        }
    }

    internal static string SelectFollowCompanionSkinId(
        IReadOnlyList<string> candidates,
        string? ownerSelection)
    {
        if (candidates.Count == 0)
        {
            return string.Empty;
        }

        var ordered = candidates
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToArray();
        if (ordered.Length == 1 || string.IsNullOrWhiteSpace(ownerSelection))
        {
            return ordered[0];
        }

        foreach (var token in ExtractActiveVariantTokens(ownerSelection))
        {
            var matched = ordered.FirstOrDefault(candidate =>
                candidate.Contains(token, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
            {
                return matched;
            }
        }

        return ordered[0];
    }

    private static IEnumerable<string> ExtractActiveVariantTokens(string ownerSelection)
    {
        var manualIndex = ownerSelection.IndexOf("::manual:", StringComparison.OrdinalIgnoreCase);
        if (manualIndex >= 0)
        {
            var payload = ownerSelection[(manualIndex + "::manual:".Length)..];
            foreach (var segment in payload.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = segment.LastIndexOf(':');
                if (colon <= 0 || colon >= segment.Length - 1)
                {
                    continue;
                }

                var rawValue = Uri.UnescapeDataString(segment[(colon + 1)..]).Trim();
                if (rawValue.Equals("0", StringComparison.OrdinalIgnoreCase) ||
                    rawValue.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var rawKey = Uri.UnescapeDataString(segment[..colon]);
                var member = rawKey;
                var lt = member.IndexOf('<');
                var gt = member.IndexOf('>');
                if (lt >= 0 && gt > lt + 1)
                {
                    member = member[(lt + 1)..gt];
                }
                else
                {
                    var sep = member.LastIndexOfAny([':', '.']);
                    if (sep >= 0 && sep < member.Length - 1)
                    {
                        member = member[(sep + 1)..];
                    }
                }

                if (member.Length >= 3)
                {
                    yield return member;
                }

                if (rawValue.Length >= 3 &&
                    !rawValue.Equals("1", StringComparison.OrdinalIgnoreCase) &&
                    !rawValue.Equals("true", StringComparison.OrdinalIgnoreCase) &&
                    !int.TryParse(rawValue, out _))
                {
                    yield return rawValue;
                }
            }
        }

        var variantIndex = ownerSelection.IndexOf("::variant:", StringComparison.OrdinalIgnoreCase);
        if (variantIndex >= 0)
        {
            var variantName = Uri.UnescapeDataString(ownerSelection[(variantIndex + "::variant:".Length)..]).Trim();
            if (variantName.Length >= 2 && !int.TryParse(variantName, out _))
            {
                yield return variantName;
            }
        }
    }

    internal static string? ResolveRestSiteSkinId(
        bool localOwner,
        bool isNecrobinder,
        bool decoupled,
        string? localProviderVariantId,
        string? localImpostorSkinId)
    {
        if (!localOwner || !isNecrobinder || !decoupled ||
            !string.IsNullOrEmpty(localImpostorSkinId) ||
            string.IsNullOrWhiteSpace(localProviderVariantId))
        {
            return null;
        }

        return localProviderVariantId;
    }

    internal static RestSitePoroLayout ComputeRestSiteLayout(bool flippedX)
    {
        var sign = flippedX ? -1f : 1f;
        // Match the authored rest-site companion anchor and 45px/unit Spine scale inside NRestSiteCharacter.
        return new RestSitePoroLayout(
            Position: new Vector2(180f * sign, 10f),
            Scale: new Vector2(0.45f * sign, 0.45f));
    }

    internal static string? ResolveRestSiteSkinIdForOwner(Player owner) =>
        ResolveRestSiteSkinId(
            localOwner: LocalContext.IsMe(owner),
            isNecrobinder: owner.Character is Necrobinder,
            decoupled: SkinService.Config.CompanionSelectionDecoupled,
            localProviderVariantId: SkinService.Config.CompanionProviderVariantId,
            localImpostorSkinId: SkinService.Config.CompanionImpostorSkinId);

    internal static bool HasRestSiteActor(NRestSiteCharacter character) =>
        GodotObject.IsInstanceValid(character) && character.GetNodeOrNull<Node2D>(RestNode) != null;

    internal static string? GetMountedRestSiteSkinId(NRestSiteCharacter character) =>
        GodotObject.IsInstanceValid(character) && character.GetNodeOrNull<Node2D>(RestNode) is { } existing
            ? existing.GetMeta(RestSkinMeta, string.Empty).AsString()
            : null;

    internal static bool TryAttachRestSiteActor(NRestSiteCharacter character, string skinId)
    {
        if (!GodotObject.IsInstanceValid(character) || string.IsNullOrWhiteSpace(skinId))
        {
            return false;
        }

        if (!TryLoadSkeleton(skinId, out var data, out _) || data == null)
        {
            return false;
        }

        using var created = ClassDB.Instantiate("SpineSprite");
        if (created.AsGodotObject() is not Node2D spine)
        {
            return false;
        }

        var layout = ComputeRestSiteLayout(IsRestSiteFlipped(character));
        spine.Name = RestNode;
        spine.SetMeta(RestSkinMeta, skinId);
        ((GodotObject)spine).Set("skeleton_data_res", data);
        spine.Position = layout.Position;
        spine.Scale = layout.Scale;
        character.AddChild(spine);
        try
        {
            if (spine.HasMethod("set_time_scale"))
            {
                using var ignored = spine.Call("set_time_scale", 1.0);
            }
            if (spine.HasMethod("set_update_mode"))
            {
                using var ignored = spine.Call("set_update_mode", 0);
            }
            if (spine.Call("get_animation_state").AsGodotObject() is { } state)
            {
                var clip = PickRestIdleClip(data);
                if (!string.IsNullOrEmpty(clip))
                {
                    using var ignored = state.Call("set_animation", clip, true, 0);
                }
            }
        }
        catch (Exception exception)
        {
            character.RemoveChild(spine);
            spine.QueueFree();
            ModLog.Warn($"奥斯提篝火外观：挂载独立魄罗失败：{exception.GetBaseException().Message}");
            return false;
        }

        if (character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode) is { } authorPoro)
        {
            if (!authorPoro.HasMeta(RestAuthorPoroSavedVisible))
            {
                authorPoro.SetMeta(RestAuthorPoroSavedVisible, authorPoro.Visible);
            }
            authorPoro.Hide();
        }

        ModLog.Info($"奥斯提篝火外观：已挂载独立魄罗 {skinId}。");
        return true;
    }

    internal static void RemoveRestSiteActor(NRestSiteCharacter character)
    {
        if (!GodotObject.IsInstanceValid(character))
        {
            return;
        }

        if (character.GetNodeOrNull<Node>(RestNode) is { } node)
        {
            character.RemoveChild(node);
            node.QueueFree();
        }

        if (character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode) is { } authorPoro &&
            authorPoro.HasMeta(RestAuthorPoroSavedVisible))
        {
            var priorVisible = authorPoro.GetMeta(RestAuthorPoroSavedVisible).AsBool();
            authorPoro.RemoveMeta(RestAuthorPoroSavedVisible);
            authorPoro.Visible = priorVisible;
        }
    }

    private static bool IsRestSiteFlipped(NRestSiteCharacter character) =>
        (character.GetNodeOrNull<Node2D>("Necro")?.Scale.X ??
         character.GetNodeOrNull<Node2D>("Osty")?.Scale.X ?? 1f) < 0f;

    private static string PickRestIdleClip(Resource skeletonData)
    {
        var obj = (GodotObject)skeletonData;
        if (obj.HasMethod("find_animation"))
        {
            foreach (var candidate in new[] { "idle_loop", "stand" })
            {
                using var found = obj.Call("find_animation", candidate);
                if (found.AsGodotObject() != null)
                {
                    return candidate;
                }
            }
        }

        return "idle_loop";
    }

    private static Discovery? Resolve()
    {
        var catalog = SkinService.Catalog;
        if (catalog == null) return null;
        if (!ReferenceEquals(catalog, _catalog))
        {
            _discovery = Discover(catalog);
            _catalog = catalog;
        }
        return _discovery;
    }

    private static Discovery? Discover(SkinCatalog catalog)
    {
        var providers = catalog.Groups.SelectMany(group => group.Options)
            .Where(option => !option.IsComposition)
            .SelectMany(CandidateProviders).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in providers)
        foreach (var pack in catalog.GetProviderResourcePackPaths(provider))
        {
            using var archive = PckArchive.Open(pack);
            var script = $"res://{provider}/{FactoryRelativePath}";
            if (!archive.Contains(script)) continue;

            var prefix = $"res://{provider}/{SpineFolder}/";
            var names = archive.Paths.Where(path => path.StartsWith(prefix, StringComparison.Ordinal) &&
                                                  path.EndsWith(".spine-json", StringComparison.Ordinal))
                .Select(path => path[prefix.Length..].Split('/')[0])
                .Where(LooksLikeCompanion).Distinct(StringComparer.Ordinal)
                .OrderBy(name => name.Length).ThenBy(name => name, StringComparer.Ordinal).ToArray();
            var original = names.FirstOrDefault(name => !name.Contains("maid", StringComparison.OrdinalIgnoreCase));
            if (original == null) continue;

            var options = new List<PoroOption> { new(OptionPrefix + "base", original, "魄罗 · 原皮") };
            var maid = names.FirstOrDefault(name => name.Contains("maid", StringComparison.OrdinalIgnoreCase));
            if (maid != null) options.Add(new(OptionPrefix + "maid", maid, "魄罗 · 女仆"));
            ModLog.Info($"魄罗外观：{provider} 提供 {options.Count} 档随从外观（{string.Join("/", options.Select(o => o.SkinId))}）。");
            return new Discovery(pack, script, options);
        }
        return null;
    }

    internal static IReadOnlyDictionary<string, (PckArchive Archive, string Path)> CompanionFiles(
        PckArchive archive, string script, IEnumerable<string> skins)
    {
        var root = script[..^FactoryRelativePath.Length];
        var folders = skins.Select(skin => $"{root}{SpineFolder}/{skin}/").ToArray();
        var index = PckResourceIndex.Build(
            new SkinModDescriptor("poro", "poro", archive.Path, false, null, false),
            archive, new(StringComparer.OrdinalIgnoreCase), _ => false);
        var files = new Dictionary<string, (PckArchive, string)>(StringComparer.OrdinalIgnoreCase)
        {
            [script] = (archive, script)
        };
        foreach (var path in archive.Paths.Where(path => folders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal))))
        {
            files[path] = (archive, path);
            if (!path.EndsWith(".import", StringComparison.Ordinal)) continue;
            foreach (var file in index.TryBuildAsset(path[..^7])!.Files)
                files[file.Path] = (archive, file.Path);
        }
        return files;
    }

    private static GodotObject GetFactory(Discovery discovery)
    {
        if (discovery.Factory != null) return discovery.Factory;
        return discovery.Factory = GetOrCreatePackFactory(
            discovery.Pack,
            discovery.ScriptPath,
            discovery.Options.Select(o => o.SkinId));
    }

    private static GodotObject GetOrCreatePackFactory(
        string pack,
        string scriptPath,
        IEnumerable<string> skins)
    {
        var cacheKey = pack + "|" + scriptPath;
        if (ProviderFactories.TryGetValue(cacheKey, out var cached) && GodotObject.IsInstanceValid(cached))
        {
            return cached;
        }

        // The workshop pack is intentionally absent from res:// until the owner skin is selected.
        // Mount only the companion folders, their imported textures, and the factory script.
        var orderedSkins = skins.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        using var archive = PckArchive.Open(pack);
        var files = CompanionFiles(archive, scriptPath, orderedSkins);
        var info = new FileInfo(pack);
        var stamp = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{string.Join(",", orderedSkins)}";
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stamp)));
        var output = Path.Combine(SkinChangerPaths.CacheDirectory, $"poro_{key}.pck");
        if (!File.Exists(output))
            SkinChangerPaths.WriteCache(output, () => PckArchive.WriteFromArchives(output, files));
        if (!SkinChangerPaths.LoadResourcePack(GlobalWriteSite.A32, output, replaceFiles: false))
            throw new IOException("无法挂载魄罗随从资源：" + output);

        var script = ResourceLoader.Load<GDScript>(scriptPath);
        var instance = script.New().AsGodotObject();
        ProviderFactories[cacheKey] = instance;
        return instance;
    }

    private static GodotObject? LoadLooseFactory(string scriptPath)
    {
        var script = ResourceLoader.Load<GDScript>(scriptPath, null, ResourceLoader.CacheMode.IgnoreDeep);
        return script?.New().AsGodotObject();
    }

    /// <summary>一个选项可能挂在几种 id 下面：提供者 id、有效提供者 id、选项 id 的前缀。</summary>
    private static IEnumerable<string> CandidateProviders(SkinOption option)
    {
        foreach (var candidate in new[]
                 {
                     option.ProviderId,
                     option.EffectiveProviderId,
                     option.Id.Split(':', 2)[0]
                 })
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                yield return candidate;
            }
        }
    }

    /// <summary>目录名像不像"包里的随从"：含 bot/pet/poro，或直接叫随从分组 id。</summary>
    private static bool LooksLikeCompanion(string name) =>
        LooksLikeCompanionFor(name, CompanionGroupId);

    private static bool LooksLikeCompanionFor(string name, string companionGroupId) =>
        name.Contains("bot", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("pet", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("poro", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(companionGroupId, StringComparison.OrdinalIgnoreCase) ||
        name.Contains(companionGroupId, StringComparison.OrdinalIgnoreCase);
}

[HarmonyPatch(typeof(Osty), nameof(Osty.GenerateAnimator))]
internal static class PoroDeathAnimationPatch
{
    private static readonly System.Reflection.FieldInfo AnyState =
        AccessTools.Field(typeof(CreatureAnimator), "_anyState");

    private static void Postfix(MegaSprite controller, CreatureAnimator __result)
    {
        if (controller.BoundObject.HasMeta(PoroVariantBridge.CombatBodyMeta))
            StopDeathLoop((AnimState)AnyState.GetValue(__result)!);
    }

    internal static void StopDeathLoop(AnimState anyState)
    {
        // Both authored bot skeletons alias dead_loop to die. Keep the real death action,
        // and leave its final pose in place until the native Revive trigger arrives.
        if (anyState.CallTrigger(CreatureAnimator.deathTrigger) is { } death)
            death.NextState = null;
    }
}
