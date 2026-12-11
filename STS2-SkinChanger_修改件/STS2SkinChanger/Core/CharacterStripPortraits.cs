using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace STS2SkinChanger.Core;

// Portraits belong to each saved character selection, not the currently focused runtime.
// Read only icon getter/Init contracts (including icon Prefix/Postfix); never initialize a
// provider or replay SelectCharacter.
internal static class CharacterStripPortraits
{
    internal sealed record Callback(MethodInfo Method, MethodBase Target, int Priority, bool IsPrefix = false);
    private static readonly Dictionary<Assembly, Callback[]> Contracts = new();
    private static readonly object ExternalProviderLock = new();
    private static readonly Dictionary<string, (string GroupId, Assembly Assembly)> ExternalPortraitProviders =
        new(StringComparer.OrdinalIgnoreCase);

    internal static void RegisterExternalPortraitProvider(string providerId, string groupId, Assembly assembly)
    {
        if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(groupId)) return;
        lock (ExternalProviderLock) ExternalPortraitProviders[providerId] = (groupId, assembly);
    }

    internal static void UnregisterExternalPortraitProvider(string providerId, Assembly? expectedAssembly = null)
    {
        if (string.IsNullOrWhiteSpace(providerId)) return;
        lock (ExternalProviderLock)
            if (expectedAssembly == null || (ExternalPortraitProviders.TryGetValue(providerId, out var e) && ReferenceEquals(e.Assembly, expectedAssembly)))
                ExternalPortraitProviders.Remove(providerId);
    }

    internal static bool TryResolveExternalPortraitProvider(
        string groupId, string? selection, out string providerId, out Assembly assembly)
    {
        if (!string.IsNullOrWhiteSpace(groupId) && !string.IsNullOrWhiteSpace(selection))
        {
            lock (ExternalProviderLock)
                if (ExternalPortraitProviders.TryGetValue(selection, out var e) && e.GroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase))
                {
                    providerId = selection;
                    assembly = e.Assembly;
                    return true;
                }
        }
        providerId = string.Empty;
        assembly = null!;
        return false;
    }

    internal static Callback[] ReadContracts(Assembly assembly)
    {
        if (Contracts.TryGetValue(assembly, out var cached)) return cached;
        var result = new List<Callback>();
        foreach (var type in assembly.GetTypes()) result.AddRange(ReadTypeContracts(type));
        return Contracts[assembly] = result
            .OrderByDescending(c => c.IsPrefix)
            .ThenByDescending(c => c.Priority)
            .ToArray();
    }

    internal static List<Callback> ReadTypeContracts(Type type)
    {
        var result = new List<Callback>();
        foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var isPrefix = method.IsDefined(typeof(HarmonyPrefix)) || method.Name == "Prefix";
            var isPostfix = method.IsDefined(typeof(HarmonyPostfix)) || method.Name == "Postfix";
            if (!isPrefix && !isPostfix) continue;
            if (isPrefix && method.ReturnType != typeof(void) && method.ReturnType != typeof(bool)) continue;

            var info = HarmonyMethodExtensions.GetMergedFromType(type)
                .Merge(HarmonyMethodExtensions.GetMergedFromMethod(method));
            var parameters = method.GetParameters();
            var getter = parameters.Any(p => p.Name == "__result" && p.ParameterType.IsByRef &&
                typeof(Texture2D).IsAssignableFrom(p.ParameterType.GetElementType()));
            var targets = new List<MethodBase>();
            if (!isPrefix && info.declaringType == typeof(NCharacterSelectButton) && info.methodName == "Init")
                targets.Add(AccessTools.Method(typeof(NCharacterSelectButton), "Init"));
            if (getter && info.declaringType == typeof(CharacterModel))
            {
                var name = info.methodName;
                if (info.methodType == MethodType.Getter) name = "get_" + name;
                if (IsSupportedIconGetter(name))
                    targets.Add(AccessTools.Method(typeof(CharacterModel), name));
            }
            // A button-portrait postfix may also name its targets through TargetMethods
            // (BlueWitchNecrobinder.SelectionPortraitPatch: Init and four lock/saturation methods).
            // NCharacterSelectButton.Init stays strictly Postfix-only.
            var buttonPostfix = !isPrefix && parameters.Any(p => p.Name == "__instance" && p.ParameterType != typeof(object) &&
                p.ParameterType.IsAssignableFrom(typeof(NCharacterSelectButton)));
            // Harmony's explicit TargetMethods contract is used by packed/embedded icon skins.
            // Only inspect it for a texture-result or button postfix, never unrelated gameplay patch classes.
            if ((getter || buttonPostfix) && info.declaringType == null &&
                AccessTools.DeclaredMethod(type, "TargetMethods", Type.EmptyTypes) is { } resolver &&
                resolver.IsStatic && typeof(IEnumerable<MethodBase>).IsAssignableFrom(resolver.ReturnType))
            {
                try
                {
                    if (resolver.Invoke(null, null) is IEnumerable<MethodBase> originals)
                        targets.AddRange(originals.Where(t => t != null && (getter
                            ? t.DeclaringType == typeof(CharacterModel) &&
                              IsSupportedIconGetter(t.Name)
                            : !isPrefix && t.DeclaringType == typeof(NCharacterSelectButton) && t.Name == "Init")));
                }
                catch (Exception e) { ModLog.Warn("读取头像声明失败：" + e.GetBaseException().Message); }
            }
            result.AddRange(targets.Distinct().Select(t => new Callback(method, t,
                info.priority < 0 ? Priority.Normal : info.priority, IsPrefix: isPrefix)));
        }
        return result;
    }

    private static bool IsSupportedIconGetter(string? name) =>
        name is "get_CharacterSelectIcon" or "get_CharacterSelectLockedIcon"
            or "get_IconTexture" or "get_IconOutlineTexture";

    internal static bool HasTextureGetterCallbacks(Assembly assembly, string getterName) =>
        ReadContracts(assembly).Any(c => c.Target.Name == getterName);

    internal static Texture2D? ReplayGetter(Assembly assembly, CharacterModel character, bool locked,
        Texture2D? baseline) => ReplayTextureGetter(assembly, character,
        locked ? "get_CharacterSelectLockedIcon" : "get_CharacterSelectIcon", baseline);

    internal static Texture2D? ReplayRunIcon(Assembly assembly, CharacterModel character, Texture2D? baseline) =>
        ReplayTextureGetter(assembly, character, "get_IconTexture", baseline);

    internal static Texture2D? ReplayRunIconOutline(Assembly assembly, CharacterModel character, Texture2D? baseline) =>
        ReplayTextureGetter(assembly, character, "get_IconOutlineTexture", baseline);

    private static Texture2D? ReplayTextureGetter(Assembly assembly, CharacterModel character,
        string name, Texture2D? baseline)
    {
        var callbacks = ReadContracts(assembly).Where(c => c.Target.Name == name).ToArray();
        if (callbacks.Length == 0)
        {
            return baseline;
        }

        var current = baseline;
        var runOriginal = true;
        foreach (var callback in callbacks.Where(c => c.IsPrefix))
        {
            if (!runOriginal)
            {
                break;
            }

            if (!TryInvokeTextureCallback(callback, character, ref current, runOriginal, out var continueOriginal))
            {
                continue;
            }

            if (!continueOriginal)
            {
                runOriginal = false;
            }
        }

        foreach (var callback in callbacks.Where(c => !c.IsPrefix))
        {
            TryInvokeTextureCallback(callback, character, ref current, runOriginal, out _);
        }

        return current;
    }

    private static bool TryInvokeTextureCallback(
        Callback callback,
        CharacterModel character,
        ref Texture2D? current,
        bool runOriginal,
        out bool continueOriginal)
    {
        continueOriginal = true;
        var parameters = callback.Method.GetParameters();
        var values = new object?[parameters.Length];
        var resultIndex = -1;
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (p.Name == "__instance" && p.ParameterType.IsInstanceOfType(character))
            {
                values[i] = character;
            }
            else if (p.Name == "__originalMethod" && p.ParameterType == typeof(MethodBase))
            {
                values[i] = callback.Target;
            }
            else if (p.Name == "__runOriginal" && !callback.IsPrefix && p.ParameterType == typeof(bool))
            {
                values[i] = runOriginal;
            }
            else if (p.Name == "__result" && p.ParameterType.IsByRef &&
                     typeof(Texture2D).IsAssignableFrom(p.ParameterType.GetElementType()) &&
                     (current == null || p.ParameterType.GetElementType()!.IsInstanceOfType(current)))
            {
                resultIndex = i;
                values[i] = current;
            }
            else
            {
                return false;
            }
        }

        try
        {
            var ret = callback.Method.Invoke(null, values);
            if (resultIndex >= 0 && values[resultIndex] is Texture2D updated)
            {
                current = updated;
            }

            if (callback.IsPrefix && callback.Method.ReturnType == typeof(bool) && ret is bool prefixContinue)
            {
                continueOriginal = prefixContinue;
            }

            return true;
        }
        catch (Exception e)
        {
            ModLog.Warn($"重放头像回调 {callback.Method.DeclaringType?.Name}.{callback.Method.Name} 失败：" +
                        e.GetBaseException().Message);
            return false;
        }
    }

    internal static void Refresh(NCharacterSelectButton button, CharacterModel character, Action baseline)
    {
        var groupId = character.Id.Entry.ToLowerInvariant();
        var canonical = $"res://images/packed/character_select/char_select_{groupId}{(button.IsLocked ? "_locked" : "")}.png";
        if (!SkinService.ShouldDeferCharacterIconResourceToExternalRuntime(groupId, canonical))
        {
            baseline();
            return;
        }
        var provider = SkinService.GetSelectedRuntimeProvider(groupId);
        var assembly = provider == null ? null : ManagedSkinModLoader.GetActiveProviderAssembly(provider);
        if (assembly == null && provider != null &&
            ManagedSkinModLoader.TryGetProviderAssemblyForInspection(provider, out var inspected)) assembly = inspected;
        if (assembly == null || ReadContracts(assembly).Length == 0) { baseline(); return; }
        SkinService.WithCharacterRuntimeResources(groupId, Array.Empty<string>(), _ =>
        {
            baseline();
            var icon = button.GetNodeOrNull<TextureRect>("%Icon");
            if (icon == null) return false;
            if (ManagedSkinModLoader.GetActiveProviderAssembly(provider!) == null)
                icon.Texture = ReplayGetter(assembly, character, button.IsLocked, icon.Texture);
            // Init-only packs usually have no locked portrait. Preserve the native lock state.
            if (!button.IsLocked)
                foreach (var callback in ReadContracts(assembly).Where(c => c.Target.Name == "Init"))
                    ManagedSkinModLoader.ReplayCharacterButtonIcon(callback.Method, callback.Target, button, character);
            if (icon.Texture is { } texture) Ui.ContextualSkinControls.SetCharacterButtonIcon(button, texture);
            return true;
        }, includeProviderDependencies: true, nativeFallbackCheckPaths: [canonical]);
    }
}
