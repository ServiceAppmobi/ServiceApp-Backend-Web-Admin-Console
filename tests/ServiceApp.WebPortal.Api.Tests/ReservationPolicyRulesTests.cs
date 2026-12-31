using System.Text.Json;
using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ReservationPolicyRulesTests
{
    [Fact]
    public void Catalog_contains_pool_gym_and_all_eight_required_reservation_modules()
    {
        var expected = new[]
        {
            "pool", "gym", "ev_charger", "guest_parking", "spa_sauna",
            "courts_fields", "community_hall", "grill_garden", "coworking", "work_room"
        };

        Assert.Equal(expected.Length, ReservationModuleCatalog.All.Count);
        Assert.Equal(expected, ReservationModuleCatalog.All.Select(x => x.Key));
        Assert.Equal(expected.Length,
            ReservationModuleCatalog.All.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count());
    }

    private static ReservationPolicy ValidPolicy(
        int capacity = 1,
        int turnoverBufferMinutes = 0) =>
        new(
            TimeZoneId: "Europe/Madrid",
            SlotDurationMinutes: 30,
            MaximumReservationMinutes: 120,
            BookingHorizonDays: 30,
            MinimumLeadTimeMinutes: 60,
            CancellationDeadlineMinutes: 120,
            Capacity: capacity,
            TurnoverBufferMinutes: turnoverBufferMinutes,
            RequiresApproval: true,
            OperatingHours: JsonDocument.Parse("""{"monday":[{"start":"08:00","end":"20:00"}],"tuesday":[{"start":"08:00","end":"20:00"}],"wednesday":[{"start":"08:00","end":"20:00"}],"thursday":[{"start":"08:00","end":"20:00"}],"friday":[{"start":"08:00","end":"20:00"}],"saturday":[{"start":"09:00","end":"18:00"}],"sunday":[]}""").RootElement);

    [Theory]
    [InlineData("ev_charger")]
    [InlineData("guest_parking")]
    [InlineData("spa_sauna")]
    [InlineData("courts_fields")]
    [InlineData("community_hall")]
    [InlineData("grill_garden")]
    [InlineData("coworking")]
    [InlineData("work_room")]
    public void Valid_policy_is_accepted_for_each_additional_module(string moduleKey)
    {
        Assert.True(ReservationModuleCatalog.TryGet(moduleKey, out var module));
        Assert.NotNull(module);

        var capacity = module.SupportsCapacity && !module.RequiresExclusiveResource ? 4 : 1;
        var buffer = module.SupportsTurnoverBuffer ? 10 : 0;

        Assert.Empty(ReservationPolicyRules.Validate(module, ValidPolicy(capacity, buffer)));
    }

    [Fact]
    public void Missing_operating_hours_are_rejected()
    {
        Assert.True(ReservationModuleCatalog.TryGet("work_room", out var module));
        Assert.NotNull(module);

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy() with { OperatingHours = null });

        Assert.Contains(errors, x => x.Contains("Operating hours", StringComparison.Ordinal));
    }

    [Fact]
    public void Invalid_operating_hour_ranges_are_rejected()
    {
        Assert.True(ReservationModuleCatalog.TryGet("work_room", out var module));
        Assert.NotNull(module);
        using var schedule = JsonDocument.Parse("""{"monday":[{"start":"17:00","end":"09:00"}]}""");

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy() with
        {
            OperatingHours = schedule.RootElement
        });

        Assert.Contains(errors, x => x.Contains("end after start", StringComparison.Ordinal));
    }

    [Fact]
    public void Exclusive_resource_rejects_capacity_above_one()
    {
        Assert.True(ReservationModuleCatalog.TryGet("ev_charger", out var module));
        Assert.NotNull(module);

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy(capacity: 2));

        Assert.Contains(errors, x => x.Contains("capacity exactly one", StringComparison.Ordinal));
    }

    [Fact]
    public void Module_without_turnover_support_rejects_turnover_buffer()
    {
        Assert.True(ReservationModuleCatalog.TryGet("guest_parking", out var module));
        Assert.NotNull(module);

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy(turnoverBufferMinutes: 5));

        Assert.Contains(errors, x => x.Contains("does not support a turnover buffer", StringComparison.Ordinal));
    }

    [Fact]
    public void Invalid_timezone_and_duration_are_rejected()
    {
        Assert.True(ReservationModuleCatalog.TryGet("work_room", out var module));
        Assert.NotNull(module);

        var invalid = ValidPolicy() with
        {
            TimeZoneId = "Not/A_Time_Zone",
            SlotDurationMinutes = 0,
            MaximumReservationMinutes = -1,
            BookingHorizonDays = 0,
            MinimumLeadTimeMinutes = -1,
            CancellationDeadlineMinutes = -1
        };

        var errors = ReservationPolicyRules.Validate(module, invalid);

        Assert.Contains(errors, x => x.Contains("time zone", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Slot duration", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Maximum reservation", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Booking horizon", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Minimum lead time", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Cancellation deadline", StringComparison.Ordinal));
    }

    [Fact]
    public void Overlapping_operating_hour_ranges_are_rejected()
    {
        Assert.True(ReservationModuleCatalog.TryGet("work_room", out var module));
        Assert.NotNull(module);
        using var schedule = JsonDocument.Parse("""{"monday":[{"start":"08:00","end":"12:00"},{"start":"11:30","end":"15:00"}]}""");

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy() with
        {
            OperatingHours = schedule.RootElement
        });

        Assert.Contains(errors, x => x.Contains("cannot overlap", StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicate_weekday_keys_with_different_case_are_rejected()
    {
        Assert.True(ReservationModuleCatalog.TryGet("work_room", out var module));
        Assert.NotNull(module);
        using var schedule = JsonDocument.Parse("""{"monday":[{"start":"08:00","end":"12:00"}],"MONDAY":[{"start":"13:00","end":"17:00"}]}""");

        var errors = ReservationPolicyRules.Validate(module, ValidPolicy() with
        {
            OperatingHours = schedule.RootElement
        });

        Assert.Contains(errors, x => x.Contains("same weekday more than once", StringComparison.Ordinal));
    }

    private static ReservationModulePolicy ValidModulePolicy() =>
        new(
            TimeZoneId: "Europe/Madrid",
            BookingHorizonDays: 45,
            MinimumLeadTimeMinutes: 30,
            CancellationDeadlineMinutes: 120,
            RequiresApproval: true,
            OperatingHours: JsonDocument.Parse("""{"monday":[{"start":"08:00","end":"20:00"}],"tuesday":[]}""").RootElement);

    [Fact]
    public void Valid_module_policy_is_accepted_without_resource_level_values()
    {
        Assert.True(ReservationModuleCatalog.TryGet("pool", out var module));
        Assert.NotNull(module);

        Assert.Empty(ReservationPolicyRules.ValidateModuleSettings(module, ValidModulePolicy()));
    }

    [Fact]
    public void Module_policy_rejects_invalid_timezone_horizon_and_operating_hours()
    {
        Assert.True(ReservationModuleCatalog.TryGet("pool", out var module));
        Assert.NotNull(module);
        using var schedule = JsonDocument.Parse("""{"monday":[{"start":"18:00","end":"09:00"}]}""");
        var invalid = ValidModulePolicy() with
        {
            TimeZoneId = "Not/A_Time_Zone",
            BookingHorizonDays = 0,
            MinimumLeadTimeMinutes = -1,
            CancellationDeadlineMinutes = -1,
            OperatingHours = schedule.RootElement
        };

        var errors = ReservationPolicyRules.ValidateModuleSettings(module, invalid);

        Assert.Contains(errors, x => x.Contains("time zone", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Booking horizon", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Minimum lead time", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("Cancellation deadline", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.Contains("end after start", StringComparison.Ordinal));
    }
}
