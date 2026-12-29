namespace ServiceApp.WebPortal.Api.Billing;

public enum PortalUsageKind
{
    SmsSegment,
    WhatsAppMessage,
    ManualInAppDelivery,
    EmailDelivery,
    ArchiveOverageByte
}

public enum PortalUsageSource
{
    Manual,
    System,
    StorageSnapshot
}

public enum PortalDeliveryStatus
{
    Recorded,
    Accepted,
    Delivered,
    Failed,
    Undelivered,
    Reconciled
}

public sealed record PortalUsageCandidate(
    Guid TenantId,
    string OperationId,
    string IdempotencyKey,
    PortalUsageKind Kind,
    PortalUsageSource Source,
    PortalDeliveryStatus Status,
    decimal Quantity,
    string UnitCode,
    DateTimeOffset OccurredAt);

public sealed record BillablePortalUsage(
    Guid TenantId,
    string OperationId,
    string IdempotencyKey,
    PortalUsageKind Kind,
    decimal Quantity,
    string UnitCode,
    DateTimeOffset OccurredAt);

/// <summary>
/// Converts provider-backed usage facts into billable usage candidates.
/// Persistence and Stripe dispatch are deliberately separate so a caller can
/// commit the ledger transaction before publishing a meter event.
/// </summary>
public sealed class PortalUsageBillingPolicy
{
    public BillablePortalUsage? Evaluate(PortalUsageCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (candidate.TenantId == Guid.Empty)
            throw new ArgumentException("A verified tenant is required.", nameof(candidate));
        if (string.IsNullOrWhiteSpace(candidate.OperationId))
            throw new ArgumentException("An operation ID is required.", nameof(candidate));
        if (string.IsNullOrWhiteSpace(candidate.IdempotencyKey))
            throw new ArgumentException("An idempotency key is required.", nameof(candidate));
        if (candidate.Quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(candidate), "Usage quantity must be positive.");

        // Email is included in the subscription and is never per-message billed.
        if (candidate.Kind == PortalUsageKind.EmailDelivery)
            return null;

        // System-generated InApp notifications are free.
        if (candidate.Kind == PortalUsageKind.ManualInAppDelivery &&
            candidate.Source != PortalUsageSource.Manual)
            return null;

        if (candidate.Kind == PortalUsageKind.ArchiveOverageByte &&
            candidate.Source != PortalUsageSource.StorageSnapshot)
            return null;

        // A send attempt, acceptance or failure is not proof of billable delivery.
        if (candidate.Status != PortalDeliveryStatus.Delivered &&
            candidate.Status != PortalDeliveryStatus.Reconciled)
            return null;

        if (candidate.Kind == PortalUsageKind.ManualInAppDelivery &&
            candidate.Status != PortalDeliveryStatus.Delivered &&
            candidate.Status != PortalDeliveryStatus.Reconciled)
            return null;

        return new BillablePortalUsage(
            candidate.TenantId,
            candidate.OperationId,
            candidate.IdempotencyKey,
            candidate.Kind,
            candidate.Quantity,
            candidate.UnitCode,
            candidate.OccurredAt);
    }
}
