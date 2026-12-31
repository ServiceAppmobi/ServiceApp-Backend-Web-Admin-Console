using Microsoft.Extensions.Configuration;
using ServiceApp.WebPortal.Api.Reservations;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalReservationOutboxStoreValidationTests
{
    private static PortalReservationOutboxStore CreateStore() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>()).Build());

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task ClaimBatchRejectsInvalidBatchSizeBeforeOpeningDatabase(int batchSize)
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ClaimBatchAsync(Guid.NewGuid(), batchSize, CancellationToken.None));
    }

    [Fact]
    public async Task ClaimBatchRejectsEmptyTenantBeforeOpeningDatabase()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ClaimBatchAsync(Guid.Empty, 10, CancellationToken.None));
    }

    [Fact]
    public async Task MarkSentRejectsEmptyIdentifiersBeforeOpeningDatabase()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.MarkSentAsync(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.MarkSentAsync(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.MarkSentAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("provider error")]
    [InlineData("provider/error")]
    [InlineData("provider.error")]
    [InlineData("provider:error")]
    public async Task ScheduleRetryRejectsUnsafeErrorCodesBeforeOpeningDatabase(string errorCode)
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ScheduleRetryAsync(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), errorCode, CancellationToken.None));
    }

    [Fact]
    public async Task ScheduleRetryRejectsOversizedErrorCodeBeforeOpeningDatabase()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ScheduleRetryAsync(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                new string('a', 121), CancellationToken.None));
    }

    [Fact]
    public async Task ScheduleRetryRejectsEmptyIdentifiersBeforeOpeningDatabase()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ScheduleRetryAsync(
                Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), "provider_rejected", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ScheduleRetryAsync(
                Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), "provider_rejected", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ScheduleRetryAsync(
                Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, "provider_rejected", CancellationToken.None));
    }
}
