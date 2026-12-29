namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalUpgradeProrationQuote(
    string CurrencyCode,
    decimal CurrentMonthlyAmount,
    decimal TargetMonthlyAmount,
    decimal RemainingPeriodFraction,
    decimal ProratedDifference,
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    DateTimeOffset CalculatedAt);

/// <summary>
/// Calculates a transparent estimate for an upgrade within the current
/// subscription period. Amounts must come from the verified active Stripe
/// prices/invoice preview; this policy never selects or invents prices.
/// The Stripe invoice preview remains authoritative for tax and final charge.
/// </summary>
public sealed class PortalSubscriptionUpgradeProrationPolicy
{
    public PortalUpgradeProrationQuote Calculate(
        string currencyCode,
        decimal currentMonthlyAmount,
        decimal targetMonthlyAmount,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        DateTimeOffset calculatedAt)
    {
        if (string.IsNullOrWhiteSpace(currencyCode) || currencyCode.Trim().Length != 3)
            throw new ArgumentException("A three-letter currency code is required.", nameof(currencyCode));
        if (currentMonthlyAmount < 0 || targetMonthlyAmount < 0)
            throw new ArgumentOutOfRangeException(nameof(currentMonthlyAmount), "Amounts cannot be negative.");
        if (targetMonthlyAmount <= currentMonthlyAmount)
            throw new ArgumentException("The target package must cost more than the current package.", nameof(targetMonthlyAmount));
        if (periodEnd <= periodStart)
            throw new ArgumentException("The subscription period end must be after its start.", nameof(periodEnd));
        if (calculatedAt < periodStart || calculatedAt >= periodEnd)
            throw new ArgumentOutOfRangeException(nameof(calculatedAt), "The calculation time must be inside the current billing period.");

        var totalTicks = (decimal)(periodEnd - periodStart).Ticks;
        var remainingTicks = (decimal)(periodEnd - calculatedAt).Ticks;
        var fraction = remainingTicks / totalTicks;
        var rawDifference = (targetMonthlyAmount - currentMonthlyAmount) * fraction;
        var minorUnits = CurrencyMinorUnits(currencyCode);
        var roundedDifference = decimal.Round(rawDifference, minorUnits, MidpointRounding.AwayFromZero);

        return new PortalUpgradeProrationQuote(
            currencyCode.Trim().ToUpperInvariant(),
            currentMonthlyAmount,
            targetMonthlyAmount,
            fraction,
            roundedDifference,
            periodStart,
            periodEnd,
            calculatedAt);
    }

    private static int CurrencyMinorUnits(string currencyCode) =>
        currencyCode.Trim().ToUpperInvariant() switch
        {
            "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or
            "KRW" or "PYG" or "RWF" or "UGX" or "VND" or "VUV" or "XAF" or
            "XOF" or "XPF" => 0,
            "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 3,
            _ => 2
        };
}
