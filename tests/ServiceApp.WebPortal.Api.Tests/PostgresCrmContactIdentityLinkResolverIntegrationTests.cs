using Microsoft.Extensions.Configuration;
using Npgsql;
using ServiceApp.WebPortal.Api.Security;

namespace ServiceApp.WebPortal.Api.Tests;

/// <summary>
/// Real PostgreSQL integration test. CI supplies a disposable database named
/// portal_identity_test; this test refuses to run against any other database.
/// </summary>
public sealed class PostgresCrmContactIdentityLinkResolverIntegrationTests
{
    [Fact]
    public async Task Resolves_only_verified_non_revoked_identity_links_from_PostgreSql()
    {
        var connectionString = Environment.GetEnvironmentVariable("PORTAL_IDENTITY_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(connectionString),
            "PORTAL_IDENTITY_TEST_CONNECTION_STRING must point to the disposable portal_identity_test database.");

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.Equal("portal_identity_test", builder.Database);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var migrationPath = FindRepositoryFile("database/postgresql/006_cognito_crm_identity_links.sql");
        var migration = await File.ReadAllTextAsync(migrationPath);
        await using (var migrationCommand = new NpgsqlCommand(migration, connection))
            await migrationCommand.ExecuteNonQueryAsync();

        var subject = "integration-test-" + Guid.NewGuid().ToString("N");
        var contactId = Guid.NewGuid();
        var rowId = Guid.NewGuid();

        try
        {
            await using (var insert = new NpgsqlCommand("""
                INSERT INTO portal.cognito_crm_identity_links
                    (id, cognito_sub, crm_contact_id, verified_at, created_by)
                VALUES (@id, @subject, @contact, now(), 'ci-integration-test');
                """, connection))
            {
                insert.Parameters.AddWithValue("id", rowId);
                insert.Parameters.AddWithValue("subject", subject);
                insert.Parameters.AddWithValue("contact", contactId);
                await insert.ExecuteNonQueryAsync();
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PORTAL_DATABASE_CONNECTION_STRING"] = connectionString
                })
                .Build();
            var resolver = new PostgresCrmContactIdentityLinkResolver(configuration);

            Assert.Equal(contactId, await resolver.ResolveActiveCrmContactIdAsync(subject));
            Assert.Null(await resolver.ResolveActiveCrmContactIdAsync(subject + "-unknown"));

            await using (var revoke = new NpgsqlCommand("""
                UPDATE portal.cognito_crm_identity_links
                SET revoked_at = now(), revoked_by = 'ci-integration-test'
                WHERE id = @id;
                """, connection))
            {
                revoke.Parameters.AddWithValue("id", rowId);
                Assert.Equal(1, await revoke.ExecuteNonQueryAsync());
            }

            Assert.Null(await resolver.ResolveActiveCrmContactIdAsync(subject));
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand(
                "DELETE FROM portal.cognito_crm_identity_links WHERE id = @id;", connection);
            cleanup.Parameters.AddWithValue("id", rowId);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Could not locate repository file: {relativePath}");
    }
}
