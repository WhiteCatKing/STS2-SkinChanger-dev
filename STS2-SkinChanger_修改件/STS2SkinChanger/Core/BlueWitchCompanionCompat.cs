using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Ui;

namespace STS2SkinChanger.Core;

/// <summary>
/// A whole-character pack that draws its owner's companion itself (BlueWitchNecrobinder 2.0.4:
/// <c>BattleAppearance.AttachMother</c> and <c>MotherPositionPatch</c>). The owner's own
/// <c>NCreature._Ready</c> reaches an already summoned Osty directly, so our per-companion replay
/// list alone cannot keep it off a separately chosen Osty. Only the companion that still follows
/// an owner running this assembly may receive the author's companion and offset.
/// </summary>
internal static class BlueWitchCompanionCompat
{
    private static readonly Harmony Patcher = new(Entry.ModId + ".bluewitch-companion");
    private static readonly List<Hooks> Prepared = [];

    private sealed record Hooks(Assembly Assembly, MethodInfo For, FieldInfo MotherNode, MethodInfo Detach);

    internal static void Prepare(Assembly assembly)
    {
        var ns = assembly.GetName().Name;
        var appearance = assembly.GetType(ns + ".BattleAppearance");
        var attach = appearance == null
            ? null
            : AccessTools.DeclaredMethod(appearance, "AttachMother", [typeof(NCreature)]);
        if (attach == null || attach.IsStatic) return;

        Patch(attach, nameof(AllowAttachMother));
        var position = assembly.GetType(ns + ".MotherPositionPatch");
        var offset = position == null
            ? null
            : AccessTools.DeclaredMethod(position, "Postfix", [typeof(Creature), typeof(Vector2).MakeByRefType()]);
        if (offset is { IsStatic: true }) Patch(offset, nameof(AllowMotherPosition));

        var find = AccessTools.DeclaredMethod(appearance!, "For", [typeof(Creature)]);
        var motherNode = AccessTools.DeclaredField(appearance!, "motherNode");
        var detach = AccessTools.DeclaredMethod(appearance!, "DetachMother", Type.EmptyTypes);
        lock (Prepared)
        {
            if (find is { IsStatic: true } && motherNode?.FieldType == typeof(NCreature) &&
                detach is { IsStatic: false } && Prepared.All(hooks => hooks.Assembly != assembly))
                Prepared.Add(new Hooks(assembly, find, motherNode, detach));
        }
    }

    private static void Patch(MethodInfo method, string prefix)
    {
        if (Harmony.GetPatchInfo(method)?.Owners.Contains(Patcher.Id) == true) return;
        Patcher.Patch(method, prefix: new HarmonyMethod(typeof(BlueWitchCompanionCompat), prefix));
    }

    private static bool AllowAttachMother(NCreature __0, MethodBase __originalMethod) =>
        Allow(__0?.Entity, __originalMethod, "AttachMother");

    private static bool AllowMotherPosition(Creature __0, MethodBase __originalMethod) =>
        Allow(__0, __originalMethod, "MotherPositionPatch");

    private static bool Allow(Creature? companion, MethodBase original, string stage)
    {
        try
        {
            return companion == null || OwnerPackDrawsCompanion(companion, original.DeclaringType!.Assembly);
        }
        catch (Exception error)
        {
            ModLog.Warn($"随从归属判断失败（{stage}），保留原作者流程：{error.GetBaseException().Message}");
            return true;
        }
    }

    /// <summary>
    /// Whether this owner pack may draw the companion: the owner's selection must run this
    /// assembly, and the companion must still follow the owner.
    /// </summary>
    internal static bool OwnerPackDrawsCompanion(Creature companion, Assembly assembly)
    {
        if (companion.PetOwner is not { } owner) return true;
        using var scope = MultiplayerSkinSync.BeginPlayerSelectionScope(owner.NetId);
        if (SkinService.IsCharacterBehaviorSelected(assembly, owner.Character, owner) != true) return false;
        if (MultiplayerSkinSync.GetManualPetSkin(companion) is { } individual)
            return OstySkinChoices.IsFollowOwner(individual);
        var groupId = ContextualSkinControls.FindGroup(companion.ModelId.Entry, companion.Monster?.GetType().Name)?.Id;
        return CompanionFollowsOwner(
            LocalContext.IsMe(owner),
            groupId == null ? null : MultiplayerSkinSync.GetScopedSelection(groupId),
            SkinService.Config.CompanionSelectionDecoupled);
    }

    /// <summary>
    /// A teammate's explicit companion value decides for that teammate; the old map writes
    /// <c>__base__</c> for both follow-without-match and the game default, so it keeps the owner
    /// semantics. Without a scoped value the local player follows unless they picked a companion.
    /// </summary>
    internal static bool CompanionFollowsOwner(bool localOwner, string? scopedSelection, bool decoupled) =>
        scopedSelection != null
            ? scopedSelection.Equals(SkinCatalog.BaseOptionId, StringComparison.OrdinalIgnoreCase)
            : !localOwner || !decoupled;

    /// <summary>
    /// Called while the old Visuals is still the creature's model, before a rebuilt one is
    /// published. The author's own later cleanup would read the new body and show it again
    /// (under the independent hand, for example). Follow mode re-attaches through the replay.
    /// </summary>
    internal static void ReleaseMother(NCreature companion)
    {
        if (companion.Entity is not { PetOwner: not null } entity) return;
        Hooks[] prepared;
        lock (Prepared) prepared = Prepared.ToArray();
        foreach (var hooks in prepared)
        {
            try
            {
                var appearance = hooks.For.Invoke(null, [entity]);
                if (appearance == null || !ReferenceEquals(hooks.MotherNode.GetValue(appearance), companion)) continue;
                hooks.Detach.Invoke(appearance, null);
                ModLog.Info($"{hooks.Assembly.GetName().Name}：重建随从前已同步卸下原作者随从。");
            }
            catch (Exception error)
            {
                ModLog.Warn($"卸下 {hooks.Assembly.GetName().Name} 的随从失败：{error.GetBaseException().Message}");
            }
        }
    }
}
