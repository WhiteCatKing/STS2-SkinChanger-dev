using MegaCrit.Sts2.Core.Modding;
using STS2SkinChanger;
using STS2SkinChanger.Core;

internal static class NativePackageDeclarationTests
{
    private const string Owner = "STS2SkinChanger.RuntimeTests";
    private static readonly Dictionary<string,(string Group,string Body)> Characters = new();

    // IL fixture only: executing an adapter while probing would fail this test.
    private static SkinPresentationAdapter MakeAdapter() => throw new Exception("Unexpected adapter execution");
    private static bool RegisterFixture()
    {
        var adapter = MakeAdapter();
        return SkinPresentationApi.Register(Owner, adapter, ["Example.Ui", "Example.Menu", "Absent"], Characters);
    }

    internal static Mod Package(string id, string root = "", params string[] dependencies) => new()
    {
        path = root,
        state = ModLoadState.None,
        manifest = new ModManifest { id = id, name = id, hasDll = true,
            dependencies = dependencies.Select(s => new ModDependency(s)).ToList() }
    };

    internal static void Run()
    {
        var self = Package(Entry.ModId);
        var adapter = Package(Owner, AppContext.BaseDirectory, Entry.ModId, "Example.Core");
        var core = Package("Example.Core");
        var ui = Package("Example.Ui");
        var menu = Package("Example.Menu");
        var skin = Package("Example.Skin");
        Mod[] mods = [self, core, ui, skin, menu, adapter];
        var found = NativePackageDeclarations.Discover(mods);
        if (!found.SetEquals(["Example.Ui", "Example.Menu"]) ||
            !NativePackageDeclarations.Discover(mods.Reverse()).SetEquals(found))
            throw new Exception("Literal native declarations must apply before the adapter and only to declared packages.");
        if (NativePackageDeclarations.Discover(mods.Where(m => m != core)).Count != 0 ||
            NativePackageDeclarations.Discover(mods.Where(m => m != adapter)).Count != 0)
            throw new Exception("Missing/disabled dependencies or adapters cannot reserve native packages.");
        adapter.state = ModLoadState.DisabledDuplicate;
        if (NativePackageDeclarations.Discover(mods).Count != 0)
            throw new Exception("Disabled duplicate adapter must not be scanned.");
        Console.WriteLine("Native declaration order, inactive adapters and unrelated skins passed.");
    }
}
