using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalPlanPricingPolicyTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(51)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(250)]
    [InlineData(251)]
    [InlineData(500)]
    [InlineData(501)]
    [InlineData(1000)]
    [InlineData(1001)]
    [InlineData(2500)]
    [InlineData(2501)]
    [InlineData(5000)]
    [InlineData(5001)]
    public void Does_not_apply_unapproved_quantity_discount_tiers(int units)
    {
        Assert.Equal(0m, PortalPlanPricingPolicy.DiscountRateFor(units));
    }

    [Fact]
    public void Calculates_full_monthly_price_without_unapproved_discount_and_keeps_tax_exclusive()
    {
        var price = new PortalPlanPrice("br", "brl", "basic", 145m, 2.90m, "2026-12-v1");

        var quote = _policy.Calculate(price, 100);

        Assert.Equal(145m, quote.MonthlyMinimum);
        Assert.Equal(290m, quote.MonthlyUnitSubtotal);
        Assert.Equal(0m, quote.DiscountRate);
        Assert.Equal(0m, quote.DiscountAmount);
        Assert.Equal(435m, quote.NetSubtotal);
        Assert.True(quote.TaxExclusive);
        Assert.Equal("BR", quote.CountryCode);
        Assert.Equal("BRL", quote.CurrencyCode);
    }

    [Fact]
    public void Keeps_full_price_above_5000_units_until_a_quote_is_approved()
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

    private readonly PortalPlanPricingPolicy _policy = new();
}
