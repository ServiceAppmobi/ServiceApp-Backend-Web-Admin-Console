namespace ServiceApp.WebPortal.Api.Reservations;

public static class ReservationLifecycleRules
{
    public static bool IsSupportedAction(string? action) =>
        action is "approve" or "reject" or "cancel" or "complete";

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedTransitions =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["approve"] = new HashSet<string>(["requested"], StringComparer.Ordinal),
            ["reject"] = new HashSet<string>(["requested"], StringComparer.Ordinal),
            ["cancel"] = new HashSet<string>(["requested", "confirmed"], StringComparer.Ordinal),
            ["complete"] = new HashSet<string>(["confirmed"], StringComparer.Ordinal)
        };

    public static bool TryGetNextStatus(
        string? currentStatus,
        string? action,
        out string nextStatus)
    {
        nextStatus = string.Empty;
        if (string.IsNullOrWhiteSpace(currentStatus) ||
            string.IsNullOrWhiteSpace(action) ||
            !AllowedTransitions.TryGetValue(action, out var allowed) ||
            !allowed.Contains(currentStatus))
            return false;

        nextStatus = action switch
        {
            "approve" => "confirmed",
            "reject" => "rejected",
            "cancel" => "cancelled",
            "complete" => "completed",
            _ => string.Empty
        };
        return nextStatus.Length > 0;
    }
}
