namespace ServiceApp.WebPortal.Api.Billing;

public enum PortalTrialAccessMode
{
    Full,
    BillingOnly
}

public enum PortalTrialReminder
{
    None,
    SevenDays,
    OneDay,
    Expired
}

public sealed record PortalTrialDecision(
    DateTimeOffset TrialStartedAt,
    DateTimeOffset TrialEndsAt,
    int RemainingWholeDays,
    PortalTrialReminder Reminder,
    PortalTrialAccessMode AccessMode,
    bool CanStartTrialWithoutPaymentMethod,
    bool MustOfferCardPayment);

/// <summary>
/// Pure policy for the Basic 30-day trial. The trial is anchored to the
/// server-verified CRM community creation timestamp, never first login.
/// An active paid subscription restores full access; otherwise an expired
/// trial restricts the tenant to billing/payment routes only.
/// </summary>
public static class PortalTrialPolicy
{
    public const int TrialDurationDays = 30;
    public const int FirstReminderDays = 7;
    public const int FinalReminderDays = 1;

    public static PortalTrialDecision Evaluate(
        DateTimeOffset now,
        DateTimeOffset crmCommunityCreatedAt,
        string? billingStatus)
    {
        var startedAt = crmCommunityCreatedAt.ToUniversalTime();
        var endsAt = startedAt.AddDays(TrialDurationDays);
        var status = billingStatus?.Trim().ToLowerInvariant() ?? "trialing";

        if (status is "active")
        {
            return new PortalTrialDecision(
                startedAt, endsAt, 0, PortalTrialReminder.None,
                PortalTrialAccessMode.Full, true, false);
        }

        if (status is "cancelled" or "canceled" or "suspended" or "unpaid" or "incomplete_expired")
        {
            return new PortalTrialDecision(
                startedAt, endsAt, 0, PortalTrialReminder.Expired,
                PortalTrialAccessMode.BillingOnly, true, true);
        }

        var remaining = endsAt - now.ToUniversalTime();
        if (remaining <= TimeSpan.Zero)
        {
            return new PortalTrialDecision(
                startedAt, endsAt, 0, PortalTrialReminder.Expired,
                PortalTrialAccessMode.BillingOnly, true, true);
        }

        var wholeDays = (int)Math.Ceiling(remaining.TotalDays);
        var reminder = wholeDays <= FinalReminderDays
            ? PortalTrialReminder.OneDay
            : wholeDays <= FirstReminderDays
                ? PortalTrialReminder.SevenDays
                : PortalTrialReminder.None;

        return new PortalTrialDecision(
            startedAt, endsAt, wholeDays, reminder,
            PortalTrialAccessMode.Full, true, reminder != PortalTrialReminder.None);
    }
}
