using System.Net.Http.Headers;
using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalAddOnPrice(
    string ServiceCode,
    string CountryCode,
    string CurrencyCode,
    string ProductId,
    string PriceId,
    long UnitAmountMinor,
    string BillingModel,
    string UnitCode,
    int? BundleQuantity,
    string Interval,
    bool MarginApproved,
    string? LookupKey);

/// <summary>
/// Reads Portal add-on prices from the approved Hexagon DSD Stripe account.
/// Product/price IDs are discovered from live metadata; no IDs or amounts are
/// hard-coded. Products without country, billing and margin metadata remain
/// unavailable to the customer-facing catalogue.
/// </summary>
public sealed class PortalAddOnCatalogService(HttpClient http, IConfiguration configuration)
{
    private const string ExpectedAccountId = "acct_1Kr8f3FIDTk8pH4C";
    private readonly string _secretKey =
        configuration["Stripe:SecretKey"] ??
        configuration["STRIPE_SECRET_KEY"] ??
        string.Empty;
    private readonly SemaphoreSlim _accountGate = new(1, 1);
    private bool _accountVerified;

    public async Task<IReadOnlyList<PortalAddOnPrice>> GetPricesAsync(
        string countryCode,
        string currencyCode,
        CancellationToken cancellationToken = default)
    {
        var country = NormalizeCode(countryCode, 2, nameof(countryCode));
        var currency = NormalizeCode(currencyCode, 3, nameof(currencyCode));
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
                throw new HttpRequestException("Stripe add-on catalogue could not be read.", null, response.StatusCode);

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                prices.AddRange(data.EnumerateArray().Select(x => x.Clone()));

            var hasMore = root.TryGetProperty("has_more", out var more) && more.GetBoolean();
            if (!hasMore || !root.TryGetProperty("data", out data) || data.GetArrayLength() == 0)
                break;
            cursor = data[data.GetArrayLength() - 1].GetProperty("id").GetString();
        }

        return prices
            .Where(p => p.TryGetProperty("product", out var product) &&
                        product.ValueKind == JsonValueKind.Object &&
                        IsActive(product) &&
                        ReadString(p, "currency")?.Equals(currency, StringComparison.OrdinalIgnoreCase) == true)
            .Select(ParsePrice)
            .Where(x => x is not null &&
                        x.CountryCode == country &&
                        x.CurrencyCode == currency)
            .Select(x => x!)
            .OrderBy(x => x.ServiceCode, StringComparer.Ordinal)
            .ThenBy(x => x.BillingModel, StringComparer.Ordinal)
            .ThenBy(x => x.BundleQuantity)
            .ToArray();
    }

    private static PortalAddOnPrice? ParsePrice(JsonElement price)
    {
        var product = price.GetProperty("product");
        var metadata = product.TryGetProperty("metadata", out var m) ? m : default;
        var sku = ReadString(metadata, "serviceapp_sku") ?? ReadString(metadata, "sku");
        var service = ReadString(metadata, "portal_service") ??
                      ReadString(metadata, "service_code") ??
                      ServiceFromSku(sku);
        if (service is not ("sms" or "whatsapp" or "inapp" or "storage"))
            return null;

        var currency = ReadString(price, "currency")?.ToUpperInvariant();
        if (currency is null) return null;

        // Legacy BRL communication SKUs predate country metadata. Their BRL
        // prices are explicitly treated as Brazil-only; all new products must
        // carry country_code and cannot inherit another country's currency.
        var country = ReadString(metadata, "country_code")?.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(country) && currency == "BRL" &&
            ReadString(metadata, "profile") == "Hexagon")
            country = "BR";
        if (country is not { Length: 2 }) return null;

        var lookup = ReadString(price, "lookup_key");
        var model = ReadString(metadata, "billing_model") ?? BillingModelFromSku(sku, price);
        var unit = ReadString(metadata, "usage_unit") ?? UnitFromService(service);
        var bundle = ReadInt(metadata, "bundle_quantity") ?? BundleFromSku(sku);
        var recurring = price.TryGetProperty("recurring", out var recurringNode) &&
                        recurringNode.ValueKind == JsonValueKind.Object;
        var interval = recurring ? ReadString(recurringNode, "interval") ?? "unknown" : "one_time";
        var marginApproved = ReadString(metadata, "margin_approved")
            ?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;

        if (!price.TryGetProperty("unit_amount", out var amount) ||
            amount.ValueKind != JsonValueKind.Number)
            return null;

        // Fixed communication bundles must be billed upfront at the start of
        // each monthly billing period. Storage is billed monthly per extra GB.
        if (model == "prepaid_monthly_bundle" && (!recurring || interval != "month"))
            return null;
        if (model == "monthly_per_unit" && (!recurring || interval != "month"))
            return null;
        if (model == "per_unit_overage" && recurring)
            return null;

        return new PortalAddOnPrice(
            service, country, currency, ReadString(product, "id") ?? string.Empty,
            ReadString(price, "id") ?? string.Empty, amount.GetInt64(), model,
            unit, bundle, interval, marginApproved, lookup);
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
            if (!string.Equals(ReadString(document.RootElement, "id"), ExpectedAccountId, StringComparison.Ordinal))
                throw new InvalidOperationException("Configured Stripe key does not belong to the approved Hexagon DSD account.");
            _accountVerified = true;
        }
        finally
        {
            _accountGate.Release();
        }
    }

    private static string NormalizeCode(string value, int length, string parameter)
    {
        var normalized = value?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalized.Length != length || normalized.Any(c => !char.IsAsciiLetter(c)))
            throw new ArgumentException($"A valid {length}-letter code is required.", parameter);
        return normalized;
    }

    private static bool IsActive(JsonElement product) =>
        product.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True;

    private static string? ServiceFromSku(string? sku)
    {
        if (sku is null) return null;
        if (sku.Contains("sms", StringComparison.OrdinalIgnoreCase)) return "sms";
        if (sku.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) ||
            sku.Contains("_wa_", StringComparison.OrdinalIgnoreCase)) return "whatsapp";
        if (sku.Contains("inapp", StringComparison.OrdinalIgnoreCase) ||
            sku.Contains("notification", StringComparison.OrdinalIgnoreCase)) return "inapp";
        if (sku.Contains("storage", StringComparison.OrdinalIgnoreCase) ||
            sku.Contains("archive", StringComparison.OrdinalIgnoreCase)) return "storage";
        return null;
    }

    private static string BillingModelFromSku(string? sku, JsonElement price)
    {
        if (sku?.Contains("overage", StringComparison.OrdinalIgnoreCase) == true)
            return "per_unit_overage";
        if (sku?.Contains("comm_", StringComparison.OrdinalIgnoreCase) == true)
            return "prepaid_monthly_bundle";
        return price.TryGetProperty("recurring", out _) ? "monthly_per_unit" : "one_time";
    }

    private static int? BundleFromSku(string? sku)
    {
        if (sku is null) return null;
        var match = System.Text.RegularExpressions.Regex.Match(sku, @"(?:sms_|wa_)(\d+)$");
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : null;
    }

    private static string UnitFromService(string service) => service switch
    {
        "sms" => "segment",
        "whatsapp" => "message",
        "inapp" => "delivered_notification",
        "storage" => "GB",
        _ => "unit"
    };

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? ReadInt(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        int.TryParse(value.GetString(), out var parsed) ? parsed : null;
}
