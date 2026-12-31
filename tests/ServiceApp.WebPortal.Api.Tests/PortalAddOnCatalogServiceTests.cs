using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalAddOnCatalogServiceTests
{
    [Fact]
    public async Task Maps_legacy_Hexagon_BRL_message_products_to_Brazil_only()
    {
        var service = CreateService();

        var prices = await service.GetPricesAsync("BR", "BRL");

        Assert.Contains(prices, x => x.ServiceCode == "sms" &&
            x.BillingModel == "prepaid_monthly_bundle" && x.BundleQuantity == 200);
        Assert.Contains(prices, x => x.ServiceCode == "sms" &&
            x.BillingModel == "per_unit_overage");
        Assert.Contains(prices, x => x.ServiceCode == "whatsapp" &&
            x.BillingModel == "prepaid_monthly_bundle" && x.BundleQuantity == 500);
        Assert.All(prices, x => Assert.Equal("BR", x.CountryCode));
        Assert.All(prices, x => Assert.Equal("BRL", x.CurrencyCode));
        Assert.All(prices, x => Assert.False(x.MarginApproved));
    }

    [Fact]
    public async Task Does_not_reuse_BRL_prices_for_other_countries()
    {
        var service = CreateService();

        var prices = await service.GetPricesAsync("SG", "SGD");

        Assert.Empty(prices);
    }

    private static PortalAddOnCatalogService CreateService()
    {
        var client = new HttpClient(new StripeStubHandler())
        {
            BaseAddress = new Uri("https://api.stripe.com/")
        };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Stripe:SecretKey"] = "sk_live_test_only"
            })
            .Build();
        return new PortalAddOnCatalogService(client, config);
    }

    private sealed class StripeStubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri!.AbsolutePath == "/v1/account"
                ? """{"id":"acct_1Kr8f3FIDTk8pH4C"}"""
                : """
                {
                  "has_more": false,
                  "data": [
                    {
                      "id":"price_sms_200","active":true,"currency":"brl","unit_amount":3500,
                      "recurring":{"interval":"month"},
                      "product":{"id":"prod_sms_200","active":true,"metadata":{"profile":"Hexagon","serviceapp_sku":"serviceapp_comm_sms_200"}}
                    },
                    {
                      "id":"price_sms_overage","active":true,"currency":"brl","unit_amount":19,
                      "product":{"id":"prod_sms_overage","active":true,"metadata":{"profile":"Hexagon","serviceapp_sku":"serviceapp_overage_sms_brl"}}
                    },
                    {
                      "id":"price_wa_500","active":true,"currency":"brl","unit_amount":6900,
                      "recurring":{"interval":"month"},
                      "product":{"id":"prod_wa_500","active":true,"metadata":{"profile":"Hexagon","serviceapp_sku":"serviceapp_comm_wa_500"}}
                    }
                  ]
                }
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
