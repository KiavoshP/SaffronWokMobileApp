namespace SaffronWok.Mobile;

internal static class DishPhoto
{
    public static ImageSource? FromUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new UriImageSource { Uri = uri, CachingEnabled = true, CacheValidity = TimeSpan.FromHours(24) }
            : null;
}
