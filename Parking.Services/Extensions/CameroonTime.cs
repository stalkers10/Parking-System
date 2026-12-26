using System.Globalization;

namespace Parking.Services.Extensions;

public static class CameroonTime
{
    // Cameroon is UTC+1 all year.
    public static DateTime ToCameroonDateTime(this DateTime utc) =>
        DateTime.SpecifyKind(utc.AddHours(1), DateTimeKind.Unspecified);

    public static DateTime FromCameroonToUtc(this DateTime cameroon) =>
        DateTime.SpecifyKind(cameroon.AddHours(-1), DateTimeKind.Utc);

    public static string ToCameroonTime(this DateTime utc) =>
        utc.ToCameroonDateTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
