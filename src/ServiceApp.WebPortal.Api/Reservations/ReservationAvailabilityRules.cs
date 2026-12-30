using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Reservations;

public static class ReservationAvailabilityRules
{
public static bool IsWithinOperatingHours(
        DateTimeOffset startsAt, DateTimeOffset endsAt,
        string timeZoneId, string operatingHoursJson)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localStart = TimeZoneInfo.ConvertTime(startsAt, zone);
        var localEnd = TimeZoneInfo.ConvertTime(endsAt, zone);
        if (localStart.Date != localEnd.Date)
            return false;

        using var document = JsonDocument.Parse(operatingHoursJson);
        var dayKey = localStart.DayOfWeek.ToString();
        var daySchedule = document.RootElement.EnumerateObject()
            .FirstOrDefault(property => string.Equals(
                property.Name, dayKey, StringComparison.OrdinalIgnoreCase));
        if (daySchedule.Value.ValueKind != JsonValueKind.Array)
            return false;
        var ranges = daySchedule.Value;

        var start = TimeOnly.FromDateTime(localStart.DateTime);
        var end = TimeOnly.FromDateTime(localEnd.DateTime);
        foreach (var range in ranges.EnumerateArray())
        {
            if (!range.TryGetProperty("start", out var startElement) ||
                !range.TryGetProperty("end", out var endElement) ||
                !TimeOnly.TryParse(startElement.GetString(), out var opens) ||
                !TimeOnly.TryParse(endElement.GetString(), out var closes))
                continue;
            if (start >= opens && end <= closes)
                return true;
        }
        return false;
    }
}
