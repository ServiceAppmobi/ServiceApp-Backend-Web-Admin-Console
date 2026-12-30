using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ServiceApp.WebPortal.Api.Security;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ManagerMembershipEndpointTests
{
    [Fact]
    public async Task Membership_endpoint_requires_authentication()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/memberships");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Membership_endpoint_denies_authenticated_user_without_verified_CRM_link()
    {
        await using var factory = CreateAuthenticatedFactory(
            identityLinks: new FakeIdentityLinks(null),
            accountDirectory: new FakeAccountDirectory([]));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/memberships");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Membership_endpoint_returns_only_account_IDs_for_verified_manager()
    {
        var contactId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var identityLinks = new FakeIdentityLinks(contactId);
        var directory = new FakeAccountDirectory([accountId]);
        await using var factory = CreateAuthenticatedFactory(identityLinks, directory);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/memberships");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("dynamics_crm_manager_memberships", body);
        Assert.Contains(accountId.ToString(), body);
        Assert.DoesNotContain(contactId.ToString(), body);
        Assert.Equal("test-cognito-subject", identityLinks.LastSubject);
        Assert.Equal(contactId, directory.LastContactId);
    }

    private static WebApplicationFactory<Program> CreateAuthenticatedFactory(
        ICrmContactIdentityLinkResolver identityLinks,
        IDynamicsCrmManagerAccountDirectory accountDirectory) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Cognito:Region"] = "eu-west-2",
                    ["Authentication:Cognito:UserPoolId"] = "eu-west-2_testpool",
                    ["Authentication:Cognito:AppClientId"] = "portal-test-client"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICrmContactIdentityLinkResolver>();
                services.RemoveAll<IDynamicsCrmManagerAccountDirectory>();
                services.AddSingleton(identityLinks);
                services.AddSingleton(accountDirectory);
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.TestScheme;
                    options.DefaultChallengeScheme = TestAuthHandler.TestScheme;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                    TestAuthHandler.TestScheme, _ => { });
            });
        });

    private sealed class FakeIdentityLinks(Guid? contactId) : ICrmContactIdentityLinkResolver
    {
        public string? LastSubject { get; private set; }

        public Task<Guid?> ResolveActiveCrmContactIdAsync(
            string cognitoSubject,
            CancellationToken cancellationToken = default)
        {
            LastSubject = cognitoSubject;
            return Task.FromResult(contactId);
        }
    }

    private sealed class FakeAccountDirectory(IReadOnlyList<Guid> accountIds)
        : IDynamicsCrmManagerAccountDirectory
    {
        public Guid LastContactId { get; private set; }

        public Task<IReadOnlyList<Guid>> GetManagerAccountIdsAsync(
            Guid trustedCrmContactId,
            CancellationToken cancellationToken = default)
        {
            LastContactId = trustedCrmContactId;
            return Task.FromResult(accountIds);
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string TestScheme = "PortalTest";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new[]
            {
                new Claim("sub", "test-cognito-subject"),
                new Claim("token_use", "access"),
                new Claim("client_id", "portal-test-client")
            };
            var identity = new ClaimsIdentity(claims, TestScheme);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, TestScheme);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
