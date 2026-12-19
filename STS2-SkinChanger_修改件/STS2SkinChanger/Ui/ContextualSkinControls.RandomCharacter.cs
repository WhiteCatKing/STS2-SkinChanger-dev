using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

internal static partial class ContextualSkinControls
{
    private static void ShowNativeRandomCharacter(Control screen, CharacterModel character)
    {
        // Invalidate the previous character's queued rebuild, dropdown and mode overlay.
        screen.SetMeta(CharacterRefreshGenerationMeta,
            screen.GetMeta(CharacterRefreshGenerationMeta, 0L).AsInt64() + 1L);
        CancelCharacterDropdownSelection(screen);
        ProviderModeSelectOverlayBridge.CancelPendingAttach(screen);
        CharacterSelectUiScope.Observe(screen, character);
        VariantHotkeyPoller.NoteCharacterSelectScreen(screen, string.Empty);
        OstyModelPreviewControls.BindCharacter(screen, character.Id.Entry);
        HideCharacterSelector(screen);

        // Hidden controls still receive screen.Resized. Exit the tree to detach their
        // layout handlers, even if a real character is selected again on the same frame.
        RemoveRandomSlotControl(FindCharacterSelector(screen));
        RemoveRandomSlotControl(screen.GetNodeOrNull<Control>(CharacterLoadingOverlayName));
        RemoveRandomSlotControl(screen.GetNodeOrNull<CharacterModelPreviewPanel>(
            $"InfoPanel/{CharacterModelPreviewControls.PanelName}"));
        RemoveRandomSlotControl(screen.GetNodeOrNull<OstyModelPreviewPanel>(
            $"InfoPanel/{OstyModelPreviewControls.PanelName}"));
        CharacterSkinCompositionControls.ReleaseForRandomSlot(screen);
        CharacterSkinBundleControls.ReleaseForRandomSlot(screen);
        ManagedSkinModLoader.RestoreCharacterPresentation(screen);
        RemoveStaleProviderCharacterSelectControls(screen, character);
    }

    internal static void RemoveRandomSlotControl(Control? control)
    {
        if (control == null || !GodotObject.IsInstanceValid(control)) return;
        control.GetParent()?.RemoveChildSafely(control);
        control.QueueFreeSafely();
    }

    // DoRandomCharacterChange installs the rolled character's vanilla background before
    // its first await. Replace just that reveal while the native delay and fade continue.
    internal static void RevealRandomCharacter(Control screen, CharacterModel character)
    {
        if (character is RandomCharacter || !GodotObject.IsInstanceValid(screen) ||
            !screen.IsVisibleInTree()) return;

        var host = CharacterSelectScreenAccess.Background(screen);
        if (host == null || host.GetChildCount() == 0 || host.GetChild(-1) is not Control native) return;
        var group = FindGroup(character.Id.Entry, character.GetType().Name);
        if (group == null || SkinService.GetDisplayedSelection(group.Id) == SkinCatalog.BaseOptionId) return;
        SkinService.FocusRuntimeProviderBehaviorsOnGroups([group.Id], [], "随机角色揭晓");
        var path = CanonicalScenePath("screens/char_select/char_select_bg_" + character.Id.Entry.ToLowerInvariant());

        // Use the provider's own scene when it has one. Neither branch writes to the
        // shared scene cache or calls SelectCharacter / ShowCharacter for the rolled hero.
        bool Apply(IReadOnlyDictionary<string, Resource>? resources)
        {
            var custom = TryResolveProviderDeclaredBackground(character, path, out _, out var declared);
            var scene = custom ? declared : resources?.GetValueOrDefault(path) as PackedScene;
            if (scene == null) return false;

            // Stage the reveal separately. The random slot and its native fallback stay
            // intact until the replacement is ready. No selector, preview, or toolbar replay.
            var background = scene.Instantiate<Control>(PackedScene.GenEditState.Disabled);
            try
            {
                if (!custom && resources != null) RebindCharacterSceneResources(background, resources);
                SkinService.CaptureCharacterAppearance(group.Id).Bind(background);
                background.Name = character.Id.Entry + "_bg";
                background.MouseFilter = Control.MouseFilterEnum.Ignore;
                host.AddChildSafely(background);
                if (!background.IsInsideTree()) throw new InvalidOperationException("揭晓大图未挂入选角场景。");
                RefreshCharacterBackgroundLayout(host, background);
                RedHoodCompanionCompat.DecorateSelectBackground(background, group.Id);
                TyphlosPresentation.ApplyBackground(screen, character, background);
                if (SeoYoonRandomReveal.Matches(group.Id, SkinService.GetDisplayedSelection(group.Id)))
                    SeoYoonRandomReveal.Apply(background);
                if (SkinService.GetSelectedModCharacterSkin(group.Id)?.PortraitPath is { } portrait &&
                    EnumerateNodes(background).OfType<TextureRect>().FirstOrDefault(n => n.Name == "CharArt") is { } art &&
                    SkinService.LoadModCharacterTexture(portrait) is { } texture)
                    art.Texture = texture;
                CharacterSelectUiScope.TrackRandomReveal(screen, background);
                native.Hide();
            }
            catch
            {
                RemoveRandomSlotControl(background);
                throw;
            }
            ModLog.Info($"随机角色揭晓大图：{character.Id.Entry}/{SkinService.GetDisplayedSelection(group.Id)}。");
            return true;
        }

        SkinService.WithCharacterSelectBackgroundResources(group.Id, path, [path],
            resources => Apply(resources), () => Apply(null));
    }
}

internal static class RandomCharacterRevealPatch
{
    internal static void Install(Harmony harmony)
    {
        // Older game builds have no random reveal. Do not patch ordinary character selection.
        var method = AccessTools.DeclaredMethod(typeof(NCharacterSelectScreen),
            "DoRandomCharacterChange", [typeof(Player)]);
        if (method != null)
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(RandomCharacterRevealPatch), nameof(Postfix)));
    }

    private static void Postfix(Control __instance, Player __0)
    {
        UiInjectionGuard.Run("RandomCharacter.Reveal", () =>
        {
            var character = __0.Character;
            UiInjectionGuard.Run("RandomCharacter.Starter", () =>
                RememberStarter(character.StartingRelics.FirstOrDefault()?.PackedIconPath));
            ContextualSkinControls.RevealRandomCharacter(__instance, character);
        });
    }

    // The menu can be a new instance after a run. Retain only the last roll's starter
    // paths, never a player, texture, selected option or UI node from that run.
    private static bool _returnedToSelection;
    private static string? _starter;
    private static string? _outline;

    internal static void RememberStarter(string? path)
    {
        _returnedToSelection = false;
        _starter = path;
        _outline = path?.Replace("/relic_atlas.sprites/", "/relic_outline_atlas.sprites/",
            StringComparison.OrdinalIgnoreCase);
    }

    internal static void OnSelectionStarting() => _returnedToSelection = _starter != null;

    internal static bool IsRolledStarter(string path) => _returnedToSelection &&
        (string.Equals(path, _starter, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(path, _outline, StringComparison.OrdinalIgnoreCase));
}
