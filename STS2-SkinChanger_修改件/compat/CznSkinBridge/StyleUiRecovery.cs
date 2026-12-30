using System.Collections;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace WhiteCat.Czn;

// Earlier switchers record an isolated provider as Loaded without running its DLL.
// Registration handles pending mods. Only recover the exact instance already intercepted.
internal static class StyleUiRecovery
{
    private const string Ui = "CznStyleUI";
    private static Mod? recovering;

    internal static void Restore(Assembly sc, Harmony hooks)
    {
        if (ModManager.State != default || !ModManager.PlayerAgreedToModLoading || recovering != null) return;
        var copies = ModManager.Mods.Where(m => m.manifest?.id == Ui &&
            m.state is ModLoadState.Loaded or ModLoadState.None).ToArray();
        if (copies.Length != 1 || copies[0] is not { state: ModLoadState.Loaded } mod ||
            mod.manifest is not { hasDll: true, hasPck: true, affectsGameplay: false } ||
            mod.assemblies.Count != 0 || mod.errors is { Count: > 0 } || Bridge.Loaded(Ui) != null) return;

        var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader", true)!;
        if (AccessTools.Field(loader, "ManagedModInstances")?.GetValue(null) is not ISet<Mod> isolated ||
            !isolated.Contains(mod)) return;
        var dll = Path.GetFullPath(Path.Combine(mod.path, Ui + ".dll"));
        if (!File.Exists(dll) || !File.Exists(Path.ChangeExtension(dll, ".pck")) ||
            AccessTools.Field(loader, "ProviderAssemblies")?.GetValue(null) is not IDictionary providers ||
            providers[Ui] is not { } source ||
            AccessTools.Property(source.GetType(), "AssemblyPath")?.GetValue(source) is not string path ||
            !string.Equals(dll, path, StringComparison.Ordinal) ||
            AccessTools.Method(loader, "IsProviderLoadCandidate", [typeof(Mod)])?.Invoke(null, [mod]) is not true ||
            AccessTools.Method(sc.GetType("STS2SkinChanger.Core.SkinPresentationApi"), "IsNative",
                [typeof(string)])?.Invoke(null, [Ui]) is not true)
        {
            BridgeLog.Warn("Cannot confirm isolated Style UI. Place the bridge before Style UI and restart.");
            return;
        }

        var refresh = AccessTools.Method(loader, "RefreshDeclarations", [typeof(IReadOnlySet<string>)])
            .CreateDelegate<Action<IReadOnlySet<string>>>();
        var load = AccessTools.Method(typeof(ModManager), "TryLoadMod", [typeof(Mod)]).CreateDelegate<Action<Mod>>();
        var notify = AccessTools.Method(typeof(ModManager), "InvokeOnModDetected", [typeof(Mod)]);
        // The switcher already raised OnModDetected for this object. Other mods must still be notified.
        hooks.Patch(notify, prefix: new HarmonyMethod(typeof(StyleUiRecovery), nameof(AllowNotification)));
        recovering = mod;
        try
        {
            mod.state = ModLoadState.None;
            refresh(new HashSet<string> { Ui });
            isolated.Remove(mod);
            providers.Remove(Ui);
            load(mod);
            if (mod.state == ModLoadState.Loaded && mod.errors is not { Count: > 0 })
                BridgeLog.Info("Restored isolated CznStyleUI through the game loader.");
            else
                BridgeLog.Warn($"Style UI initialization failed ({mod.state}). Check the original mod and dependencies.");
        }
        finally
        {
            if (mod.state == ModLoadState.None) mod.state = ModLoadState.Loaded;
            recovering = null;
            hooks.Unpatch(notify, HarmonyPatchType.Prefix, hooks.Id);
        }
    }

    private static bool AllowNotification(Mod __0) => !ReferenceEquals(__0, recovering);
}
