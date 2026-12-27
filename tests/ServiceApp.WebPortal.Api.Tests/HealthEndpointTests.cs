using Microsoft.AspNetCore.Mvc.Testing;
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
    public async Task Ready_endpoint_returns_success()
    {
        using var response = await _client.GetAsync("/health/ready");

        response.EnsureSuccessStatusCode();
    }
}