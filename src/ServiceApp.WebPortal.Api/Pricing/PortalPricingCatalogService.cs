using Npgsql;

namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record PortalPublishedPrice(
    string Id,
    string CountryCode,
    string ServiceCode,
    string DisplayName,
    string RateCategory,
    string BillingUnit,
    string CurrencyCode,
    decimal UnitPrice,
    string TaxBehavior,
    string PricingVersion);

public sealed record PortalPricingQuoteRequest(
    string? CountryCode,
    string ServiceCode,
    string? RateCategory,
    int Quantity);

public sealed record PortalPricingQuote(
    string CountryCode,
    string ServiceCode,
    string RateCategory,
    string CurrencyCode,
    int Quantity,
    decimal UnitPrice,
    decimal TotalPrice,
    string BillingUnit,
    string PricingVersion,
    string TaxBehavior);

/// <summary>
/// Read-only customer-facing view of the centrally approved Portal tariff.
/// Draft provider snapshots and incomplete prices are never returned.
/// </summary>
public sealed class PortalPricingCatalogService(IConfiguration configuration)
{
    private readonly string _connectionString =
        configuration["PORTAL_DB_CONNECTION"] ??
        configuration.GetConnectionString("PortalDb") ??
        string.Empty;

    public async Task<IReadOnlyList<PortalPublishedPrice>> GetPublishedCatalogAsync(
        string countryCode, CancellationToken cancellationToken = default)
    {
        var country = NormalizeCountry(countryCode);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id::text, country_code, service_code, display_name,
                   rate_category, billing_unit, currency_code, selling_price,
                   tax_behavior, pricing_version
            FROM portal.service_price_catalog
            WHERE country_code = @country
              AND pricing_status = 'published'
              AND cost_completeness_status = 'verified'
              AND approved_at IS NOT NULL
              AND published_at IS NOT NULL
              AND effective_from <= now()
              AND (effective_to IS NULL OR effective_to > now())
            ORDER BY service_code, rate_category, display_name;
            """, connection);
        command.Parameters.AddWithValue("country", country);

        var prices = new List<PortalPublishedPrice>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            prices.Add(new PortalPublishedPrice(
                reader.GetString(0), reader.GetString(1).Trim(), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.GetString(6).Trim(), reader.GetDecimal(7), reader.GetString(8),
                reader.GetString(9)));
        }
        return prices;
    }

    public async Task<PortalPricingQuote> QuoteAsync(
        PortalPricingQuoteRequest request, string resolvedCountry,
        CancellationToken cancellationToken = default)
    {
        if (request.Quantity is < 1 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(request.Quantity), "Quantity must be between 1 and 1,000,000.");

        var country = NormalizeCountry(resolvedCountry);
        var service = NormalizeCode(request.ServiceCode, nameof(request.ServiceCode));
        var category = (request.RateCategory ?? string.Empty).Trim();

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT country_code, service_code, rate_category, currency_code,
                   selling_price, billing_unit, pricing_version, tax_behavior
            FROM portal.service_price_catalog
            WHERE country_code = @country
              AND service_code = @service
              AND rate_category = @category
              AND pricing_status = 'published'
              AND cost_completeness_status = 'verified'
              AND approved_at IS NOT NULL
              AND published_at IS NOT NULL
              AND effective_from <= now()
              AND (effective_to IS NULL OR effective_to > now())
            ORDER BY effective_from DESC
            LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue("country", country);
        command.Parameters.AddWithValue("service", service);
        command.Parameters.AddWithValue("category", category);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new KeyNotFoundException("No approved and published tariff exists for this country and service.");

        var currency = reader.GetString(3).Trim();
        var unitPrice = reader.GetDecimal(4);
        var total = checked(unitPrice * request.Quantity);
        return new PortalPricingQuote(
            reader.GetString(0).Trim(), reader.GetString(1), reader.GetString(2),
            currency, request.Quantity, unitPrice, total, reader.GetString(5),
            reader.GetString(6), reader.GetString(7));
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException("Portal pricing database is not configured.");
        var connection = new NpgsqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static string NormalizeCountry(string value)
    {
        var country = PortalCountryResolver.NormalizeCountry(value);
        return country ?? throw new ArgumentException("A valid ISO country code is required.", nameof(value));
    }

    private static string NormalizeCode(string value, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 60 ||
            value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            throw new ArgumentException("A valid service code is required.", parameter);
        return value.Trim().ToLowerInvariant();
    }
}
