using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Money;
using Erp.Kernel.Shell;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Delegations;
using Erp.Modules.Approvals.Demo;
using Erp.Modules.Approvals.Engine;
using Erp.Modules.Approvals.Requests;
using Erp.Modules.Approvals.Rules;
using Erp.Modules.Approvals.Seeding;
using Erp.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Approvals;

/// <summary>
/// Approval flows: rules per kind of record (a condition such as "over AED 5,000", steps one after the other, each
/// approved by one or all of a set of roles and named people), requests that follow a record from submission to the
/// last approval (submit, approve, reject with a comment, recall), the approval inbox, stand-ins while an approver is away,
/// and the lock a waiting record is under. Any module makes its records approvable with
/// <see cref="ApprovalsRegistration.AddApprovable{THandler}"/>; a demo kind (a purchase request) exercises it until
/// business modules arrive. Approvers and requesters are told through the shared notification service.
/// </summary>
public sealed class ApprovalsModule : ErpModule
{
    public override string Name => "approvals";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. ApprovalsPermissions.All]);
        module.DbContext<ApprovalsDbContext>();
        module.Services.AddSingleton<ApprovableTypes>();
        module.Services.AddScoped<ApprovalEngine>();
        module.Services.AddScoped<IApprovals>(services => services.GetRequiredService<ApprovalEngine>());
        module.Endpoints(group =>
        {
            RuleEndpoints.Map(group);
            RequestEndpoints.Map(group);
            DelegationEndpoints.Map(group);
            DemoEndpoints.Map(group);
        });
        module.Menu(new MenuEntry("approvals.inbox", "approvals.menu.inbox", "/approvals/inbox", ApprovalsPermissions.InboxRead, Order: 20, Group: "work"));
        module.Menu(new MenuEntry("approvals.requests", "approvals.menu.requests", "/approvals/requests", ApprovalsPermissions.RequestsRead, Order: 21, Group: "work"));
        module.Menu(new MenuEntry("approvals.demo", "approvals.menu.demo", "/approvals/demo", ApprovalsPermissions.DemoRead, Order: 22, Group: "work"));
        module.Menu(new MenuEntry("approvals.rules", "approvals.menu.rules", "/approvals/rules", ApprovalsPermissions.RulesRead, Order: 862, Group: "settings"));
        module.Menu(new MenuEntry("approvals.delegations", "approvals.menu.delegations", "/approvals/delegations", ApprovalsPermissions.DelegationsRead, Order: 863, Group: "settings"));
        // Record history (p07): every table carrying the audit trigger is a kind of audited record.
        // The full tenant export (p14): every table of the module, in its own columns; a demo request's amount with its currency,
        // rate and base amount (ApprovalsExport.DemoRequests).
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, ApprovalRule>("approvals.rules", "approvals.export.rules"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, RuleStep>("approvals.rule_steps", "approvals.export.ruleSteps"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, RuleApprover>("approvals.rule_approvers", "approvals.export.ruleApprovers"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, ApprovalRequest>("approvals.requests", "approvals.export.requests"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, RequestStep>("approvals.request_steps", "approvals.export.requestSteps"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, RequestTask>("approvals.request_tasks", "approvals.export.requestTasks"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, RequestEvent>("approvals.request_events", "approvals.export.requestEvents"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<ApprovalsDbContext, ApprovalDelegation>("approvals.delegations", "approvals.export.delegations"));
        module.ExportRecord(ApprovalsExport.DemoRequests);
        module.AuditedRecord(new AuditRecordType("approvals.rules", "approvals.record.rule", ApprovalsPermissions.RulesRead, "/approvals/rules/{id}"));
        module.AuditedRecord(new AuditRecordType("approvals.rule_steps", "approvals.record.ruleStep", ApprovalsPermissions.RulesRead, null));
        module.AuditedRecord(new AuditRecordType("approvals.rule_approvers", "approvals.record.ruleApprover", ApprovalsPermissions.RulesRead, null));
        module.AuditedRecord(new AuditRecordType("approvals.requests", "approvals.record.request", ApprovalsPermissions.RequestsRead, "/approvals/requests/{id}"));
        module.AuditedRecord(new AuditRecordType("approvals.request_steps", "approvals.record.requestStep", ApprovalsPermissions.RequestsRead, null));
        module.AuditedRecord(new AuditRecordType("approvals.request_tasks", "approvals.record.requestTask", ApprovalsPermissions.RequestsRead, null));
        module.AuditedRecord(new AuditRecordType("approvals.request_events", "approvals.record.requestEvent", ApprovalsPermissions.RequestsRead, null));
        module.AuditedRecord(new AuditRecordType("approvals.delegations", "approvals.record.delegation", ApprovalsPermissions.DelegationsRead, "/approvals/delegations/{id}"));
        module.AuditedRecord(new AuditRecordType("approvals.demo_requests", "approvals.record.demoRequest", ApprovalsPermissions.DemoRead, "/approvals/demo/{id}"));
        module.List(RulesList.Create());
        module.List(RequestsList.Create());
        module.List(DelegationsList.Create());
        module.List(DemoList.Create());
        module.ListRows(RulesList.Key, async (services, request, http, cancellationToken) =>
            (await RuleEndpoints.PageAsync(services.GetRequiredService<ApprovalsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(RequestsList.Key, async (services, request, http, cancellationToken) =>
            (await RequestEndpoints.PageAsync(services.GetRequiredService<ApprovalsDbContext>(), services.GetRequiredService<ModuleCatalog>(), RequestsList.Key, request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(DelegationsList.Key, async (services, request, http, cancellationToken) =>
            (await DelegationEndpoints.PageAsync(services.GetRequiredService<ApprovalsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(DemoList.Key, async (services, request, http, cancellationToken) =>
            (await DemoEndpoints.PageAsync(services.GetRequiredService<ApprovalsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        // The demo kind of record, and the notifications approvals sends.
        module.Services.AddApprovable<DemoRequestRecords>(new ApprovableType(DemoRequest.RecordType, "approvals.type.demoRequest", ApprovalsPermissions.DemoUpdate, ApprovalsPermissions.DemoRead, "/approvals/demo/{id}"));
        module.NotificationKinds(
            new NotificationKind(ApprovalKinds.Requested, "notification.kind.approvals.requested", "notification.kind.approvals.requested.description", DefaultEmail: true),
            new NotificationKind(ApprovalKinds.Decided, "notification.kind.approvals.decided", "notification.kind.approvals.decided.description", DefaultEmail: true),
            new NotificationKind(ApprovalKinds.Recalled, "notification.kind.approvals.recalled", "notification.kind.approvals.recalled.description"),
            new NotificationKind(ApprovalKinds.Delegated, "notification.kind.approvals.delegated", "notification.kind.approvals.delegated.description"));
        module.Seeder<ApprovalsSeeder>();
    }
}

/// <summary>An approval rule: which records of a kind need approval, and through which steps.</summary>
public sealed class ApprovalRule : TenantEntity
{
    public string Name { get; set; } = "";

    public string RecordType { get; set; } = "";

    public bool IsEnabled { get; set; } = true;

    /// <summary>Rules are tried in this order (lower first); the first whose condition a record meets applies.</summary>
    public int Priority { get; set; } = 100;

    /// <summary><see cref="ConditionKinds"/>.</summary>
    public string ConditionKind { get; set; } = ConditionKinds.Always;

    /// <summary>The amount the condition compares the record's base-currency amount with; null for <c>always</c>.</summary>
    public decimal? ThresholdValue { get; set; }

    /// <summary>The currency of <see cref="ThresholdValue"/> (or of <see cref="KeptThresholdValue"/>): the workspace's base currency.</summary>
    public string? ThresholdCurrency { get; set; }

    /// <summary>For a rule whose condition is <c>always</c>: the amount it was last given, unused (never compared, never listed),
    /// so an edit that switches the condition back to an amount finds it again. Null for an amount rule.</summary>
    public decimal? KeptThresholdValue { get; set; }

    public string? Note { get; set; }
}

public static class ConditionKinds
{
    /// <summary>Every record of the kind.</summary>
    public const string Always = "always";

    /// <summary>Records whose amount, in the base currency, is at least the threshold.</summary>
    public const string AmountAtLeast = "amountAtLeast";

    /// <summary>Records whose amount, in the base currency, is more than the threshold.</summary>
    public const string AmountAbove = "amountAbove";

    public static readonly IReadOnlyList<string> All = [Always, AmountAtLeast, AmountAbove];
}

/// <summary>One step of a rule, in sequence by position.</summary>
public sealed class RuleStep : TenantEntity
{
    public Guid RuleId { get; set; }

    public int Position { get; set; }

    public string StepName { get; set; } = "";

    /// <summary><see cref="StepModes"/>.</summary>
    public string Mode { get; set; } = StepModes.Any;
}

public static class StepModes
{
    /// <summary>One approval from any of the approvers completes the step (the others are released).</summary>
    public const string Any = "any";

    /// <summary>Every approver (in parallel) must approve.</summary>
    public const string All = "all";

    public static readonly IReadOnlyList<string> Values = [Any, All];
}

/// <summary>A role or a person who approves a step.</summary>
public sealed class RuleApprover : TenantEntity
{
    public Guid StepId { get; set; }

    /// <summary><see cref="ApproverKinds"/>.</summary>
    public string ApproverKind { get; set; } = ApproverKinds.User;

    /// <summary>The role's or the user's id (identity's; not a foreign key: another module's table).</summary>
    public Guid ApproverId { get; set; }
}

public static class ApproverKinds
{
    public const string Role = "role";
    public const string User = "user";
    public static readonly IReadOnlyList<string> Values = [Role, User];
}

/// <summary>A record sent for approval and everything that came of it.</summary>
public sealed class ApprovalRequest : TenantEntity
{
    public Guid? RuleId { get; set; }

    public string RuleName { get; set; } = "";

    public string RecordType { get; set; } = "";

    public Guid RecordId { get; set; }

    public string RecordTitleEn { get; set; } = "";

    public string RecordTitleAr { get; set; } = "";

    /// <summary>The record's amount when it was sent (all five set or all null; the base amount is what rules compare).</summary>
    public decimal? SubjectAmount { get; set; }

    public string? SubjectCurrency { get; set; }

    public decimal? SubjectExchangeRate { get; set; }

    public decimal? SubjectBaseAmount { get; set; }

    public string? SubjectBaseCurrency { get; set; }

    /// <summary><see cref="RequestStatus"/>.</summary>
    public string Status { get; set; } = RequestStatus.Pending;

    public Guid SubmittedBy { get; set; }

    public string SubmittedByNameEn { get; set; } = "";

    public string SubmittedByNameAr { get; set; } = "";

    public DateTimeOffset SubmittedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>The position of the step that waits, or null once the request is finished.</summary>
    public int? CurrentPosition { get; set; }

    public string? SubmitComment { get; set; }

    /// <summary>The comment of the decision that ended it (the rejection's reason).</summary>
    public string? DecisionComment { get; set; }
}

/// <summary>A step of one request, copied from the rule when it was sent: editing the rule never changes a request in flight.</summary>
public sealed class RequestStep : TenantEntity
{
    public Guid RequestId { get; set; }

    public int Position { get; set; }

    public string StepName { get; set; } = "";

    public string Mode { get; set; } = StepModes.Any;

    /// <summary><see cref="StepStatuses"/>.</summary>
    public string Status { get; set; } = StepStatuses.Waiting;

    /// <summary>The approvers the rule named, as sent (a JSON array of {kind, id}); roles are resolved to people when the step starts.</summary>
    public string Approvers { get; set; } = "[]";
}

public static class StepStatuses
{
    public const string Waiting = "waiting";
    public const string Active = "active";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Released = "released";
    public static readonly IReadOnlyList<string> All = [Waiting, Active, Approved, Rejected, Released];
}

/// <summary>What one person is asked to decide in one step.</summary>
public sealed class RequestTask : TenantEntity
{
    public Guid RequestId { get; set; }

    public Guid StepId { get; set; }

    /// <summary>The person asked.</summary>
    public Guid UserId { get; set; }

    /// <summary>The role that led to them, or null when they were named.</summary>
    public Guid? ViaRoleId { get; set; }

    /// <summary><see cref="TaskStatuses"/>.</summary>
    public string Status { get; set; } = TaskStatuses.Open;

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Who decided: <see cref="UserId"/>, or the person who stood in for them.</summary>
    public Guid? DecidedBy { get; set; }

    public string? Comment { get; set; }
}

public static class TaskStatuses
{
    public const string Open = "open";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    /// <summary>Not needed any more (another approver decided, the request was called back).</summary>
    public const string Released = "released";
    public static readonly IReadOnlyList<string> All = [Open, Approved, Rejected, Released];
}

/// <summary>One line of a request's history, as the request's page lists it.</summary>
public sealed class RequestEvent : TenantEntity
{
    public Guid RequestId { get; set; }

    /// <summary><see cref="EventKinds"/>.</summary>
    public string Kind { get; set; } = "";

    public Guid? ActorId { get; set; }

    /// <summary>When the actor stood in for someone, who.</summary>
    public Guid? OnBehalfOf { get; set; }

    public int? StepPosition { get; set; }

    public string? Comment { get; set; }
}

public static class EventKinds
{
    public const string Submitted = "submitted";
    public const string AutoApproved = "autoApproved";
    public const string StepStarted = "stepStarted";
    public const string Approved = "approved";
    public const string StepApproved = "stepApproved";
    public const string Rejected = "rejected";
    public const string Recalled = "recalled";
    public const string NoApprover = "noApprover";
    public const string Completed = "completed";

    public static readonly IReadOnlyList<string> All = [Submitted, AutoApproved, StepStarted, Approved, StepApproved, Rejected, Recalled, NoApprover, Completed];
}

/// <summary>A person's approvals handed to a colleague for a while.</summary>
public sealed class ApprovalDelegation : TenantEntity
{
    public Guid FromUserId { get; set; }

    public Guid ToUserId { get; set; }

    public DateOnly StartsOn { get; set; }

    public DateOnly EndsOn { get; set; }

    public bool IsEnabled { get; set; } = true;

    public string? Note { get; set; }
}

/// <summary>The demo kind of record: a purchase request with an amount, to exercise approvals until business modules arrive.</summary>
public sealed class DemoRequest : TenantEntity
{
    /// <summary>The record kind key (<see cref="ApprovableType.Key"/>).</summary>
    public const string RecordType = "approvals.demo_requests";

    public string Title { get; set; } = "";

    public string? Note { get; set; }

    public Money Total { get; set; }

    /// <summary><see cref="DemoStatuses"/>.</summary>
    public string Status { get; set; } = DemoStatuses.Draft;

    public Guid RequestedBy { get; set; }
}

public static class DemoStatuses
{
    public const string Draft = "draft";
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public static readonly IReadOnlyList<string> All = [Draft, Pending, Approved, Rejected];

    /// <summary>A request can be changed or sent in these states.</summary>
    public static bool IsEditable(string status) => status is Draft or Rejected;
}

public static class ApprovalKinds
{
    public const string Requested = "approvals.requested";
    public const string Decided = "approvals.decided";
    public const string Recalled = "approvals.recalled";
    public const string Delegated = "approvals.delegated";
}

public sealed class ApprovalsDbContext(DbContextOptions<ApprovalsDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "approvals";

    public const int NameLength = 120;
    public const int TypeLength = 72;
    public const int TitleLength = 300;
    public const int CommentLength = 1000;
    public const int NoteLength = 500;
    public const int MaxSteps = 10;
    public const int MaxApproversPerStep = 25;

    protected override string Schema => SchemaName;

    public DbSet<ApprovalRule> Rules => Set<ApprovalRule>();
    public DbSet<RuleStep> RuleSteps => Set<RuleStep>();
    public DbSet<RuleApprover> RuleApprovers => Set<RuleApprover>();
    public DbSet<ApprovalRequest> Requests => Set<ApprovalRequest>();
    public DbSet<RequestStep> RequestSteps => Set<RequestStep>();
    public DbSet<RequestTask> Tasks => Set<RequestTask>();
    public DbSet<RequestEvent> Events => Set<RequestEvent>();
    public DbSet<ApprovalDelegation> Delegations => Set<ApprovalDelegation>();
    public DbSet<DemoRequest> DemoRequests => Set<DemoRequest>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApprovalRule>(e =>
        {
            e.ToTable("rules", t =>
            {
                t.HasCheckConstraint("ck_rules_condition", "condition_kind IN ('always', 'amountAtLeast', 'amountAbove')");
                t.HasCheckConstraint("ck_rules_threshold", "(condition_kind = 'always' AND threshold_value IS NULL AND (kept_threshold_value IS NULL) = (threshold_currency IS NULL) AND (kept_threshold_value IS NULL OR kept_threshold_value >= 0)) OR (condition_kind <> 'always' AND threshold_value >= 0 AND threshold_currency IS NOT NULL AND kept_threshold_value IS NULL)");
                t.HasCheckConstraint("ck_rules_priority", "priority BETWEEN 1 AND 9999");
            });
            e.Property(x => x.Name).HasMaxLength(NameLength);
            e.Property(x => x.RecordType).HasMaxLength(TypeLength);
            e.Property(x => x.ConditionKind).HasMaxLength(16);
            e.Property(x => x.ThresholdValue).HasPrecision(Money.BaseAmountPrecision, Money.BaseAmountScale);
            e.Property(x => x.ThresholdCurrency).HasColumnType("char(3)").IsFixedLength().HasMaxLength(3);
            e.Property(x => x.KeptThresholdValue).HasPrecision(Money.BaseAmountPrecision, Money.BaseAmountScale);
            e.Property(x => x.Note).HasMaxLength(NoteLength);
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.IsEnabled, x.Priority });
            e.HasIndex(x => new { x.TenantId, x.Name, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.Id });
            e.HasIndex(x => new { x.TenantId, x.IsEnabled, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Priority, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ConditionKind, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ThresholdValue, x.Id });
            e.HasIndex(x => new { x.Name, x.RecordType }, "ix_rules_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops");
        });

        modelBuilder.Entity<RuleStep>(e =>
        {
            e.ToTable("rule_steps", t =>
            {
                t.HasCheckConstraint("ck_rule_steps_mode", "mode IN ('any', 'all')");
                t.HasCheckConstraint("ck_rule_steps_position", "position BETWEEN 1 AND 10");
            });
            e.Property(x => x.StepName).HasMaxLength(NameLength);
            e.Property(x => x.Mode).HasMaxLength(3);
            e.HasIndex(x => new { x.TenantId, x.RuleId, x.Position }).IsUnique();
            e.HasOne<ApprovalRule>().WithMany().HasForeignKey(x => new { x.TenantId, x.RuleId }).HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RuleApprover>(e =>
        {
            e.ToTable("rule_approvers", t => t.HasCheckConstraint("ck_rule_approvers_kind", "approver_kind IN ('role', 'user')"));
            e.Property(x => x.ApproverKind).HasMaxLength(4);
            e.HasIndex(x => new { x.TenantId, x.StepId, x.ApproverKind, x.ApproverId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ApproverKind, x.ApproverId });
            e.HasOne<RuleStep>().WithMany().HasForeignKey(x => new { x.TenantId, x.StepId }).HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalRequest>(e =>
        {
            e.ToTable("requests", t =>
            {
                t.HasCheckConstraint("ck_requests_status", "status IN ('pending', 'approved', 'rejected', 'recalled')");
                t.HasCheckConstraint("ck_requests_subject", "(subject_amount IS NULL AND subject_currency IS NULL AND subject_exchange_rate IS NULL AND subject_base_amount IS NULL AND subject_base_currency IS NULL) OR (subject_amount IS NOT NULL AND subject_currency IS NOT NULL AND subject_exchange_rate > 0 AND subject_base_amount IS NOT NULL AND subject_base_currency IS NOT NULL)");
                t.HasCheckConstraint("ck_requests_finished", "(status = 'pending' AND decided_at IS NULL) OR (status <> 'pending' AND decided_at IS NOT NULL AND current_position IS NULL)");
            });
            e.Property(x => x.RuleName).HasMaxLength(NameLength);
            e.Property(x => x.RecordType).HasMaxLength(TypeLength);
            e.Property(x => x.RecordTitleEn).HasMaxLength(TitleLength);
            e.Property(x => x.RecordTitleAr).HasMaxLength(TitleLength);
            e.Property(x => x.SubjectAmount).HasPrecision(Money.AmountPrecision, Money.AmountScale);
            e.Property(x => x.SubjectCurrency).HasColumnType("char(3)").IsFixedLength().HasMaxLength(3);
            e.Property(x => x.SubjectExchangeRate).HasPrecision(Money.RatePrecision, Money.RateScale);
            e.Property(x => x.SubjectBaseAmount).HasPrecision(Money.BaseAmountPrecision, Money.BaseAmountScale);
            e.Property(x => x.SubjectBaseCurrency).HasColumnType("char(3)").IsFixedLength().HasMaxLength(3);
            e.Property(x => x.Status).HasMaxLength(10);
            e.Property(x => x.SubmittedByNameEn).HasMaxLength(NameLength);
            e.Property(x => x.SubmittedByNameAr).HasMaxLength(NameLength);
            e.Property(x => x.SubmitComment).HasMaxLength(CommentLength);
            e.Property(x => x.DecisionComment).HasMaxLength(CommentLength);
            // One waiting request per record: the lock, kept by the database.
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.RecordId }, "ux_requests_pending").IsUnique().HasFilter("status = 'pending'");
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.RecordId, x.SubmittedAt });
            e.HasIndex(x => new { x.TenantId, x.SubmittedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Status, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RecordTitleEn, x.Id });
            e.HasIndex(x => new { x.TenantId, x.SubjectBaseAmount, x.Id });
            e.HasIndex(x => new { x.TenantId, x.DecidedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.SubmittedBy, x.Id });
            e.HasIndex(x => new { x.TenantId, x.SubmittedByNameEn, x.Id });
            e.HasIndex(x => new { x.RecordTitleEn, x.RecordTitleAr, x.SubmittedByNameEn, x.SubmittedByNameAr }, "ix_requests_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops");
        });

        modelBuilder.Entity<RequestStep>(e =>
        {
            e.ToTable("request_steps", t =>
            {
                t.HasCheckConstraint("ck_request_steps_mode", "mode IN ('any', 'all')");
                t.HasCheckConstraint("ck_request_steps_status", "status IN ('waiting', 'active', 'approved', 'rejected', 'released')");
            });
            e.Property(x => x.StepName).HasMaxLength(NameLength);
            e.Property(x => x.Mode).HasMaxLength(3);
            e.Property(x => x.Status).HasMaxLength(8);
            e.Property(x => x.Approvers).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.RequestId, x.Position }).IsUnique();
            e.HasOne<ApprovalRequest>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestId }).HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RequestTask>(e =>
        {
            e.ToTable("request_tasks", t =>
            {
                t.HasCheckConstraint("ck_request_tasks_status", "status IN ('open', 'approved', 'rejected', 'released')");
                t.HasCheckConstraint("ck_request_tasks_decided", "(status IN ('approved', 'rejected') AND decided_at IS NOT NULL AND decided_by IS NOT NULL) OR status IN ('open', 'released')");
            });
            e.Property(x => x.Status).HasMaxLength(8);
            e.Property(x => x.Comment).HasMaxLength(CommentLength);
            e.HasIndex(x => new { x.TenantId, x.RequestId, x.StepId, x.UserId }).IsUnique();
            // The inbox: a person's open tasks.
            e.HasIndex(x => new { x.TenantId, x.UserId, x.Status });
            e.HasOne<ApprovalRequest>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestId }).HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<RequestStep>().WithMany().HasForeignKey(x => new { x.TenantId, x.StepId }).HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RequestEvent>(e =>
        {
            e.ToTable("request_events", t => t.HasCheckConstraint("ck_request_events_kind", "kind IN ('submitted', 'autoApproved', 'stepStarted', 'approved', 'stepApproved', 'rejected', 'recalled', 'noApprover', 'completed')"));
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(CommentLength);
            e.HasIndex(x => new { x.TenantId, x.RequestId, x.CreatedAt, x.Id });
            e.HasOne<ApprovalRequest>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestId }).HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalDelegation>(e =>
        {
            e.ToTable("delegations", t =>
            {
                t.HasCheckConstraint("ck_delegations_dates", "ends_on >= starts_on AND ends_on - starts_on <= 366");
                t.HasCheckConstraint("ck_delegations_people", "from_user_id <> to_user_id");
            });
            e.Property(x => x.Note).HasMaxLength(NoteLength);
            e.HasIndex(x => new { x.TenantId, x.ToUserId, x.IsEnabled, x.StartsOn, x.EndsOn });
            e.HasIndex(x => new { x.TenantId, x.FromUserId, x.StartsOn, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ToUserId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.EndsOn, x.Id });
            e.HasIndex(x => new { x.TenantId, x.IsEnabled, x.Id });
            e.HasIndex(x => new { x.TenantId, x.StartsOn, x.Id });
            e.HasIndex(x => x.Note, "ix_delegations_search").HasMethod("gin").HasOperators("gin_trgm_ops");
        });

        modelBuilder.Entity<DemoRequest>(e =>
        {
            e.ToTable("demo_requests", t => t.HasCheckConstraint("ck_demo_requests_status", "status IN ('draft', 'pending', 'approved', 'rejected')"));
            e.Property(x => x.Title).HasMaxLength(TitleLength);
            e.Property(x => x.Note).HasMaxLength(NoteLength);
            e.Property(x => x.Status).HasMaxLength(8);
            e.MoneyProperty(x => x.Total, "total");
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Title, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Status, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RequestedBy, x.Id });
            e.HasIndex(x => x.Title, "ix_demo_requests_search").HasMethod("gin").HasOperators("gin_trgm_ops");
        });
    }
}

internal sealed class ApprovalsDbContextDesignFactory : IDesignTimeDbContextFactory<ApprovalsDbContext>
{
    public ApprovalsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ApprovalsDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", ApprovalsDbContext.SchemaName);
        return new ApprovalsDbContext(options.Options);
    }
}

/// <summary>The demo purchase requests' part of the full tenant export (p14): the amount as stored, with its currency, the rate used and
/// the base-currency amount (CLAUDE.md rule 2), which the generic entity export leaves out (a money value is not a plain column).</summary>
internal static class ApprovalsExport
{
    public static readonly IReadOnlyList<string> Columns =
        ["id", "title", "note", "totalAmount", "totalCurrency", "totalExchangeRate", "totalBaseAmount", "totalBaseCurrency", "totalStated", "status", "requestedBy", "createdAt", "createdBy", "updatedAt", "updatedBy"];

    public static Erp.Kernel.ImportExport.ExportRecordType DemoRequests { get; } = new("approvals.demo_requests", "approvals.export.demoRequests", Columns, RowsAsync);

    private static async IAsyncEnumerable<Erp.Kernel.ImportExport.ExportRecord> RowsAsync(IServiceProvider services, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ApprovalsDbContext>();
        var last = Guid.Empty;
        while (true)
        {
            var page = await db.DemoRequests.AsNoTracking().Where(d => d.Id.CompareTo(last) > 0).OrderBy(d => d.Id).Take(1000).ToListAsync(cancellationToken);
            if (page.Count == 0)
            {
                yield break;
            }
            foreach (var d in page)
            {
                yield return new Erp.Kernel.ImportExport.ExportRecord(d.Id,
                    [d.Id, d.Title, d.Note, d.Total.Amount, d.Total.Currency, d.Total.ExchangeRate, d.Total.BaseAmount, d.Total.BaseCurrency, d.Total.IsStated, d.Status, d.RequestedBy, d.CreatedAt, d.CreatedBy, d.UpdatedAt, d.UpdatedBy]);
            }
            last = page[^1].Id;
        }
    }
}
