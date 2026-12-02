using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal static class LocatorPinLayout
{
    public const double PinSize = 44;

    public static IReadOnlyList<LocatorPin> Place(IReadOnlyList<ServiceEvent> events, double width, double height)
    {
        if (events.Count == 0 || width < PinSize || height < PinSize)
            return [];

        var west = events.Min(item => item.Longitude);
        var east = events.Max(item => item.Longitude);
        var south = events.Min(item => item.Latitude);
        var north = events.Max(item => item.Latitude);
        var groups = new List<LocatorPin>();
        foreach (var item in events)
        {
            var x = Project(item.Longitude, west, east, width);
            var y = Project(north - item.Latitude, 0, north - south, height);
            var index = groups.FindIndex(pin => Math.Abs(pin.X - x) < PinSize && Math.Abs(pin.Y - y) < PinSize);
            if (index >= 0)
                groups[index].Events.Add(item);
            else
                groups.Add(new LocatorPin(x, y, [item]));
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
