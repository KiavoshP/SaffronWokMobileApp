using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal static class DishPhoto
{
    public static ImageSource? ForMenu(MenuDish dish)
    {
        var original = FromUrl(dish.PhotoUrl);
        var thumbnail = FromUrl(dish.ThumbnailUrl);
        if (thumbnail is null || original is null || thumbnail.Uri == original.Uri)
            return thumbnail ?? original;

        return new MenuThumbnailSource(thumbnail, original);
    }

    public static UriImageSource? FromUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new UriImageSource { Uri = uri, CachingEnabled = true, CacheValidity = TimeSpan.FromHours(24) }
            : null;
}
