using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;



using Api = STS2SkinChanger.Core.SkinPresentationApi;
namespace WhiteCat.Czn;

// CznCore owns shared event subscriptions and shared Harmony callbacks. Removing a
// skin DLL's patches does not remove either. Route the profile boundary instead.
internal static class CznPresentationBridge
{
    private sealed record Binding(string Provider, object Profile, Type Target);
    private static readonly Dictionary<Assembly, string> Owners = new();
    private static readonly Dictionary<string, Binding> Profiles = new(StringComparer.Ordinal);
    private static readonly List<object> SelectionRuntimes = [];
    private static readonly HashSet<string> ReportedGroups = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Harmony Harmony = new(Bridge.Id + ".czn-presentation");
    private static bool _installed;
    [ThreadStatic] private static (Player Player, NMerchantCharacter Visual)? _nonCombatOwner;
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void RegisterAssembly(string provider, Assembly assembly)
    {
        if (provider == SelectionModels.Rei && !Owners.ContainsKey(assembly))
            RoomPresentation.InstallReiContext(assembly.GetType("CznNecrobinderReiSkin.Entry+CampingContext"));
        Owners[assembly] = provider;
        EnsureInstalled();
    }

    internal static void EnsureInstalled()
    {
        if (_installed) return;
        var core = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "CznCore");
        var bootstrap = core?.GetType("CznCore.Presentation.CharacterSkinModBootstrap");
        var catalog = core?.GetType("CznCore.Presentation.CharacterAppearanceCatalog");
        var runtime = core?.GetType("CznCore.Presentation.CharacterSelectPresentationRuntime");
        if (bootstrap == null || catalog == null) return;
        try
        {
            Harmony.Patch(AccessTools.Method(bootstrap, "Init"), prefix: Patch(nameof(CaptureProfile)));
            foreach (var method in catalog.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                         .Where(m => m.Name is "IsSelected" or "IsActive"))
                Harmony.Patch(method, prefix: Patch(nameof(ProfileSelected)));
            Bridge.Optional("merchant", h =>
            {
                var identityPatch = Patch(nameof(RestoreNonCombatIdentity));
                identityPatch.priority = Priority.First;
                h.Patch(AccessTools.Method(typeof(NMerchantCharacter), "_Ready"), prefix: identityPatch);
                h.Patch(AccessTools.Method(typeof(NRestSiteCharacter), "_Ready"), prefix: identityPatch);
                var merchant = core!.GetType("CznCore.Presentation.MerchantPresentationRuntime", true)!;
                h.Patch(AccessTools.Method(merchant, "ResolveMerchantCharacterPlayer"), prefix: Patch(nameof(ResolveMerchantOwner)));
                h.Patch(AccessTools.Method(merchant, "Apply", [typeof(NMerchantCharacter)]), prefix: Patch(nameof(AllowMerchantPresentation)));
                var ownership = core.GetType("CznCore.Presentation.SkinEventOwnership", true)!;
                var merchantEvent = core.GetType("CznCore.Presentation.MerchantCharacterReadyEvent", true)!;
                var accepts = ownership.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "Accepts" && m.IsGenericMethodDefinition).MakeGenericMethod(merchantEvent);
                h.Patch(accepts, prefix: Patch(nameof(AllowMerchantEvent)));
            });
            if (runtime != null) Bridge.Optional("select", h =>
            {
                foreach (var constructor in runtime.GetConstructors(Members))
                    h.Patch(constructor, postfix: Patch(nameof(CaptureSelectionRuntime)));
            });
            if (runtime != null) Bridge.Optional("selection-voice", h => SelectionVoice.Install(h, runtime));
            Bridge.Optional("selection-stop", h => SelectionVoice.InstallSceneGuard(h,
                core!.GetType("CznCore.Presentation.LobbySceneInteraction", true)!));
            Bridge.Optional("narja-dialogue", h => NarjaDialogue.Install(h,
                core!.GetType("CznCore.Presentation.LobbySceneInteraction", true)!));
            var art = core!.GetType("CznCore.Presentation.BundledSkinCardArt");
            if (art != null) Bridge.Optional("cards", h =>
                h.Patch(AccessTools.PropertyGetter(art, "Enabled"), prefix: Patch(nameof(CardArtEnabled))));
            _installed = true;
            BridgeLog.Info("[CZN兼容] 已接入共享外观选择。");
        }
        catch (Exception exception)
        {
            Harmony.UnpatchAll(Harmony.Id);
            BridgeLog.Warn("[CZN兼容] 共享呈现接口接入失败：" + exception.GetBaseException().Message);
        }
    }

    private static HarmonyMethod Patch(string name) => new(typeof(CznPresentationBridge), name);

    internal static IDisposable BeginNonCombatOwnerScope(Player owner, NMerchantCharacter visual)
    {
        var previous = _nonCombatOwner;
        _nonCombatOwner = (owner, visual);
        return new OwnerScope(previous);
    }

    private sealed class OwnerScope((Player Player, NMerchantCharacter Visual)? previous) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _nonCombatOwner = previous;
        }
    }

    private static Player? MerchantOwner(NMerchantCharacter visual)
    {
        if (_nonCombatOwner is { } context && ReferenceEquals(context.Visual, visual)) return context.Player;
        var room = NMerchantRoom.Instance;
        if (room == null) return null;
        var players = AccessTools.Field(typeof(NMerchantRoom), "_players")?.GetValue(room) as List<Player>;
        if (players == null) return null;
        // PlayerVisuals identifies ownership; GetIndex counts unrelated/retiring siblings.
        var index = room.PlayerVisuals.ToList().FindIndex(node => ReferenceEquals(node, visual));
        return index >= 0 && index < players.Count ? players[index] : players.Count == 1 ? players[0] : null;
    }

    private static bool ResolveMerchantOwner(NMerchantCharacter __0, ref Player? __result)
    {
        __result = MerchantOwner(__0);
        return false;
    }

    private static bool AllowMerchantPresentation(object __instance, NMerchantCharacter __0)
    {
        var owner = MerchantOwner(__0);
        if (owner == null) return true; // native catalogue contexts keep their existing behavior
        var predicate = AccessTools.Field(__instance.GetType(), "_appliesTo")?.GetValue(__instance) as Func<Player?, bool>;
        return predicate?.Invoke(owner) ?? true;
    }

    private static bool AllowMerchantEvent(object[] __args, ref bool __result)
    {
        var profile = __args[0];
        var visual = Get(__args[1], "Node") as NMerchantCharacter;
        var owner = visual == null ? null : MerchantOwner(visual);
        if (owner == null)
        {
            if (Find(profile) == null) return true;
            __result = false;
            return false;
        }
        __result = (bool)AccessTools.Method(profile.GetType(), "AppliesTo", [typeof(Player)]).Invoke(profile, [owner])!;
        return false;
    }

    private static void RestoreNonCombatIdentity(Node __instance)
    {
        var canonical = Api.CanonicalScene(__instance.SceneFilePath);
        if (canonical != __instance.SceneFilePath) __instance.SceneFilePath = canonical;
    }

    private static void CaptureProfile(Type __0, object __1)
    {
        // Gameplay characters (Tiphera) keep their native framework selection and events.
        if (!Owners.TryGetValue(__0.Assembly, out var provider)) return;
        var id = Get(__1, "ProfileId") as string;
        var target = AccessTools.Method(__1.GetType(), "ResolveTargetCharacterType").Invoke(__1, null) as Type;
        if (id != null && target != null) Profiles[id] = new(provider, __1, target);
    }

    private static Binding? Find(object profile) => Get(profile, "ProfileId") is string id
        ? Profiles.GetValueOrDefault(id) : null;

    private static object? Get(object value, string property) => value.GetType().GetProperty(property, Members)?.GetValue(value);

    private static bool ProfileSelected(object __0, object[] __args, ref bool __result)
    {
        var binding = Find(__0);
        if (binding == null || !Api.Ready) return true;
        var player = __args.OfType<Player>().FirstOrDefault();
        using var scope = player == null || Api.IsPreview(player)
            ? null : Api.PlayerScope(player.NetId);
        var character = player?.Character ?? __args.OfType<CharacterModel>().FirstOrDefault();
        var provider = Api.DisplayedProvider(binding.Provider, character);
        __result = provider != null && provider.Equals(binding.Provider, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static bool CardArtEnabled(object __instance, ref bool __result)
    {
        var profile = AccessTools.Field(__instance.GetType(), "_profile")?.GetValue(__instance);
        if (profile == null || Find(profile) == null) return true;
        // Their declarative card_replacements.json is already in SC's card catalog.
        // Shared Enter/Inspect patches must not impose the character's bundled card art.
        __result = false;
        return false;
    }

    internal static bool OwnsSelection(object runtime, CharacterModel character)
    {
        var profile = AccessTools.Field(runtime.GetType(), "_profile")?.GetValue(runtime);
        return profile != null && Find(profile) is { } binding && binding.Target.IsInstanceOfType(character) &&
            binding.Provider.Equals(Api.DisplayedProvider(binding.Provider, character), StringComparison.OrdinalIgnoreCase);
    }

    private static void CaptureSelectionRuntime(object __instance)
    {
        if (!SelectionRuntimes.Any(value => ReferenceEquals(value, __instance))) SelectionRuntimes.Add(__instance);
    }

    internal static void ReapplySelection(Control screen, CharacterModel character, NCharacterSelectButton button)
    {
        try
        {
            if (Api.Ready && Api.GroupId(character) is { } group && ReportedGroups.Add(group) &&
                SkinDiscovery.MenuStatus(typeof(Api).Assembly, group) is { } status)
                BridgeLog.Info(status);
        }
        catch (Exception e) { BridgeLog.Warn("Menu check: " + e.GetBaseException().Message); }
        foreach (var runtime in SelectionRuntimes.ToArray())
        {
            try
            {
                var method = AccessTools.Method(runtime.GetType(), "ApplyScreenSelection");
                if (method?.GetParameters()[0].ParameterType.IsInstanceOfType(screen) == true)
                    method.Invoke(runtime, [screen, button, character]);
                else if (Api.IsSelectionScreen(screen) && !button.IsLocked &&
                    Api.SelectionBackground(screen) is { } host)
                {
                    // The shared framework already exposes its native mode event. Invoke only
                    // the selected profile: several skins can target the same character type.
                    var profile = AccessTools.Field(runtime.GetType(), "_profile")?.GetValue(runtime);
                    var binding = profile == null ? null : Find(profile);
                    var group = Api.GroupId(character);
                    if (binding != null && group != null && binding.Target.IsInstanceOfType(character) &&
                        string.Equals(binding.Provider, Api.CreatureProvider(group), StringComparison.OrdinalIgnoreCase))
                        ReapplyModeRuntime(runtime, screen, host, character);
                }
            }
            catch (Exception exception) { BridgeLog.Warn("[CZN兼容] 选角展示恢复失败：" + exception.GetBaseException().Message); }
        }
    }

    internal static bool ReapplyModeRuntime(object runtime, Control screen, Control host, CharacterModel character)
    {
        var eventType = runtime.GetType().Assembly.GetType("CznCore.Presentation.ModeSelectionBackground");
        var constructor = eventType?.GetConstructor(Members, null,
            [typeof(Control), typeof(Control), typeof(CharacterModel), typeof(bool)], null);
        var apply = eventType == null ? null : AccessTools.Method(runtime.GetType(), "ApplyModeBackground", [eventType]);
        if (constructor == null || apply == null) return false;
        var selection = constructor.Invoke([screen, host, character, true]);
        apply.Invoke(runtime, [selection]);
        return true;
    }

    // Resolve on each build. A wardrobe change keeps the SC provider and its
    // registered base profile, but Core supplies a different body for the menu.
    internal static string? OutfitBody(object profile, string provider)
    {
        if (!Bridge.Characters.TryGetValue(provider, out var entry)) return null;
        var resolved = AccessTools.Method(profile.GetType(), "For", [typeof(Player)])?.Invoke(profile, [null]);
        if (resolved == null || !Equals(Get(resolved, "ProfileId"), Get(profile, "ProfileId")) ||
            Get(resolved, "BodySkeletonDataPath") is not string path || path == entry.Body ||
            !path.StartsWith($"res://{provider}/", StringComparison.Ordinal) ||
            path.Contains("..") || path.Contains('\\') || !path.EndsWith(".tres", StringComparison.Ordinal)) return null;
        return path;
    }

    private static Resource? OutfitResource(object profile, string provider)
    {
        try
        {
            // Variant resources are in the author's mounted pack, outside the
            // switcher's canonical combat-body mapping.
            if (OutfitBody(profile, provider) is not { } path) return null;
            if (ResourceLoader.Exists(path) && ResourceLoader.Load<Resource>(path) is { } data &&
                data.GetClass() == "SpineSkeletonDataResource")
            {
                BridgeLog.Info("Preview outfit: " + path);
                return data;
            }
            BridgeLog.Warn("Missing preview outfit: " + path);
        }
        catch (Exception ex) { BridgeLog.Warn("Preview outfit: " + ex.GetBaseException().Message); }
        return null;
    }

    internal static bool ApplyPreviewBody(NCreatureVisuals visuals, CharacterModel character, string? groupId)
    {
        if (groupId == null) return false;
        var provider = Api.CreatureProvider(groupId);
        var binding = Profiles.Values.FirstOrDefault(b => b.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase) &&
            b.Target.IsInstanceOfType(character));
        if (binding == null || Get(binding.Profile, "BodySkeletonDataPath") is not string path) return false;
        // A fresh model only, before it enters the tree. Never replace a running Spine skeleton.
        if (visuals.IsInsideTree()) throw new InvalidOperationException("CZN 预览骨架必须在入树前绑定。");
        // NCreatureVisuals caches its current body in Ready, which has deliberately not
        // run yet. Resolve the fresh scene's sole Spine node instead of reading that cache.
        var sprites = Descendants(visuals).Where(n => n.GetClass().ToString() == "SpineSprite").ToArray();
        if (sprites.Length != 1) return false;
        var sprite = sprites[0];
        var resource = OutfitResource(binding.Profile, binding.Provider) ??
            Api.RuntimeResource(groupId, path, includeProviderDependencies: true);
        if (resource.GetClass().ToString() != "SpineSkeletonDataResource")
            throw new InvalidOperationException("CZN 预览骨架资源类型不正确：" + path);
        sprite.Set("skeleton_data_res", resource);
        return true;
    }

    private static IEnumerable<Node> Descendants(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
