using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

internal static class TyphlosPresentation
{
    private const string Provider = "TyphlosFoolSkin";
    private static readonly Dictionary<(string Selection, string FileName), Texture2D> Textures = [];

    internal static Texture2D? Load(string groupId, string fileName)
    {
        if (groupId != "fool" || SkinService.Catalog is not { } catalog) return null;
        var selection = SkinService.GetDisplayedSelection(groupId);
        if (Textures.TryGetValue((selection, fileName), out var cached) &&
            GodotObject.IsInstanceValid(cached)) return cached;

        var provider = catalog.ResolveGroupVisualProviderId(groupId, selection);
        if (!provider.Equals(Provider, StringComparison.OrdinalIgnoreCase) ||
            ManagedSkinModLoader.GetProviderDirectory(provider) is not { } root)
            return null;

        var path = Path.Combine(root, "effects", fileName);
        if (!System.IO.File.Exists(path)) return null;
        using var image = Image.LoadFromFile(path);
        if (image == null || image.IsEmpty()) return null;
        var texture = ImageTexture.CreateFromImage(image);
        Textures[(selection, fileName)] = texture;
        return texture;
    }

    internal static void ApplyBackground(Control screen, CharacterModel character, Control background)
    {
        if (character.Id.Entry.ToLowerInvariant() != "fool" ||
            !string.Equals(
                SkinService.Catalog?.ResolveGroupVisualProviderId("fool", SkinService.GetDisplayedSelection("fool")),
                Provider,
                StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var assembly = ManagedSkinModLoader.GetActiveProviderAssembly(Provider);
            var modelBank = assembly?.GetType(Provider + ".ModelBank");
            if (modelBank == null || AccessTools.Property(modelBank, "Ready")?.GetValue(null) is not true)
                return;
            var visuals = assembly?.GetType(Provider + ".SceneVisuals");
            if (visuals != null)
                AccessTools.DeclaredMethod(visuals, "ApplySelect", [typeof(Node), typeof(bool)])
                    ?.Invoke(null, [background, screen.GetType().Name != "NDreadScreen"]);
        }
        catch (Exception error)
        {
            ModLog.Warn("Typhlos character-select background: " + error.GetBaseException().Message);
        }
    }

    internal static Texture2D? ResolveMapMarker(CharacterModel character)
    {
        var groupId = character.Id.Entry.ToLowerInvariant();
        return StandaloneMapMarkers.HasOverride(groupId) ? null : Load(groupId, "character_icon_fool.png");
    }
}

[HarmonyPatch(typeof(NMapMarker), nameof(NMapMarker.Initialize))]
internal static class TyphlosMapMarkerPatch
{
    private static void Postfix(NMapMarker __instance, Player? __0)
    {
        try
        {
            if (__0?.Character is not { } character) return;
            using var scope = MultiplayerSkinSync.BeginPlayerSelectionScopeForCharacter(__0.NetId, character);
            if (TyphlosPresentation.ResolveMapMarker(character) is { } texture)
                __instance.Texture = texture;
        }
        catch (Exception error)
        {
            ModLog.Warn("Typhlos map marker: " + error.GetBaseException().Message);
        }
    }
}


[HarmonyPatch]
internal static class TyphlosCharacterButtonPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "Init", "InitAsRotating", "LockForAnimation", "UnlockIfPossible", "DebugUnlock" })
            if (AccessTools.DeclaredMethod(typeof(NCharacterSelectButton), name) is { } method)
                yield return method;
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(NCharacterSelectButton __instance)
    {
        UiInjectionGuard.Run(nameof(TyphlosCharacterButtonPatch), () =>
        {
            if (__instance.Character is not { } character || __instance.IsRandom) return;
            var icon = TyphlosPresentation.Load(character.Id.Entry.ToLowerInvariant(),
                __instance.IsLocked ? "char_select_fool_locked.png" : "char_select_fool.png");
            if (icon != null) ContextualSkinControls.SetCharacterButtonIcon(__instance, icon);
        });
    }
}
