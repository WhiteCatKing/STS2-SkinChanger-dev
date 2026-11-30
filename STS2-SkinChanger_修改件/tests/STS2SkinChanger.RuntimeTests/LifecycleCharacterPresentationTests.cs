using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using STS2SkinChanger.Catalog;

/// <summary>
/// A package that builds its fighter on NCreature._Ready and its character-select stage on
/// SelectCharacter draws a pickable character itself; the top-panel / character-select icons it
/// ships are side effects and must not reduce it to an icon-only pack (Hcxmmx_TomAndJerry_Skin
/// 1.0.1, 2026-11-30: selected, "资源数=5", "保留 0 个当前场景需要的 DLL 皮肤提供者", empty model).
/// The fixtures are written to disk and only their metadata is read; nothing is loaded or run.
/// </summary>
internal static class LifecycleCharacterPresentationTests
{
    internal static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "sc-lifecycle-presentation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var targetMethods = Emit(root, "LifecycleTargetMethodsPack", ReadyPatch | SelectInTargetMethod);
            var attribute = Emit(root, "LifecycleAttributePack", ReadyPatch | SelectInAttribute);
            var lifecycleOnly = Emit(root, "LifecycleOnlyPack", ReadyPatch);
            var selectOnly = Emit(root, "SelectOnlyPack", SelectInTargetMethod);

            Require(SkinCatalog.PresentsCharacterAtRuntime(targetMethods),
                "生命周期补丁 + 在 TargetMethod 里选中 SelectCharacter 的包会自己画可选角色，不能当成头像包。");
            Require(SkinCatalog.PresentsCharacterAtRuntime(attribute),
                "生命周期补丁 + 特性声明 SelectCharacter 的包会自己画可选角色，不能当成头像包。");
            Require(!SkinCatalog.PresentsCharacterAtRuntime(lifecycleOnly),
                "只挂 NCreature._Ready 的附加视觉包（随从、特效）不是角色皮肤，头像判定必须保持原样。");
            Require(!SkinCatalog.PresentsCharacterAtRuntime(selectOnly),
                "只改选人界面、不画战斗角色的包不能凭这一条就升格成完整皮肤。");
            foreach (var descriptor in new[] { targetMethods, attribute, lifecycleOnly, selectOnly })
            {
                Require(!SkinCatalog.ReplacesCharacterVisualsAtRuntime(descriptor),
                    $"{descriptor.Id} 没有补丁 CharacterModel.CreateVisuals，原有的“替换角色外观创建”判定不能被放宽。");
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        Console.WriteLine("Lifecycle character presentation tests passed.");
    }

    private const int ReadyPatch = 1;
    private const int SelectInAttribute = 2;
    private const int SelectInTargetMethod = 4;

    private static SkinModDescriptor Emit(string root, string id, int shape)
    {
        var directory = Path.Combine(root, id);
        Directory.CreateDirectory(directory);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(id), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(id);
        var harmonyTypeAndName = typeof(HarmonyPatch).GetConstructor([typeof(Type), typeof(string)])!;
        if ((shape & ReadyPatch) != 0)
        {
            var ready = module.DefineType(id + ".ReadyPatch", TypeAttributes.Public | TypeAttributes.Class);
            ready.SetCustomAttribute(new CustomAttributeBuilder(
                harmonyTypeAndName, [typeof(NCreature), "_Ready"]));
            ready.CreateType();
        }

        if ((shape & SelectInAttribute) != 0)
        {
            var select = module.DefineType(id + ".SelectAttributePatch", TypeAttributes.Public | TypeAttributes.Class);
            select.SetCustomAttribute(new CustomAttributeBuilder(
                harmonyTypeAndName, [typeof(NCharacterSelectScreen), "SelectCharacter"]));
            select.CreateType();
        }

        if ((shape & SelectInTargetMethod) != 0)
        {
            var select = module.DefineType(id + ".SelectTargetMethodPatch", TypeAttributes.Public | TypeAttributes.Class);
            select.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(HarmonyPatch).GetConstructor(Type.EmptyTypes)!, []));
            var target = select.DefineMethod(
                "TargetMethod",
                MethodAttributes.Public | MethodAttributes.Static,
                typeof(MethodBase),
                Type.EmptyTypes);
            var il = target.GetILGenerator();
            il.Emit(OpCodes.Ldtoken, typeof(NCharacterSelectScreen));
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            il.Emit(OpCodes.Ldstr, "SelectCharacter");
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, typeof(AccessTools).GetMethod(
                nameof(AccessTools.DeclaredMethod),
                [typeof(Type), typeof(string), typeof(Type[]), typeof(Type[])])!);
            il.Emit(OpCodes.Ret);
            select.CreateType();
        }

        assembly.Save(Path.Combine(directory, id + ".dll"));
        return new SkinModDescriptor(id, id, PckPath: null, AffectsGameplay: false, RootPath: directory, HasDll: true);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
