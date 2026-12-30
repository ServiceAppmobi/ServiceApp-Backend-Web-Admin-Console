using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Reservations;

/// <summary>
/// Tenant-configurable booking rules. Values are supplied by an authorized
/// manager and persisted by the Portal operational store in a later API slice.
/// </summary>
public sealed record ReservationPolicy(
    string TimeZoneId,
    int SlotDurationMinutes,
    int MaximumReservationMinutes,
    int BookingHorizonDays,
    int MinimumLeadTimeMinutes,
    int CancellationDeadlineMinutes,
    int Capacity,
    int TurnoverBufferMinutes,
    bool RequiresApproval,
    JsonElement? OperatingHours = null);

public static class ReservationPolicyRules
{
    /// <summary>
    /// Validates policy shape without inventing default business rules.
    /// Module-specific commercial/operational values must be configured by
    /// the community; this method only rejects inconsistent or unsafe values.
    /// </summary>
    public static IReadOnlyList<string> Validate(
        ReservationModuleDefinition module,
        ReservationPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(policy);

        var errors = new List<string>();

        if (policy.OperatingHours is not { ValueKind: JsonValueKind.Object })
            errors.Add("Operating hours must be supplied as a weekday schedule object.");
        else
        {
            foreach (var day in policy.OperatingHours.Value.EnumerateObject())
            {
                if (!Enum.TryParse<DayOfWeek>(day.Name, true, out _) || day.Value.ValueKind != JsonValueKind.Array)
                {
                    errors.Add("Operating hours must use weekday names with arrays of time ranges.");
                    break;
                }
                foreach (var range in day.Value.EnumerateArray())
                {
                    if (range.ValueKind != JsonValueKind.Object ||
                        !range.TryGetProperty("start", out var start) ||
                        !range.TryGetProperty("end", out var end) ||
                        start.ValueKind != JsonValueKind.String ||
                        end.ValueKind != JsonValueKind.String ||
                        !TimeOnly.TryParse(start.GetString(), out var startTime) ||
                        !TimeOnly.TryParse(end.GetString(), out var endTime) ||
                        endTime <= startTime)
                    {
                        errors.Add("Each operating-hours range must contain valid start/end times with end after start.");
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(policy.TimeZoneId) ||
            !IsKnownTimeZone(policy.TimeZoneId))
            errors.Add("A valid IANA community time zone is required.");

        if (policy.SlotDurationMinutes <= 0)
            errors.Add("Slot duration must be greater than zero.");

        if (policy.MaximumReservationMinutes <= 0 ||
            policy.MaximumReservationMinutes < policy.SlotDurationMinutes)
            errors.Add("Maximum reservation duration must be at least one slot.");

        if (policy.BookingHorizonDays <= 0)
            errors.Add("Booking horizon must be greater than zero.");

        if (policy.MinimumLeadTimeMinutes < 0)
            errors.Add("Minimum lead time cannot be negative.");

        if (policy.CancellationDeadlineMinutes < 0)
            errors.Add("Cancellation deadline cannot be negative.");

        if (policy.Capacity <= 0)
            errors.Add("Capacity must be greater than zero.");

        if (module.RequiresExclusiveResource && policy.Capacity != 1)
            errors.Add("Exclusive resources must have capacity exactly one.");

        if (!module.SupportsCapacity && policy.Capacity != 1)
            errors.Add("This module does not support capacity greater than one.");

        if (policy.TurnoverBufferMinutes < 0)
            errors.Add("Turnover buffer cannot be negative.");

        if (!module.SupportsTurnoverBuffer && policy.TurnoverBufferMinutes != 0)
            errors.Add("This module does not support a turnover buffer.");

        return errors;
    }

    private static bool IsKnownTimeZone(string timeZoneId)
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
