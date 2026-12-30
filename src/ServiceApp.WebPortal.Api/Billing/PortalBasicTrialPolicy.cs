namespace ServiceApp.WebPortal.Api.Billing;

public sealed record PortalBasicTrial(
    DateTimeOffset StartedAt,
    DateTimeOffset EndsAt,
    bool IsActive,
    int RemainingWholeDays);

/// <summary>
/// The Basic trial is anchored to the authoritative tenant creation timestamp,
/// not billing-profile creation, first login, first property activation or checkout.
/// This policy is deterministic and never extends or restarts an existing trial.
/// </summary>
public static class PortalBasicTrialPolicy
{
    public const int TrialLengthDays = 30;

    public static PortalBasicTrial Evaluate(
        DateTimeOffset tenantCreatedAt,
        DateTimeOffset now)
    {
        if (tenantCreatedAt == default)
            throw new ArgumentException("The authoritative tenant creation timestamp is required.", nameof(tenantCreatedAt));

        var createdUtc = tenantCreatedAt.ToUniversalTime();
        var nowUtc = now.ToUniversalTime();

        if (createdUtc > nowUtc.AddMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(tenantCreatedAt), "Tenant creation timestamp cannot be in the future.");

        var endsAt = createdUtc.AddDays(TrialLengthDays);
        var remaining = endsAt > nowUtc
            ? (int)Math.Ceiling((endsAt - nowUtc).TotalDays)
            : 0;

        return new PortalBasicTrial(
            createdUtc,
            endsAt,
            nowUtc < endsAt,
            remaining);
    }

    public static DateTimeOffset GetImmutableTrialEnd(DateTimeOffset tenantCreatedAt) =>
        tenantCreatedAt == default
            ? throw new ArgumentException("The authoritative tenant creation timestamp is required.", nameof(tenantCreatedAt))
            : tenantCreatedAt.ToUniversalTime().AddDays(TrialLengthDays);
}
