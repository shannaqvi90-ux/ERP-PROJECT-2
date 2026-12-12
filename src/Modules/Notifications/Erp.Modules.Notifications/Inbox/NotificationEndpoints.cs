using System.ComponentModel;
using Erp.Kernel.Http;
using Erp.Kernel.Security;
using Erp.Modules.Notifications.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Notifications.Inbox;

/// <summary>A row of the caller's notifications (its keys are the list's column keys: <c>notificationKind</c>, <c>isRead</c>).</summary>
public sealed record NotificationRow(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string BodyEn,
    string BodyAr,
    string NotificationKind,
    [property: Description("An address inside the product the notification opens, or null.")] string? Link,
    string? RecordType,
    Guid? RecordId,
    bool IsRead,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt,
    uint Version);

/// <summary>A page of the caller's own notifications: how many match, and how many of all are unread.</summary>
public sealed record NotificationPage(IReadOnlyList<NotificationRow> Items, int Total, int Unread);

/// <summary>How many of the caller's notifications are unread (the bell's number; capped at 99 for display by the screen).</summary>
public sealed record UnreadCount(int Count);

/// <summary>Mark these of the caller's own notifications as read.</summary>
public sealed record MarkReadRequest(IReadOnlyList<Guid>? Ids);

/// <summary>How many notifications a "mark as read" changed.</summary>
public sealed record MarkedRead(int Count);

internal static class NotificationEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/inbox", List)
            .WithName("notifications.inbox.list")
            .WithSummary("The caller's own notifications, newest first, a page at a time (take at most 200, skip), only the unread ones with unread=true, narrowed by a word of search. Nobody else's are ever listed.")
            .ProducesValidationProblem()
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapGet("/inbox/unread-count", Unread)
            .WithName("notifications.inbox.unreadCount")
            .WithSummary("How many of the caller's notifications are unread.")
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapPost("/inbox/mark-read", MarkRead)
            .WithName("notifications.inbox.markRead")
            .WithSummary("Mark some of the caller's own notifications as read, by id (at most 200; again is no error). An id that is not the caller's own, or does not exist, marks nothing and is not told apart.")
            .ProducesValidationProblem()
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapPost("/inbox/read-all", MarkAllRead)
            .WithName("notifications.inbox.markAllRead")
            .WithSummary("Mark every unread notification of the caller as read.")
            .RequirePermission(NotificationsPermissions.InboxRead);
    }

    private static async Task<Results<Ok<NotificationPage>, ProblemHttpResult>> List(
        int? take, int? skip, [Description("True: only the notifications not yet read.")] bool? unread, string? search, NotificationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http);
        validator.Must(take is null or (>= 1 and <= 200), "take", "notificationsTake");
        validator.Must(skip is null or (>= 0 and <= 100_000), "skip", "notificationsSkip");
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        // Only the caller's own rows ever leave the query: nobody lists another person's notifications.
        var me = user.UserId;
        var own = db.Notifications.AsNoTracking().Where(n => n.UserId == me);
        var query = own;
        if (unread == true)
        {
            query = query.Where(n => n.ReadAt == null);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(n => EF.Functions.ILike(n.TitleEn, pattern, "\\") || EF.Functions.ILike(n.TitleAr, pattern, "\\") || EF.Functions.ILike(n.BodyEn, pattern, "\\") || EF.Functions.ILike(n.BodyAr, pattern, "\\"));
        }
        var total = await query.CountAsync(cancellationToken);
        var unreadCount = await own.CountAsync(n => n.ReadAt == null, cancellationToken);
        var rows = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Skip(skip ?? 0).Take(take ?? 50).ToListAsync(cancellationToken);
        return TypedResults.Ok(new NotificationPage([.. rows.Select(ToRow)], total, unreadCount));
    }

    internal static NotificationRow ToRow(Notification n) =>
        new(n.Id, n.TitleEn, n.TitleAr, n.BodyEn, n.BodyAr, n.Kind, n.Link, n.RecordType, n.RecordId, n.ReadAt is not null, n.CreatedAt, n.ReadAt, n.Version);

    private static async Task<Ok<UnreadCount>> Unread(NotificationsDbContext db, ICurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        return TypedResults.Ok(new UnreadCount(await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == me && n.ReadAt == null, cancellationToken)));
    }

    private static async Task<Results<Ok<MarkedRead>, ProblemHttpResult>> MarkRead(MarkReadRequest request, NotificationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http);
        validator.Must(request.Ids is not null, "ids", "required");
        validator.Must(request.Ids is null || request.Ids.Count <= 200, "ids", "notificationsTooMany");
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var me = user.UserId;
        var ids = request.Ids!.Distinct().ToList();
        var mine = await db.Notifications.Where(n => ids.Contains(n.Id) && n.UserId == me && n.ReadAt == null).ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var read = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
        foreach (var n in mine)
        {
            n.ReadAt = read;
        }
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new MarkedRead(mine.Count));
    }

    private static async Task<Ok<MarkedRead>> MarkAllRead(NotificationsDbContext db, ICurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        var now = DateTimeOffset.UtcNow;
        var read = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
        // Through the change tracker, so every row is stamped and audited like any other change (at most the newest few thousand: a person
        // with more unread than that presses the button again).
        var unread = await db.Notifications.Where(n => n.UserId == me && n.ReadAt == null).OrderByDescending(n => n.CreatedAt).Take(5000).ToListAsync(cancellationToken);
        foreach (var n in unread)
        {
            n.ReadAt = read;
        }
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new MarkedRead(unread.Count));
    }
}
