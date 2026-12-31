namespace ServiceApp.WebPortal.Api.Reservations;

/// <summary>
/// Stable server-side registry of the reservation modules supported by the Portal.
/// Each entry remains a distinct module even though the modules share infrastructure.
/// </summary>
public sealed record ReservationModuleDefinition(
    string Key,
    string DisplayName,
    string ResourceUnit,
    bool RequiresExclusiveResource,
    bool SupportsCapacity,
    bool SupportsApproval,
    bool SupportsOperatingHours,
    bool SupportsAvailabilityBlocks,
    bool SupportsTurnoverBuffer,
    IReadOnlyList<string> ModuleSpecificConstraints);

public static class ReservationModuleCatalog
{
    private static readonly IReadOnlyList<ReservationModuleDefinition> Definitions =
    [
        new("pool", "Pool", "pool / pool slot", false, true, true, true, true, true,
            ["Pool operating procedures", "Pool capacity and safety rules"]),
        new("gym", "Gym", "gym / gym slot", false, true, true, true, true, true,
            ["Gym operating procedures", "Equipment and maintenance closures"]),
        new("ev_charger", "EV Charger", "charger connector / charging point", true, false, true, true, true, true,
            ["Connector-level exclusivity", "Charging-point operational state", "Configured maximum session duration"]),
        new("guest_parking", "Guest Parking", "parking space", true, false, true, true, true, false,
            ["Parking-space exclusivity", "Maximum guest stay", "Guest eligibility"]),
        new("spa_sauna", "Spa & Sauna", "room / time slot", false, true, true, true, true, true,
            ["Slot duration", "Capacity", "Cleaning and turnover buffer"]),
        new("courts_fields", "Courts & Fields", "court / field", true, false, true, true, true, true,
            ["Sport/resource type", "Slot duration", "Maintenance blocks"]),
        new("community_hall", "Community Hall", "hall / room", false, true, true, true, true, true,
            ["Event policy", "Capacity", "Setup and cleanup buffers"]),
        new("grill_garden", "Grill & Garden", "area / grill", false, true, true, true, true, true,
            ["Area capacity", "Cleanup buffer", "Weather and maintenance closures"]),
        new("coworking", "Coworking", "desk / room / seat", false, true, true, true, true, false,
            ["Seat or room capacity", "Member eligibility", "Booking duration"]),
        new("work_room", "Work Room", "meeting / work room", false, true, true, true, true, true,
            ["Room capacity", "Equipment requirements", "Setup and cleanup buffers"])
    ];

    private static readonly IReadOnlyDictionary<string, ReservationModuleDefinition> ByKey =
        Definitions.ToDictionary(x => x.Key, StringComparer.Ordinal);

    public static IReadOnlyList<ReservationModuleDefinition> All => Definitions;

    public static bool TryGet(string? key, out ReservationModuleDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            definition = null;
            return false;
        }

        return ByKey.TryGetValue(key, out definition);
    }
}
