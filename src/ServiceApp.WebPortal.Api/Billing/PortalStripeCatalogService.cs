using System.Globalization;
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

public sealed record PortalStripeWebsitePlan(
    string Id,
    decimal PricePerUnitBrl,
    decimal MinimumMonthlyBrl,
    string? MinimumPriceId,
    string UnitPriceId,
    string TaxBehavior);

public sealed record PortalStripeChannelRate(decimal OverageRateBrl, string PriceId);

public sealed record PortalStripeChannelRates(
    PortalStripeChannelRate? Sms,
    PortalStripeChannelRate? Whatsapp);

public sealed record PortalStripeChannelBundle(
    string Channel,
    int PackageSize,
    decimal PriceAmount,
    string CurrencyCode,
    string PriceId,
    string ProductName,
    string Interval);

public sealed record PortalStripeWebsiteCatalog(
    string Source,
    IReadOnlyList<PortalStripeCatalogItem> Prices,
    string CountryCode,
    string CountryName,
    string CountryFlag,
    string Currency,
    bool PricingAvailable,
    bool SubscriptionPricingAvailable,
    IReadOnlyList<PortalStripeWebsitePlan> Plans,
    PortalStripeChannelRates ChannelRates,
    IReadOnlyList<PortalStripeChannelBundle> ChannelBundles,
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
    private readonly SemaphoreSlim _priceCacheGate = new(1, 1);
    private bool _accountVerified;
    private IReadOnlyList<JsonElement>? _priceCache;
    private DateTimeOffset _priceCacheExpiresAt;

    public async Task<IReadOnlyList<PortalStripeCatalogItem>> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var prices = await ReadActivePricesAsync(cancellationToken);
        return BuildSubscriptionCatalog(prices);
    }

    /// <summary>
    /// Website-compatible, country-filtered view of the Stripe catalogue.
    /// Legacy *Brl property names are retained for the existing website bundle;
    /// their values are in the returned local Currency, not necessarily BRL.
    /// </summary>
    public async Task<PortalStripeWebsiteCatalog> GetWebsiteCatalogAsync(
        string countryCode, CancellationToken cancellationToken = default)
    {
        var country = countryCode.Trim().ToUpperInvariant();
        if (country.Length != 2 || country.Any(c => c is < 'A' or > 'Z'))
            throw new ArgumentException("A valid ISO country code is required.", nameof(countryCode));

        var allPrices = await ReadActivePricesAsync(cancellationToken);
        var plans = BuildSubscriptionCatalog(allPrices)
            .Where(x => x.CountryCode == country)
            .Select(x => new PortalStripeWebsitePlan(
                x.PackageCode,
                ToMajor(x.UnitAmountMinor, x.CurrencyCode),
                ToMajor(x.MinimumAmountMinor, x.CurrencyCode),
                x.MinimumPriceId,
                x.UnitPriceId,
                x.TaxBehavior))
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .ToArray();

        var rates = BuildChannelRates(allPrices, country);
        var bundles = BuildChannelBundles(allPrices, country);
        var product = FindCountryProduct(allPrices, country);
        var countryName = plans.Length > 0
            ? BuildSubscriptionCatalog(allPrices).First(x => x.CountryCode == country).CountryName
            : product.CountryName;
        var flag = plans.Length > 0
            ? BuildSubscriptionCatalog(allPrices).First(x => x.CountryCode == country).CountryFlag
            : product.CountryFlag;
        var currency = plans.Length > 0
            ? BuildSubscriptionCatalog(allPrices).First(x => x.CountryCode == country).CurrencyCode
            : product.CurrencyCode;

        if (string.IsNullOrWhiteSpace(currency))
            currency = rates.Sms is not null ? ReadRateCurrency(allPrices, country, "portal_manager_sms")
                : rates.Whatsapp is not null ? ReadRateCurrency(allPrices, country, "portal_manager_whatsapp")
                : bundles.FirstOrDefault()?.CurrencyCode ?? string.Empty;

        var pricingAvailable = plans.Length > 0 || rates.Sms is not null ||
                               rates.Whatsapp is not null || bundles.Count > 0;

        return new PortalStripeWebsiteCatalog(
            "stripe_live", BuildSubscriptionCatalog(allPrices),
            country, countryName, flag, currency, pricingAvailable, plans.Length > 0,
            plans, rates, bundles, CatalogVersion);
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

        var gross = checked(item.MinimumAmountMinor + item.UnitAmountMinor * request.UnitCount);
        var rate = PortalPlanPricingPolicy.DiscountRateFor(request.UnitCount);
        var discount = decimal.ToInt64(decimal.Round(gross * rate, 0, MidpointRounding.AwayFromZero));

        return new PortalStripeQuote(
            item.CountryCode, item.CurrencyCode, item.CountryName, item.CountryFlag,
            item.PackageCode, request.UnitCount, item.MinimumPriceId, item.UnitPriceId,
            gross, rate, discount, gross - discount, item.TaxBehavior, item.CatalogVersion);
    }

    private async Task<IReadOnlyList<JsonElement>> ReadActivePricesAsync(CancellationToken cancellationToken)
    {
        if (_priceCache is not null && _priceCacheExpiresAt > DateTimeOffset.UtcNow)
            return _priceCache;

        await _priceCacheGate.WaitAsync(cancellationToken);
        try
        {
            if (_priceCache is not null && _priceCacheExpiresAt > DateTimeOffset.UtcNow)
                return _priceCache;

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

            _priceCache = prices;
            _priceCacheExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
            return _priceCache;
        }
        finally
        {
            _priceCacheGate.Release();
        }
    }

    private static IReadOnlyList<PortalStripeCatalogItem> BuildSubscriptionCatalog(
        IReadOnlyList<JsonElement> prices)
    {
        var groups = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        foreach (var price in prices)
        {
            if (!IsMonthlyRecurring(price) || !price.TryGetProperty("product", out var product) ||
                product.ValueKind != JsonValueKind.Object)
                continue;

            var metadata = product.TryGetProperty("metadata", out var m) ? m : default;
            if (ReadString(metadata, "product_family") != ProductFamily)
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
                minimum.ValueKind == JsonValueKind.Object ? ReadString(minimum, "id") : null,
                minimum.ValueKind == JsonValueKind.Object ? ReadLong(minimum, "unit_amount") : 0,
                ReadString(unit, "id")!,
                ReadLong(unit, "unit_amount"),
                taxBehavior,
                "month"));
        }

        return catalog.OrderBy(x => x.CountryName, StringComparer.Ordinal)
            .ThenBy(x => x.PackageCode, StringComparer.Ordinal).ToArray();
    }

    private static PortalStripeChannelRates BuildChannelRates(
        IReadOnlyList<JsonElement> prices, string countryCode)
    {
        PortalStripeChannelRate? sms = null;
        PortalStripeChannelRate? whatsapp = null;
        foreach (var price in prices)
        {
            if (!price.TryGetProperty("product", out var product) || product.ValueKind != JsonValueKind.Object)
                continue;
            var productMetadata = product.TryGetProperty("metadata", out var pm) ? pm : default;
            var family = ReadString(productMetadata, "product_family");
            if (family is not ("portal_manager_sms" or "portal_manager_whatsapp"))
                continue;

            var priceMetadata = price.TryGetProperty("metadata", out var m) ? m : default;
            if (ReadString(priceMetadata, "billing_basis") != "overage_per_unit")
                continue;
            var country = (ReadString(priceMetadata, "country_code") ??
                          ReadString(productMetadata, "country_code"))?.ToUpperInvariant();
            if (country != countryCode) continue;

            var currency = ReadString(price, "currency")?.ToUpperInvariant() ??
                           ReadString(priceMetadata, "currency")?.ToUpperInvariant();
            if (currency is null) continue;
            var minorAmount = ReadDecimal(price, "unit_amount_decimal") ?? ReadLong(price, "unit_amount");
            var amount = ToMajor(minorAmount, currency);
            var id = ReadString(price, "id");
            if (id is null) continue;

            var rate = new PortalStripeChannelRate(amount, id);
            if (family == "portal_manager_sms") sms = rate;
            else whatsapp = rate;
        }
        return new PortalStripeChannelRates(sms, whatsapp);
    }

    private static IReadOnlyList<PortalStripeChannelBundle> BuildChannelBundles(
        IReadOnlyList<JsonElement> prices, string countryCode)
    {
        var bundles = new List<PortalStripeChannelBundle>();
        foreach (var price in prices)
        {
            if (!IsMonthlyRecurring(price) || !price.TryGetProperty("product", out var product) ||
                product.ValueKind != JsonValueKind.Object)
                continue;

            var productMetadata = product.TryGetProperty("metadata", out var pm) ? pm : default;
            var family = ReadString(productMetadata, "product_family");
            if (family is not ("portal_manager_sms" or "portal_manager_whatsapp"))
                continue;

            var priceMetadata = price.TryGetProperty("metadata", out var m) ? m : default;
            if (ReadString(priceMetadata, "billing_basis") != "prepaid_monthly_bundle")
                continue;
            var country = (ReadString(priceMetadata, "country_code") ??
                          ReadString(productMetadata, "country_code"))?.ToUpperInvariant();
            if (country != countryCode) continue;

            var currency = ReadString(price, "currency")?.ToUpperInvariant();
            var packageSizeText = ReadString(priceMetadata, "package_size") ??
                                  ReadString(productMetadata, "package_size");
            if (currency is null || !int.TryParse(packageSizeText, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var packageSize) || packageSize <= 0)
                continue;

            var amount = ReadLong(price, "unit_amount");
            var priceId = ReadString(price, "id");
            if (priceId is null) continue;
            bundles.Add(new PortalStripeChannelBundle(
                family == "portal_manager_sms" ? "sms" : "whatsapp",
                packageSize, ToMajor(amount, currency), currency, priceId,
                ReadString(product, "name") ?? family, "month"));
        }

        return bundles.OrderBy(x => x.Channel, StringComparer.Ordinal)
            .ThenBy(x => x.PackageSize).ToArray();
    }

    private static (string CountryName, string CountryFlag, string CurrencyCode) FindCountryProduct(
        IReadOnlyList<JsonElement> prices, string countryCode)
    {
        foreach (var price in prices)
        {
            if (!price.TryGetProperty("product", out var product) || product.ValueKind != JsonValueKind.Object)
                continue;
            var metadata = product.TryGetProperty("metadata", out var m) ? m : default;
            var country = ReadString(metadata, "country_code")?.ToUpperInvariant();
            if (country != countryCode) continue;
            var family = ReadString(metadata, "product_family");
            if (family is not (ProductFamily or "portal_manager_sms" or "portal_manager_whatsapp"))
                continue;
            return (ReadString(metadata, "country_name") ?? ReadString(metadata, "country") ?? countryCode,
                ReadString(metadata, "country_flag") ?? "",
                ReadString(metadata, "currency")?.ToUpperInvariant() ?? "");
        }
        return (countryCode, "", "");
    }

    private static string ReadRateCurrency(IReadOnlyList<JsonElement> prices, string countryCode, string family)
    {
        foreach (var price in prices)
        {
            var metadata = price.TryGetProperty("metadata", out var m) ? m : default;
            if (ReadString(metadata, "country_code")?.ToUpperInvariant() != countryCode ||
                ReadString(metadata, "product_family") != family) continue;
            var currency = ReadString(price, "currency") ?? ReadString(metadata, "currency");
            if (currency is not null) return currency.ToUpperInvariant();
        }
        return "";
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
        (price.TryGetProperty("unit_amount", out var amount) && amount.ValueKind == JsonValueKind.Number ||
         price.TryGetProperty("unit_amount_decimal", out var decimalAmount) && decimalAmount.ValueKind == JsonValueKind.String);

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long ReadLong(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;

    private static decimal? ReadDecimal(JsonElement element, string property)
    {
        var value = ReadString(element, property);
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static decimal ToMajor(decimal minorAmount, string currencyCode) =>
        minorAmount / (decimal)Math.Pow(10, CurrencyMinorUnits(currencyCode));

    private static decimal ToMajor(long minorAmount, string currencyCode) =>
        ToMajor((decimal)minorAmount, currencyCode);

    private static int CurrencyMinorUnits(string currencyCode) => currencyCode.ToUpperInvariant() switch
    {
        "BHD" or "JOD" or "KWD" or "OMR" or "TND" => 3,
        "CLP" or "IDR" or "JPY" or "KRW" or "PYG" or "UGX" or "VND" => 0,
        _ => 2
    };
}
