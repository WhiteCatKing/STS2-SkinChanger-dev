using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using STS2SkinChanger;
using STS2SkinChanger.Core;

internal static class ExternalReflectionApiContractTests
{
    private const BindingFlags StaticAll =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private const BindingFlags AnyDeclared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static;

    internal static void Run()
    {
        VerifyBeginPlayerSelectionScopeSingleArgContract();
        VerifyTryGetPlayerSelectedRuntimeProviderContract();
        VerifyTryGetControlledReplayRuntimeProviderContract();
        VerifySkinServiceSelectionGateContracts();
        VerifyLjhcxEmbeddedBridgeContracts();
        Console.WriteLine(
            "External reflection API contract tests passed: §5.8 & LJHcX 1.1.1 bridge reflection signatures preserved.");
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

    private static void VerifyTryGetPlayerSelectedRuntimeProviderContract()
    {
        var type = typeof(MultiplayerSkinSync);
        var exact = type.GetMethod(
            nameof(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider),
            StaticAll,
            binder: null,
            types: [typeof(Player), typeof(string), typeof(string).MakeByRefType()],
            modifiers: null);
        Require(exact != null,
            "MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(Player?, string, out string?) 缺失。");

        var overloads = type.GetMethods(StaticAll)
            .Where(method => method.Name == nameof(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider))
            .ToArray();
        Require(overloads.Length == 1,
            $"MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider 只能保留唯一签名（当前 {overloads.Length} 个重载）。");
        Require(ReferenceEquals(exact, AccessTools.Method(type, nameof(MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider))),
            "AccessTools.Method(typeof(MultiplayerSkinSync), \"TryGetPlayerSelectedRuntimeProvider\") 必须无歧义返回。");

        var parameters = exact!.GetParameters();
        Require(parameters.Length == 3 &&
                parameters[0].ParameterType == typeof(Player) &&
                parameters[1].ParameterType == typeof(string) &&
                parameters[2].IsOut &&
                parameters[2].ParameterType == typeof(string).MakeByRefType() &&
                exact.ReturnType == typeof(bool),
            "TryGetPlayerSelectedRuntimeProvider 签名或返回类型漂移。");

        object?[] invokeArgs = [null, "ironclad", null];
        var matched = (bool)exact.Invoke(null, invokeArgs)!;
        Require(!matched && invokeArgs[2] == null,
            "TryGetPlayerSelectedRuntimeProvider 传入 null Player 时必须返回 false 且 providerId == null。");
    }

    private static void VerifyTryGetControlledReplayRuntimeProviderContract()
    {
        var type = typeof(SkinService);
        var exact = type.GetMethod(
            nameof(SkinService.TryGetControlledReplayRuntimeProvider),
            StaticAll,
            binder: null,
            types: [typeof(string), typeof(string).MakeByRefType()],
            modifiers: null);
        Require(exact != null,
            "SkinService.TryGetControlledReplayRuntimeProvider(string, out string?) 缺失。");

        var overloads = type.GetMethods(StaticAll)
            .Where(method => method.Name == nameof(SkinService.TryGetControlledReplayRuntimeProvider))
            .ToArray();
        Require(overloads.Length == 1,
            $"SkinService.TryGetControlledReplayRuntimeProvider 只能保留唯一签名（当前 {overloads.Length} 个重载）。");
        Require(ReferenceEquals(exact, AccessTools.Method(type, nameof(SkinService.TryGetControlledReplayRuntimeProvider))),
            "AccessTools.Method(typeof(SkinService), \"TryGetControlledReplayRuntimeProvider\") 必须无歧义返回。");

        var parameters = exact!.GetParameters();
        Require(parameters.Length == 2 &&
                parameters[0].ParameterType == typeof(string) &&
                parameters[1].IsOut &&
                parameters[1].ParameterType == typeof(string).MakeByRefType() &&
                exact.ReturnType == typeof(bool),
            "TryGetControlledReplayRuntimeProvider 签名或返回类型漂移。");

        object?[] bareArgs = ["ironclad", null];
        var bareMatched = (bool)exact.Invoke(null, bareArgs)!;
        Require(!bareMatched && bareArgs[1] == null,
            "TryGetControlledReplayRuntimeProvider 在受控重放外必须返回 false 且 providerId == null。");

        using (SkinService.BeginControlledReplayScope("ironclad", "ExampleDirectMod"))
        {
            object?[] scopedArgs = ["ironclad", null];
            var scopedMatched = (bool)exact.Invoke(null, scopedArgs)!;
            Require(scopedMatched && string.Equals(scopedArgs[1] as string, "ExampleDirectMod", StringComparison.Ordinal),
                "TryGetControlledReplayRuntimeProvider 在受控重放内必须准确返回目标提供者 ID。");
        }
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

    private static void VerifyLjhcxEmbeddedBridgeContracts()
    {
        var changer = typeof(Entry).Assembly;
        var assemblyVersion = changer.GetName().Version;
        Require(assemblyVersion == new Version(1, 0, 44, 0),
            $"Gurio.SkinChanger AssemblyVersion 为 {assemblyVersion}（期望 1.0.44.0），版本漂移会断开 LJHcX 内嵌桥接。");

        Type ChangerType(string relativeName)
        {
            var resolved = changer.GetType("STS2SkinChanger." + relativeName, throwOnError: false);
            Require(resolved != null,
                $"类型 STS2SkinChanger.{relativeName} 缺失，会断开 LJHcX 内嵌桥接。");
            return resolved!;
        }

        MethodInfo RequireDeclaredMethod(Type owner, string name, Type[] paramTypes, Type? expectedReturn = null)
        {
            var method = AccessTools.DeclaredMethod(owner, name, paramTypes);
            Require(method != null,
                $"方法 {owner.FullName}.{name}({string.Join(", ", paramTypes.Select(t => t.Name))}) 缺失，会断开 LJHcX 内嵌桥接。");
            if (expectedReturn != null)
            {
                Require(method!.ReturnType == expectedReturn,
                    $"方法 {owner.FullName}.{name} 返回类型变为 {method.ReturnType.FullName}（期望 {expectedReturn.FullName}），会断开 LJHcX 内嵌桥接。");
            }
            return method!;
        }

        PropertyInfo RequireDeclaredProperty(Type owner, string name)
        {
            var prop = AccessTools.DeclaredProperty(owner, name);
            Require(prop != null,
                $"属性 {owner.FullName}.{name} 缺失，会断开 LJHcX 内嵌桥接。");
            return prop!;
        }

        FieldInfo RequireDeclaredField(Type owner, string name)
        {
            var field = AccessTools.DeclaredField(owner, name);
            Require(field != null,
                $"字段 {owner.FullName}.{name} 缺失，会断开 LJHcX 内嵌桥接。");
            return field!;
        }

        ConstructorInfo RequireConstructor(Type owner, params Type[] paramTypes)
        {
            var ctor = AccessTools.Constructor(owner, paramTypes);
            Require(ctor != null,
                $"构造函数 {owner.FullName}({string.Join(", ", paramTypes.Select(t => t.Name))}) 缺失，会断开 LJHcX 内嵌桥接。");
            return ctor!;
        }

        static void RequireParamNames(MethodBase method, params (int Index, string ExpectedName)[] checks)
        {
            var parameters = method.GetParameters();
            foreach (var (index, expectedName) in checks)
            {
                Require(index < parameters.Length && parameters[index].Name == expectedName,
                    $"方法 {method.DeclaringType?.FullName}.{method.Name} 参数[{index}] 名称为 {parameters.ElementAtOrDefault(index)?.Name ?? "<missing>"}（期望 {expectedName}），Harmony 按名绑定失效会断开 LJHcX 内嵌桥接。");
            }
        }

        // 1. Core.SkinService
        var skinService = ChangerType("Core.SkinService");
        RequireDeclaredMethod(skinService, "GetDisplayedSelection", [typeof(string)], typeof(string));
        RequireDeclaredMethod(skinService, "LoadCharacterSelectIcon", [typeof(string), typeof(bool)], typeof(Texture2D));

        // 2. Core.MultiplayerSkinSync
        var sync = ChangerType("Core.MultiplayerSkinSync");
        RequireDeclaredMethod(sync, "BeginPlayerSelectionScopeForCharacter", [typeof(ulong), typeof(CharacterModel)], typeof(IDisposable));
        RequireDeclaredMethod(sync, "ResolveRemoteVisualSelection", [typeof(ulong), typeof(string), typeof(string)], typeof(string));

        // 3. Core.FrameworkModelPreview
        var previewModel = ChangerType("Core.FrameworkModelPreview");
        RequireDeclaredMethod(previewModel, "IsPreviewPlayer", [typeof(Player)], typeof(bool));

        // 4. Catalog.SkinCatalog (DisplayName + unique constructor taking mods and groups)
        var catalog = ChangerType("Catalog.SkinCatalog");
        RequireDeclaredMethod(catalog, "DisplayName", [typeof(string)], typeof(string));
        var catalogModsCtors = AccessTools.GetDeclaredConstructors(catalog)
            .Where(ctor => ctor.GetParameters().Any(p => p.Name == "mods"))
            .ToArray();
        Require(catalogModsCtors.Length == 1,
            $"Catalog.SkinCatalog 含 mods 参数的声明构造函数数量为 {catalogModsCtors.Length}（期望唯一 1 个），Single(...) 反射查找抛出异常会断开 LJHcX 内嵌桥接。");
        var catalogCtorParams = catalogModsCtors[0].GetParameters();
        Require(catalogCtorParams.Any(p => p.Name == "groups"),
            "Catalog.SkinCatalog(mods, ...) 构造函数缺少 groups 参数，会断开 LJHcX 内嵌桥接。");

        // 5. Catalog.SkinModDescriptor
        var descriptor = ChangerType("Catalog.SkinModDescriptor");
        foreach (var propName in new[] { "Id", "ResourceNamespaceId", "Name", "HasDll", "PckPath" })
        {
            RequireDeclaredProperty(descriptor, propName);
        }

        // 6. Catalog.SkinGroup
        var group = ChangerType("Catalog.SkinGroup");
        RequireConstructor(group, typeof(string), typeof(string));
        RequireDeclaredProperty(group, "Id");
        RequireDeclaredProperty(group, "Options");

        // 7. Catalog.SkinOption (Id + unique IsCompatibleOptionConstructor)
        var option = ChangerType("Catalog.SkinOption");
        RequireDeclaredProperty(option, "Id");
        var compatibleOptionCtors = option.GetConstructors()
            .Where(ctor =>
            {
                var p = ctor.GetParameters();
                return p.Length >= 4 &&
                       p[0] is { Name: "Id", ParameterType: var idType } && idType == typeof(string) &&
                       p[1] is { Name: "Name", ParameterType: var nameType } && nameType == typeof(string) &&
                       p[2].ParameterType.IsGenericType &&
                       p[2].ParameterType.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) &&
                       p[2].ParameterType.GetGenericArguments()[0] == typeof(string) &&
                       p.Skip(3).All(param => param.HasDefaultValue) &&
                       p.Any(param => param.Name == "IsRuntimeProvider" && param.ParameterType == typeof(bool));
            })
            .ToArray();
        Require(compatibleOptionCtors.Length == 1,
            $"Catalog.SkinOption 满足 LJHcX IsCompatibleOptionConstructor 契约的公开构造函数数量为 {compatibleOptionCtors.Length}（期望唯一 1 个），会断开 LJHcX 内嵌桥接。");

        // 8. Core.ManagedSkinModLoader
        var modLoader = ChangerType("Core.ManagedSkinModLoader");
        var isBehaviorActiveFor = RequireDeclaredMethod(modLoader, "IsBehaviorActiveFor", [typeof(string)], typeof(bool));
        RequireParamNames(isBehaviorActiveFor, (0, "providerId"));

        // 9. Core.LjhcxSkinCompat
        var ljhcxCompat = ChangerType("Core.LjhcxSkinCompat");
        var getSelectionPortrait = RequireDeclaredMethod(
            ljhcxCompat,
            "GetSelectionPortrait",
            [typeof(string), typeof(string), typeof(bool)],
            typeof(Texture2D));
        RequireParamNames(getSelectionPortrait, (0, "groupId"), (1, "characterId"), (2, "locked"));

        // 10. Ui.ContextualSkinControls & nested types
        var controls = ChangerType("Ui.ContextualSkinControls");
        var resolvedPortrait = ChangerType("Ui.ContextualSkinControls+ResolvedPlayerPortrait");
        RequireConstructor(
            resolvedPortrait,
            typeof(Texture2D), typeof(string), typeof(bool), typeof(string), typeof(string), typeof(string));
        RequireDeclaredProperty(resolvedPortrait, "SelectedOption");
        RequireDeclaredProperty(resolvedPortrait, "Texture");
        var portraitSlotKind = ChangerType("Ui.ContextualSkinControls+PortraitSlotKind");
        var resolvePlayerPortrait = RequireDeclaredMethod(
            controls,
            "ResolveMultiplayerPlayerPortrait",
            [typeof(ulong), typeof(CharacterModel), portraitSlotKind],
            resolvedPortrait);
        RequireParamNames(resolvePlayerPortrait, (0, "playerNetId"), (1, "character"));
        var rebuildCharacterDisplay = RequireDeclaredMethod(
            controls,
            "RebuildCharacterDisplay",
            [typeof(Control), typeof(CharacterModel), typeof(string)]);
        RequireParamNames(rebuildCharacterDisplay, (0, "screen"), (1, "character"), (2, "groupId"));

        // 11. Core.FrameworkPreviewSurface
        var previewSurface = ChangerType("Core.FrameworkPreviewSurface");
        RequireDeclaredField(previewSurface, "_owner");
        RequireDeclaredMethod(previewSurface, "BeginCapture", Type.EmptyTypes);

        // 12. Ui.CharacterAppearanceRuntime
        var characterRuntime = ChangerType("Ui.CharacterAppearanceRuntime");
        var tryRebuildCreatureVisuals = RequireDeclaredMethod(
            characterRuntime,
            "TryRebuildCreatureVisuals",
            [typeof(NCreature), typeof(string).MakeByRefType(), typeof(bool)],
            typeof(bool));
        RequireParamNames(tryRebuildCreatureVisuals, (0, "creature"));

        // 13. Ui.MerchantRuntimeAppearance
        var merchantAppearance = ChangerType("Ui.MerchantRuntimeAppearance");
        var replayMethod = RequireDeclaredMethod(
            merchantAppearance,
            "ReplayMerchantRoomBehaviorForPlayer",
            [typeof(NMerchantRoom), typeof(Player), typeof(NMerchantCharacter), typeof(string), typeof(List<Node>), typeof(int)]);
        var replayOverloads = merchantAppearance.GetMethods(AnyDeclared)
            .Where(method => method.Name == "ReplayMerchantRoomBehaviorForPlayer")
            .ToArray();
        Require(replayOverloads.Length == 1,
            $"Ui.MerchantRuntimeAppearance.ReplayMerchantRoomBehaviorForPlayer 存在 {replayOverloads.Length} 个重载（期望唯一 6 参方法），多出重载或可选参数变化会断开 LJHcX 内嵌桥接。");
        RequireParamNames(replayMethod, (1, "player"), (2, "replacement"));

        // Ensure ReplayMerchantRoomBehaviorForPlayer (6-arg) remains the real execution entry
        // called by all merchant rebuild/refresh paths so LJHcX AfterMerchantRebuild runs on every path.
        foreach (var callerName in new[]
                 {
                     "TryRefreshLocalPlayer",
                     "ReplayInitialMerchantRoomPlayerBehaviors",
                     "TryRefreshPlayer"
                 })
        {
            var caller = merchantAppearance.GetMethods(AnyDeclared)
                .FirstOrDefault(method => method.Name == callerName);
            Require(caller != null,
                $"Ui.MerchantRuntimeAppearance.{callerName} 缺失，无法验证商人重放入口，会断开 LJHcX 内嵌桥接。");
            var callsReplay = PatchProcessor.GetOriginalInstructions(caller!)
                .Any(instruction => Equals(instruction.operand, replayMethod));
            Require(callsReplay,
                $"Ui.MerchantRuntimeAppearance.{callerName} 未直接调用唯一 6 参 ReplayMerchantRoomBehaviorForPlayer，会断开 LJHcX 内嵌桥接。");
        }

        // 14. Ui.RoomPlayerAppearance
        var roomPlayerAppearance = ChangerType("Ui.RoomPlayerAppearance");
        var refreshFakeMerchant = RequireDeclaredMethod(
            roomPlayerAppearance,
            "RefreshFakeMerchant",
            [typeof(Player), typeof(NCreatureVisuals)]);
        RequireParamNames(refreshFakeMerchant, (0, "player"));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
