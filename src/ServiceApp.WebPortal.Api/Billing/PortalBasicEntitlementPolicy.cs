namespace ServiceApp.WebPortal.Api.Billing;

/// <summary>
/// Server-side Basic package feature contract. This is the allow-list for Basic;
/// a UI-hidden feature is not considered authorization.
/// </summary>
public static class PortalBasicEntitlementPolicy
{
    public const long IncludedArchiveBytesPerBillableUnit = 250L * 1024 * 1024;
    public const bool ResidentsAreUnlimited = true;

    private static readonly HashSet<string> IncludedFeatures = new(StringComparer.Ordinal)
    {
        "residents",
        "archive",
        "email_notifications",
        "system_inapp_notifications",
        "community_notices",
        "documents",
        "requests",
        "basic_calendars",
        "basic_reservations"
    };

    private static readonly HashSet<string> ExcludedFeatures = new(StringComparer.Ordinal)
    {
        "finance",
        "arrears",
        "payment_reminders",
        "advanced_reservations",
        "reservation_fees",
        "suppliers",
        "maintenance",
        "parcels",
        "visitors",
        "qr_access",
        "ai_allowance",
        "portfolio_dashboard",
        "advanced_roles",
        "advanced_audit",
        "analytics",
        "public_api"
    };

    public static bool Includes(string featureCode)
    {
        if (string.IsNullOrWhiteSpace(featureCode))
            return false;

        return IncludedFeatures.Contains(featureCode.Trim().ToLowerInvariant());
    }

    public static bool ExplicitlyExcludes(string featureCode)
    {
        if (string.IsNullOrWhiteSpace(featureCode))
            return false;

        return ExcludedFeatures.Contains(featureCode.Trim().ToLowerInvariant());
    }

    public static IReadOnlyCollection<string> GetIncludedFeatures() =>
        IncludedFeatures.Order(StringComparer.Ordinal).ToArray();

    public static IReadOnlyCollection<string> GetExcludedFeatures() =>
        ExcludedFeatures.Order(StringComparer.Ordinal).ToArray();
}
