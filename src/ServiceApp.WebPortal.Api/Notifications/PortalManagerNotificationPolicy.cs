namespace ServiceApp.WebPortal.Api.Notifications;

public enum PortalManagerEventType
{
    NewRequest,
    NewReminder,
    DocumentDeadline,
    NewMessage,
    NewBooking,
    ApprovalRequired,
    TaskAssigned,
    TaskOverdue,
    SystemUpdate
}

public enum PortalManagerNotificationPriority
{
    Normal,
    Important,
    Urgent
}

public sealed record PortalManagerNotification(
    Guid Id,
    PortalManagerEventType EventType,
    string Title,
    string Summary,
    DateTimeOffset OccurredAt,
    PortalManagerNotificationPriority Priority,
    string? ActionUrl,
    bool IsRead);

public sealed record PortalManagerTodoItem(
    Guid Id,
    string Title,
    string Description,
    DateTimeOffset? DueAt,
    string Status,
    string SourceType,
    string SourceId,
    PortalManagerNotificationPriority Priority);

public static class PortalManagerNotificationPolicy
{
    public static bool IsVisibleSinceLastLogin(
        DateTimeOffset occurredAt,
        DateTimeOffset? previousLoginAt) =>
        previousLoginAt is null || occurredAt > previousLoginAt.Value;

    public static IReadOnlyList<PortalManagerNotification> GetVisibleSinceLastLogin(
        IEnumerable<PortalManagerNotification> notifications,
        DateTimeOffset? previousLoginAt) =>
        notifications
            .Where(item => IsVisibleSinceLastLogin(item.OccurredAt, previousLoginAt))
            .OrderByDescending(item => item.OccurredAt)
            .ToArray();

    public static bool IsOpenTodo(string status) =>
        status is "open" or "in_progress" or "blocked";

    public static bool IsOverdue(DateTimeOffset? dueAt, DateTimeOffset now, string status) =>
        dueAt is not null && dueAt.Value < now && IsOpenTodo(status);

    public static IReadOnlyList<PortalManagerTodoItem> GetActionableItems(
        IEnumerable<PortalManagerTodoItem> items,
        DateTimeOffset now) =>
        items
            .Where(item => IsOpenTodo(item.Status))
            .OrderByDescending(item => IsOverdue(item.DueAt, now, item.Status))
            .ThenBy(item => item.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(item => item.Priority)
            .ToArray();
}
