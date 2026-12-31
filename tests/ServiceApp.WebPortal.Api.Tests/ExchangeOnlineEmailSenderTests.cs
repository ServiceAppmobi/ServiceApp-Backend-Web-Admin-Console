using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Notifications;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ExchangeOnlineEmailSenderTests
{
    [Fact]
    public async Task Acquires_app_token_and_sends_mail_through_configured_exchange_online_mailbox()
    {
        var requests = new List<CapturedRequest>();
        using var client = new HttpClient(new StubHandler(async (request, _) =>
        {
            requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.Scheme,
                await request.Content!.ReadAsStringAsync()));
            return requests.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("{\"access_token\":\"test-access-token\",\"token_type\":\"Bearer\"}") }
                : new HttpResponseMessage(HttpStatusCode.Accepted);
        }));
        var sender = new ExchangeOnlineEmailSender(client, Configuration());

        await sender.SendAsync("resident@example.com", "Reservation confirmed", "Your reservation is confirmed.", CancellationToken.None);

        Assert.Equal(2, requests.Count);
        Assert.Equal(HttpMethod.Post, requests[0].Method);
        Assert.Equal("https://login.microsoftonline.com/tenant-guid/oauth2/v2.0/token", requests[0].Uri);
        Assert.Contains("grant_type=client_credentials", requests[0].Body);
        Assert.Contains("scope=https%3A%2F%2Fgraph.microsoft.com%2F.default", requests[0].Body);

        Assert.Equal(HttpMethod.Post, requests[1].Method);
        Assert.Equal("https://graph.microsoft.com/v1.0/users/portal%40example.com/sendMail", requests[1].Uri);
        Assert.Equal("Bearer", requests[1].AuthorizationScheme);
        using var payload = JsonDocument.Parse(requests[1].Body);
        var message = payload.RootElement.GetProperty("message");
        Assert.Equal("Reservation confirmed", message.GetProperty("subject").GetString());
        Assert.Equal("Text", message.GetProperty("body").GetProperty("contentType").GetString());
        Assert.Equal("Your reservation is confirmed.", message.GetProperty("body").GetProperty("content").GetString());
        Assert.Equal("resident@example.com", message.GetProperty("toRecipients")[0].GetProperty("emailAddress").GetProperty("address").GetString());
        Assert.True(payload.RootElement.GetProperty("saveToSentItems").GetBoolean());
    }

    [Fact]
    public async Task Does_not_call_identity_or_graph_when_configuration_is_missing()
    {
        var called = false;
        using var client = new HttpClient(new StubHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }));
        var sender = new ExchangeOnlineEmailSender(client,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("resident@example.com", "Subject", "Body", CancellationToken.None));

        Assert.False(called);
    }

    [Fact]
    public async Task Does_not_call_provider_for_invalid_recipient()
    {
        var called = false;
        using var client = new HttpClient(new StubHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }));
        var sender = new ExchangeOnlineEmailSender(client, Configuration());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sender.SendAsync("resident@example.com\r\nBcc:attacker@example.com", "Subject", "Body", CancellationToken.None));

        Assert.False(called);
    }

    [Fact]
    public async Task Does_not_expose_identity_provider_response_body()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("sensitive identity diagnostic")
            })));
        var sender = new ExchangeOnlineEmailSender(client, Configuration());

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sender.SendAsync("resident@example.com", "Subject", "Body", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.DoesNotContain("sensitive", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EXCHANGE_TENANT_ID"] = "tenant-guid",
            ["EXCHANGE_CLIENT_ID"] = "application-guid",
            ["EXCHANGE_CLIENT_SECRET"] = "not-a-real-secret",
            ["EXCHANGE_SENDER_UPN"] = "portal@example.com"
        }).Build();

    private sealed record CapturedRequest(HttpMethod Method, string Uri, string? AuthorizationScheme, string Body);

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
