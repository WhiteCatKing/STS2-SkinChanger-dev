using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

internal static class BlueWitchHandCompat
{
    internal const string Provider = "BlueWitchNecroHand__";
    internal const string FullProvider = "BlueWitchNecrobinder";

    private static string Media(string providerId) => $"res://{providerId}/media/";
    private const string SpriteName = "SkinChangerBlueWitchHand";
    private static readonly (string Animation, string Source)[] Clips =
    [
        ("idle", "mother_stand"), ("attack", "mother_hammer"),
        ("cast", "mother_press"), ("hurt", "mother_tired"),
        ("death", "mother_stand_out")
    ];

    internal static Dictionary<string, ResourceAsset>? FindAssets(PckResourceIndex index)
    {
        var providerId = index.Mod.ResourceNamespaceId;
        if (!IsHandProvider(providerId) && !IsFullProvider(providerId)) return null;
        var paths = Clips.Select(clip => clip.Source + ".png").Append("sprites.dat");
        var assets = new Dictionary<string, ResourceAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in paths)
        {
            var path = Media(providerId) + name;
            if (index.TryBuildAsset(path) is not { } asset ||
                !asset.Files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                return null;
            assets.Add(path, asset);
        }
        return assets;
    }

    internal static PackedScene? CreatePreviewScene(SkinOption option)
    {
        if (!IsHand(option)) return null;
        var sprite = CreateSprite(option);
        var scene = new PackedScene();
        try
        {
            if (scene.Pack(sprite) != Error.Ok)
                throw new InvalidOperationException("无法创建小魔女奥斯提预览。");
        }
        finally { sprite.Free(); }
        return scene;
    }

    private static bool IsHand(SkinOption option) =>
        option.Assets.ContainsKey(Media(Provider) + "sprites.dat") ||
        option.Assets.ContainsKey(Media(FullProvider) + "sprites.dat");

    internal static bool IsFullProvider(string? providerId) =>
        string.Equals(providerId, FullProvider, StringComparison.OrdinalIgnoreCase);

    // SkinChanger draws this package from its PCK frames. Its own DLL is the same author code as
    // the whole-character pack (AttachMother, MotherPositionPatch), so it must never be registered
    // as a behavior assembly.
    internal static bool IsHandProvider(string? providerId) =>
        string.Equals(providerId, Provider, StringComparison.OrdinalIgnoreCase);

    private static AnimatedSprite2D CreateSprite(SkinOption option)
    {
        var media = option.Assets.ContainsKey(Media(FullProvider) + "sprites.dat")
            ? Media(FullProvider) : Media(Provider);
        byte[] Read(string name)
        {
            var path = media + name;
            return option.Assets[path].Files.First(file =>
                file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Read();
        }

        using var catalog = JsonDocument.Parse(Read("sprites.dat"));
        var frames = new SpriteFrames();
        var anchor = new Vector2(256, 512);
        foreach (var (animation, source) in Clips)
        {
            var clip = catalog.RootElement.GetProperty(source);
            var pivot = clip.GetProperty("pivot");
            using var image = new Image();
            if (image.LoadPngFromBuffer(Read(source + ".png")) != Error.Ok)
                throw new InvalidDataException($"无法解码小魔女奥斯提的 {source}。");
            var texture = ImageTexture.CreateFromImage(image);
            frames.AddAnimation(animation);
            frames.SetAnimationSpeed(animation, 1);
            frames.SetAnimationLoop(animation, animation == "idle");
            foreach (var frame in clip.GetProperty("frames").EnumerateArray())
            {
                var width = frame[2].GetInt32();
                var height = frame[3].GetInt32();
                var atlas = new AtlasTexture
                {
                    Atlas = texture,
                    Region = new Rect2(frame[0].GetInt32(), frame[1].GetInt32(), width, height),
                    Margin = new Rect2(anchor - new Vector2(pivot[0].GetInt32(), pivot[1].GetInt32()), anchor),
                    FilterClip = true
                };
                frames.AddFrame(animation, atlas, frame[4].GetSingle() / 1000f);
            }
        }
        frames.AddAnimation("revive");
        frames.SetAnimationSpeed("revive", 1);
        frames.SetAnimationLoop("revive", false);
        for (var i = frames.GetFrameCount("death") - 1; i >= 0; i--)
            frames.AddFrame("revive", frames.GetFrameTexture("death", i), frames.GetFrameDuration("death", i));

        return new AnimatedSprite2D
        {
            Name = SpriteName, SpriteFrames = frames,
            Centered = false, Offset = -anchor, Animation = "idle", Autoplay = "idle"
        };
    }

    internal static void BindBattleVisual(Creature creature, NCreatureVisuals visuals)
    {
        // Initial combat creation and in-place hot swaps both arrive here. Only the Osty whose
        // owner currently picked this hand gets it; a native fallback body stays untouched.
        if (creature.Monster is not Osty || creature.PetOwner == null ||
            !GodotObject.IsInstanceValid(visuals) ||
            CombatAppearanceBoundary.SkipAppearance || CombatAppearanceBoundary.IsFallback(visuals) ||
            SelectedHand(creature) is not { } option) return;

        if (visuals.GetNodeOrNull<AnimatedSprite2D>(SpriteName) is not { } sprite)
        {
            sprite = CreateSprite(option);
            visuals.AddChild(sprite);
            ModLog.Info("BlueWitchNecroHand__: Osty combat sprite attached.");
        }

        // The sprite may already exist from CreateVisuals; still make sure the body under it is
        // hidden once this Visuals is ready.
        if (visuals.IsNodeReady())
        {
            HideOriginal(visuals, sprite);
            return;
        }

        visuals.Connect(Node.SignalName.Ready, Callable.From(() => HideOriginal(visuals, sprite)),
            (uint)GodotObject.ConnectFlags.OneShot);
    }

    // Consumes the unified per-owner companion resolution (teammate companions never read local
    // decoupled switches; follow mode never derives the standalone hand).
    private static SkinOption? SelectedHand(Creature creature)
    {
        if (creature.PetOwner is not { } owner) return null;
        var resolved = MultiplayerSkinSync.ResolveCompanionSelection(owner, "osty", creature);
        var selection = HandSelectionSource(resolved);
        if (selection == null) return null;
        var option = SkinService.GetCompanionSelectedOption("osty", selection);
        return option != null && IsHand(option) ? option : null;
    }

    internal static string? HandSelectionSource(ResolvedCompanionSelection resolved) =>
        resolved.Mode == CompanionSelectionMode.IndependentOption
            ? resolved.ResourceOptionId
            : null;

    internal static string? HandSelectionSource(
        string? manualPetSkin,
        bool decoupled,
        string? localSelection,
        string? localImpostorSkinId = null,
        string? localProviderVariantId = null)
    {
        if (!string.IsNullOrEmpty(manualPetSkin))
        {
            return OstySkinChoices.IsFollowOwner(manualPetSkin) ||
                   PoroVariantBridge.IsPoroOption(manualPetSkin)
                ? null
                : manualPetSkin;
        }

        return decoupled &&
               string.IsNullOrEmpty(localImpostorSkinId) &&
               string.IsNullOrEmpty(localProviderVariantId)
            ? localSelection
            : null;
    }

    private static void HideOriginal(NCreatureVisuals visuals, AnimatedSprite2D sprite)
    {
        if (!GodotObject.IsInstanceValid(visuals) || !GodotObject.IsInstanceValid(sprite) ||
            !ReferenceEquals(sprite.GetParent(), visuals)) return;
        visuals.GetCurrentBody()?.Hide();
    }

    [HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
    private static class AnimationPatch
    {
        private static void Postfix(NCreature __instance, string __0)
        {
            try
            {
                if (__instance.Visuals.GetNodeOrNull<AnimatedSprite2D>(SpriteName) is not { } sprite) return;
                var animation = __0.ToLowerInvariant() switch
                {
                    "attack" or "attack_poke" => "attack",
                    "cast" => "cast",
                    "hurt" or "hit" => "hurt",
                    "dead" or "die" or "death" => "death",
                    "revive" or "resurrect" => "revive",
                    "idle" => "idle",
                    _ => null
                };
                if (animation != null)
                    OtherCreatureFrameAnimation.Play(sprite, [animation], animation == "idle",
                        animation == "death" ? null : ["idle"], true);
            }
            catch (Exception error)
            {
                ModLog.Warn("小魔女奥斯提动作失败：" + error.GetBaseException().Message);
            }
        }
    }
}
