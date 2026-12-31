using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ReservationAvailabilityRulesTests
{
    private const string WeekdaySchedule =
        """{"monday":[{"start":"09:00","end":"17:00"}],"tuesday":[{"start":"09:00","end":"17:00"}]}""";

    [Fact]
    public void Accepts_interval_inside_community_local_operating_hours()
    {
        var start = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 4, 10, 0, 0, TimeSpan.Zero);

        Assert.True(ReservationAvailabilityRules.IsWithinOperatingHours(
            start, end, "Europe/Madrid", WeekdaySchedule));
    }

    [Fact]
    public void Rejects_interval_before_opening_time()
    {
        var start = new DateTimeOffset(2027, 1, 4, 6, 30, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 4, 7, 30, 0, TimeSpan.Zero);

        Assert.False(ReservationAvailabilityRules.IsWithinOperatingHours(
            start, end, "Europe/Madrid", WeekdaySchedule));
    }

    [Fact]
    public void Rejects_interval_that_crosses_local_midnight()
    {
        var start = new DateTimeOffset(2027, 1, 4, 22, 30, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 4, 23, 30, 0, TimeSpan.Zero);

        Assert.False(ReservationAvailabilityRules.IsWithinOperatingHours(
            start, end, "Europe/Madrid", WeekdaySchedule));
    }

    [Fact]
    public void Rejects_closed_weekday()
    {
        const string schedule = """{"monday":[]}""";
        var start = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 4, 10, 0, 0, TimeSpan.Zero);

        Assert.False(ReservationAvailabilityRules.IsWithinOperatingHours(
            start, end, "Europe/Madrid", schedule));
    }

    [Theory]
    [InlineData("monday")]
    [InlineData("Monday")]
    [InlineData("MONDAY")]
    public void Accepts_weekday_schedule_keys_regardless_of_case(string weekday)
    {
        var schedule = $$"""{"{{weekday}}":[{"start":"09:00","end":"17:00"}]}""";
        var start = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
        var end = start.AddHours(1);

        Assert.True(ReservationAvailabilityRules.IsWithinOperatingHours(
            start, end, "UTC", schedule));
    }
}
