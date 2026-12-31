using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Text.Json;
using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

[Collection("PortalPostgres")]
public sealed class ReservationStoreConcurrencyTests
{
    [Fact]
    public async Task Concurrent_requests_cannot_overbook_an_exclusive_resource()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "PORTAL_IDENTITY_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var reservationMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "007_reservation_modules_foundation.sql"));
        var outboxMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "008_reservation_notification_outbox.sql"));
        var leaseMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "009_reservation_notification_leases.sql"));
        var expiredLeaseIndexMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "010_reservation_notification_expired_lease_index.sql"));
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var migrationPath in new[] { reservationMigrationPath, outboxMigrationPath, leaseMigrationPath, expiredLeaseIndexMigrationPath })
        {
            await using var migration = new NpgsqlCommand(
                await File.ReadAllTextAsync(migrationPath), connection);
            await migration.ExecuteNonQueryAsync();
        }

        var tenantId = Guid.NewGuid();
        var communityId = Guid.NewGuid();
        var moduleId = Guid.NewGuid();
        var resourceId = Guid.NewGuid();
        var resourcePolicyId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        var subject = "ci-reservation-concurrency-test";
        try
        {
            const string seedSql = """
                INSERT INTO portal.reservation_module_settings
                  (id, tenant_id, community_crm_id, module_key, is_enabled, time_zone_id,
                   operating_hours, booking_horizon_days, minimum_lead_time_minutes,
                   cancellation_deadline_minutes, requires_approval)
                VALUES (@module, @tenant, @community, 'ev_charger', true, 'Europe/Madrid',
                        '{"monday":[{"start":"00:00","end":"23:59"}],
                          "tuesday":[{"start":"00:00","end":"23:59"}],
                          "wednesday":[{"start":"00:00","end":"23:59"}],
                          "thursday":[{"start":"00:00","end":"23:59"}],
                          "friday":[{"start":"00:00","end":"23:59"}],
                          "saturday":[{"start":"00:00","end":"23:59"}],
                          "sunday":[{"start":"00:00","end":"23:59"}]}'::jsonb,
                        30, 0, 0, true)
                """;
            await using (var command = new NpgsqlCommand(seedSql, connection))
            {
                command.Parameters.AddWithValue("module", moduleId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("community", communityId);
                await command.ExecuteNonQueryAsync();
            }

            const string resourceSql = """
                INSERT INTO portal.reservation_resources
                  (id, tenant_id, community_crm_id, module_settings_id, module_key,
                   name, capacity, is_exclusive)
                VALUES (@resource, @tenant, @community, @module, 'ev_charger',
                        'Concurrency test charger', 1, true)
                """;
            await using (var command = new NpgsqlCommand(resourceSql, connection))
            {
                command.Parameters.AddWithValue("resource", resourceId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("community", communityId);
                command.Parameters.AddWithValue("module", moduleId);
                await command.ExecuteNonQueryAsync();
            }

            const string policySql = """
                INSERT INTO portal.reservation_resource_policies
                  (id, tenant_id, resource_id, slot_duration_minutes,
                   maximum_reservation_minutes, turnover_buffer_minutes, maximum_party_size)
                VALUES (@id, @tenant, @resource, 30, 120, 0, 1)
                """;
            await using (var command = new NpgsqlCommand(policySql, connection))
            {
                command.Parameters.AddWithValue("id", resourcePolicyId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("resource", resourceId);
                await command.ExecuteNonQueryAsync();
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PortalDatabase"] = connectionString
                })
                .Build();
            var store = new PortalReservationStore(configuration);
            var startsAt = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(2).AddHours(12), TimeSpan.Zero);
            var endsAt = startsAt.AddMinutes(30);

            async Task<bool> TryCreateAsync(string idempotencyKey)
            {
                try
                {
                    await store.CreateReservationAsync(
                        tenantId, resourceId, contactId, subject,
                        new CreateReservationRequest(
                            resourceId, startsAt, endsAt, 1, idempotencyKey, null),
                        CancellationToken.None);
                    return true;
                }
                catch (Exception ex) when (
                    ex is InvalidOperationException ||
                    ex is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
                {
                    return false;
                }
            }

            var results = await Task.WhenAll(
                TryCreateAsync("ci-concurrency-a-" + Guid.NewGuid()),
                TryCreateAsync("ci-concurrency-b-" + Guid.NewGuid()));

            Assert.Single(results.Where(x => x));

            await using var countCommand = new NpgsqlCommand(
                "SELECT count(*) FROM portal.reservations WHERE tenant_id = @tenant AND resource_id = @resource",
                connection);
            countCommand.Parameters.AddWithValue("tenant", tenantId);
            countCommand.Parameters.AddWithValue("resource", resourceId);
            Assert.Equal(1, Convert.ToInt32(await countCommand.ExecuteScalarAsync()));

            await using var outboxCount = new NpgsqlCommand(
                "SELECT count(*) FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant",
                connection);
            outboxCount.Parameters.AddWithValue("tenant", tenantId);
            Assert.Equal(1, Convert.ToInt32(await outboxCount.ExecuteScalarAsync()));

            await using var reservationIdCommand = new NpgsqlCommand(
                "SELECT id FROM portal.reservations WHERE tenant_id = @tenant AND resource_id = @resource",
                connection);
            reservationIdCommand.Parameters.AddWithValue("tenant", tenantId);
            reservationIdCommand.Parameters.AddWithValue("resource", resourceId);
            var reservationId = (Guid)(await reservationIdCommand.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("The successful reservation was not persisted."));

            await store.ChangeStatusAsync(
                tenantId, reservationId, subject, contactId, "approve", null, CancellationToken.None);
            await store.ChangeStatusAsync(
                tenantId, reservationId, subject, contactId, "cancel", null, CancellationToken.None);

            await using var eventTypesCommand = new NpgsqlCommand(
                "SELECT string_agg(event_type, ',' ORDER BY event_type) FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant",
                connection);
            eventTypesCommand.Parameters.AddWithValue("tenant", tenantId);
            Assert.Equal(
                "reservation.approved,reservation.cancelled,reservation.created",
                (string?)await eventTypesCommand.ExecuteScalarAsync());

            await using var createdPayloadCommand = new NpgsqlCommand(
                "SELECT payload::text FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant AND event_type = 'reservation.created'",
                connection);
            createdPayloadCommand.Parameters.AddWithValue("tenant", tenantId);
            using var createdPayload = JsonDocument.Parse(
                (string)(await createdPayloadCommand.ExecuteScalarAsync()
                    ?? throw new InvalidOperationException("The created event payload is missing.")));
            Assert.Equal(
                "reservation.created",
                createdPayload.RootElement.GetProperty("eventType").GetString());

            // Verify that the outbox is isolated by tenant for a non-owner runtime role.
            const string runtimeRoleSql = """
                DO $do$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'portal_reservation_runtime_test') THEN
                    EXECUTE 'CREATE ROLE portal_reservation_runtime_test NOLOGIN NOBYPASSRLS';
                  END IF;
                END
                $do$;
                """;
            await using (var roleCommand = new NpgsqlCommand(runtimeRoleSql, connection))
                await roleCommand.ExecuteNonQueryAsync();
            await using (var grantCommand = new NpgsqlCommand(
                "GRANT USAGE ON SCHEMA portal TO portal_reservation_runtime_test; GRANT SELECT ON portal.reservation_notification_outbox TO portal_reservation_runtime_test",
                connection))
                await grantCommand.ExecuteNonQueryAsync();

            await using (var isolationTransaction = await connection.BeginTransactionAsync())
            {
                await using (var roleCommand = new NpgsqlCommand(
                    "SET LOCAL ROLE portal_reservation_runtime_test", connection, isolationTransaction))
                    await roleCommand.ExecuteNonQueryAsync();
                await using (var tenantCommand = new NpgsqlCommand(
                    "SELECT set_config('portal.tenant_id', @tenant, true)", connection, isolationTransaction))
                {
                    tenantCommand.Parameters.AddWithValue("tenant", tenantId.ToString());
                    await tenantCommand.ExecuteNonQueryAsync();
                }
                await using (var visibleCommand = new NpgsqlCommand(
                    "SELECT count(*) FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant",
                    connection, isolationTransaction))
                {
                    visibleCommand.Parameters.AddWithValue("tenant", tenantId);
                    Assert.Equal(3, Convert.ToInt32(await visibleCommand.ExecuteScalarAsync()));
                }
                await using (var otherTenantCommand = new NpgsqlCommand(
                    "SELECT set_config('portal.tenant_id', @tenant, true)", connection, isolationTransaction))
                {
                    otherTenantCommand.Parameters.AddWithValue("tenant", Guid.NewGuid().ToString());
                    await otherTenantCommand.ExecuteNonQueryAsync();
                }
                await using (var hiddenCommand = new NpgsqlCommand(
                    "SELECT count(*) FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant",
                    connection, isolationTransaction))
                {
                    hiddenCommand.Parameters.AddWithValue("tenant", tenantId);
                    Assert.Equal(0, Convert.ToInt32(await hiddenCommand.ExecuteScalarAsync()));
                }
                await isolationTransaction.RollbackAsync();
            }

            var outboxStore = new PortalReservationOutboxStore(configuration);
            var claimed = await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None);
            Assert.Equal(3, claimed.Count);
            Assert.All(claimed, item => Assert.Equal(JsonValueKind.Object, item.Payload.ValueKind));
            Assert.Empty(await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None));

            var sentItem = claimed[0];
            Assert.True(await outboxStore.MarkSentAsync(
                tenantId, sentItem.Id, sentItem.LeaseToken, CancellationToken.None));
            Assert.False(await outboxStore.MarkSentAsync(
                tenantId, sentItem.Id, sentItem.LeaseToken, CancellationToken.None));

            // An expired lease can be reclaimed, but its previous fencing token
            // must no longer be able to complete the event.
            var retryItem = claimed[1];
            await using (var expireLease = new NpgsqlCommand(
                "UPDATE portal.reservation_notification_outbox SET lease_until = now() - interval '1 second' WHERE tenant_id = @tenant AND id = @id",
                connection))
            {
                expireLease.Parameters.AddWithValue("tenant", tenantId);
                expireLease.Parameters.AddWithValue("id", retryItem.Id);
                Assert.Equal(1, await expireLease.ExecuteNonQueryAsync());
            }
            var reclaimed = await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None);
            var reclaimedItem = Assert.Single(reclaimed);
            Assert.Equal(retryItem.Id, reclaimedItem.Id);
            Assert.NotEqual(retryItem.LeaseToken, reclaimedItem.LeaseToken);
            Assert.False(await outboxStore.MarkSentAsync(
                tenantId, retryItem.Id, retryItem.LeaseToken, CancellationToken.None));
            Assert.True(await outboxStore.MarkSentAsync(
                tenantId, reclaimedItem.Id, reclaimedItem.LeaseToken, CancellationToken.None));

            // Expired work at the attempt limit becomes terminally failed
            // instead of being leased indefinitely.
            var exhaustedItem = claimed[2];
            await using (var exhaustLease = new NpgsqlCommand("""
                UPDATE portal.reservation_notification_outbox
                SET max_attempts = attempt_count,
                    lease_until = now() - interval '1 second'
                WHERE tenant_id = @tenant AND id = @id
                """, connection))
            {
                exhaustLease.Parameters.AddWithValue("tenant", tenantId);
                exhaustLease.Parameters.AddWithValue("id", exhaustedItem.Id);
                Assert.Equal(1, await exhaustLease.ExecuteNonQueryAsync());
            }
            Assert.Empty(await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None));
            await using var terminalStatus = new NpgsqlCommand(
                "SELECT status FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant AND id = @id",
                connection);
            terminalStatus.Parameters.AddWithValue("tenant", tenantId);
            terminalStatus.Parameters.AddWithValue("id", exhaustedItem.Id);
            Assert.Equal("failed", (string?)await terminalStatus.ExecuteScalarAsync());
            Assert.False(await outboxStore.MarkSentAsync(
                tenantId, exhaustedItem.Id, exhaustedItem.LeaseToken, CancellationToken.None));

            // Verify the explicit provider-failure path: a current lease is
            // returned to pending with a bounded error code and can be claimed
            // again after its retry delay becomes due.
            var retryEventId = Guid.NewGuid();
            await using (var insertRetryEvent = new NpgsqlCommand("""
                INSERT INTO portal.reservation_notification_outbox
                  (id, tenant_id, reservation_id, event_type, payload)
                VALUES (@id, @tenant, @reservation, 'reservation.retry_test',
                        '{"eventType":"reservation.retry_test"}'::jsonb)
                """, connection))
            {
                insertRetryEvent.Parameters.AddWithValue("id", retryEventId);
                insertRetryEvent.Parameters.AddWithValue("tenant", tenantId);
                insertRetryEvent.Parameters.AddWithValue("reservation", reservationId);
                await insertRetryEvent.ExecuteNonQueryAsync();
            }

            var firstRetryClaim = Assert.Single(
                await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None));
            Assert.Equal(retryEventId, firstRetryClaim.Id);
            Assert.True(await outboxStore.ScheduleRetryAsync(
                tenantId, firstRetryClaim.Id, firstRetryClaim.LeaseToken,
                "provider_temporary_failure", CancellationToken.None));
            Assert.False(await outboxStore.MarkSentAsync(
                tenantId, firstRetryClaim.Id, firstRetryClaim.LeaseToken, CancellationToken.None));

            await using (var retryState = new NpgsqlCommand("""
                SELECT status, attempt_count, last_error_code
                FROM portal.reservation_notification_outbox
                WHERE tenant_id = @tenant AND id = @id
                """, connection))
            {
                retryState.Parameters.AddWithValue("tenant", tenantId);
                retryState.Parameters.AddWithValue("id", retryEventId);
                await using var reader = await retryState.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal("pending", reader.GetString(0));
                Assert.Equal(1, reader.GetInt32(1));
                Assert.Equal("provider_temporary_failure", reader.GetString(2));
            }

            await using (var makeRetryDue = new NpgsqlCommand("""
                UPDATE portal.reservation_notification_outbox
                SET available_at = now()
                WHERE tenant_id = @tenant AND id = @id
                """, connection))
            {
                makeRetryDue.Parameters.AddWithValue("tenant", tenantId);
                makeRetryDue.Parameters.AddWithValue("id", retryEventId);
                Assert.Equal(1, await makeRetryDue.ExecuteNonQueryAsync());
            }

            var secondRetryClaim = Assert.Single(
                await outboxStore.ClaimBatchAsync(tenantId, 10, CancellationToken.None));
            Assert.Equal(retryEventId, secondRetryClaim.Id);
            Assert.Equal(2, secondRetryClaim.AttemptCount);
            Assert.NotEqual(firstRetryClaim.LeaseToken, secondRetryClaim.LeaseToken);
            Assert.True(await outboxStore.MarkSentAsync(
                tenantId, secondRetryClaim.Id, secondRetryClaim.LeaseToken, CancellationToken.None));
        }
        finally
        {
            await using (var cleanup = new NpgsqlCommand(
                "DELETE FROM portal.reservation_notification_outbox WHERE tenant_id = @tenant",
                connection))
            {
                cleanup.Parameters.AddWithValue("tenant", tenantId);
                await cleanup.ExecuteNonQueryAsync();
            }
            await using (var cleanup = new NpgsqlCommand(
                "DELETE FROM portal.reservation_configuration_audit_events WHERE tenant_id = @tenant AND resource_id = @resource",
                connection))
            {
                cleanup.Parameters.AddWithValue("tenant", tenantId);
                cleanup.Parameters.AddWithValue("resource", resourceId);
                await cleanup.ExecuteNonQueryAsync();
            }
            await using (var cleanup = new NpgsqlCommand("""
                DELETE FROM portal.reservation_audit_events
                WHERE tenant_id = @tenant
                  AND reservation_id IN (
                    SELECT id FROM portal.reservations
                    WHERE tenant_id = @tenant AND resource_id = @resource)
                """, connection))
            {
                cleanup.Parameters.AddWithValue("tenant", tenantId);
                cleanup.Parameters.AddWithValue("resource", resourceId);
                await cleanup.ExecuteNonQueryAsync();
            }
            foreach (var sql in new[]
            {
                "DELETE FROM portal.reservations WHERE tenant_id = @tenant AND resource_id = @resource",
                "DELETE FROM portal.reservation_availability_blocks WHERE tenant_id = @tenant AND resource_id = @resource",
                "DELETE FROM portal.reservation_resource_policies WHERE tenant_id = @tenant AND resource_id = @resource",
                "DELETE FROM portal.reservation_resources WHERE tenant_id = @tenant AND id = @resource",
                "DELETE FROM portal.reservation_module_settings WHERE tenant_id = @tenant AND id = @module"
            })
            {
                await using var cleanup = new NpgsqlCommand(sql, connection);
                cleanup.Parameters.AddWithValue("tenant", tenantId);
                cleanup.Parameters.AddWithValue("resource", resourceId);
                cleanup.Parameters.AddWithValue("module", moduleId);
                await cleanup.ExecuteNonQueryAsync();
            }
        }
    }


    [Fact]
    public async Task Reservation_reads_return_jsonb_fields_as_json_objects()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "PORTAL_IDENTITY_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var reservationMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "007_reservation_modules_foundation.sql"));
        var outboxMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "008_reservation_notification_outbox.sql"));
        var leaseMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "009_reservation_notification_leases.sql"));
        var expiredLeaseIndexMigrationPath = FindRepositoryFile(
            Path.Combine("database", "postgresql", "010_reservation_notification_expired_lease_index.sql"));
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var migrationPath in new[] { reservationMigrationPath, outboxMigrationPath, leaseMigrationPath, expiredLeaseIndexMigrationPath })
        {
            await using var migration = new NpgsqlCommand(
                await File.ReadAllTextAsync(migrationPath), connection);
            await migration.ExecuteNonQueryAsync();
        }

        var tenantId = Guid.NewGuid();
        var communityId = Guid.NewGuid();
        var moduleId = Guid.NewGuid();
        var resourceId = Guid.NewGuid();
        var policyId = Guid.NewGuid();
        try
        {
            const string moduleSql = """
                INSERT INTO portal.reservation_module_settings
                  (id, tenant_id, community_crm_id, module_key, is_enabled, time_zone_id,
                   operating_hours, booking_horizon_days, minimum_lead_time_minutes,
                   cancellation_deadline_minutes, requires_approval)
                VALUES (@module, @tenant, @community, 'pool', true, 'Europe/Madrid',
                        '{"monday":[{"start":"08:00","end":"20:00"}]}'::jsonb,
                        30, 0, 0, true)
                """;
            await using (var command = new NpgsqlCommand(moduleSql, connection))
            {
                command.Parameters.AddWithValue("module", moduleId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("community", communityId);
                await command.ExecuteNonQueryAsync();
            }

            const string resourceSql = """
                INSERT INTO portal.reservation_resources
                  (id, tenant_id, community_crm_id, module_settings_id, module_key,
                   name, capacity, is_exclusive, attributes)
                VALUES (@resource, @tenant, @community, @module, 'pool',
                        'JSON contract test pool', 12, false,
                        '{"indoor":true,"temperature":27}'::jsonb)
                """;
            await using (var command = new NpgsqlCommand(resourceSql, connection))
            {
                command.Parameters.AddWithValue("resource", resourceId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("community", communityId);
                command.Parameters.AddWithValue("module", moduleId);
                await command.ExecuteNonQueryAsync();
            }

            const string policySql = """
                INSERT INTO portal.reservation_resource_policies
                  (id, tenant_id, resource_id, slot_duration_minutes,
                   maximum_reservation_minutes, turnover_buffer_minutes,
                   maximum_party_size, module_options)
                VALUES (@id, @tenant, @resource, 30, 120, 10, 12,
                        '{"requiresSwimCap":true}'::jsonb)
                """;
            await using (var command = new NpgsqlCommand(policySql, connection))
            {
                command.Parameters.AddWithValue("id", policyId);
                command.Parameters.AddWithValue("tenant", tenantId);
                command.Parameters.AddWithValue("resource", resourceId);
                await command.ExecuteNonQueryAsync();
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PortalDatabase"] = connectionString
                })
                .Build();
            var store = new PortalReservationStore(configuration);
            var modules = await store.GetModulesAsync(tenantId, CancellationToken.None);
            var resources = await store.GetResourcesAsync(
                tenantId, communityId, "pool", CancellationToken.None);

            var moduleJson = JsonSerializer.SerializeToElement(Assert.Single(modules));
            var resourceJson = JsonSerializer.SerializeToElement(Assert.Single(resources));

            Assert.Equal(JsonValueKind.Object,
                moduleJson.GetProperty("operatingHours").ValueKind);
            Assert.Equal(JsonValueKind.Object,
                resourceJson.GetProperty("attributes").ValueKind);
            Assert.Equal(JsonValueKind.Object,
                resourceJson.GetProperty("moduleOptions").ValueKind);

            var calendar = await store.GetAvailabilityCalendarAsync(
                tenantId, communityId, "pool",
                DateTimeOffset.UtcNow.AddDays(1),
                DateTimeOffset.UtcNow.AddDays(2),
                1, 100, CancellationToken.None);
            var calendarJson = JsonSerializer.SerializeToElement(calendar, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(JsonValueKind.Array, calendarJson.GetProperty("resources").ValueKind);
            Assert.Equal(JsonValueKind.Array, calendarJson.GetProperty("reservations").ValueKind);
            Assert.Equal(JsonValueKind.Array, calendarJson.GetProperty("blocks").ValueKind);
            Assert.Single(calendarJson.GetProperty("resources").EnumerateArray());
        }
        finally
        {
            foreach (var sql in new[]
            {
                "DELETE FROM portal.reservation_resource_policies WHERE tenant_id = @tenant AND resource_id = @resource",
                "DELETE FROM portal.reservation_resources WHERE tenant_id = @tenant AND id = @resource",
                "DELETE FROM portal.reservation_module_settings WHERE tenant_id = @tenant AND id = @module"
            })
            {
                await using var cleanup = new NpgsqlCommand(sql, connection);
                cleanup.Parameters.AddWithValue("tenant", tenantId);
                cleanup.Parameters.AddWithValue("resource", resourceId);
                cleanup.Parameters.AddWithValue("module", moduleId);
                await cleanup.ExecuteNonQueryAsync();
            }
        }
    }

    private static string FindRepositoryFile(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not locate repository file '{relativePath}' from the test output directory.");
    }
}
