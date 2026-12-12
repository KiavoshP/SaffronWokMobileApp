using System.ComponentModel;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

public sealed partial class MenuPage : ContentPage
{
    private readonly DiscoveryCatalog catalog;
    private ServiceEvent? selected;
    private int requestId;
    private IReadOnlyList<MenuDishCard> dishes = [];
    private string? category;
    private MenuDishCard? pendingHighlight;
    private bool visible;
    private bool openingLocations;

    internal MenuPage(DiscoveryCatalog catalog)
    {
        this.catalog = catalog;
        InitializeComponent();
        items.SizeChanged += (_, _) => ShowFeaturedDish();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        ShowFeaturedDish();
        if (selected is not null)
            return;

        try
        {
            var events = await catalog.GetEventsAsync();
            if (selected is not null || !visible)
                return;

            var location = await catalog.EventRanking.GetLocationAsync(events);
            if (!visible || selected is not null)
                return;

            if (EventRanking.DefaultMenu(events, catalog.DefaultEventId, location) is { } serviceEvent)
                await SelectAsync(serviceEvent);
            else
                summary.Text = "Choose a pickup location to see its menu.";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            if (selected is null)
                summary.Text = "Locations could not load. Try Switch.";
        }
    }

    protected override void OnDisappearing()
    {
        visible = false;
        base.OnDisappearing();
    }

    internal async Task SelectAsync(ServiceEvent serviceEvent, DailySpecial? featuredDish = null, bool refreshMenu = false)
    {
        var request = ++requestId;
        pendingHighlight = null;
        if (selected?.Id != serviceEvent.Id || featuredDish is not null)
            category = null;
        selected = serviceEvent;
        locationSwitcher.ShowLocation(serviceEvent);
        menuHeading.Text = serviceEvent.IsServing ? "Live Menu" : "Menu";
        menuBadge.Text = serviceEvent.IsServing ? "Pay at Pickup" : "Upcoming";
        summary.Text = "Loading menu…";
        items.ItemsSource = null;
        categoryFilters.Children.Clear();
        venue.IsVisible = false;

        try
        {
            var menu = await catalog.GetMenuAsync(serviceEvent.Id, refreshMenu);
            if (request != requestId)
                return;

            dishes = menu?.Dishes.Select(dish => new MenuDishCard(dish)).ToArray() ?? [];
            RenderCategories();
            if (featuredDish is not null)
            {
                pendingHighlight = dishes.FirstOrDefault(card =>
                    featuredDish.DishId is { Length: > 0 } dishId
                        ? card.Dish.DishId == dishId
                        : string.Equals(card.Dish.Name, featuredDish.Title, StringComparison.OrdinalIgnoreCase));
                ShowFeaturedDish();
            }

            venueNote.Text = menu?.VenueNote;
            venue.IsVisible = !string.IsNullOrWhiteSpace(venueNote.Text);
            summary.Text = $"{menu?.Dishes.Count ?? 0} items at {serviceEvent.Name}";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            if (request == requestId)
                summary.Text = "The menu could not load. Pull down to try again.";
        }
    }

    private void ShowFeaturedDish()
    {
        if (pendingHighlight is null || !visible || items.Handler is null || items.Width <= 0 || items.Height <= 0)
            return;

        Dispatcher.Dispatch(async () =>
        {
            if (pendingHighlight is not { } card || !visible || items.Handler is null)
                return;

            pendingHighlight = null;
            card.Highlight = true;
            items.ScrollTo(card, position: ScrollToPosition.Center, animate: true);
            await Task.Delay(TimeSpan.FromSeconds(2));
            card.Highlight = false;
        });
    }

    private void RenderCategories()
    {
        categoryFilters.Children.Clear();
        var categories = dishes.Select(dish => dish.Dish.Category).OfType<string>().Distinct().Order().ToArray();
        if (category is not null && !categories.Contains(category))
            category = null;

        items.ItemsSource = category is null ? dishes : dishes.Where(dish => dish.Dish.Category == category).ToArray();
        if (categories.Length == 0)
            return;

        foreach (var value in new string?[] { null }.Concat(categories))
        {
            var chip = new Button { Text = value ?? "All", FontSize = 12, Padding = new Thickness(10, 4) };
            if (value == category)
                chip.Style = (Style)Application.Current!.Resources["PrimaryButton"];

            chip.Clicked += (_, _) =>
            {
                pendingHighlight = null;
                category = value;
                RenderCategories();
            };
            categoryFilters.Children.Add(chip);
        }
    }

    private async void LocationClicked(object? sender, EventArgs args)
    {
        if (openingLocations || Navigation.ModalStack.Count > 0)
            return;

        openingLocations = true;
        try
        {
            var events = await catalog.GetEventsAsync();
            if (events.Count == 0)
            {
                summary.Text = "No locations are currently listed.";
                return;
            }

            await ShowLocationPickerAsync(events);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            summary.Text = "Locations could not load. Try again.";
        }
        finally
        {
            openingLocations = false;
        }
    }

    private Task ShowLocationPickerAsync(IReadOnlyList<ServiceEvent> events)
    {
        var picker = new ContentPage { Title = "Choose pickup location" };
        var heading = new Label { Text = picker.Title, FontSize = 24, FontFamily = "InterExtraBold" };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var cancel = new Button { Text = "Cancel" };
        var rows = new VerticalStackLayout { Spacing = 12 };
        var closing = false;

        async Task CloseAsync(ServiceEvent? choice)
        {
            if (closing || Navigation.ModalStack.LastOrDefault() != picker)
                return;

            closing = true;
            await Navigation.PopModalAsync();
            if (choice is not null)
                await SelectAsync(choice);
        }

        cancel.Clicked += async (_, _) => await CloseAsync(null);
        foreach (var item in events)
        {
            var isSelected = item.Id == selected?.Id;
            var row = new Button
            {
                Text = $"{item.VenueName ?? item.Name}\n{item.Truck} · {EventSchedule.Label(item)}\n{item.Address}",
                HorizontalOptions = LayoutOptions.Fill,
                LineBreakMode = LineBreakMode.WordWrap,
                Padding = new Thickness(16, 12),
                CornerRadius = 16,
                BorderWidth = isSelected ? 2 : 1,
                BorderColor = AppShell.ThemeColor(isSelected ? "AccentAmber" : "TextMuted"),
                BackgroundColor = AppShell.ThemeColor("BgSurface")
            };
            if (isSelected)
                SemanticProperties.SetHint(row, "Current pickup location.");
            row.Clicked += async (_, _) => await CloseAsync(item);
            rows.Children.Add(row);
        }

        var content = new Grid { Padding = 16, RowSpacing = 16, RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        content.Add(heading);
        content.Add(new ScrollView { Content = rows }, row: 1);
        content.Add(cancel, row: 2);
        picker.Content = content;
        return Navigation.PushModalAsync(picker);
    }

    private async void RefreshMenu(object? sender, EventArgs args)
    {
        try
        {
            if (selected is { } serviceEvent)
                await SelectAsync(serviceEvent, refreshMenu: true);
        }
        finally
        {
            refresh.IsRefreshing = false;
        }
    }
}


internal sealed class MenuDishCard(MenuDish dish) : INotifyPropertyChanged
{
    private bool highlight;
    public MenuDish Dish { get; } = dish;
    public decimal? ComboPrice => Dish.ComboPriceCents / 100m;
    public bool HasComboPrice => Dish.ComboPriceCents.HasValue;
    public ImageSource? Photo { get; } = DishPhoto.ForMenu(dish);
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Highlight
    {
        get => highlight;
        set
        {
            if (highlight == value)
                return;

            highlight = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Highlight)));
        }
    }
}
