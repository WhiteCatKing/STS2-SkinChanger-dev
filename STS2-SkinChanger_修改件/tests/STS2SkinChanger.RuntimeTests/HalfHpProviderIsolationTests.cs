using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using STS2SkinChanger.Core;
using STS2SkinChanger.Ui.EmperorCrabCompat;

internal static class HalfHpProviderIsolationTests
{
    private const string CultistHalfHp = "汐の雨い 半血爆衣 csxjt&ghxjt";
    private static int _authorCalls;

    internal static void Run()
    {
        var harmony = new Harmony("Gurio.SkinChanger.tests.half-hp-provider-isolation");
        var callback = AccessTools.DeclaredMethod(typeof(HalfHpProviderIsolationTests), nameof(AuthorPostfix));
        var prefix = AccessTools.DeclaredMethod(typeof(HalfHpCrabSkinPatch), "BeforeHalfHpPostfix");
        var catalogProperty = typeof(SkinService).GetProperty(nameof(SkinService.Catalog))!;
        var oldCatalog = catalogProperty.GetValue(null);
        catalogProperty.SetValue(null, null);

        try
        {
            harmony.Patch(callback, prefix: new HarmonyMethod(prefix));
            CultistHurtSkin.InstallSharedCallbackGuard(harmony, callback);
            ExpectAuthorCalls(callback, null, 1);
            ExpectAuthorCalls(callback, CreateCreature<DampCultist>(45), 1);
            ExpectAuthorCalls(callback, CreateCreature<CalcifiedCultist>(45), 1);
            ExpectAuthorCalls(callback, CreateCreature<BygoneEffigy>(45), 1);
            ExpectAuthorCalls(callback, CreateCreature<Rocket>(75), 1);
            ExpectAuthorCalls(callback, CreateCreature<Rocket>(45), 0);
            ExpectAuthorCalls(callback, CreateCreature<Crusher>(45), 0);

            if (CultistHurtSkin.RequiresScopedHurtSkin("__base__", "OtherSkin") ||
                CultistHurtSkin.RequiresScopedHurtSkin("__base__", "InsatiableIdleTest") ||
                !CultistHurtSkin.RequiresScopedHurtSkin("__base__", CultistHalfHp) ||
                !CultistHurtSkin.RequiresScopedHurtSkin(CultistHalfHp, "OtherSkin") ||
                !CultistHurtSkin.RequiresScopedHurtSkin("InsatiableIdleTest", "__base__"))
                throw new InvalidOperationException("The cultist guard crossed a provider or creature boundary.");
        }
        finally
        {
            harmony.Unpatch(callback, HarmonyPatchType.Prefix, harmony.Id);
            catalogProperty.SetValue(null, oldCatalog);
        }

        Console.WriteLine("Half-HP provider isolation passed using the actual static callback guards.");
    }

    private static Creature CreateCreature<T>(int hp) where T : class
    {
        var creature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
        AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(
            creature, RuntimeHelpers.GetUninitializedObject(typeof(T)));
        AccessTools.Field(typeof(Creature), "_maxHp").SetValue(creature, 100);
        AccessTools.Field(typeof(Creature), "_currentHp").SetValue(creature, hp);
        return creature;
    }

    private static void ExpectAuthorCalls(System.Reflection.MethodInfo callback, Creature? creature, int expected)
    {
        _authorCalls = 0;
        callback.Invoke(null, [creature]);
        if (_authorCalls != expected)
            throw new InvalidOperationException(
                $"Unexpected half-HP callback route for {creature?.Monster?.GetType().Name ?? "<null>"} at {creature?.CurrentHp} HP.");
    }

    private static void AuthorPostfix(Creature? __instance) => _authorCalls++;
}
