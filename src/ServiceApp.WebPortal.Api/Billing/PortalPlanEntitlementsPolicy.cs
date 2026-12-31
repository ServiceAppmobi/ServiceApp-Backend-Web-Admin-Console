namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalPlanEntitlements(
    string PackageCode,
    bool UnlimitedResidents,
    bool EmailIncluded,
    bool SmsAvailableAsPaidAddOn,
    bool WhatsAppAvailableAsPaidAddOn,
    bool InAppAvailableAsPaidAddOn,
    int IncludedStorageGigabytesPerCommunity,
    bool CommunityNotices,
    bool Documents,
    bool Requests,
    bool BasicCalendarsAndReservations,
    bool FinanceAndArrears,
    bool AdvancedReservationsAndMaintenance,
    bool ParcelsVisitorsAndQrAccess,
    bool StandardAutomationAndAi,
    bool HigherAutomationAndAi,
    bool PortfolioDashboard,
    bool AdvancedRolesAuditAnalyticsAndApi,
    string SupportLevel);

/// <summary>
/// Versioned package capability policy. SMS, WhatsApp and InApp are paid
/// prepaid-bundle add-ons on every tier. Email remains included. One decimal
/// GB of archive storage is included per community, not per unit or resident.
/// Local country availability and margin-approved Stripe prices are additional
/// mandatory gates before checkout.
/// </summary>
public sealed class PortalPlanEntitlementsPolicy
{
    public const int IncludedStorageGigabytes = 1;

    public PortalPlanEntitlements Evaluate(string packageCode)
    {
        var package = packageCode?.Trim().ToLowerInvariant();
        return package switch
        {
            "basic" => Build("basic", false, false, false, false, false, "standard"),
            "pro" => Build("pro", true, true, true, false, false, "standard"),
            "enterprise" => Build("enterprise", true, true, true, true, true, "priority"),
            _ => throw new ArgumentException("Unsupported Portal package.", nameof(packageCode))
        };
    }

    private static PortalPlanEntitlements Build(
        string package,
        bool finance,
        bool advancedReservations,
        bool parcels,
        bool higherAutomation,
        bool portfolio,
        string support) =>
        new(
            package,
            UnlimitedResidents: true,
            EmailIncluded: true,
            SmsAvailableAsPaidAddOn: true,
            WhatsAppAvailableAsPaidAddOn: true,
            InAppAvailableAsPaidAddOn: true,
            IncludedStorageGigabytesPerCommunity: IncludedStorageGigabytes,
            CommunityNotices: true,
            Documents: true,
            Requests: true,
            BasicCalendarsAndReservations: true,
            FinanceAndArrears: finance,
            AdvancedReservationsAndMaintenance: advancedReservations,
            ParcelsVisitorsAndQrAccess: parcels,
            StandardAutomationAndAi: package is "pro" or "enterprise",
            HigherAutomationAndAi: higherAutomation,
            PortfolioDashboard: portfolio,
            AdvancedRolesAuditAnalyticsAndApi: portfolio,
            SupportLevel: support);
}
