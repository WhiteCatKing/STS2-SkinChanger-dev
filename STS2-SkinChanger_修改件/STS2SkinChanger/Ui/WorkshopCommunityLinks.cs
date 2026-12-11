using Godot;
using Steamworks;
using STS2SkinChanger.Core;

namespace STS2SkinChanger.Ui;

internal static class WorkshopCommunityLinks
{
    public static void OpenItem(ulong id) => Open(WorkshopItemActions.ItemUrl(id, false), WorkshopItemActions.ItemUrl(id, true));
    public static void OpenDiscussion(bool presets) => Open(WorkshopCommunityPolicy.DiscussionUrl(presets, false), WorkshopCommunityPolicy.DiscussionUrl(presets, true));
    public static void OpenSubmissionSource(string url)
    {
        if(!WorkshopCodeDiagnostics.SafeSource(url))throw new InvalidDataException("Invalid submission source.");
        Open(url,"steam://openurl/"+url);
    }

    private static readonly Func<string, bool>? GameOpenLink =
        typeof(MegaCrit.Sts2.Core.Modding.ModManifest).Assembly
            .GetType("MegaCrit.Sts2.Core.Modding.ModHelper")
            ?.GetMethod("OpenLink", [typeof(string)])
            ?.CreateDelegate<Func<string, bool>>();

    internal static void OpenWebLink(string url)
    {
        if (GameOpenLink != null ? !GameOpenLink(url) : OS.ShellOpen(url) != Error.Ok)
            throw new IOException(WorkshopCommunityText.Get(WorkshopCommunityTextKey.OpenFailed));
    }

    private static void Open(string webUrl, string clientUrl)
    {
        if (GameOpenLink != null)
            OpenWebLink(webUrl);
        else if (SteamUtils.IsOverlayEnabled())
            SteamFriends.ActivateGameOverlayToWebPage(webUrl);
        else if (OS.ShellOpen(clientUrl) != Error.Ok)
            throw new IOException(WorkshopCommunityText.Get(WorkshopCommunityTextKey.OpenFailed));
    }
}
