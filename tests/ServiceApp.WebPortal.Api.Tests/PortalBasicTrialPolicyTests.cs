using ServiceApp.WebPortal.Api.Billing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalBasicTrialPolicyTests
{
    [Fact]
    public void Trial_starts_at_tenant_creation_and_expires_after_exactly_30_days()
    {
        var created = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.FromHours(1));

        var trial = PortalBasicTrialPolicy.Evaluate(created, created.AddDays(10));

        Assert.Equal(created.ToUniversalTime(), trial.StartedAt);
        Assert.Equal(created.ToUniversalTime().AddDays(30), trial.EndsAt);
        Assert.True(trial.IsActive);
        Assert.Equal(20, trial.RemainingWholeDays);
    }

    [Fact]
    public void First_login_does_not_restart_or_extend_trial()
    {
        var created = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var firstLogin = created.AddDays(29);

        var trial = PortalBasicTrialPolicy.Evaluate(created, firstLogin);

        Assert.Equal(created.AddDays(30), trial.EndsAt);
        Assert.Equal(1, trial.RemainingWholeDays);
    }

    [Fact]
    public void Trial_is_expired_at_the_exact_end_instant()
    {
        var created = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        var trial = PortalBasicTrialPolicy.Evaluate(created, created.AddDays(30));

        Assert.False(trial.IsActive);
        Assert.Equal(0, trial.RemainingWholeDays);
    }

    [Fact]
    public void Rejects_missing_or_future_tenant_creation_timestamp()
    {
        Assert.Throws<ArgumentException>(() =>
            PortalBasicTrialPolicy.Evaluate(default, DateTimeOffset.UtcNow));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PortalBasicTrialPolicy.Evaluate(DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Trial_end_is_deterministic_and_immutable_from_tenant_creation()
    {
        var created = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-3));

        Assert.Equal(created.ToUniversalTime().AddDays(30),
            PortalBasicTrialPolicy.GetImmutableTrialEnd(created));
    }
}
