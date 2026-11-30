using System;
using System.Linq;
using Godot;

namespace LuckyDogRise;

public enum StoreCallToActionPurpose
{
    Wishlist,
    Purchase,
}

public static class WishlistCallToAction
{
#if DEBUG
    internal static Func<string, Error> OpenUrlOverrideForTesting { get; set; }
#endif
    private static string SteamStoreUri => $"steam://store/{BuildInfo.ReleaseSteamAppId}";

    public static int CooldownSeconds => Math.Max(
        0,
        LubanData.Tables.TbGameDevelopConfig.DataList.FirstOrDefault()
            ?.WishlistCallToActionDialogCooldownSeconds ?? 0);

    public static int GetShyRequestFontSize(string locale)
    {
        return locale switch
        {
            L10n.SimplifiedChineseLocale => 14,
            L10n.TraditionalChineseLocale => 14,
            L10n.KoreanLocale => 13,
            _ => 12,
        };
    }

    public static Error OpenConfiguredUrl(
        string source, StoreCallToActionPurpose purpose = StoreCallToActionPurpose.Wishlist)
    {
        var url = GetWebFallbackUrl(purpose);

        var steamResult = OpenUrl(SteamStoreUri);
        if (steamResult == Error.Ok)
        {
            GD.Print($"[WishlistCallToAction] Opened {source} in Steam client: {SteamStoreUri}");
            return Error.Ok;
        }

        GD.PushWarning(
            $"[WishlistCallToAction] Failed to open {source} in Steam client: " +
            $"{SteamStoreUri} ({steamResult}). Falling back to the web store.");

        if (string.IsNullOrWhiteSpace(url))
        {
            GD.PushWarning(
                $"[WishlistCallToAction] {source} clicked, but no fallback URL has been configured.");
            return Error.Unconfigured;
        }

        var webResult = OpenUrl(url);
        if (webResult == Error.Ok)
            GD.Print($"[WishlistCallToAction] Opened {source} in web browser: {url}");
        else
            GD.PushWarning($"[WishlistCallToAction] Failed to open {source}: {url} ({webResult}).");
        return webResult;
    }

    private static Error OpenUrl(string url)
    {
#if DEBUG
        if (OpenUrlOverrideForTesting != null)
            return OpenUrlOverrideForTesting(url);
#endif
        return OS.ShellOpen(url);
    }

    internal static string GetWebFallbackUrl(StoreCallToActionPurpose purpose)
    {
        var url = LubanData.Tables.TbGameDevelopConfig.DataList.FirstOrDefault()?.WishlistCallToActionUrl;
        if (purpose != StoreCallToActionPurpose.Purchase || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return url;

        // The existing table remains the shared store destination. Only the campaign differs.
        var builder = new UriBuilder(uri);
        var query = builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("utm_campaign=", StringComparison.OrdinalIgnoreCase));
        builder.Query = string.Join("&", query.Append("utm_campaign=demo_purchase"));
        return builder.Uri.AbsoluteUri;
    }
}
