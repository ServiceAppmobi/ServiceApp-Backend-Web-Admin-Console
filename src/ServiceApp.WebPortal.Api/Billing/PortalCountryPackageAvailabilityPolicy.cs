namespace ServiceApp.WebPortal.Api.Billing;

public static class PortalCountryPackageAvailabilityPolicy
{
    private static readonly IReadOnlyDictionary<string, string> CrmFields =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["basic"] = "new_basic2",
            ["pro"] = "new_profesional2",
            ["enterprise"] = "new_enterprise2"
        };

    public static string CrmFieldFor(string packageCode)
    {
        var package = packageCode?.Trim().ToLowerInvariant();
        return package is not null && CrmFields.TryGetValue(package, out var field)
            ? field
            : throw new ArgumentException("Unsupported Portal package.", nameof(packageCode));
    }

    /// <summary>
    /// CRM Yes/Tak allows a country package to be selected and used.
    /// No/Nie, null and unknown values fail closed.
    /// The CRM value must be fetched server-side; never accept it from a browser.
    /// </summary>
    public static bool IsEnabledByCrm(string? value) =>
        value?.Trim().ToLowerInvariant() is "yes" or "tak" or "true" or "1";
}
