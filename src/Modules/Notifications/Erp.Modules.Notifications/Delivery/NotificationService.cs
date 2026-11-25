using System.Collections.Frozen;
using Erp.Kernel.Localization;
using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Notifications.Delivery;

/// <summary>The registered kinds of notification. Refuses two registrations of one key at start-up.</summary>
public sealed class NotificationKinds
{
    private readonly FrozenDictionary<string, NotificationKind> _byKey;

    public NotificationKinds(IEnumerable<NotificationKindRegistration> registrations)
    {
        var list = registrations.Select(r => r.Kind).ToList();
        var duplicates = list.GroupBy(k => k.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException($"Notification kinds registered twice: {string.Join(", ", duplicates)}");
        }
        _byKey = list.ToFrozenDictionary(k => k.Key, StringComparer.Ordinal);
        All = [.. list.OrderBy(k => k.Key, StringComparer.Ordinal)];
    }

    public IReadOnlyList<NotificationKind> All { get; }

    public NotificationKind? Find(string key) => _byKey.GetValueOrDefault(key);
}

/// <summary>
/// <see cref="INotifications"/>: decides from the person's choices where a message goes, renders it in
/// the recipient's language and writes the in-app row and the mail row through the caller's own unit of work.
/// </summary>
internal sealed class NotificationService(NotificationsDbContext db, NotificationKinds kinds, StringCatalog strings, IUserDirectory users, IMailTransport transport) : INotifications
{
    public async Task<NotificationOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var kind = kinds.Find(message.Kind) ?? throw new InvalidOperationException($"'{message.Kind}' is not a registered kind of notification.");
        if (message.Link is { } link && !link.StartsWith('/'))
        {
            throw new ArgumentException("A notification's link is an address inside the product (it starts with /).", nameof(message));
        }
        var recipient = (await users.GetAsync([message.RecipientUserId], cancellationToken)).GetValueOrDefault(message.RecipientUserId);
        if (recipient is null)
        {
            // A user of another workspace or one that no longer exists receives nothing (and learns nothing).
            return new NotificationOutcome(false, false);
        }
        var choice = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == message.RecipientUserId && p.Kind == message.Kind, cancellationToken);
        var inApp = kind.InApp && (kind.Required || (choice?.InApp ?? kind.DefaultInApp));
        var email = kind.Required || (choice?.Email ?? kind.DefaultEmail);
        var args = message.Args?.ToArray() ?? [];
        if (inApp)
        {
            db.Notifications.Add(new Notification
            {
                UserId = message.RecipientUserId,
                Kind = kind.Key,
                TitleEn = Cut(strings.Get(message.TitleKey, Languages.English, args), NotificationsDbContext.TitleLength),
                TitleAr = Cut(strings.Get(message.TitleKey, Languages.Arabic, args), NotificationsDbContext.TitleLength),
                BodyEn = Cut(strings.Get(message.BodyKey, Languages.English, args), NotificationsDbContext.BodyLength),
                BodyAr = Cut(strings.Get(message.BodyKey, Languages.Arabic, args), NotificationsDbContext.BodyLength),
                Link = message.Link,
                RecordType = message.RecordType,
                RecordId = message.RecordId,
            });
        }
        if (email)
        {
            var language = Languages.IsSupported(recipient.Language) ? recipient.Language : Languages.English;
            var mail = new Mail
            {
                RecipientUserId = message.RecipientUserId,
                ToAddress = recipient.Email,
                Language = language,
                Subject = Cut(strings.Get(message.TitleKey, language, args), NotificationsDbContext.SubjectLength),
                Body = strings.Get(message.BodyKey, language, args),
                Kind = kind.Key,
                Transport = transport.Name,
            };
            try
            {
                await transport.SendAsync(new MailEnvelope(mail.ToAddress, mail.Language, mail.Subject, mail.Body), cancellationToken);
                mail.Status = transport.Name == LocalMailCatcher.TransportName ? MailStatus.Caught : MailStatus.Sent;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The mail service being away must not undo the work that caused the message: it is kept as failed.
                mail.Status = MailStatus.Failed;
                mail.ErrorText = Cut(ex.GetType().Name, NotificationsDbContext.TitleLength);
            }
            db.Mails.Add(mail);
        }
        if (inApp || email)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return new NotificationOutcome(inApp, email);
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

/// <summary>
/// The local mail catcher: nothing leaves the machine; the message is kept as a row of the workspace's sent
/// e-mail (the "Sent e-mail" screen). Used by the demo, by <c>./erp verify</c> and by every test. A real mail
/// service is a paid service: it replaces this registration (an operator's decision, a human gate).
/// </summary>
internal sealed class LocalMailCatcher : IMailTransport
{
    public const string TransportName = "catcher";

    public string Name => TransportName;

    public Task SendAsync(MailEnvelope envelope, CancellationToken cancellationToken) => Task.CompletedTask;
}
