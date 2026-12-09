using Erp.Kernel.Localization;
using Erp.Modules.Numbering.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Numbering;

/// <summary>
/// The kinds of document a UAE trading or manufacturing company numbers, registered by the platform
/// until the modules that make them exist (sales, purchasing, inventory, payments, accounting); each
/// of those modules then registers its own with
/// <see cref="NumberingRegistration.AddNumberedDocumentType"/> and this list loses the entry. The
/// defaults are the product's: a short prefix with the year, five digits, a new run each year (each
/// month for journal vouchers), and the tax documents and journal vouchers gapless. Tax
/// invoices and tax credit notes are tax documents (<see cref="NumberedDocumentType.Tax"/>): gapless
/// always, by the owner's rule in docs/compliance/vat-tax-document-numbering.md.
/// </summary>
internal static class StandardDocumentTypes
{
    private static NumberedDocumentType Type(string key, string prefix, bool gapless = false, string reset = NumberReset.Yearly, int padding = 5, bool tax = false) =>
        new(key, $"numbering.documentType.{key}", prefix, padding, reset, gapless || tax, Tax: tax);

    public static readonly IReadOnlyList<NumberedDocumentType> All =
    [
        Type("sales.quotation", "QT-{YYYY}-"),
        Type("sales.order", "SO-{YYYY}-"),
        Type("sales.invoice", "INV-{YYYY}-", tax: true),
        Type("sales.creditNote", "CN-{YYYY}-", tax: true),
        Type("purchasing.order", "PO-{YYYY}-"),
        Type("purchasing.bill", "BILL-{YYYY}-"),
        Type("inventory.receipt", "GRN-{YYYY}-"),
        Type("inventory.delivery", "DN-{YYYY}-"),
        Type("payments.receipt", "RV-{YYYY}-"),
        Type("payments.payment", "PV-{YYYY}-"),
        Type("accounting.journal", "JV-{YYYY}-{MM}-", gapless: true, reset: NumberReset.Monthly, padding: 4),
        // Contacts belong to the whole workspace, not to one company: one sequence for every company
        // (CT-000123, as the contacts module numbers them today; it registers this type itself when it
        // takes its references from here, and its registration then replaces this one).
        new("contacts.contact", "numbering.documentType.contacts.contact", "CT-", 6, NumberReset.Never, Gapless: true, Scope: NumberScope.Workspace),
    ];
}

/// <summary>The registered document types, in registration order, with their names in both
/// languages. The names are read from the string catalogue only when asked for (seeding needs only
/// the keys and defaults); a module test holds every registered type to a name in English and Arabic.</summary>
internal sealed class DocumentTypeCatalog
{
    private readonly Dictionary<string, NumberedDocumentType> _types = new(StringComparer.Ordinal);
    private readonly IServiceProvider _services;

    public DocumentTypeCatalog(IEnumerable<NumberedDocumentType> types, IServiceProvider services)
    {
        _services = services;
        // A module's own registration replaces the platform's stand-in of the same key (the module that
        // makes the documents decides how they are numbered); two registrations by modules are an error.
        var standard = StandardDocumentTypes.All.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var type in types)
        {
            var problems = type.Problems().ToList();
            if (_types.TryGetValue(type.Key, out var held))
            {
                if (standard.Contains(held) && !standard.Contains(type))
                {
                    _types[type.Key] = type;
                }
                else if (!standard.Contains(type) || standard.Contains(held))
                {
                    problems.Add($"numbered document type '{type.Key}' is registered twice");
                }
            }
            else
            {
                _types.Add(type.Key, type);
            }
            if (problems.Count > 0)
            {
                throw new InvalidOperationException(string.Join("\n", problems));
            }
        }
    }

    public IEnumerable<NumberedDocumentType> All => _types.Values;

    /// <summary>The types each company numbers on its own.</summary>
    public IEnumerable<NumberedDocumentType> CompanyTypes => _types.Values.Where(t => !t.WorkspaceWide);

    /// <summary>The types the whole workspace numbers with one sequence.</summary>
    public IEnumerable<NumberedDocumentType> WorkspaceTypes => _types.Values.Where(t => t.WorkspaceWide);

    public NumberedDocumentType? Find(string key) => _types.GetValueOrDefault(key);

    public string Name(NumberedDocumentType type, string language) => _services.GetRequiredService<StringCatalog>().Get(type.LabelKey, language);

    public string Name(string key, string language) => Find(key) is { } type ? Name(type, language) : key;

    /// <summary>A server string of the catalogue in a language.</summary>
    public string Text(string key, string language) => _services.GetRequiredService<StringCatalog>().Get(key, language);
}

/// <summary>Makes the sequences a company lacks, one per registered document type, from the types'
/// defaults: for every company when a workspace is seeded, and for a new company when it is created.</summary>
internal sealed class DefaultSequences(NumberingDbContext db, DocumentTypeCatalog types)
{
    public async Task<int> AddMissingAsync(IReadOnlyCollection<Tenancy.Contracts.CompanyInfo> companies, CancellationToken cancellationToken)
    {
        if (companies.Count == 0)
        {
            return 0;
        }
        var companyIds = companies.Select(c => c.Id).ToList();
        var byId = companies.ToDictionary(c => c.Id);
        var held = await db.Sequences.AsNoTracking().Where(s => companyIds.Contains(s.CompanyId))
            .Select(s => new { s.CompanyId, s.DocumentType }).ToListAsync(cancellationToken);
        var have = held.Select(h => (h.CompanyId, h.DocumentType)).ToHashSet();
        var added = 0;
        // Ids in the order the sequences are made (company by company, as given; a millisecond apart),
        // so a company's sequences sort together and the first company's come first, as its
        // companies and branches do.
        var clock = DateTimeOffset.UtcNow;
        foreach (var company in companyIds)
        {
            foreach (var type in types.CompanyTypes.Where(t => !have.Contains((company, t.Key))))
            {
                var sequence = FromDefaults(company, type);
                SequenceLabels.Apply(sequence, byId[company], types);
                clock = clock.AddMilliseconds(1);
                sequence.Id = Guid.CreateVersion7(clock);
                db.Sequences.Add(sequence);
                added++;
            }
        }
        // Sequences made before the audit trail named them are named now (the first seed run after an upgrade).
        foreach (var unnamed in await db.Sequences.Where(s => companyIds.Contains(s.CompanyId) && (s.NameEn == null || !s.NameEn.Contains(" · "))).ToListAsync(cancellationToken))
        {
            SequenceLabels.Apply(unnamed, byId[unnamed.CompanyId], types);
            db.Entry(unnamed).Property(s => s.UpdatedAt).IsModified = true;
        }
        if (added > 0 || db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return added;
    }

    /// <summary>Makes the workspace's sequences it lacks, one per document type the whole workspace
    /// numbers, from the types' defaults (when a workspace is seeded, so a type registered later
    /// reaches every workspace at the next seed run).</summary>
    public async Task<int> AddMissingWorkspaceAsync(CancellationToken cancellationToken)
    {
        var have = (await db.WorkspaceSequences.AsNoTracking().Select(s => s.DocumentType).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var type in types.WorkspaceTypes.Where(t => !have.Contains(t.Key)))
        {
            var sequence = new WorkspaceSequence
            {
                DocumentType = type.Key, Prefix = type.Prefix, Suffix = type.Suffix, Padding = type.Padding, Reset = type.Reset, Gapless = type.Gapless,
            };
            SequenceLabels.Apply(sequence, types);
            db.WorkspaceSequences.Add(sequence);
            added++;
        }
        if (added > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return added;
    }

    public static NumberSequence FromDefaults(Guid companyId, NumberedDocumentType type) => new()
    {
        CompanyId = companyId,
        DocumentType = type.Key,
        Prefix = type.Prefix,
        Suffix = type.Suffix,
        Padding = type.Padding,
        Reset = type.Reset,
        Gapless = type.Gapless,
        PerBranch = false,
    };
}

/// <summary>The audit trail's name for a sequence (and so for its counters, which the database names from it):
/// the kind of document and the company's legal name, in English and Arabic ("Purchase order · Al Noor
/// Trading LLC"). Every company has one sequence per document type, so the type alone cannot tell the
/// audit log's rows apart. The name is kept with the row (as it was called when the change happened).</summary>
internal static class SequenceLabels
{
    public static void Apply(NumberSequence sequence, Tenancy.Contracts.CompanyInfo? company, DocumentTypeCatalog types)
    {
        sequence.NameEn = Join(types.Name(sequence.DocumentType, "en"), company?.LegalNameEn);
        sequence.NameAr = Join(types.Name(sequence.DocumentType, "ar"), string.IsNullOrWhiteSpace(company?.LegalNameAr) ? company?.LegalNameEn : company?.LegalNameAr);
        sequence.Code = sequence.DocumentType;
    }

    /// <summary>A workspace sequence: the kind of record and "All companies" ("Contact · All companies").</summary>
    public static void Apply(WorkspaceSequence sequence, DocumentTypeCatalog types)
    {
        sequence.NameEn = Join(types.Name(sequence.DocumentType, "en"), types.Text(WorkspaceLabelKey, "en"));
        sequence.NameAr = Join(types.Name(sequence.DocumentType, "ar"), types.Text(WorkspaceLabelKey, "ar"));
        sequence.Code = sequence.DocumentType;
    }

    /// <summary>Server string: what a workspace sequence's company column and audit name say.</summary>
    public const string WorkspaceLabelKey = "numbering.scope.workspace";

    private static string Join(string type, string? company)
    {
        // The company is clipped, never the type, so a long legal name cannot cut the kind of document.
        var room = NumberingDbContext.LabelLength - type.Length - 3;
        var tail = string.IsNullOrWhiteSpace(company) || room < 1 ? "" : " · " + (company.Length <= room ? company : company[..room]);
        return Clip(type + tail);
    }

    private static string Clip(string text) =>
        text.Length <= NumberingDbContext.LabelLength ? text : text[..NumberingDbContext.LabelLength];
}

/// <summary>A new company gets a sequence for every document type, in the transaction that creates it.</summary>
internal sealed class NewCompanySequences(DefaultSequences defaults) : Tenancy.Contracts.ICompanyCreatedHandler
{
    public async Task CompanyCreatedAsync(Tenancy.Contracts.CompanyInfo company, CancellationToken cancellationToken) =>
        await defaults.AddMissingAsync([company], cancellationToken);
}
