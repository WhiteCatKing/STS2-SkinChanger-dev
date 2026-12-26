using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using System.Reflection;
using Api = STS2SkinChanger.Core.SkinPresentationApi;

namespace WhiteCat.Czn;

internal static class RoomPresentation
{
    internal static void InstallShop(Harmony hooks) =>
        hooks.Patch(AccessTools.Method(typeof(NMerchantCharacter), "PlayAnimation", [typeof(string), typeof(bool)]),
            prefix: new HarmonyMethod(typeof(RoomPresentation), nameof(ShopIdle)) { priority = Priority.Last });

    // The switcher may restore the vanilla scene path. Check the actual shop
    // sprite instead of relying on the original author's scene-name test.
    internal static string ShopAnimation(string requested, string path, Func<string, bool> hasAnimation)
    {
        return requested == "relaxed_loop" && ExternalSkins.ShopIdle(path) is { } idle &&
            !hasAnimation(requested) && hasAnimation(idle) ? idle : requested;
    }

    private static void ShopIdle(NMerchantCharacter __instance, ref string __0)
    {
        if (__0 != "relaxed_loop") return;
        try
        {
            if (__instance.GetChildCount() == 0 || __instance.GetChild(0) is not Node2D body ||
                body.GetClass() != "SpineSprite" ||
                body.Get("skeleton_data_res").AsGodotObject() is not Resource data) return;
            __0 = ShopAnimation(__0, data.ResourcePath, new MegaSprite(body).HasAnimation);
        }
        catch (Exception ex) { BridgeLog.Warn("Shop idle: " + ex.GetBaseException().Message); }
    }

    internal static void InstallCamp(Assembly core)
    {
        InstallReiContext(core.GetType("CznCore.Presentation.CharacterRoomPresentation+BodyCamping"));
        if (Bridge.Characters.Count != 0)
            Bridge.Optional("camp-layers", h => h.Patch(
                AccessTools.Method(core.GetType("CznCore.Presentation.RestSitePresentationRuntime", true)!, "CreateCampingLayer"),
                prefix: new HarmonyMethod(typeof(RoomPresentation), nameof(LoadCampingLayer))));
    }

    // Rei 1.0 owns this context, while newer packs use the shared Core implementation.
    internal static void InstallReiContext(Type? context)
    {
        if (context == null || !Bridge.Characters.ContainsKey(SelectionModels.Rei)) return;
        Bridge.Optional("rei-camp", h => h.Patch(AccessTools.Method(context, "FindSpineSprites", [typeof(Node)]),
            postfix: new HarmonyMethod(typeof(RoomPresentation), nameof(FindReiBody))));
    }

    internal const string NecroCamp = "res://animations/rest_site/necrobinder/rest_site_necrobinder_skel_data.tres";

    internal static bool IsReiCampBody(string? provider, string path) =>
        provider == SelectionModels.Rei && Bridge.Characters.TryGetValue(provider, out var entry) &&
        (MatchesBody(path, NecroCamp) || MatchesBody(path, entry.Body));

    private static void FindReiBody(Node __0, ref IReadOnlyList<Node> __result)
    {
        try
        {
            // The original scene has two Spine sprites, Necro and Osty. Never
            // pass the companion to Core's character layout or skeleton swap.
            if (__result.Count != 0 || __0 is not NRestSiteCharacter { Player: { } owner } rest ||
                !Api.Ready || rest.GetNodeOrNull<Node2D>("Necro") is not { } body ||
                body.GetClass() != "SpineSprite" ||
                body.Get("skeleton_data_res").AsGodotObject() is not Resource data) return;
            using var scope = Api.PlayerScope(owner.NetId);
            if (IsReiCampBody(Api.DisplayedProvider(SelectionModels.Rei, owner.Character), data.ResourcePath))
                __result = [body];
        }
        catch (Exception ex) { BridgeLog.Warn("Rei camp: " + ex.GetBaseException().Message); }
    }

    internal static string? CampingData(string? atlas, string? skeleton)
    {
        // Use only the matching private atlas/skeleton pair from the active
        // Core layer definition. The node name is up to the author.
        if (skeleton == null || !skeleton.StartsWith("res://", StringComparison.Ordinal) ||
            !skeleton.EndsWith(".skel", StringComparison.Ordinal) || skeleton.Contains("..") ||
            skeleton.Contains('\\') || skeleton[6..].Contains("//")) return null;
        var stem = skeleton[..^5];
        var owner = stem[6..].Split('/', 2);
        if (owner.Length != 2 || !Bridge.Characters.ContainsKey(owner[0]) ||
            !owner[1].StartsWith("spine_effects/", StringComparison.Ordinal) ||
            atlas != stem + ".atlas") return null;
        return stem + "_skel_data.tres";
    }

    private static bool LoadCampingLayer(object __0, ref Node? __result)
    {
        Node2D? sprite = null;
        try
        {
            // The exported pack only contains imported atlas/skeleton payloads.
            // Use its assembled resource and leave placement and playback to Core.
            var name = AccessTools.Property(__0.GetType(), "NodeName").GetValue(__0) as string;
            var skeleton = AccessTools.Property(__0.GetType(), "SkeletonPath").GetValue(__0) as string;
            var atlas = AccessTools.Property(__0.GetType(), "AtlasPath").GetValue(__0) as string;
            if (string.IsNullOrEmpty(name) || CampingData(atlas, skeleton) is not { } path ||
                (Godot.FileAccess.FileExists(skeleton!) && Godot.FileAccess.FileExists(atlas!)) ||
                !ResourceLoader.Exists(path) || ResourceLoader.Load<Resource>(path) is not { } data ||
                data.GetClass() != "SpineSkeletonDataResource") return true;
            using var created = ClassDB.Instantiate("SpineSprite");
            sprite = created.AsGodotObject() as Node2D;
            if (sprite == null) return true;
            sprite.Name = name!;
            sprite.Set("skeleton_data_res", data);
            __result = sprite;
            return false;
        }
        catch (Exception ex)
        {
            sprite?.Free();
            BridgeLog.Warn("Camp layer: " + ex.GetBaseException().Message);
            return true;
        }
    }

    private static MethodInfo? MerchantReady;
    private static MethodInfo? FakeMerchantLoaded;

    // SC's merchant-name heuristic also catches Core's shared event dispatchers.
    // Preserve the two publishers, not the individual skins' merchant callbacks.
    internal static void PreserveShopEvents(Harmony hooks, Assembly sc, Assembly core)
    {
        MethodInfo? Publisher(string type) =>
            core.GetType("CznCore.Presentation.SkinTransportPatches+" + type)?
                .GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
        MerchantReady = Publisher("MerchantCharacterReadyPatch");
        FakeMerchantLoaded = Publisher("FakeMerchantRoomLoadedPatch");
        if (MerchantReady == null && FakeMerchantLoaded == null) return;
        var guard = sc.GetType("STS2SkinChanger.Core.VisualPatchGuard", true)!;
        hooks.Patch(AccessTools.Method(guard, "IsMerchantFacingPatch"),
            postfix: new HarmonyMethod(typeof(RoomPresentation), nameof(KeepPublisher)));
    }

    private static void KeepPublisher(HarmonyLib.Patch __0, ref bool __result)
    {
        if (__result && __0.PatchMethod is { } method && (method == MerchantReady || method == FakeMerchantLoaded))
            __result = false;
    }

    private static object Skipped = null!;
    private static Func<string,string> Selected = null!;
    private static PropertyInfo RoomBodies = null!;
    private static PropertyInfo BodyInRooms = null!;
    private static PropertyInfo Appearance = null!;
    private static PropertyInfo Provider = null!;
    private static MethodInfo Applies = null!;
    private static MethodInfo Meta = null!;

    internal static void Install(Harmony hooks, Assembly core, Func<string,string> selected)
    {
        Selected = selected;
        Type ProfileType(string name) => core.GetType("CznCore.Presentation." + name, true)!;
        var profile = ProfileType("CharacterSkinProfile");
        RoomBodies = AccessTools.Property(profile,"NonCombatBodySkeletonPaths");
        BodyInRooms = AccessTools.Property(profile,"UseProfileBodyInRooms");
        Appearance = AccessTools.Property(profile,"Appearance");
        Provider = AccessTools.Property(Appearance.PropertyType,"ProviderId");
        Applies = AccessTools.Method(profile,"AppliesTo",[typeof(Player)]);
        Meta = AccessTools.Method(profile,"RuntimeMetaKey");
        var merchant = AccessTools.Method(ProfileType("MerchantPresentationRuntime"), "Apply", [typeof(NMerchantCharacter)]);
        Skipped = AccessTools.Constructor(merchant.ReturnType,[typeof(bool),typeof(bool),typeof(string),typeof(bool)])
            .Invoke([false,false,string.Empty,true]);
        hooks.Patch(merchant, postfix:new HarmonyMethod(typeof(RoomPresentation),nameof(CompleteSkipped)));
        hooks.Patch(AccessTools.Method(ProfileType("BodyAppearanceResources"),"Apply"),
            prefix:new HarmonyMethod(typeof(RoomPresentation),nameof(AcceptPrivateBody)),
            postfix:new HarmonyMethod(typeof(RoomPresentation),nameof(FinishRoomBody)));
        hooks.Patch(AccessTools.Method(core.GetType("CznCore.Characters.SkinAncientDialogues",true)!,"Bind"),
            prefix:new HarmonyMethod(typeof(RoomPresentation),nameof(AllowDialogue)));
    }

    // The older switcher skips a foreign owner's Apply. Its caller still expects an
    // unapplied result object, just like Core returns for a mismatched player.
    private static void CompleteSkipped(ref object? __result) => __result ??= Skipped;

    private static bool AllowDialogue(string __1, string __2) =>
        __2 != "FOOL" || !__1.StartsWith("CZN_HILDE_",StringComparison.Ordinal) ||
        Selected("fool") == "CznFoolHildeSkin";

    internal static bool MatchesRoomBody(string path, IEnumerable<string> canonical) =>
        path.StartsWith("res://sts2_skin_runtime/",StringComparison.Ordinal) && !path.Contains("..") &&
        canonical.Any(p => (p.StartsWith("res://animations/merchant/",StringComparison.Ordinal) ||
                            p.StartsWith("res://animations/rest_site/",StringComparison.Ordinal) ||
                            p.StartsWith("res://animations/characters/",StringComparison.Ordinal)) &&
                           path.EndsWith(p[5..],StringComparison.Ordinal));

    internal static bool MatchesBody(string path, string body) =>
        path == body || (path.StartsWith("res://sts2_skin_runtime/", StringComparison.Ordinal) &&
            !path.Contains("..") && path.EndsWith(body[5..], StringComparison.Ordinal));

    internal static bool HasRoomBody(string provider, string path, bool privateOnly, bool merchant)
    {
        if (!Bridge.Characters.TryGetValue(provider, out var entry)) return false;
        if (MatchesBody(path, entry.Body)) return true;
        // Some packs replace the standard file itself. Rei and Rin instead ask Core
        // to bind a private body, so the unchanged vanilla skeleton is not sufficient.
        return !privateOnly && MatchesBody(path, merchant
            ? $"res://animations/merchant/{entry.Group}/{entry.Group}_merchant_skel_data.tres"
            : $"res://animations/characters/{entry.Group}/{entry.Group}_skel_data.tres");
    }

    private static void FinishRoomBody(object? __0, Player? __1, Node2D __2, ref bool __result)
    {
        try
        {
            if (__0 == null || __1 == null || Appearance.GetValue(__0) is not { } appearance ||
                Provider.GetValue(appearance) is not string provider ||
                !Bridge.Characters.ContainsKey(provider) ||
                Applies.Invoke(__0, [__1]) is not true || __2.GetClass() != "SpineSprite" ||
                __2.Get("skeleton_data_res").AsGodotObject() is not Resource data) return;

            var merchant = __2.GetParent() is NMerchantCharacter;
            if (!__result && !HasRoomBody(provider, data.ResourcePath, BodyInRooms.GetValue(__0) is true, merchant))
                return;
            if (__2.GetParent() is NRestSiteCharacter)
            {
                if (provider == SelectionModels.Rei)
                    __2.GetNodeOrNull<CanvasItem>("SpineBoneNode/NecroFire")?.Hide();
                return;
            }
            if (merchant)
            {
                // NNecrobinderVfx re-shows HeadBoneNode whenever an animation starts.
                if (provider is SelectionModels.Narja or SelectionModels.Rei)
                    __2.GetNodeOrNull<CanvasItem>("HeadBoneNode/SteppedFireMix_dark")?.Hide();
                return;
            }

            // StandaloneDefeatPresentation skips both scale and death animation when
            // SC has already installed the body. Let Core run its normal finishing once.
            if (__result) return;
            for (var node = __2.GetParent(); node != null; node = node.GetParent())
                if (node is NGameOverScreen) { __result = true; return; }
        }
        catch (Exception ex) { BridgeLog.Warn("Room body: " + ex.GetBaseException().Message); }
    }

    // Core checks the canonical paths even for profiles that keep the authored
    // room body until an outfit is chosen. Save the alias as the return path.
    internal static bool CanAliasRoomBody(object profile, string path) =>
        Appearance.GetValue(profile) is { } appearance &&
        Provider.GetValue(appearance) is string provider && Bridge.Characters.ContainsKey(provider) &&
        RoomBodies.GetValue(profile) is IEnumerable<string> declared && MatchesRoomBody(path, declared);

    private static void AcceptPrivateBody(object? __0, Player? __1, Node2D __2)
    {
        if (__0 == null || __1 == null || __2.GetClass() != "SpineSprite" ||
            __2.Get("skeleton_data_res").AsGodotObject() is not Resource original ||
            !CanAliasRoomBody(__0, original.ResourcePath) ||
            Applies.Invoke(__0,[__1]) is not true) return;
        if (Meta.Invoke(__0,["noncombat_body_appearance"]) is string key && !__2.HasMeta(key))
            __2.SetMeta(key,original.ResourcePath);
    }
}
