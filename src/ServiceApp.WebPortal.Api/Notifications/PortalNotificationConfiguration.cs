namespace ServiceApp.WebPortal.Api.Notifications;

public static class PortalNotificationConfiguration
{
    /// <summary>
    /// Enforces the Portal's fixed channel routing. Provider credentials are
    /// required only when delivery is explicitly enabled; the outbox-only
    /// configuration remains safe while no worker is deployed.
    /// </summary>
    public static IReadOnlyList<string> GetMissingOrInvalidConfiguration(IConfiguration configuration)
    {
        var issues = new List<string>();
        var emailProvider = configuration["Notifications:Email:Provider"];
        var smsProvider = configuration["Notifications:Sms:Provider"];

        if (!string.Equals(emailProvider, "Exchange", StringComparison.Ordinal))
            issues.Add("Notifications:Email:Provider must be Exchange");
        if (!string.Equals(smsProvider, "Twilio", StringComparison.Ordinal))
            issues.Add("Notifications:Sms:Provider must be Twilio");

        var deliveryEnabled = configuration.GetValue<bool>("Notifications:DeliveryEnabled");
        if (!deliveryEnabled)
            return issues;

        Require(configuration, "TWILIO_ACCOUNT_SID", issues);
        Require(configuration, "TWILIO_AUTH_TOKEN", issues);
        if (string.IsNullOrWhiteSpace(configuration["TWILIO_FROM_NUMBER"]) &&
            string.IsNullOrWhiteSpace(configuration["TWILIO_MESSAGING_SERVICE_SID"]))
            issues.Add("TWILIO_FROM_NUMBER or TWILIO_MESSAGING_SERVICE_SID");

        Require(configuration, "EXCHANGE_ENDPOINT", issues);
        Require(configuration, "EXCHANGE_SENDER_ADDRESS", issues);
        Require(configuration, "EXCHANGE_AUTH_SECRET", issues);

        return issues;
    }

    private static void Require(IConfiguration configuration, string key, ICollection<string> issues)
    {
        if (string.IsNullOrWhiteSpace(configuration[key]))
            issues.Add(key);
    }
}
