using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Shell;
using Erp.Modules.Numbering.Contracts;
using Erp.Modules.Numbering.Seeding;
using Erp.Modules.Numbering.Sequences;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Numbering;

/// <summary>
/// Document numbering: for every company, one sequence per kind of document (purchase order, tax
/// invoice …), and for the whole workspace one per kind of record every company shares (a contact),
/// with its pattern (prefix, digits, suffix, the year, month and branch tokens), when it
/// starts again (never, every year, every month), whether it may skip numbers, and its counters per
/// period and branch; the next number previewed; and <see cref="IDocumentNumbers"/>, which later
/// modules call to take a number inside the transaction that saves their document. Every issued
/// number is recorded with its document.
/// </summary>
public sealed class NumberingModule : ErpModule
{
    public override string Name => "numbering";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. NumberingPermissions.All]);
        module.DbContext<NumberingDbContext>();
        foreach (var type in StandardDocumentTypes.All)
        {
            module.Services.AddNumberedDocumentType(type);
        }
        module.Services.AddScoped<DocumentTypeCatalog>();
        module.Services.AddScoped<DefaultSequences>();
        module.Services.AddScoped<IDocumentNumbers, DocumentNumbers>();
        module.Services.AddScoped<ICompanyCreatedHandler, NewCompanySequences>();
        module.Endpoints(SequenceEndpoints.Map);
        module.Menu(new MenuEntry("numbering.sequences", "numbering.menu.sequences", "/numbering/sequences", NumberingPermissions.SequencesRead, Order: 860, Group: "settings"));
        module.List(SequencesList.Create());
        // Reports print the list exactly as the screen shows it.
        module.ListRows(SequencesList.Key, async (services, request, http, cancellationToken) =>
            (await SequenceEndpoints.PageAsync(services.GetRequiredService<NumberingDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        // The audit trail shows these records' history to whoever may read them (p07).
        module.AuditedRecord(new AuditRecordType("numbering.sequences", "numbering.record.sequence", NumberingPermissions.SequencesRead, "/numbering/sequences/{id}"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, NumberSequence>("numbering.sequences", "numbering.export.sequences"));
        // Files can be attached to these records (p11): read with the record's read permission, added and deleted with its update permission.
        module.AttachmentRecord(Erp.Kernel.Attachments.AttachmentEntities.For<NumberingDbContext, NumberSequence, string>("numbering.sequences", "numbering.menu.sequences", NumberingPermissions.SequencesRead, NumberingPermissions.SequencesUpdate, "/api/numbering/sequences", e => e.Prefix));
        // The counters and the register of numbers given leave with the tenant: the register is the proof
        // that tax documents were numbered without gaps, and the counters let a numbering restart elsewhere.
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, NumberCounter>("numbering.counters", "numbering.export.counters"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, IssuedDocumentNumber>("numbering.issued_numbers", "numbering.export.issuedNumbers"));
        module.AuditedRecord(new AuditRecordType("numbering.counters", "numbering.record.counter", NumberingPermissions.SequencesRead, null));
        module.AuditedRecord(new AuditRecordType("numbering.issued_numbers", "numbering.record.issuedNumber", NumberingPermissions.SequencesRead, null));
        // The sequences every company of the workspace shares (a contact's reference), with their counters
        // and the numbers they gave: on the same screen, in the audit trail and in the tenant's export.
        module.AuditedRecord(new AuditRecordType("numbering.workspace_sequences", "numbering.record.workspaceSequence", NumberingPermissions.SequencesRead, "/numbering/sequences/{id}"));
        module.AuditedRecord(new AuditRecordType("numbering.workspace_counters", "numbering.record.workspaceCounter", NumberingPermissions.SequencesRead, null));
        module.AuditedRecord(new AuditRecordType("numbering.workspace_issued_numbers", "numbering.record.workspaceIssuedNumber", NumberingPermissions.SequencesRead, null));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, WorkspaceSequence>("numbering.workspace_sequences", "numbering.export.workspaceSequences"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, WorkspaceCounter>("numbering.workspace_counters", "numbering.export.workspaceCounters"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NumberingDbContext, WorkspaceIssuedNumber>("numbering.workspace_issued_numbers", "numbering.export.workspaceIssuedNumbers"));
        module.Seeder<NumberingSeeder>();
    }
}

/// <summary>
/// How one company numbers one kind of document. Every company holds one for each registered
/// document type (made with the company, from the type's defaults). Every branch of the company
/// shares it (<see cref="ICompanyWide"/>): only someone who works in every branch changes it.
/// </summary>
public sealed class NumberSequence : TenantEntity, ICompanyWide
{
    public Guid CompanyId { get; set; }

    /// <summary>A registered <see cref="NumberedDocumentType.Key"/>.</summary>
    public string DocumentType { get; set; } = "";

    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";

    /// <summary>Digits of the counter, with leading zeros.</summary>
    public int Padding { get; set; } = 5;

    /// <summary><see cref="NumberReset"/>.</summary>
    public string Reset { get; set; } = NumberReset.Yearly;

    /// <summary>Numbers are taken inside the document's transaction and never skip.</summary>
    public bool Gapless { get; set; }

    /// <summary>Each branch counts on its own (the pattern then holds {BRANCH}).</summary>
    public bool PerBranch { get; set; }

    /// <summary>What the audit trail calls this record: the kind of document and the company, in each
    /// language ("Purchase order · Al Noor Trading LLC"), kept with the sequence so a change names it
    /// as it was called when it happened. Set by <see cref="SequenceLabels"/> on every save.</summary>
    public string? NameEn { get; set; }

    public string? NameAr { get; set; }

    /// <summary>The document type key, shown as the record's identifier in the audit trail.</summary>
    public string? Code { get; set; }

    /// <summary>The last time someone set the next number by hand: the number it was, the number it
    /// became and the period it was set for ("" a sequence that never starts again, "2026", "2026-10").
    /// A counter moves with every document, so the hand-set change is recorded here, on the sequence,
    /// where its History shows who set it and when.</summary>
    public long? NextSetFrom { get; set; }

    public long? NextSetTo { get; set; }

    public string? NextSetPeriod { get; set; }
}

/// <summary>
/// The counter of one sequence in one period ("" when it never starts again, "2026", "2026-10") and,
/// for a sequence counted per branch, one branch. Any user who saves a document of the company writes
/// it, so it is company data but not shared-record data.
/// </summary>
public sealed class NumberCounter : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SequenceId { get; set; }

    /// <summary>The branch counted; null for a sequence the whole company counts.</summary>
    public Guid? BranchId { get; set; }

    /// <summary>The period's year (0: a sequence that never starts again) and month (0: a whole year
    /// or no period). Numbers, not text: a period is never a word of the workspace's data.</summary>
    public int PeriodYear { get; set; }

    public int PeriodMonth { get; set; }

    /// <summary>The value the next number gets.</summary>
    public long NextValue { get; set; } = 1;

    /// <summary>The last value given (null: none yet in this period).</summary>
    public long? LastIssued { get; set; }

    public DateTimeOffset? LastIssuedAt { get; set; }

    /// <summary>The audit trail's name for the counter: the sequence's own, copied by the database
    /// (a trigger) every time the counter is written; the application never sets them.</summary>
    public string? NameEn { get; set; }

    public string? NameAr { get; set; }

    public string? Code { get; set; }
}

/// <summary>
/// A number given to a document: the record that a number exists, which document it went to, and who
/// took it when (the audit trail). Unique per company and document type, so a pattern changed later
/// can never give the same number twice.
/// </summary>
public sealed class IssuedDocumentNumber : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SequenceId { get; set; }
    public string DocumentType { get; set; } = "";
    public Guid? BranchId { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public long Value { get; set; }
    public string Number { get; set; } = "";
    public DateOnly DocumentDate { get; set; }

    /// <summary>The document the number was given to, when the module said.</summary>
    public Guid? SourceId { get; set; }

    public bool Gapless { get; set; }

    /// <summary>The audit trail's identifier for the number: the number itself, copied by the database.</summary>
    public string? Code { get; set; }
}

/// <summary>
/// How the whole workspace numbers one kind of record every company shares (a contact): one sequence
/// per workspace and document type registered with <see cref="NumberScope.Workspace"/>, with the same
/// pattern settings as a company's (no branch). Every company of the workspace shares it
/// (<see cref="IWorkspaceWide"/>): only someone who works in every company and every branch changes it.
/// </summary>
public sealed class WorkspaceSequence : TenantEntity, IWorkspaceWide
{
    /// <summary>A registered <see cref="NumberedDocumentType.Key"/> whose scope is the workspace.</summary>
    public string DocumentType { get; set; } = "";

    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public int Padding { get; set; } = 5;

    /// <summary><see cref="NumberReset"/>.</summary>
    public string Reset { get; set; } = NumberReset.Never;

    public bool Gapless { get; set; }

    /// <summary>The audit trail's name: the kind of record and "All companies", in each language.</summary>
    public string? NameEn { get; set; }

    public string? NameAr { get; set; }

    public string? Code { get; set; }

    /// <summary>The last next number set by hand (see <see cref="NumberSequence.NextSetFrom"/>).</summary>
    public long? NextSetFrom { get; set; }

    public long? NextSetTo { get; set; }

    public string? NextSetPeriod { get; set; }
}

/// <summary>The counter of a workspace sequence in one period. Any user who saves a record of the kind
/// writes it, whichever company they work in: workspace data, not company data.</summary>
public sealed class WorkspaceCounter : TenantEntity
{
    public Guid SequenceId { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public long NextValue { get; set; } = 1;
    public long? LastIssued { get; set; }
    public DateTimeOffset? LastIssuedAt { get; set; }

    /// <summary>Named by the database from its sequence (numbering.name_workspace_counter).</summary>
    public string? NameEn { get; set; }

    public string? NameAr { get; set; }

    public string? Code { get; set; }
}

/// <summary>A number a workspace sequence gave to a record: unique per workspace and document type,
/// never changed or removed (inserts only).</summary>
public sealed class WorkspaceIssuedNumber : TenantEntity
{
    public Guid SequenceId { get; set; }
    public string DocumentType { get; set; } = "";
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public long Value { get; set; }
    public string Number { get; set; } = "";
    public DateOnly DocumentDate { get; set; }
    public Guid? SourceId { get; set; }
    public bool Gapless { get; set; }

    /// <summary>The number itself, copied by the database (the audit trail's identifier).</summary>
    public string? Code { get; set; }
}

public sealed class NumberingDbContext(DbContextOptions<NumberingDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "numbering";

    /// <summary>Longest document type key, period and printed number the columns hold.</summary>
    public const int DocumentTypeLength = 72;
    public const int NumberLength = 120;

    /// <summary>Longest audit name of a sequence (the audit trail keeps 200 characters).</summary>
    public const int LabelLength = 200;

    protected override string Schema => SchemaName;

    public DbSet<NumberSequence> Sequences => Set<NumberSequence>();
    public DbSet<NumberCounter> Counters => Set<NumberCounter>();
    public DbSet<IssuedDocumentNumber> Issued => Set<IssuedDocumentNumber>();
    public DbSet<WorkspaceSequence> WorkspaceSequences => Set<WorkspaceSequence>();
    public DbSet<WorkspaceCounter> WorkspaceCounters => Set<WorkspaceCounter>();
    public DbSet<WorkspaceIssuedNumber> WorkspaceIssued => Set<WorkspaceIssuedNumber>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NumberSequence>(e =>
        {
            e.ToTable("sequences", t =>
            {
                t.HasCheckConstraint("ck_sequences_padding", $"padding BETWEEN {NumberPattern.MinPadding} AND {NumberPattern.MaxPadding}");
                t.HasCheckConstraint("ck_sequences_reset", "reset BETWEEN 0 AND 2");
                t.HasCheckConstraint("ck_sequences_document_type", "document_type ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
            });
            e.Property(x => x.DocumentType).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.NameEn).HasMaxLength(LabelLength);
            e.Property(x => x.NameAr).HasMaxLength(LabelLength);
            e.Property(x => x.Code).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.NextSetPeriod).HasMaxLength(7);
            e.Property(x => x.Prefix).HasMaxLength(NumberPattern.MaxAffixLength);
            e.Property(x => x.Suffix).HasMaxLength(NumberPattern.MaxAffixLength);
            // Kept as a small number (0 never, 1 yearly, 2 monthly): the API's words are not the
            // workspace's data.
            e.Property(x => x.Reset).HasColumnType("smallint").HasConversion(v => NumberResetCodes.Code(v), c => NumberResetCodes.Name(c));
            // One sequence per company and document type.
            e.HasIndex(x => new { x.TenantId, x.CompanyId, x.DocumentType }).IsUnique();
        });

        modelBuilder.Entity<NumberCounter>(e =>
        {
            e.ToTable("counters", t =>
            {
                t.HasCheckConstraint("ck_counters_next_value", $"next_value BETWEEN 1 AND {NumberPattern.MaxValue}");
                t.HasCheckConstraint("ck_counters_last_issued", "last_issued IS NULL OR last_issued < next_value");
                t.HasCheckConstraint("ck_counters_period", "(period_year = 0 AND period_month = 0) OR (period_year BETWEEN 1990 AND 2199 AND period_month BETWEEN 0 AND 12)");
            });
            // Named by the database from its sequence (numbering.copy_sequence_label).
            e.Property(x => x.NameEn).HasMaxLength(LabelLength).ValueGeneratedOnAddOrUpdate();
            e.Property(x => x.NameAr).HasMaxLength(LabelLength).ValueGeneratedOnAddOrUpdate();
            e.Property(x => x.Code).HasMaxLength(DocumentTypeLength).ValueGeneratedOnAddOrUpdate();
            // One counter per sequence, branch (or none) and period: the row a number is taken from.
            e.HasIndex(x => new { x.TenantId, x.SequenceId, x.BranchId, x.PeriodYear, x.PeriodMonth }).IsUnique().AreNullsDistinct(false);
            e.HasOne<NumberSequence>().WithMany().HasForeignKey(x => new { x.TenantId, x.SequenceId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IssuedDocumentNumber>(e =>
        {
            e.ToTable("issued_numbers");
            e.Property(x => x.DocumentType).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.Number).HasMaxLength(NumberLength);
            e.Property(x => x.Code).HasMaxLength(NumberLength).ValueGeneratedOnAdd();
            // A number exists once per company and document type, whatever pattern made it.
            e.HasIndex(x => new { x.TenantId, x.CompanyId, x.DocumentType, x.Number }).IsUnique();
            // The latest numbers of a sequence (its panel lists them).
            e.HasIndex(x => new { x.TenantId, x.SequenceId, x.CreatedAt });
            e.HasOne<NumberSequence>().WithMany().HasForeignKey(x => new { x.TenantId, x.SequenceId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkspaceSequence>(e =>
        {
            e.ToTable("workspace_sequences", t =>
            {
                t.HasCheckConstraint("ck_workspace_sequences_padding", $"padding BETWEEN {NumberPattern.MinPadding} AND {NumberPattern.MaxPadding}");
                t.HasCheckConstraint("ck_workspace_sequences_reset", "reset BETWEEN 0 AND 2");
                t.HasCheckConstraint("ck_workspace_sequences_document_type", "document_type ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
                // No branch in a sequence every company shares.
                t.HasCheckConstraint("ck_workspace_sequences_no_branch", "position('{BRANCH}' in prefix || suffix) = 0");
            });
            e.Property(x => x.DocumentType).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.NameEn).HasMaxLength(LabelLength);
            e.Property(x => x.NameAr).HasMaxLength(LabelLength);
            e.Property(x => x.Code).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.NextSetPeriod).HasMaxLength(7);
            e.Property(x => x.Prefix).HasMaxLength(NumberPattern.MaxAffixLength);
            e.Property(x => x.Suffix).HasMaxLength(NumberPattern.MaxAffixLength);
            e.Property(x => x.Reset).HasColumnType("smallint").HasConversion(v => NumberResetCodes.Code(v), c => NumberResetCodes.Name(c));
            // One sequence per workspace and document type.
            e.HasIndex(x => new { x.TenantId, x.DocumentType }).IsUnique();
        });

        modelBuilder.Entity<WorkspaceCounter>(e =>
        {
            e.ToTable("workspace_counters", t =>
            {
                t.HasCheckConstraint("ck_workspace_counters_next_value", $"next_value BETWEEN 1 AND {NumberPattern.MaxValue}");
                t.HasCheckConstraint("ck_workspace_counters_last_issued", "last_issued IS NULL OR last_issued < next_value");
                t.HasCheckConstraint("ck_workspace_counters_period", "(period_year = 0 AND period_month = 0) OR (period_year BETWEEN 1990 AND 2199 AND period_month BETWEEN 0 AND 12)");
            });
            e.Property(x => x.NameEn).HasMaxLength(LabelLength).ValueGeneratedOnAddOrUpdate();
            e.Property(x => x.NameAr).HasMaxLength(LabelLength).ValueGeneratedOnAddOrUpdate();
            e.Property(x => x.Code).HasMaxLength(DocumentTypeLength).ValueGeneratedOnAddOrUpdate();
            // One counter per sequence and period: the row a number is taken from.
            e.HasIndex(x => new { x.TenantId, x.SequenceId, x.PeriodYear, x.PeriodMonth }).IsUnique();
            e.HasOne<WorkspaceSequence>().WithMany().HasForeignKey(x => new { x.TenantId, x.SequenceId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkspaceIssuedNumber>(e =>
        {
            e.ToTable("workspace_issued_numbers");
            e.Property(x => x.DocumentType).HasMaxLength(DocumentTypeLength);
            e.Property(x => x.Number).HasMaxLength(NumberLength);
            e.Property(x => x.Code).HasMaxLength(NumberLength).ValueGeneratedOnAdd();
            // A number exists once per workspace and document type, whatever pattern made it.
            e.HasIndex(x => new { x.TenantId, x.DocumentType, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.SequenceId, x.CreatedAt });
            e.HasOne<WorkspaceSequence>().WithMany().HasForeignKey(x => new { x.TenantId, x.SequenceId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>How <see cref="NumberSequence.Reset"/> is stored.</summary>
internal static class NumberResetCodes
{
    public static short Code(string reset) => reset switch
    {
        NumberReset.Never => 0,
        NumberReset.Yearly => 1,
        NumberReset.Monthly => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(reset), reset, "not a reset"),
    };

    public static string Name(short code) => code switch
    {
        0 => NumberReset.Never,
        1 => NumberReset.Yearly,
        2 => NumberReset.Monthly,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "not a reset"),
    };
}

internal sealed class NumberingDbContextDesignFactory : IDesignTimeDbContextFactory<NumberingDbContext>
{
    public NumberingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NumberingDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", NumberingDbContext.SchemaName);
        return new NumberingDbContext(options.Options);
    }
}
