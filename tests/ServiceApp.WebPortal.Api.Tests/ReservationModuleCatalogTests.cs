using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class ReservationModuleCatalogTests
{
    [Fact]
    public void Catalog_contains_pool_gym_and_all_eight_required_modules()
    {
        var expected = new[]
        {
            "pool", "gym", "ev_charger", "guest_parking", "spa_sauna",
            "courts_fields", "community_hall", "grill_garden", "coworking", "work_room"
        };

        Assert.Equal(expected.Length, ReservationModuleCatalog.All.Count);
        Assert.Equal(expected.Order(), ReservationModuleCatalog.All.Select(x => x.Key).Order());
    }

    [Theory]
    [InlineData("ev_charger", "EV Charger", true)]
    [InlineData("guest_parking", "Guest Parking", true)]
    [InlineData("spa_sauna", "Spa & Sauna", false)]
    [InlineData("courts_fields", "Courts & Fields", true)]
    [InlineData("community_hall", "Community Hall", false)]
    [InlineData("grill_garden", "Grill & Garden", false)]
    [InlineData("coworking", "Coworking", false)]
    [InlineData("work_room", "Work Room", false)]
    public void Each_additional_module_has_distinct_definition(
        string key,
        string displayName,
        bool exclusiveResource)
    {
        Assert.True(ReservationModuleCatalog.TryGet(key, out var definition));
        Assert.NotNull(definition);
        Assert.Equal(displayName, definition.DisplayName);
        Assert.Equal(exclusiveResource, definition.RequiresExclusiveResource);
        Assert.True(definition.SupportsOperatingHours);
        Assert.True(definition.SupportsAvailabilityBlocks);
        Assert.NotEmpty(definition.ModuleSpecificConstraints);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ev-charger")]
    [InlineData("EV_CHARGER")]
    [InlineData("unknown")]
    public void Unknown_or_malformed_module_key_fails_closed(string? key)
    {
        Assert.False(ReservationModuleCatalog.TryGet(key, out var definition));
        Assert.Null(definition);
    }

    [Fact]
    public void Pool_and_gym_remain_separate_first_class_modules()
    {
        Assert.True(ReservationModuleCatalog.TryGet("pool", out var pool));
        Assert.True(ReservationModuleCatalog.TryGet("gym", out var gym));
        Assert.NotNull(pool);
        Assert.NotNull(gym);
        Assert.NotEqual(pool.Key, gym.Key);
        Assert.NotEqual(pool.DisplayName, gym.DisplayName);
    }
}
