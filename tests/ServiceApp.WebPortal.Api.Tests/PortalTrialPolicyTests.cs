using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalTrialPolicyTests
{
    private static readonly DateTimeOffset CreatedAt =
        new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Starts_30_day_trial_from_community_creation_without_payment_method()
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddHours(2), CreatedAt, "trialing");

        Assert.Equal(CreatedAt, decision.TrialStartedAt);
        Assert.Equal(CreatedAt.AddDays(30), decision.TrialEndsAt);
        Assert.Equal(30, decision.RemainingWholeDays);
        Assert.Equal(PortalTrialAccessMode.Full, decision.AccessMode);
        Assert.True(decision.CanStartTrialWithoutPaymentMethod);
        Assert.False(decision.MustOfferCardPayment);
    }

    [Fact]
    public void Shows_first_warning_within_seven_days_before_expiry()
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(23), CreatedAt, "trialing");

        Assert.Equal(7, decision.RemainingWholeDays);
        Assert.Equal(PortalTrialReminder.SevenDays, decision.Reminder);
        Assert.True(decision.MustOfferCardPayment);
        Assert.Equal(PortalTrialAccessMode.Full, decision.AccessMode);
    }

    [Fact]
    public void Shows_final_warning_on_last_day()
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(29).AddHours(12), CreatedAt, "trialing");

        Assert.Equal(1, decision.RemainingWholeDays);
        Assert.Equal(PortalTrialReminder.OneDay, decision.Reminder);
        Assert.True(decision.MustOfferCardPayment);
    }

    [Fact]
    public void Suspends_paid_features_after_trial_expires_without_active_subscription()
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(30).AddSeconds(1), CreatedAt, "trialing");

        Assert.Equal(PortalTrialReminder.Expired, decision.Reminder);
        Assert.Equal(PortalTrialAccessMode.BillingOnly, decision.AccessMode);
        Assert.True(decision.MustOfferCardPayment);
    }

    [Fact]
    public void Active_paid_subscription_restores_full_access()
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(45), CreatedAt, "active");

        Assert.Equal(PortalTrialAccessMode.Full, decision.AccessMode);
        Assert.Equal(PortalTrialReminder.None, decision.Reminder);
        Assert.False(decision.MustOfferCardPayment);
    }

    [Theory]
    [InlineData("past_due")]
    [InlineData("pending")]
    [InlineData("trialing")]
    [InlineData("canceled")]
    public void Non_active_billing_status_does_not_override_trial_before_expiry(string status)
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(29), CreatedAt, status);

        Assert.Equal(PortalTrialAccessMode.Full, decision.AccessMode);
    }

    [Theory]
    [InlineData("past_due")]
    [InlineData("pending")]
    [InlineData("trialing")]
    [InlineData("canceled")]
    public void Non_active_billing_status_is_suspended_after_trial_expiry(string status)
    {
        var decision = PortalTrialPolicy.Evaluate(
            CreatedAt.AddDays(31), CreatedAt, status);

        Assert.Equal(PortalTrialAccessMode.BillingOnly, decision.AccessMode);
    }
}
