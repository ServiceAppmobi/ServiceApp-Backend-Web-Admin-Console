namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalPackageUpgradeOption(
    string CurrentPackageCode,
    string TargetPackageCode,
    string ButtonLabel,
    bool RequiresCommunitySelection);

/// <summary>
/// Defines the only self-service package upgrades currently offered by the Portal.
/// This is a domain policy only: it does not change a subscription or initiate a charge.
/// </summary>
public sealed class PortalPackageUpgradePolicy
{
    private static readonly IReadOnlyDictionary<string, string[]> EligibleSources =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["pro"] = ["basic"],
            ["enterprise"] = ["basic", "pro"]
        };

    public IReadOnlyList<string> EligibleSourcePackages(string targetPackageCode)
    {
        var target = Normalize(targetPackageCode);
        return EligibleSources.TryGetValue(target, out var sources)
            ? Array.AsReadOnly(sources)
            : Array.Empty<string>();
    }

    public PortalPackageUpgradeOption? GetOption(string currentPackageCode, string targetPackageCode)
    {
        var current = Normalize(currentPackageCode);
        var target = Normalize(targetPackageCode);

        if (!EligibleSources.TryGetValue(target, out var sources) ||
            !sources.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var displayName = target switch
        {
            "pro" => "Pro",
            "enterprise" => "Enterprise",
            _ => throw new InvalidOperationException("Unsupported target package.")
        };

        return new PortalPackageUpgradeOption(
            current,
            target,
            $"Sprawdź i przejdź na {displayName}",
            RequiresCommunitySelection: true);
    }

    public bool CanUpgrade(string currentPackageCode, string targetPackageCode) =>
        GetOption(currentPackageCode, targetPackageCode) is not null;

    private static string Normalize(string packageCode)
    {
        if (string.IsNullOrWhiteSpace(packageCode))
            throw new ArgumentException("Package code is required.", nameof(packageCode));

        var normalized = packageCode.Trim().ToLowerInvariant();
        if (normalized is not ("basic" or "pro" or "enterprise"))
            throw new ArgumentException("Unsupported package code.", nameof(packageCode));

        return normalized;
    }
}
