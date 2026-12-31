namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalPlanEntitlements(
    string PackageCode,
    bool UnlimitedResidents,
    bool IncludedEmail,
    bool FreeSystemInApp,
    bool ManualInAppAvailableAsPaidAddOn,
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
/// Versioned package capability policy. Paid communications/storage are
/// add-ons and are deliberately not silently included in a subscription tier.
/// Country/package sale permission must additionally be confirmed by the
/// trusted CRM country-availability adapter before checkout.
/// </summary>
public sealed class PortalPlanEntitlementsPolicy
{
    public PortalPlanEntitlements Evaluate(string packageCode)
    {
        var package = packageCode?.Trim().ToLowerInvariant();
        return package switch
        {
            "basic" => new PortalPlanEntitlements(
                "basic", true, true, true, true, true, true, true, true,
                false, false, false, false, false, false, false, "standard"),
            "pro" => new PortalPlanEntitlements(
                "pro", true, true, true, true, true, true, true, true,
                true, true, true, true, false, false, false, "standard"),
            "enterprise" => new PortalPlanEntitlements(
                "enterprise", true, true, true, true, true, true, true, true,
                true, true, true, true, true, true, true, "priority"),
            _ => throw new ArgumentException("Unsupported Portal package.", nameof(packageCode))
        };
    }
}
