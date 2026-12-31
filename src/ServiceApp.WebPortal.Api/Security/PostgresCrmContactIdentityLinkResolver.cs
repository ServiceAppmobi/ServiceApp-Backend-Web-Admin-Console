using Npgsql;

namespace ServiceApp.WebPortal.Api.Security;

/// <summary>
/// Reads the Portal-owned identity-link record. CRM Contact and account data
/// remain authoritative in Dynamics; only the verified identity relationship
/// is stored here. The runtime DB role must have SELECT-only access.
/// </summary>
public sealed class PostgresCrmContactIdentityLinkResolver(IConfiguration configuration)
    : ICrmContactIdentityLinkResolver
{
    private readonly string _connectionString =
        configuration.GetConnectionString("PortalDatabase") ??
        configuration["PORTAL_DATABASE_CONNECTION_STRING"] ??
        string.Empty;

    public async Task<Guid?> ResolveActiveCrmContactIdAsync(
        string cognitoSubject,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cognitoSubject))
            return null;

        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException(
                "The dedicated PortalDatabase connection is not configured.");

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT crm_contact_id
            FROM portal.cognito_crm_identity_links
            WHERE cognito_sub = @subject
              AND verified_at IS NOT NULL
              AND revoked_at IS NULL
            LIMIT 2;
            """;

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("subject", cognitoSubject.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var contactId = reader.GetGuid(0);
        if (contactId == Guid.Empty)
            return null;

        // A second row indicates corrupted/legacy data or a missing uniqueness
        // constraint. Fail closed rather than choosing an arbitrary Contact.
        if (await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException(
                "More than one active CRM identity link exists for this Cognito subject.");

        return contactId;
    }
}
