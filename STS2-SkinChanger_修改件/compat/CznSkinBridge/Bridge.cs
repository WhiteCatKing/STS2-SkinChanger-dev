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
        new(StringComparer.OrdinalIgnoreCase);

    internal static void Discover(Mod mod, Action<string> warn)
    {
        if (mod.manifest is not { id: { } id, hasDll: true, hasPck: true } manifest ||
            mod.state is not (ModLoadState.None or ModLoadState.Loaded) || Characters.ContainsKey(id) ||
            !SkinDiscovery.Candidate(id, manifest.affectsGameplay,
                manifest.dependencies?.Any(d => d.id == "CznCore") == true)) return;
        try
        {
            if (SkinDiscovery.Read(mod.path, id) is { } entry) Characters.Add(id, entry);
            else if (id.StartsWith("Czn") && id.EndsWith("Skin") && id != "CznEnemySkin")
                warn($"No unambiguous character declaration for {id}. Skipping.");
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or OverflowException)
        {
            warn($"Cannot inspect {id}: {ex.Message}");
        }
    }

    // Do not lose core selection routing when an optional presentation surface changes.
    internal static void Optional(string feature, Action<Harmony> install)
    {
        var hooks = new Harmony(Id + "." + feature);
        try { install(hooks); }
        catch (Exception e)
        {
            hooks.UnpatchAll(hooks.Id);
            BridgeLog.Warn($"Skipped {feature}: {e.GetBaseException().Message}");
        }
    }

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
            foreach (var mod in ModManager.Mods) Discover(mod, BridgeLog.Warn);
            if (!legacy)
            {
                try { ExternalSkins.Discover(sc, ModManager.Mods, BridgeLog.Warn); }
                catch (Exception ex) { BridgeLog.Warn("Independent skins: " + ex.GetBaseException().Message); }
            }
            BridgeLog.Info($"Detected {Characters.Count} CznCore skins: {string.Join(", ", Characters.Keys)}");
            BridgeLog.Info($"Independent candidates: {string.Join(", ", ExternalSkins.Providers)}");
            if (Characters.Count == 0 && ExternalSkins.Providers.Count == 0)
                BridgeLog.Info("No active CZN character skins. Check enabled packs, their dependencies and load order, then restart.");
            if (legacy) LegacyDeclaration.Install(Hooks,sc);
            else
            {
                if (!Register()) return;
                Optional("style-ui", h => StyleUiRecovery.Restore(sc, h));
                CznPresentationBridge.EnsureInstalled();
                Optional("shop-events", h => RoomPresentation.PreserveShopEvents(h, sc, core));
                RoomPresentation.InstallCamp(core);
                SelectionModels.Install(sc);
                if (Characters.ContainsKey(SelectionModels.Rei))
                    Optional("camp-companion", h => CampCompanion.Install(h, sc));
                if (ExternalSkins.Providers.Count != 0) SelectionModels.InstallExternal(sc);
                if (core.GetType("CznCore.Presentation.CharacterSelectDescriptionLayout") is { } layout)
                    Optional("description", h => h.Patch(AccessTools.Method(layout, "Restore", Type.EmptyTypes),
                        transpiler: new HarmonyMethod(typeof(Bridge), nameof(GuardLayoutCleanup))));
                Optional("relics", CznRelicCollectionCompat.Install);
                if (ModManager.Mods.Any(m => m.manifest?.id == "HildeFoolSkin"))
                    Optional("hilde", h => h.CreateClassProcessor(typeof(HildeAncientDialogueCompat)).Patch());
            }
            AppearanceRouting.Install(Hooks, sc, core);
            BridgeLog.Info("1.1.7 active / " + (legacy ? "existing presentation hooks" : "external adapter"));
        }
        catch (Exception ex)
        {
            Hooks.UnpatchAll(Id);
            BridgeLog.Warn("Initialization failed: " + ex);
        }
    }

    // The outgoing background may already have disconnected its resize handler.
    // Preserve every other part of CznCore's restore, including the native text.
    private static IEnumerable<CodeInstruction> GuardLayoutCleanup(IEnumerable<CodeInstruction> instructions) =>
        instructions.MethodReplacer(typeof(Control).GetEvent(nameof(Control.Resized))!.RemoveMethod!,
            AccessTools.Method(typeof(Bridge), nameof(DisconnectResize)));

    private static void DisconnectResize(Control frame, Action layout)
    {
        if (GodotObject.IsInstanceValid(frame) && frame.IsConnected(Control.SignalName.Resized, Callable.From(layout)))
            frame.Resized -= layout;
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
            Characters);
    }
}
