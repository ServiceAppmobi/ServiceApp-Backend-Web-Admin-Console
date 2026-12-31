namespace ServiceApp.WebPortal.Api.Security;

public interface IDynamicsCrmManagerMembershipCheck
{
    Task<bool> IsManagerMemberAsync(
        Guid trustedCrmContactId,
        Guid accountId,
        CancellationToken cancellationToken = default);
}
