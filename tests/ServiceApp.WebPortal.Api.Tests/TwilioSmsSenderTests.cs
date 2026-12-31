using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Notifications;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class TwilioSmsSenderTests
{
    [Fact]
    public async Task Sends_form_encoded_message_using_configured_sender_number()
    {
        CapturedRequest? captured = null;
        using var client = new HttpClient(new StubHandler(async (request, _) =>
        {
            captured = await CaptureAsync(request);
            return new HttpResponseMessage(HttpStatusCode.Created);
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_FROM_NUMBER"] = "+441234567890"
        }));

        await sender.SendAsync("+48123456789", "Reservation confirmed", CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Equal("https://api.twilio.com/2010-04-01/Accounts/AC123/Messages.json", captured.Uri);
        Assert.Equal("Basic", captured.AuthorizationScheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("AC123:token-value")), captured.AuthorizationParameter);
        Assert.Contains("To=%2B48123456789", captured.Form);
        Assert.Contains("Body=Reservation+confirmed", captured.Form);
        Assert.Contains("From=%2B441234567890", captured.Form);
    }

    [Fact]
    public async Task Uses_messaging_service_sid_when_configured()
    {
        CapturedRequest? captured = null;
        using var client = new HttpClient(new StubHandler(async (request, _) =>
        {
            captured = await CaptureAsync(request);
            return new HttpResponseMessage(HttpStatusCode.Created);
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_MESSAGING_SERVICE_SID"] = "MG123"
        }));

        await sender.SendAsync("+48123456789", "Hello", CancellationToken.None);

        Assert.Contains("MessagingServiceSid=MG123", captured!.Form);
        Assert.DoesNotContain("From=", captured.Form);
    }

    [Fact]
    public async Task Rejects_invalid_destination_before_network_call()
    {
        var called = false;
        using var client = new HttpClient(new StubHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_FROM_NUMBER"] = "+441234567890"
        }));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sender.SendAsync("48123456789", "Hello", CancellationToken.None));
        Assert.False(called);
    }

    [Fact]
    public async Task Does_not_send_when_twilio_credentials_are_missing()
    {
        var called = false;
        using var client = new HttpClient(new StubHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>()));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("+48123456789", "Hello", CancellationToken.None));
        Assert.False(called);
    }


    [Fact]
    public async Task Reports_provider_http_status_without_exposing_provider_response_body()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("sensitive provider diagnostic")
            })));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_FROM_NUMBER"] = "+441234567890"
        }));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sender.SendAsync("+48123456789", "Hello", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.DoesNotContain("sensitive", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token-value", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rejects_ambiguous_sender_configuration_before_network_call()
    {
        var called = false;
        using var client = new HttpClient(new StubHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_FROM_NUMBER"] = "+441234567890",
            ["TWILIO_MESSAGING_SERVICE_SID"] = "MG123"
        }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("+48123456789", "Hello", CancellationToken.None));
        Assert.False(called);
    }

    private static async Task<CapturedRequest> CaptureAsync(HttpRequestMessage request) =>
        new(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization!.Scheme,
            request.Headers.Authorization.Parameter!, await request.Content!.ReadAsStringAsync());

    private static IConfiguration Configuration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed record CapturedRequest(
        HttpMethod Method, string Uri, string AuthorizationScheme,
        string AuthorizationParameter, string Form);

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
