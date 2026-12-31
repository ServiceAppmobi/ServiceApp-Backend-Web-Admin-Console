using System.Net.Http.Headers;
using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalStripeCatalogItem(
    string CountryCode,
    string CountryName,
    string CountryFlag,
    string CurrencyCode,
    string PackageCode,
    string CatalogVersion,
    string? MinimumPriceId,
    long MinimumAmountMinor,
    string UnitPriceId,
    long UnitAmountMinor,
    string TaxBehavior,
    string Interval);

public sealed record PortalStripeQuoteRequest(string CountryCode, string PackageCode, int UnitCount);

public sealed record PortalStripeQuote(
    string CountryCode,
    string CurrencyCode,
    string CountryName,
    string CountryFlag,
    string PackageCode,
    int UnitCount,
    string? MinimumPriceId,
    string UnitPriceId,
    long GrossAmountMinor,
    decimal DiscountRate,
    long DiscountAmountMinor,
    long NetAmountMinor,
    string TaxBehavior,
    string CatalogVersion);

/// <summary>
/// Read-only catalogue adapter for the Hexagon DSD Stripe account.
/// The secret key is read only from server configuration and is never returned.
/// </summary>
public sealed class PortalStripeCatalogService(HttpClient http, IConfiguration configuration)
{
    private const string ExpectedAccountId = "acct_1Kr8f3FIDTk8pH4C";
    private const string ProductFamily = "portal_manager_subscription";
    private const string CatalogVersion = "stripe-live";
    private readonly string _secretKey =
        configuration["Stripe:SecretKey"] ??
        configuration["STRIPE_SECRET_KEY"] ??
        string.Empty;
    private readonly SemaphoreSlim _accountGate = new(1, 1);
    private bool _accountVerified;

    public async Task<IReadOnlyList<PortalStripeCatalogItem>> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        await EnsureHexagonAccountAsync(cancellationToken);
        var prices = new List<JsonElement>();
        string? cursor = null;

        for (var page = 0; page < 10; page++)
        {
            var url = "v1/prices?active=true&limit=100&expand%5B%5D=data.product";
            if (!string.IsNullOrWhiteSpace(cursor))
                url += "&starting_after=" + Uri.EscapeDataString(cursor);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secretKey);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException("Stripe price catalogue could not be read.", null, response.StatusCode);

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                prices.AddRange(data.EnumerateArray().Select(x => x.Clone()));

            var hasMore = root.TryGetProperty("has_more", out var more) && more.GetBoolean();
            if (!hasMore || !root.TryGetProperty("data", out data) || data.GetArrayLength() == 0)
                break;

            cursor = data[data.GetArrayLength() - 1].GetProperty("id").GetString();
        }

        var groups = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        foreach (var price in prices)
        {
            if (!IsMonthlyRecurring(price) || !price.TryGetProperty("product", out var product) ||
                product.ValueKind != JsonValueKind.Object ||
                !product.TryGetProperty("active", out var productActive) ||
                productActive.ValueKind != JsonValueKind.True)
                continue;

            var metadata = product.TryGetProperty("metadata", out var m) ? m : default;
            if (ReadString(metadata, "product_family") != ProductFamily)
                continue;

            var productCurrency = ReadString(metadata, "currency");
            var priceCurrency = ReadString(price, "currency");
            if (string.IsNullOrWhiteSpace(productCurrency) ||
                !string.Equals(productCurrency, priceCurrency, StringComparison.OrdinalIgnoreCase))
                continue;

            var productId = ReadString(product, "id");
            if (string.IsNullOrWhiteSpace(productId))
                continue;
            if (!groups.TryGetValue(productId, out var group))
                groups[productId] = group = [];
            group.Add(price);
        }

        var catalog = new List<PortalStripeCatalogItem>();
        foreach (var group in groups.Values)
        {
            var product = group[0].GetProperty("product");
            var metadata = product.GetProperty("metadata");
            var country = ReadString(metadata, "country_code")?.ToUpperInvariant();
            var plan = ReadString(metadata, "plan")?.ToLowerInvariant();
            var currency = ReadString(metadata, "currency")?.ToUpperInvariant();
            var countryName = ReadString(metadata, "country_name");
            var flag = ReadString(metadata, "country_flag");

            if (country is not { Length: 2 } || plan is not ("basic" or "pro" or "enterprise") ||
                currency is not { Length: 3 } || string.IsNullOrWhiteSpace(countryName) ||
                string.IsNullOrWhiteSpace(flag))
                continue;

            var minimum = group.FirstOrDefault(p =>
                (ReadString(p, "lookup_key") ?? "").Contains("_minimum", StringComparison.Ordinal));
            var unit = group.FirstOrDefault(p =>
                (ReadString(p, "lookup_key") ?? "").Contains("_per_unit", StringComparison.Ordinal));

            if (unit.ValueKind == JsonValueKind.Undefined)
                unit = group.FirstOrDefault(p =>
                    !((ReadString(p, "lookup_key") ?? "").Contains("_minimum", StringComparison.Ordinal)));

            if (unit.ValueKind != JsonValueKind.Object)
                continue;

            var unitTax = ReadString(unit, "tax_behavior") ?? "unspecified";
            var minimumTax = minimum.ValueKind == JsonValueKind.Object
                ? ReadString(minimum, "tax_behavior") ?? "unspecified"
                : unitTax;
            var taxBehavior = minimumTax == unitTax ? unitTax : "mixed";

            catalog.Add(new PortalStripeCatalogItem(
                country, countryName, flag, currency, plan, CatalogVersion,
                null,
                0,
                ReadString(unit, "id")!,
                ReadLong(unit, "unit_amount"),
                taxBehavior,
                "month"));
        }

        return catalog
            .OrderBy(x => x.CountryName, StringComparer.Ordinal)
            .ThenBy(x => x.PackageCode, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<PortalStripeQuote> QuoteAsync(PortalStripeQuoteRequest request, CancellationToken cancellationToken = default)
    {
        if (request.UnitCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(request.UnitCount), "At least one property is required.");

        var country = request.CountryCode.Trim().ToUpperInvariant();
        var package = request.PackageCode.Trim().ToLowerInvariant();
        if (country.Length != 2 || package is not ("basic" or "pro" or "enterprise"))
            throw new ArgumentException("A valid country and Basic, Pro or Enterprise package are required.");

        var item = (await GetCatalogAsync(cancellationToken))
            .SingleOrDefault(x => x.CountryCode == country && x.PackageCode == package);
        if (item is null)
            throw new KeyNotFoundException("No active Stripe monthly price exists for this country and package.");

        // Portal subscriptions have no minimum monthly fee. Legacy Stripe minimum-price
        // objects are deliberately not included in the quote.
        var gross = checked(item.UnitAmountMinor * request.UnitCount);
        var rate = PortalPlanPricingPolicy.DiscountRateFor(request.UnitCount);
        var discount = decimal.ToInt64(decimal.Round(gross * rate, 0, MidpointRounding.AwayFromZero));

        return new PortalStripeQuote(
            item.CountryCode, item.CurrencyCode, item.CountryName, item.CountryFlag,
            item.PackageCode, request.UnitCount, null, item.UnitPriceId,
            gross, rate, discount, gross - discount, item.TaxBehavior, item.CatalogVersion);
    }

    private async Task EnsureHexagonAccountAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_secretKey))
            throw new InvalidOperationException("Stripe secret key is not configured for the Portal API.");
        if (_accountVerified) return;
        await _accountGate.WaitAsync(cancellationToken);
        try
        {
            if (_accountVerified) return;
            using var request = new HttpRequestMessage(HttpMethod.Get, "v1/account");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secretKey);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException("Stripe account identity could not be verified.", null, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var actualAccountId = ReadString(document.RootElement, "id");
            if (!string.Equals(actualAccountId, ExpectedAccountId, StringComparison.Ordinal))
                throw new InvalidOperationException("Configured Stripe key does not belong to the approved Hexagon DSD account.");
            _accountVerified = true;
        }
        finally
        {
            _accountGate.Release();
        }
    }

    private static bool IsMonthlyRecurring(JsonElement price) =>
        price.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True &&
        price.TryGetProperty("recurring", out var recurring) &&
        ReadString(recurring, "interval") == "month" &&
        price.TryGetProperty("unit_amount", out var amount) && amount.ValueKind == JsonValueKind.Number;

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long ReadLong(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;
}
