using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

// Seo Yoon builds the artwork in Entry.Selected, outside the game's background
// scene. Use just its visual factories, never the selection handler (music,
// settings, identity, and the remembered last button must stay untouched).
internal static class SeoYoonRandomReveal
{
    private const string Provider = "SeoYoonSilentSkin";

    internal static bool Matches(string group, string selection) =>
        group.Equals("silent", StringComparison.OrdinalIgnoreCase) &&
        selection.Equals(Provider, StringComparison.OrdinalIgnoreCase);

    internal sealed record Art(FieldInfo Local, PropertyInfo Enabled, ConstructorInfo Portrait,
        MethodInfo Prepare, MethodInfo Backdrop, MethodInfo Logo);

    internal static Art? Resolve(Assembly assembly)
    {
        if (assembly.GetName().Name != Provider) return null;
        var type = assembly.GetType(Provider + ".SeoYoonPortrait");
        var backdrop = assembly.GetType(Provider + ".SelectionBackdrop");
        const BindingFlags shared = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var local = assembly.GetType(Provider + ".SeoYoonOptions")?.GetField("Local", shared);
        var enabled = local?.FieldType.GetProperty("Enabled",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var create = backdrop?.GetMethod("Create", shared, Type.EmptyTypes);
        var logo = backdrop?.GetMethod("Logo", shared, Type.EmptyTypes);
        if (type == null || !typeof(Node2D).IsAssignableFrom(type) ||
            type.GetConstructor(Type.EmptyTypes) is not { } ctor ||
            type.GetMethod("Prepare", Type.EmptyTypes) is not { IsStatic: false } prepare ||
            local == null || enabled?.PropertyType != typeof(bool) ||
            create == null || !typeof(Control).IsAssignableFrom(create.ReturnType) ||
            logo == null || !typeof(Control).IsAssignableFrom(logo.ReturnType)) return null;
        return new Art(local, enabled, ctor, prepare, create, logo);
    }

    internal static void Apply(Control background)
    {
        if (background.HasNode("SeoYoonLivePortrait")) return;
        // Only use the instance already participating in this game's character selection.
        var target = AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter));
        var assembly = Harmony.GetPatchInfo(target)?.Postfixes
            .FirstOrDefault(p => p.PatchMethod.DeclaringType?.FullName == Provider + ".Entry")?.PatchMethod.Module.Assembly;
        if (assembly == null || Resolve(assembly) is not { } art)
        {
            ModLog.Warn("随机角色揭晓：未找到已启用的徐芸立绘接口，保留原背景。");
            return;
        }
        if (art.Local.GetValue(null) is not { } profile || art.Enabled.GetValue(profile) is not true) return;

        var original = background.GetChildren().OfType<CanvasItem>().ToArray();
        var portrait = (Node2D)art.Portrait.Invoke(null);
        try
        {
            portrait.Name = "SeoYoonLivePortrait";
            portrait.Position = new Vector2(1310f, 105f);
            art.Prepare.Invoke(portrait, null);
            background.AddChild((Control)art.Backdrop.Invoke(null, null)!);
            background.AddChild((Control)art.Logo.Invoke(null, null)!);
            background.AddChild(portrait);
            foreach (var child in portrait.GetChildren().OfType<Control>())
                child.MouseFilter = Control.MouseFilterEnum.Ignore;
            foreach (var node in original) node.Hide();
            ModLog.Info("随机角色揭晓：已挂载徐芸动态立绘。");
        }
        catch
        {
            if (portrait.GetParent() == null) portrait.Free();
            throw; // The caller discards the staged scene and keeps the native reveal.
        }
    }
}
