using System.Collections;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.TestSupport;

static class StartupTest
{
    static bool Quiet() => false;
    static bool Log(string __0) { Console.WriteLine(__0); return false; }
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static void Main(string[] args)
    {
        const string id = "CznStyleUI";
        var mode = args[2];
        if (args.Length > 3) Assembly.LoadFrom(args[3]);
        var manager = typeof(ModManager);
        var sc = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "Gurio.SkinChanger.dll"));
        var bridge = Assembly.LoadFrom(args[0]);
        var loader = sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoader", true)!;
        var h = new Harmony("WhiteCat.Czn.Offline");
        foreach (var level in new[] { "Info", "Warn" })
        {
            h.Patch(AccessTools.Method(sc.GetType("STS2SkinChanger.Core.ModLog"), level),
                prefix: new HarmonyMethod(typeof(StartupTest), nameof(Quiet)));
            h.Patch(AccessTools.Method(bridge.GetType("WhiteCat.Czn.BridgeLog"), level),
                prefix: new HarmonyMethod(typeof(StartupTest), nameof(Log)));
        }
        h.Patch(AccessTools.Method(typeof(MegaCrit.Sts2.Core.Logging.Logger), "GetIsRunningFromGodotEditor"),
            prefix: new HarmonyMethod(typeof(StartupTest), nameof(Quiet)));
        foreach (var log in AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Logging.Log))
                     .Where(m => m.Name is "Info" or "Error" or "Warn"))
            h.Patch(log, prefix: new HarmonyMethod(typeof(StartupTest), nameof(Quiet)));
        TestMode.IsOn = true;
        var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(Path.Combine(args[1], id + ".json")),
            new JsonSerializerOptions { IncludeFields = true })!;
        var ui = new Mod { manifest = manifest, path = args[1] };
        var core = new Mod { manifest = new ModManifest { id = "CznCore", version = "3.0.2" },
            state = ModLoadState.Loaded, path = AppContext.BaseDirectory };
        var version = AccessTools.Field(typeof(Mod), "version");
        object?[] values = ["3.0.2", null];
        AccessTools.Method(version.FieldType, "TryFromString").Invoke(null, values);
        version.SetValue(core, values[1]);
        var mods = new List<Mod> { core, ui };
        AccessTools.Field(manager, "_mods").SetValue(null, mods);
        AccessTools.Field(manager, "_settings").SetValue(null, new ModSettings { PlayerAgreedToModLoading = true });
        AccessTools.Field(loader, "_reflectionTargetsReady").SetValue(null, true);
        AccessTools.Field(loader, "_initialized").SetValue(null, true);
        h.CreateClassProcessor(sc.GetType("STS2SkinChanger.Core.ManagedSkinModLoadPatch",true)).Patch();
        int count = 0, detected = 0;
        ModManager.TestInitializers[id] = () => count++;
        ModManager.OnModDetected += mod => { if (mod == ui) detected++; };
        var load = AccessTools.Method(manager, "TryLoadMod").CreateDelegate<Action<Mod>>();
        var isolated = (ISet<Mod>)AccessTools.Field(loader,"ManagedModInstances").GetValue(null)!;
        if (mode == "disabled") ui.state = ModLoadState.Disabled;
        if (mode == "native") ui.state = ModLoadState.Loaded;
        if (mode == "late" || mode == "duplicate")
        {
            load(ui);
            Require(isolated.Contains(ui) && count == 0 && detected == 1, $"isolation missing {ui.state} {count} {detected}");
            if (mode == "duplicate") mods.Add(new Mod { manifest = manifest, path = args[1] });
        }
        if (args.Length > 3)
        {
            var init = AccessTools.Method(bridge.GetType("WhiteCat.Czn.Bridge"), "Initialize");
            init.Invoke(null, null);
            init.Invoke(null, null);
            Require(Harmony.HasAnyPatches("WhiteCat.CznSkinBridge"), "bridge not installed");
        }
        else Require((bool)AccessTools.Method(bridge.GetType("WhiteCat.Czn.Bridge"), "Register").Invoke(null, null)!, "register");
        Require(mode is "early" or "late" or "native" or "disabled" or "duplicate", "unknown mode");
        if (args.Length <= 3)
        {
            for (int i = 0; i < 2; i++)
                AccessTools.Method(bridge.GetType("WhiteCat.Czn.StyleUiRecovery"), "Restore").Invoke(null, [sc, h]);
        }
        if (mode == "early") load(ui);
        if (mode is "late" or "early")
        {
            Require(ui.state == ModLoadState.Loaded && count == 1 && detected == 1 && !isolated.Contains(ui),
                $"bad result {ui.state} count={count} events={detected}");
            var sources = (IDictionary)AccessTools.Field(loader,"ProviderAssemblies").GetValue(null)!;
            Require(!sources.Contains(id), "stale source");
        }
        else Require(count == 0 && (mode != "disabled" || ui.state == ModLoadState.Disabled), "unexpected load");
        Console.WriteLine($"PASS {mode} state={ui.state} count={count} detected={detected}");
    }
}
