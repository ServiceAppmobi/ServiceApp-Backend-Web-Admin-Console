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
/// Calculates the pre-tax monthly Portal subscription from a server-selected
/// country/package price. Tax is explicitly exclusive and must be calculated
/// separately by the configured tax engine.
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
        // Portal pricing has no minimum monthly fee; legacy minimum values are ignored.
        var preDiscount = unitSubtotal;
        var discount = preDiscount * rate;

        return new PortalPlanQuote(
            price.CountryCode.ToUpperInvariant(),
            price.CurrencyCode.ToUpperInvariant(),
            price.PackageCode,
            billableUnitCount,
            0m,
            unitSubtotal,
            rate,
            discount,
            preDiscount - discount,
            TaxExclusive: true,
            price.CatalogVersion);
    }

    public static decimal DiscountRateFor(int billableUnitCount)
    {
        if (billableUnitCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(billableUnitCount));

        return billableUnitCount switch
        {
            <= 50 => 0m,
            <= 100 => 0.05m,
            <= 250 => 0.08m,
            <= 500 => 0.12m,
            <= 1_000 => 0.15m,
            <= 2_500 => 0.18m,
            <= 5_000 => 0.20m,
            _ => 0m // Above 5,000 units requires an individually approved quote.
        };
    }
}
