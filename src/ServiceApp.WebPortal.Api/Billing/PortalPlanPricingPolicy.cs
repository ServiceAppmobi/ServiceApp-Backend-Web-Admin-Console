namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalPlanPrice(
    string CountryCode,
    string CurrencyCode,
    string PackageCode,
    decimal MonthlyMinimum,
    decimal MonthlyPerUnit,
    string CatalogVersion);

public sealed record PortalPlanQuote(
    string CountryCode,
    string CurrencyCode,
    string PackageCode,
    int BillableUnitCount,
    decimal MonthlyMinimum,
    decimal MonthlyUnitSubtotal,
    decimal DiscountRate,
    decimal DiscountAmount,
    decimal NetSubtotal,
    bool TaxExclusive,
    string CatalogVersion);

/// <summary>
/// Calculates the pre-tax monthly Portal subscription from server-selected prices.
/// Quantity discounts are intentionally disabled until the commercial schedule is approved.
/// </summary>
public sealed class PortalPlanPricingPolicy
{
    public PortalPlanQuote Calculate(PortalPlanPrice price, int billableUnitCount)
    {
        ArgumentNullException.ThrowIfNull(price);

        if (string.IsNullOrWhiteSpace(price.CountryCode) || price.CountryCode.Length != 2)
            throw new ArgumentException("A two-letter country code is required.", nameof(price));
        if (string.IsNullOrWhiteSpace(price.CurrencyCode) || price.CurrencyCode.Length != 3)
            throw new ArgumentException("A three-letter currency code is required.", nameof(price));
        if (price.PackageCode is not ("basic" or "pro" or "enterprise"))
            throw new ArgumentException("Unsupported package code.", nameof(price));
        if (string.IsNullOrWhiteSpace(price.CatalogVersion))
            throw new ArgumentException("A catalog version is required.", nameof(price));
        if (price.MonthlyMinimum < 0 || price.MonthlyPerUnit < 0)
            throw new ArgumentOutOfRangeException(nameof(price), "Price components cannot be negative.");
        if (billableUnitCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(billableUnitCount), "At least one billable unit is required.");

        var rate = DiscountRateFor(billableUnitCount);
        var unitSubtotal = price.MonthlyPerUnit * billableUnitCount;
        var preDiscount = price.MonthlyMinimum + unitSubtotal;
        var discount = preDiscount * rate;

        return new PortalPlanQuote(
            price.CountryCode.ToUpperInvariant(),
            price.CurrencyCode.ToUpperInvariant(),
            price.PackageCode,
            billableUnitCount,
            price.MonthlyMinimum,
            unitSubtotal,
            rate,
            discount,
            preDiscount - discount,
            TaxExclusive: true,
            price.CatalogVersion);
    }

    /// <summary>
    /// The proposed quantity tiers are not approved for sale. Return zero until an
    /// approved, versioned commercial schedule is supplied by the billing catalogue.
    /// </summary>
    public static decimal DiscountRateFor(int billableUnitCount)
    {
        if (billableUnitCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(billableUnitCount));

        return 0m;
    }
}
