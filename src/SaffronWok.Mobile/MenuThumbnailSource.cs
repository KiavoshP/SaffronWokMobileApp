namespace SaffronWok.Mobile;

internal sealed class MenuThumbnailSource(UriImageSource thumbnail, UriImageSource original) : ImageSource, IImageSource
{
    public UriImageSource Thumbnail { get; } = thumbnail;
    public UriImageSource Original { get; } = original;
}

// Delegate to MAUI's native URI loader so both URLs retain normal image caching.
internal sealed class MenuThumbnailSourceService : UriImageSourceService, IImageSourceService<MenuThumbnailSource>
{
#if ANDROID
    public override Task<IImageSourceServiceResult?> LoadDrawableAsync(IImageSource imageSource,
        global::Android.Widget.ImageView imageView, CancellationToken cancellationToken = default) =>
        LoadWithFallbackAsync((MenuThumbnailSource)imageSource,
            source => base.LoadDrawableAsync(source, imageView, cancellationToken), cancellationToken);
#elif IOS
    public override Task<IImageSourceServiceResult<UIKit.UIImage>?> GetImageAsync(IImageSource imageSource,
        float scale = 1, CancellationToken cancellationToken = default) =>
        LoadWithFallbackAsync((MenuThumbnailSource)imageSource,
            source => base.GetImageAsync(source, scale, cancellationToken), cancellationToken);
#endif

    internal static async Task<TResult?> LoadWithFallbackAsync<TResult>(MenuThumbnailSource source,
        Func<IImageSource, Task<TResult?>> load, CancellationToken cancellationToken) where TResult : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var thumbnail = await load(source.Thumbnail);
            if (thumbnail is not null)
                return thumbnail;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A failed download or decode can still be recovered with the original URL.
        }

        // Let the native thumbnail callback finish before starting another request.
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        return await load(source.Original);
    }
}
