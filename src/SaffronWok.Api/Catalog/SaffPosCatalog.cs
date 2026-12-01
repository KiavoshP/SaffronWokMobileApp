using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using SaffronWok.Shared;

namespace SaffronWok.Api.Catalog;

internal sealed class SaffPosCatalog(HttpClient client)
{
    private static readonly JsonSerializerOptions ContractJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static bool Register(WebApplicationBuilder builder)
    {
        var baseUrl = builder.Configuration["SaffPos:BaseUrl"];
        var token = builder.Configuration["SaffPos:CatalogToken"];
        if (baseUrl is null && token is null)
            return false;

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
            (uri.Scheme != Uri.UriSchemeHttps && !(builder.Environment.IsDevelopment() &&
                uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)))
        {
            throw new InvalidOperationException("SaffPos:BaseUrl must be an HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace) || token.Any(char.IsControl))
            throw new InvalidOperationException("SaffPos:CatalogToken must contain a bearer credential.");

        builder.Services.AddHttpClient<SaffPosCatalog>(catalog =>
        {
            catalog.BaseAddress = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
            catalog.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            catalog.Timeout = TimeSpan.FromSeconds(5);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        .RemoveAllLoggers();
        return true;
    }

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api").CacheCatalog();
        group.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                return await next(context);
            }
            catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.BadRequest &&
                context.HttpContext.Request.Query.ContainsKey("eventId"))
            {
                return Results.BadRequest("Enter a valid event ID.");
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidDataException ||
                exception is OperationCanceledException && !context.HttpContext.RequestAborted.IsCancellationRequested)
            {
                app.Logger.LogWarning("The SaffPOS catalog did not return a usable response.");
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });

        group.MapGet("/bootstrap", async (string? eventId, SaffPosCatalog catalog, CancellationToken cancellation) =>
        {
            var bootstrap = await catalog.BootstrapAsync(eventId, cancellation);
            return bootstrap is null ? Results.NotFound() : Results.Ok(bootstrap);
        });
        group.MapGet("/events", async (SaffPosCatalog catalog, CancellationToken cancellation) =>
        {
            var response = await catalog.GetCatalogAsync(null, cancellation);
            return Results.Ok(response!.Events.Select(ToEvent).ToArray());
        });
        group.MapGet("/events/{eventId}/menu", async (string eventId, SaffPosCatalog catalog, CancellationToken cancellation) =>
        {
            var menu = await catalog.GetMenuAsync(eventId, cancellation);
            return menu is null ? Results.NotFound() : Results.Ok(ToMenu(menu));
        });
    }

    private async Task<DiscoveryBootstrap?> BootstrapAsync(string? eventId, CancellationToken cancellation)
    {
        var catalog = await GetCatalogAsync(eventId, cancellation);
        if (catalog is null)
            return null;

        var events = catalog.Events.Select(ToEvent).ToArray();
        var mainMenu = catalog.Menu is { } selected ? ToMenu(selected) : null;
        if (mainMenu?.EventId != catalog.SelectedEventId ||
            (eventId is not null && mainMenu?.EventId != eventId))
            throw new InvalidDataException("SaffPOS returned a menu that does not match the selected event.");

        var specials = new List<DailySpecial>();
        var eventIds = events.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var featured = catalog.Featured.Where(special => eventIds.Contains(special.EventId)).OrderBy(special => special.DisplayOrder);
        var menus = new Dictionary<string, EventMenu?>(StringComparer.Ordinal);
        if (mainMenu is not null)
            menus.Add(mainMenu.EventId, mainMenu);

        foreach (var special in featured)
        {
            if (!menus.TryGetValue(special.EventId, out var menu))
            {
                var response = await GetMenuAsync(special.EventId, cancellation);
                menu = response is null ? null : ToMenu(response);
                menus.Add(special.EventId, menu);
            }

            var dish = menu?.Dishes.FirstOrDefault(dish => dish.DishId == special.DishId);
            if (dish is null || dish.SoldOut)
                continue;

            specials.Add(new DailySpecial(special.EventId, dish.Name, special.Label ?? "Featured",
                special.Tagline ?? dish.Description ?? "", dish.Price, special.PhotoUrl ?? dish.PhotoUrl, dish.DishId));
        }

        return new DiscoveryBootstrap(events, mainMenu, specials, catalog.SelectedEventId);
    }

    private async Task<PosCatalog?> GetCatalogAsync(string? eventId, CancellationToken cancellation)
    {
        var path = "api/mobile/catalog";
        if (eventId is not null)
            path += "?eventId=" + Uri.EscapeDataString(eventId);

        return await GetAsync<PosCatalog>(path, allowNotFound: eventId is not null, cancellation);
    }

    private async Task<PosMenu?> GetMenuAsync(string eventId, CancellationToken cancellation)
    {
        var menu = await GetAsync<PosMenu>($"api/mobile/events/{Uri.EscapeDataString(eventId)}/menu",
            allowNotFound: true, cancellation);
        if (menu is not null && menu.EventId != eventId)
            throw new InvalidDataException("SaffPOS returned a different event menu.");

        return menu;
    }

    private async Task<T?> GetAsync<T>(string path, bool allowNotFound, CancellationToken cancellation) where T : class
    {
        using var response = await client.GetAsync(path, cancellation);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ContractJson, cancellation) ??
            throw new InvalidDataException("SaffPOS returned an empty response.");
    }

    private static ServiceEvent ToEvent(PosEvent item) =>
        new(item.EventId, item.TruckName, item.Name, item.Address, DisplayHours(item),
            item.Status.Equals("live", StringComparison.OrdinalIgnoreCase), item.Latitude, item.Longitude,
            item.TruckId, item.StartsAt, item.EndsAt, item.TimeZone, item.VenueName, item.VenueNote, item.BadgeColor);

    private static string DisplayHours(PosEvent item)
    {
        if (!string.IsNullOrWhiteSpace(item.DisplayHours))
            return item.DisplayHours;

        return item.StartsAt is { } start && item.EndsAt is { } end
            ? $"{start.ToString("h:mm tt", CultureInfo.InvariantCulture)} – {end.ToString("h:mm tt", CultureInfo.InvariantCulture)}"
            : "";
    }

    private static EventMenu ToMenu(PosMenu menu) =>
        new(menu.EventId, menu.VenueNote, menu.Items.Select(item => new MenuDish(item.Name,
            item.PriceCents / 100m, item.SoldOut, item.Category, item.PhotoUrl, item.DishId, item.Description)).ToArray(),
            menu.Currency);

    private sealed record PosCatalog(string? SelectedEventId, IReadOnlyList<PosEvent> Events,
        IReadOnlyList<PosFeatured> Featured, PosMenu? Menu);
    private sealed record PosEvent(string EventId, string TruckId, string TruckName, string Name,
        string Address, string Status, double Latitude, double Longitude,
        string? DisplayHours = null, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null,
        string? TimeZone = null, string? VenueName = null, string? VenueNote = null, string? BadgeColor = null);
    private sealed record PosFeatured(string EventId, string DishId, string? Label = null, string? Tagline = null,
        string? PhotoUrl = null, int DisplayOrder = 0);
    private sealed record PosMenu(string EventId, string Currency, IReadOnlyList<PosDish> Items, string? VenueNote = null);
    private sealed record PosDish(string DishId, string Name, int PriceCents, bool SoldOut, string? Category = null,
        string? Description = null, string? PhotoUrl = null);
}
