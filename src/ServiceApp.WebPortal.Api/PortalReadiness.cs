using ServiceApp.WebPortal.Api.Notifications;

namespace ServiceApp.WebPortal.Api;

public static class PortalReadiness
{
    /// <summary>
    /// Reports missing configuration keys only; secret values are never
    /// returned. This is a startup/configuration gate, not a live dependency
    /// probe. CRM, PostgreSQL and Stripe connectivity are checked by their
    /// respective request paths before protected operations proceed.
    /// </summary>
    public static IReadOnlyList<string> GetMissingConfiguration(IConfiguration configuration)
    {
        var missing = new List<string>();

        var region = configuration["Authentication:Cognito:Region"] ?? "eu-west-2";
        var userPoolId = configuration["Authentication:Cognito:UserPoolId"];
        var appClientId = configuration["Authentication:Cognito:AppClientId"];

        if (string.IsNullOrWhiteSpace(userPoolId) ||
            !userPoolId.StartsWith(region + "_", StringComparison.Ordinal))
            missing.Add("Authentication:Cognito:UserPoolId (must match configured region)");

        if (string.IsNullOrWhiteSpace(appClientId))
            missing.Add("Authentication:Cognito:AppClientId");

        if (string.IsNullOrWhiteSpace(
            configuration.GetConnectionString("MicrosoftDynamicsCRM") ??
            configuration["MicrosoftDynamicsCRM"] ??
            configuration["CRM_CONNECTION_STRING"]))
            missing.Add("CRM_CONNECTION_STRING");

        if (string.IsNullOrWhiteSpace(
            configuration.GetConnectionString("PortalDatabase") ??
            configuration["PORTAL_DATABASE_CONNECTION_STRING"]))
            missing.Add("PORTAL_DATABASE_CONNECTION_STRING");

        if (string.IsNullOrWhiteSpace(
            configuration["Stripe:SecretKey"] ??
            configuration["STRIPE_SECRET_KEY"]))
            missing.Add("STRIPE_SECRET_KEY");

        missing.AddRange(PortalNotificationConfiguration.GetMissingOrInvalidConfiguration(configuration));

        return missing;
    }
}
