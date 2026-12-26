using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using static MegaCrit.Sts2.Core.Models.Events.TinkerTime;

namespace STS2SkinChanger.Catalog;

// Exported projects can share an image by category or supply one per event choice.
// Keep selection on the real card. Only the requested visual layer uses a variant key.
internal static class TinkerCardArt
{
    private static string[] Category(string name)
    {
        var key = nameof(MadScience) + "|tinker=" + name;
        return [key, key + "|branch=1", key + "|branch=2", key + "|branch=3"];
    }

    private static readonly string[] Attack = Category(nameof(CardType.Attack));
    private static readonly string[] Skill = Category(nameof(CardType.Skill));
    private static readonly string[] Power = Category(nameof(CardType.Power));
    internal static readonly string[] Keys = [.. Attack, .. Skill, .. Power];

    internal static bool Covers(CardSkinOption option, string cardType)
    {
        if (cardType != nameof(MadScience)) return false;
        foreach (var key in Keys)
            if (option.NormalPortraits.ContainsKey(key) || option.AncientPortraits.ContainsKey(key) ||
                option.CardPresentations.ContainsKey(key)) return true;
        return false;
    }

    // The same model can move from a category preview (no rider) to a specific branch.
    // Never cache its current branch in the per-model selection lookup.
    internal static string Key<T>(CardModel card, string fallback, IReadOnlyDictionary<string, T> entries,
        IReadOnlyDictionary<string, AncientCardPortrait>? ancient = null)
    {
        if (card is not MadScience science) return fallback;
        var keys = science.TinkerTimeType switch
        {
            CardType.Attack => Attack,
            CardType.Skill => Skill,
            CardType.Power => Power,
            _ => null
        };
        if (keys == null) return fallback;
        var branch = science.TinkerTimeRider switch
        {
            RiderEffect.Sapping or RiderEffect.Energized or RiderEffect.Expertise => 1,
            RiderEffect.Violence or RiderEffect.Wisdom or RiderEffect.Curious => 2,
            RiderEffect.Choking or RiderEffect.Chaos or RiderEffect.Improvement => 3,
            _ => 0
        };
        bool Has(string key) => entries.ContainsKey(key) || ancient?.ContainsKey(key) == true;
        if (branch != 0 && Has(keys[branch])) return keys[branch];
        return Has(keys[0]) ? keys[0] : fallback;
    }
}
