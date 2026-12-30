using ServiceApp.WebPortal.Api.Security;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class DynamicsCrmTenantMembershipResolverTests
{
    [Fact]
    public async Task Rejects_blank_subject_without_querying_identity_or_CRM()
    {
        var links = new FakeIdentityLinks(Guid.NewGuid());
        var crm = new FakeCrmMembership(true);
        var resolver = new DynamicsCrmTenantMembershipResolver(links, crm);

        var result = await resolver.IsActiveMemberAsync(" ", Guid.NewGuid(), CancellationToken.None);

        Assert.False(result);
        Assert.Equal(0, links.Calls);
        Assert.Equal(0, crm.Calls);
    }

    [Fact]
    public async Task Rejects_empty_tenant_without_querying_identity_or_CRM()
    {
        var links = new FakeIdentityLinks(Guid.NewGuid());
        var crm = new FakeCrmMembership(true);
        var resolver = new DynamicsCrmTenantMembershipResolver(links, crm);

        var result = await resolver.IsActiveMemberAsync("cognito-subject", Guid.Empty, CancellationToken.None);

        Assert.False(result);
        Assert.Equal(0, links.Calls);
        Assert.Equal(0, crm.Calls);
    }

    [Fact]
    public async Task Rejects_subject_without_verified_identity_link()
    {
        var links = new FakeIdentityLinks(null);
        var crm = new FakeCrmMembership(true);
        var resolver = new DynamicsCrmTenantMembershipResolver(links, crm);

        var result = await resolver.IsActiveMemberAsync("cognito-subject", Guid.NewGuid(), CancellationToken.None);

        Assert.False(result);
        Assert.Equal(1, links.Calls);
        Assert.Equal(0, crm.Calls);
    }

    [Fact]
    public async Task Checks_Dynamics_membership_using_only_the_server_resolved_contact()
    {
        var contactId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var links = new FakeIdentityLinks(contactId);
        var crm = new FakeCrmMembership(true);
        var resolver = new DynamicsCrmTenantMembershipResolver(links, crm);

        var result = await resolver.IsActiveMemberAsync("cognito-subject", tenantId, CancellationToken.None);

        Assert.True(result);
        Assert.Equal("cognito-subject", links.LastSubject);
        Assert.Equal(contactId, crm.LastContactId);
        Assert.Equal(tenantId, crm.LastAccountId);
        Assert.Equal(1, crm.Calls);
    }

    [Fact]
    public async Task Propagates_denied_Dynamics_membership()
    {
        var links = new FakeIdentityLinks(Guid.NewGuid());
        var crm = new FakeCrmMembership(false);
        var resolver = new DynamicsCrmTenantMembershipResolver(links, crm);

        var result = await resolver.IsActiveMemberAsync("cognito-subject", Guid.NewGuid(), CancellationToken.None);

        Assert.False(result);
    }

    private sealed class FakeIdentityLinks(Guid? contactId) : ICrmContactIdentityLinkResolver
    {
        public int Calls { get; private set; }
        public string? LastSubject { get; private set; }

        public Task<Guid?> ResolveActiveCrmContactIdAsync(string cognitoSubject, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastSubject = cognitoSubject;
            return Task.FromResult(contactId);
        }
    }

    private sealed class FakeCrmMembership(bool result) : IDynamicsCrmManagerMembershipCheck
    {
        public int Calls { get; private set; }
        public Guid LastContactId { get; private set; }
        public Guid LastAccountId { get; private set; }

        public Task<bool> IsManagerMemberAsync(Guid trustedCrmContactId, Guid accountId, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastContactId = trustedCrmContactId;
            LastAccountId = accountId;
            return Task.FromResult(result);
        }
    }
}
