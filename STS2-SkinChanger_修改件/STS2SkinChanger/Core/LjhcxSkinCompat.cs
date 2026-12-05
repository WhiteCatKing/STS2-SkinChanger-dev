using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

/// <summary>
/// 专用适配：LJHcX 的原生 DLL 角色皮肤（当前为苏罗薇 <c>SoloveyIroncladSkin</c>）。
/// <list type="bullet">
/// <item><description><b>识别依据</b>：清单满足 <c>HasDll &amp;&amp; PckPath == null</c> 且 <c>ResourceNamespaceId</c> 与已加载程序集简单名均为 <c>SoloveyIroncladSkin</c>（后续若同作者沿用同一契约发布其他角色包，再核对是否按契约特征探测扩展）。</description></item>
/// <item><description><b>为何需要专用适配</b>：该包无 <c>.pck</c> 资源包，美术资源加密内嵌于 DLL 并绕过原版 Spine 管线，自行通过 <c>Node2D.DrawMesh</c> 与内部 <c>SkinOptions</c>/<c>PlayerSkin</c>/<c>SkinVisibility</c> 管理展示，无法由通用 PCK/资源隔离机制接管。</description></item>
/// <item><description><b>未安装时零开销</b>：未加载目标程序集时，<c>AssemblyLoad</c> 仅做一次程序集名比对即返回，不安装任何 Harmony 补丁，目录注册与运行时入口均直接短路。</description></item>
/// <item><description><b>失败时整体回退</b>：安装任何补丁前一次性校验全部必需类型、方法与字段；缺项或打补丁抛错即整体撤销补丁、清空状态并记 <c>ModLog.Warn</c>，<c>SkinCatalog</c> 不列出该选项。头像与选人小模型预览按设计允许降级，降级与转译器 0 命中均记 <c>ModLog.Warn</c>。</description></item>
/// </list>
/// </summary>
internal static class LjhcxSkinCompat
{
    internal const string GroupId = "ironclad";
    private const string ProviderId = "SoloveyIroncladSkin";
    private static readonly Harmony Patches = new(Entry.ModId + ".ljhcx");
    private static readonly object Sync = new();
    private static readonly HashSet<Assembly> AttemptedAssemblies = [];
    private static bool _installed;
    private static bool _bound;
    private static object? _disabledProfile;
    private static Action<Control>? _refreshScreen;
    private static Func<bool>? _authorEnabled;
    private static Func<Texture2D, Texture2D>? _portrait;
    private static Action? _loadPreviewArt;
    private static ConstructorInfo? _previewConstructor;
    private static FieldInfo? _previewHeight;
    private static Action<NMerchantRoom, List<Player>>? _attachShopVisual;
    private static Action<List<Player>, Control>? _attachFakeMerchantVisual;
    private static readonly ConditionalWeakTable<Node, object> SelectionPreviews = new();
    [ThreadStatic] private static int _authorConfigReadDepth;

    internal static bool IsBound => _bound;

    internal static bool Matches(SkinModDescriptor mod) =>
        mod.HasDll && mod.PckPath == null &&
        mod.ResourceNamespaceId.Equals(ProviderId, StringComparison.OrdinalIgnoreCase);

    internal static bool CanSelect(SkinModDescriptor mod)
    {
        if (!Matches(mod)) return false;
        if (!_bound) TryBindLoadedAssemblies();
        return _bound;
    }

    internal static void Install()
    {
        lock (Sync)
        {
            if (_installed) return;
            _installed = true;
            AppDomain.CurrentDomain.AssemblyLoad += (_, args) => Bind(args.LoadedAssembly);
        }

        TryBindLoadedAssemblies();
    }

    private static void TryBindLoadedAssemblies()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) Bind(assembly);
    }

    private static void Bind(Assembly assembly)
    {
        if (assembly.GetName().Name != ProviderId) return;
        lock (Sync)
        {
            if (!AttemptedAssemblies.Add(assembly)) return;
            BindContractLocked(assembly, ProviderId);
        }
    }

    internal static bool BindContractForTesting(Assembly assembly, string typeNamespace)
    {
        lock (Sync)
        {
            return BindContractLocked(assembly, typeNamespace);
        }
    }

    internal static void ResetForTesting()
    {
        lock (Sync)
        {
            RollbackLocked();
            AttemptedAssemblies.Clear();
            _authorConfigReadDepth = 0;
        }
    }

    private static bool BindContractLocked(Assembly assembly, string typeNamespace)
    {
        // Phase 1: resolve and verify every required contract member before patching anything.
        Type? FindType(string name) => assembly.GetType(typeNamespace + "." + name, throwOnError: false);
        var missing = new List<string>();

        var profile = FindType("PlayerSkinProfile");
        var profileEnabled = profile == null ? null : AccessTools.PropertyGetter(profile, "Enabled");
        var profileConstructor = profile == null ? null : AccessTools.Constructor(profile, [typeof(bool)]);
        if (profile == null) missing.Add("PlayerSkinProfile");
        else
        {
            if (profileEnabled == null || profileEnabled.ReturnType != typeof(bool))
                missing.Add("PlayerSkinProfile.get_Enabled");
            if (profileConstructor == null)
                missing.Add("PlayerSkinProfile(bool)");
        }

        var skinOptions = FindType("SkinOptions");
        var localEnabled = skinOptions == null ? null : AccessTools.PropertyGetter(skinOptions, "Enabled");
        var saveOptions = skinOptions == null ? null : AccessTools.DeclaredMethod(skinOptions, "Save", System.Type.EmptyTypes);
        var setEnabled = skinOptions == null ? null : AccessTools.DeclaredMethod(skinOptions, "SetEnabled", [typeof(bool)]);
        if (skinOptions == null) missing.Add("SkinOptions");
        else
        {
            if (localEnabled == null || !localEnabled.IsStatic || localEnabled.ReturnType != typeof(bool))
                missing.Add("SkinOptions.get_Enabled");
            if (saveOptions == null)
                missing.Add("SkinOptions.Save()");
            if (setEnabled == null)
                missing.Add("SkinOptions.SetEnabled(bool)");
        }

        var modConfig = FindType("SoloveyModConfig");
        var configEnableSkin = modConfig == null ? null : AccessTools.PropertyGetter(modConfig, "EnableSkin");
        if (modConfig == null) missing.Add("SoloveyModConfig");
        else if (configEnableSkin == null || configEnableSkin.ReturnType != typeof(bool))
            missing.Add("SoloveyModConfig.get_EnableSkin");

        var playerSkin = FindType("PlayerSkin");
        var forPlayer = playerSkin == null ? null : AccessTools.DeclaredMethod(playerSkin, "For", [typeof(Player)]);
        if (playerSkin == null) missing.Add("PlayerSkin");
        else if (forPlayer == null || forPlayer.ReturnType != profile)
            missing.Add("PlayerSkin.For(Player)");

        var skinVisibility = FindType("SkinVisibility");
        var refreshScreen = skinVisibility == null ? null : AccessTools.DeclaredMethod(skinVisibility, "RefreshScreen", [typeof(Control)]);
        var refreshVisibility = skinVisibility == null ? null : AccessTools.DeclaredMethod(skinVisibility, "Refresh", System.Type.EmptyTypes);
        if (skinVisibility == null) missing.Add("SkinVisibility");
        else
        {
            if (refreshScreen == null || !refreshScreen.IsStatic) missing.Add("SkinVisibility.RefreshScreen(Control)");
            if (refreshVisibility == null || !refreshVisibility.IsStatic) missing.Add("SkinVisibility.Refresh()");
        }

        if (missing.Count > 0)
        {
            RollbackLocked();
            ModLog.Warn($"苏罗薇皮肤接口缺少必需成员（{string.Join("、", missing)}），已整体放弃接管。");
            return false;
        }

        // Phase 2: resolve degradable presentation members upfront and warn explicitly on any gap.
        var entryType = FindType("Entry");
        var portraitMethod = entryType == null ? null : AccessTools.DeclaredMethod(entryType, "Portrait", [typeof(Texture2D)]);
        if (portraitMethod == null || !portraitMethod.IsStatic || portraitMethod.ReturnType != typeof(Texture2D))
        {
            portraitMethod = null;
            ModLog.Warn("苏罗薇选人头像接口不可用（Entry.Portrait 缺失或签名不符），选人头像将降级为默认图标。");
        }

        var combatIdleType = FindType("SoloveyCombatIdle");
        var loadPreviewArtMethod = combatIdleType == null
            ? null
            : AccessTools.DeclaredMethod(combatIdleType, "Load", System.Type.EmptyTypes);
        var previewType = FindType("SoloveyShopIdle");
        var previewConstructor = previewType == null ? null : AccessTools.Constructor(previewType, System.Type.EmptyTypes);
        var previewHeight = previewType == null ? null : AccessTools.DeclaredField(previewType, "Height");
        var updatePreview = previewType == null ? null : AccessTools.DeclaredMethod(previewType, "_Process", [typeof(double)]);

        var previewReady = loadPreviewArtMethod != null &&
                           loadPreviewArtMethod.IsStatic &&
                           previewConstructor != null &&
                           previewHeight != null &&
                           previewType != null &&
                           typeof(Node2D).IsAssignableFrom(previewType);
        if (!previewReady)
        {
            loadPreviewArtMethod = null;
            previewConstructor = null;
            previewHeight = null;
            updatePreview = null;
            ModLog.Warn("苏罗薇选人小模型预览接口不完整（SoloveyCombatIdle.Load / SoloveyShopIdle 缺失），小模型预览已降级关闭。");
        }
        else if (updatePreview == null)
        {
            ModLog.Warn("苏罗薇预览待机切换入口（SoloveyShopIdle._Process）缺失，选人小模型将保留原作者默认待机动作。");
        }

        var shopPatchType = FindType("SoloveyShopIdlePatch");
        var shopPostfix = shopPatchType == null
            ? null
            : AccessTools.DeclaredMethod(shopPatchType, "Postfix", [typeof(NMerchantRoom), typeof(List<Player>)]);
        if (shopPostfix == null || !shopPostfix.IsStatic)
        {
            shopPostfix = null;
            ModLog.Warn("苏罗薇商店热切接口缺失（SoloveyShopIdlePatch.Postfix），商店内切回苏罗薇将无法自动重挂。");
        }

        var fakeMerchantPatchType = FindType("SoloveyFakeMerchantPatch");
        var fakeMerchantPostfix = fakeMerchantPatchType == null
            ? null
            : AccessTools.DeclaredMethod(fakeMerchantPatchType, "Postfix", [typeof(List<Player>), typeof(Control)]);
        if (fakeMerchantPostfix == null || !fakeMerchantPostfix.IsStatic)
        {
            fakeMerchantPostfix = null;
            ModLog.Warn("苏罗薇假商人热切接口缺失（SoloveyFakeMerchantPatch.Postfix），假商人场景切回苏罗薇将无法自动重挂。");
        }

        // Phase 3: install all patches atomically; any failure unpatches everything and clears state.
        try
        {
            var disabledProfile = profileConstructor!.Invoke([false]);
            var refreshDelegate = refreshScreen!.CreateDelegate<Action<Control>>();
            var authorEnabledDelegate = localEnabled!.CreateDelegate<Func<bool>>();
            var portraitDelegate = portraitMethod?.CreateDelegate<Func<Texture2D, Texture2D>>();
            var loadPreviewArtDelegate = loadPreviewArtMethod?.CreateDelegate<Action>();
            var attachShopDelegate = shopPostfix?.CreateDelegate<Action<NMerchantRoom, List<Player>>>();
            var attachFakeMerchantDelegate = fakeMerchantPostfix?.CreateDelegate<Action<List<Player>, Control>>();

            Patches.Patch(profileEnabled!, prefix: Callback(nameof(AllowProfile)));
            Patches.Patch(localEnabled!, postfix: Callback(nameof(FilterLocalAppearance)));
            Patches.Patch(forPlayer!, postfix: Callback(nameof(FilterPlayerProfile)));

            // Let the author's config UI and persistence read the raw SkinOptions.Enabled value
            // even while another Ironclad skin is selected in Skin Changer, while suspending that
            // bypass during SkinVisibility.Refresh so toggling config does not leak visuals.
            var enterConfig = Callback(nameof(EnterAuthorConfigRead));
            var exitConfig = Callback(nameof(ExitAuthorConfigRead));
            Patches.Patch(saveOptions!, prefix: enterConfig, finalizer: exitConfig);
            Patches.Patch(setEnabled!, prefix: enterConfig, finalizer: exitConfig);
            Patches.Patch(configEnableSkin!, prefix: enterConfig, finalizer: exitConfig);
            Patches.Patch(
                refreshVisibility!,
                prefix: Callback(nameof(SuspendAuthorConfigRead)),
                finalizer: Callback(nameof(RestoreAuthorConfigRead)));

            if (updatePreview != null)
                Patches.Patch(updatePreview, transpiler: Callback(nameof(UseCombatIdleForSelectionPreview)));

            _disabledProfile = disabledProfile;
            _refreshScreen = refreshDelegate;
            _authorEnabled = authorEnabledDelegate;
            _portrait = portraitDelegate;
            _loadPreviewArt = loadPreviewArtDelegate;
            _previewConstructor = previewConstructor;
            _previewHeight = previewHeight;
            _attachShopVisual = attachShopDelegate;
            _attachFakeMerchantVisual = attachFakeMerchantDelegate;
            _bound = true;
            ModLog.Info("已接入苏罗薇的本机和逐玩家皮肤选择。");
            return true;
        }
        catch (Exception exception)
        {
            RollbackLocked();
            ModLog.Warn("苏罗薇皮肤接口未能安装，已整体回退：" + exception.GetBaseException().Message);
            return false;
        }
    }

    private static void RollbackLocked()
    {
        Patches.UnpatchAll(Patches.Id);
        _bound = false;
        _disabledProfile = null;
        _refreshScreen = null;
        _authorEnabled = null;
        _portrait = null;
        _loadPreviewArt = null;
        _previewConstructor = null;
        _previewHeight = null;
        _attachShopVisual = null;
        _attachFakeMerchantVisual = null;
    }

    private static HarmonyMethod Callback(string name) => new(typeof(LjhcxSkinCompat), name);

    private static bool AllowsSelection(string selection) =>
        selection.Equals(ProviderId, StringComparison.OrdinalIgnoreCase);

    private static void EnterAuthorConfigRead() => _authorConfigReadDepth++;

    private static void ExitAuthorConfigRead()
    {
        if (_authorConfigReadDepth > 0) _authorConfigReadDepth--;
    }

    private static void SuspendAuthorConfigRead(out int __state)
    {
        __state = _authorConfigReadDepth;
        _authorConfigReadDepth = 0;
    }

    private static void RestoreAuthorConfigRead(int __state) => _authorConfigReadDepth = __state;

    private static void FilterLocalAppearance(ref bool __result)
    {
        if (_authorConfigReadDepth > 0) return;
        __result &= AllowsSelection(SkinService.GetDisplayedSelection(GroupId));
    }

    internal static bool ReadAuthorEnabled()
    {
        if (_authorEnabled == null) return false;
        _authorConfigReadDepth++;
        try
        {
            return _authorEnabled();
        }
        finally
        {
            _authorConfigReadDepth--;
        }
    }

    private static void FilterPlayerProfile(Player? __0, ref object __result)
    {
        if (__0 == null) return;
        if (__0.Character is not Ironclad ||
            !AllowsSelection(MultiplayerSkinSync.GetSelectionForCreature(__0.Creature, GroupId)))
            __result = _disabledProfile!;
    }

    private static bool AllowProfile(object __instance, ref bool __result)
    {
        if (!ReferenceEquals(__instance, _disabledProfile)) return true;
        __result = false;
        return false;
    }

    private static bool ShowsSelection(string? groupId) =>
        groupId == GroupId && AllowsSelection(SkinService.GetDisplayedSelection(GroupId)) &&
        ReadAuthorEnabled();

    internal static Texture2D? GetSelectionPortrait(string groupId, string characterId, bool locked)
    {
        if (locked || _portrait == null || !ShowsSelection(groupId)) return null;
        var original = SkinService.LoadCharacterSelectIcon(characterId, locked: false);
        return original == null ? null : _portrait(original);
    }

    internal static void ApplySelectionPreview(NCreatureVisuals visuals, string? groupId)
    {
        if (_loadPreviewArt == null || _previewConstructor == null || _previewHeight == null ||
            !ShowsSelection(groupId)) return;

        // Use the author's ambient actor. It owns its mesh and lifetime without joining
        // combat, creating attack effects, or requiring a real Player.RunState.
        _loadPreviewArt();
        var actor = (Node2D)_previewConstructor.Invoke(null);
        try
        {
            var bounds = visuals.Bounds;
            actor.Name = "SoloveyShopIdle";
            actor.Position = new Vector2(bounds.Position.X + bounds.Size.X * 0.5f,
                bounds.Position.Y + bounds.Size.Y);
            _previewHeight.SetValue(actor, bounds.Size.Y / 1.3f);
            SelectionPreviews.Add(actor, new object());
            visuals.AddChild(actor);
        }
        catch
        {
            actor.QueueFree();
            throw;
        }
    }

    // The author uses the same renderer in shops. Change only the clip for an instance
    // created by the selection preview, preserving the author's shop pose and draw code.
    private static IEnumerable<CodeInstruction> UseCombatIdleForSelectionPreview(
        IEnumerable<CodeInstruction> instructions)
    {
        var resolve = AccessTools.DeclaredMethod(typeof(LjhcxSkinCompat), nameof(ResolvePreviewClip));
        var matched = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.opcode != OpCodes.Ldstr || !Equals(instruction.operand, "DAMAGE_STUN")) continue;
            matched++;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, resolve);
        }

        if (matched == 0)
            ModLog.Warn("苏罗薇选人预览动作替换未命中 DAMAGE_STUN，选人小模型将保留原作者默认动作。");
    }

    private static string ResolvePreviewClip(string clip, Node actor) =>
        SelectionPreviews.TryGetValue(actor, out _) ? "ASTAND" : clip;

    internal static void ClearPreviousSelectionPresentation(Control screen, string groupId)
    {
        if (groupId != GroupId || AllowsSelection(SkinService.GetDisplayedSelection(GroupId))) return;
        // Run the author's deactivation before the new skin restores its own title and scene.
        try { _refreshScreen?.Invoke(screen); }
        catch (Exception exception) { ModLog.Warn("清理苏罗薇选角外观失败：" + exception.GetBaseException().Message); }
    }

    /// <summary>
    /// 商店内通过 Esc → 角色外观热切玩家模型时，<c>TryRefreshLocalPlayer</c> 会销毁旧的
    /// <c>NMerchantCharacter</c> 并创建新节点，不会再次触发 <c>NMerchantRoom.AfterRoomIsLoaded</c>。
    /// 切回苏罗薇时在此重放作者的 <c>SoloveyShopIdlePatch.Postfix</c>，使新节点重新挂载 <c>SoloveyShopIdle</c>。
    /// </summary>
    internal static void RefreshMerchantRoomVisual(NMerchantRoom room, Player player, string groupId)
    {
        if (!_bound || _attachShopVisual == null || player.Character is not Ironclad || !ShowsSelection(groupId))
            return;
        try { _attachShopVisual(room, [player]); }
        catch (Exception exception) { ModLog.Warn("刷新苏罗薇商店外观失败：" + exception.GetBaseException().Message); }
    }

    /// <summary>
    /// 假商人事件房间内热切玩家模型时，<c>RefreshFakeMerchant</c> 会替换 <c>NCreatureVisuals</c>，
    /// 不会再次触发 <c>NFakeMerchant.AfterRoomIsLoaded</c>。切回苏罗薇时在此重放作者挂载入口。
    /// </summary>
    internal static void RefreshFakeMerchantVisual(Player player, NCreatureVisuals visual)
    {
        if (!_bound || _attachFakeMerchantVisual == null || player.Character is not Ironclad ||
            !ShowsSelection(GroupId) || visual.GetParent() is not Control container)
            return;
        var players = player.RunState?.Players?.ToList();
        if (players == null || players.Count == 0) return;
        try { _attachFakeMerchantVisual(players, container); }
        catch (Exception exception) { ModLog.Warn("刷新苏罗薇假商人外观失败：" + exception.GetBaseException().Message); }
    }
}
