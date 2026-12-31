using System.Security.Claims;

namespace ServiceApp.WebPortal.Api.Security;

/// <summary>
/// Validates Cognito access-token claims after JWT signature, issuer and lifetime
/// validation has completed. Cognito ID tokens are deliberately not accepted.
/// </summary>
public static class CognitoAccessTokenClaims
{
    public static bool IsValid(ClaimsPrincipal? principal, string? expectedAppClientId)
    {
        if (principal?.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(expectedAppClientId))
        {
            return false;
        }

        var subject = principal.FindFirst("sub")?.Value;
        var tokenUse = principal.FindFirst("token_use")?.Value;
        var clientId = principal.FindFirst("client_id")?.Value;

        return !string.IsNullOrWhiteSpace(subject) &&
               string.Equals(tokenUse, "access", StringComparison.Ordinal) &&
               string.Equals(clientId, expectedAppClientId, StringComparison.Ordinal);
    }
}
