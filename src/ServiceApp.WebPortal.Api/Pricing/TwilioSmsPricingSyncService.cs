using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record FxRateSnapshot(string BaseCurrency, string QuoteCurrency, decimal Rate, DateOnly RateDate);

/// <summary>
/// Imports Twilio's public SMS CSV and daily FX reference rates. Creates draft
/// cost-plus candidates only; incomplete costs are never published or sent to Stripe.
/// </summary>
public sealed class TwilioSmsPricingSyncService(
    IHttpClientFactory clients,
    IConfiguration configuration,
    PortalCountryResolver countryResolver,
    PortalCostPricingPolicy pricingPolicy,
    ILogger<TwilioSmsPricingSyncService> logger)
{
    public const string CsvUrl = "https://assets.cdn.prod.twilio.com/pricing-csv/SMSPricing.csv";
    private const long AdvisoryLockKey = 7412050101;

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration["PORTAL_DB_CONNECTION"] ?? configuration.GetConnectionString("PortalDb");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            logger.LogWarning("Twilio pricing sync skipped: Portal database connection is not configured.");
            return;
        }

        await using var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key);", connection))
            {
                lockCommand.Parameters.AddWithValue("key", AdvisoryLockKey);
                if (!Equals(await lockCommand.ExecuteScalarAsync(cancellationToken), true))
                {
                    logger.LogInformation("Twilio pricing sync skipped because another worker holds the sync lock.");
                    return;
                }
            }

            try
            {
                var url = configuration["TwilioPricing:SmsCsvUrl"] ?? CsvUrl;
                var client = clients.CreateClient("TwilioPricing");
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is > 25_000_000)
                    throw new InvalidDataException("Twilio pricing CSV exceeds the 25 MB safety limit.");

                var csv = await response.Content.ReadAsStringAsync(cancellationToken);
                if (Encoding.UTF8.GetByteCount(csv) > 25_000_000)
                    throw new InvalidDataException("Twilio pricing CSV exceeds the 25 MB safety limit.");

                var defaultCurrency = (configuration["TwilioPricing:CsvDefaultCurrency"] ?? "USD").ToUpperInvariant();
                var rows = TwilioSmsCsvParser.Parse(csv, defaultCurrency);
                var countries = rows.Select(x => x.CountryCode).Distinct(StringComparer.Ordinal).Count();
                if (countries < 20)
                    throw new InvalidDataException($"Twilio CSV validation failed: only {countries} countries were present.");

                var providerCurrencies = rows.Select(x => x.CurrencyCode).Distinct(StringComparer.Ordinal).ToArray();
                if (providerCurrencies.Length != 1)
                    throw new InvalidDataException("Twilio CSV contains multiple provider currencies; FX calculation requires an explicit per-row source-currency mapping.");

                var fxRates = await FetchFxRatesAsync(providerCurrencies[0], rows, cancellationToken);
                var fxHash = string.Join("|", fxRates.OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => $"{x.Key}:{x.Value.Rate}:{x.Value.RateDate:yyyy-MM-dd}"));
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv + "\nFX:" + fxHash))).ToLowerInvariant();
                var runId = Guid.NewGuid();
                var version = "twilio-sms-" + hash[..16];
                var margin = decimal.TryParse(configuration["Pricing:DraftGrossMargin"],
                    System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var configured)
                    ? configured : 0.60m;
                if (margin < PortalCostPricingPolicy.MinimumGrossMargin || margin >= 0.95m)
                    throw new InvalidOperationException("Draft gross margin must be at least 50% and below 95%.");

                await using var tx = await connection.BeginTransactionAsync(cancellationToken);
                await using (var run = new NpgsqlCommand("""
                    INSERT INTO portal.provider_pricing_sync_runs
                      (id,provider_code,product_code,source_url,source_sha256,source_currency,row_count,sync_status)
                    VALUES (@id,'twilio','programmable_sms',@url,@hash,@currency,@count,'running')
                    ON CONFLICT (provider_code,product_code,source_sha256) DO NOTHING
                    RETURNING id;
                    """, connection, tx))
                {
                    run.Parameters.AddWithValue("id", runId);
                    run.Parameters.AddWithValue("url", url);
                    run.Parameters.AddWithValue("hash", hash);
                    run.Parameters.AddWithValue("currency", providerCurrencies[0]);
                    run.Parameters.AddWithValue("count", rows.Count);
                    if (await run.ExecuteScalarAsync(cancellationToken) is null)
                    {
                        await tx.RollbackAsync(cancellationToken);
                        logger.LogInformation("Twilio + FX snapshot unchanged; previous snapshot retained.");
                        return;
                    }
                }

                foreach (var fx in fxRates.Values)
                {
                    await using var fxCommand = new NpgsqlCommand("""
                        INSERT INTO portal.provider_fx_rate_snapshots
                          (id,provider_code,base_currency,quote_currency,rate,rate_date,source_uri)
                        VALUES (@id,'frankfurter',@base,@quote,@rate,@date,@uri)
                        ON CONFLICT (provider_code,base_currency,quote_currency,rate_date)
                        DO UPDATE SET rate=EXCLUDED.rate,fetched_at=now(),source_uri=EXCLUDED.source_uri;
                        """, connection, tx);
                    fxCommand.Parameters.AddWithValue("id", Guid.NewGuid());
                    fxCommand.Parameters.AddWithValue("base", fx.BaseCurrency);
                    fxCommand.Parameters.AddWithValue("quote", fx.QuoteCurrency);
                    fxCommand.Parameters.AddWithValue("rate", fx.Rate);
                    fxCommand.Parameters.AddWithValue("date", fx.RateDate);
                    fxCommand.Parameters.AddWithValue("uri", $"https://api.frankfurter.dev/v2/rate/{fx.BaseCurrency.ToLowerInvariant()}/{fx.QuoteCurrency.ToLowerInvariant()}");
                    await fxCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                foreach (var row in rows)
                {
                    await using var item = new NpgsqlCommand("""
                        INSERT INTO portal.provider_rate_snapshot_items
                          (sync_run_id,source_row_number,country_code,country_name,currency_code,
                           service_code,rate_type,number_type,carrier_name,mcc,mnc,unit_code,provider_unit_cost,raw_record)
                        VALUES (@run,@row,@country,@name,@currency,'sms','outbound_sms',
                                @type,@carrier,@mcc,@mnc,'segment',@cost,@raw::jsonb);
                        """, connection, tx);
                    item.Parameters.AddWithValue("run", runId);
                    item.Parameters.AddWithValue("row", row.SourceRowNumber);
                    item.Parameters.AddWithValue("country", row.CountryCode);
                    item.Parameters.AddWithValue("name", row.CountryName);
                    item.Parameters.AddWithValue("currency", row.CurrencyCode);
                    item.Parameters.AddWithValue("type", (object?)row.NumberType ?? DBNull.Value);
                    item.Parameters.AddWithValue("carrier", (object?)row.CarrierName ?? DBNull.Value);
                    item.Parameters.AddWithValue("mcc", (object?)row.Mcc ?? DBNull.Value);
                    item.Parameters.AddWithValue("mnc", (object?)row.Mnc ?? DBNull.Value);
                    item.Parameters.AddWithValue("cost", row.OutboundSmsPrice);
                    item.Parameters.AddWithValue("raw", NpgsqlDbType.Jsonb, row.RawRecordJson);
                    await item.ExecuteNonQueryAsync(cancellationToken);

                    var localCurrency = countryResolver.CurrencyCodeForCountry(row.CountryCode);
                    if (string.IsNullOrWhiteSpace(localCurrency) ||
                        !fxRates.TryGetValue(localCurrency, out var fx))
                    {
                        logger.LogWarning("Missing verified local FX for {Country}; draft tariff skipped.", row.CountryCode);
                        continue;
                    }

                    var localCost = row.OutboundSmsPrice * fx.Rate;
                    var candidate = pricingPolicy.Calculate(localCurrency,
                        [new ProviderCostComponent("twilio_sms_base", localCost, localCurrency)],
                        margin, MinorUnits(localCurrency));
                    var carrier = new string((row.CarrierName ?? "all").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).Take(12).ToArray());
                    var category = $"outbound:{row.NumberType ?? "all"}:{carrier}:{row.Mcc ?? "na"}:{row.Mnc ?? "na"}";

                    await using var price = new NpgsqlCommand("""
                        INSERT INTO portal.service_price_catalog
                          (id,country_code,service_code,display_name,rate_category,billing_unit,
                           currency_code,provider_currency_code,fx_rate_date,cost_completeness_status,
                           provider_cost,carrier_cost,allocated_fixed_cost,fx_rate,other_variable_cost,
                           target_gross_margin,selling_price,tax_behavior,pricing_status,
                           source_sync_run_id,pricing_version,effective_from)
                        VALUES
                          (@id,@country,'sms_segment','SMS outbound per segment',@category,'segment',
                           @currency,@providerCurrency,@fxDate,'incomplete',
                           @providerCost,0,0,@fxRate,0,@margin,@sellingPrice,'unspecified','draft',
                           @run,@version,now())
                        ON CONFLICT (country_code,service_code,rate_category,pricing_version) DO NOTHING;
                        """, connection, tx);
                    price.Parameters.AddWithValue("id", Guid.NewGuid());
                    price.Parameters.AddWithValue("country", row.CountryCode);
                    price.Parameters.AddWithValue("category", category);
                    price.Parameters.AddWithValue("currency", localCurrency);
                    price.Parameters.AddWithValue("providerCurrency", row.CurrencyCode);
                    price.Parameters.AddWithValue("fxDate", fx.RateDate);
                    price.Parameters.AddWithValue("providerCost", row.OutboundSmsPrice);
                    price.Parameters.AddWithValue("fxRate", fx.Rate);
                    price.Parameters.AddWithValue("margin", margin);
                    price.Parameters.AddWithValue("sellingPrice", candidate.SellingPrice);
                    price.Parameters.AddWithValue("run", runId);
                    price.Parameters.AddWithValue("version", version);
                    await price.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var finish = new NpgsqlCommand("""
                    UPDATE portal.provider_pricing_sync_runs
                    SET sync_status='succeeded',completed_at=now() WHERE id=@id;
                    """, connection, tx))
                {
                    finish.Parameters.AddWithValue("id", runId);
                    await finish.ExecuteNonQueryAsync(cancellationToken);
                }

                await tx.CommitAsync(cancellationToken);
                logger.LogInformation(
                    "Imported Twilio SMS snapshot {SnapshotId}: {Rows} rate rows, {Countries} countries, {FxPairs} FX pairs. Drafts created; none published.",
                    runId, rows.Count, countries, fxRates.Count);
            }
            finally
            {
                await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(@key);", connection);
                unlock.Parameters.AddWithValue("key", AdvisoryLockKey);
                await unlock.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Twilio SMS pricing import failed. Last successful snapshot remains unchanged.");
        }
    }

    private async Task<IReadOnlyDictionary<string, FxRateSnapshot>> FetchFxRatesAsync(
        string baseCurrency, IReadOnlyList<TwilioSmsRateRow> rows, CancellationToken cancellationToken)
    {
        var targets = rows.Select(x => countryResolver.CurrencyCodeForCountry(x.CountryCode))
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.ToUpperInvariant())
            .Distinct(StringComparer.Ordinal).ToArray();
        var result = new Dictionary<string, FxRateSnapshot>(StringComparer.Ordinal);
        if (targets.Contains(baseCurrency, StringComparer.Ordinal))
            result[baseCurrency] = new FxRateSnapshot(baseCurrency, baseCurrency, 1m, DateOnly.FromDateTime(DateTime.UtcNow));

        var quotes = targets.Where(x => x != baseCurrency).ToArray();
        if (quotes.Length == 0) return result;

        try
        {
            var client = clients.CreateClient("FxRates");
            var url = $"v2/rates?base={Uri.EscapeDataString(baseCurrency)}&quotes={Uri.EscapeDataString(string.Join(",", quotes))}";
            using var response = await client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var quote = row.GetProperty("quote").GetString()?.ToUpperInvariant();
                var rate = row.GetProperty("rate");
                var date = row.GetProperty("date").GetString();
                if (quote is null || !rate.TryGetDecimal(out var value) || value <= 0 ||
                    !DateOnly.TryParse(date, out var rateDate)) continue;
                result[quote] = new FxRateSnapshot(baseCurrency, quote, value, rateDate);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Daily FX lookup failed; no local draft candidates will be created for non-{Currency} markets.", baseCurrency);
        }
        return result;
    }

    private static int MinorUnits(string currency) => currency switch
    {
        "BHD" or "JOD" or "KWD" or "OMR" or "TND" => 3,
        "CLP" or "IDR" or "JPY" or "KRW" or "PYG" or "UGX" or "VND" => 0,
        _ => 2
    };
}

public sealed class TwilioSmsPricingDailyWorker(
    TwilioSmsPricingSyncService sync,
    ILogger<TwilioSmsPricingDailyWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        await sync.RunOnceAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            var next = now.UtcDateTime.Date.AddHours(4).AddMinutes(15);
            if (next <= now.UtcDateTime) next = next.AddDays(1);
            logger.LogInformation("Next Twilio SMS pricing refresh scheduled for {NextRunUtc}.", next);
            await Task.Delay(next - now.UtcDateTime, stoppingToken);
            await sync.RunOnceAsync(stoppingToken);
        }
    }
}
