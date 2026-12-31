using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalAddOnUsagePolicyTests
{
    private readonly PortalAddOnUsagePolicy _policy = new();

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(200, 150, 150, 0)]
    [InlineData(200, 200, 200, 0)]
    [InlineData(200, 235, 200, 35)]
    [InlineData(1000, 1200, 1000, 200)]
    public void Separates_prepaid_bundle_consumption_from_overage(
        int bundle, int consumed, int included, int overage)
    {
        var result = _policy.CalculateBundleUsage(bundle, consumed);
        Assert.Equal(bundle, result.BundleQuantity);
        Assert.Equal(included, result.IncludedConsumedQuantity);
        Assert.Equal(overage, result.OverageQuantity);
        Assert.Equal(Math.Max(0, bundle - consumed), result.RemainingQuantity);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(999999999, 0)]
    [InlineData(1000000000, 0)]
    [InlineData(1000000001, 1)]
    [InlineData(2000000000, 1)]
    [InlineData(2000000001, 2)]
    [InlineData(3500000000, 3)]
    public void Includes_one_decimal_gigabyte_per_community_then_charges_each_started_extra_gb(
        long usedBytes, long expectedExtraGb)
    {
        var result = _policy.CalculateStorage(usedBytes);
        Assert.Equal(PortalAddOnUsagePolicy.IncludedStorageBytesPerCommunity, result.IncludedBytes);
        Assert.Equal(expectedExtraGb, result.BillableExtraGigabytes);
        Assert.Equal(expectedExtraGb, result.BillableMonthlyQuantity);
    }

    [Fact]
    public void Rejects_negative_quantities()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.CalculateBundleUsage(100, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.CalculateStorage(-1));
    }
}

public sealed class PortalServiceAvailabilityPolicyTests
{
    private readonly PortalServiceAvailabilityPolicy _policy = new();

    [Fact]
    public void Fails_closed_when_country_has_no_local_prices()
    {
        var result = _policy.Evaluate("SG", "SGD", []);
        Assert.Equal(4, result.Count);
        Assert.All(result, item => Assert.False(item.Available));
        Assert.All(result, item => Assert.Equal("missing_local_price", item.AvailabilityCode));
    }

    [Fact]
    public void Does_not_enable_service_without_margin_approval()
    {
        var prices = CompletePrices("BR", "BRL", marginApproved: false);
        var result = _policy.Evaluate("BR", "BRL", prices);
        Assert.All(result.Where(x => x.ServiceCode is "sms" or "whatsapp" or "inapp"),
            item => Assert.False(item.Available));
    }

    [Fact]
    public void Enables_message_service_only_with_approved_bundle_and_overage_prices()
    {
        var prices = new[]
        {
            Price("sms", "BR", "BRL", "prepaid_monthly_bundle", "segment", true, 200),
            Price("sms", "BR", "BRL", "per_unit_overage", "segment", true),
            Price("whatsapp", "BR", "BRL", "prepaid_monthly_bundle", "message", true, 500)
        };

        var result = _policy.Evaluate("BR", "BRL", prices);
        Assert.True(Assert.Single(result, x => x.ServiceCode == "sms").Available);
        Assert.False(Assert.Single(result, x => x.ServiceCode == "whatsapp").Available);
    }

    private static IReadOnlyList<PortalAddOnPrice> CompletePrices(
        string country, string currency, bool marginApproved) =>
    [
        Price("sms", country, currency, "prepaid_monthly_bundle", "segment", marginApproved, 200),
        Price("sms", country, currency, "per_unit_overage", "segment", marginApproved),
        Price("whatsapp", country, currency, "prepaid_monthly_bundle", "message", marginApproved, 500),
        Price("whatsapp", country, currency, "per_unit_overage", "message", marginApproved),
        Price("inapp", country, currency, "prepaid_monthly_bundle", "delivered_notification", marginApproved, 500),
        Price("inapp", country, currency, "per_unit_overage", "delivered_notification", marginApproved),
        Price("storage", country, currency, "monthly_per_unit", "GB", marginApproved)
    ];

    private static PortalAddOnPrice Price(
        string service, string country, string currency, string model,
        string unit, bool approved, int? bundle = null) =>
        new(service, country, currency, "prod_test", "price_test", 100,
            model, unit, bundle, model.Contains("monthly") ? "month" : "one_time",
            approved, null);
}
