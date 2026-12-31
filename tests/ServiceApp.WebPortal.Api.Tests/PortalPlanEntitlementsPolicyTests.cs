using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalPlanEntitlementsPolicyTests
{
    private readonly PortalPlanEntitlementsPolicy _policy = new();

    [Theory]
    [InlineData("basic")]
    [InlineData("pro")]
    [InlineData("enterprise")]
    public void Every_package_uses_same_paid_communication_add_ons_and_community_storage(string package)
    {
        var result = _policy.Evaluate(package);
        Assert.True(result.UnlimitedResidents);
        Assert.True(result.EmailIncluded);
        Assert.True(result.SmsAvailableAsPaidAddOn);
        Assert.True(result.WhatsAppAvailableAsPaidAddOn);
        Assert.True(result.InAppAvailableAsPaidAddOn);
        Assert.Equal(1, result.IncludedStorageGigabytesPerCommunity);
    }

    [Fact]
    public void Pro_and_enterprise_features_are_tiered()
    {
        var basic = _policy.Evaluate("basic");
        var pro = _policy.Evaluate("pro");
        var enterprise = _policy.Evaluate("enterprise");

        Assert.False(basic.FinanceAndArrears);
        Assert.True(pro.FinanceAndArrears);
        Assert.False(pro.HigherAutomationAndAi);
        Assert.True(enterprise.HigherAutomationAndAi);
        Assert.True(enterprise.PortfolioDashboard);
        Assert.True(enterprise.AdvancedRolesAuditAnalyticsAndApi);
    }

    [Fact]
    public void Rejects_unknown_package()
    {
        Assert.Throws<ArgumentException>(() => _policy.Evaluate("unknown"));
    }
}
