using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Modding;
using STS2SkinChanger.Core;

[assembly: InternalsVisibleTo("STS2SkinChanger.RuntimeTests")]
namespace WhiteCat.Czn;

internal static class BridgeLog
{
    public static void Info(string line) => GD.Print("[CznSkinBridge] " + line);
    public static void Warn(string line) => GD.PrintErr("[CznSkinBridge] " + line);
}

#if !CZN_EMBEDDED
[ModInitializer(nameof(Initialize))]
#endif
public static class Bridge
{
    internal const string Id = "WhiteCat.CznSkinBridge";
    private static readonly Harmony Hooks = new(Id);
    internal static readonly Dictionary<string,(string Group, string Body)> Characters =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["CznIroncladRinSkin"] = ("ironclad", "body"),
            ["CznIroncladChizuruSkin"] = ("ironclad", "1060_chizuru_ironclad_body/1060_chizuru_ironclad_body"),
            ["CznFoolHildeSkin"] = ("fool", "body"),
            ["CznSilentTressaSkin"] = ("silent", "1009_tressa_silent_body/1009_tressa_silent_body"),
            ["CznRegentHeidemarieSkin"] = ("regent", "30093_heidemarie_regent_body/30093_heidemarie_regent_body"),
            ["CznNecrobinderNarjaSkin"] = ("necrobinder", "narja_body"),
            ["CznDefectSerenielSkin"] = ("defect", "30075_sereniel_defect_body/30075_sereniel_defect_body"),
            ["CznWatcherMeirinSkin"] = ("watcher", "meirin_body")
        };

    internal static Assembly? Loaded(string name) =>
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);

    public static void Initialize()
    {
        var sc = Loaded("Gurio.SkinChanger");
        var core = Loaded("CznCore");
        if (sc == null || core == null || Harmony.HasAnyPatches(Id)) return;
        try
        {
            var legacy = sc.GetType("STS2SkinChanger.Core.SkinPresentationApi") == null;
            if (legacy && sc.GetType("STS2SkinChanger.Core.CznPresentationBridge") == null)
                throw new NotSupportedException("Unsupported Skin Changer. Please update.");
            if (legacy) LegacyDeclaration.Install(Hooks,sc);
            else
            {
                if (!Register()) return;
                CznPresentationBridge.EnsureInstalled();
                CznRelicCollectionCompat.Install(Hooks);
                if (ModManager.Mods.Any(m => m.manifest?.id == "HildeFoolSkin"))
                    Hooks.CreateClassProcessor(typeof(HildeAncientDialogueCompat)).Patch();
            }
            AppearanceRouting.Install(Hooks, sc, core);
            BridgeLog.Info("1.0.0 active / " + (legacy ? "existing presentation hooks" : "external adapter"));
        }
        catch (Exception ex)
        {
            Hooks.UnpatchAll(Id);
            BridgeLog.Warn("Initialization failed: " + ex);
        }
    }

    // Kept out of Initialize so public builds with built-in hooks never resolve the new API.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Register()
    {
        var adapter = new SkinPresentationAdapter(
            (provider, assembly) => {
                if (Characters.ContainsKey(assembly.GetName().Name ?? ""))
                    CznPresentationBridge.RegisterAssembly(provider, assembly);
            },
            CznPresentationBridge.ReapplySelection,
            (visual, character, group) => CznPresentationBridge.ApplyPreviewBody(visual, character, group),
            CznPresentationBridge.BeginNonCombatOwnerScope,
            CombatHudResourceLifecycle.BeforeEnergyCounterReplacement,
            (type, method) => type == typeof(AncientDialogueSet) && method == nameof(AncientDialogueSet.PopulateLocKeys),
            HildeAncientDialogueCompat.OwnsPatch);
        return SkinPresentationApi.Register(Id, adapter,
            ["CznStyleUI", "CznMainMenu", "CznCore", "CznNineCharacter", "CznOlgaCharacter", "CznTipheraCharacter"],
            Characters.ToDictionary(k => k.Key, k => (k.Value.Group, $"res://{k.Key}/animations/body/{k.Value.Body}_skel_data.tres")));
    }
}
