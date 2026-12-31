namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalBundleUsage(int BundleQuantity, int IncludedConsumedQuantity, int RemainingQuantity, int OverageQuantity);

public sealed record PortalStorageUsage(
    long UsedBytes,
    long IncludedBytes,
    long BillableExtraGigabytes,
    decimal BillableMonthlyQuantity);

/// <summary>
/// Deterministic customer-billing quantities. Persist the returned values in
/// the tenant usage ledger; never calculate billable usage from browser input.
/// </summary>
public sealed class PortalAddOnUsagePolicy
{
    // Decimal GB, consistent with the unit sold by cloud storage providers.
    public const long BytesPerGigabyte = 1_000_000_000L;
    // The first 1 GB is included per community, independent of units/residents.
    public const long IncludedStorageBytesPerCommunity = BytesPerGigabyte;

    public PortalBundleUsage CalculateBundleUsage(int monthlyBundleQuantity, int consumedQuantity)
    {
        if (monthlyBundleQuantity < 0)
            throw new ArgumentOutOfRangeException(nameof(monthlyBundleQuantity));
        if (consumedQuantity < 0)
            throw new ArgumentOutOfRangeException(nameof(consumedQuantity));

        var included = Math.Min(monthlyBundleQuantity, consumedQuantity);
        var overage = Math.Max(0, consumedQuantity - monthlyBundleQuantity);
        return new PortalBundleUsage(monthlyBundleQuantity, included,
            Math.Max(0, monthlyBundleQuantity - consumedQuantity), overage);
    }

    /// <summary>
    /// Charges one extra GB for each started GB above the included 1 GB.
    /// Example: 1.01 GB => quantity 1; 2.01 GB => quantity 2.
    /// </summary>
    public PortalStorageUsage CalculateStorage(long usedBytes)
    {
        if (usedBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(usedBytes));

        var excess = Math.Max(0L, usedBytes - IncludedStorageBytesPerCommunity);
        var extraGb = excess == 0 ? 0 : checked((excess + BytesPerGigabyte - 1) / BytesPerGigabyte);
        return new PortalStorageUsage(
            usedBytes,
            IncludedStorageBytesPerCommunity,
            extraGb,
            extraGb);
    }
}
