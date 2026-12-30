using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

/// <summary>Optional adapters register at mod initialization, before their providers load.</summary>
public sealed record SkinPresentationAdapter(
    Action<string, Assembly> ProviderLoaded,
    Action<Control, CharacterModel, NCharacterSelectButton> Select,
    Action<NCreatureVisuals, CharacterModel, string?> Preview,
    Func<Player, NMerchantCharacter, IDisposable?> Merchant,
    Func<NCombatUi, IDisposable?> Energy,
    Func<Type, string, bool> TracksMethod,
    Func<MethodBase, MethodInfo, bool> Owns);

public static class SkinPresentationApi
{
    private static readonly Dictionary<string, SkinPresentationAdapter> Adapters = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Native = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ManagedCharacterAssetReplacement> Bodies = new(StringComparer.OrdinalIgnoreCase);

    public static bool Register(string id, SkinPresentationAdapter adapter, string[] nativeIds,
        IReadOnlyDictionary<string, (string Group, string Body)> characters)
    {
        if (Adapters.ContainsKey(id)) return false;
        var ids = new HashSet<string>(nativeIds, StringComparer.OrdinalIgnoreCase);
        foreach (var (provider, (group, path)) in characters)
        {
            if (!ids.Add(provider) || !path.StartsWith("res://" + provider + "/", StringComparison.Ordinal)
                || path.Contains("..") || group.Length == 0 || !group.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                throw new ArgumentException("Invalid skin declaration for " + provider);
        }
        if (ids.Any(key => Native.Contains(key) || Bodies.ContainsKey(key))) return false;
        Adapters.Add(id, adapter);
        Native.UnionWith(nativeIds);
        foreach (var (provider, (group, path)) in characters)
            Bodies.Add(provider, new(group, new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
                { [path] = $"res://animations/characters/{group}/{group}_skel_data.tres" }));
        ManagedSkinModLoader.RefreshDeclarations(ids);
        return true;
    }

    // These hints affect discovery only. Register must still acquire the actual adapter
    // and install its callbacks even if its native packages precede it in load order.
    internal static IReadOnlySet<string> EarlyNative { get; set; } = new HashSet<string>();
    internal static bool IsNative(string id) => Native.Contains(id) || EarlyNative.Contains(id);
    internal static ManagedCharacterAssetReplacement? DeclaredBody(string id) => Bodies.GetValueOrDefault(id);
    internal static void Loaded(string id, Assembly assembly)
    {
        foreach (var a in Adapters.Values) a.ProviderLoaded(id, assembly);
    }
    internal static void ReapplySelection(Control screen, CharacterModel model, NCharacterSelectButton button)
    {
        foreach (var a in Adapters.Values) a.Select(screen, model, button);
    }
    internal static void ApplyPreviewBody(NCreatureVisuals visual, CharacterModel model, string? group)
    {
        foreach (var a in Adapters.Values) a.Preview(visual, model, group);
    }
    internal static bool Tracks(Type declaring, string name)
    {
        foreach (var a in Adapters.Values) if (a.TracksMethod(declaring, name)) return true;
        return false;
    }
    internal static bool OwnsPatch(MethodBase target, MethodInfo callback)
    {
        foreach (var a in Adapters.Values) if (a.Owns(target, callback)) return true;
        return false;
    }
    internal static IDisposable? BeginNonCombatOwnerScope(Player owner, NMerchantCharacter visual)
    {
        foreach (var a in Adapters.Values) if (a.Merchant(owner, visual) is { } scope) return scope;
        return null;
    }
    internal static IDisposable? BeforeEnergyCounterReplacement(NCombatUi ui)
    {
        foreach (var a in Adapters.Values) if (a.Energy(ui) is { } scope) return scope;
        return null;
    }

    public static bool Ready => SkinService.Catalog != null;
    public static string? GroupId(CharacterModel model) => ContextualSkinControls.FindGroup(model.Id.Entry, model.GetType().Name)?.Id;
    public static string? DisplayedProvider(string provider, CharacterModel? model)
    {
        var group = model == null
            ? SkinService.Catalog?.Groups.FirstOrDefault(g => g.Options.Any(o =>
                string.Equals(o.EffectiveProviderId, provider, StringComparison.OrdinalIgnoreCase)))
            : ContextualSkinControls.FindGroup(model.Id.Entry, model.GetType().Name);
        if (group == null) return null;
        var selected = SkinService.GetDisplayedSelection(group.Id);
        return group.Options.FirstOrDefault(o => o.Id.Equals(selected, StringComparison.OrdinalIgnoreCase))?.EffectiveProviderId;
    }
    public static string? Provider(string group) => SkinService.GetSelectedRuntimeProvider(group);
    public static string? CreatureProvider(string group) => SkinService.GetSelectedCreatureRuntimeProvider(group);
    public static Assembly? ActiveAssembly(string id) => ManagedSkinModLoader.GetActiveProviderAssembly(id);
    public static string CanonicalScene(string path) => NonCombatSceneIdentity.Resolve(path);
    public static bool IsPreview(Player player) => FrameworkModelPreview.IsPreviewPlayer(player);
    public static IDisposable? PlayerScope(ulong id) => MultiplayerSkinSync.BeginPlayerSelectionScope(id);
    public static bool IsSelectionScreen(Control screen) => CharacterSelectScreenAccess.IsSupported(screen);
    public static Control? SelectionBackground(Control screen) => CharacterSelectScreenAccess.Background(screen);
    public static Resource RuntimeResource(string group, string path, bool includeProviderDependencies) =>
        SkinService.GetOrLoadRuntimeResource(group, path, includeProviderDependencies);
    public static void ReplaceCatalogIcon(RelicModel? model, ref Texture2D? icon) => RelicSkinResources.ReplaceCatalogIcon(model, ref icon);
    public static void ReplaceDetailIcon(RelicModel? model, ref Texture2D? icon) => RelicSkinResources.ReplaceDetailIcon(model, ref icon);
}
