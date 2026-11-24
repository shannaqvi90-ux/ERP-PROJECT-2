# p13 approvals: the notification service and the local mail catcher

Date: 2026-11-25. Piece: p13-approvals (round 1). Status: accepted.

## Decision

1. `INotifications.SendAsync(NotificationMessage)` is the one call. A message names the recipient, a registered
   kind, two server string keys (title and text), their arguments and an address inside the product. The service renders
   both languages, decides from the recipient's choices where it goes, and writes the rows through the caller's own unit
   of work, so a notification exists only if the work that caused it commits (a rejected approval that rolls back sends
   nothing).
2. **In the app**: `notifications.notifications` (both languages, a link, read time). The bell in the top bar shows the
   unread count (polled every minute while the page is on screen, and at once after anything that may change it) and opens
   with Alt+U or a click; arrows move, Enter opens one and marks it read, Escape closes. The Notifications screen is the
   shared list (search, filters, views, print and export as every list) with "mark all as read" (Alt+J).
3. **By e-mail** behind `IMailTransport`. The registered transport is the **local mail catcher**: nothing leaves the machine; each message is a
   row of `notifications.mails` (status `caught`) that the "Sent e-mail" screen lists and opens. It is the demo's and
   `./erp verify`'s mail service, so no extra container is needed. A real mail service is a paid service and a human gate
   (CLAUDE.md): the operator replaces the one registration, no module changes. A transport that throws leaves the
   message as `failed` and the work that caused it still commits.
4. **Choices**: `notifications.preferences` (user, kind, in app, e-mail); a kind with no row follows the kind's defaults.
   A **required** kind (invitation, password reset) cannot be switched off and goes by e-mail only (an invited person has not
   signed in, so it has no in-app form). Choices are per person and never readable by another person.
5. **Language**: the e-mail is written in the recipient's stored language; the bell shows the text in the language of the
   screen it is read on (both are stored).
6. **Permissions**: `notifications.inbox.read` (own notifications; every row is also filtered by the caller's id in the
   endpoint, since row-level security keys on the workspace only), `notifications.preferences.read|update`, and
   `notifications.mail.inspect`, named so it is not a `.read` permission: the read-only role is "every `.read`" and the
   catcher holds other people's set-up codes. The Staff role and the Read-only role get the own-notification permissions.
7. **Identity wiring**: an invitation (a user created without a password) and a reset (no password given) each send one required message
   carrying the one-time set-up code and its life in days. The code is a credential: only a person who may open the catcher
   reads it there, and an administrator who creates the user already sees it in the answer.

## Not done

- A real SMTP or API transport (paid service, human gate).
- Digest e-mails and quiet hours.
