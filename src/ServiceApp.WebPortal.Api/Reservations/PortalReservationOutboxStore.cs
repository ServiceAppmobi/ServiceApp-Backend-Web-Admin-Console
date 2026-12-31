using System.Text.Json;
using Npgsql;

namespace ServiceApp.WebPortal.Api.Reservations;

public sealed record ReservationNotificationOutboxItem(
    Guid Id,
    Guid ReservationId,
    string EventType,
    JsonElement Payload,
    int AttemptCount,
    Guid LeaseToken);

/// <summary>
/// Tenant-scoped durable leasing for reservation notification events.
/// This class does not send email/SMS and does not resolve recipients.
/// Every operation requires a tenant already verified by the API/worker host.
/// </summary>
public sealed class PortalReservationOutboxStore(IConfiguration configuration)
{
    private string ConnectionString =>
        configuration.GetConnectionString("PortalDatabase") ??
        configuration["PORTAL_DATABASE_CONNECTION_STRING"] ??
        string.Empty;

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new PortalReservationStoreUnavailableException();
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid tenantId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('portal.tenant_id', @tenant, true)", connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ReservationNotificationOutboxItem>> ClaimBatchAsync(
        Guid tenantId, int batchSize, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || batchSize is < 1 or > 100)
            throw new ArgumentException("A valid tenant and batch size from 1 to 100 are required.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string sql = """
            WITH exhausted AS (
                UPDATE portal.reservation_notification_outbox
                SET status = 'failed', lease_token = NULL, lease_until = NULL,
                    last_error_code = COALESCE(last_error_code, 'attempt_limit_reached')
                WHERE tenant_id = @tenant
                  AND attempt_count >= max_attempts
                  AND (
                    (status = 'pending' AND available_at <= now())
                    OR (status = 'processing' AND lease_until <= now())
                  )
                RETURNING id
            ),
            candidates AS (
                SELECT id
                FROM portal.reservation_notification_outbox
                WHERE tenant_id = @tenant
                  AND attempt_count < max_attempts
                  AND (
                    (status = 'pending' AND available_at <= now())
                    OR (status = 'processing' AND lease_until <= now())
                  )
                ORDER BY available_at, created_at
                FOR UPDATE SKIP LOCKED
                LIMIT @batch
            ),
            claimed AS (
                UPDATE portal.reservation_notification_outbox AS item
                SET status = 'processing',
                    attempt_count = item.attempt_count + 1,
                    lease_token = gen_random_uuid(),
                    lease_until = now() + interval '2 minutes',
                    last_error_code = NULL
                FROM candidates
                WHERE item.id = candidates.id
                RETURNING item.id, item.reservation_id, item.event_type,
                          item.payload::text AS payload, item.attempt_count,
                          item.lease_token
            )
            SELECT id, reservation_id, event_type, payload, attempt_count, lease_token
            FROM claimed
            """;

        var items = new List<ReservationNotificationOutboxItem>();
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("batch", batchSize);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                using var document = JsonDocument.Parse(reader.GetString(3));
                items.Add(new ReservationNotificationOutboxItem(
                    reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
                    document.RootElement.Clone(), reader.GetInt32(4), reader.GetGuid(5)));
            }
        }

        await transaction.CommitAsync(ct);
        return items;
    }

    public async Task<bool> MarkSentAsync(
        Guid tenantId, Guid eventId, Guid leaseToken, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || eventId == Guid.Empty || leaseToken == Guid.Empty)
            throw new ArgumentException("Tenant, event and lease identifiers are required.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string sql = """
            UPDATE portal.reservation_notification_outbox
            SET status = 'sent', processed_at = now(),
                lease_token = NULL, lease_until = NULL, last_error_code = NULL
            WHERE tenant_id = @tenant AND id = @id
              AND status = 'processing' AND lease_token = @lease AND lease_until > now()
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("id", eventId);
        command.Parameters.AddWithValue("lease", leaseToken);
        var changed = await command.ExecuteNonQueryAsync(ct) == 1;
        await transaction.CommitAsync(ct);
        return changed;
    }

    public async Task<bool> ScheduleRetryAsync(
        Guid tenantId, Guid eventId, Guid leaseToken, string errorCode, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || eventId == Guid.Empty || leaseToken == Guid.Empty ||
            string.IsNullOrWhiteSpace(errorCode) || errorCode.Length > 120 ||
            errorCode.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
            throw new ArgumentException("A bounded error code and valid tenant/event/lease identifiers are required.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string sql = """
            UPDATE portal.reservation_notification_outbox
            SET status = CASE WHEN attempt_count >= max_attempts THEN 'failed' ELSE 'pending' END,
                available_at = CASE WHEN attempt_count >= max_attempts THEN available_at
                    ELSE now() + make_interval(secs =>
                        LEAST(3600, (30 * power(2, LEAST(attempt_count - 1, 7)))::int))
                    END,
                processed_at = CASE WHEN attempt_count >= max_attempts THEN now() ELSE NULL END,
                lease_token = NULL, lease_until = NULL, last_error_code = @error
            WHERE tenant_id = @tenant AND id = @id
              AND status = 'processing' AND lease_token = @lease AND lease_until > now()
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("id", eventId);
        command.Parameters.AddWithValue("lease", leaseToken);
        command.Parameters.AddWithValue("error", errorCode);
        var changed = await command.ExecuteNonQueryAsync(ct) == 1;
        await transaction.CommitAsync(ct);
        return changed;
    }
}
