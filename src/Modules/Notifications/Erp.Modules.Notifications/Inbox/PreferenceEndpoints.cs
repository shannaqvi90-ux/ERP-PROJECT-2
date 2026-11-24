using System.ComponentModel;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Localization;
using Erp.Kernel.Security;
using Erp.Modules.Notifications.Contracts;
using Erp.Modules.Notifications.Delivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Notifications.Inbox;

/// <summary>What the caller receives of one kind of notification.</summary>
public sealed record PreferenceDto(
    string Kind,
    string NameEn,
    string NameAr,
    string? DescriptionEn,
    string? DescriptionAr,
    [property: Description("True for a kind that cannot be switched off (an invitation, a password reset): it always goes by e-mail.")] bool Required,
    [property: Description("True when the kind has an in-app form (the bell).")] bool HasInApp,
    bool InApp,
    bool Email);

/// <summary>The caller's choices: one entry per kind to change (a kind left out is not changed).</summary>
public sealed record UpdatePreferencesRequest(IReadOnlyList<PreferenceChange>? Preferences);

public sealed record PreferenceChange([property: ApiExample("approvals.requested")] string? Kind, bool? InApp, bool? Email);

internal static class PreferenceEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/preferences", Get)
            .WithName("notifications.preferences.get")
            .WithSummary("Every kind of notification and whether the caller receives it in the app and by e-mail.")
            .RequirePermission(NotificationsPermissions.PreferencesRead);

        group.MapPut("/preferences", Update)
            .WithName("notifications.preferences.update")
            .WithSummary("Choose which kinds of notification the caller receives, in the app and by e-mail. Required kinds cannot be switched off (400 notificationsRequiredKind).")
            .ProducesValidationProblem()
            .RequirePermission(NotificationsPermissions.PreferencesUpdate);
    }

    private static async Task<Ok<IReadOnlyList<PreferenceDto>>> Get(NotificationsDbContext db, NotificationKinds kinds, StringCatalog strings, ICurrentUser user, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ReadAsync(db, kinds, strings, user.UserId, cancellationToken));

    private static async Task<IReadOnlyList<PreferenceDto>> ReadAsync(NotificationsDbContext db, NotificationKinds kinds, StringCatalog strings, Guid me, CancellationToken cancellationToken)
    {
        var chosen = await db.Preferences.AsNoTracking().Where(p => p.UserId == me).ToDictionaryAsync(p => p.Kind, cancellationToken);
        return
        [
            .. kinds.All.Select(k =>
            {
                chosen.TryGetValue(k.Key, out var p);
                return new PreferenceDto(
                    k.Key,
                    strings.Get(k.LabelKey, Languages.English), strings.Get(k.LabelKey, Languages.Arabic),
                    k.DescriptionKey is null ? null : strings.Get(k.DescriptionKey, Languages.English),
                    k.DescriptionKey is null ? null : strings.Get(k.DescriptionKey, Languages.Arabic),
                    k.Required, k.InApp,
                    k.InApp && (k.Required || (p?.InApp ?? k.DefaultInApp)),
                    k.Required || (p?.Email ?? k.DefaultEmail));
            }),
        ];
    }

    private static async Task<Results<Ok<IReadOnlyList<PreferenceDto>>, ProblemHttpResult>> Update(
        UpdatePreferencesRequest request, NotificationsDbContext db, NotificationKinds kinds, StringCatalog strings, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http);
        if (request.Preferences is null)
        {
            validator.Add("preferences", "required");
        }
        else
        {
            if (request.Preferences.Count > 200)
            {
                validator.Add("preferences", "notificationsTooMany");
            }
            for (var i = 0; i < Math.Min(request.Preferences.Count, 200); i++)
            {
                var change = request.Preferences[i];
                var field = $"preferences[{i}]";
                var kind = change.Kind is null ? null : kinds.Find(change.Kind);
                validator.Must(kind is not null, field + ".kind", "notificationsUnknownKind");
                validator.Must(change.InApp is not null || change.Email is not null, field, "notificationsNothingToChange");
                if (kind is { Required: true } && (change.InApp == false || change.Email == false))
                {
                    validator.Add(field, "notificationsRequiredKind");
                }
                if (kind is { InApp: false } && change.InApp == true)
                {
                    validator.Add(field + ".inApp", "notificationsNoInAppForm");
                }
            }
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var me = user.UserId;
        var existing = await db.Preferences.Where(p => p.UserId == me).ToDictionaryAsync(p => p.Kind, cancellationToken);
        foreach (var change in request.Preferences!)
        {
            var kind = kinds.Find(change.Kind!)!;
            if (!existing.TryGetValue(kind.Key, out var row))
            {
                row = new NotificationPreference { UserId = me, Kind = kind.Key, InApp = kind.DefaultInApp, Email = kind.DefaultEmail };
                db.Preferences.Add(row);
                existing[kind.Key] = row;
            }
            row.InApp = change.InApp ?? row.InApp;
            row.Email = change.Email ?? row.Email;
        }
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ReadAsync(db, kinds, strings, me, cancellationToken));
    }
}
