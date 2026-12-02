using System.Globalization;
using SaffronWok.Shared;

namespace SaffronWok.Mobile;

internal static class EventSchedule
{
    public static string Label(ServiceEvent serviceEvent)
    {
        if (serviceEvent.IsServing)
            return "Serving now";

        // SaffPOS supplies the venue's UTC offset. Formatting it directly preserves the venue's date.
        return serviceEvent.StartsAt?.ToString("ddd, MMM d", CultureInfo.CurrentCulture) ?? "Upcoming";
    }
}
