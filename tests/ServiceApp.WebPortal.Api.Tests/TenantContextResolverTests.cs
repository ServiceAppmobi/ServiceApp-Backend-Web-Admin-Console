using System.Security.Claims;
using ServiceApp.WebPortal.Api.Security;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class TenantContextResolverTests
{
    [Fact]
    public async Task Rejects_unauthenticated_principal()
    {
        var membership = new StubMembershipResolver(true);
        var resolver = new TenantContextResolver(membership);
        var principal = new ClaimsPrincipal(new ClaimsIdentity());
        
        var result = await resolver.ResolveAsync(principal, Guid.NewGuid());

        Assert.Null(result);
        Assert.Equal(0, membership.Calls);
    }

    [Fact]
    public async Task Rejects_empty_tenant_id()
    {
        var membership = new StubMembershipResolver(true);
        var resolver = new TenantContextResolver(membership);
        var principal = AuthenticatedPrincipal("resident-123");

        var result = await resolver.ResolveAsync(principal, Guid.Empty);

        Assert.Null(result);
        Assert.Equal(0, membership.Calls);
    }

    [Fact]
    public async Task Rejects_user_without_verified_active_membership()
    {
        var membership = new StubMembershipResolver(false);
        var resolver = new TenantContextResolver(membership);
        var tenantId = Guid.NewGuid();

        var result = await resolver.ResolveAsync(
            AuthenticatedPrincipal("resident-123"), tenantId);

        Assert.Null(result);
        Assert.Equal(1, membership.Calls);
        Assert.Equal("resident-123", membership.LastSubject);
        Assert.Equal(tenantId, membership.LastTenantId);
    }

    [Fact]
    public async Task Returns_context_only_after_membership_is_verified()
    {
        var membership = new StubMembershipResolver(true);
        var resolver = new TenantContextResolver(membership);
        var tenantId = Guid.NewGuid();

        var result = await resolver.ResolveAsync(
            AuthenticatedPrincipal("resident-123"), tenantId);

        Assert.NotNull(result);
        Assert.Equal(tenantId, result.TenantId);
        Assert.Equal("resident-123", result.Subject);
    }

    private static ClaimsPrincipal AuthenticatedPrincipal(string subject) =>
        new(new ClaimsIdentity(
            [new Claim("sub", subject)],
            authenticationType: "test"));

    private sealed class StubMembershipResolver(bool isMember) : ITenantMembershipResolver
    {
        public int Calls { get; private set; }
        public string? LastSubject { get; private set; }
        public Guid LastTenantId { get; private set; }

        public Task<bool> IsActiveMemberAsync(
            string subject,
            Guid tenantId,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastSubject = subject;
            LastTenantId = tenantId;
            return Task.FromResult(isMember);
        }
    }
}
