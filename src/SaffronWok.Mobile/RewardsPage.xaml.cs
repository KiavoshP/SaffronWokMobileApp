using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Maui.Storage;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

public sealed partial class RewardsPage : ContentPage
{
    private readonly HttpClient api;
    private int requestId;
    private bool issuingQr;

    internal RewardsPage(HttpClient api)
    {
        this.api = api;
        InitializeComponent();
        if (!DemoData.Enabled)
            return;

        pendingRewards.IsVisible = false;
        sampleBalance.IsVisible = samplePerks.IsVisible = true;
        balance.Text = $"{DemoData.RewardPoints} pts";
        goal.Text = $"{DemoData.RewardPoints} / {DemoData.RewardGoal} pts toward a Free Zesty Jade Combo";
        progress.Progress = (double)DemoData.RewardPoints / DemoData.RewardGoal;
        BindableLayout.SetItemsSource(perkList, DemoData.Perks);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (DemoData.Enabled)
            return;

        var request = ++requestId;
        customerRewards.Children.Clear();
        rewardStatus.IsVisible = true;
        rewardStatus.Text = "Loading rewards…";
        try
        {
            var token = await SecureStorage.Default.GetAsync(AccountPage.SessionKey);
            if (token is null)
            {
                if (request == requestId)
                    rewardStatus.Text = "Sign in to see your rewards.";
                return;
            }

            var rewards = await CustomerActivity.LoadAsync<CustomerRewards>(api, "rewards", token);
            if (request != requestId)
                return;
            if (rewards?.Rewards is not { } entries)
            {
                rewardStatus.Text = "Rewards are temporarily unavailable.";
                return;
            }

            rewardStatus.IsVisible = false;
            customerRewards.Children.Add(new Label { Text = $"{rewards.Points} points", FontSize = 24, FontFamily = "InterBold" });
            customerRewards.Children.Add(new Label { Text = "Available rewards", FontFamily = "InterBold" });
            if (entries.Count == 0)
                customerRewards.Children.Add(new Label { Text = "No rewards are available yet." });
            foreach (var reward in entries)
            {
                customerRewards.Children.Add(new Label { Text = $"{reward.Name} · {reward.PointsRequired} pts" });
                if (!string.IsNullOrWhiteSpace(reward.Description))
                    customerRewards.Children.Add(new Label { Text = reward.Description, FontSize = 12 });

                if (rewards.QrEnabled && reward.Eligible)
                {
                    var redeem = new Button { Text = "Redeem " + reward.Name };
                    redeem.Clicked += async (_, _) => await ShowQrAsync(reward.TierId, token);
                    customerRewards.Children.Add(redeem);
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (request == requestId)
                rewardStatus.Text = "Rewards are temporarily unavailable.";
        }
    }

    private async Task ShowQrAsync(int tierId, string token)
    {
        if (issuingQr)
            return;
        issuingQr = true;
        var request = requestId;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "api/customer/rewards/qr");
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            message.Content = JsonContent.Create(new RewardQrRequest(tierId));
            using var response = await api.SendAsync(message);
            response.EnsureSuccessStatusCode();
            var qr = await response.Content.ReadFromJsonAsync<RewardQrCode>();
            if (qr is null)
                throw new HttpRequestException("Missing reward QR.");
            if (request == requestId)
                await Navigation.PushModalAsync(new RewardQrPage(api, token, qr));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or
            System.Text.Json.JsonException or FormatException)
        {
            if (request == requestId)
            {
                rewardStatus.IsVisible = true;
                rewardStatus.Text = "The reward code could not be created. Try again.";
            }
        }
        finally
        {
            issuingQr = false;
        }
    }

    protected override void OnDisappearing()
    {
        requestId++;
        base.OnDisappearing();
    }
}
