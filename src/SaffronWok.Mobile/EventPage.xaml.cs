using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

public sealed partial class EventPage : ContentPage
{
    private readonly DiscoveryCatalog catalog;
    private readonly Func<ServiceEvent, Task> openMenu;
    private Location? deviceLocation;
    private bool loading;
    private string? truckFilter;
    private string? selectedId;
    private IReadOnlyList<ServiceEvent> mappedEvents = [];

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

    private async void LocateClicked(object? sender, EventArgs args)
    {
        try
        {
            deviceLocation = await Geolocation.Default.GetLocationAsync(
                new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10)));
        }
        catch (Exception exception) when (exception is PermissionException or FeatureNotSupportedException
            or FeatureNotEnabledException or OperationCanceledException)
        {
            deviceLocation = null;
        }

        RenderEvents();
        if (deviceLocation is null)
            Status("Location is unavailable. You can still browse all events.");
    }

    private async Task LoadAsync(bool refresh = false)
    {
        if (loading)
            return;

        loading = true;
        try
        {
            Status("Loading events…");
            await catalog.GetEventsAsync(refresh);
            RenderEvents();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Status("Events could not load. Try refreshing.");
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
        RenderNearbySuggestions(events);
        RenderLocator(events);
    }

    private void RenderNearbySuggestions(IReadOnlyList<ServiceEvent> events)
    {
        nearbySuggestions.Children.Clear();
        nearbySuggestions.IsVisible = false;
        if (deviceLocation is not { } location || events.Count == 0)
            return;

        var suggestions = EventSuggestions.Find(events, location.Latitude, location.Longitude).ToArray();
        if (suggestions.Length == 0)
        {
            Status("No events within 5 miles. You can still browse all events.");
            return;
        }

        nearbySuggestions.IsVisible = true;
        nearbySuggestions.Children.Add(new Label { Text = "Nearby stops · within 5 miles", FontFamily = "InterBold" });
        foreach (var suggestion in suggestions)
        {
            var item = suggestion.Event;
            var service = EventSchedule.Label(item);
            var button = new Button { Text = $"{item.Name} · {service} · {suggestion.Miles:0.0} mi" };
            button.Clicked += (_, _) => FocusEvent(item);
            nearbySuggestions.Children.Add(button);
        }
    }

    private void RenderLocator(IReadOnlyList<ServiceEvent> allEvents)
    {
        truckFilters.Children.Clear();
        selectedEventPanel.Children.Clear();
        mappedEvents = [];
        mapPins.Children.Clear();
        truckFilters.IsVisible = mapCard.IsVisible = allEvents.Count > 0;
        if (allEvents.Count == 0)
            return;

        var trucks = allEvents.Select(item => item.Truck).Distinct().Order().ToArray();
        if (truckFilter is not null && !trucks.Contains(truckFilter))
            truckFilter = null;

        foreach (var truck in new string?[] { null }.Concat(trucks))
        {
            var filter = new Button { Text = truck ?? "All Trucks", FontSize = 11, Padding = new Thickness(8, 4) };
            if (truck == truckFilter)
                filter.Style = (Style)Application.Current!.Resources["PrimaryButton"];
            filter.Clicked += (_, _) => { truckFilter = truck; RenderEvents(); };
            truckFilters.Children.Add(filter);
        }

        var events = allEvents.Where(item => truckFilter is null || item.Truck == truckFilter)
            .OrderByDescending(item => item.IsServing).ToArray();
        var selectedEvent = events.FirstOrDefault(item => item.Id == selectedId) ?? events[0];
        selectedId = selectedEvent.Id;
        selectedEventPanel.Children.Add(CreateEventCard(selectedEvent));

        mappedEvents = events;
        RenderPins();
        foreach (var item in events)
        {
            var row = new Button
            {
                Text = $"{item.Name} · {item.Truck}\n{EventSchedule.Label(item)}",
                FontSize = 12,
                HorizontalOptions = LayoutOptions.Fill
            };
            row.Clicked += (_, _) => SelectEvent(item);
            eventsPanel.Children.Add(row);
        }
    }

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
            SelectEvent(stops[0]);
            return;
        }

        var labels = stops.Select((item, index) =>
            $"{index + 1}. {item.Name} · {EventSchedule.Label(item)}").ToArray();
        var selected = await DisplayActionSheetAsync("Choose a stop", "Cancel", null, labels);
        var index = Array.IndexOf(labels, selected);
        if (index >= 0)
            SelectEvent(stops[index]);
    }

    internal void FocusEvent(ServiceEvent item)
    {
        truckFilter = null;
        SelectEvent(item);
    }

    private void SelectEvent(ServiceEvent item)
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
        var directions = new Button { Text = "Get directions" };
        directions.Clicked += async (_, _) =>
        {
            try
            {
                await Microsoft.Maui.ApplicationModel.Map.Default.OpenAsync(item.Latitude, item.Longitude,
                    new MapLaunchOptions { Name = item.Name, NavigationMode = NavigationMode.Driving });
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
