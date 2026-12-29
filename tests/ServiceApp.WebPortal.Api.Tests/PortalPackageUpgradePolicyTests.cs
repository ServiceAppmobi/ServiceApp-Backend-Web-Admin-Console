using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalPackageUpgradePolicyTests
{
    private readonly PortalPackageUpgradePolicy _policy = new();

    [Theory]
    [InlineData("basic", "pro")]
    [InlineData("basic", "enterprise")]
    [InlineData("pro", "enterprise")]
    public void Allows_only_the_requested_upgrade_paths(string current, string target)
    {
        Assert.True(_policy.CanUpgrade(current, target));
    }

    [Theory]
    [InlineData("pro", "basic")]
    [InlineData("enterprise", "basic")]
    [InlineData("enterprise", "pro")]
    [InlineData("basic", "basic")]
    [InlineData("pro", "pro")]
    [InlineData("enterprise", "enterprise")]
    public void Rejects_downgrades_and_same_package_selection(string current, string target)
    {
        Assert.False(_policy.CanUpgrade(current, target));
        Assert.Null(_policy.GetOption(current, target));
    }

    [Fact]
    public void Enterprise_is_available_to_basic_and_pro_communities()
    {
        Assert.Equal(
            new[] { "basic", "pro" },
            _policy.EligibleSourcePackages("enterprise"));
    }

    [Fact]
    public void Pro_is_available_only_to_basic_communities()
    {
        Assert.Equal(
            new[] { "basic" },
            _policy.EligibleSourcePackages("pro"));
    }

    [Theory]
    [InlineData("basic", "pro", "Sprawdź i przejdź na Pro")]
    [InlineData("basic", "enterprise", "Sprawdź i przejdź na Enterprise")]
    [InlineData("pro", "enterprise", "Sprawdź i przejdź na Enterprise")]
    public void Returns_the_expected_confirmation_action(
        string current, string target, string expectedLabel)
    {
        var option = _policy.GetOption(current, target);

        Assert.NotNull(option);
        Assert.Equal(expectedLabel, option.ButtonLabel);
        Assert.True(option.RequiresCommunitySelection);
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void Rejects_unknown_package_codes(string packageCode)
    {
        Assert.Throws<ArgumentException>(() => _policy.CanUpgrade(packageCode, "enterprise"));
    }
}
