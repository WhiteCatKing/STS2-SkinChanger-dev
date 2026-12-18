using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using System.Reflection;

namespace WhiteCat.Czn;

internal static class RoomPresentation
{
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
            prefix:new HarmonyMethod(typeof(RoomPresentation),nameof(AcceptPrivateBody)));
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

    // Core tests its declared canonical paths. Recognize only the private copy on
    // this player's own Spine node. Leave the actual swap and animation to Core.
    private static void AcceptPrivateBody(object? __0, Player? __1, Node2D __2)
    {
        if (__0 == null || __1 == null || __2.GetClass() != "SpineSprite" ||
            __2.Get("skeleton_data_res").AsGodotObject() is not Resource original ||
            BodyInRooms.GetValue(__0) is not true || Appearance.GetValue(__0) is not { } appearance ||
            Provider.GetValue(appearance) is not string provider || !Bridge.Characters.ContainsKey(provider) ||
            RoomBodies.GetValue(__0) is not IEnumerable<string> declared ||
            !MatchesRoomBody(original.ResourcePath, declared) ||
            Applies.Invoke(__0,[__1]) is not true) return;
        if (Meta.Invoke(__0,["noncombat_body_appearance"]) is string key && !__2.HasMeta(key))
            __2.SetMeta(key,original.ResourcePath);
    }
}
