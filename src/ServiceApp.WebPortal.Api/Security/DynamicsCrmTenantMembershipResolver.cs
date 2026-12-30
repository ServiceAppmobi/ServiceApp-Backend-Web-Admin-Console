namespace ServiceApp.WebPortal.Api.Security;

/// <summary>
/// Bridges a validated Cognito subject to its operator-verified CRM Contact,
/// then checks the requested Dynamics account's primary/board manager lookups.
/// Resident/property relationships do not grant manager-Portal access.
/// </summary>
public sealed class DynamicsCrmTenantMembershipResolver(
    ICrmContactIdentityLinkResolver identityLinks,
    IDynamicsCrmManagerMembershipCheck crmMembership)
    : ITenantMembershipResolver
{
    public async Task<bool> IsActiveMemberAsync(
        string subject,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(subject) || tenantId == Guid.Empty)
            return false;

        var contactId = await identityLinks.ResolveActiveCrmContactIdAsync(
            subject,
            cancellationToken);

        if (contactId is null || contactId == Guid.Empty)
            return false;

        return await crmMembership.IsManagerMemberAsync(
            contactId.Value,
            tenantId,
            cancellationToken);
    }
}
