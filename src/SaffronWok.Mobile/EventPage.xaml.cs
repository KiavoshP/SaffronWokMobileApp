using Microsoft.Maui.ApplicationModel;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

public sealed partial class EventPage : ContentPage
{
    private readonly DiscoveryCatalog catalog;
    private readonly Func<ServiceEvent, Task> openMenu;
    private bool loading;
    private string? selectedId;
    /* Embedded map fields deferred with the XAML section.
    private IReadOnlyList<ServiceEvent> mappedEvents = [];
    */

    internal EventPage(DiscoveryCatalog catalog, Func<ServiceEvent, Task> openMenu)
    {
        this.catalog = catalog;
        this.openMenu = openMenu;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async void RefreshClicked(object? sender, EventArgs args) => await LoadAsync(refresh: true);

    private async Task LoadAsync(bool refresh = false)
    {
        if (loading)
            return;

        loading = true;
        try
        {
            retryEvents.IsVisible = false;
            Status("Loading events…");
            await catalog.GetEventsAsync(refresh);
            RenderEvents();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Status("Events could not load.");
            retryEvents.IsVisible = true;
        }
        finally
        {
            loading = false;
        }
    }

    private void RenderEvents()
    {
        eventsPanel.Children.Clear();
        var events = catalog.Events;
        var liveCount = events.Where(item => item.IsServing).Select(item => item.Truck).Distinct().Count();
        serviceCount.Text = liveCount == 1 ? "1 location live" : $"{liveCount} locations live";
        Status(events.Count == 0 ? "No events are currently listed." : null);
        foreach (var item in events.OrderByDescending(item => item.Id == selectedId)
                     .ThenByDescending(item => item.IsServing))
        {
            eventsPanel.Children.Add(CreateEventCard(item));
        }
    }

    /* Embedded map rendering deferred with the XAML section.
    private void MapSizeChanged(object? sender, EventArgs args) => RenderPins();

    private void RenderPins()
    {
        mapPins.Children.Clear();
        foreach (var group in LocatorPinLayout.Place(mappedEvents, mapPins.Width, mapPins.Height))
        {
            var stop = group.Events[0];
            var isCluster = group.Events.Count > 1;
            var isSelected = group.Events.Any(item => item.Id == selectedId);
            var fill = !isCluster && Color.TryParse(stop.BadgeColor, out var configured) && configured is not null
                ? configured
                : AppShell.ThemeColor(stop.Truck == "Truck #2" && !isCluster ? "AccentEmerald" : "AccentAmber");
            var pin = new Button
            {
                Text = isCluster ? group.Events.Count.ToString() : "●",
                CornerRadius = 22,
                BorderWidth = isSelected ? 2 : 0,
                BorderColor = AppShell.ThemeColor("TextPrimary"),
                Padding = 0,
                BackgroundColor = fill,
                TextColor = fill.Red * 0.299 + fill.Green * 0.587 + fill.Blue * 0.114 < 0.53
                    ? Colors.White : Colors.Black
            };
            SemanticProperties.SetDescription(pin, isCluster ? $"{group.Events.Count} stops" : $"{stop.Name}, {stop.Truck}");
            pin.Clicked += async (_, _) => await SelectPinAsync(group.Events);
            AbsoluteLayout.SetLayoutBounds(pin, new Rect(group.X, group.Y, LocatorPinLayout.PinSize, LocatorPinLayout.PinSize));
            mapPins.Children.Add(pin);
        }
    }

    private async Task SelectPinAsync(IReadOnlyList<ServiceEvent> stops)
    {
        if (stops.Count == 1)
        {
            FocusEvent(stops[0]);
            return;
        }

        var labels = stops.Select((item, index) =>
            $"{index + 1}. {item.Name} · {EventSchedule.Label(item)}").ToArray();
        var selected = await DisplayActionSheetAsync("Choose a stop", "Cancel", null, labels);
        var index = Array.IndexOf(labels, selected);
        if (index >= 0)
            FocusEvent(stops[index]);
    }

    */

    internal void FocusEvent(ServiceEvent item)
    {
        selectedId = item.Id;
        RenderEvents();
    }

    private void Status(string? message)
    {
        status.Text = message;
        status.IsVisible = message is not null;
    }

    private Border CreateEventCard(ServiceEvent item)
    {
        var truckColor = AppShell.ThemeColor(item.Truck == "Truck #2" ? "AccentEmeraldSoft" : "AccentAmberSoft");
        var button = new Button { Text = "View menu", HorizontalOptions = LayoutOptions.Start };
        button.Clicked += async (_, _) => await openMenu(item);

        var actions = new HorizontalStackLayout { Spacing = 8, Children = { button } };
        var directions = new Button
        {
            Text = "Get directions",
            IsEnabled = item.Latitude.HasValue && item.Longitude.HasValue || !string.IsNullOrWhiteSpace(item.Address)
        };
        directions.Clicked += async (_, _) =>
        {
            try
            {
                if (item.Latitude is { } latitude && item.Longitude is { } longitude)
                {
                    await Microsoft.Maui.ApplicationModel.Map.Default.OpenAsync(latitude, longitude,
                        new MapLaunchOptions { Name = item.Name, NavigationMode = NavigationMode.Driving });
                }
                else if (!string.IsNullOrWhiteSpace(item.Address))
                {
                    var address = Uri.EscapeDataString(item.Address);
                    await Launcher.Default.OpenAsync(new Uri($"https://www.google.com/maps/dir/?api=1&destination={address}"));
                }
            }
            catch (Exception exception) when (exception is FeatureNotSupportedException or InvalidOperationException)
            {
                Status("Directions are unavailable on this device.");
            }
        };
        actions.Children.Add(directions);

        return new Border
        {
            Padding = 14,
            BackgroundColor = AppShell.ThemeColor("BgSurface"),
            Stroke = new SolidColorBrush(AppShell.ThemeColor("BorderStrong")),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 },
            Content = new VerticalStackLayout
            {
                Spacing = 7,
                Children =
                {
                    new Label
                    {
                        Text = $"{EventSchedule.Label(item)} · {item.Truck}",
                        FontAttributes = FontAttributes.Bold, FontSize = 11, TextColor = truckColor
                    },
                    new Label { Text = item.Name, FontSize = 16, FontAttributes = FontAttributes.Bold },
                    new Label { Text = item.Address, TextColor = AppShell.ThemeColor("TextMuted") },
                    new Label { Text = item.Hours, TextColor = AppShell.ThemeColor("TextMuted") },
                    actions
                }
            }
        };
    }
}
