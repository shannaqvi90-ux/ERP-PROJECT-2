using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Notifications.Contracts;

/// <summary>Permissions of the notifications module.</summary>
public static class NotificationsPermissions
{
    /// <summary>See and mark as read the caller's own notifications (the bell and its list). Nobody sees another person's.</summary>
    public const string InboxRead = "notifications.inbox.read";

    /// <summary>See which kinds of notification the caller receives, and where.</summary>
    public const string PreferencesRead = "notifications.preferences.read";

    /// <summary>Choose which kinds of notification the caller receives, in the app and by e-mail.</summary>
    public const string PreferencesUpdate = "notifications.preferences.update";

    /// <summary>Open the local mail catcher: every e-mail the workspace sent, to anyone, with its text. An
    /// e-mail can carry a one-time set-up code, so this is not a read permission everyone gets.</summary>
    public const string MailInspect = "notifications.mail.inspect";

    public static readonly IReadOnlyList<string> All = [InboxRead, PreferencesRead, PreferencesUpdate, MailInspect];
}

/// <summary>
/// A kind of notification a module can send. A module registers its kinds with
/// <see cref="NotificationsRegistration.AddNotificationKind"/>; people choose per kind whether they
/// get it in the app and by e-mail.
/// </summary>
/// <param name="Key"><c>module.kind</c> in lower camel case (for example <c>approvals.requested</c>).</param>
/// <param name="LabelKey">Server string key of the kind's name, in English and Arabic.</param>
/// <param name="DescriptionKey">Server string key of one sentence saying when it is sent, or null.</param>
/// <param name="Required">True for a kind a person cannot switch off (an invitation or a password reset).</param>
/// <param name="InApp">True when the kind has an in-app form (the bell). False for e-mail only kinds, such as an invitation to someone who has not signed in yet.</param>
/// <param name="DefaultInApp">Whether it is on in the app until the person chooses otherwise.</param>
/// <param name="DefaultEmail">Whether it is sent by e-mail until the person chooses otherwise.</param>
public sealed record NotificationKind(
    string Key,
    string LabelKey,
    string? DescriptionKey = null,
    bool Required = false,
    bool InApp = true,
    bool DefaultInApp = true,
    bool DefaultEmail = false)
{
    public IEnumerable<string> Problems()
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(Key, @"^[a-z][a-zA-Z0-9]+\.[a-z][a-zA-Z0-9]+$"))
        {
            yield return $"Notification kind '{Key}' must be module.kind in lower camel case.";
        }
        if (string.IsNullOrWhiteSpace(LabelKey))
        {
            yield return $"Notification kind '{Key}' has no label key.";
        }
    }
}

/// <summary>
/// One message to one person. Texts are server string keys, rendered in the recipient's own
/// language (the person's stored language) for the e-mail, and in both languages for the bell, which
/// shows the one the screen is in.
/// </summary>
/// <param name="RecipientUserId">The user who receives it, of the current workspace.</param>
/// <param name="Kind">A registered <see cref="NotificationKind.Key"/>.</param>
/// <param name="TitleKey">Server string key of the headline (also the e-mail's subject).</param>
/// <param name="BodyKey">Server string key of the text.</param>
/// <param name="Args">Values for the <c>{0}</c>, <c>{1}</c> places of both strings.</param>
/// <param name="Link">An address inside the product the notification opens (for example <c>/approvals/inbox/{id}</c>), or null.</param>
/// <param name="RecordType">The kind of record it is about (<c>schema.table</c>), or null.</param>
/// <param name="RecordId">The record it is about, or null.</param>
public sealed record NotificationMessage(
    Guid RecipientUserId,
    string Kind,
    string TitleKey,
    string BodyKey,
    IReadOnlyList<object?>? Args = null,
    string? Link = null,
    string? RecordType = null,
    Guid? RecordId = null);

/// <summary>What <see cref="INotifications.SendAsync"/> did for one message.</summary>
public sealed record NotificationOutcome(bool InApp, bool Email);

/// <summary>
/// The shared notification service. Messages are written through the caller's own unit of work,
/// so they exist only if it commits; a person's choices decide whether each goes to the bell, to
/// e-mail, to both or to neither (a required kind always goes by e-mail).
/// </summary>
public interface INotifications
{
    Task<NotificationOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default);
}

/// <summary>An e-mail ready to leave.</summary>
public sealed record MailEnvelope(string ToAddress, string Language, string Subject, string Body);

/// <summary>
/// Where e-mail goes. The product ships a local mail catcher (it keeps each message where the
/// "Sent e-mail" screen shows it); a real mail service is a paid service and is registered by the
/// operator by replacing this one registration, never by the modules that send.
/// </summary>
public interface IMailTransport
{
    /// <summary>A short name of where mail goes (<c>catcher</c>).</summary>
    string Name { get; }

    /// <summary>Hand the message over; throws when it could not be.</summary>
    Task SendAsync(MailEnvelope envelope, CancellationToken cancellationToken);
}

/// <summary>A registered kind (read by the notifications module).</summary>
public sealed record NotificationKindRegistration(NotificationKind Kind);

public static class NotificationsRegistration
{
    public static IServiceCollection AddNotificationKind(this IServiceCollection services, NotificationKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var problems = kind.Problems().ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join("\n", problems));
        }
        services.AddSingleton(new NotificationKindRegistration(kind));
        return services;
    }

    /// <summary>Registers the module's kinds of notification and declares their keys as the module's
    /// catalogue <c>&lt;module&gt;.notificationKinds</c> (<see cref="Erp.Kernel.Modules.ModuleBuilder.Catalogue"/>):
    /// a kind's key is the product's own code, the same in every workspace (the notification settings
    /// list every kind to every person), so it identifies no tenant. Each module calls this once, with
    /// every kind it sends.</summary>
    public static Erp.Kernel.Modules.ModuleBuilder NotificationKinds(this Erp.Kernel.Modules.ModuleBuilder module, params NotificationKind[] kinds)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (kinds.Length == 0)
        {
            throw new InvalidOperationException($"Module '{module.Name}' registers no kind of notification.");
        }
        foreach (var kind in kinds)
        {
            if (!kind.Key.StartsWith(module.Name + ".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Notification kind '{kind.Key}' must start with its module's name '{module.Name}.'.");
            }
            module.Services.AddNotificationKind(kind);
        }
        return module.Catalogue(module.Name + ".notificationKinds", kinds.Select(k => k.Key));
    }
}
