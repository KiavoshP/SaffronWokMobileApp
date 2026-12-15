using System.Net.Mail;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Maui.Storage;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

public sealed partial class AccountPage : ContentPage
{
    internal const string SessionKey = "saffronwok-customer-token";
    private readonly HttpClient api;
    private readonly Action showMenu;
    private string? token;
    private string? receipt;
    private bool registering;
    private bool busy;
    private bool visible;
    private CancellationTokenSource? orderPolling;
    private IReadOnlyList<DemoOrder> displayedActiveOrders = [];

    internal AccountPage(HttpClient api, Action showMenu)
    {
        this.api = api;
        this.showMenu = showMenu;
        InitializeComponent();
        if (DemoData.Enabled)
        {
            credentials.IsVisible = false;
            demoAccount.IsVisible = true;
            sessionStatus.Text = "Sample session · 1-hour sliding session active";
            foreach (var order in DemoData.Orders.Where(order => !order.IsActive))
                pastOrders.Children.Add(CreateOrderCard(order));
        }

        accountStatus.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == Label.TextProperty.PropertyName)
                accountError.IsVisible = !string.IsNullOrWhiteSpace(accountStatus.Text);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        if (DemoData.Enabled)
        {
            StartOrderPolling();
            return;
        }

        await WhileBusyAsync(async () =>
        {
            token ??= await SecureStorage.Default.GetAsync(SessionKey);
            if (token is null)
                return;

            using var response = await SendAuthenticatedAsync(HttpMethod.Get, "api/customer/me");
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                ClearSession();
                return;
            }

            response.EnsureSuccessStatusCode();
            ShowProfile(await response.Content.ReadFromJsonAsync<CustomerProfile>() ??
                throw new HttpRequestException("Missing customer profile."));
            await LoadHistoryAsync();
        });
    }

    protected override void OnDisappearing()
    {
        visible = false;
        StopOrderPolling();
        base.OnDisappearing();
    }

    private void StartOrderPolling()
    {
        if (!DemoData.Enabled || !visible || !demoOrders.IsVisible || orderPolling is not null)
            return;

        orderPolling = new CancellationTokenSource();
        _ = PollActiveOrdersAsync(orderPolling.Token);
    }

    private void StopOrderPolling()
    {
        orderPolling?.Cancel();
        orderPolling?.Dispose();
        orderPolling = null;
    }

    private async Task PollActiveOrdersAsync(CancellationToken cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            do
            {
                cancellation.ThrowIfCancellationRequested();
                var orders = DemoData.Orders.Where(order => order.IsActive).ToArray();
                if (!orders.SequenceEqual(displayedActiveOrders))
                {
                    activeOrders.Children.Clear();
                    foreach (var order in orders)
                        activeOrders.Children.Add(CreateOrderCard(order));
                    displayedActiveOrders = orders;
                }
            } while (await timer.WaitForNextTickAsync(cancellation));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private void SwitchModeClicked(object? sender, EventArgs args)
    {
        if (busy)
            return;

        registering = !registering;
        receipt = null;
        password.Text = "";
        accountStatus.Text = "";
        heading.Text = registering ? "Create an Account" : "Customer Sign In";
        phoneField.IsVisible = !registering;
        nameField.IsVisible = emailField.IsVisible = verify.IsVisible = registering;
        verify.Text = "Verify your phone number";
        submit.Text = registering ? "Create account" : "Sign in";
        switchMode.Text = registering ? "Back to sign in" : "Create an account";
    }

    private async void VerifyClicked(object? sender, EventArgs args)
    {
        if (busy || !ValidateRegistrationDetails())
            return;

        var page = new PhoneVerificationPage(api, successfulReceipt =>
        {
            receipt = successfulReceipt.Token;
            verify.Text = "Phone verified";
            accountStatus.Text = "";
        });
        await Navigation.PushModalAsync(new NavigationPage(page));
    }

    private bool ValidateRegistrationDetails()
    {
        var address = email.Text?.Trim();
        accountStatus.Text = string.IsNullOrWhiteSpace(fullName.Text) ? "Enter your full name."
            : address is null || !MailAddress.TryCreate(address, out var parsed) || parsed.Address != address
                ? "Enter a valid email address."
                : "";
        return accountStatus.Text.Length == 0;
    }

    private async void SubmitClicked(object? sender, EventArgs args) => await WhileBusyAsync(async () =>
    {
        if (registering && !ValidateRegistrationDetails())
            return;

        if (registering && receipt is null)
        {
            accountStatus.Text = "Verify your phone number first.";
            return;
        }

        var enteredPassword = password.Text ?? "";
        if (registering && (string.IsNullOrWhiteSpace(fullName.Text) || enteredPassword.Length < 6))
        {
            accountStatus.Text = "Enter your name and a password with at least 6 characters.";
            return;
        }

        var enteredPhone = string.Concat((phoneNumber.Text ?? "").Where(character => !char.IsWhiteSpace(character)));
        using var response = registering
            ? await api.PostAsJsonAsync("api/customer/register", new RegisterCustomer(fullName.Text.Trim(), enteredPassword, receipt!, email.Text.Trim()))
            : await api.PostAsJsonAsync("api/customer/login", new SignInCustomer(enteredPhone, enteredPassword));
        if (!response.IsSuccessStatusCode)
        {
            accountStatus.Text = response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Too many attempts. Try again in a minute.",
                HttpStatusCode.Unauthorized => "The phone number or password is incorrect.",
                HttpStatusCode.BadRequest => "Account could not be created. Check your details and verify your phone again.",
                _ => "The account service is unavailable."
            };
            return;
        }

        var result = await response.Content.ReadFromJsonAsync<CustomerSession>() ??
            throw new HttpRequestException("Missing customer session.");
        token = result.Token;
        receipt = null;
        password.Text = "";
        ShowProfile(result.Profile);
        await SecureStorage.Default.SetAsync(SessionKey, token);
        await LoadHistoryAsync();
    });

    private void PreviewClicked(object? sender, EventArgs args)
    {
        ShowProfile(DemoData.Customer);
        previewProfile.IsVisible = false;
        demoOrders.IsVisible = true;
        StartOrderPolling();
    }

    private View CreateOrderCard(DemoOrder order)
    {
        var details = new Button { Text = "View details", FontSize = 12 };
        details.Clicked += async (_, _) => await DisplayAlertAsync($"Sample order {order.Number}",
            string.Join("\n", order.Lines.Select(line => $"{line.QuantityLabel} · ${line.Total:F2}")) +
            $"\n\n{order.Status} · ${order.Total:F2}", "Close");

        return new Border
        {
            Style = (Style)Application.Current!.Resources["SurfaceCard"],
            Content = new VerticalStackLayout
            {
                Spacing = 5,
                Children =
                {
                    new Label { Text = $"{order.Number} · {order.Status}", FontFamily = "InterBold",
                        TextColor = AppShell.ThemeColor(order.IsActive ? "AccentAmberBright" : "TextPrimary") },
                    new Label { Text = order.Location, FontSize = 12 },
                    new Label { Text = $"{order.Placed} · ${order.Total:F2}", FontSize = 12,
                        TextColor = AppShell.ThemeColor("TextMuted") },
                    details
                }
            }
        };
    }

    private async void SignOutClicked(object? sender, EventArgs args)
    {
        if (DemoData.Enabled)
        {
            StopOrderPolling();
            profilePanel.IsVisible = demoOrders.IsVisible = false;
            previewProfile.IsVisible = true;
            heading.Text = "Customer Sign In";
            return;
        }

        await WhileBusyAsync(SignOutAsync);
    }

    private async Task SignOutAsync()
    {
        using var response = await SendAuthenticatedAsync(HttpMethod.Post, "api/customer/logout");
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            response.EnsureSuccessStatusCode();

        ClearSession();
    }

    private async Task<HttpResponseMessage> SendAuthenticatedAsync(HttpMethod method, string url)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await api.SendAsync(request);
    }

    private async Task WhileBusyAsync(Func<Task> action)
    {
        if (busy)
            return;

        busy = true;
        credentials.IsEnabled = profilePanel.IsEnabled = false;
        accountStatus.Text = "";
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            accountStatus.Text = "Couldn’t reach the account service. Try again.";
        }
        finally
        {
            busy = false;
            credentials.IsEnabled = profilePanel.IsEnabled = true;
        }
    }

    private async Task LoadHistoryAsync()
    {
        if (token is not { } currentToken)
            return;

        orderHistory.Children.Clear();
        orderHistory.Children.Add(new Label { Text = "Order history", FontFamily = "InterBold" });
        CustomerOrderPage? history;
        try
        {
            history = await CustomerActivity.LoadAsync<CustomerOrderPage>(api, "orders", currentToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            history = null;
        }

        if (token != currentToken)
            return;
        if (history?.Orders is not { } orders)
        {
            orderHistory.Children.Add(new Label { Text = "Order history is temporarily unavailable." });
            return;
        }
        if (orders.Count == 0)
        {
            var orderNow = new Button { Text = "Order now" };
            orderNow.Clicked += (_, _) => showMenu();
            orderHistory.Children.Add(orderNow);
            return;
        }

        AppendHistory(orders, currentToken, history.NextCursor);
    }

    private void AppendHistory(IReadOnlyList<CustomerOrder> orders, string currentToken, string? cursor)
    {
        foreach (var order in orders)
        {
            var rows = new VerticalStackLayout { Spacing = 8 };
            rows.Children.Add(new Label
            {
                Text = $"Order {order.OrderNumber ?? order.OrderId} · {order.Status} · {order.PlacedAt:d}",
                FontFamily = "InterBold"
            });
            foreach (var line in order.Items)
                rows.Children.Add(CreateHistoryLine(line));

            orderHistory.Children.Add(new Border { Padding = 12, Content = rows });
        }

        if (cursor is null)
            return;

        var more = new Button { Text = "Load older orders" };
        more.Clicked += async (_, _) =>
        {
            more.IsEnabled = false;
            try
            {
                var page = await CustomerActivity.LoadAsync<CustomerOrderPage>(api,
                    "orders?cursor=" + Uri.EscapeDataString(cursor), currentToken);
                if (token != currentToken || !orderHistory.Children.Contains(more))
                    return;
                if (page?.Orders is not { } items)
                    throw new HttpRequestException("Missing order page.");

                orderHistory.Children.Remove(more);
                AppendHistory(items, currentToken, page.NextCursor);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                more.Text = "Retry loading older orders";
                more.IsEnabled = true;
            }
        };
        orderHistory.Children.Add(more);
    }

    private View CreateHistoryLine(CustomerOrderLine line)
    {
        var details = new VerticalStackLayout { IsVisible = false, Spacing = 4 };
        if (!string.IsNullOrWhiteSpace(line.Notes))
            details.Children.Add(new Label { Text = line.Notes });
        var edit = new Button { Text = "Copy and edit" };
        edit.Clicked += (_, _) => AddToDraft(line);
        details.Children.Add(edit);

        var summary = new Button { Text = $"{line.Quantity} × {line.Name}", HorizontalOptions = LayoutOptions.Fill };
        summary.Clicked += (_, _) => details.IsVisible = !details.IsVisible;
        var add = new Button { Text = "+" };
        SemanticProperties.SetDescription(add, $"Add {line.Name} to the draft cart");
        add.Clicked += (_, _) => AddToDraft(line);
        var row = new Grid { ColumnSpacing = 6, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(summary);
        row.Add(add, column: 1);

        var content = new VerticalStackLayout { Spacing = 6 };
        var photo = DishPhoto.ForMenu(new MenuDish(line.Name, 0, PhotoUrl: line.PhotoUrl, ThumbnailUrl: line.ThumbnailUrl));
        if (photo is not null)
            content.Children.Add(new Image { Source = photo, HeightRequest = 48, WidthRequest = 48,
                HorizontalOptions = LayoutOptions.Start, Aspect = Aspect.AspectFill });
        content.Children.Add(row);
        if (!string.IsNullOrWhiteSpace(line.Description))
            content.Children.Add(new Label { Text = line.Description, FontSize = 12 });
        content.Children.Add(details);
        return content;
    }

    private void AddToDraft(CustomerOrderLine line)
    {
        if (draftCart.Children.Count == 0)
        {
            draftCart.Children.Add(new Label { Text = "Draft cart", FontFamily = "InterBold" });
            draftCart.Children.Add(new Label { Text = "Ordering and checkout are coming soon." });
        }

        var quantity = new Stepper { Minimum = 1, Maximum = 99, Value = Math.Clamp(line.Quantity, 1, 99) };
        var quantityLabel = new Label { Text = $"Quantity: {quantity.Value:0}" };
        quantity.ValueChanged += (_, args) => quantityLabel.Text = $"Quantity: {args.NewValue:0}";
        var remove = new Button { Text = "Remove" };
        var item = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { new Label { Text = line.Name, FontFamily = "InterBold" }, quantityLabel, quantity,
                new Entry { Text = line.Notes, Placeholder = "Notes", MaxLength = 250 }, remove }
        };
        remove.Clicked += (_, _) =>
        {
            draftCart.Children.Remove(item);
            if (draftCart.Children.Count == 2)
                draftCart.Children.Clear();
        };
        draftCart.Children.Add(item);
    }

    private void ShowProfile(CustomerProfile profile)
    {
        heading.Text = profile.FullName;
        profilePhone.Text = profile.PhoneNumber;
        credentials.IsVisible = false;
        profilePanel.IsVisible = true;
    }

    private void ClearSession()
    {
        token = null;
        orderHistory.Children.Clear();
        draftCart.Children.Clear();
        SecureStorage.Default.Remove(SessionKey);
        profilePanel.IsVisible = false;
        credentials.IsVisible = true;
        if (registering)
            SwitchModeAfterSignOut();
        heading.Text = "Customer Sign In";
    }

    private void SwitchModeAfterSignOut()
    {
        registering = false;
        phoneField.IsVisible = true;
        nameField.IsVisible = emailField.IsVisible = verify.IsVisible = false;
        submit.Text = "Sign in";
        switchMode.Text = "Create an account";
    }
}
