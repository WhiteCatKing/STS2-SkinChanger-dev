using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Catalog;

internal sealed partial class SkinCatalog
{
    // A character pack can use private scene names exclusively. Add missing
    // groups only for skins that declare the owner AND ship the exact combat
    // scene. Do not widen knownGroupIds for unrelated packs or cosmetic aliases.
    private static void AddCustomCharacterPacks(IReadOnlyList<SkinModDescriptor> mods,
        PckResourceIndex[] indexes, IReadOnlySet<string> known, Dictionary<string, SkinGroup> groups)
    {
        var owners = mods.Where(m => m.AffectsGameplay && m.HasDll)
            .SelectMany(m => m.CharacterModelIds.Select(id => (Id: id.ToLowerInvariant(), Owner: m.ResourceNamespaceId)))
            .ToArray();
        if (owners.Length == 0) return;
        static string Token(string id) => string.Concat(id.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
        var reserved = known.Concat(groups.Keys).Select(Token).ToHashSet(StringComparer.Ordinal);
        foreach (var matches in owners.GroupBy(o => Token(o.Id)))
        {
            if (matches.Key.Length == 0 || reserved.Contains(matches.Key) || matches.Count() != 1) continue;
            var (id, owner) = matches.Single();
            var group = new SkinGroup(id, DisplayName(id)) { UsesNativeCharacterDefault = true };
            foreach (var index in indexes)
            {
                var mod = index.Mod;
                if (mod.Dependencies?.Contains(owner, StringComparer.OrdinalIgnoreCase) != true ||
                    !index.Assets.ContainsKey($"res://scenes/creature_visuals/{id}.tscn")) continue;

                var assets = index.Assets.Where(pair =>
                        TryGetPrimaryGroup(pair.Key)?.Id.Equals(id, StringComparison.OrdinalIgnoreCase) == true)
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                if (assets.Count == 0) continue;
                group.Options.Add(new SkinOption(mod.Id, mod.Name, assets, IsRuntimeProvider: mod.HasDll));
            }
            if (group.Options.Count != 0) groups.Add(id, group);
        }
    }

    private readonly IReadOnlyList<ModCharacterSkin> _modCharacterSkins;
    private readonly Dictionary<string, ModCharacterSkin[]> _boundModCharacterSkins =
        new(StringComparer.OrdinalIgnoreCase);

    // Frameworks may assign their public model IDs after Catalog.Build. Bind to the ID of
    // the actual CharacterModel, after confirming its assembly and type against the dependency.
    internal void BindModCharacterSkins(CharacterModel character)
    {
        if (_modCharacterSkins.Count == 0) return;
        var type = character.GetType();
        if (type.Assembly != typeof(CharacterModel).Assembly)
            BindModCharacterSkins(character.Id.Entry, type.Assembly.GetName().Name, type.FullName);
    }

    internal void BindModCharacterSkins(string modelId, string? assemblyName, string? typeName)
    {
        var characterId = modelId.ToLowerInvariant();
        if (_boundModCharacterSkins.ContainsKey(characterId)) return;
        var skins = _modCharacterSkins.Where(skin => skin.CharacterAssembly == assemblyName &&
            skin.CharacterType == typeName).ToArray();
        if (skins.Length == 0) return;

        // The selection UI matches normalized IDs. Reserve both existing groups and baseline
        // characters: even a content mod with a colliding alias cannot own their presentation.
        var token = SelectionToken(characterId);
        var gameBaseline = _baselineIndexes.Take(1).ToArray();
        if (token.Length == 0 ||
            _groups.Any(group => SelectionToken(group.Id) == token) ||
            IsGameCharacterGroup(token, gameBaseline) ||
            (token != characterId && IsGameCharacterGroup(characterId, gameBaseline)))
            return;

        var group = new SkinGroup(characterId, skins[0].CharacterPackName);
        foreach (var skin in skins)
        {
            group.Options.Add(new SkinOption(skin.ProviderId, skin.ProviderName,
                new Dictionary<string, ResourceAsset>(), IsRuntimeProvider: true));
        }
        _boundModCharacterSkins.Add(characterId, skins);
        _groups.Add(group);

        static string SelectionToken(string id) => string.Concat(id.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
    }

    internal bool HasModCharacterSkins(string groupId) => _boundModCharacterSkins?.ContainsKey(groupId) == true;

    internal bool UsesModCharacterNativeVisuals(string groupId, string optionId) =>
        HasModCharacterSkins(groupId) &&
        (optionId.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
         GetModCharacterSkin(groupId, optionId) != null);

    internal ModCharacterSkin? GetModCharacterSkin(string groupId, string optionId) =>
        _boundModCharacterSkins?.GetValueOrDefault(groupId)?.FirstOrDefault(skin =>
            skin.ProviderId.Equals(optionId, StringComparison.OrdinalIgnoreCase));

    internal static IReadOnlyList<ModCharacterSkin> ScanModCharacterSkins(IReadOnlyList<SkinModDescriptor> mods)
    {
        var dependencies = mods.Where(mod => mod.AffectsGameplay && mod.HasDll && mod.RootPath != null)
            .ToLookup(mod => mod.ResourceNamespaceId, StringComparer.OrdinalIgnoreCase);
        var skins = new List<ModCharacterSkin>();
        foreach (var provider in mods.Where(mod => !mod.AffectsGameplay && mod.HasDll &&
                     mod.PckPath == null && mod.RootPath != null && mod.Dependencies is { Count: > 0 }))
        {
            try
            {
                var skin = ReadModCharacterSkin(provider, provider.Dependencies!
                    .SelectMany(dependency => dependencies[dependency]).Distinct());
                if (skin != null) skins.Add(skin);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                               BadImageFormatException or ArgumentException or InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"无法识别 {provider.Name} 的自定义角色外观：{error.GetBaseException().Message}");
            }
        }
        return skins;
    }

    private static ModCharacterSkin? ReadModCharacterSkin(
        SkinModDescriptor provider, IEnumerable<SkinModDescriptor> dependencies)
    {
        var path = SkinPackagePaths.Resolve(provider.RootPath!, provider.ResourceNamespaceId, ".dll");
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream, PEStreamOptions.PrefetchEntireImage);
        if (!pe.HasMetadata) return null;
        var reader = pe.GetMetadataReader();
        var callbacks = new List<(string Name, string Target, string[] Strings)>();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            var patch = new StringBuilder();
            AppendHarmonyPatchMetadata(reader, type.GetCustomAttributes(), patch);
            if (!patch.ToString().Contains(nameof(CharacterModel.CreateVisuals), StringComparison.Ordinal)) continue;
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                var name = reader.GetString(method.Name);
                if (method.RelativeVirtualAddress == 0 ||
                    (method.Attributes & MethodAttributes.Static) == 0 ||
                    !method.GetParameters().Any(parameter =>
                        reader.GetString(reader.GetParameter(parameter).Name) == "__result") ||
                    (name != "Postfix" && !HasAttribute(reader, method.GetCustomAttributes(), "HarmonyPostfix")))
                    continue;
                callbacks.Add((GetModelTypeName(reader, type) + "." + name,
                    patch.ToString(), ReadStrings(pe, reader, method).ToArray()));
            }
        }

        var matches = new List<(SkinModDescriptor Dependency, string Assembly, string Type, string Callback)>();
        foreach (var dependency in dependencies)
        {
            var dependencyPath = SkinPackagePaths.Resolve(dependency.RootPath!, dependency.ResourceNamespaceId, ".dll");
            if (!File.Exists(dependencyPath)) continue;
            using var dependencyStream = File.OpenRead(dependencyPath);
            using var dependencyPe = new PEReader(dependencyStream);
            if (!dependencyPe.HasMetadata) continue;
            var models = dependencyPe.GetMetadataReader();
            var assemblyName = models.GetString(models.GetAssemblyDefinition().Name);
            var characters = models.TypeDefinitions.Select(models.GetTypeDefinition)
                .Where(type => (type.Attributes & TypeAttributes.Abstract) == 0 &&
                    (HasAttribute(models, type.GetCustomAttributes(), "RegisterCharacterAttribute") ||
                     IsCharacterBase(models, type.BaseType)))
                .Select(type => GetModelTypeName(models, type)).ToArray();

            foreach (var callback in callbacks)
            foreach (var character in characters)
            {
                var declaresCharacter = callback.Target.Contains(character, StringComparison.Ordinal);
                var checksCharacter = callback.Target.Contains(typeof(CharacterModel).FullName!, StringComparison.Ordinal) &&
                    (callback.Strings.Contains(character, StringComparer.Ordinal) ||
                     (characters.Length == 1 &&
                      character.Contains(dependency.ResourceNamespaceId, StringComparison.Ordinal) &&
                      callback.Strings.Contains(dependency.ResourceNamespaceId, StringComparer.Ordinal)));
                if (declaresCharacter || checksCharacter)
                    matches.Add((dependency, assemblyName, character, callback.Name));
            }
        }

        // Do not choose a target by alphabetical order when a dependency owns several characters.
        var targets = matches.GroupBy(match => (match.Dependency, match.Assembly, match.Type)).ToArray();
        if (targets.Length != 1) return null;
        var target = targets[0];
        var strings = reader.MethodDefinitions.Select(reader.GetMethodDefinition)
            .SelectMany(method => ReadStrings(pe, reader, method)).ToHashSet(StringComparer.Ordinal);
        var portrait = strings.Contains("CharArt")
            ? FindLoosePng(stem => stem.Contains("portrait", StringComparison.OrdinalIgnoreCase))
            : null;
        var icon = FindLoosePng(stem => stem.EndsWith("_icon_small", StringComparison.OrdinalIgnoreCase));
        return new ModCharacterSkin(provider.Id, provider.Name, target.Key.Dependency.Name,
            target.Key.Assembly, target.Key.Type, portrait, icon,
            target.Select(match => match.Callback).ToHashSet(StringComparer.Ordinal));

        string? FindLoosePng(Func<string, bool> predicate)
        {
            var images = Path.Combine(provider.RootPath!, "assets");
            if (!Directory.Exists(images)) return null;
            var matches = Directory.EnumerateFiles(images, "*.png")
                .Where(file => strings.Contains(Path.GetFileName(file)) &&
                    predicate(Path.GetFileNameWithoutExtension(file))).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
    }

    private static IEnumerable<string> ReadStrings(PEReader pe, MetadataReader reader, MethodDefinition method) =>
        method.RelativeVirtualAddress == 0 ? [] : DirectCharacterRuntimeTargetScanner.ReadStrings(
            reader, pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes());

    private static bool HasAttribute(MetadataReader reader, CustomAttributeHandleCollection attributes, string name) =>
        attributes.Any(handle => GetAttributeTypeName(reader, reader.GetCustomAttribute(handle).Constructor) == name);

    private static string GetModelTypeName(MetadataReader reader, TypeDefinition type)
    {
        var name = reader.GetString(type.Name);
        return type.Namespace.IsNil ? name : reader.GetString(type.Namespace) + "." + name;
    }

    private static bool IsCharacterBase(MetadataReader reader, EntityHandle handle) =>
        handle.Kind == HandleKind.TypeReference && reader.GetString(reader.GetTypeReference(
            (TypeReferenceHandle)handle).Name) is "CharacterModel" or "CustomCharacterModel";
}

internal sealed record ModCharacterSkin(
    string ProviderId, string ProviderName, string CharacterPackName, string CharacterAssembly,
    string CharacterType, string? PortraitPath, string? IconPath, IReadOnlySet<string> VisualCallbacks);
