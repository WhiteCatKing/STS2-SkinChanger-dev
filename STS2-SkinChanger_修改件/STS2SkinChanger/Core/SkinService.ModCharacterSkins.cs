using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal static partial class SkinService
{
    internal static void BindModCharacterSkins(CharacterModel character)
    {
        if (character.GetType().Assembly == typeof(CharacterModel).Assembly) return;
        lock (Sync) Catalog?.BindModCharacterSkins(character);
    }

    internal static ModCharacterSkin? GetSelectedModCharacterSkin(string groupId)
    {
        lock (Sync) return Catalog?.GetModCharacterSkin(groupId, GetVisualSelection(groupId));
    }

    internal static bool UsesModCharacterNativeVisuals(string groupId)
    {
        lock (Sync)
        {
            return Catalog is { } catalog && catalog.HasModCharacterSkins(groupId) &&
                   catalog.UsesModCharacterNativeVisuals(groupId, GetVisualSelection(groupId));
        }
    }

    internal static bool TryApplyModCharacterVisualPostfix(
        string groupId, CharacterModel character, ref NCreatureVisuals visuals)
    {
        var type = character.GetType();
        if (type.Assembly == typeof(CharacterModel).Assembly ||
            GetSelectedModCharacterSkin(groupId) is not { } skin ||
            skin.CharacterType != type.FullName || skin.CharacterAssembly != type.Assembly.GetName().Name)
            return false;

        ManagedSkinModLoader.ApplyModCharacterVisualPostfix(skin, character, ref visuals);
        if (skin.ProviderId == HornetLooseSkin.ProviderId) HornetLooseSkin.ReportClips(visuals);
        return true;
    }

    internal static ImageTexture? LoadModCharacterTexture(string path)
    {
        using var image = Image.LoadFromFile(path);
        return image == null || image.IsEmpty() ? null : ImageTexture.CreateFromImage(image);
    }
}
