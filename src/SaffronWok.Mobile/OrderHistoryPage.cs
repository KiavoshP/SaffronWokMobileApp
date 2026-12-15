using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal sealed class OrderHistoryPage : ContentPage
{
    private readonly CustomerOrder order;
    private readonly Action<CustomerOrderLine, int, string?> addToDraft;
    private readonly VerticalStackLayout content = new() { Padding = 20, Spacing = 12 };
    private bool closing;

    public OrderHistoryPage(CustomerOrder order, Action<CustomerOrderLine, int, string?> addToDraft)
    {
        this.order = order;
        this.addToDraft = addToDraft;
        Title = $"Order {order.OrderNumber ?? order.OrderId}";
        Content = new ScrollView { Content = content };

        if (order.Items.Count == 1)
            ShowEditor(order.Items[0]);
        else
            ShowItems();
    }

    private void StartView()
    {
        content.Children.Clear();
        var heading = new Label { Text = Title, FontFamily = "InterExtraBold", FontSize = 24 };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        content.Children.Add(heading);
    }

    private void ShowItems()
    {
        StartView();
        if (order.Items.Count == 0)
            content.Children.Add(new Label { Text = "No item details are available." });
        foreach (var line in order.Items)
        {
            var select = new Button
            {
                Text = string.IsNullOrWhiteSpace(line.Description)
                    ? $"{line.Quantity} × {line.Name}"
                    : $"{line.Quantity} × {line.Name}\n{line.Description}",
                LineBreakMode = LineBreakMode.WordWrap
            };
            select.Clicked += (_, _) => ShowEditor(line);

            var add = new Button { Text = "+" };
            SemanticProperties.SetDescription(add, $"Add {line.Name} to the draft cart");
            add.Clicked += async (_, _) => await CloseAsync(line, line.Quantity, line.Notes);

            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
            if (Photo(line) is { } thumbnail)
                row.Add(thumbnail);
            row.Add(select, column: 1);
            row.Add(add, column: 2);
            content.Children.Add(row);
        }

        AddCloseButton();
    }

    private void ShowEditor(CustomerOrderLine line)
    {
        StartView();
        if (Photo(line) is { } thumbnail)
            content.Children.Add(thumbnail);
        content.Children.Add(new Label { Text = line.Name, FontFamily = "InterBold", FontSize = 18 });
        if (!string.IsNullOrWhiteSpace(line.Description))
            content.Children.Add(new Label { Text = line.Description });

        var quantity = new Stepper { Minimum = 1, Maximum = 99, Value = Math.Clamp(line.Quantity, 1, 99) };
        var quantityLabel = new Label { Text = $"Quantity: {quantity.Value:0}" };
        quantity.ValueChanged += (_, args) => quantityLabel.Text = $"Quantity: {args.NewValue:0}";
        var notes = new Entry { Text = line.Notes, Placeholder = "Notes", MaxLength = 250 };
        var save = new Button { Text = "Add edited copy to draft cart" };
        save.Clicked += async (_, _) => await CloseAsync(line, (int)quantity.Value, notes.Text);
        content.Children.Add(quantityLabel);
        content.Children.Add(quantity);
        content.Children.Add(notes);
        content.Children.Add(save);
        if (order.Items.Count > 1)
        {
            var back = new Button { Text = "Back to items" };
            back.Clicked += (_, _) => ShowItems();
            content.Children.Add(back);
        }

        AddCloseButton();
    }

    private void AddCloseButton()
    {
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await CloseAsync();
        content.Children.Add(close);
    }

    private static Image? Photo(CustomerOrderLine line) =>
        DishPhoto.ForMenu(new MenuDish(line.Name, 0, PhotoUrl: line.PhotoUrl, ThumbnailUrl: line.ThumbnailUrl)) is { } photo
            ? new Image { Source = photo, HeightRequest = 48, WidthRequest = 48,
                HorizontalOptions = LayoutOptions.Start, Aspect = Aspect.AspectFill }
            : null;

    private async Task CloseAsync(CustomerOrderLine? line = null, int quantity = 1, string? notes = null)
    {
        if (closing)
            return;
        closing = true;
        if (line is not null)
            addToDraft(line, quantity, notes);
        await Navigation.PopModalAsync();
    }
}
