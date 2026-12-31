namespace ServiceApp.WebPortal.Api.Security;

/// <summary>
/// Resolves only an operator-verified, active identity link. Implementations
/// must never infer a CRM Contact from email, phone, Cognito username or client input.
/// </summary>
public interface ICrmContactIdentityLinkResolver
{
    Task<Guid?> ResolveActiveCrmContactIdAsync(
        string cognitoSubject,
        CancellationToken cancellationToken = default);
}
