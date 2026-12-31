using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalUsageBillingPolicyTests
{
    private readonly PortalUsageBillingPolicy _policy = new();

    [Theory]
    [InlineData(PortalUsageKind.SmsSegment)]
    [InlineData(PortalUsageKind.WhatsAppMessage)]
    [InlineData(PortalUsageKind.ManualInAppDelivery)]
    public void Bills_only_confirmed_deliveries(PortalUsageKind kind)
    {
        var candidate = Candidate(kind, PortalUsageSource.Manual, PortalDeliveryStatus.Delivered);

        var result = _policy.Evaluate(candidate);

        Assert.NotNull(result);
        Assert.Equal(kind, result.Kind);
        Assert.Equal(candidate.Quantity, result.Quantity);
    }

    [Fact]
    public void Does_not_bill_failed_or_accepted_sms()
    {
        Assert.Null(_policy.Evaluate(Candidate(
            PortalUsageKind.SmsSegment, PortalUsageSource.Manual, PortalDeliveryStatus.Accepted)));
        Assert.Null(_policy.Evaluate(Candidate(
            PortalUsageKind.SmsSegment, PortalUsageSource.Manual, PortalDeliveryStatus.Failed)));
    }

    [Fact]
    public void Does_not_bill_email()
    {
        Assert.Null(_policy.Evaluate(Candidate(
            PortalUsageKind.EmailDelivery, PortalUsageSource.Manual, PortalDeliveryStatus.Delivered)));
    }

    [Fact]
    public void Bills_confirmed_system_inapp_under_the_same_prepaid_bundle_model()
    {
        Assert.NotNull(_policy.Evaluate(Candidate(
            PortalUsageKind.ManualInAppDelivery, PortalUsageSource.System, PortalDeliveryStatus.Delivered)));
    }

    [Fact]
    public void Archive_overage_requires_storage_snapshot()
    {
        Assert.Null(_policy.Evaluate(Candidate(
            PortalUsageKind.ArchiveOverageByte, PortalUsageSource.Manual, PortalDeliveryStatus.Reconciled)));

        var result = _policy.Evaluate(Candidate(
            PortalUsageKind.ArchiveOverageByte, PortalUsageSource.StorageSnapshot, PortalDeliveryStatus.Reconciled));

        Assert.NotNull(result);
        Assert.Equal(PortalUsageKind.ArchiveOverageByte, result.Kind);
    }

    [Fact]
    public void Rejects_missing_tenant_and_non_positive_quantity()
    {
        Assert.Throws<ArgumentException>(() => _policy.Evaluate(
            Candidate(PortalUsageKind.SmsSegment, PortalUsageSource.Manual, PortalDeliveryStatus.Delivered)
                with { TenantId = Guid.Empty }));

        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.Evaluate(
            Candidate(PortalUsageKind.SmsSegment, PortalUsageSource.Manual, PortalDeliveryStatus.Delivered)
                with { Quantity = 0 }));
    }

    private static PortalUsageCandidate Candidate(
        PortalUsageKind kind,
        PortalUsageSource source,
        PortalDeliveryStatus status) =>
        new(
            Guid.NewGuid(),
            "op-001",
            "tenant-op-001",
            kind,
            source,
            status,
            2,
            kind == PortalUsageKind.SmsSegment ? "segment" : "unit",
            DateTimeOffset.UtcNow);
}
