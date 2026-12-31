using System.Text.Json;
using Npgsql;

namespace ServiceApp.WebPortal.Api.Reservations;

public sealed class PortalReservationStoreUnavailableException : Exception
{
    public PortalReservationStoreUnavailableException()
        : base("Portal reservation storage is not configured.") { }
}

public sealed record UpdateReservationResourceRequest(
    string Name, string? Description, int Capacity, bool Active, JsonElement? Attributes);

public sealed record CreateReservationResourceRequest(
    Guid CommunityId,
    string Name,
    string? Description,
    int Capacity,
    ReservationPolicy Policy,
    JsonElement? Attributes,
    JsonElement? ModuleOptions = null);

public sealed record CreateReservationRequest(
    Guid ResourceId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int PartySize,
    string IdempotencyKey,
    JsonElement? Details);

public sealed record ReservationDecisionRequest(string? Reason);

public sealed record ReservationCalendarSnapshot(
    IReadOnlyList<object> Resources,
    IReadOnlyList<object> Reservations,
    IReadOnlyList<object> Blocks);

public sealed record RescheduleReservationRequest(
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, int PartySize, string? Reason);

public sealed record ReservationModulePolicy(string TimeZoneId, int BookingHorizonDays, int MinimumLeadTimeMinutes, int CancellationDeadlineMinutes, bool RequiresApproval, JsonElement? OperatingHours = null);

public sealed record UpdateReservationModuleSettingsRequest(bool Enabled, ReservationModulePolicy Policy);

public sealed record ReservationAvailabilityBlockRequest(
    Guid ResourceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Reason);

/// <summary>
/// PostgreSQL persistence for the dedicated Portal reservation domain.
/// Every method establishes transaction-local RLS context before touching
/// tenant tables. The tenant ID is resolved from the authenticated CRM
/// manager relationship by the endpoint layer, never trusted from a body.
/// </summary>
public sealed class PortalReservationStore(IConfiguration configuration)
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

    // PostgreSQL jsonb values must be emitted as JSON values, not JSON-encoded strings.
    // Clone the root element so it remains valid after the temporary document is disposed.
    private static JsonElement ReadJsonElement(NpgsqlDataReader reader, int ordinal)
    {
        using var document = JsonDocument.Parse(reader.GetString(ordinal));
        return document.RootElement.Clone();
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('portal.tenant_id', @tenant, true)", connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<object>> GetModulesAsync(Guid tenantId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string sql = """
            SELECT module_key, is_enabled, time_zone_id, booking_horizon_days,
                   minimum_lead_time_minutes, cancellation_deadline_minutes,
                   requires_approval, policy_version, operating_hours
            FROM portal.reservation_module_settings
            WHERE tenant_id = @tenant
            ORDER BY module_key
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new
            {
                moduleKey = reader.GetString(0),
                enabled = reader.GetBoolean(1),
                timeZoneId = reader.GetString(2),
                bookingHorizonDays = reader.GetInt32(3),
                minimumLeadTimeMinutes = reader.GetInt32(4),
                cancellationDeadlineMinutes = reader.GetInt32(5),
                requiresApproval = reader.GetBoolean(6),
                policyVersion = reader.GetInt32(7),
                operatingHours = ReadJsonElement(reader, 8)
            });
        await reader.CloseAsync();
        await transaction.CommitAsync(ct);
        return rows;
    }

    public async Task<IReadOnlyList<object>> GetResourcesAsync(
        Guid tenantId, Guid communityId, string moduleKey, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string sql = """
            SELECT r.id, r.name, r.description, r.capacity, r.is_exclusive,
                   r.is_active, r.attributes,
                   p.slot_duration_minutes, p.maximum_reservation_minutes,
                   p.turnover_buffer_minutes, p.maximum_party_size, p.module_options
            FROM portal.reservation_resources r
            JOIN portal.reservation_resource_policies p
              ON p.tenant_id = r.tenant_id AND p.resource_id = r.id
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = r.tenant_id AND m.id = r.module_settings_id
            WHERE r.tenant_id = @tenant AND r.community_crm_id = @community
              AND r.module_key = @module AND m.is_enabled = true
            ORDER BY r.name
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("module", moduleKey);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new
            {
                id = reader.GetGuid(0),
                name = reader.GetString(1),
                description = reader.IsDBNull(2) ? null : reader.GetString(2),
                capacity = reader.GetInt32(3),
                exclusive = reader.GetBoolean(4),
                active = reader.GetBoolean(5),
                attributes = ReadJsonElement(reader, 6),
                slotDurationMinutes = reader.GetInt32(7),
                maximumReservationMinutes = reader.GetInt32(8),
                turnoverBufferMinutes = reader.GetInt32(9),
                maximumPartySize = reader.GetInt32(10),
                moduleOptions = ReadJsonElement(reader, 11)
            });
        await reader.CloseAsync();
        await transaction.CommitAsync(ct);
        return rows;
    }

    public async Task<Guid> CreateResourceAsync(
        Guid tenantId, string moduleKey, CreateReservationResourceRequest request, string subject, CancellationToken ct)
    {
        if (!ReservationModuleCatalog.TryGet(moduleKey, out var module) || module is null)
            throw new ArgumentException("Unknown reservation module.");
        if (request.CommunityId == Guid.Empty || string.IsNullOrWhiteSpace(request.Name) ||
            request.Name.Trim().Length > 200)
            throw new ArgumentException("Community and a resource name of at most 200 characters are required.");
        if (request.Attributes is { ValueKind: not JsonValueKind.Object })
            throw new ArgumentException("Resource attributes must be a JSON object.");
        if (request.Capacity <= 0 || request.Capacity != request.Policy.Capacity ||
            (module.RequiresExclusiveResource && request.Capacity != 1))
            throw new ArgumentException("Resource capacity must match the validated module policy.");

        var errors = ReservationPolicyRules.Validate(module, request.Policy).ToList();
        if (request.ModuleOptions is { ValueKind: not JsonValueKind.Object })
            errors.Add("Module-specific options must be a JSON object.");
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        await EnsureNoFutureReservationsForModuleAsync(
            connection, transaction, tenantId, request.CommunityId, moduleKey, ct);

        var moduleId = Guid.NewGuid();
        const string moduleSql = """
            INSERT INTO portal.reservation_module_settings
              (id, tenant_id, community_crm_id, module_key, is_enabled, time_zone_id,
               booking_horizon_days, minimum_lead_time_minutes,
               cancellation_deadline_minutes, requires_approval, operating_hours)
            VALUES (@id, @tenant, @community, @module, true, @timezone,
                    @horizon, @lead, @cancel, @approval, @hours::jsonb)
            ON CONFLICT (tenant_id, community_crm_id, module_key)
            DO UPDATE SET
                time_zone_id = EXCLUDED.time_zone_id,
                booking_horizon_days = EXCLUDED.booking_horizon_days,
                minimum_lead_time_minutes = EXCLUDED.minimum_lead_time_minutes,
                cancellation_deadline_minutes = EXCLUDED.cancellation_deadline_minutes,
                requires_approval = EXCLUDED.requires_approval,
                operating_hours = EXCLUDED.operating_hours,
                is_enabled = true,
                policy_version = portal.reservation_module_settings.policy_version + 1,
                updated_at = now()
            RETURNING id
            """;
        await using (var command = new NpgsqlCommand(moduleSql, connection, transaction))
        {
            command.Parameters.AddWithValue("id", moduleId);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", request.CommunityId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("timezone", request.Policy.TimeZoneId);
            command.Parameters.AddWithValue("horizon", request.Policy.BookingHorizonDays);
            command.Parameters.AddWithValue("lead", request.Policy.MinimumLeadTimeMinutes);
            command.Parameters.AddWithValue("cancel", request.Policy.CancellationDeadlineMinutes);
            command.Parameters.AddWithValue("approval", request.Policy.RequiresApproval);
            command.Parameters.AddWithValue("hours", request.Policy.OperatingHours?.GetRawText() ?? "{}");
            moduleId = (Guid)(await command.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException("Could not create reservation module settings."));
        }

        var resourceId = Guid.NewGuid();
        const string resourceSql = """
            INSERT INTO portal.reservation_resources
              (id, tenant_id, community_crm_id, module_settings_id, module_key,
               name, description, capacity, is_exclusive, attributes)
            VALUES (@id, @tenant, @community, @moduleId, @module,
                    @name, @description, @capacity, @exclusive, @attributes::jsonb)
            """;
        await using (var command = new NpgsqlCommand(resourceSql, connection, transaction))
        {
            command.Parameters.AddWithValue("id", resourceId);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", request.CommunityId);
            command.Parameters.AddWithValue("moduleId", moduleId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("name", request.Name.Trim());
            command.Parameters.AddWithValue("description", (object?)request.Description ?? DBNull.Value);
            command.Parameters.AddWithValue("capacity", request.Capacity);
            command.Parameters.AddWithValue("exclusive", module.RequiresExclusiveResource);
            command.Parameters.AddWithValue("attributes", request.Attributes?.GetRawText() ?? "{}");
            await command.ExecuteNonQueryAsync(ct);
        }

        const string policySql = """
            INSERT INTO portal.reservation_resource_policies
              (id, tenant_id, resource_id, slot_duration_minutes,
               maximum_reservation_minutes, turnover_buffer_minutes, maximum_party_size, module_options)
            VALUES (@id, @tenant, @resource, @slot, @maximum, @buffer, @party, @options::jsonb)
            """;
        await using (var command = new NpgsqlCommand(policySql, connection, transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("slot", request.Policy.SlotDurationMinutes);
            command.Parameters.AddWithValue("maximum", request.Policy.MaximumReservationMinutes);
            command.Parameters.AddWithValue("buffer", request.Policy.TurnoverBufferMinutes);
            command.Parameters.AddWithValue("party", request.Policy.Capacity);
            command.Parameters.AddWithValue("options", request.ModuleOptions?.GetRawText() ?? "{}");
            await command.ExecuteNonQueryAsync(ct);
        }

        await AddConfigurationAuditAsync(connection, transaction, tenantId,
            request.CommunityId, moduleKey, resourceId, subject, "resource_created",
            JsonSerializer.Serialize(new { request.Name, request.Capacity }), ct);
        await transaction.CommitAsync(ct);
        return resourceId;
    }



    public async Task UpdateResourceAsync(
        Guid tenantId, Guid resourceId, string moduleKey,
        UpdateReservationResourceRequest request, string subject, CancellationToken ct)
    {
        if (!ReservationModuleCatalog.TryGet(moduleKey, out var module) || module is null)
            throw new ArgumentException("Unknown reservation module.");
        if (resourceId == Guid.Empty || string.IsNullOrWhiteSpace(request.Name) ||
            request.Name.Trim().Length > 200 || request.Capacity <= 0 ||
            (module.RequiresExclusiveResource && request.Capacity != 1) ||
            request.Attributes is { ValueKind: not JsonValueKind.Object })
            throw new ArgumentException("Resource details or capacity are invalid.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string activeSql = """
            SELECT r.capacity,
              EXISTS (
                SELECT 1 FROM portal.reservations b
                WHERE b.tenant_id = r.tenant_id AND b.resource_id = r.id
                  AND b.status IN ('requested', 'confirmed')
                  AND b.ends_at > now())
            FROM portal.reservation_resources r
            WHERE r.tenant_id = @tenant AND r.id = @resource AND r.module_key = @module
            FOR UPDATE
            """;
        await using (var command = new NpgsqlCommand(activeSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("module", moduleKey);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Resource was not found in the selected module.");
            var currentCapacity = reader.GetInt32(0);
            var hasActiveFutureReservations = reader.GetBoolean(1);
            if (hasActiveFutureReservations && (!request.Active || request.Capacity != currentCapacity))
                throw new InvalidOperationException(
                    "Resource cannot be deactivated or have its capacity changed while active reservations exist.");
        }

        const string updateSql = """
            UPDATE portal.reservation_resources
            SET name = @name, description = @description, capacity = @capacity,
                is_active = @active, attributes = @attributes::jsonb, updated_at = now()
            WHERE tenant_id = @tenant AND id = @resource AND module_key = @module
            RETURNING id
            """;
        await using (var command = new NpgsqlCommand(updateSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("name", request.Name.Trim());
            command.Parameters.AddWithValue("description", (object?)request.Description ?? DBNull.Value);
            command.Parameters.AddWithValue("capacity", request.Capacity);
            command.Parameters.AddWithValue("active", request.Active);
            command.Parameters.AddWithValue("attributes", request.Attributes?.GetRawText() ?? "{}");
            if (await command.ExecuteScalarAsync(ct) is not Guid)
                throw new KeyNotFoundException("Resource was not found in the selected module.");
        }

        const string policySql = """
            UPDATE portal.reservation_resource_policies
            SET maximum_party_size = @capacity, updated_at = now()
            WHERE tenant_id = @tenant AND resource_id = @resource
            """;
        await using (var command = new NpgsqlCommand(policySql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("capacity", request.Capacity);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AddConfigurationAuditAsync(connection, transaction, tenantId,
            tenantId, moduleKey, resourceId, subject, "resource_updated",
            JsonSerializer.Serialize(new { request.Name, request.Capacity, request.Active }), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task UpdateModuleSettingsAsync(
        Guid tenantId, Guid communityId, string moduleKey,
        bool enabled, ReservationModulePolicy policy, string subject, CancellationToken ct)
    {
        if (!ReservationModuleCatalog.TryGet(moduleKey, out var module) || module is null)
            throw new ArgumentException("Unknown reservation module.");
        var errors = ReservationPolicyRules.ValidateModuleSettings(module, policy);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        await EnsureNoFutureReservationsForModuleAsync(
            connection, transaction, tenantId, communityId, moduleKey, ct);
        const string sql = """
            INSERT INTO portal.reservation_module_settings
              (id, tenant_id, community_crm_id, module_key, is_enabled, time_zone_id,
               booking_horizon_days, minimum_lead_time_minutes,
               cancellation_deadline_minutes, requires_approval, operating_hours)
            VALUES (@id, @tenant, @community, @module, @enabled, @timezone,
                    @horizon, @lead, @cancel, @approval, @hours::jsonb)
            ON CONFLICT (tenant_id, community_crm_id, module_key)
            DO UPDATE SET
                is_enabled = EXCLUDED.is_enabled,
                time_zone_id = EXCLUDED.time_zone_id,
                booking_horizon_days = EXCLUDED.booking_horizon_days,
                minimum_lead_time_minutes = EXCLUDED.minimum_lead_time_minutes,
                cancellation_deadline_minutes = EXCLUDED.cancellation_deadline_minutes,
                requires_approval = EXCLUDED.requires_approval,
                operating_hours = EXCLUDED.operating_hours,
                policy_version = portal.reservation_module_settings.policy_version + 1,
                updated_at = now()
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("module", moduleKey);
        command.Parameters.AddWithValue("enabled", enabled);
        command.Parameters.AddWithValue("timezone", policy.TimeZoneId);
        command.Parameters.AddWithValue("horizon", policy.BookingHorizonDays);
        command.Parameters.AddWithValue("lead", policy.MinimumLeadTimeMinutes);
        command.Parameters.AddWithValue("cancel", policy.CancellationDeadlineMinutes);
        command.Parameters.AddWithValue("approval", policy.RequiresApproval);
        command.Parameters.AddWithValue("hours", policy.OperatingHours?.GetRawText() ?? "{}");
        await command.ExecuteNonQueryAsync(ct);
        await AddConfigurationAuditAsync(connection, transaction, tenantId,
            communityId, moduleKey, null, subject, "module_settings_updated",
            JsonSerializer.Serialize(new { enabled, policy.TimeZoneId, policy.BookingHorizonDays,
                policy.MinimumLeadTimeMinutes, policy.CancellationDeadlineMinutes,
                policy.RequiresApproval }), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Guid> CreateAvailabilityBlockAsync(
        Guid tenantId, string moduleKey, ReservationAvailabilityBlockRequest request,
        string subject, CancellationToken ct)
    {
        if (request.ResourceId == Guid.Empty || request.EndsAt <= request.StartsAt ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500 ||
            string.IsNullOrWhiteSpace(subject) || subject.Length > 200)
            throw new ArgumentException("Resource, valid interval, reason and actor are required.");
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string resourceSql = """
            SELECT r.community_crm_id
            FROM portal.reservation_resources r
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = r.tenant_id AND m.id = r.module_settings_id
            WHERE r.tenant_id = @tenant AND r.id = @resource
              AND r.module_key = @module AND r.is_active = true AND m.is_enabled = true
            FOR UPDATE OF r
            """;
        Guid communityId;
        await using (var resourceCommand = new NpgsqlCommand(resourceSql, connection, transaction))
        {
            resourceCommand.Parameters.AddWithValue("tenant", tenantId);
            resourceCommand.Parameters.AddWithValue("resource", request.ResourceId);
            resourceCommand.Parameters.AddWithValue("module", moduleKey);
            var value = await resourceCommand.ExecuteScalarAsync(ct);
            communityId = value as Guid? ?? throw new KeyNotFoundException(
                "Active resource in the selected module was not found.");
        }

        const string conflictSql = """
            SELECT EXISTS (
              SELECT 1
              FROM portal.reservations r
              JOIN portal.reservation_resource_policies p
                ON p.tenant_id = r.tenant_id AND p.resource_id = r.resource_id
              WHERE r.tenant_id = @tenant AND r.resource_id = @resource
                AND r.status IN ('requested', 'confirmed')
                AND r.starts_at < @end + (p.turnover_buffer_minutes * interval '1 minute')
                AND r.ends_at > @start - (p.turnover_buffer_minutes * interval '1 minute'))
            """;
        await using (var conflictCommand = new NpgsqlCommand(conflictSql, connection, transaction))
        {
            conflictCommand.Parameters.AddWithValue("tenant", tenantId);
            conflictCommand.Parameters.AddWithValue("resource", request.ResourceId);
            conflictCommand.Parameters.AddWithValue("start", request.StartsAt);
            conflictCommand.Parameters.AddWithValue("end", request.EndsAt);
            if ((bool)(await conflictCommand.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException(
                    "An availability block cannot overlap an active reservation.");
        }

        const string sql = """
            INSERT INTO portal.reservation_availability_blocks
              (id, tenant_id, community_crm_id, resource_id, starts_at, ends_at,
               reason, created_by_subject)
            VALUES (@id, @tenant, @community, @resource, @start, @end,
                    @reason, @subject)
            RETURNING id
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        var id = Guid.NewGuid();
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("resource", request.ResourceId);
        command.Parameters.AddWithValue("start", request.StartsAt);
        command.Parameters.AddWithValue("end", request.EndsAt);
        command.Parameters.AddWithValue("reason", request.Reason.Trim());
        command.Parameters.AddWithValue("subject", subject);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is not Guid)
            throw new KeyNotFoundException("Active resource in the selected module was not found.");
        await AddConfigurationAuditAsync(connection, transaction, tenantId,
            communityId, moduleKey, request.ResourceId, subject, "availability_block_created",
            JsonSerializer.Serialize(new { request.StartsAt, request.EndsAt, request.Reason }), ct);
        await transaction.CommitAsync(ct);
        return id;
    }


    public async Task DeleteAvailabilityBlockAsync(
        Guid tenantId, Guid blockId, string moduleKey, string subject, CancellationToken ct)
    {
        if (blockId == Guid.Empty || string.IsNullOrWhiteSpace(subject))
            throw new ArgumentException("Availability block and actor are required.");
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string selectSql = """
            SELECT community_crm_id, resource_id, reason
            FROM portal.reservation_availability_blocks
            WHERE tenant_id = @tenant AND id = @block
            FOR UPDATE
            """;
        Guid communityId;
        Guid resourceId;
        string reason;
        await using (var command = new NpgsqlCommand(selectSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("block", blockId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Availability block was not found.");
            communityId = reader.GetGuid(0);
            resourceId = reader.GetGuid(1);
            reason = reader.GetString(2);
        }

        const string deleteSql = """
            DELETE FROM portal.reservation_availability_blocks b
            USING portal.reservation_resources r
            WHERE b.tenant_id = @tenant AND b.id = @block
              AND r.tenant_id = b.tenant_id AND r.id = b.resource_id
              AND r.module_key = @module
            """;
        await using (var command = new NpgsqlCommand(deleteSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("block", blockId);
            command.Parameters.AddWithValue("module", moduleKey);
            if (await command.ExecuteNonQueryAsync(ct) == 0)
                throw new KeyNotFoundException("Availability block was not found in the selected module.");
        }
        await AddConfigurationAuditAsync(connection, transaction, tenantId,
            communityId, moduleKey, resourceId, subject, "availability_block_removed",
            JsonSerializer.Serialize(new { blockId, reason }), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Guid> CreateReservationAsync(
        Guid tenantId, Guid resourceId, Guid crmContactId, string subject,
        CreateReservationRequest request, CancellationToken ct)
    {
        if (resourceId == Guid.Empty || crmContactId == Guid.Empty ||
            string.IsNullOrWhiteSpace(subject) || subject.Length > 200 ||
            string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 200 ||
            request.Details is { ValueKind: not JsonValueKind.Object })
            throw new ArgumentException("Reservation identity and idempotency key are required.");
        if (request.EndsAt <= request.StartsAt || request.PartySize <= 0)
            throw new ArgumentException("Reservation interval or party size is invalid.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string resourceSql = """
            SELECT r.community_crm_id, r.module_key, r.capacity, r.is_active,
                   m.is_enabled, m.time_zone_id, m.booking_horizon_days,
                   m.minimum_lead_time_minutes, m.requires_approval,
                   m.operating_hours, p.slot_duration_minutes, p.maximum_reservation_minutes,
                   p.turnover_buffer_minutes, p.maximum_party_size
            FROM portal.reservation_resources r
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = r.tenant_id AND m.id = r.module_settings_id
            JOIN portal.reservation_resource_policies p
              ON p.tenant_id = r.tenant_id AND p.resource_id = r.id
            WHERE r.tenant_id = @tenant AND r.id = @resource
            FOR UPDATE OF r
            """;
        Guid communityId;
        string moduleKey;
        int capacity, horizon, lead, slot, maxDuration, buffer, maxParty;
        bool active, enabled, approval;
        string timezone;
        string operatingHours;
        await using (var command = new NpgsqlCommand(resourceSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Reservation resource was not found.");
            communityId = reader.GetGuid(0);
            moduleKey = reader.GetString(1);
            capacity = reader.GetInt32(2);
            active = reader.GetBoolean(3);
            enabled = reader.GetBoolean(4);
            timezone = reader.GetString(5);
            horizon = reader.GetInt32(6);
            lead = reader.GetInt32(7);
            approval = reader.GetBoolean(8);
            operatingHours = reader.GetString(9);
            slot = reader.GetInt32(10);
            maxDuration = reader.GetInt32(11);
            buffer = reader.GetInt32(12);
            maxParty = reader.GetInt32(13);
        }

        if (!active || !enabled) throw new InvalidOperationException("Reservation module or resource is disabled.");
        if (request.PartySize > maxParty) throw new ArgumentException("Party size exceeds the configured limit.");
        var durationMinutes = (request.EndsAt - request.StartsAt).TotalMinutes;
        if (durationMinutes > maxDuration || durationMinutes < slot ||
            Math.Abs(durationMinutes / slot - Math.Round(durationMinutes / slot)) > 0.000001)
            throw new ArgumentException("Reservation duration does not match the configured slot policy.");

        if (!ReservationAvailabilityRules.IsWithinOperatingHours(request.StartsAt, request.EndsAt, timezone, operatingHours))
            throw new InvalidOperationException("Reservation is outside the configured operating hours.");

        var now = DateTimeOffset.UtcNow;
        if (request.StartsAt < now.AddMinutes(lead) ||
            request.StartsAt > now.AddDays(horizon))
            throw new ArgumentException("Reservation is outside the configured lead-time or booking horizon.");

        const string idempotencySql = """
            SELECT id FROM portal.reservations
            WHERE tenant_id = @tenant AND idempotency_key = @key
            """;
        await using (var command = new NpgsqlCommand(idempotencySql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("key", request.IdempotencyKey);
            var existing = await command.ExecuteScalarAsync(ct);
            if (existing is Guid existingId)
            {
                await transaction.CommitAsync(ct);
                return existingId;
            }
        }

        const string blockSql = """
            SELECT EXISTS (
              SELECT 1 FROM portal.reservation_availability_blocks
              WHERE tenant_id = @tenant AND resource_id = @resource
                AND starts_at < @end + (@buffer * interval '1 minute')
                AND ends_at > @start - (@buffer * interval '1 minute'))
            """;
        await using (var command = new NpgsqlCommand(blockSql, connection, transaction))
        {
            AddIntervalParameters(command, tenantId, resourceId, request, buffer);
            if ((bool)(await command.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException("Resource is blocked during the requested interval.");
        }

        const string occupancySql = """
            WITH overlapping AS (
              SELECT
                GREATEST(r.starts_at - (p.turnover_buffer_minutes * interval '1 minute'), @start) AS occupied_from,
                LEAST(r.ends_at + (p.turnover_buffer_minutes * interval '1 minute'), @end) AS occupied_to,
                r.party_size
              FROM portal.reservations r
              JOIN portal.reservation_resource_policies p
                ON p.tenant_id = r.tenant_id AND p.resource_id = r.resource_id
              WHERE r.tenant_id = @tenant AND r.resource_id = @resource
                AND r.status IN ('requested', 'confirmed')
                AND r.starts_at < @end + (p.turnover_buffer_minutes * interval '1 minute')
                AND r.ends_at > @start - (p.turnover_buffer_minutes * interval '1 minute')
            ),
            events AS (
              SELECT occupied_from AS event_at, party_size AS delta FROM overlapping
              UNION ALL
              SELECT occupied_to AS event_at, -party_size AS delta FROM overlapping
            ),
            occupancy AS (
              SELECT SUM(delta) OVER (ORDER BY event_at, delta ROWS UNBOUNDED PRECEDING) AS occupied
              FROM events
            )
            SELECT COALESCE(MAX(occupied), 0) FROM occupancy
            """;
        int occupied;
        await using (var command = new NpgsqlCommand(occupancySql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("start", request.StartsAt);
            command.Parameters.AddWithValue("end", request.EndsAt);
            occupied = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }
        if (occupied + request.PartySize > capacity)
            throw new InvalidOperationException("The resource has insufficient availability for this interval.");

        var reservationId = Guid.NewGuid();
        var status = approval ? "requested" : "confirmed";
        const string insertSql = """
            INSERT INTO portal.reservations
              (id, tenant_id, community_crm_id, resource_id, module_key,
               requested_by_crm_contact_id, created_by_subject, starts_at, ends_at,
               status, party_size, details, idempotency_key)
            VALUES (@id, @tenant, @community, @resource, @module,
                    @contact, @subject, @start, @end, @status, @party,
                    @details::jsonb, @key)
            """;
        await using (var command = new NpgsqlCommand(insertSql, connection, transaction))
        {
            command.Parameters.AddWithValue("id", reservationId);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", communityId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("contact", crmContactId);
            command.Parameters.AddWithValue("subject", subject);
            command.Parameters.AddWithValue("start", request.StartsAt);
            command.Parameters.AddWithValue("end", request.EndsAt);
            command.Parameters.AddWithValue("status", status);
            command.Parameters.AddWithValue("party", request.PartySize);
            command.Parameters.AddWithValue("details", request.Details?.GetRawText() ?? "{}");
            command.Parameters.AddWithValue("key", request.IdempotencyKey);
            await command.ExecuteNonQueryAsync(ct);
        }

        await AddAuditAsync(connection, transaction, tenantId, reservationId, subject,
            crmContactId, "created", null, status, null, ct);
        await transaction.CommitAsync(ct);
        return reservationId;
    }


    public async Task RescheduleReservationAsync(
        Guid tenantId, Guid reservationId, string subject, Guid crmContactId,
        RescheduleReservationRequest request, CancellationToken ct)
    {
        if (reservationId == Guid.Empty || string.IsNullOrWhiteSpace(subject) ||
            subject.Length > 200 || crmContactId == Guid.Empty ||
            request.EndsAt <= request.StartsAt || request.PartySize <= 0 ||
            (request.Reason?.Length ?? 0) > 1000)
            throw new ArgumentException("Reservation update payload is invalid.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        const string reservationSql = """
            SELECT resource_id, status
            FROM portal.reservations
            WHERE tenant_id = @tenant AND id = @reservation
            FOR UPDATE
            """;
        Guid resourceId;
        string status;
        await using (var command = new NpgsqlCommand(reservationSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("reservation", reservationId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Reservation was not found.");
            resourceId = reader.GetGuid(0);
            status = reader.GetString(1);
        }
        if (status != "requested")
            throw new InvalidOperationException("Only a pending reservation can be edited.");

        const string resourceSql = """
            SELECT r.capacity, r.is_active, m.is_enabled, m.time_zone_id,
                   m.booking_horizon_days, m.minimum_lead_time_minutes,
                   p.slot_duration_minutes, p.maximum_reservation_minutes,
                   p.turnover_buffer_minutes, p.maximum_party_size,
                   m.operating_hours
            FROM portal.reservation_resources r
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = r.tenant_id AND m.id = r.module_settings_id
            JOIN portal.reservation_resource_policies p
              ON p.tenant_id = r.tenant_id AND p.resource_id = r.id
            WHERE r.tenant_id = @tenant AND r.id = @resource
            FOR UPDATE OF r
            """;
        int capacity, horizon, lead, slot, maxDuration, buffer, maxParty;
        bool active, enabled;
        string timezone, operatingHours;
        await using (var command = new NpgsqlCommand(resourceSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Reservation resource was not found.");
            capacity = reader.GetInt32(0);
            active = reader.GetBoolean(1);
            enabled = reader.GetBoolean(2);
            timezone = reader.GetString(3);
            horizon = reader.GetInt32(4);
            lead = reader.GetInt32(5);
            slot = reader.GetInt32(6);
            maxDuration = reader.GetInt32(7);
            buffer = reader.GetInt32(8);
            maxParty = reader.GetInt32(9);
            operatingHours = reader.GetString(10);
        }
        if (!active || !enabled)
            throw new InvalidOperationException("Disabled resource or module cannot be rescheduled.");
        var durationMinutes = (request.EndsAt - request.StartsAt).TotalMinutes;
        if (request.PartySize > maxParty || durationMinutes < slot ||
            durationMinutes > maxDuration ||
            Math.Abs(durationMinutes / slot - Math.Round(durationMinutes / slot)) > 0.000001)
            throw new ArgumentException("Updated party size or duration violates the resource policy.");
        var now = DateTimeOffset.UtcNow;
        if (request.StartsAt < now.AddMinutes(lead) ||
            request.StartsAt > now.AddDays(horizon) ||
            !ReservationAvailabilityRules.IsWithinOperatingHours(
                request.StartsAt, request.EndsAt, timezone, operatingHours))
            throw new InvalidOperationException("Updated interval is outside the configured booking window or operating hours.");

        const string blockSql = """
            SELECT EXISTS (
              SELECT 1 FROM portal.reservation_availability_blocks
              WHERE tenant_id = @tenant AND resource_id = @resource
                AND starts_at < @end + (@buffer * interval '1 minute')
                AND ends_at > @start - (@buffer * interval '1 minute'))
            """;
        await using (var command = new NpgsqlCommand(blockSql, connection, transaction))
        {
            AddIntervalParameters(command, tenantId, resourceId,
                new CreateReservationRequest(resourceId, request.StartsAt, request.EndsAt,
                    request.PartySize, "reschedule-check", null), buffer);
            if ((bool)(await command.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException("Resource is blocked during the updated interval.");
        }

        const string occupancySql = """
            WITH overlapping AS (
              SELECT
                GREATEST(r.starts_at - (p.turnover_buffer_minutes * interval '1 minute'), @start) AS occupied_from,
                LEAST(r.ends_at + (p.turnover_buffer_minutes * interval '1 minute'), @end) AS occupied_to,
                r.party_size
              FROM portal.reservations r
              JOIN portal.reservation_resource_policies p
                ON p.tenant_id = r.tenant_id AND p.resource_id = r.resource_id
              WHERE r.tenant_id = @tenant AND r.resource_id = @resource
                AND r.id <> @reservation
                AND r.status IN ('requested', 'confirmed')
                AND r.starts_at < @end + (p.turnover_buffer_minutes * interval '1 minute')
                AND r.ends_at > @start - (p.turnover_buffer_minutes * interval '1 minute')
            ),
            events AS (
              SELECT occupied_from AS event_at, party_size AS delta FROM overlapping
              UNION ALL
              SELECT occupied_to AS event_at, -party_size AS delta FROM overlapping
            ),
            occupancy AS (
              SELECT SUM(delta) OVER (ORDER BY event_at, delta ROWS UNBOUNDED PRECEDING) AS occupied
              FROM events
            )
            SELECT COALESCE(MAX(occupied), 0) FROM occupancy
            """;
        int occupied;
        await using (var command = new NpgsqlCommand(occupancySql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("reservation", reservationId);
            command.Parameters.AddWithValue("start", request.StartsAt);
            command.Parameters.AddWithValue("end", request.EndsAt);
            occupied = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }
        if (occupied + request.PartySize > capacity)
            throw new InvalidOperationException("The resource has insufficient availability for the updated interval.");

        const string updateSql = """
            UPDATE portal.reservations
            SET starts_at = @start, ends_at = @end, party_size = @party,
                updated_at = now()
            WHERE tenant_id = @tenant AND id = @reservation
            """;
        await using (var command = new NpgsqlCommand(updateSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("reservation", reservationId);
            command.Parameters.AddWithValue("start", request.StartsAt);
            command.Parameters.AddWithValue("end", request.EndsAt);
            command.Parameters.AddWithValue("party", request.PartySize);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AddAuditAsync(connection, transaction, tenantId, reservationId, subject,
            crmContactId, "rescheduled", status, status, request.Reason, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ChangeStatusAsync(
        Guid tenantId, Guid reservationId, string subject, Guid crmContactId,
        string action, string? reason, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || reservationId == Guid.Empty || crmContactId == Guid.Empty ||
            string.IsNullOrWhiteSpace(subject) || subject.Length > 200 ||
            reason?.Length > 1000 ||
            !ReservationLifecycleRules.IsSupportedAction(action))
            throw new ArgumentException("Reservation decision identity, action or reason is invalid.");
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string selectSql = """
            SELECT r.status, r.starts_at, r.ends_at, m.cancellation_deadline_minutes,
                   resource.is_active, m.is_enabled
            FROM portal.reservations r
            JOIN portal.reservation_resources resource
              ON resource.tenant_id = r.tenant_id AND resource.id = r.resource_id
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = resource.tenant_id AND m.id = resource.module_settings_id
            WHERE r.tenant_id = @tenant AND r.id = @id
            FOR UPDATE OF r
            """;
        string current;
        DateTimeOffset startsAt;
        DateTimeOffset endsAt;
        int cancellationDeadlineMinutes;
        bool resourceActive;
        bool moduleEnabled;
        await using (var command = new NpgsqlCommand(selectSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("id", reservationId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Reservation was not found.");
            current = reader.GetString(0);
            startsAt = reader.GetFieldValue<DateTimeOffset>(1);
            endsAt = reader.GetFieldValue<DateTimeOffset>(2);
            cancellationDeadlineMinutes = reader.GetInt32(3);
            resourceActive = reader.GetBoolean(4);
            moduleEnabled = reader.GetBoolean(5);
        }
        if (!ReservationLifecycleRules.TryGetNextStatus(current, action, out var next))
            throw new InvalidOperationException("Reservation state transition is not allowed.");
        if (action == "cancel" &&
            DateTimeOffset.UtcNow > startsAt.AddMinutes(-cancellationDeadlineMinutes))
            throw new InvalidOperationException("The cancellation deadline has passed.");
        if (action == "complete" && DateTimeOffset.UtcNow < endsAt)
            throw new InvalidOperationException("A reservation cannot be completed before its end time.");
        if (action == "approve" && (!resourceActive || !moduleEnabled))
            throw new InvalidOperationException("A disabled resource or module cannot be approved.");

        const string updateSql = """
            UPDATE portal.reservations
            SET status = @next, updated_at = now(),
                decided_by_subject = CASE WHEN @next IN ('confirmed','rejected') THEN @subject ELSE decided_by_subject END,
                decided_at = CASE WHEN @next IN ('confirmed','rejected') THEN now() ELSE decided_at END,
                decision_reason = CASE WHEN @next IN ('confirmed','rejected') THEN @reason ELSE decision_reason END,
                cancelled_by_subject = CASE WHEN @next = 'cancelled' THEN @subject ELSE cancelled_by_subject END,
                cancelled_at = CASE WHEN @next = 'cancelled' THEN now() ELSE cancelled_at END,
                completed_at = CASE WHEN @next = 'completed' THEN now() ELSE completed_at END
            WHERE tenant_id = @tenant AND id = @id
            """;
        await using (var command = new NpgsqlCommand(updateSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("id", reservationId);
            command.Parameters.AddWithValue("next", next);
            command.Parameters.AddWithValue("subject", subject);
            command.Parameters.AddWithValue("reason", (object?)reason ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AddAuditAsync(connection, transaction, tenantId, reservationId, subject,
            crmContactId, action, current, next, reason, ct);
        await transaction.CommitAsync(ct);
    }


    public async Task<ReservationCalendarSnapshot> GetAvailabilityCalendarAsync(
        Guid tenantId, Guid communityId, string moduleKey,
        DateTimeOffset from, DateTimeOffset to, int page, int pageSize, CancellationToken ct)
    {
        if (!ReservationModuleCatalog.TryGet(moduleKey, out _) ||
            to <= from || to - from > TimeSpan.FromDays(93) ||
            page < 1 || page > 10000 || pageSize < 1 || pageSize > 500)
            throw new ArgumentException("A valid module and calendar range of no more than 93 days are required.");

        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);

        var resources = new List<object>();
        const string resourcesSql = """
            SELECT r.id, r.name, r.description, r.capacity, r.is_exclusive,
                   r.is_active, r.attributes,
                   p.slot_duration_minutes, p.maximum_reservation_minutes,
                   p.turnover_buffer_minutes, p.maximum_party_size, p.module_options
            FROM portal.reservation_resources r
            JOIN portal.reservation_resource_policies p
              ON p.tenant_id = r.tenant_id AND p.resource_id = r.id
            JOIN portal.reservation_module_settings m
              ON m.tenant_id = r.tenant_id AND m.id = r.module_settings_id
            WHERE r.tenant_id = @tenant AND r.community_crm_id = @community
              AND r.module_key = @module AND m.is_enabled = true
            ORDER BY r.name
            """;
        await using (var command = new NpgsqlCommand(resourcesSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", communityId);
            command.Parameters.AddWithValue("module", moduleKey);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                resources.Add(new
                {
                    id = reader.GetGuid(0),
                    name = reader.GetString(1),
                    description = reader.IsDBNull(2) ? null : reader.GetString(2),
                    capacity = reader.GetInt32(3),
                    exclusive = reader.GetBoolean(4),
                    active = reader.GetBoolean(5),
                    attributes = ReadJsonElement(reader, 6),
                    slotDurationMinutes = reader.GetInt32(7),
                    maximumReservationMinutes = reader.GetInt32(8),
                    turnoverBufferMinutes = reader.GetInt32(9),
                    maximumPartySize = reader.GetInt32(10),
                    moduleOptions = ReadJsonElement(reader, 11)
                });
        }

        var reservations = new List<object>();
        const string reservationsSql = """
            SELECT id, resource_id, module_key, starts_at, ends_at, status, party_size,
                   details, requested_by_crm_contact_id, created_at
            FROM portal.reservations
            WHERE tenant_id = @tenant AND community_crm_id = @community
              AND module_key = @module
              AND starts_at < @to AND ends_at > @from
            ORDER BY starts_at
            LIMIT @limit OFFSET @offset
            """;
        await using (var command = new NpgsqlCommand(reservationsSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", communityId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("from", from);
            command.Parameters.AddWithValue("to", to);
            command.Parameters.AddWithValue("limit", pageSize);
            command.Parameters.AddWithValue("offset", (page - 1) * pageSize);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                reservations.Add(new
                {
                    id = reader.GetGuid(0),
                    resourceId = reader.GetGuid(1),
                    moduleKey = reader.GetString(2),
                    startsAt = reader.GetFieldValue<DateTimeOffset>(3),
                    endsAt = reader.GetFieldValue<DateTimeOffset>(4),
                    status = reader.GetString(5),
                    partySize = reader.GetInt32(6),
                    details = ReadJsonElement(reader, 7),
                    requestedByCrmContactId = reader.GetGuid(8),
                    createdAt = reader.GetFieldValue<DateTimeOffset>(9)
                });
        }

        var blocks = new List<object>();
        const string blocksSql = """
            SELECT b.id, b.resource_id, b.starts_at, b.ends_at, b.reason,
                   b.created_by_subject, b.created_at
            FROM portal.reservation_availability_blocks b
            JOIN portal.reservation_resources r
              ON r.tenant_id = b.tenant_id AND r.id = b.resource_id
            WHERE b.tenant_id = @tenant AND b.community_crm_id = @community
              AND r.module_key = @module
              AND b.starts_at < @to AND b.ends_at > @from
            ORDER BY b.starts_at
            LIMIT @limit OFFSET @offset
            """;
        await using (var command = new NpgsqlCommand(blocksSql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", communityId);
            command.Parameters.AddWithValue("module", moduleKey);
            command.Parameters.AddWithValue("from", from);
            command.Parameters.AddWithValue("to", to);
            command.Parameters.AddWithValue("limit", pageSize);
            command.Parameters.AddWithValue("offset", (page - 1) * pageSize);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                blocks.Add(new
                {
                    id = reader.GetGuid(0),
                    resourceId = reader.GetGuid(1),
                    startsAt = reader.GetFieldValue<DateTimeOffset>(2),
                    endsAt = reader.GetFieldValue<DateTimeOffset>(3),
                    reason = reader.GetString(4),
                    createdBy = reader.GetString(5),
                    createdAt = reader.GetFieldValue<DateTimeOffset>(6)
                });
        }

        await transaction.CommitAsync(ct);
        return new ReservationCalendarSnapshot(resources, reservations, blocks);
    }

    public async Task<IReadOnlyList<object>> GetAvailabilityBlocksAsync(
        Guid tenantId, Guid communityId, string moduleKey,
        DateTimeOffset from, DateTimeOffset to, int page, int pageSize, CancellationToken ct)
    {
        if (to <= from || to - from > TimeSpan.FromDays(93) ||
            page < 1 || page > 10000 || pageSize < 1 || pageSize > 500)
            throw new ArgumentException("Calendar range must be positive and no longer than 93 days.");
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string sql = """
            SELECT b.id, b.resource_id, b.starts_at, b.ends_at, b.reason,
                   b.created_by_subject, b.created_at
            FROM portal.reservation_availability_blocks b
            JOIN portal.reservation_resources r
              ON r.tenant_id = b.tenant_id AND r.id = b.resource_id
            WHERE b.tenant_id = @tenant AND b.community_crm_id = @community
              AND r.module_key = @module
              AND b.starts_at < @to AND b.ends_at > @from
            ORDER BY b.starts_at
            LIMIT @limit OFFSET @offset
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("module", moduleKey);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("to", to);
        command.Parameters.AddWithValue("limit", pageSize);
        command.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new
            {
                id = reader.GetGuid(0),
                resourceId = reader.GetGuid(1),
                startsAt = reader.GetFieldValue<DateTimeOffset>(2),
                endsAt = reader.GetFieldValue<DateTimeOffset>(3),
                reason = reader.GetString(4),
                createdBy = reader.GetString(5),
                createdAt = reader.GetFieldValue<DateTimeOffset>(6)
            });
        await reader.CloseAsync();
        await transaction.CommitAsync(ct);
        return rows;
    }

    public async Task<IReadOnlyList<object>> GetReservationsAsync(
        Guid tenantId, Guid communityId, string? moduleKey,
        DateTimeOffset from, DateTimeOffset to, int page, int pageSize, CancellationToken ct)
    {
        if (to <= from || to - from > TimeSpan.FromDays(93) ||
            page < 1 || page > 10000 || pageSize < 1 || pageSize > 500)
            throw new ArgumentException("Calendar range must be positive and no longer than 93 days.");
        await using var connection = await OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SetTenantContextAsync(connection, transaction, tenantId, ct);
        const string sql = """
            SELECT id, resource_id, module_key, starts_at, ends_at, status, party_size,
                   details, requested_by_crm_contact_id, created_at
            FROM portal.reservations
            WHERE tenant_id = @tenant AND community_crm_id = @community
              AND starts_at < @to AND ends_at > @from
              AND (@module IS NULL OR module_key = @module)
            ORDER BY starts_at
            LIMIT @limit OFFSET @offset
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("to", to);
        command.Parameters.AddWithValue("module", (object?)moduleKey ?? DBNull.Value);
        command.Parameters.AddWithValue("limit", pageSize);
        command.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new
            {
                id = reader.GetGuid(0),
                resourceId = reader.GetGuid(1),
                moduleKey = reader.GetString(2),
                startsAt = reader.GetFieldValue<DateTimeOffset>(3),
                endsAt = reader.GetFieldValue<DateTimeOffset>(4),
                status = reader.GetString(5),
                partySize = reader.GetInt32(6),
                details = ReadJsonElement(reader, 7),
                requestedByCrmContactId = reader.GetGuid(8),
                createdAt = reader.GetFieldValue<DateTimeOffset>(9)
            });
        await reader.CloseAsync();
        await transaction.CommitAsync(ct);
        return rows;
    }




    private static async Task EnsureNoFutureReservationsForModuleAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid tenantId, Guid communityId, string moduleKey, CancellationToken ct)
    {
        const string sql = """
            SELECT EXISTS (
              SELECT 1
              FROM portal.reservations r
              JOIN portal.reservation_resources resource
                ON resource.tenant_id = r.tenant_id AND resource.id = r.resource_id
              WHERE r.tenant_id = @tenant AND r.community_crm_id = @community
                AND resource.module_key = @module
                AND r.status IN ('requested', 'confirmed')
                AND r.ends_at > now())
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("module", moduleKey);
        if ((bool)(await command.ExecuteScalarAsync(ct) ?? false))
            throw new InvalidOperationException(
                "Module policy cannot be changed while future active reservations exist.");
    }

    private static async Task AddConfigurationAuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid tenantId, Guid communityId, string moduleKey, Guid? resourceId,
        string subject, string action, string detailsJson, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO portal.reservation_configuration_audit_events
              (id, tenant_id, community_crm_id, module_key, resource_id,
               actor_subject, action, details)
            VALUES (@id, @tenant, @community, @module, @resource,
                    @subject, @action, @details::jsonb)
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("community", communityId);
        command.Parameters.AddWithValue("module", moduleKey);
        command.Parameters.AddWithValue("resource", (object?)resourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("details", detailsJson);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static void AddIntervalParameters(
        NpgsqlCommand command, Guid tenantId, Guid resourceId,
        CreateReservationRequest request, int buffer)
    {
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("resource", resourceId);
        command.Parameters.AddWithValue("start", request.StartsAt);
        command.Parameters.AddWithValue("end", request.EndsAt);
        command.Parameters.AddWithValue("buffer", buffer);
    }

    private static async Task AddAuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid tenantId, Guid reservationId, string subject, Guid contactId,
        string action, string? previous, string? next, string? reason, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO portal.reservation_audit_events
              (id, tenant_id, reservation_id, actor_subject, actor_crm_contact_id,
               action, previous_status, new_status, reason)
            VALUES (@id, @tenant, @reservation, @subject, @contact,
                    @action, @previous, @next, @reason)
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("reservation", reservationId);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("contact", contactId);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("previous", (object?)previous ?? DBNull.Value);
        command.Parameters.AddWithValue("next", (object?)next ?? DBNull.Value);
        command.Parameters.AddWithValue("reason", (object?)reason ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);

        // Persist the notification event in the same transaction as the lifecycle audit.
        // A separate approved worker/provider will deliver it; API requests never send
        // email or SMS inline and therefore cannot report a false delivery success.
        var eventType = action switch
        {
            "created" => "reservation.created",
            "rescheduled" => "reservation.rescheduled",
            "approve" => "reservation.approved",
            "reject" => "reservation.rejected",
            "cancel" => "reservation.cancelled",
            "complete" => "reservation.completed",
            _ => "reservation.updated"
        };
        var payload = JsonSerializer.Serialize(new
        {
            reservationId,
            eventType,
            previousStatus = previous,
            newStatus = next,
            reason
        });
        const string outboxSql = """
            INSERT INTO portal.reservation_notification_outbox
              (id, tenant_id, reservation_id, event_type, payload)
            VALUES (@id, @tenant, @reservation, @eventType, @payload::jsonb)
            """;
        await using var outbox = new NpgsqlCommand(outboxSql, connection, transaction);
        outbox.Parameters.AddWithValue("id", Guid.NewGuid());
        outbox.Parameters.AddWithValue("tenant", tenantId);
        outbox.Parameters.AddWithValue("reservation", reservationId);
        outbox.Parameters.AddWithValue("eventType", eventType);
        outbox.Parameters.AddWithValue("payload", payload);
        await outbox.ExecuteNonQueryAsync(ct);
    }
}
