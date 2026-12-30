namespace ServiceApp.WebPortal.Api.Documents;

public enum PortalSubscriptionPlan
{
    Basic,
    Pro,
    Enterprise
}

public enum PortalDocumentReminderChannel
{
    Email,
    Sms
}

public sealed record PortalDocumentReminderOccurrence(
    Guid DocumentId,
    DateOnly ExpiryDate,
    int DaysBeforeExpiry,
    DateOnly ScheduledDate);

public static class PortalDocumentReminderPolicy
{
    public static readonly int[] DefaultReminderOffsets = [90, 60, 30, 7, 1, 0];

    public static IReadOnlyList<PortalDocumentReminderChannel> GetChannels(PortalSubscriptionPlan plan) =>
        plan switch
        {
            PortalSubscriptionPlan.Basic => [PortalDocumentReminderChannel.Email],
            PortalSubscriptionPlan.Pro or PortalSubscriptionPlan.Enterprise =>
                [PortalDocumentReminderChannel.Email, PortalDocumentReminderChannel.Sms],
            _ => throw new ArgumentOutOfRangeException(nameof(plan))
        };

    public static bool AllowsBulkReminders(PortalSubscriptionPlan plan) =>
        plan is PortalSubscriptionPlan.Pro or PortalSubscriptionPlan.Enterprise;

    public static IReadOnlyList<PortalDocumentReminderOccurrence> GetOccurrencesForDate(
        Guid documentId,
        DateOnly expiryDate,
        DateOnly processingDate,
        IEnumerable<int>? offsets = null)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("A document ID is required.", nameof(documentId));

        var configuredOffsets = (offsets ?? DefaultReminderOffsets).ToArray();
        if (configuredOffsets.Any(offset => offset < 0))
            throw new ArgumentOutOfRangeException(nameof(offsets), "Reminder offsets cannot be negative.");

        return configuredOffsets
            .Distinct()
            .Where(offset => expiryDate.AddDays(-offset) == processingDate)
            .OrderByDescending(offset => offset)
            .Select(offset => new PortalDocumentReminderOccurrence(
                documentId, expiryDate, offset, processingDate))
            .ToArray();
    }

    public static bool IsSupportedCategory(string? category) =>
        category is "contract" or "avcb" or "clcb" or "lgpd" or "rodo" or "license" or "other";
}
