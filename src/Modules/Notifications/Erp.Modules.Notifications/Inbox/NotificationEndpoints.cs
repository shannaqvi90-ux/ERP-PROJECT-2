using System.ComponentModel;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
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

/// <summary>How many of the caller's notifications are unread (the bell's number; capped at 99 for display by the screen).</summary>
public sealed record UnreadCount(int Count);

/// <summary>How many notifications a "mark all as read" changed.</summary>
public sealed record MarkedRead(int Count);

internal static class NotificationEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/inbox", List)
            .WithName("notifications.inbox.list")
            .WithSummary("The caller's own notifications, a page at a time: word search on the text, filters (isRead eq false), sort, paging and grouping (the list query contract); newest first by default. Nobody else's are ever listed.")
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapGet("/inbox/unread-count", Unread)
            .WithName("notifications.inbox.unreadCount")
            .WithSummary("How many of the caller's notifications are unread.")
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapPost("/inbox/{id:guid}/read", MarkRead)
            .WithName("notifications.inbox.markRead")
            .WithSummary("Mark one of the caller's notifications as read (again is no error). Another person's is answered as not found.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(NotificationsPermissions.InboxRead);

        group.MapPost("/inbox/read-all", MarkAllRead)
            .WithName("notifications.inbox.markAllRead")
            .WithSummary("Mark every unread notification of the caller as read.")
            .RequirePermission(NotificationsPermissions.InboxRead);
    }

    private static async Task<Results<Ok<ListPage<NotificationRow>>, ProblemHttpResult>> List(
        NotificationsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    /// <summary>One page of the caller's notifications exactly as the endpoint serves it (reports print it too).</summary>
    internal static async Task<ListResult<NotificationRow>> PageAsync(NotificationsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var me = http.RequestServices.GetService(typeof(ICurrentUser)) is ICurrentUser user ? user.UserId : Guid.Empty;
        var result = await catalog.ListBinding<Notification>(NotificationsList.Key).QueryAsync(db.Notifications.AsNoTracking().Where(n => n.UserId == me), request, http, cancellationToken);
        return result.Problem is not null ? result.Map(_ => (NotificationRow)null!) : result.Map(ToRow);
    }

    internal static NotificationRow ToRow(Notification n) =>
        new(n.Id, n.TitleEn, n.TitleAr, n.BodyEn, n.BodyAr, n.Kind, n.Link, n.RecordType, n.RecordId, n.ReadAt is not null, n.CreatedAt, n.ReadAt, n.Version);

    private static async Task<Ok<UnreadCount>> Unread(NotificationsDbContext db, ICurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        return TypedResults.Ok(new UnreadCount(await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == me && n.ReadAt == null, cancellationToken)));
    }

    private static async Task<Results<Ok<NotificationRow>, ProblemHttpResult>> MarkRead(Guid id, NotificationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        var notification = await db.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.UserId == me, cancellationToken);
        if (notification is null)
        {
            return Problems.NotFound(http);
        }
        if (notification.ReadAt is null)
        {
            var now = DateTimeOffset.UtcNow;
            // To the microsecond, as the database keeps it, so the answer is the same on every call.
            notification.ReadAt = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
            db.Entry(notification).Property(n => n.UpdatedAt).IsModified = true;
            await db.SaveChangesAsync(cancellationToken);
        }
        return TypedResults.Ok(ToRow(notification));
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
