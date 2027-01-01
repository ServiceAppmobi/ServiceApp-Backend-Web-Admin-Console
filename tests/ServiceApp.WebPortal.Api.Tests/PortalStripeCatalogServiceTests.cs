using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalStripeCatalogServiceTests
{
    [Fact]
    public async Task Reads_only_active_monthly_portal_prices_and_returns_country_flags()
    {
        var service = CreateService(new StripeStubHandler("acct_1Kr8f3FIDTk8pH4C"));

        var catalog = await service.GetCatalogAsync();

        Assert.Equal(2, catalog.Count);
        var brazil = Assert.Single(catalog, x => x.CountryCode == "BR" && x.PackageCode == "basic");
        Assert.Equal("🇧🇷", brazil.CountryFlag);
        Assert.Equal("BRL", brazil.CurrencyCode);
        Assert.Equal(14500, brazil.MinimumAmountMinor);
        Assert.Equal(290, brazil.UnitAmountMinor);
        Assert.Equal("unspecified", brazil.TaxBehavior);

        var usa = Assert.Single(catalog, x => x.CountryCode == "US" && x.PackageCode == "basic");
        Assert.Equal("🇺🇸", usa.CountryFlag);
        Assert.Null(usa.MinimumPriceId);
        Assert.Equal(79, usa.UnitAmountMinor);
        Assert.Equal("exclusive", usa.TaxBehavior);
    }

    [Fact]
    public async Task Calculates_quote_from_real_price_objects_and_approved_quantity_discount()
    {
        var service = CreateService(new StripeStubHandler("acct_1Kr8f3FIDTk8pH4C"));

        var quote = await service.QuoteAsync(new PortalStripeQuoteRequest("BR", "basic", 100));

        Assert.Equal("BRL", quote.CurrencyCode);
        Assert.Equal("🇧🇷", quote.CountryFlag);
        Assert.Equal(43_500, quote.GrossAmountMinor);
        Assert.Equal(0.05m, quote.DiscountRate);
        Assert.Equal(2_175, quote.DiscountAmountMinor);
        Assert.Equal(41_325, quote.NetAmountMinor);
        Assert.Equal("unspecified", quote.TaxBehavior);
    }

    [Fact]
    public async Task Builds_country_filtered_website_catalog_with_local_overage_and_prepaid_bundle_prices()
    {
        var service = CreateService(new StripeStubHandler("acct_1Kr8f3FIDTk8pH4C"));

        var catalog = await service.GetWebsiteCatalogAsync("BR");

        Assert.Equal("stripe_live", catalog.Source);
        Assert.Equal(2, catalog.Prices.Count);
        Assert.Equal("BR", catalog.CountryCode);
        Assert.Equal("BRL", catalog.Currency);
        Assert.True(catalog.PricingAvailable);
        Assert.True(catalog.SubscriptionPricingAvailable);
        Assert.Single(catalog.Plans);
        Assert.Equal(2.90m, catalog.Plans[0].PricePerUnitBrl);
        Assert.Equal(145m, catalog.Plans[0].MinimumMonthlyBrl);
        Assert.Equal(0.19m, catalog.ChannelRates.Sms!.OverageRateBrl);
        var bundle = Assert.Single(catalog.ChannelBundles);
        Assert.Equal("sms", bundle.Channel);
        Assert.Equal(200, bundle.PackageSize);
        Assert.Equal(6.16m, bundle.PriceAmount);
    }

    [Fact]
    public async Task Refuses_a_stripe_key_for_any_account_other_than_hexagon_dsd()
    {
        var service = CreateService(new StripeStubHandler("acct_wrong"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetCatalogAsync());

        Assert.Contains("approved Hexagon DSD account", error.Message);
    }

    private static PortalStripeCatalogService CreateService(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.stripe.com/") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Stripe:SecretKey"] = "sk_live_test_only"
            })
            .Build();
        return new PortalStripeCatalogService(client, config);
    }

    private sealed class StripeStubHandler(string accountId) : HttpMessageHandler
    {
        private const string PricesJson = """
        {
          "has_more": false,
          "data": [
            {
              "id": "price_br_min", "active": true, "lookup_key": "serviceapp_plan_basic_brl_minimum",
              "unit_amount": 14500, "currency": "brl", "tax_behavior": "unspecified",
              "recurring": { "interval": "month" },
              "product": { "id": "prod_br", "metadata": {
                "product_family": "portal_manager_subscription", "country_code": "BR",
                "country_name": "Brazil", "country_flag": "🇧🇷", "currency": "brl", "plan": "basic"
              }}
            },
            {
              "id": "price_br_unit", "active": true, "lookup_key": "serviceapp_plan_basic_brl_per_unit",
              "unit_amount": 290, "currency": "brl", "tax_behavior": "unspecified",
              "recurring": { "interval": "month" },
              "product": { "id": "prod_br", "metadata": {
                "product_family": "portal_manager_subscription", "country_code": "BR",
                "country_name": "Brazil", "country_flag": "🇧🇷", "currency": "brl", "plan": "basic"
              }}
            },
            {
              "id": "price_us_basic", "active": true, "lookup_key": "portal_manager_us_basic_per_unit_monthly_v1",
              "unit_amount": 79, "currency": "usd", "tax_behavior": "exclusive",
              "recurring": { "interval": "month" },
              "product": { "id": "prod_us", "metadata": {
                "product_family": "portal_manager_subscription", "country_code": "US",
                "country_name": "United States", "country_flag": "🇺🇸", "currency": "usd", "plan": "basic"
              }}
            },
            {
              "id": "price_br_sms_overage", "active": true, "lookup_key": "br_sms_overage",
              "unit_amount_decimal": "19.0000", "currency": "brl",
              "metadata": { "billing_basis": "overage_per_unit", "country_code": "BR", "currency": "BRL", "product_family": "portal_manager_sms" },
              "product": { "id": "prod_br_sms", "name": "Brazil SMS overage", "metadata": {
                "product_family": "portal_manager_sms", "country_code": "BR", "country_name": "Brazil",
                "country_flag": "🇧🇷", "currency": "BRL", "package_size": "200"
              }}
            },
            {
              "id": "price_br_sms_bundle", "active": true, "lookup_key": "br_sms_200_monthly",
              "unit_amount": 616, "currency": "brl", "recurring": { "interval": "month" },
              "metadata": { "billing_basis": "prepaid_monthly_bundle", "country_code": "BR", "package_size": "200" },
              "product": { "id": "prod_br_sms", "name": "Brazil SMS 200", "metadata": {
                "product_family": "portal_manager_sms", "country_code": "BR", "country_name": "Brazil",
                "country_flag": "🇧🇷", "currency": "BRL", "package_size": "200"
              }}
            },
            {
              "id": "price_one_time", "active": true, "lookup_key": "not_portal",
              "unit_amount": 500, "currency": "usd", "product": "prod_other"
            }
          ]
        }
        """;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri!.AbsolutePath == "/v1/account"
                ? $$"""{"id":"{{accountId}}"}"""
                : PricesJson;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
