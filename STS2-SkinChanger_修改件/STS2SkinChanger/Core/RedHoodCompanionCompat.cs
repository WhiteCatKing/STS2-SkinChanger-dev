using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Godot;
using STS2SkinChanger.Ui;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace STS2SkinChanger.Core;

internal static class RedHoodCompanionCompat
{
    private const string NecrobinderProvider = "RedHoodNecrobinder";
    private const string AuthorNamespace = "RedHoodNecrobinder";
    internal const string AuthorRestPoroNode = "PoroRestSkin";
    private static StringName? _authorPoroSuppressedMeta;
    private static StringName AuthorPoroSuppressedMeta => _authorPoroSuppressedMeta ??= new("sts2sc_redhood_author_poro_suppressed");
    private static StringName? _restoredOstyForSuppressedPoroMeta;
    private static StringName RestoredOstyForSuppressedPoroMeta => _restoredOstyForSuppressedPoroMeta ??= new("sts2sc_redhood_restored_osty_visible");
    private static readonly Harmony Patcher = new(Entry.ModId + ".redhood-companion");
    private static readonly ConditionalWeakTable<NMerchantCharacter, Player> MerchantOwners = new();
    private static readonly FieldInfo? MerchantPlayersField =
        AccessTools.Field(typeof(NMerchantRoom), "_players");
    private static readonly Dictionary<Assembly, Registration> RegisteredByAssembly = [];
    private static readonly Dictionary<string, Registration> RegisteredByProvider = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record Registration(string ProviderId, string? GroupId, Assembly Assembly, MethodInfo DecorateMethod, string SelectScene, MethodInfo[] PatchedMethods);

    private sealed class DecorateScopeState(IDisposable? selectionScope, IDisposable? variantScope) : IDisposable { public void Dispose() { variantScope?.Dispose(); selectionScope?.Dispose(); } }

    internal static void BindMerchantOwner(NMerchantCharacter? visual, Player? player) { if (visual != null && player != null) MerchantOwners.AddOrUpdate(visual, player); }

    internal static void ApplyInitialLocalAppearance(string providerId)
    {
        if (RegisteredByProvider.TryGetValue(providerId, out var reg) && reg.GroupId is { } groupId &&
            SkinService.GetSelectedRuntimeProvider(groupId) == providerId &&
            SkinService.GetDisplayedSelection(groupId) == SkinService.Config.GetSelection(groupId))
            ManualCharacterVariantBridge.ApplyLocalChoice(groupId);
    }

    internal static void Prepare(Assembly assembly) => Prepare(assembly.GetName().Name ?? string.Empty, groupId: null, assembly);

    internal static void Prepare(string providerId, string? groupId, Assembly assembly)
    {
        if (string.IsNullOrWhiteSpace(providerId)) return;
        var resolvedGroupId = groupId ?? (providerId.Equals(NecrobinderProvider, StringComparison.OrdinalIgnoreCase) ? "necrobinder" : null);
        var modType = ResolveAuthorType(assembly, providerId, "Mod");
        var decorate = ResolveStaticMethod(modType, "Decorate", [typeof(Node), typeof(string)], typeof(void));
        var attachCombat = ResolveStaticMethod(modType, "AttachCombat", [typeof(NCreature)], typeof(void));
        var nativePrefix = ResolveStaticMethod(ResolveAuthorType(assembly, providerId, "NativeCreatureVisuals"), "Prefix", [typeof(Creature), typeof(NCreatureVisuals).MakeByRefType()], typeof(bool));
        if (decorate == null || attachCombat == null || nativePrefix == null) return;

        RegisteredByAssembly[assembly] = RegisteredByProvider[providerId] =
            new Registration(providerId, resolvedGroupId, assembly, decorate, $"res://{providerId}/portraits/selection.tscn", [nativePrefix, attachCombat, decorate]);
        Patch(nativePrefix, nameof(AllowVisualFactoryWithMethod), nameof(KeepNativeVisualFactoryResultWithMethod));
        Patch(attachCombat, nameof(AllowCombatActorWithMethod));
        Patch(decorate, nameof(AllowRestSiteActor), nameof(AfterRestSiteDecorate), nameof(CleanupDecorateScope));
    }

    internal static void UnregisterForTests(Assembly assembly)
    {
        if (!RegisteredByAssembly.Remove(assembly, out var reg)) return;
        if (RegisteredByProvider.TryGetValue(reg.ProviderId, out var cur) && ReferenceEquals(cur.Assembly, assembly)) RegisteredByProvider.Remove(reg.ProviderId);
        foreach (var m in reg.PatchedMethods) Patcher.Unpatch(m, HarmonyPatchType.All, Patcher.Id);
    }

    internal static void DecorateSelectBackground(Control background, string groupId)
    {
        if (SkinService.GetSelectedRuntimeProvider(groupId) is not { } provider ||
            ManagedSkinModLoader.GetActiveProviderAssembly(provider) is not { } asm ||
            !RegisteredByAssembly.TryGetValue(asm, out var reg) || !reg.ProviderId.Equals(provider, StringComparison.OrdinalIgnoreCase) ||
            background.SceneFilePath != reg.SelectScene) return;
        reg.DecorateMethod.Invoke(null, [background, reg.SelectScene]);
    }

    private static Type? ResolveAuthorType(Assembly assembly, string providerId, string typeName) =>
        assembly.GetType($"{AuthorNamespace}.{typeName}") ?? assembly.GetType($"{providerId}.{typeName}");

    private static MethodInfo? ResolveStaticMethod(Type? type, string name, Type[] args, Type returnType) =>
        type != null && AccessTools.DeclaredMethod(type, name, args) is { IsStatic: true } m && m.ReturnType == returnType ? m : null;

    private static void Patch(MethodInfo method, string prefix, string? postfix = null, string? finalizer = null)
    {
        if (Harmony.GetPatchInfo(method)?.Owners.Contains(Patcher.Id) == true) return;
        Patcher.Patch(method, prefix: new HarmonyMethod(typeof(RedHoodCompanionCompat), prefix),
            postfix: postfix == null ? null : new HarmonyMethod(typeof(RedHoodCompanionCompat), postfix),
            finalizer: finalizer == null ? null : new HarmonyMethod(typeof(RedHoodCompanionCompat), finalizer));
    }

    internal static bool UsesIndependentOsty(Creature creature) =>
        creature.Monster is Osty && creature.PetOwner != null && MultiplayerSkinSync.HasIndependentOsty(creature);

    private static string ResolveProviderId(MethodBase? method) =>
        method?.DeclaringType?.Assembly is { } asm && RegisteredByAssembly.TryGetValue(asm, out var reg) ? reg.ProviderId : NecrobinderProvider;

    private static bool AllowVisualFactory(Creature __0, ref bool __result) => AllowVisualFactoryWithMethod(__0, null, ref __result);

    private static bool AllowVisualFactoryWithMethod(Creature __0, MethodBase? __originalMethod, ref bool __result)
    {
        if (MultiplayerSkinSync.DoesProviderOwnCreatureVisual(ResolveProviderId(__originalMethod), __0)) return true;
        __result = true; return false;
    }

    private static void KeepNativeVisualFactoryResultWithMethod(Creature __0, bool __result, NCreatureVisuals __1, MethodBase? __originalMethod)
    {
        if (!__result && __1 != null) ContextualSkinControls.MarkManagedCombatVisual(__1, __0, ResolveProviderId(__originalMethod));
    }

    // Deferred author callbacks (SceneTree.NodeAdded -> CallDeferred("Decorate")) run after any
    // instantiation scope has exited. Resolve the actual owning player for both rest-site and
    // merchant character nodes, enter that player's selection + variant scopes, and check ownership.
    private static bool AllowRestSiteActor(Node __0, MethodBase __originalMethod, out IDisposable? __state)
    {
        __state = null;
        if (__0 is not NRestSiteCharacter and not NMerchantCharacter) return true;
        var player = ResolveRoomActorPlayer(__0);
        if (player == null) return true;

        var assembly = __originalMethod.DeclaringType!.Assembly;
        var selectionScope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        try
        {
            var group = ContextualSkinControls.FindGroup(player.Character.Id.Entry, player.Character.GetType().Name);
            var selectedProvider = group != null ? SkinService.GetSelectedRuntimeProvider(group.Id) : null;
            var allow = selectedProvider != null && ManagedSkinModLoader.IsProviderAssemblyFor(selectedProvider, assembly);
            if (MultiplayerSkinSync.IsMultiplayerSession || player.RunState?.Players?.Count > 1)
            {
                var prov = RegisteredByAssembly.TryGetValue(assembly, out var reg) ? reg.ProviderId : assembly.GetName().Name;
                ModLog.Info($"RedHood非战斗装饰检查: provider={prov}, netId={player.NetId}, allow={allow}, node={SafeNodeText(__0, n => n.Name.ToString())}, nodeScene={SafeNodeText(__0, n => n.SceneFilePath)}, parent={SafeNodeText(__0, n => n.GetParent()?.Name.ToString())}");
            }
            if (!allow) { selectionScope?.Dispose(); return false; }

            __state = new DecorateScopeState(selectionScope, group != null ? ManualCharacterVariantBridge.BeginScope(group.Id) : null);
            return true;
        }
        catch { selectionScope?.Dispose(); throw; }
    }

    private static Exception? CleanupDecorateScope(Exception? __exception, IDisposable? __state) { __state?.Dispose(); return __exception; }

    internal static string SafeNodeText(Node? node, Func<Node, string?> getter)
    {
        if (node == null || node.NativeInstance == IntPtr.Zero) return "<unmounted>";
        try { return getter(node) ?? "<null>"; } catch { return "<unmounted>"; }
    }

    internal static bool AllowRoomActorForPlayer(Player player, Assembly providerAssembly)
    {
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(player.NetId, player.Character);
        var group = ContextualSkinControls.FindGroup(
            player.Character.Id.Entry,
            player.Character.GetType().Name);
        return group != null &&
               SkinService.GetSelectedRuntimeProvider(group.Id) is { } providerId &&
               ManagedSkinModLoader.IsProviderAssemblyFor(providerId, providerAssembly);
    }

    private static Player? ResolveRoomActorPlayer(Node node)
    {
        if (node is NRestSiteCharacter rest)
        {
            return rest.Player;
        }

        if (node is NMerchantCharacter merchant)
        {
            if (MerchantOwners.TryGetValue(merchant, out var bound))
            {
                return bound;
            }

            try
            {
                if (NMerchantRoom.Instance is { } room &&
                    MerchantPlayersField?.GetValue(room) is List<Player> players &&
                    players.Count > 0)
                {
                    var index = room.PlayerVisuals.ToList().FindIndex(candidate => ReferenceEquals(candidate, merchant));
                    if (index >= 0 && index < players.Count)
                    {
                        return players[index];
                    }

                    if (players.Count == 1)
                    {
                        return players[0];
                    }
                }
            }
            catch
            {
                // Non-live room contexts (e.g. compendium preview) fall through to default allow.
            }
        }

        return null;
    }

    internal interface IAuthorRestPoroHost
    {
        bool HasAuthorPoro { get; }
        bool AuthorPoroVisible { get; set; }
        bool AuthorPoroSuppressed { get; set; }
        bool HasOriginalOsty { get; }
        bool OriginalOstyVisible { get; set; }
        bool RestoredOstyForSuppressedPoro { get; set; }
    }

    internal static bool HasAuthorRestPoro(NRestSiteCharacter character) =>
        GodotObject.IsInstanceValid(character) &&
        character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode) != null;

    /// <summary>
    /// Returns true when the Necrobinder's rest-site companion is decoupled from the owner's body
    /// skin (explicit "Game default", Tom, independent Poro, another Osty pack, or Osty impostor),
    /// meaning RedHood's own author rest-site Poro (<c>PoroRestSkin</c>) must be suppressed while
    /// keeping RedHood's Necrobinder body intact.
    /// </summary>
    internal static bool ShouldSuppressAuthorRestPoro(
        bool isNecrobinder,
        bool companionSelectionDecoupled,
        string? ostySelection,
        string? localProviderVariantId,
        string? localImpostorSkinId)
    {
        if (!isNecrobinder)
        {
            return false;
        }

        if (companionSelectionDecoupled ||
            !string.IsNullOrWhiteSpace(localImpostorSkinId) ||
            !string.IsNullOrWhiteSpace(localProviderVariantId))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(ostySelection) &&
               !ostySelection.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
               !ostySelection.Equals(NecrobinderProvider, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool ShouldSuppressAuthorRestPoroForOwner(Player? owner)
    {
        if (owner?.Character is not Necrobinder)
        {
            return false;
        }

        var resolved = MultiplayerSkinSync.ResolveCompanionSelection(owner, "osty", creature: null);
        if (resolved.IsIndependentCompanion)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(resolved.ResourceOptionId) &&
               !resolved.ResourceOptionId.Equals(Catalog.SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase) &&
               !resolved.ResourceOptionId.Equals(NecrobinderProvider, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Suppresses or restores RedHood's author rest-site Poro (<c>PoroRestSkin</c>) and its
    /// counterpart visibility on the vanilla <c>Osty</c> node without affecting RedHood's body.
    /// </summary>
    internal static void ReconcileAuthorRestPoro(
        IAuthorRestPoroHost host,
        bool suppressAuthorPoro,
        bool hasSwitcherActor)
    {
        if (!host.HasAuthorPoro)
        {
            return;
        }

        if (suppressAuthorPoro)
        {
            if (host.AuthorPoroVisible || !host.AuthorPoroSuppressed)
            {
                host.AuthorPoroVisible = false;
                host.AuthorPoroSuppressed = true;
            }

            if (!hasSwitcherActor && host.HasOriginalOsty && !host.OriginalOstyVisible)
            {
                host.OriginalOstyVisible = true;
                host.RestoredOstyForSuppressedPoro = true;
            }
            return;
        }

        if (host.AuthorPoroSuppressed)
        {
            host.AuthorPoroSuppressed = false;
            host.AuthorPoroVisible = true;
        }

        if (host.RestoredOstyForSuppressedPoro)
        {
            host.RestoredOstyForSuppressedPoro = false;
            if (!hasSwitcherActor && host.HasOriginalOsty)
            {
                host.OriginalOstyVisible = false;
            }
        }
    }

    internal static void ReconcileRestSiteCompanion(
        NRestSiteCharacter character,
        bool suppressAuthorPoro,
        bool hasSwitcherActor)
    {
        if (!GodotObject.IsInstanceValid(character))
        {
            return;
        }

        ReconcileAuthorRestPoro(new RestSiteAuthorPoroHost(character), suppressAuthorPoro, hasSwitcherActor);
    }

    private static void AfterRestSiteDecorate(Node __0, bool __runOriginal)
    {
        if (!__runOriginal || __0 is not NRestSiteCharacter restCharacter ||
            !GodotObject.IsInstanceValid(restCharacter))
        {
            return;
        }

        try
        {
            using var scope = restCharacter.Player == null
                ? null
                : MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(
                    restCharacter.Player.NetId,
                    restCharacter.Player.Character);
            RestSiteCompanionCoordinator.BindCharacter(restCharacter);
        }
        catch (Exception error)
        {
            CombatAppearanceBoundary.Warn("RedHood RestSite Companion", error);
        }
    }

    private sealed class RestSiteAuthorPoroHost(NRestSiteCharacter character) : IAuthorRestPoroHost
    {
        private CanvasItem? AuthorPoro => character.GetNodeOrNull<CanvasItem>(AuthorRestPoroNode);
        private CanvasItem? OriginalOsty => character.GetNodeOrNull<CanvasItem>("Osty");

        public bool HasAuthorPoro => AuthorPoro != null;

        public bool AuthorPoroVisible
        {
            get => AuthorPoro?.Visible ?? false;
            set
            {
                if (AuthorPoro is { } poro)
                {
                    poro.Visible = value;
                }
            }
        }

        public bool AuthorPoroSuppressed
        {
            get => AuthorPoro is { } poro && poro.HasMeta(AuthorPoroSuppressedMeta) &&
                   poro.GetMeta(AuthorPoroSuppressedMeta).AsBool();
            set
            {
                if (AuthorPoro is not { } poro)
                {
                    return;
                }

                if (value)
                {
                    poro.SetMeta(AuthorPoroSuppressedMeta, true);
                }
                else if (poro.HasMeta(AuthorPoroSuppressedMeta))
                {
                    poro.RemoveMeta(AuthorPoroSuppressedMeta);
                }
            }
        }

        public bool HasOriginalOsty => OriginalOsty != null;

        public bool OriginalOstyVisible
        {
            get => OriginalOsty?.Visible ?? false;
            set
            {
                if (OriginalOsty is { } osty)
                {
                    osty.Visible = value;
                }
            }
        }

        public bool RestoredOstyForSuppressedPoro
        {
            get => OriginalOsty is { } osty && osty.HasMeta(RestoredOstyForSuppressedPoroMeta) &&
                   osty.GetMeta(RestoredOstyForSuppressedPoroMeta).AsBool();
            set
            {
                if (OriginalOsty is not { } osty)
                {
                    return;
                }

                if (value)
                {
                    osty.SetMeta(RestoredOstyForSuppressedPoroMeta, true);
                }
                else if (osty.HasMeta(RestoredOstyForSuppressedPoroMeta))
                {
                    osty.RemoveMeta(RestoredOstyForSuppressedPoroMeta);
                }
            }
        }
    }

    private static bool AllowCombatActor(NCreature __0) =>
        AllowCombatActorWithMethod(__0, null);

    private static bool AllowCombatActorWithMethod(NCreature __0, MethodBase? __originalMethod) =>
        MultiplayerSkinSync.DoesProviderOwnCreatureVisual(ResolveProviderId(__originalMethod), __0?.Entity);
}
