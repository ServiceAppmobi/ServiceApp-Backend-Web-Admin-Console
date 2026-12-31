using System.Security.Claims;
using ServiceApp.WebPortal.Api.Security;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class CognitoAccessTokenClaimsTests
{
    [Fact]
    public void Accepts_authenticated_access_token_for_the_configured_app_client()
    {
        var principal = Principal(("sub", "cognito-user-123"), ("token_use", "access"), ("client_id", "portal-client"));

        Assert.True(CognitoAccessTokenClaims.IsValid(principal, "portal-client"));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("refresh")]
    [InlineData("")]
    public void Rejects_non_access_token_use(string tokenUse)
    {
        var principal = Principal(("sub", "cognito-user-123"), ("token_use", tokenUse), ("client_id", "portal-client"));

        Assert.False(CognitoAccessTokenClaims.IsValid(principal, "portal-client"));
    }

    [Fact]
    public void Rejects_token_from_a_different_app_client()
    {
        var principal = Principal(("sub", "cognito-user-123"), ("token_use", "access"), ("client_id", "another-client"));

        Assert.False(CognitoAccessTokenClaims.IsValid(principal, "portal-client"));
    }

    [Fact]
    public void Rejects_missing_subject_or_missing_expected_client()
    {
        Assert.False(CognitoAccessTokenClaims.IsValid(
            Principal(("token_use", "access"), ("client_id", "portal-client")),
            "portal-client"));
        Assert.False(CognitoAccessTokenClaims.IsValid(
            Principal(("sub", "cognito-user-123"), ("token_use", "access"), ("client_id", "portal-client")),
            null));
    }

    [Fact]
    public void Rejects_unauthenticated_principal()
    {
        var identity = new ClaimsIdentity(
            [new Claim("sub", "cognito-user-123"), new Claim("token_use", "access"), new Claim("client_id", "portal-client")]);
        var principal = new ClaimsPrincipal(identity);

        Assert.False(CognitoAccessTokenClaims.IsValid(principal, "portal-client"));
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(
            claims.Select(claim => new Claim(claim.Type, claim.Value)),
            authenticationType: "Bearer"));
}
