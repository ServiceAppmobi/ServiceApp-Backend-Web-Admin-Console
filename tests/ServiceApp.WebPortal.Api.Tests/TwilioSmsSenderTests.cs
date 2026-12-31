using System.Net;
using System.Net.Http.Headers;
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
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((request, _) =>
        {
            captured = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        });
        using var client = new HttpClient(handler);
        var config = Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_FROM_NUMBER"] = "+441234567890"
        });
        var sender = new TwilioSmsSender(client, config);

        await sender.SendAsync("+48123456789", "Reservation confirmed", CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Equal("https://api.twilio.com/2010-04-01/Accounts/AC123/Messages.json", captured.RequestUri!.ToString());
        Assert.Equal("Basic", captured.Headers.Authorization!.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("AC123:token-value")), captured.Headers.Authorization.Parameter);
        var form = await captured.Content!.ReadAsStringAsync();
        Assert.Contains("To=%2B48123456789", form);
        Assert.Contains("Body=Reservation+confirmed", form);
        Assert.Contains("From=%2B441234567890", form);
    }

    [Fact]
    public async Task Uses_messaging_service_sid_when_configured()
    {
        HttpRequestMessage? captured = null;
        using var client = new HttpClient(new StubHandler((request, _) =>
        {
            captured = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }));
        var sender = new TwilioSmsSender(client, Configuration(new Dictionary<string, string?>
        {
            ["TWILIO_ACCOUNT_SID"] = "AC123",
            ["TWILIO_AUTH_TOKEN"] = "token-value",
            ["TWILIO_MESSAGING_SERVICE_SID"] = "MG123"
        }));

        await sender.SendAsync("+48123456789", "Hello", CancellationToken.None);

        var form = await captured!.Content!.ReadAsStringAsync();
        Assert.Contains("MessagingServiceSid=MG123", form);
        Assert.DoesNotContain("From=", form);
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

    private static IConfiguration Configuration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
