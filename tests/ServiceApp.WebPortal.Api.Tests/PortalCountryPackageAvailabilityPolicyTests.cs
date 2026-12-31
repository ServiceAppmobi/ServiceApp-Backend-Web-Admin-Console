using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalCountryPackageAvailabilityPolicyTests
{
    [Theory]
    [InlineData("basic", "new_basic2")]
    [InlineData("pro", "new_profesional2")]
    [InlineData("enterprise", "new_enterprise2")]
    public void Maps_package_to_the_existing_crm_country_field(string package, string field)
    {
        Assert.Equal(field, PortalCountryPackageAvailabilityPolicy.CrmFieldFor(package));
    }

    [Theory]
    [InlineData("Yes", true)]
    [InlineData("Tak", true)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("No", false)]
    [InlineData("Nie", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("unknown", false)]
    public void CRM_country_availability_fails_closed(string? value, bool expected)
    {
        Assert.Equal(expected, PortalCountryPackageAvailabilityPolicy.IsEnabledByCrm(value));
    }
}
