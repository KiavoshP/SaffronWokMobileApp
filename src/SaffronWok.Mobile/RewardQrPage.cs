using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal sealed class RewardQrPage : ContentPage
{
    private readonly HttpClient api;
    private readonly string token;
    private readonly RewardQrCode qr;
    private readonly Image image;
    private readonly Label status;
    private CancellationTokenSource? polling;

    public RewardQrPage(HttpClient api, string token, RewardQrCode qr)
    {
        this.api = api;
        this.token = token;
        this.qr = qr;
        Title = "Reward QR code";
        var png = Convert.FromBase64String(qr.PngBase64);
        image = new Image
        {
            Source = ImageSource.FromStream(() => new MemoryStream(png, writable: false)),
            MaximumWidthRequest = 260,
            MaximumHeightRequest = 260,
            Aspect = Aspect.AspectFit
        };
        SemanticProperties.SetDescription(image, "Reward QR code to scan at checkout");
        status = new Label { Text = "Show this code to the cashier.", HorizontalTextAlignment = TextAlignment.Center };
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout { Padding = 20, Spacing = 16, Children = { status, image, close } }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (polling is not null)
            return;

        polling = new CancellationTokenSource();
        var cancellation = polling.Token;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync(cancellation))
            {
                if (DateTimeOffset.UtcNow >= qr.ExpiresAt)
                {
                    image.IsVisible = false;
                    status.Text = "This code has expired.";
                }

                try
                {
                    var result = await CustomerActivity.LoadAsync<RewardQrStatus>(api,
                        $"rewards/qr/{qr.RedemptionRef:D}", token, cancellation);
                    if (cancellation.IsCancellationRequested)
                        return;

                    switch (result?.State)
                    {
                        case "redeemed":
                            image.IsVisible = false;
                            status.Text = "Reward redeemed.";
                            return;
                        case "expired":
                            image.IsVisible = false;
                            status.Text = "This code has expired.";
                            break;
                        case "scanned":
                            image.IsVisible = false;
                            status.Text = "Scanned. Waiting for checkout.";
                            break;
                    }
                }
                catch (Exception exception) when (!cancellation.IsCancellationRequested &&
                    exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    // Keep polling after a temporary connection failure.
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    protected override void OnDisappearing()
    {
        polling?.Cancel();
        polling?.Dispose();
        polling = null;
        base.OnDisappearing();
    }
}
