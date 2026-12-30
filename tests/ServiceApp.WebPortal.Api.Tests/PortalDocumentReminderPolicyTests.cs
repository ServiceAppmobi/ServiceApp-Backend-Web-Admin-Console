using ServiceApp.WebPortal.Api.Documents;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalDocumentReminderPolicyTests
{
    [Fact]
    public void Basic_UsesEmailOnly()
    {
        Assert.Equal(
            new[] { PortalDocumentReminderChannel.Email },
            PortalDocumentReminderPolicy.GetChannels(PortalSubscriptionPlan.Basic));
        Assert.False(PortalDocumentReminderPolicy.AllowsBulkReminders(PortalSubscriptionPlan.Basic));
    }

    [Theory]
    [InlineData(PortalSubscriptionPlan.Pro)]
    [InlineData(PortalSubscriptionPlan.Enterprise)]
    public void PaidPlans_AllowSmsAndBulkReminders(PortalSubscriptionPlan plan)
    {
        Assert.Equal(
            new[] { PortalDocumentReminderChannel.Email, PortalDocumentReminderChannel.Sms },
            PortalDocumentReminderPolicy.GetChannels(plan));
        Assert.True(PortalDocumentReminderPolicy.AllowsBulkReminders(plan));
    }

    [Fact]
    public void ReturnsOnlyOccurrencesDueOnProcessingDate()
    {
        var documentId = Guid.NewGuid();
        var expiry = new DateOnly(2027, 6, 30);

        var occurrences = PortalDocumentReminderPolicy.GetOccurrencesForDate(
            documentId, expiry, new DateOnly(2027, 5, 31));

        var occurrence = Assert.Single(occurrences);
        Assert.Equal(30, occurrence.DaysBeforeExpiry);
        Assert.Equal(documentId, occurrence.DocumentId);
    }

    [Fact]
    public void IncludesExpiryDayAsZeroOffset()
    {
        var expiry = new DateOnly(2027, 6, 30);

        var occurrence = Assert.Single(PortalDocumentReminderPolicy.GetOccurrencesForDate(
            Guid.NewGuid(), expiry, expiry));

        Assert.Equal(0, occurrence.DaysBeforeExpiry);
    }

    [Fact]
    public void DoesNotScheduleForDatesThatAreNotConfiguredOffsets()
    {
        var occurrences = PortalDocumentReminderPolicy.GetOccurrencesForDate(
            Guid.NewGuid(),
            new DateOnly(2027, 6, 30),
            new DateOnly(2027, 6, 20));

        Assert.Empty(occurrences);
    }

    [Fact]
    public void RejectsNegativeReminderOffsets()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PortalDocumentReminderPolicy.GetOccurrencesForDate(
                Guid.NewGuid(),
                new DateOnly(2027, 6, 30),
                new DateOnly(2027, 6, 29),
                [-1]));
    }

    [Theory]
    [InlineData("contract", true)]
    [InlineData("avcb", true)]
    [InlineData("clcb", true)]
    [InlineData("lgpd", true)]
    [InlineData("rodo", true)]
    [InlineData("license", true)]
    [InlineData("unknown", false)]
    public void ValidatesDocumentCategories(string category, bool expected) =>
        Assert.Equal(expected, PortalDocumentReminderPolicy.IsSupportedCategory(category));
}
