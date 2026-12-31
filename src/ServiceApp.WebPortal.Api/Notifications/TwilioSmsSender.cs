using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace ServiceApp.WebPortal.Api.Notifications;

/// <summary>
/// Sends SMS through the Twilio Messages REST API. Credentials are read only
/// from runtime configuration; request/response bodies and secrets are never logged.
/// </summary>
public sealed class TwilioSmsSender(HttpClient httpClient, IConfiguration configuration)
{
    public async Task SendAsync(string destinationE164, string message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(destinationE164) ||
            !System.Text.RegularExpressions.Regex.IsMatch(destinationE164, @"^\+[1-9][0-9]{7,14}$"))
            throw new ArgumentException("The SMS destination must be an E.164 phone number.", nameof(destinationE164));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("An SMS message is required.", nameof(message));

        var accountSid = configuration["TWILIO_ACCOUNT_SID"];
        var authToken = configuration["TWILIO_AUTH_TOKEN"];
        var fromNumber = configuration["TWILIO_FROM_NUMBER"];
        var messagingServiceSid = configuration["TWILIO_MESSAGING_SERVICE_SID"];

        if (string.IsNullOrWhiteSpace(accountSid) || string.IsNullOrWhiteSpace(authToken))
            throw new InvalidOperationException("Twilio account credentials are not configured.");
        if (string.IsNullOrWhiteSpace(fromNumber) == string.IsNullOrWhiteSpace(messagingServiceSid))
            throw new InvalidOperationException("Configure exactly one Twilio sender number or Messaging Service SID.");

        var endpoint = new Uri($"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(accountSid)}/Messages.json");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{accountSid}:{authToken}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        var fields = new List<KeyValuePair<string, string>>
        {
            new("To", destinationE164),
            new("Body", message)
        };
        fields.Add(string.IsNullOrWhiteSpace(messagingServiceSid)
            ? new("From", fromNumber!)
            : new("MessagingServiceSid", messagingServiceSid!));
        request.Content = new FormUrlEncodedContent(fields);

        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Twilio SMS delivery failed with HTTP {(int)response.StatusCode}.",
                null,
                response.StatusCode);
    }
}
