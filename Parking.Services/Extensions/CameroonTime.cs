using System.Globalization;

namespace Parking.Services.Extensions;

public static class CameroonTime
{
    // Cameroon is UTC+1 all year.
    public static string ToCameroonTime(this DateTime utc) =>
        utc.AddHours(1).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
