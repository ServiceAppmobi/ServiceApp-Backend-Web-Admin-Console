using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalSubscriptionUpgradeProrationPolicyTests
{
    private readonly PortalSubscriptionUpgradeProrationPolicy _policy = new();

    [Fact]
    public void Calculates_remaining_period_difference_and_rounds_to_currency_minor_unit()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        var quote = _policy.Calculate("brl", 100m, 200m, start, end, now);

        Assert.Equal("BRL", quote.CurrencyCode);
        Assert.Equal(0.5m, quote.RemainingPeriodFraction);
        Assert.Equal(50m, quote.ProratedDifference);
    }

    [Fact]
    public void Uses_zero_decimal_rounding_for_jpy()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        var quote = _policy.Calculate("jpy", 100m, 201m, start, end, now);

        Assert.Equal(51m, quote.ProratedDifference);
    }

    [Fact]
    public void Uses_three_decimal_rounding_for_kwd()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        var quote = _policy.Calculate("kwd", 1m, 2m, start, end, now);

        Assert.Equal(0.5m, quote.ProratedDifference);
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(200, 100)]
    public void Rejects_equal_or_lower_target_amounts(decimal current, decimal target)
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentException>(() =>
            _policy.Calculate("eur", current, target, start, end, start.AddDays(1)));
    }

    [Fact]
    public void Supports_upgrade_from_zero_monthly_amount_during_free_trial()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        var quote = _policy.Calculate("eur", 0m, 100m, start, end, now);

        Assert.Equal(50m, quote.ProratedDifference);
    }

    [Fact]
    public void Rejects_calculation_outside_current_period()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _policy.Calculate("eur", 100m, 200m, start, end, end));
    }
}
