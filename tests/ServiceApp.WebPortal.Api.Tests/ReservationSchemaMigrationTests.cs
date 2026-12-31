using Npgsql;

namespace ServiceApp.WebPortal.Api.Tests;

[Collection("PortalPostgres")]
public sealed class ReservationSchemaMigrationTests
{
    private static readonly string[] ReservationTables =
    [
        "reservation_module_settings",
        "reservation_resources",
        "reservation_resource_policies",
        "reservation_availability_blocks",
        "reservations",
        "reservation_audit_events",
        "reservation_configuration_audit_events",
        "reservation_notification_outbox"
    ];

    [Fact]
    public async Task Migration_creates_tenant_scoped_tables_and_RLS_fails_closed()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "PORTAL_IDENTITY_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
            return; // Local runs without the CI PostgreSQL service still execute the unit suite.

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
            var migrationSql = await File.ReadAllTextAsync(migrationPath);
            await using var migration = new NpgsqlCommand(migrationSql, connection);
            await migration.ExecuteNonQueryAsync();
        }

        var tableNames = string.Join(", ", ReservationTables.Select(x => $"'{x}'"));
        var rlsSql = $"""
            SELECT count(*)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'portal'
              AND c.relname IN ({tableNames})
              AND c.relrowsecurity = true
              AND c.relforcerowsecurity = true
            """;
        await using (var command = new NpgsqlCommand(rlsSql, connection))
        {
            var count = Convert.ToInt32(await command.ExecuteScalarAsync());
            Assert.Equal(ReservationTables.Length, count);
        }

        var policySql = $"""
            SELECT count(*)
            FROM pg_policies
            WHERE schemaname = 'portal'
              AND tablename IN ({tableNames})
              AND policyname LIKE '%_tenant_isolation'
            """;
        await using (var command = new NpgsqlCommand(policySql, connection))
        {
            var count = Convert.ToInt32(await command.ExecuteScalarAsync());
            Assert.Equal(ReservationTables.Length, count);
        }

        const string roleSetup = """
            DO $do$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'portal_reservation_runtime_test') THEN
                EXECUTE 'CREATE ROLE portal_reservation_runtime_test NOLOGIN NOBYPASSRLS';
              END IF;
            END
            $do$;
            """;
        await using (var command = new NpgsqlCommand(roleSetup, connection))
            await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand(
            "GRANT USAGE ON SCHEMA portal TO portal_reservation_runtime_test", connection))
            await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand(
            "GRANT SELECT ON ALL TABLES IN SCHEMA portal TO portal_reservation_runtime_test", connection))
            await command.ExecuteNonQueryAsync();

        var tenantId = Guid.Parse("a4f3d9b8-2c1e-4d6f-9a7b-8c5d4e3f2a10");
        var communityId = Guid.Parse("b5f4e0c9-3d2f-4e70-a8c1-9d6e5f4a3b21");
        var moduleId = Guid.Parse("c6a5f1d0-4e30-4f81-b9d2-0e7f6a5b4c32");
        var resourceId = Guid.Parse("d7b6f2e1-5f41-4092-cae3-1f807b6c5d43");
        var policyId = Guid.Parse("e8c703f2-6052-41a3-dbf4-20918c7d6e54");

        await using var transaction = await connection.BeginTransactionAsync();
        const string moduleSql = """
            INSERT INTO portal.reservation_module_settings
              (id, tenant_id, community_crm_id, module_key, is_enabled, time_zone_id,
               operating_hours, booking_horizon_days)
            VALUES (@module, @tenant, @community, 'work_room', true, 'Europe/Madrid',
                    '{}'::jsonb, 30)
            """;
        await using (var command = new NpgsqlCommand(moduleSql, connection, transaction))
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
            VALUES (@resource, @tenant, @community, @module, 'work_room',
                    'RLS test room', 4, false)
            """;
        await using (var command = new NpgsqlCommand(resourceSql, connection, transaction))
        {
            command.Parameters.AddWithValue("resource", resourceId);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("community", communityId);
            command.Parameters.AddWithValue("module", moduleId);
            await command.ExecuteNonQueryAsync();
        }

        const string resourcePolicyInsertSql = """
            INSERT INTO portal.reservation_resource_policies
              (id, tenant_id, resource_id, slot_duration_minutes,
               maximum_reservation_minutes, maximum_party_size)
            VALUES (@policy, @tenant, @resource, 30, 120, 4)
            """;
        await using (var command = new NpgsqlCommand(resourcePolicyInsertSql, connection, transaction))
        {
            command.Parameters.AddWithValue("policy", policyId);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("resource", resourceId);
            await command.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand(
            "SET LOCAL ROLE portal_reservation_runtime_test", connection, transaction))
            await command.ExecuteNonQueryAsync();

        const string countSql = """
            SELECT count(*) FROM portal.reservation_resources WHERE id = @resource
            """;
        await using (var command = new NpgsqlCommand(countSql, connection, transaction))
        {
            command.Parameters.AddWithValue("resource", resourceId);
            Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }

        await using (var command = new NpgsqlCommand(
            "SELECT set_config('portal.tenant_id', @tenant, true)", connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenantId.ToString());
            await command.ExecuteNonQueryAsync();
        }
        await using (var command = new NpgsqlCommand(countSql, connection, transaction))
        {
            command.Parameters.AddWithValue("resource", resourceId);
            Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }

        await using (var command = new NpgsqlCommand(
            "SELECT set_config('portal.tenant_id', @tenant, true)", connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", Guid.NewGuid().ToString());
            await command.ExecuteNonQueryAsync();
        }
        await using (var command = new NpgsqlCommand(countSql, connection, transaction))
        {
            command.Parameters.AddWithValue("resource", resourceId);
            Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }

        await transaction.RollbackAsync();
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
