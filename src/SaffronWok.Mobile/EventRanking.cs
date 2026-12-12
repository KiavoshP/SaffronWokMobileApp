using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal sealed class EventRanking
{
    private Task<Location?>? locationRequest;

    public Task<Location?> GetLocationAsync(IReadOnlyList<ServiceEvent> events) =>
        events.Count > 1 && events.Any(HasCoordinates)
            ? locationRequest ??= RequestLocationAsync()
            : Task.FromResult<Location?>(null);

    public static IOrderedEnumerable<ServiceEvent> Home(IReadOnlyList<ServiceEvent> events, Location? location) =>
        events.OrderByDescending(item => item.IsServing)
            .ThenBy(item => item.StartsAt ?? DateTimeOffset.MaxValue)
            .ThenBy(item => Distance(item, location));

    public static ServiceEvent? DefaultMenu(IReadOnlyList<ServiceEvent> events, string? preferredId, Location? location)
    {
        var serving = events.Where(item => item.IsServing).ToArray();
        var candidates = serving.Length > 0 ? serving : events;
        var scheduled = Home(candidates, null).ToArray();
        return scheduled.Where(item => HasCoordinates(item) && location is not null)
                .OrderBy(item => Distance(item, location)).FirstOrDefault()
            ?? scheduled.FirstOrDefault(item => item.Id == preferredId)
            ?? scheduled.FirstOrDefault();
    }

    // Older catalog clients deserialize omitted coordinates as zero.
    private static bool HasCoordinates(ServiceEvent item) =>
        double.IsFinite(item.Latitude) && double.IsFinite(item.Longitude)
        && (item.Latitude != 0 || item.Longitude != 0);

    private static double Distance(ServiceEvent item, Location? location) =>
        location is not null && HasCoordinates(item)
            ? EventDistance.InMiles(location.Latitude, location.Longitude, item)
            : double.PositiveInfinity;

    private static async Task<Location?> RequestLocationAsync()
    {
        try
        {
            var request = new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(5));
            return await Geolocation.Default.GetLocationAsync(request);
        }
        catch (Exception exception) when (exception is PermissionException or FeatureNotSupportedException
            or FeatureNotEnabledException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }
}
