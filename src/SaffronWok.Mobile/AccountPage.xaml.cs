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
    private bool openingOrder;
    private CancellationTokenSource? orderPolling;
    private IReadOnlyList<DemoOrder> displayedActiveOrders = [];

    internal AccountPage(HttpClient api, Action showMenu)
    {
        this.api = api;
        this.showMenu = showMenu;
        InitializeComponent();
        ShowAccountSection(false);
        if (DemoData.Enabled)
        {
            credentials.IsVisible = false;
            settingsTab.IsVisible = lastOrdersTab.IsVisible = false;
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
        accountNotice.IsVisible = false;
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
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

        foreach (var order in orders.Take(3))
        {
            var button = new Button
            {
                Text = $"Order {order.OrderNumber ?? order.OrderId}\n{order.Status} · {order.PlacedAt:d}",
                HorizontalOptions = LayoutOptions.Fill,
                LineBreakMode = LineBreakMode.WordWrap
            };
            button.Clicked += async (_, _) => await OpenHistoryOrderAsync(order);
            orderHistory.Children.Add(button);
        }
    }

    private async Task OpenHistoryOrderAsync(CustomerOrder order)
    {
        if (openingOrder || Navigation.ModalStack.Count > 0)
            return;
        openingOrder = true;
        try
        {
            await Navigation.PushModalAsync(new OrderHistoryPage(order, AddToDraft));
        }
        finally
        {
            openingOrder = false;
        }
    }

    private void AddToDraft(CustomerOrderLine line, int draftQuantity, string? draftNotes)
    {
        if (draftCart.Children.Count == 0)
        {
            draftCart.Children.Add(new Label { Text = "Draft cart", FontFamily = "InterBold" });
            draftCart.Children.Add(new Label { Text = "Ordering and checkout are coming soon." });
        }

        var quantity = new Stepper { Minimum = 1, Maximum = 99, Value = Math.Clamp(draftQuantity, 1, 99) };
        var quantityLabel = new Label { Text = $"Quantity: {quantity.Value:0}" };
        quantity.ValueChanged += (_, args) => quantityLabel.Text = $"Quantity: {args.NewValue:0}";
        var remove = new Button { Text = "Remove" };
        var item = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { new Label { Text = line.Name, FontFamily = "InterBold" }, quantityLabel, quantity,
                new Entry { Text = draftNotes, Placeholder = "Notes", MaxLength = 250 }, remove }
        };
        remove.Clicked += (_, _) =>
        {
            draftCart.Children.Remove(item);
            if (draftCart.Children.Count == 2)
                draftCart.Children.Clear();
        };
        draftCart.Children.Add(item);
    }

    private void LastOrdersClicked(object? sender, EventArgs args) => ShowAccountSection(false);

    private void SettingsClicked(object? sender, EventArgs args) => ShowAccountSection(true);

    private void ShowAccountSection(bool settings)
    {
        var primary = (Style)Application.Current!.Resources["PrimaryButton"];
        settingsPanel.IsVisible = settings;
        lastOrdersPanel.IsVisible = !settings;
        settingsTab.Style = settings ? primary : null;
        lastOrdersTab.Style = settings ? null : primary;
        accountNotice.IsVisible = accountError.IsVisible = false;
    }

    private async void SaveNameClicked(object? sender, EventArgs args) => await WhileBusyAsync(async () =>
    {
        var name = settingsName.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            accountStatus.Text = "Enter your full name.";
            return;
        }

        using var response = await SendSettingsAsync("name", new UpdateCustomerName(name));
        if (await CheckSettingsResponseAsync(response))
        {
            var profile = await response.Content.ReadFromJsonAsync<CustomerProfile>();
            if (profile is null)
                throw new HttpRequestException("Missing customer profile.");
            ShowProfile(profile);
            Notice("Name updated.");
        }
    });

    private async void ChangePasswordClicked(object? sender, EventArgs args) => await WhileBusyAsync(async () =>
    {
        var candidate = newPassword.Text ?? "";
        if (candidate.Length < 6 || System.Text.Encoding.UTF8.GetByteCount(candidate) > 72 ||
            candidate != confirmPassword.Text)
        {
            accountStatus.Text = "Enter matching new passwords of at least 6 characters and at most 72 UTF-8 bytes.";
            return;
        }

        using var response = await SendSettingsAsync("password",
            new ChangeCustomerPassword(currentPassword.Text ?? "", candidate));
        if (await CheckSettingsResponseAsync(response))
        {
            ClearSession();
            Notice("Password changed. Sign in with your new password.");
        }
    });

    private async void DeleteAccountClicked(object? sender, EventArgs args)
    {
        if (busy || !await DisplayAlertAsync("Delete account?",
            "This cannot be undone. SaffPOS keeps its order and points records.", "Delete account", "Cancel"))
            return;

        await WhileBusyAsync(async () =>
        {
            using var response = await SendSettingsAsync("delete", new DeleteCustomerAccount(deletePassword.Text ?? ""));
            if (!await CheckSettingsResponseAsync(response))
                return;

            ClearSession();
            phoneNumber.Text = fullName.Text = email.Text = "";
            Notice("Account deleted.");
        });
    }

    private async Task<HttpResponseMessage> SendSettingsAsync<T>(string action, T body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/customer/settings/" + action);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        return await api.SendAsync(request);
    }

    private async Task<bool> CheckSettingsResponseAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return true;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            ClearSession();
            accountStatus.Text = "Your session expired. Sign in and try again.";
        }
        else if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
        {
            accountStatus.Text = await response.Content.ReadFromJsonAsync<string>() ?? "Check your settings and try again.";
        }
        else
        {
            accountStatus.Text = response.StatusCode == HttpStatusCode.TooManyRequests
                ? "Too many attempts. Try again in a minute." : "The account service is unavailable.";
        }
        return false;
    }

    private void Notice(string text)
    {
        accountNotice.Text = text;
        accountNotice.IsVisible = true;
    }

    private void ShowProfile(CustomerProfile profile)
    {
        heading.Text = settingsName.Text = profile.FullName;
        profilePhone.Text = profile.PhoneNumber;
        credentials.IsVisible = false;
        profilePanel.IsVisible = true;
    }

    private void ClearSession()
    {
        token = null;
        currentPassword.Text = newPassword.Text = confirmPassword.Text = deletePassword.Text = "";
        ShowAccountSection(false);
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
