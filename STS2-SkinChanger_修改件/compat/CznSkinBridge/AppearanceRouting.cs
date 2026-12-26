using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;

namespace WhiteCat.Czn;

// Core 2.4 caches a second choice per player. Read the active switcher selection at
// both boundaries. Never write to the other mod's run history or preference files.
internal static class AppearanceRouting
{
    private sealed record Slot(string Group, string Provider, string Profile, object Default);
    private static readonly Dictionary<Type, List<Slot>> Targets = new();
    private static ConstructorInfo Choice = null!;
    private static Func<string,string> Displayed = null!;
    private static Func<string,string,bool> Select = null!;
    private static Func<ulong,IDisposable?> Scope = null!;
    private static Func<Player,bool> Preview = null!;
    private static Func<Type,object?> Current = null!;
    private static Func<bool> RunActive = null!;
    private static Func<string,IReadOnlyList<string>> Variants = null!;
    private static PropertyInfo ProfileId = null!;
    private static PropertyInfo Catalog = null!;
    private static readonly Dictionary<string,object> Outfits = new();
    [ThreadStatic] private static bool Switching;

    internal static void Install(Harmony hooks, Assembly sc, Assembly core)
    {
        Type Sc(string type) => sc.GetType("STS2SkinChanger.Core." + type, true)!;
        Type Czn(string type) => core.GetType("CznCore.Presentation." + type, true)!;
        var service = Sc("SkinService");
        var catalog = Czn("CharacterAppearanceCatalog");
        var choice = Czn("CharacterAppearanceChoice");
        Choice = AccessTools.Constructor(choice, [typeof(string), typeof(string)]);
        ProfileId = AccessTools.Property(choice, "ProfileId");
        Catalog = AccessTools.Property(service, "Catalog");
        Displayed = AccessTools.Method(service,"GetDisplayedSelection").CreateDelegate<Func<string,string>>();
        var api = sc.GetType("STS2SkinChanger.Core.SkinPresentationApi");
        Scope = (api?.GetMethod("PlayerScope") ?? AccessTools.Method(Sc("MultiplayerSkinSync"),"BeginPlayerSelectionScope",[typeof(ulong)]))
            .CreateDelegate<Func<ulong,IDisposable?>>();
        Preview = (api?.GetMethod("IsPreview") ?? AccessTools.Method(Sc("FrameworkModelPreview"),"IsPreviewPlayer"))
            .CreateDelegate<Func<Player,bool>>();
        Current = AccessTools.Method(catalog,"Current").CreateDelegate<Func<Type,object?>>();
        hooks.Patch(AccessTools.Method(Czn("CharacterSkinModBootstrap"),"Init"), prefix: Hook(nameof(Capture)));
        hooks.Patch(AccessTools.Method(catalog,"Choice"), postfix: Hook(nameof(Align)));
        hooks.Patch(AccessTools.Method(catalog,"ForPlayer"), prefix: Hook(nameof(PlayerChoice)));
        Bridge.Optional("rooms", h => RoomPresentation.Install(h,core,Displayed));
        Bridge.Optional("outfits", h =>
        {
            Select = AccessTools.Method(service,"ApplySelection",[typeof(string),typeof(string)]).CreateDelegate<Func<string,string,bool>>();
            RunActive = AccessTools.PropertyGetter(catalog,"RunActive").CreateDelegate<Func<bool>>();
            Variants = AccessTools.Method(catalog,"VariantIds").CreateDelegate<Func<string,IReadOnlyList<string>>>();
            h.Patch(AccessTools.Method(Czn("AppearanceSelection"),"Choose"), prefix: Hook(nameof(BeforeChoose)), postfix: Hook(nameof(AfterChoose)));
        });
    }
    private static HarmonyMethod Hook(string name) => new(typeof(AppearanceRouting), name);

    private static void Capture(Type __0, object __1)
    {
        var provider = __0.Assembly.GetName().Name;
        if (provider == null || !Bridge.Characters.TryGetValue(provider, out var entry)) return;
        var profile = AccessTools.Property(__1.GetType(), "ProfileId").GetValue(__1) as string;
        var target = AccessTools.Method(__1.GetType(), "ResolveTargetCharacterType").Invoke(__1,null) as Type;
        if (profile == null || target == null) return;
        if (!Targets.TryGetValue(target, out var slots)) Targets[target] = slots = [];
        if (!slots.Any(s => s.Profile == profile))
            slots.Add(new(entry.Group,provider,profile,Choice.Invoke([profile,"default"])));
    }

    private static void Align(Type __0, ref object? __result)
    {
        if (!Targets.TryGetValue(__0, out var slots) || Catalog.GetValue(null) == null) return;
        var selected = Displayed(slots[0].Group);
        var slot = slots.Find(s => s.Provider.Equals(selected, StringComparison.OrdinalIgnoreCase));
        if (slot == null) { __result = null; return; }
        if (__result != null && Equals(ProfileId.GetValue(__result),slot.Profile)) return;
        __result = Outfits.GetValueOrDefault(slot.Profile, slot.Default);
    }

    private static bool PlayerChoice(Player __0, ref object? __result)
    {
        var type = __0.Character?.GetType();
        if (type == null || !Targets.ContainsKey(type) || Catalog.GetValue(null) == null) return true;
        using var scope = Preview(__0) ? null : Scope(__0.NetId);
        __result = Current(type);
        return false;
    }

    private static bool BeforeChoose(Type __0, string __1, string __2, ref bool __result)
    {
        if (Switching || !Targets.TryGetValue(__0, out var slots) ||
            slots.Find(s => s.Profile == __1) is not { } next || Catalog.GetValue(null) == null ||
            Displayed(next.Group) == next.Provider) return true;
        // Validate the request against the framework, including its in-run lock.
        if (RunActive() || !Variants(__1).Contains(__2)) { __result = false; return false; }
        Switching = true;
        try { return Select(next.Group,next.Provider); }
        finally { Switching = false; }
    }

    private static void AfterChoose(Type __0, string __1, string __2, bool __result)
    {
        if (!__result || !Targets.TryGetValue(__0, out var slots) ||
            slots.Find(s => s.Profile == __1) is not { } slot) return;
        Outfits[__1] = Choice.Invoke([__1,__2]);
        SelectionModels.OutfitChanged(__0, slot.Group, slot.Provider);
    }
}
