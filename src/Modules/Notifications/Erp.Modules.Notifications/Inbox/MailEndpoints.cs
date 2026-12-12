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

/// <summary>A row of the sent e-mail list (its keys are the list's column keys: <c>mailSubject</c>, <c>mailTo</c>, <c>deliveryState</c>, <c>mailKind</c>, <c>sentAt</c>).</summary>
public sealed record MailRow(Guid Id, string MailSubject, string MailTo, string DeliveryState, string MailKind, string Language, string Transport, DateTimeOffset SentAt, uint Version);

/// <summary>One e-mail with its text.</summary>
public sealed record MailDto(Guid Id, string Subject, string Body, string ToAddress, string Language, string Kind, string Status, string Transport, string? ErrorText, DateTimeOffset SentAt,
    [property: Description("True while the message only sits in the local mail catcher: nothing left the machine.")] bool Caught);

internal static class MailEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/mail", List)
            .WithName("notifications.mail.list")
            .WithSummary("The e-mail the workspace sent, a page at a time (the list query contract); newest first. The local mail catcher keeps them here.")
            .RequirePermission(NotificationsPermissions.MailInspect);

        group.MapGet("/mail/{id:guid}", Get)
            .WithName("notifications.mail.get")
            .WithSummary("One e-mail with its text.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(NotificationsPermissions.MailInspect);
    }

    private static async Task<Results<Ok<ListPage<MailRow>>, ProblemHttpResult>> List(
        NotificationsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<MailRow>> PageAsync(NotificationsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<Mail>(MailList.Key).QueryAsync(db.Mails.AsNoTracking(), request, http, cancellationToken);
        return result.Problem is not null ? result.Map(_ => (MailRow)null!)
            : result.Map(m => new MailRow(m.Id, m.Subject, m.ToAddress, m.Status, m.Kind, m.Language, m.Transport, m.CreatedAt, m.Version));
    }

    private static async Task<Results<Ok<MailDto>, ProblemHttpResult>> Get(Guid id, NotificationsDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var m = await db.Mails.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return m is null ? Problems.NotFound(http)
            : TypedResults.Ok(new MailDto(m.Id, m.Subject, m.Body, m.ToAddress, m.Language, m.Kind, m.Status, m.Transport, m.ErrorText, m.CreatedAt, m.Status == MailStatus.Caught));
    }
}
