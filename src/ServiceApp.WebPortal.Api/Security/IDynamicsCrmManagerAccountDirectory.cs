namespace ServiceApp.WebPortal.Api.Security;

public interface IDynamicsCrmManagerAccountDirectory
{
    Task<IReadOnlyList<Guid>> GetManagerAccountIdsAsync(
        Guid trustedCrmContactId,
        CancellationToken cancellationToken = default);
}
