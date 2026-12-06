using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;

/// <summary>
/// Bone-hand wiring for 1.0.41.35 (BlueWitchNecrobinder whole pack + BlueWitchNecroHand__ hand):
/// the whole pack draws its "mother" only while Osty follows an owner running it, the hand binds
/// only from an explicit choice, and the hand package's DLL never becomes a behavior assembly.
/// </summary>
internal static class BlueWitchCompanionGateTests
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const string CompatHarmonyId = Entry.ModId + ".bluewitch-companion";
    private static bool _ownerDraws;

    internal static void Run()
    {
        VerifyFollowDecision();
        VerifyHandSelectionSource();
        var harmony = new Harmony("sc-tests.bluewitch-companion");
        try
        {
            var skip = new HarmonyMethod(typeof(BlueWitchCompanionGateTests), nameof(SkipLog));
            foreach (var level in new[] { "Info", "Warn", "Error" })
                harmony.Patch(AccessTools.Method(typeof(ModLog), level), prefix: skip);
            VerifyHandPackageSkipsBehaviorRegistration();
            VerifyAuthorCompanionGate(harmony);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            new Harmony(CompatHarmonyId).UnpatchAll(CompatHarmonyId);
            STS2SkinChanger.RuntimeTests.BattleAppearance.Current = null;
            var prepared = (IList)typeof(BlueWitchCompanionCompat).GetField("Prepared", Static)!.GetValue(null)!;
            foreach (var hooks in prepared.Cast<object>().ToArray())
            {
                if (ReferenceEquals(hooks.GetType().GetProperty("Assembly")!.GetValue(hooks), typeof(BlueWitchCompanionGateTests).Assembly))
                    prepared.Remove(hooks);
            }
        }

        Console.WriteLine("Blue witch companion gate tests passed.");
    }

    private static void VerifyFollowDecision()
    {
        Require(BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: null, decoupled: false),
            "本机“跟随角色皮肤”：本机与队友的整包魔女均应画母亲。");
        Require(!BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: null, decoupled: true),
            "本机已解耦（手部、游戏默认、鸡煲、魄罗、其它骨手包都会解耦）：整包魔女不能再挂母亲。");
        Require(!BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: null, decoupled: false, localProviderVariantId: "redhood_bot01"),
            "存在独立魄罗变体时：整包魔女不能再挂母亲。");
        Require(BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: STS2SkinChanger.Ui.OstySkinChoices.FollowOwnerOptionId, decoupled: true),
            "逐只手选切回“跟随角色皮肤”：整包魔女应恢复画母亲。");
        Require(!BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: SkinCatalog.BaseOptionId, decoupled: false),
            "逐只显式手选游戏默认（__base__）必须与“跟随”区分，挡住整包魔女挂母亲。");
        Require(!BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: BlueWitchHandCompat.Provider, decoupled: false),
            "逐只显式选了独立手部：整包魔女不能再挂母亲。");
        Require(!BlueWitchCompanionCompat.CompanionFollowsOwner(manualPetSkin: "Moe-Necrobinder", decoupled: false),
            "逐只显式选了其它骨手包：整包魔女不能再挂母亲。");
    }

    private static void VerifyHandSelectionSource()
    {
        const string hand = BlueWitchHandCompat.Provider;
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: hand, decoupled: false, localSelection: SkinCatalog.BaseOptionId) == hand,
            "逐只显式手部值应按该随从绑定手部。");
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: STS2SkinChanger.Ui.OstySkinChoices.FollowOwnerOptionId, decoupled: true, localSelection: hand) == null,
            "逐只切回“跟随角色皮肤”时不挂独立手部。");
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: "poro:base", decoupled: true, localSelection: hand) == null,
            "逐只切到魄罗时不挂独立手部。");
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: null, decoupled: false, localSelection: hand) == null,
            "本机处于跟随时不挂独立手部（跟随由主人整包负责）。");
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: null, decoupled: true, localSelection: hand) == hand,
            "本机手选独立手部时按本机选择绑定（本机与队友同路径）。");
        Require(BlueWitchHandCompat.HandSelectionSource(manualPetSkin: null, decoupled: true, localSelection: hand, localProviderVariantId: "redhood_bot01") == null,
            "已选魄罗变体时让位给魄罗，不挂独立手部。");
    }

    private static void VerifyHandPackageSkipsBehaviorRegistration()
    {
        const string hand = BlueWitchHandCompat.Provider;
        const string control = "SkinChangerTestsWholeWitchPack";
        var loader = typeof(Entry).Assembly.GetType("STS2SkinChanger.Core.ManagedSkinModLoader", true)!;
        var remember = loader.GetMethod("RememberProviderAssembly", Static)!;
        var registered = (IDictionary)loader.GetField("ProviderAssemblies", Static)!.GetValue(null)!;
        var identities = (IDictionary)loader.GetField("ProviderAssemblySourcesByIdentity", Static)!.GetValue(null)!;
        var root = Path.Combine(Path.GetTempPath(), "sc-tests-bluewitch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // Any managed DLL will do: registration only reads metadata and never runs it.
            var source = typeof(BlueWitchCompanionGateTests).Assembly.Location;
            foreach (var id in new[] { hand, control }) File.Copy(source, Path.Combine(root, id + ".dll"));
            Mod ModFor(string id) => new() { path = root, manifest = new ModManifest { id = id, name = id, hasDll = true } };
            SkinProviderProbe ProbeFor(string id) => new(id, root, 1, 0, 0, 0, 0, false, ManifestId: id);

            remember.Invoke(null, [ModFor(hand), ProbeFor(hand)]);
            Require(!registered.Contains(hand),
                "独立手部包只提供 PCK 帧图，它的 DLL（含 AttachMother / MotherPositionPatch）不能登记为行为程序集。");
            remember.Invoke(null, [ModFor(control), ProbeFor(control)]);
            Require(registered.Contains(control), "对照：同一份 DLL 换成普通包 ID 仍按原流程登记，跳过只针对独立手部。");
        }
        finally
        {
            registered.Remove(hand);
            registered.Remove(control);
            foreach (var key in identities.Keys.Cast<object>().ToArray())
            {
                var path = identities[key]?.GetType().GetProperty("AssemblyPath")?.GetValue(identities[key]) as string;
                if (path?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) identities.Remove(key);
            }
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyAuthorCompanionGate(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(BlueWitchCompanionCompat), nameof(BlueWitchCompanionCompat.OwnerPackDrawsCompanion)),
            prefix: new HarmonyMethod(typeof(BlueWitchCompanionGateTests), nameof(StubOwnerDraws)));
        var assembly = typeof(BlueWitchCompanionGateTests).Assembly;
        BlueWitchCompanionCompat.Prepare(assembly);
        // A provider is re-activated on every hot switch back to it.
        BlueWitchCompanionCompat.Prepare(assembly);

        var attach = AccessTools.Method(typeof(STS2SkinChanger.RuntimeTests.BattleAppearance), "AttachMother");
        var offset = AccessTools.Method(typeof(STS2SkinChanger.RuntimeTests.MotherPositionPatch), "Postfix");
        foreach (var method in new[] { attach, offset })
        {
            Require(Harmony.GetPatchInfo(method)?.Prefixes.Count(patch => patch.owner == CompatHarmonyId) == 1,
                $"{method.DeclaringType!.Name}.{method.Name} 必须且只挂一个随从归属门控。");
        }

        var osty = Companion();
        var appearance = new STS2SkinChanger.RuntimeTests.BattleAppearance();
        _ownerDraws = true;
        appearance.AttachMother(osty);
        Require(ReferenceEquals(appearance.AttachedTo, osty), "跟随时整包魔女照常给骨手挂母亲。");

        appearance.AttachedTo = null;
        _ownerDraws = false;
        appearance.AttachMother(osty);
        Require(appearance.AttachedTo == null, "骨手已手选（手部、默认等）时必须挡住作者的 AttachMother。");

        var position = Vector2.Zero;
        _ownerDraws = true;
        STS2SkinChanger.RuntimeTests.MotherPositionPatch.Postfix(osty.Entity, ref position);
        Require(position.X == 160f, "跟随时保留作者的母亲站位偏移。");
        position = Vector2.Zero;
        _ownerDraws = false;
        STS2SkinChanger.RuntimeTests.MotherPositionPatch.Postfix(osty.Entity, ref position);
        Require(position == Vector2.Zero, "骨手已手选时必须挡住作者的母亲站位偏移。");

        // Rebuild boundary: detach only the mother bound to this exact Osty node.
        _ownerDraws = true;
        appearance.AttachMother(osty);
        STS2SkinChanger.RuntimeTests.BattleAppearance.Current = appearance;
        BlueWitchCompanionCompat.ReleaseMother(Companion());
        Require(appearance.Detached == 0, "别的骨手节点重建时不能卸下这只骨手的母亲。");
        BlueWitchCompanionCompat.ReleaseMother(osty);
        Require(appearance.Detached == 1, "重建这只骨手前必须同步卸下作者挂在它上面的母亲。");
    }

    private static NCreature Companion()
    {
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        var creature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        typeof(Creature).GetField("_petOwner", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(creature, player);
        var node = (NCreature)RuntimeHelpers.GetUninitializedObject(typeof(NCreature));
        typeof(NCreature).GetField("<Entity>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(node, creature);
        return node;
    }

    private static bool StubOwnerDraws(ref bool __result)
    {
        __result = _ownerDraws;
        return false;
    }

    private static bool SkipLog() => false;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

namespace STS2SkinChanger.RuntimeTests
{
    // Shape of BlueWitchNecrobinder 2.0.4 (static IL: BattleAppearance 06000011/16/17, field
    // motherNode; MotherPositionPatch.Postfix 0600007C), named under this assembly as the pack is.
    internal sealed class BattleAppearance
    {
        internal static BattleAppearance? Current;
        private NCreature? motherNode;
        internal NCreature? AttachedTo;
        internal int Detached;

        internal static BattleAppearance? For(Creature creature) => Current;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void AttachMother(NCreature node)
        {
            AttachedTo = node;
            motherNode = node;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void DetachMother()
        {
            Detached++;
            motherNode = null;
        }
    }

    internal static class MotherPositionPatch
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Postfix(Creature osty, ref Vector2 __result) => __result += new Vector2(160f, 0f);
    }
}
