using System.Data;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace ServiceApp.WebPortal.Api.Pricing;

/// <summary>
/// Imports Twilio's public SMS CSV as immutable source evidence only.
/// It never changes Stripe, never publishes customer prices and never replaces
/// a successful snapshot unless the new feed passes all validation.
/// </summary>
public sealed class TwilioSmsPricingSyncService(
    IHttpClientFactory clients,
    IConfiguration configuration,
    ILogger<TwilioSmsPricingSyncService> logger)
{
    public const string CsvUrl = "https://assets.cdn.prod.twilio.com/pricing-csv/SMSPricing.csv";
    private const long AdvisoryLockKey = 7412050101;

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration["PORTAL_DB_CONNECTION"] ??
                               configuration.GetConnectionString("PortalDb");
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
                    logger.LogInformation("Twilio pricing sync skipped because another Portal worker holds the sync lock.");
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

                var defaultCurrency = configuration["TwilioPricing:CsvDefaultCurrency"] ?? "USD";
                var rows = TwilioSmsCsvParser.Parse(csv, defaultCurrency);
                var distinctCountries = rows.Select(x => x.CountryCode).Distinct(StringComparer.Ordinal).Count();
                if (distinctCountries < 20)
                    throw new InvalidDataException($"Twilio CSV validation failed: only {distinctCountries} countries were present.");

                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv))).ToLowerInvariant();
                var runId = Guid.NewGuid();

                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await using (var runCommand = new NpgsqlCommand("""
                    INSERT INTO portal.provider_pricing_sync_runs
                      (id, provider_code, product_code, source_url, source_sha256, source_currency,
                       row_count, sync_status, started_at, completed_at)
                    VALUES
                      (@id, 'twilio', 'programmable_sms', @url, @hash, @currency,
                       @count, 'running', now(), NULL)
                    ON CONFLICT (provider_code, product_code, source_sha256) DO NOTHING
                    RETURNING id;
                    """, connection, transaction))
                {
                    runCommand.Parameters.AddWithValue("id", runId);
                    runCommand.Parameters.AddWithValue("url", url);
                    runCommand.Parameters.AddWithValue("hash", hash);
                    runCommand.Parameters.AddWithValue("currency", defaultCurrency.ToUpperInvariant());
                    runCommand.Parameters.AddWithValue("count", rows.Count);
                    var inserted = await runCommand.ExecuteScalarAsync(cancellationToken);
                    if (inserted is null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        logger.LogInformation("Twilio pricing CSV is unchanged; existing successful snapshot retained.");
                        return;
                    }
                }

                foreach (var row in rows)
                {
                    await using var itemCommand = new NpgsqlCommand("""
                        INSERT INTO portal.provider_rate_snapshot_items
                          (sync_run_id, source_row_number, country_code, country_name, currency_code,
                           service_code, rate_type, number_type, carrier_name, mcc, mnc,
                           unit_code, provider_unit_cost, raw_record)
                        VALUES
                          (@run, @row, @country, @countryName, @currency,
                           'sms', 'outbound_sms', @numberType, @carrier, @mcc, @mnc,
                           'segment', @cost, @raw::jsonb);
                        """, connection, transaction);
                    itemCommand.Parameters.AddWithValue("run", runId);
                    itemCommand.Parameters.AddWithValue("row", row.SourceRowNumber);
                    itemCommand.Parameters.AddWithValue("country", row.CountryCode);
                    itemCommand.Parameters.AddWithValue("countryName", row.CountryName);
                    itemCommand.Parameters.AddWithValue("currency", row.CurrencyCode);
                    itemCommand.Parameters.AddWithValue("numberType", (object?)row.NumberType ?? DBNull.Value);
                    itemCommand.Parameters.AddWithValue("carrier", (object?)row.CarrierName ?? DBNull.Value);
                    itemCommand.Parameters.AddWithValue("mcc", (object?)row.Mcc ?? DBNull.Value);
                    itemCommand.Parameters.AddWithValue("mnc", (object?)row.Mnc ?? DBNull.Value);
                    itemCommand.Parameters.AddWithValue("cost", row.OutboundSmsPrice);
                    itemCommand.Parameters.AddWithValue("raw", NpgsqlDbType.Jsonb, row.RawRecordJson);
                    await itemCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var finishCommand = new NpgsqlCommand("""
                    UPDATE portal.provider_pricing_sync_runs
                    SET sync_status = 'succeeded', completed_at = now()
                    WHERE id = @id;
                    """, connection, transaction))
                {
                    finishCommand.Parameters.AddWithValue("id", runId);
                    await finishCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                logger.LogInformation(
                    "Imported Twilio public SMS pricing snapshot {SnapshotId}: {Rows} rate rows across {Countries} countries. No selling prices were published.",
                    runId, rows.Count, distinctCountries);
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
}

public sealed class TwilioSmsPricingDailyWorker(
    TwilioSmsPricingSyncService sync,
    ILogger<TwilioSmsPricingDailyWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initial import after startup, then a daily refresh at 04:15 UTC.
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        await sync.RunOnceAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            var next = now.UtcDateTime.Date.AddHours(4).AddMinutes(15);
            if (next <= now.UtcDateTime) next = next.AddDays(1);
            var delay = next - now.UtcDateTime;
            logger.LogInformation("Next Twilio SMS pricing refresh scheduled for {NextRunUtc}.", next);
            await Task.Delay(delay, stoppingToken);
            await sync.RunOnceAsync(stoppingToken);
        }
    }
}
