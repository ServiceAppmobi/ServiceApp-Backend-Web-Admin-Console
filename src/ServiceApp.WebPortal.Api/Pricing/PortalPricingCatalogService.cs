using Npgsql;

namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record PortalPublishedPrice(
    string ServiceCode,
    string CountryCode,
    string CurrencyCode,
    decimal TotalProviderCost,
    decimal TargetGrossMargin,
    decimal NetSellingPrice,
    string? TaxCode,
    string TaxBehavior,
    string? StripeProductId,
    string? StripePriceId);

public sealed record PortalPublishedCatalog(
    string CountryCode,
    string CurrencyCode,
    string CatalogVersion,
    DateTimeOffset EffectiveAt,
    IReadOnlyList<PortalPublishedPrice> Items);

/// <summary>
/// Reads only approved, published and enabled catalog rows from the dedicated Portal DB.
/// It never falls back to another country's price or to a live Stripe price.
/// </summary>
public sealed class PortalPricingCatalogService(IConfiguration configuration)
{
    public async Task<PortalPublishedCatalog?> GetPublishedCatalogAsync(
        string countryCode, CancellationToken cancellationToken = default)
    {
        var connectionString = configuration["PortalPricing:DatabaseConnectionString"] ??
                               configuration["PORTAL_DB_CONNECTION"] ??
                               configuration["PORTAL_PRICING_DB_CONNECTION"];
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Portal pricing database is not configured.");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT v.catalog_version, v.effective_at, i.service_code, i.country_code,
                   i.currency_code, i.total_cost, i.target_gross_margin,
                   i.net_selling_price, i.tax_code, i.tax_behavior,
                   i.stripe_product_id, i.stripe_price_id
            FROM portal.pricing_catalog_versions v
            JOIN portal.pricing_catalog_items i ON i.catalog_version = v.catalog_version
            WHERE v.publication_status = 'published'
              AND v.effective_at <= now()
              AND i.is_enabled = true
              AND i.country_code = @country
            ORDER BY v.effective_at DESC, v.created_at DESC, v.catalog_version DESC, i.service_code
            """, connection);
        command.Parameters.AddWithValue("country", countryCode);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<PortalPublishedPrice>();
        string? version = null;
        DateTimeOffset effectiveAt = default;
        string? currency = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            var rowVersion = reader.GetString(0);
            if (version is not null && !string.Equals(version, rowVersion, StringComparison.Ordinal))
                break;
            version ??= rowVersion;
            effectiveAt = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc));
            var rowCurrency = reader.GetString(4).Trim();
            if (currency is not null && !string.Equals(currency, rowCurrency, StringComparison.Ordinal))
                throw new InvalidOperationException("A published country catalog contains mixed currencies.");
            currency ??= rowCurrency;
            items.Add(new PortalPublishedPrice(
                reader.GetString(2), reader.GetString(3).Trim(), rowCurrency,
                reader.GetDecimal(5), reader.GetDecimal(6), reader.GetDecimal(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11)));
        }

        return version is null || currency is null
            ? null
            : new PortalPublishedCatalog(countryCode, currency, version, effectiveAt, items);
    }
}
