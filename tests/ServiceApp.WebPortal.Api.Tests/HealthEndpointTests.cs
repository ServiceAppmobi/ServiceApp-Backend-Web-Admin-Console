using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class HealthEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public HealthEndpointTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://serviceapp.mobi")
        });
    }

    [Fact]
    public async Task Live_endpoint_returns_service_identity()
    {
        using var response = await _client.GetAsync("/health/live");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("serviceapp-website-portal-api", body);
        Assert.Contains("live", body);
    }

    [Fact]
    public async Task Ready_endpoint_fails_closed_when_required_integrations_are_not_configured()
    {
        using var response = await _client.GetAsync("/health/ready");

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("CRM_CONNECTION_STRING", body);
        Assert.Contains("PORTAL_DATABASE_CONNECTION_STRING", body);
        Assert.DoesNotContain("secret-value", body);
    }

    [Fact]
    public async Task Ready_endpoint_fails_closed_when_notification_delivery_is_enabled_without_provider_secrets()
    {
        var configuredFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Cognito:Region"] = "eu-west-2",
                    ["Authentication:Cognito:UserPoolId"] = "eu-west-2_portalpool",
                    ["Authentication:Cognito:AppClientId"] = "portal-app-client",
                    ["CRM_CONNECTION_STRING"] = "AuthType=ClientSecret;Url=https://example.crm.dynamics.com;ClientId=app;ClientSecret=secret-value",
                    ["PORTAL_DATABASE_CONNECTION_STRING"] = "Host=localhost;Database=portal;Username=portal;Password=secret-value",
                    ["STRIPE_SECRET_KEY"] = "secret-value",
                    ["Notifications:DeliveryEnabled"] = "true"
                })));

        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://serviceapp.mobi")
        });
        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("TWILIO_ACCOUNT_SID", body);
        Assert.Contains("EXCHANGE_ENDPOINT", body);
        Assert.DoesNotContain("secret-value", body);
    }

    [Fact]
    public async Task Ready_endpoint_succeeds_when_required_integration_configuration_is_present()
    {
        var configuredFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Cognito:Region"] = "eu-west-2",
                    ["Authentication:Cognito:UserPoolId"] = "eu-west-2_portalpool",
                    ["Authentication:Cognito:AppClientId"] = "portal-app-client",
                    ["CRM_CONNECTION_STRING"] = "AuthType=ClientSecret;Url=https://example.crm.dynamics.com;ClientId=app;ClientSecret=secret-value",
                    ["PORTAL_DATABASE_CONNECTION_STRING"] = "Host=localhost;Database=portal;Username=portal;Password=secret-value",
                    ["STRIPE_SECRET_KEY"] = "secret-value"
                })));

        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://serviceapp.mobi")
        });
        using var response = await client.GetAsync("/health/ready");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ready", body);
        Assert.DoesNotContain("secret-value", body);
    }
}