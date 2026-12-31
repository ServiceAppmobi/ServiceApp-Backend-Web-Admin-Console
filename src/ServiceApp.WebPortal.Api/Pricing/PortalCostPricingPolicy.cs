namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record ProviderCostComponent(string Code, decimal Amount, string CurrencyCode);

public sealed record PortalCostPrice(
    string CurrencyCode,
    decimal TotalCost,
    decimal TargetGrossMargin,
    decimal SellingPrice,
    decimal GrossProfit,
    decimal ActualGrossMargin,
    IReadOnlyList<ProviderCostComponent> Components);

/// <summary>
/// Converts a fully-loaded provider cost into a local-currency selling price.
/// Prices are rounded up to the smallest currency unit, never down.
/// The caller must supply every variable and allocated fixed cost for the
/// maximum included package usage (including carrier, number, FX and retries).
/// </summary>
public sealed class PortalCostPricingPolicy
{
    public const decimal MinimumGrossMargin = 0.50m;

    public PortalCostPrice Calculate(
        string currencyCode,
        IEnumerable<ProviderCostComponent> components,
        decimal targetGrossMargin,
        int currencyMinorUnits = 2)
    {
        var currency = NormalizeCurrency(currencyCode);
        if (targetGrossMargin < MinimumGrossMargin || targetGrossMargin >= 0.95m)
            throw new ArgumentOutOfRangeException(nameof(targetGrossMargin),
                "Target gross margin must be at least 50% and below 95%.");
        if (currencyMinorUnits is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(currencyMinorUnits));

        var lines = components?.ToArray() ?? throw new ArgumentNullException(nameof(components));
        if (lines.Length == 0)
            throw new ArgumentException("At least one verified provider cost component is required.", nameof(components));

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Code))
                throw new ArgumentException("Every cost component requires a code.", nameof(components));
            if (line.Amount < 0)
                throw new ArgumentOutOfRangeException(nameof(components), "Provider costs cannot be negative.");
            if (!string.Equals(NormalizeCurrency(line.CurrencyCode), currency, StringComparison.Ordinal))
                throw new ArgumentException("Convert every provider cost into the target selling currency before pricing.", nameof(components));
        }

        var totalCost = lines.Sum(x => x.Amount);
        if (totalCost <= 0)
            throw new ArgumentException("A positive, verified provider cost is required; zero-cost pricing is not inferred.", nameof(components));

        var unit = 1m / Pow10(currencyMinorUnits);
        var rawPrice = totalCost / (1m - targetGrossMargin);
        var sellingPrice = decimal.Ceiling(rawPrice / unit) * unit;
        var profit = sellingPrice - totalCost;
        var actualMargin = profit / sellingPrice;

        if (sellingPrice < totalCost || actualMargin < MinimumGrossMargin)
            throw new InvalidOperationException("Calculated selling price does not meet the minimum gross-margin guard.");

        return new PortalCostPrice(currency, totalCost, targetGrossMargin,
            sellingPrice, profit, actualMargin, lines);
    }

    private static string NormalizeCurrency(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A currency code is required.", nameof(value));
        var currency = value.Trim().ToUpperInvariant();
        if (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z'))
            throw new ArgumentException("Currency must be an ISO 4217 three-letter code.", nameof(value));
        return currency;
    }

    private static decimal Pow10(int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++) result *= 10m;
        return result;
    }
}
