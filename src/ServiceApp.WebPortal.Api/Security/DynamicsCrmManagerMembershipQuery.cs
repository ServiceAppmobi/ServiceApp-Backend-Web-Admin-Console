using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Tooling.Connector;

namespace ServiceApp.WebPortal.Api.Security;

/// <summary>
/// Checks the manager/board membership relationships used by the legacy CRM
/// manager application. The supplied Contact GUID must already have been
/// resolved from a trusted server-side identity mapping; it must never come
/// directly from a browser field or an unverified token claim.
/// </summary>
public sealed class DynamicsCrmManagerMembershipQuery(IConfiguration configuration) : IDynamicsCrmManagerMembershipCheck, IDynamicsCrmManagerAccountDirectory
{
    private readonly string _connectionString =
        configuration.GetConnectionString("MicrosoftDynamicsCRM") ??
        configuration["MicrosoftDynamicsCRM"] ??
        configuration["CRM_CONNECTION_STRING"] ??
        string.Empty;

    // Logical names used for the ten legacy manager lookups. Before querying records, these names are checked against live Dynamics account metadata
    // and HomeRepository.GetCommunitiesByUser.
    public static IReadOnlyList<string> ManagerContactLookupAttributes { get; } =
    [
        "new_kontaktpodstawowy",
        "new_iczlonekzarzadu",
        "new_iiczonekzarzdu",
        "new_iiiczonekzarzdu",
        "new_ivczonekzarzdu",
        "new_vczonekzarzdu",
        "new_viczonekzarzdu",
        "new_viiczonekzarzdu",
        "new_viiiczonekzarzdu",
        "new_ixczonekzarzdu"
    ];

    /// <summary>
    /// Verifies that the specified CRM Contact is assigned to the specified
    /// Dynamics account as primary contact or one of its nine board members.
    /// This does not resolve identity and does not grant resident permissions.
    /// </summary>
    public async Task<bool> IsManagerMemberAsync(
        Guid trustedCrmContactId,
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (trustedCrmContactId == Guid.Empty || accountId == Guid.Empty)
            return false;

        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException(
                "The existing MicrosoftDynamicsCRM / CRM_CONNECTION_STRING secret is not configured.");

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var client = new CrmServiceClient(_connectionString);
            if (!client.IsReady)
            {
                var detail = string.IsNullOrWhiteSpace(client.LastCrmError)
                    ? "No CRM connection details were returned."
                    : client.LastCrmError;
                throw new InvalidOperationException("Dynamics CRM connection failed: " + detail);
            }

            ValidateLiveManagerLookupMetadata(client);
            var result = client.RetrieveMultiple(BuildMembershipQuery(trustedCrmContactId, accountId));
            return result.Entities.Count > 0;
        }, cancellationToken);
    }

    /// <summary>
    /// Lists only account IDs where this verified Contact is the primary
    /// contact or one of the nine board members. Results are paged from CRM.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> GetManagerAccountIdsAsync(
        Guid trustedCrmContactId,
        CancellationToken cancellationToken = default)
    {
        if (trustedCrmContactId == Guid.Empty)
            return [];

        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException(
                "The existing MicrosoftDynamicsCRM / CRM_CONNECTION_STRING secret is not configured.");

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var client = new CrmServiceClient(_connectionString);
            if (!client.IsReady)
            {
                var detail = string.IsNullOrWhiteSpace(client.LastCrmError)
                    ? "No CRM connection details were returned."
                    : client.LastCrmError;
                throw new InvalidOperationException("Dynamics CRM connection failed: " + detail);
            }

            ValidateLiveManagerLookupMetadata(client);
            var query = BuildManagerAccountsQuery(trustedCrmContactId);
            return ReadAllManagerAccountIds(
                query,
                client.RetrieveMultiple,
                cancellationToken);
        }, cancellationToken);
    }

    /// <summary>
    /// Validates the configured logical names against the live Dynamics
    /// account metadata before issuing any manager-membership query. This
    /// prevents a misspelled or changed lookup field from silently granting
    /// incomplete access.
    /// </summary>
    private static void ValidateLiveManagerLookupMetadata(CrmServiceClient client)
    {
        var response = (RetrieveEntityResponse)client.Execute(new RetrieveEntityRequest
        {
            LogicalName = "account",
            EntityFilters = EntityFilters.Attributes,
            RetrieveAsIfPublished = true
        });

        var lookupTargets = response.EntityMetadata.Attributes
            .OfType<LookupAttributeMetadata>()
            .ToDictionary(
                attribute => attribute.LogicalName,
                attribute => attribute.Targets?.Contains("contact", StringComparer.OrdinalIgnoreCase) == true,
                StringComparer.OrdinalIgnoreCase);

        ValidateManagerLookupMetadata(lookupTargets);
    }

    /// <summary>
    /// Pure contract check used by tests. Every configured manager field must
    /// exist as a lookup targeting Contact in the live account metadata.
    /// </summary>
    public static void ValidateManagerLookupMetadata(IReadOnlyDictionary<string, bool> lookupTargetsContact)
    {
        foreach (var attribute in ManagerContactLookupAttributes)
        {
            if (!lookupTargetsContact.TryGetValue(attribute, out var targetsContact) || !targetsContact)
            {
                throw new InvalidOperationException(
                    $"Dynamics account manager lookup '{attribute}' is missing or is not a Contact lookup. Membership access is disabled until CRM metadata is reconciled.");
            }
        }
    }

    /// <summary>
    /// Reads every page of a manager-account query. Kept separate from the
    /// SDK client so paging-cookie propagation, duplicate IDs and malformed
    /// rows can be tested without a live CRM connection.
    /// </summary>
    public static IReadOnlyList<Guid> ReadAllManagerAccountIds(
        QueryExpression query,
        Func<QueryExpression, EntityCollection> retrievePage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(retrievePage);

        if (!string.Equals(query.EntityName, "account", StringComparison.OrdinalIgnoreCase) ||
            !query.ColumnSet.Columns.Contains("accountid", StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "A manager account query selecting accountid is required.",
                nameof(query));
        }

        var accountIds = new HashSet<Guid>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = retrievePage(query)
                ?? throw new InvalidOperationException("Dynamics CRM returned an empty page response.");

            foreach (var entity in page.Entities)
            {
                var id = entity.GetAttributeValue<Guid>("accountid");
                if (id != Guid.Empty)
                    accountIds.Add(id);
            }

            if (!page.MoreRecords)
                break;

            query.PageInfo.PageNumber++;
            query.PageInfo.PagingCookie = page.PagingCookie;
        }

        return accountIds.ToArray();
    }

    /// <summary>
    /// Exposed for deterministic contract tests; it creates a read-only
    /// account lookup query and does not contact Dynamics.
    /// </summary>
    public static QueryExpression BuildManagerAccountsQuery(Guid crmContactId)
    {
        if (crmContactId == Guid.Empty)
            throw new ArgumentException("A verified CRM Contact ID is required.", nameof(crmContactId));

        var query = new QueryExpression("account")
        {
            ColumnSet = new ColumnSet("accountid"),
            PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
        };

        var membership = new FilterExpression(LogicalOperator.Or);
        foreach (var attribute in ManagerContactLookupAttributes)
            membership.AddCondition(attribute, ConditionOperator.Equal, crmContactId);

        query.Criteria.AddFilter(membership);
        return query;
    }

    /// <summary>
    /// Exposed for deterministic contract tests; it creates a read-only
    /// account lookup query and does not contact Dynamics.
    /// </summary>
    public static QueryExpression BuildMembershipQuery(Guid crmContactId, Guid accountId)
    {
        if (crmContactId == Guid.Empty)
            throw new ArgumentException("A verified CRM Contact ID is required.", nameof(crmContactId));
        if (accountId == Guid.Empty)
            throw new ArgumentException("A Dynamics account ID is required.", nameof(accountId));

        var query = new QueryExpression("account")
        {
            ColumnSet = new ColumnSet(false),
            TopCount = 1
        };
        query.Criteria.AddCondition("accountid", ConditionOperator.Equal, accountId);

        var membership = new FilterExpression(LogicalOperator.Or);
        foreach (var attribute in ManagerContactLookupAttributes)
            membership.AddCondition(attribute, ConditionOperator.Equal, crmContactId);

        query.Criteria.AddFilter(membership);
        return query;
    }
}
