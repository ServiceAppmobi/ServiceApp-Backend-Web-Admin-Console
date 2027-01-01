using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Pricing;
using System.Security.Claims;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalPricingPolicyTests
{
    [Fact]
    public void Tenant_country_takes_precedence_over_manual_cookie_and_geoip()
    {
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("community_country", "BR")], "verified-test"));
        context.Request.Headers["CloudFront-Viewer-Country"] = "US";
        context.Request.Headers["Cookie"] = "serviceapp_country=MX";

        var result = new PortalCountryResolver(Config()).Resolve(context);

        Assert.Equal("BR", result.CountryCode);
        Assert.Equal("BRL", result.CurrencyCode);
        Assert.Equal("tenant", result.Source);
    }

    [Fact]
    public void Manual_country_selection_takes_precedence_over_geoip()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["CloudFront-Viewer-Country"] = "US";
        context.Request.Headers["Cookie"] = "serviceapp_country=MX";

        var result = new PortalCountryResolver(Config()).Resolve(context);

        Assert.Equal("MX", result.CountryCode);
        Assert.Equal("MXN", result.CurrencyCode);
        Assert.Equal("manual", result.Source);
    }

    [Fact]
    public void Cloudfront_country_is_used_when_no_tenant_or_manual_selection_exists()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["CloudFront-Viewer-Country"] = "ES";

        var result = new PortalCountryResolver(Config()).Resolve(context);

        Assert.Equal("ES", result.CountryCode);
        Assert.Equal("EUR", result.CurrencyCode);
        Assert.Equal("geoip", result.Source);
    }

    [Fact]
    public void Invalid_geoip_value_falls_back_to_configured_default()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["CloudFront-Viewer-Country"] = "unknown";

        var result = new PortalCountryResolver(Config()).Resolve(context);

        Assert.Equal("IE", result.CountryCode);
        Assert.Equal("EUR", result.CurrencyCode);
        Assert.Equal("default", result.Source);
    }

    [Fact]
    public void Explicit_country_selection_returns_the_selected_local_currency()
    {
        var resolver = new PortalCountryResolver(Config());

        var result = resolver.ResolveSelectedCountry("ES");

        Assert.Equal("ES", result.CountryCode);
        Assert.Equal("EUR", result.CurrencyCode);
        Assert.Equal("manual", result.Source);
    }

    [Fact]
    public void Cost_price_meets_at_least_fifty_percent_margin_and_rounds_up()
    {
        var policy = new PortalCostPricingPolicy();
        var result = policy.Calculate("EUR",
        [
            new ProviderCostComponent("twilio_sms", 0.031m, "EUR"),
            new ProviderCostComponent("carrier", 0.009m, "EUR"),
            new ProviderCostComponent("number_allocation", 0.010m, "EUR")
        ], 0.60m);

        Assert.Equal(0.050m, result.TotalCost);
        Assert.Equal(0.13m, result.SellingPrice);
        Assert.True(result.ActualGrossMargin >= 0.50m);
    }

    [Fact]
    public void Rejects_margin_below_fifty_percent()
    {
        var policy = new PortalCostPricingPolicy();
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.Calculate("EUR",
            [new ProviderCostComponent("provider", 1m, "EUR")], 0.49m));
    }

    [Fact]
    public void Rejects_missing_cost_and_currency_mismatch()
    {
        var policy = new PortalCostPricingPolicy();
        Assert.Throws<ArgumentException>(() => policy.Calculate("EUR", [], 0.50m));
        Assert.Throws<ArgumentException>(() => policy.Calculate("EUR",
            [new ProviderCostComponent("twilio", 1m, "USD")], 0.50m));
    }

    private static IConfiguration Config() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Pricing:DefaultCountry"] = "IE" })
        .Build();
}
