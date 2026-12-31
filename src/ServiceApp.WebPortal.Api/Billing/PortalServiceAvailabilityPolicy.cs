namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalServiceAvailability(
    string ServiceCode,
    bool Available,
    string AvailabilityCode,
    string BillingModel,
    string UnitCode,
    IReadOnlyList<PortalAddOnPrice> Prices);

/// <summary>
/// Fail-closed service availability. A service is purchasable only when the
/// selected country/currency has an active Stripe price explicitly approved
/// for margin. A Stripe product existing by itself is not an entitlement.
/// </summary>
public sealed class PortalServiceAvailabilityPolicy
{
    private static readonly (string Code, string Model, string Unit)[] Services =
    [
        ("sms", "prepaid_monthly_bundle_and_overage", "segment"),
        ("whatsapp", "prepaid_monthly_bundle_and_overage", "message"),
        ("inapp", "prepaid_monthly_bundle_and_overage", "delivered_notification"),
        ("storage", "1gb_included_then_monthly_per_extra_gb", "GB")
    ];

    public IReadOnlyList<PortalServiceAvailability> Evaluate(
        string countryCode,
        string currencyCode,
        IReadOnlyList<PortalAddOnPrice> prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        var country = countryCode.Trim().ToUpperInvariant();
        var currency = currencyCode.Trim().ToUpperInvariant();

        return Services.Select(service =>
        {
            var matches = prices.Where(x =>
                x.ServiceCode == service.Code &&
                x.CountryCode == country &&
                x.CurrencyCode == currency).ToArray();
            var hasApprovedPrice = matches.Length > 0 && matches.All(x => x.MarginApproved);
            var hasCompleteBillingModel = HasCompleteModel(service.Code, matches);
            var available = hasApprovedPrice && hasCompleteBillingModel;

            var code = available ? "available" :
                matches.Length == 0 ? "missing_local_price" :
                !hasApprovedPrice ? "margin_not_approved" : "incomplete_billing_model";

            return new PortalServiceAvailability(
                service.Code, available, code, service.Model, service.Unit,
                matches.OrderBy(x => x.BillingModel, StringComparer.Ordinal)
                    .ThenBy(x => x.BundleQuantity).ToArray());
        }).ToArray();
    }

    private static bool HasCompleteModel(string service, IReadOnlyList<PortalAddOnPrice> prices)
    {
        if (service == "storage")
            return prices.Any(x => x.BillingModel == "monthly_per_unit" && x.UnitCode == "GB");
        if (service is "sms" or "whatsapp" or "inapp")
            return prices.Any(x => x.BillingModel == "prepaid_monthly_bundle") &&
                   prices.Any(x => x.BillingModel == "per_unit_overage");
        return false;
    }
}
