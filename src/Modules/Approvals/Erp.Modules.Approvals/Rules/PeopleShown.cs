using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;

namespace Erp.Modules.Approvals.Rules;

/// <summary>
/// How approvals shows other people (gate backlog row 31, G2PersonalAddressTests): a person's sign-in
/// address belongs to whoever may read people (<c>identity.users.read</c>). Without it, the approver
/// picker, the stand-in picker, a rule's steps and the stand-ins list name people without an address,
/// and a picker search finds people by name only (a search by address would tell the caller whose
/// address it is), as the audit log's people picker does.
/// </summary>
internal static class PeopleShown
{
    public static bool MayReadEmails(ICurrentUser user) => user.Has(IdentityPermissions.UsersRead);

    /// <summary>The person's address when the caller may read people, otherwise null.</summary>
    public static string? EmailFor(ICurrentUser user, UserSummary person) => MayReadEmails(user) ? person.Email : null;

    /// <summary>Whether a picker answer may hold the person: always with the people permission or no search;
    /// otherwise only when the search text is in the person's English or Arabic name.</summary>
    public static bool Findable(ICurrentUser user, UserSummary person, string? term) =>
        string.IsNullOrEmpty(term) || MayReadEmails(user)
        || Fold(person.DisplayName).Contains(Fold(term), StringComparison.OrdinalIgnoreCase)
        || (person.DisplayNameAr is { } ar && Fold(ar).Contains(Fold(term), StringComparison.OrdinalIgnoreCase));

    /// <summary>A name as the person search reads it: Arabic letter forms alike, marks and tatweel dropped, spaces collapsed.</summary>
    private static string Fold(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        var space = false;
        foreach (var c in name.Trim())
        {
            if (c is >= 'ً' and <= 'ْ' or 'ـ')
            {
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (!space)
                {
                    sb.Append(' ');
                }
                space = true;
                continue;
            }
            space = false;
            sb.Append(c switch { 'أ' or 'إ' or 'آ' or 'ٱ' => 'ا', 'ى' or 'ی' => 'ي', 'ة' => 'ه', _ => c });
        }
        return sb.ToString();
    }
}
