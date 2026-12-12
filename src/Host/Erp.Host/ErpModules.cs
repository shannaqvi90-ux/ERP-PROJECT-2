using Erp.Kernel.Modules;
using Erp.Modules.Attachments;
using Erp.Modules.Audit;
using Erp.Modules.Currency;
using Erp.Modules.Demo;
using Erp.Modules.Platform;
using Erp.Modules.Contacts;
using Erp.Modules.CustomFields;
using Erp.Modules.Identity;
using Erp.Modules.ImportExport;
using Erp.Modules.Integrations;
using Erp.Modules.Jobs;
using Erp.Modules.Lists;
using Erp.Modules.Approvals;
using Erp.Modules.Notifications;
using Erp.Modules.Numbering;
using Erp.Modules.Reports;
using Erp.Modules.Tenancy;

namespace Erp.Host;

/// <summary>Every module of the monolith, in dependency order. Adding a module is one line here.</summary>
public static class ErpModules
{
    public static IReadOnlyList<ErpModule> All =>
    [
        new TenancyModule(),
        new IdentityModule(),
        new NumberingModule(),
        new CurrencyModule(),
        new JobsModule(),
        // Plans, limits and the module switch; before the modules it switches.
        new PlatformModule(),
        new NotificationsModule(),
        new ContactsModule(),
        // The demo of a switchable module (p17).
        new DemoModule(),
        // After notifications (it sends through them) and jobs.
        new ApprovalsModule(),
        // After the modules whose records get custom fields (it lists them as its kinds of record).
        new CustomFieldsModule(),
        // After the modules whose records take files (the attachments it serves are theirs).
        new AttachmentsModule(),
        // After the modules whose records can be imported and exported, and after attachments (the full export writes them).
        new ImportExportModule(),
        // After every module that registers lists: it maps their definition and saved-view endpoints.
        // After identity, jobs and every module that publishes webhook events (it lists their kinds).
        new IntegrationsModule(),
        new ListsModule(),
        // After every module that registers audited records (they are the audit log's record types).
        new AuditModule(),
        // After every module that registers reports or printable lists: it maps their endpoints.
        new ReportsModule(),
    ];

    /// <summary>
    /// The modules to host. In the Testing environment only, the gate suite may add test modules
    /// (for example a deliberately leaky one that proves the isolation gate catches leaks) through
    /// <c>Erp:Testing:ExtraModules</c> (assembly-qualified type names separated by ';').
    /// </summary>
    public static IReadOnlyList<ErpModule> For(IHostEnvironment environment, IConfiguration configuration)
    {
        var modules = All.ToList();
        var extra = configuration["Erp:Testing:ExtraModules"];
        if (!string.IsNullOrWhiteSpace(extra))
        {
            if (!environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException("Erp:Testing:ExtraModules is only honoured in the Testing environment.");
            }
            foreach (var name in extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var type = Type.GetType(name, throwOnError: true)!;
                modules.Add((ErpModule)Activator.CreateInstance(type)!);
            }
        }
        return modules;
    }
}
