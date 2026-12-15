using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using SaffronWok.Shared;

namespace SaffronWok.Api.Accounts;

internal sealed class PosLoyaltyClient(HttpClient client)
{
    private const string Customers = "api/integrations/mobile/customers";
    private static readonly JsonSerializerOptions Contract = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static bool Register(WebApplicationBuilder builder)
    {
        var token = builder.Configuration["Loyalty:ReadToken"];
        if (string.IsNullOrEmpty(token))
            return false;
        if (token.Length is < 32 or > 256 || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new InvalidOperationException("Loyalty:ReadToken must be a bearer credential of 32–256 characters.");

        if (!Uri.TryCreate(builder.Configuration["SaffPos:BaseUrl"], UriKind.Absolute, out var origin) ||
            (origin.Scheme != "https" && !(builder.Environment.IsDevelopment() && origin.IsLoopback && origin.Scheme == "http")) ||
            origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new InvalidOperationException("Configure an HTTPS SaffPos:BaseUrl for loyalty reads.");

        builder.Services.AddHttpClient<PosLoyaltyClient>(http =>
        {
            http.BaseAddress = new Uri(origin.AbsoluteUri.TrimEnd('/') + "/");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            http.Timeout = TimeSpan.FromSeconds(5);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }).RemoveAllLoggers();
        return true;
    }

    public async Task<Guid?> LookupAsync(string phone, CancellationToken cancellation)
    {
        using var response = await client.PostAsJsonAsync(Customers + "/lookup", new { PhoneNumber = phone }, cancellation);
        if (response.StatusCode == HttpStatusCode.NotFound &&
            (await response.Content.ReadFromJsonAsync<LookupError>(Contract, cancellation))?.Code == "customer_not_found")
            return null;

        var match = await ReadAsync<CustomerMatch>(response, cancellation);
        return match.CustomerRef != Guid.Empty ? match.CustomerRef : throw new InvalidDataException("Invalid POS customer reference.");
    }

    public async Task<CustomerOrderPage> OrdersAsync(Guid customer, string? cursor, CancellationToken cancellation)
    {
        var query = cursor is null ? "" : "?cursor=" + Uri.EscapeDataString(cursor);
        using var response = await client.GetAsync($"{Customers}/{customer:D}/orders{query}", cancellation);
        var orders = await ReadAsync<PosOrderPage>(response, cancellation);
        return new CustomerOrderPage(orders.Items.Select(order => new CustomerOrder(
            order.OrderId, order.OrderNumber, order.PlacedAt, order.Status, order.Currency, order.TotalCents,
            order.Lines.Select(line => line with
            {
                PhotoUrl = PublicPhoto(line.PhotoUrl),
                ThumbnailUrl = PublicPhoto(line.ThumbnailUrl)
            }).ToArray())).ToArray(), orders.NextCursor);
    }

    public async Task<PosRewards> RewardsAsync(Guid customer, CancellationToken cancellation)
    {
        using var response = await client.GetAsync($"{Customers}/{customer:D}/rewards", cancellation);
        return await ReadAsync<PosRewards>(response, cancellation);
    }

    private string? PublicPhoto(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(client.BaseAddress, value, out var url) &&
        url.Scheme == "https" && url.UserInfo.Length == 0 ? url.AbsoluteUri : null;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellation) where T : class
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(Contract, cancellation)
            ?? throw new InvalidDataException("Missing SaffPOS loyalty response.");
    }

    private sealed record CustomerMatch(Guid CustomerRef);
    private sealed record LookupError(string Code);
    private sealed record PosOrderPage(IReadOnlyList<PosOrder> Items, string? NextCursor);
    private sealed record PosOrder(string OrderId, string? OrderNumber, DateTimeOffset PlacedAt, string Status,
        string Currency, int TotalCents, IReadOnlyList<CustomerOrderLine> Lines);
    internal sealed record PosRewards(int PointsBalance, IReadOnlyList<CustomerReward> Rewards);
}
