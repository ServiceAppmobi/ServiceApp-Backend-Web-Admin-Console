using ServiceApp.WebPortal.Api.Crm;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class CountryPackageAvailabilityTests
{
    [Theory]
    [InlineData("basic", true, false, false, true)]
    [InlineData("BASIC", true, false, false, true)]
    [InlineData("pro", false, true, false, true)]
    [InlineData("professional", false, true, false, true)]
    [InlineData("enterprise", false, false, true, true)]
    [InlineData("enterprise", true, true, false, false)]
    [InlineData("unknown", true, true, true, false)]
    [InlineData("", true, true, true, false)]
    [InlineData(null, true, true, true, false)]
    public void IsEnabled_maps_package_names_to_the_correct_country_flag(
        string? packageCode,
        bool basic,
        bool pro,
        bool enterprise,
        bool expected)
    {
        var availability = new CountryPackageAvailability("BR", "Brazil", basic, pro, enterprise);

        Assert.Equal(expected, availability.IsEnabled(packageCode));
    }
}
