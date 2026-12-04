using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Core;

internal static class ExternalReflectionApiContractTests
{
    private const BindingFlags StaticAll =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Run()
    {
        VerifyBeginPlayerSelectionScopeSingleArgContract();
        VerifySkinServiceSelectionGateContracts();
        Console.WriteLine(
            "External reflection API contract tests passed: BeginPlayerSelectionScope(ulong) and SkinService gate signatures preserved.");
    }

    private static void VerifyBeginPlayerSelectionScopeSingleArgContract()
    {
        var type = typeof(MultiplayerSkinSync);

        // 1) All 9 HpWear packs (Joan NSFW/SFW, defectHpWear, regentHpWear, ironcladHpWear,
        //    succubusIroncladHpWear, silentKaguyaHpWear, WatcherHpWear, necrobinderHpWear)
        //    reflect with exact 1-parameter Type[] { typeof(ulong) }. Adding a C# optional
        //    parameter changes the CLR signature to 2 parameters and silently makes GetMethod
        //    return null, which disables SkinSelectionGate.PlayerAllowed for every HpWear pack.
        var exact = type.GetMethod(
            nameof(MultiplayerSkinSync.BeginPlayerSelectionScope),
            StaticAll,
            binder: null,
            types: [typeof(ulong)],
            modifiers: null);
        Require(exact != null,
            "MultiplayerSkinSync.BeginPlayerSelectionScope(ulong) 缺失：战损包 SkinSelectionGate 精确反射查找会返回 null。");

        // 2) CrossbowFool looks up BeginPlayerSelectionScope without a parameter type array
        //    via AccessTools.Method(type, "BeginPlayerSelectionScope", null, null) and invokes
        //    it with 1 argument. Keeping a second overload with the same name would trigger
        //    AmbiguousMatchException and return null.
        var overloads = type.GetMethods(StaticAll)
            .Where(method => method.Name == nameof(MultiplayerSkinSync.BeginPlayerSelectionScope))
            .ToArray();
        Require(overloads.Length == 1,
            $"MultiplayerSkinSync.BeginPlayerSelectionScope 只能保留唯一 1 参数签名（当前 {overloads.Length} 个重载），避免无参表反射冲突。");

        var byName = AccessTools.Method(type, nameof(MultiplayerSkinSync.BeginPlayerSelectionScope));
        Require(byName != null && ReferenceEquals(byName, exact),
            "AccessTools.Method(typeof(MultiplayerSkinSync), \"BeginPlayerSelectionScope\") 必须无歧义返回唯一的 1 参数方法。");

        var parameters = exact!.GetParameters();
        Require(parameters.Length == 1 && parameters[0].ParameterType == typeof(ulong),
            "BeginPlayerSelectionScope 必须保持单参数 (ulong)。");
        Require(exact.ReturnType == typeof(IDisposable),
            $"BeginPlayerSelectionScope 返回类型必须为 IDisposable，实际为 {exact.ReturnType.FullName}。");

        // 3) Reflection invocation with a single ulong argument must succeed without
        //    TargetParameterCountException.
        var result = exact.Invoke(null, [1UL]);
        (result as IDisposable)?.Dispose();

        // 4) Internal 2-argument character-aware helper remains available under its distinct name.
        var withCharacter = type.GetMethod(
            nameof(MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter),
            StaticAll,
            binder: null,
            types: [typeof(ulong), typeof(CharacterModel)],
            modifiers: null);
        Require(withCharacter != null && withCharacter.ReturnType == typeof(IDisposable),
            "MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(ulong, CharacterModel?) 缺失。");
    }

    private static void VerifySkinServiceSelectionGateContracts()
    {
        var type = typeof(SkinService);

        var getSelected = type.GetMethod(
            nameof(SkinService.GetSelectedRuntimeProvider),
            StaticAll,
            binder: null,
            types: [typeof(string)],
            modifiers: null);
        Require(getSelected != null && getSelected.ReturnType == typeof(string),
            "SkinService.GetSelectedRuntimeProvider(string) 反射签名缺失。");
        Require(ReferenceEquals(getSelected, AccessTools.Method(type, nameof(SkinService.GetSelectedRuntimeProvider))),
            "SkinService.GetSelectedRuntimeProvider 不应存在多重载歧义。");

        var isDirect = type.GetMethod(
            nameof(SkinService.IsDirectCharacterRuntimeProviderSelected),
            StaticAll,
            binder: null,
            types: [typeof(string), typeof(string)],
            modifiers: null);
        Require(isDirect != null && isDirect.ReturnType == typeof(bool),
            "SkinService.IsDirectCharacterRuntimeProviderSelected(string, string) 反射签名缺失。");
        Require(ReferenceEquals(isDirect, AccessTools.Method(type, nameof(SkinService.IsDirectCharacterRuntimeProviderSelected))),
            "SkinService.IsDirectCharacterRuntimeProviderSelected 不应存在多重载歧义。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
