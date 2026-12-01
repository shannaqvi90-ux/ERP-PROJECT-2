using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Shell;
using Erp.Modules.Demo.Seeding;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Demo;

/// <summary>
/// A small switchable module that shows the module switch end to end (p17): a screen (shared notes), its
/// endpoints, a menu entry, a background job and its permissions all exist for a workspace that has the
/// module on and for no one else. Turning it off keeps its notes; turning it on brings them back as they were.
/// </summary>
public sealed class DemoModule : ErpModule
{
    public override string Name => "demo";

    public override bool Switchable => true;

    public override string NameEn => "Team notes";

    public override string NameAr => "ملاحظات الفريق";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. DemoPermissions.All]);
        module.DbContext<DemoDbContext>();
        module.Endpoints(NoteEndpoints.Map);
        module.Menu(new MenuEntry("demo.notes", "demo.menu.notes", "/demo/notes", DemoPermissions.NotesRead, Order: 200));
        module.Services.AddJobType<DigestJobHandler>(DigestJobHandler.Type);
        module.AuditedRecord(new AuditRecordType("demo.notes", "demo.record.note", DemoPermissions.NotesRead, "/demo/notes"));
        module.Seeder<DemoSeeder>();
    }
}

public static class DemoPermissions
{
    public const string NotesRead = "demo.notes.read";
    public const string NotesCreate = "demo.notes.create";
    public static readonly IReadOnlyList<string> All = [NotesRead, NotesCreate];
}

/// <summary>A note the team shares. Belongs to the workspace.</summary>
public sealed class Note : TenantEntity
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
}

public sealed class DemoDbContext(DbContextOptions<DemoDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "demo";
    public const int TitleLength = 200;
    public const int BodyLength = 4000;

    protected override string Schema => SchemaName;

    public DbSet<Note> Notes => Set<Note>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Note>(e =>
        {
            e.ToTable("notes");
            e.Property(x => x.Title).HasMaxLength(TitleLength);
            e.Property(x => x.Body).HasMaxLength(BodyLength);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
        });
    }
}

internal sealed class DemoDbContextDesignFactory : IDesignTimeDbContextFactory<DemoDbContext>
{
    public DemoDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DemoDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", DemoDbContext.SchemaName);
        return new DemoDbContext(options.Options);
    }
}
