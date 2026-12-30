# Manager notifications and To do dashboard

## User experience
The Portal should expose a notification bell/inbox and a Dashboard section named **To do**.

The notification inbox covers new activity since the manager's previous login, including new service/request cases, reminders, expiring-document deadlines, messages, bookings, approvals, assigned tasks, overdue tasks and relevant system updates. Events are ordered newest first, show their source and timestamp, and link to the relevant Portal record. Managers can mark items read or dismiss them; read/dismiss state is per manager, not shared across a community.

On login, the backend must atomically return the prior login cursor and advance the login timestamp. The UI can then show the delta since that prior login. Unread notifications remain available across sessions until read/dismissed; the prior-login delta must not erase unread state. First login behavior is to show all retained events available to that manager (subject to retention policy).

## To do board
The Dashboard section is named **To do** and shows all open, in-progress and blocked work assigned to the signed-in manager, including overdue and currently due/future tasks. It should include:
- overdue first, then due soon, then items without a due date;
- priority and due date;
- source category and direct link to the originating record;
- status and actions to open, start, block or complete an item;
- filters for all, overdue, due today, upcoming and completed.

A task can be created from a new request, reminder, document expiry, booking, approval, message requiring response or manually assigned follow-up. Closing a notification does not complete its To do item; these are separate concepts. Completed and cancelled items are hidden from the default active view but remain in history.

## Data and security
- Events and To do items are tenant- and manager-scoped.
- Manager identity and tenant membership are derived from authenticated server identity and Dynamics CRM membership; never trust browser-supplied tenant or manager IDs.
- The previous-login cursor is updated transactionally on successful authenticated login.
- Each source event must have a stable deduplication key. Reprocessing an event must not duplicate a notification or To do item.
- RLS is enabled and forced. Runtime roles must be non-owner and have no BYPASSRLS.
- Store only the minimum event summary needed in the inbox; link to the protected source record for full details.
- Notification receipt/read state is per manager. Do not mark an event read for every manager when one manager reads it.

## Integration requirement
Every Portal module that creates a relevant record must publish a domain event through a transactional outbox: cases/requests, document reminders, bookings, messages, approvals and assigned tasks. A reconciler/backfill must discover missed source changes where feasible. Events should only be visible to managers who are authorized for the relevant community/portfolio.

## Implementation boundary
This increment adds the policy and schema foundation. It does not claim the notification bell, live event ingestion, login cursor endpoint, To do UI, or task synchronization is already active. The current backend shell does not yet have production Portal authentication/membership, PostgreSQL runtime repository, or frontend source tree available as editable files. These integrations and end-to-end tests are required before production activation.
