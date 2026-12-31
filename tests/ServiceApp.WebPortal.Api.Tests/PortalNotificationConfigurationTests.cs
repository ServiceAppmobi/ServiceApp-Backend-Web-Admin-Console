using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Notifications;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalNotificationConfigurationTests
{
    [Fact]
    public void FixedExchangeAndTwilioRoutingIsValidWithoutDeliveryCredentialsWhileWorkerIsDisabled()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Notifications:Email:Provider"] = "Exchange",
            ["Notifications:Sms:Provider"] = "Twilio",
            ["Notifications:DeliveryEnabled"] = "false"
        });

        Assert.Empty(PortalNotificationConfiguration.GetMissingOrInvalidConfiguration(configuration));
    }

    [Fact]
    public void RejectsAlternativeOrMissingProviders()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Notifications:Email:Provider"] = "Resend",
            ["Notifications:Sms:Provider"] = "Exchange"
        });

        Assert.Equal(
            new[]
            {
                "Notifications:Email:Provider must be Exchange",
                "Notifications:Sms:Provider must be Twilio"
            },
            PortalNotificationConfiguration.GetMissingOrInvalidConfiguration(configuration));
    }

    [Fact]
    public void RequiresExchangeAndTwilioCredentialsWhenDeliveryIsEnabled()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Notifications:Email:Provider"] = "Exchange",
            ["Notifications:Sms:Provider"] = "Twilio",
            ["Notifications:DeliveryEnabled"] = "true"
        });

        Assert.Equal(
            new[]
            {
                "TWILIO_ACCOUNT_SID",
                "TWILIO_AUTH_TOKEN",
                "TWILIO_FROM_NUMBER or TWILIO_MESSAGING_SERVICE_SID",
                "EXCHANGE_ENDPOINT",
                "EXCHANGE_SENDER_ADDRESS",
                "EXCHANGE_AUTH_SECRET"
            },
            PortalNotificationConfiguration.GetMissingOrInvalidConfiguration(configuration));
    }

    [Fact]
    public void AcceptsEitherTwilioSenderNumberOrMessagingService()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Notifications:Email:Provider"] = "Exchange",
            ["Notifications:Sms:Provider"] = "Twilio",
            ["Notifications:DeliveryEnabled"] = "true",
            ["TWILIO_ACCOUNT_SID"] = "AC-test",
            ["TWILIO_AUTH_TOKEN"] = "test-secret",
            ["TWILIO_MESSAGING_SERVICE_SID"] = "MG-test",
            ["EXCHANGE_ENDPOINT"] = "https://exchange.example.invalid",
            ["EXCHANGE_SENDER_ADDRESS"] = "portal@example.invalid",
            ["EXCHANGE_AUTH_SECRET"] = "test-secret"
        });

        Assert.Empty(PortalNotificationConfiguration.GetMissingOrInvalidConfiguration(configuration));
    }

    private static IConfiguration Build(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
