using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalBasicEntitlementPolicyTests
{
    [Theory]
    [InlineData("residents")]
    [InlineData("archive")]
    [InlineData("email_notifications")]
    [InlineData("system_inapp_notifications")]
    [InlineData("community_notices")]
    [InlineData("documents")]
    [InlineData("requests")]
    [InlineData("basic_calendars")]
    [InlineData("basic_reservations")]
    public void Includes_only_the_defined_basic_features(string feature)
    {
        Assert.True(PortalBasicEntitlementPolicy.Includes(feature));
    }

    [Theory]
    [InlineData("finance")]
    [InlineData("arrears")]
    [InlineData("payment_reminders")]
    [InlineData("advanced_reservations")]
    [InlineData("reservation_fees")]
    [InlineData("suppliers")]
    [InlineData("maintenance")]
    [InlineData("parcels")]
    [InlineData("visitors")]
    [InlineData("qr_access")]
    [InlineData("ai_allowance")]
    [InlineData("portfolio_dashboard")]
    [InlineData("advanced_roles")]
    [InlineData("advanced_audit")]
    [InlineData("analytics")]
    [InlineData("public_api")]
    public void Explicitly_excludes_features_not_in_basic(string feature)
    {
        Assert.True(PortalBasicEntitlementPolicy.ExplicitlyExcludes(feature));
        Assert.False(PortalBasicEntitlementPolicy.Includes(feature));
    }

    [Fact]
    public void Basic_has_250_mib_archive_per_billable_unit_and_unlimited_residents()
    {
        Assert.Equal(262_144_000L, PortalBasicEntitlementPolicy.IncludedArchiveBytesPerBillableUnit);
        Assert.True(PortalBasicEntitlementPolicy.ResidentsAreUnlimited);
    }

    [Fact]
    public void Unknown_features_fail_closed()
    {
        Assert.False(PortalBasicEntitlementPolicy.Includes("future_feature"));
        Assert.False(PortalBasicEntitlementPolicy.ExplicitlyExcludes("future_feature"));
        Assert.False(PortalBasicEntitlementPolicy.Includes(""));
    }
}
