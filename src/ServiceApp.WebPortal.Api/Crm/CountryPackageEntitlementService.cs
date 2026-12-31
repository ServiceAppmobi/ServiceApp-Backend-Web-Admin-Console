using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Microsoft.Xrm.Tooling.Connector;

namespace ServiceApp.WebPortal.Api.Crm;

public sealed record CountryPackageAvailability(
    string CountryCode,
    string CountryName,
    bool Basic,
    bool Pro,
    bool Enterprise)
{
    public bool IsEnabled(string? packageCode) => string.IsNullOrWhiteSpace(packageCode) ? false : packageCode.Trim().ToLowerInvariant() switch
    {
        "basic" => Basic,
        "pro" or "professional" => Pro,
        "enterprise" => Enterprise,
        _ => false
    };
}

/// <summary>
/// Reuses the same Dataverse connection-string contract as the legacy WebService:
/// MicrosoftDynamicsCRM / CRM_CONNECTION_STRING. No credentials are stored in source.
/// Access is fail-closed when configuration, CRM connectivity, country or field values are missing.
/// </summary>
public sealed class CountryPackageEntitlementService(IConfiguration configuration)
{
    private readonly string _connectionString =
        configuration.GetConnectionString("MicrosoftDynamicsCRM") ??
        configuration["MicrosoftDynamicsCRM"] ??
        configuration["CRM_CONNECTION_STRING"] ??
        string.Empty;

    private readonly string _entityName =
        configuration["DynamicsCrm:CountryEntityLogicalName"] ?? "new_panstwo";

    private readonly string _countryCodeAttribute =
        configuration["DynamicsCrm:CountryCodeAttributeLogicalName"] ?? "new_kodpanstwa";

    private const string CountryNameAttribute = "new_name";
    private const string BasicAttribute = "new_basic2";
    private const string ProAttribute = "new_profesional2";
    private const string EnterpriseAttribute = "new_enterprise2";

    public async Task<IReadOnlyDictionary<string, CountryPackageAvailability>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        ValidateConfiguration();
        return await Task.Run(() =>
        {
            using var client = CreateClient();
            var query = new QueryExpression(_entityName)
            {
                ColumnSet = new ColumnSet(CountryNameAttribute, _countryCodeAttribute, BasicAttribute, ProAttribute, EnterpriseAttribute),
                PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
            };
            // Inactive country rows must never enable a subscription package.
            query.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);

            var results = new Dictionary<string, CountryPackageAvailability>(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = client.RetrieveMultiple(query);
                foreach (var entity in page.Entities)
                {
                    var code = ReadCountryCode(entity, _countryCodeAttribute);
                    if (code is null) continue;
                    results[code] = ReadAvailability(entity, code);
                }

                if (!page.MoreRecords) break;
                query.PageInfo.PageNumber++;
                query.PageInfo.PagingCookie = page.PagingCookie;
            }

            return (IReadOnlyDictionary<string, CountryPackageAvailability>)results;
        }, cancellationToken);
    }

    public async Task<CountryPackageAvailability?> GetCountryAsync(
        string countryCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(countryCode) || countryCode.Trim().Length != 2)
            throw new ArgumentException("A two-letter ISO country code is required.", nameof(countryCode));

        var all = await GetAllAsync(cancellationToken);
        return all.GetValueOrDefault(countryCode.Trim().ToUpperInvariant());
    }

    private CrmServiceClient CreateClient()
    {
        var client = new CrmServiceClient(_connectionString);
        if (!client.IsReady)
        {
            var detail = string.IsNullOrWhiteSpace(client.LastCrmError)
                ? "No CRM connection details were returned."
                : client.LastCrmError;
            client.Dispose();
            throw new InvalidOperationException("Dynamics CRM connection failed: " + detail);
        }
        return client;
    }

    private void ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException("The existing MicrosoftDynamicsCRM / CRM_CONNECTION_STRING secret is not configured.");
        if (string.IsNullOrWhiteSpace(_entityName) || string.IsNullOrWhiteSpace(_countryCodeAttribute))
            throw new InvalidOperationException("Country metadata defaults to new_panstwo / new_kodpanstwa; override only if the CRM schema differs.");
    }

    private static CountryPackageAvailability ReadAvailability(Entity entity, string countryCode) =>
        new(
            countryCode,
            entity.GetAttributeValue<string>(CountryNameAttribute) ?? string.Empty,
            IsYes(entity, BasicAttribute),
            IsYes(entity, ProAttribute),
            IsYes(entity, EnterpriseAttribute));

    private static bool IsYes(Entity entity, string attribute)
    {
        if (!entity.Attributes.TryGetValue(attribute, out var value) || value is null)
            return false;

        return value switch
        {
            bool boolean => boolean,
            OptionSetValue option => option.Value == 1,
            int integer => integer == 1,
            string text => text.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                           text.Equals("tak", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static string? ReadCountryCode(Entity entity, string attribute)
    {
        if (!entity.Attributes.TryGetValue(attribute, out var value) || value is null)
            return null;

        var code = value switch
        {
            string text => text,
            EntityReference reference => reference.Name,
            _ => value.ToString()
        };

        code = code?.Trim().ToUpperInvariant();
        return code is { Length: 2 } ? code : null;
    }
}
