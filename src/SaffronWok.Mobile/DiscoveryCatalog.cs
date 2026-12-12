using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal sealed class DiscoveryCatalog(HttpClient api, string? cacheDirectory = null)
{
    private EventMenu? preloadedMenu;
    private readonly CatalogResponseCache responses = new(api, cacheDirectory);
    private DateTimeOffset lastLoadedAt;

    public EventRanking EventRanking { get; } = new();
    public HttpClient Api { get; } = api;
    public string? DefaultEventId { get; private set; }
    public IReadOnlyList<ServiceEvent> Events { get; private set; } = [];
    public IReadOnlyList<DailySpecial> Specials { get; private set; } = [];

    public async Task<IReadOnlyList<ServiceEvent>> GetEventsAsync(bool refresh = false)
    {
        if (refresh || DateTimeOffset.UtcNow - lastLoadedAt >= TimeSpan.FromSeconds(30))
            await LoadAsync(CancellationToken.None);

        return Events;
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = DemoData.Enabled
            ? DemoData.Bootstrap
            : await responses.GetAsync<DiscoveryBootstrap>("api/bootstrap", cancellationToken);
        if (data is null)
            return;

        lastLoadedAt = DateTimeOffset.UtcNow;
        Events = data.Events;
        Specials = data.Specials;
        preloadedMenu = data.Menu;
        DefaultEventId = data.SelectedEventId ?? data.Menu?.EventId;
    }

    public async Task<EventMenu?> GetMenuAsync(string eventId, bool refresh = false)
    {
        if (!refresh && preloadedMenu is { } menu && menu.EventId == eventId &&
            DateTimeOffset.UtcNow - lastLoadedAt < TimeSpan.FromSeconds(30))
            return menu;

        if (DemoData.Enabled)
            return DemoData.Menus.GetValueOrDefault(eventId);

        return await responses.GetAsync<EventMenu>($"api/events/{Uri.EscapeDataString(eventId)}/menu", CancellationToken.None);
    }
}
