using ServiceApp.WebPortal.Api.Notifications;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class PortalManagerNotificationPolicyTests
{
    [Fact]
    public void IncludesOnlyEventsAfterPreviousLogin()
    {
        var previousLogin = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);
        var notifications = new[]
        {
            Notification(previousLogin.AddMinutes(-1)),
            Notification(previousLogin),
            Notification(previousLogin.AddMinutes(1))
        };

        var visible = PortalManagerNotificationPolicy.GetVisibleSinceLastLogin(
            notifications, previousLogin);

        var item = Assert.Single(visible);
        Assert.Equal(previousLogin.AddMinutes(1), item.OccurredAt);
    }

    [Fact]
    public void FirstLoginCanShowAllAvailableEvents()
    {
        var visible = PortalManagerNotificationPolicy.GetVisibleSinceLastLogin(
            [Notification(DateTimeOffset.UtcNow)], null);

        Assert.Single(visible);
    }

    [Fact]
    public void TodoContainsOpenInProgressAndBlockedItemsOnly()
    {
        var now = DateTimeOffset.UtcNow;
        var items = new[]
        {
            Todo("open", now.AddDays(1)),
            Todo("in_progress", null),
            Todo("blocked", now.AddDays(-1)),
            Todo("done", now.AddDays(-2)),
            Todo("cancelled", now.AddDays(-3))
        };

        var actionable = PortalManagerNotificationPolicy.GetActionableItems(items, now);

        Assert.Equal(3, actionable.Count);
        Assert.Equal("blocked", actionable[0].Status);
    }

    [Fact]
    public void MarksPastDueOpenItemsAsOverdue()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(PortalManagerNotificationPolicy.IsOverdue(now.AddSeconds(-1), now, "open"));
        Assert.False(PortalManagerNotificationPolicy.IsOverdue(now.AddDays(-1), now, "done"));
        Assert.False(PortalManagerNotificationPolicy.IsOverdue(now.AddDays(1), now, "open"));
    }

    private static PortalManagerNotification Notification(DateTimeOffset at) =>
        new(Guid.NewGuid(), PortalManagerEventType.NewRequest, "Nowe zgłoszenie", "Test",
            at, PortalManagerNotificationPriority.Normal, null, false);

    private static PortalManagerTodoItem Todo(string status, DateTimeOffset? dueAt) =>
        new(Guid.NewGuid(), "Zadanie", "Test", dueAt, status, "case", Guid.NewGuid().ToString(),
            PortalManagerNotificationPriority.Normal);
}
