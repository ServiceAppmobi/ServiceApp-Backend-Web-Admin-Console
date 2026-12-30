using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ReservationLifecycleRulesTests
{
    [Theory]
    [InlineData("requested", "approve", "confirmed")]
    [InlineData("requested", "reject", "rejected")]
    [InlineData("requested", "cancel", "cancelled")]
    [InlineData("confirmed", "cancel", "cancelled")]
    [InlineData("confirmed", "complete", "completed")]
    public void Allows_only_defined_transitions(string current, string action, string expected)
    {
        Assert.True(ReservationLifecycleRules.TryGetNextStatus(current, action, out var next));
        Assert.Equal(expected, next);
    }

    [Theory]
    [InlineData("rejected", "approve")]
    [InlineData("cancelled", "approve")]
    [InlineData("completed", "cancel")]
    [InlineData("confirmed", "approve")]
    [InlineData("requested", "complete")]
    [InlineData("requested", "unknown")]
    [InlineData(null, "approve")]
    [InlineData("requested", null)]
    public void Rejects_undefined_or_terminal_transitions(string? current, string? action)
    {
        Assert.False(ReservationLifecycleRules.TryGetNextStatus(current, action, out var next));
        Assert.Equal(string.Empty, next);
    }
}
