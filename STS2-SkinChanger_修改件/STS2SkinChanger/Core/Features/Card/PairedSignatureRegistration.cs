using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using STS2SkinChanger.Catalog;

namespace STS2SkinChanger.Core;

internal static partial class SignatureCardPresentation
{
    private static readonly ConditionalWeakTable<object, PairedCardSignature> PairedInfos = new();

    private static void TryPatchPairedRegistration(Harmony harmony, SignatureLibContract contract)
    {
        try
        {
            var load = contract.HasSignatureMethod.DeclaringType?.GetMethod("LoadSignatureSetting",
                BindingFlags.Static | BindingFlags.Public, Type.EmptyTypes);
            if (load != null)
                harmony.Patch(load, prefix: new HarmonyMethod(typeof(SignatureCardPresentation),
                    nameof(RegisterPairedSignatures)));
        }
        catch (Exception e)
        {
            ModLog.Warn($"异画库设置读取前无法接入配套异画，改在同步目录时接入：{e.GetBaseException().Message}");
        }
    }

    internal static void RegisterPairedSignatures()
    {
        try
        {
            if (GetActiveContract() is not { } contract) return;
            var type = contract.GetCurrentSignatureMethod.ReturnType;
            if (type.GetField("Id") is not { FieldType: var idType } id || idType != typeof(string) ||
                type.GetField("Img") is not { FieldType: var imgType } img || imgType != typeof(string) ||
                type.GetField("Scale") is not { FieldType: var scaleType } scale || scaleType != typeof(Vector2) ||
                type.GetConstructor(Type.EmptyTypes) == null) return;
            SkinService.RegisterPairedCardArt((card, pair, alias) =>
            {
                // Never take over an ID already owned by a native signature provider.
                if (FindSignatureInfoObject(contract, card, pair.Id) != null) return false;
                var info = Activator.CreateInstance(type)!;
                id.SetValue(info, pair.Id);
                img.SetValue(info, alias);
                scale.SetValue(info, new Vector2(pair.X, pair.Y));
                PairedInfos.Add(info, pair);
                contract.AddSignatureByCardIdMethod.Invoke(null, [card.Id, info]);
                return ReferenceEquals(info, FindSignatureInfoObject(contract, card, pair.Id));
            });
        }
        catch (Exception e)
        {
            ModLog.Warn($"配套异画注册失败，保留普通卡图：{e.GetBaseException().Message}");
        }
    }
}

internal static partial class SkinService
{
    private static SkinCatalog? _registeredPairedCatalog;

    internal static void RegisterPairedCardArt(Func<CardModel, PairedCardSignature, string, bool> register)
    {
        lock (Sync)
        {
            if (Catalog is not { } catalog || ReferenceEquals(_registeredPairedCatalog, catalog) ||
                catalog.CardGroups.Count == 0) return;
            var packs = catalog.CardGroups.SelectMany(g => g.Options)
                .Where(o => o.PairedSignature != null).DistinctBy(o => o.Id).ToArray();
            if (packs.Length == 0) return;
            var cards = ModelDb.AllCards.Where(c => c.GetType().Assembly == typeof(CardModel).Assembly).ToArray();
            if (cards.Length == 0) return;
            _registeredPairedCatalog = catalog;
            foreach (var option in packs)
            {
                var pair = option.PairedSignature!;
                try
                {
                    var matches = cards.Where(card => pair.Paths.ContainsKey(card.Id.Entry) &&
                        GetCardLookup(card).OptionsById.GetValueOrDefault(option.Id)?.Option.PairedSignature == pair);
                    foreach (var group in matches.GroupBy(card => GetCardLookup(card).GroupId))
                    {
                        // Mount only the private remaps and imported textures, never the
                        // original PCK or the author's ordinary portrait replacements.
                        var overlay = EnsureIsolatedCardOverlay(group.Key, option.Id, true,
                            group.Select(card => pair.Paths[card.Id.Entry]));
                        foreach (var card in group)
                            if (overlay.ResourcePaths.TryGetValue(pair.Paths[card.Id.Entry], out var alias) &&
                                register(card, pair, alias))
                                pair.Registered.Add(card.Id.Entry);
                    }
                    ModLog.Info($"已接入 {option.Name} 配套异画 {pair.Registered.Count} 张，按卡牌的启用异画开关显示。");
                }
                catch (Exception e)
                {
                    ModLog.Warn($"{option.Name} 配套异画未全部接入，未注册的卡保留普通图：{e.GetBaseException().Message}");
                }
            }
        }
    }
}
