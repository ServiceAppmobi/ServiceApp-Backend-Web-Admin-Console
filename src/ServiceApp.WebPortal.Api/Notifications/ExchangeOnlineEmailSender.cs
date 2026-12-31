using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Notifications;

/// <summary>
/// Sends mail through Microsoft Graph using the Microsoft 365 Exchange Online
/// mailbox configured for this Portal. Uses app-only OAuth; no Basic Auth.
/// </summary>
public sealed class ExchangeOnlineEmailSender(HttpClient httpClient, IConfiguration configuration)
{
    public async Task SendAsync(string recipientEmail, string subject, string textBody, CancellationToken ct)
    {
        ValidateEmail(recipientEmail, nameof(recipientEmail));
        if (string.IsNullOrWhiteSpace(subject) || subject.Contains('\r') || subject.Contains('\n'))
            throw new ArgumentException("A single-line email subject is required.", nameof(subject));
        if (string.IsNullOrWhiteSpace(textBody))
            throw new ArgumentException("An email body is required.", nameof(textBody));

        var tenantId = Required("EXCHANGE_TENANT_ID");
        var clientId = Required("EXCHANGE_CLIENT_ID");
        var clientSecret = Required("EXCHANGE_CLIENT_SECRET");
        var sender = Required("EXCHANGE_SENDER_UPN");
        ValidateEmail(sender, "EXCHANGE_SENDER_UPN");

        var tokenEndpoint = new Uri($"https://login.microsoftonline.com/{Uri.EscapeDataString(tenantId)}/oauth2/v2.0/token");
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("client_secret", clientSecret),
                new KeyValuePair<string, string>("scope", "https://graph.microsoft.com/.default"),
                new KeyValuePair<string, string>("grant_type", "client_credentials")
            })
        };

        using var tokenResponse = await httpClient.SendAsync(tokenRequest, ct);
        if (!tokenResponse.IsSuccessStatusCode)
            throw ProviderError("Microsoft identity token request", tokenResponse.StatusCode);

        using var tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct));
        if (!tokenJson.RootElement.TryGetProperty("access_token", out var accessTokenElement) ||
            string.IsNullOrWhiteSpace(accessTokenElement.GetString()))
            throw new HttpRequestException("Microsoft identity did not return an access token.");

        var accessToken = accessTokenElement.GetString()!;
        var endpoint = new Uri($"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(sender)}/sendMail");
        using var mailRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
        mailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        mailRequest.Content = new StringContent(JsonSerializer.Serialize(new
        {
            message = new
            {
                subject,
                body = new { contentType = "Text", content = textBody },
                toRecipients = new[]
                {
                    new { emailAddress = new { address = recipientEmail } }
                }
            },
            saveToSentItems = true
        }), Encoding.UTF8, "application/json");

        using var mailResponse = await httpClient.SendAsync(mailRequest, ct);
        if (!mailResponse.IsSuccessStatusCode)
            throw ProviderError("Exchange Online email delivery", mailResponse.StatusCode);
    }

    private string Required(string key)
    {
        var value = configuration[key];
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Exchange Online setting {key} is not configured.");
    }

    private static void ValidateEmail(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254 ||
            value.Contains('\r') || value.Contains('\n') ||
            !System.Net.Mail.MailAddress.TryCreate(value, out var parsed) ||
            !string.Equals(parsed.Address, value, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A valid email address is required.", parameterName);
    }

    private static HttpRequestException ProviderError(string operation, HttpStatusCode statusCode) =>
        new($"{operation} failed with HTTP {(int)statusCode}.", null, statusCode);
}
