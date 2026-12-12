using Erp.Kernel.Localization;
using Erp.Kernel.Seeding;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Notifications.Seeding;

/// <summary>
/// Gives the demo and gate workspaces one welcome notification per user, so the bell and the list are not empty on a
/// fresh install (tenant B of the gate carries its canary in it). A new customer workspace (provisioning) gets none.
/// Idempotent: a user who already has one gets no second.
/// </summary>
internal sealed class NotificationsSeeder(NotificationsDbContext db, Delivery.NotificationKinds kinds, StringCatalog strings, IUserDirectory users) : ITenantSeeder
{
    public int Order => 500;

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (context.Plan.Profile == SeedProfile.Provision || kinds.Find("notifications.welcome") is null)
        {
            return;
        }
        var page = await users.SearchAsync(null, 0, 200, cancellationToken);
        var have = (await db.Notifications.AsNoTracking().Where(n => n.Kind == "notifications.welcome").Select(n => n.UserId).ToListAsync(cancellationToken)).ToHashSet();
        foreach (var user in page.Items.Where(u => !have.Contains(u.Id)))
        {
            db.Notifications.Add(new Notification
            {
                UserId = user.Id,
                Kind = "notifications.welcome",
                TitleEn = context.Mark(strings.Get("notification.welcome.title", Languages.English)),
                TitleAr = context.Mark(strings.Get("notification.welcome.title", Languages.Arabic)),
                BodyEn = context.Mark(strings.Get("notification.welcome.body", Languages.English)),
                BodyAr = context.Mark(strings.Get("notification.welcome.body", Languages.Arabic)),
                Link = "/notifications/inbox",
            });
        }
        // One choice: the first administrator has switched off the e-mail of "approval needed" (the bell still shows it).
        if (!await db.Preferences.AnyAsync(cancellationToken) && page.Items.OrderBy(u => u.Email, StringComparer.Ordinal).FirstOrDefault() is { } chooser && kinds.Find("approvals.requested") is not null)
        {
            db.Preferences.Add(new NotificationPreference { UserId = chooser.Id, Kind = "approvals.requested", InApp = true, Email = false });
        }
        // One e-mail in the local catcher, so the Sent e-mail screen is not empty (the invitation of the demo's first administrator).
        if (!await db.Mails.AnyAsync(cancellationToken))
        {
            var first = page.Items.OrderBy(u => u.Email, StringComparer.Ordinal).FirstOrDefault();
            if (first is not null)
            {
                db.Mails.Add(new Mail
                {
                    RecipientUserId = first.Id,
                    ToAddress = first.Email,
                    Language = "en",
                    Subject = context.Mark(strings.Get("notification.welcome.title", Languages.English)),
                    Body = context.Mark(strings.Get("notification.welcome.body", Languages.English)),
                    Kind = "notifications.welcome",
                    Transport = "catcher",
                    Status = MailStatus.Caught,
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
