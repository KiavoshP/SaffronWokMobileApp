using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal static class LocatorPinLayout
{
    public const double PinSize = 44;

    public static IReadOnlyList<LocatorPin> Place(IReadOnlyList<ServiceEvent> events, double width, double height)
    {
        var stops = events.Where(item => item.Latitude.HasValue && item.Longitude.HasValue)
            .Select(item => (Event: item, Latitude: item.Latitude!.Value, Longitude: item.Longitude!.Value))
            .ToArray();
        if (stops.Length == 0 || width < PinSize || height < PinSize)
            return [];

        var west = stops.Min(item => item.Longitude);
        var east = stops.Max(item => item.Longitude);
        var south = stops.Min(item => item.Latitude);
        var north = stops.Max(item => item.Latitude);
        var groups = new List<LocatorPin>();
        foreach (var item in stops)
        {
            var x = Project(item.Longitude, west, east, width);
            var y = Project(north - item.Latitude, 0, north - south, height);
            var index = groups.FindIndex(pin => Math.Abs(pin.X - x) < PinSize && Math.Abs(pin.Y - y) < PinSize);
            if (index >= 0)
                groups[index].Events.Add(item.Event);
            else
                groups.Add(new LocatorPin(x, y, [item.Event]));
        }

        return groups;
    }

    private static double Project(double coordinate, double minimum, double maximum, double size)
    {
        var fraction = maximum == minimum ? 0.5 : 0.1 + 0.8 * (coordinate - minimum) / (maximum - minimum);
        return fraction * (size - PinSize);
    }
}

internal sealed record LocatorPin(double X, double Y, List<ServiceEvent> Events);
