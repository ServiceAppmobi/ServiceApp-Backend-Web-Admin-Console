using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalPlanPricingPolicyTests
{
    private readonly PortalPlanPricingPolicy _policy = new();

    [Theory]
    [InlineData(1, 0.00)]
    [InlineData(50, 0.00)]
    [InlineData(51, 0.05)]
    [InlineData(100, 0.05)]
    [InlineData(101, 0.08)]
    [InlineData(250, 0.08)]
    [InlineData(251, 0.12)]
    [InlineData(500, 0.12)]
    [InlineData(501, 0.15)]
    [InlineData(1000, 0.15)]
    [InlineData(1001, 0.18)]
    [InlineData(2500, 0.18)]
    [InlineData(2501, 0.20)]
    [InlineData(5000, 0.20)]
    [InlineData(5001, 0.00)]
    public void Applies_approved_quantity_discount_tiers(int units, decimal expectedRate)
    {
        Assert.Equal(expectedRate, PortalPlanPricingPolicy.DiscountRateFor(units));
    }

    [Fact]
    public void Calculates_net_monthly_price_and_keeps_tax_exclusive()
    {
        var price = new PortalPlanPrice("br", "brl", "basic", 145m, 2.90m, "2026-12-v1");

        var quote = _policy.Calculate(price, 100);

        Assert.Equal(145m, quote.MonthlyMinimum);
        Assert.Equal(290m, quote.MonthlyUnitSubtotal);
        Assert.Equal(0.05m, quote.DiscountRate);
        Assert.Equal(21.75m, quote.DiscountAmount);
        Assert.Equal(413.25m, quote.NetSubtotal);
        Assert.True(quote.TaxExclusive);
        Assert.Equal("BR", quote.CountryCode);
        Assert.Equal("BRL", quote.CurrencyCode);
    }

    [Fact]
    public void Requires_individually_approved_quote_above_5000_units()
    {
        var quote = _policy.Calculate(
            new PortalPlanPrice("us", "usd", "pro", 10m, 1m, "2026-12-v1"),
            5001);

        Assert.Equal(0m, quote.DiscountRate);
        Assert.Equal(5011m, quote.NetSubtotal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Rejects_non_positive_unit_count(int units)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.Calculate(
            new PortalPlanPrice("br", "brl", "basic", 145m, 2.90m, "2026-12-v1"),
            units));
    }
}
