// 受保护兼容模块：贞德的每档调色页。启动时同身份 SFW 包可能只暴露 s1。
using System.Collections;
using System.Reflection;
using System.Text;
using Godot;
using HarmonyLib;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal static class StagePalettePages
{
    private const string JoanAssembly = "JoanofArcIroncladHpwear";
    internal const float NeonEmission = 0.26f;
    internal static readonly string[] GameplayPageKeys = ["s2_ironclad", "s2_restsite"];
    private static readonly Harmony Patcher = new(Entry.ModId + ".joan-palette-pages");

    internal static void Prepare(Assembly assembly)
    {
        if (!string.Equals(assembly.GetName().Name, JoanAssembly, StringComparison.OrdinalIgnoreCase) ||
            assembly.GetType(JoanAssembly + ".Palette") is not { } palette ||
            AccessTools.DeclaredMethod(palette, "BuildPage", [typeof(Shader), typeof(string)]) is not { } buildPage ||
            Harmony.GetPatchInfo(buildPage)?.Owners.Contains(Patcher.Id) == true)
            return;

        Patcher.Patch(buildPage, prefix: new HarmonyMethod(typeof(StagePalettePages), nameof(AllowBuildPage)));
        if (AccessTools.DeclaredMethod(palette, "PageOf", [typeof(Node)]) is { } pageOf)
            Patcher.Patch(pageOf, postfix: new HarmonyMethod(typeof(StagePalettePages), nameof(ResolveSkeletonPage)));
    }

    private static void ResolveSkeletonPage(Node __0, MethodBase __originalMethod, ref string __result)
    {
        if (!string.IsNullOrEmpty(__result) || !__0.HasMethod("set_skeleton_data_res")) return;
        using var data = __0.Get("skeleton_data_res");
        if (data.AsGodotObject() is not Resource skeleton) return;
        using var file = skeleton.Get("skeleton_file_res");
        if (file.AsGodotObject() is not Resource resource) return;

        // An isolated atlas can have an import filename the author cannot map. Use the
        // matching skeleton's filename and the author's own resource ownership predicate.
        var palette = __originalMethod.DeclaringType!;
        var catalog = palette.Assembly.GetType(JoanAssembly + ".SkinCatalog");
        if (catalog == null ||
            AccessTools.DeclaredMethod(catalog, "IsOurPath", [typeof(string)])?.Invoke(null, [resource.ResourcePath]) is not true)
            return;

        var stem = Path.GetFileNameWithoutExtension(resource.ResourcePath);
        __result = (string?)AccessTools.DeclaredMethod(palette, "MapPage", [typeof(string)])?.Invoke(null, [stem]) ?? string.Empty;
    }

    internal static void ApplySelectionNode(string groupId, Node spine)
    {
        var optionId = SkinService.GetCharacterSelectionOptionId(groupId);
        var contract = ProviderSettingsVariantOptions.ContractOf(optionId);
        if (contract == null || !contract.AssemblyName.Equals(JoanAssembly, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            if (!ProviderSettingsVariantOptions.TryGetExecutorContract(contract, out var executor) ||
                !ManagedSkinModLoader.TryGetLoadedProviderAssembly(executor.AssemblyPath, out var assembly) ||
                assembly?.GetType(JoanAssembly + ".Palette") is not { } palette)
                return;

            using var data = spine.Get("skeleton_data_res");
            if (data.AsGodotObject() is not Resource skeleton) return;
            using var file = skeleton.Get("skeleton_file_res");
            Ensure(contract, palette, (file.AsGodotObject() as Resource)?.ResourcePath);
            AccessTools.DeclaredMethod(palette, "ApplyNow", [typeof(Node)])?.Invoke(null, [spine]);
        }
        catch (Exception error)
        {
            ModLog.Warn("贞德选人调色未完成：" + error.GetBaseException().Message);
        }
    }

    // The shared executor can start with the one-stage SFW pack mounted. A missing second
    // stage must not put the author's palette into its permanent failed state.
    private static bool AllowBuildPage(string __1) =>
        __1 is not ("s2_ironclad" or "s2_restsite") ||
        Godot.FileAccess.FileExists($"res://joanofarcironcladhpwear/palette/{__1}/index.png");

    internal static bool IsEmissivePage(string key) =>
        key is "s1_ironclad" or "s2_ironclad";

    internal static string[] RequiredPageFiles(string key) => IsEmissivePage(key)
        ? ["index.png", "emission.png", "1.png", "2.png", "3.png"]
        : ["index.png", "1.png", "2.png", "3.png"];

    internal static string ResolveShaderParameterName(string fileName) => fileName switch
    {
        "index.png" => "pixel_indices",
        "emission.png" => "emission_map",
        _ => "palette_" + fileName[0]
    };

    internal static float ComputeInitialEmission(string key, Vector4 weights) =>
        IsEmissivePage(key) ? weights.W * NeonEmission : 0f;

    internal static void Ensure(ProviderSettingsVariantOptions.SettingsVariantContract selected, Type palette, string? skeletonPath)
    {
        if (!selected.AssemblyName.Equals(JoanAssembly, StringComparison.OrdinalIgnoreCase)) return;
        var key = System.IO.Path.GetFileNameWithoutExtension(skeletonPath);
        if (key is not ("s1_charselect" or "s2_charselect" or "s3_charselect")) return;
        if (AccessTools.Field(palette, "Pages")?.GetValue(null) is not IDictionary pages || pages.Contains(key)) return;
        var pageType = palette.GetNestedType("Page", BindingFlags.NonPublic);
        if (pageType == null) throw new InvalidOperationException("提供者调色页结构不可用。");
        RegisterMissing(pages, pageType, key, IsEmissivePage(key),
            () => BuildMaterial("ironclad", selected.ProviderId, selected.ProviderId, palette, key));
    }

    // After switching from the one-stage SFW pack to the multi-stage pack in the same session,
    // complete any skipped gameplay/rest-site stage pages inside the executor DLL's Pages dictionary.
    internal static void EnsureGameplayPages(
        ProviderSettingsVariantOptions.SettingsVariantContract selected,
        string groupId,
        string optionId)
    {
        if (!selected.AssemblyName.Equals(JoanAssembly, StringComparison.OrdinalIgnoreCase)) return;
        if (SkinService.Catalog is not { } catalog) return;

        try
        {
            if (!ProviderSettingsVariantOptions.TryGetExecutorContract(selected, out var executor) ||
                !ManagedSkinModLoader.TryGetLoadedProviderAssembly(executor.AssemblyPath, out var assembly) ||
                assembly == null)
                return;

            var palette = assembly.GetType(JoanAssembly + ".Palette");
            if (palette == null) return;

            EnsureGameplayPagesCore(
                palette,
                key => catalog.ProviderShipsFile(groupId, optionId, "palette/" + key + "/index.png"),
                key => BuildMaterial(groupId, optionId, selected.ProviderId, palette, key));
        }
        catch (Exception error)
        {
            ModLog.Warn("贞德二阶段调色页补载失败，保持当前外观：" + error.GetBaseException().Message);
        }
    }

    internal static int EnsureGameplayPagesCore(
        Type palette,
        Func<string, bool> shipsPage,
        Func<string, ShaderMaterial> buildMaterial)
    {
        if (AccessTools.Field(palette, "_failed")?.GetValue(null) is true) return 0;
        var startedField = AccessTools.Field(palette, "_started")
            ?? throw new InvalidOperationException("提供者调色器缺少 _started 字段。");
        if (startedField.GetValue(null) is not true) return 0;
        if (AccessTools.Field(palette, "Pages")?.GetValue(null) is not IDictionary pages)
            throw new InvalidOperationException("提供者调色器缺少 Pages 字典。");
        var pageType = palette.GetNestedType("Page", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("提供者调色页结构不可用。");

        var registered = 0;
        foreach (var key in GameplayPageKeys)
        {
            if (pages.Contains(key)) continue;
            if (!shipsPage(key)) continue;

            try
            {
                if (RegisterMissing(pages, pageType, key, IsEmissivePage(key), () => buildMaterial(key)))
                    registered++;
            }
            catch (Exception error)
            {
                ModLog.Warn($"补齐贞德调色页 {key} 失败，保留其余阶段外观：{error.GetBaseException().Message}");
            }
        }

        return registered;
    }

    internal static bool RegisterMissing(IDictionary pages, Type pageType, string key, Func<ShaderMaterial> create) =>
        RegisterMissing(pages, pageType, key, IsEmissivePage(key), create);

    internal static bool RegisterMissing(
        IDictionary pages,
        Type pageType,
        string key,
        bool emissive,
        Func<ShaderMaterial> create)
    {
        if (pages.Contains(key)) return false;
        var page = Activator.CreateInstance(pageType, nonPublic: true)!;
        var keyField = AccessTools.Field(pageType, "Key") ?? throw new InvalidOperationException("调色页缺少 Key。");
        var materialField = AccessTools.Field(pageType, "Material") ?? throw new InvalidOperationException("调色页缺少 Material。");
        var emissiveField = AccessTools.Field(pageType, "Emissive");
        if (emissive && emissiveField == null)
            throw new InvalidOperationException("调色页缺少 Emissive。");
        var material = create();
        try
        {
            keyField.SetValue(page, key);
            materialField.SetValue(page, material);
            emissiveField?.SetValue(page, emissive);
            pages.Add(key, page); // Native SetWeights/Tick now includes this stage in every variant.
            return true;
        }
        catch
        {
            material.Dispose();
            throw;
        }
    }

    private static ShaderMaterial BuildMaterial(
        string groupId,
        string optionId,
        string providerId,
        Type palette,
        string key)
    {
        byte[] Read(string relative) => SkinService.Catalog?.ReadProviderFile(groupId, optionId, "palette/" + relative)
            ?? throw new InvalidOperationException("所选包缺少战损调色资源：" + relative);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in RequiredPageFiles(key))
            files[name] = Read(key + "/" + name);
        RuntimeLoadSafety.RequireHeadroom(RuntimeLoadSafety.EstimateTextureBytes(files));
        if (AccessTools.Field(palette, "_weights")?.GetValue(null) is not Vector4 weights)
            throw new InvalidOperationException("无法读取当前变体调色权重。");
        var material = new ShaderMaterial { Shader = new Shader { Code = Encoding.UTF8.GetString(Read("shader.txt")) } };
        try
        {
            foreach (var pair in files)
            {
                using var image = new Image();
                if (image.LoadPngFromBuffer(pair.Value) != Error.Ok) throw new InvalidDataException("战损调色图片无效：" + pair.Key);
                var texture = ImageTexture.CreateFromImage(image);
                using Variant parameter = texture;
                material.SetShaderParameter(ResolveShaderParameterName(pair.Key), parameter);
            }
            using Variant weightsValue = weights;
            material.SetShaderParameter("appearance_weights", weightsValue);
            using Variant emission = ComputeInitialEmission(key, weights);
            material.SetShaderParameter("emission", emission);
            ModLog.Info("已从所选包补齐战损调色页：" + providerId + "/" + key);
            return material;
        }
        catch
        {
            material.Dispose(); // Unpublished only: no live node/page can reference it yet.
            throw;
        }
    }
}
