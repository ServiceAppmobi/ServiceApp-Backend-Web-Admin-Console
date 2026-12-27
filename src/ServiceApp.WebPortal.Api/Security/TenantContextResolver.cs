using System.Security.Claims;

namespace ServiceApp.WebPortal.Api.Security;

public sealed record PortalTenantContext(Guid TenantId, string Subject);

public interface ITenantMembershipResolver
{
    Task<bool> IsActiveMemberAsync(
        string subject,
        Guid tenantId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Resolves a requested Portal tenant only after checking active membership
/// through a trusted server-side membership source (Dynamics adapter to be added).
/// A tenant ID supplied by the browser is a selector, never proof of access.
/// </summary>
public sealed class TenantContextResolver(ITenantMembershipResolver membershipResolver)
{
    public async Task<PortalTenantContext?> ResolveAsync(
        ClaimsPrincipal principal,
        Guid requestedTenantId,
        CancellationToken cancellationToken = default)
    {
        if (principal.Identity?.IsAuthenticated != true || requestedTenantId == Guid.Empty)
        {
            return null;
        }

        var subject = principal.FindFirst("sub")?.Value
            ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var isActiveMember = await membershipResolver.IsActiveMemberAsync(
            subject,
            requestedTenantId,
            cancellationToken);

        return isActiveMember
            ? new PortalTenantContext(requestedTenantId, subject)
            : null;
    }
}
