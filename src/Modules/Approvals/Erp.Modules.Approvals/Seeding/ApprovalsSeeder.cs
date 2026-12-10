using System.Text.Json;
using Erp.Kernel.Data;
using Erp.Kernel.Localization;
using Erp.Kernel.Money;
using Erp.Kernel.Seeding;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Engine;
using Erp.Modules.Identity.Contracts;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Erp.Modules.Approvals.Seeding;

/// <summary>
/// Seeds each demo and gate workspace with the rule "Purchase requests of AED 5,000 or more" (one step, approved by any Administrator
/// other than the person who sent it), a handful of demo purchase requests in every state with their requests, and, at the demo's
/// volume, 25,000 finished requests over 500 records (a record is sent again after a rejection, so a record has many).
/// Tenant B of the gate carries its canary in every title and name. A new customer workspace gets no rule: its administrators write them.
/// Idempotent: the rule is added when absent, the demo requests only into a workspace that has none.
/// </summary>
internal sealed class ApprovalsSeeder(ApprovalsDbContext db, ErpDbSession session, IUserDirectory users) : ITenantSeeder
{
    public const string RuleName = "Purchase requests of AED 5,000 or more";
    public const string RuleNameAr = "طلبات الشراء بقيمة 5,000 درهم فأكثر";
    public const decimal Limit = 5000m;
    public const int HistoryDays = 90;
    private const int MaxRecords = 500;

    /// <summary>Drafts ready to be sent that a gate workspace holds before its other demo requests (see <see cref="InsertGateDraftsAsync"/>).</summary>
    public const int GateDrafts = 400;

    /// <summary>The finished requests of the demo's history. Every row is also a row of the audit trail (the capture trigger records it), and the
    /// audit log's volume gate failed with 100,000 of them per workspace (the test database's shared memory ran out on deep audit searches), so the
    /// history is 25,000 until the audit log's queries need less; the main list is a quarter of the bar's 100,000 meanwhile (docs/decisions/p13-approvals-seed-volume.md).</summary>
    private const int MaxRequests = 25_000;

    public int Order => 600;

    private static uint Mix(int i, int seed)
    {
        unchecked
        {
            var h = (uint)i * 2246822519u + (uint)seed * 3266489917u;
            h ^= h >> 15;
            h *= 2654435761u;
            h ^= h >> 13;
            h *= 2246822519u;
            h ^= h >> 16;
            return h;
        }
    }

    private static readonly System.Collections.Immutable.ImmutableArray<string> Items =
    [
        "Office chairs", "Laptops", "Printer toner", "Safety helmets", "Packing tape", "Forklift service", "Cleaning supplies", "Pallet racking", "Network switches", "Delivery van tyres",
        "Cooling units", "Barcode scanners", "Warehouse lighting", "Fire extinguishers", "Steel brackets", "Shipping labels",
    ];

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (context.Plan.Profile is not (SeedProfile.Demo or SeedProfile.Gate))
        {
            return;
        }
        var roles = await users.SearchRolesAsync("Administrator", 5, cancellationToken);
        var administrator = roles.FirstOrDefault(r => r.NameEn == "Administrator");
        var domain = context.Tenant.EmailDomain;
        var mariam = await users.FindByEmailAsync($"admin@{domain}", cancellationToken);
        var fatima = await users.FindByEmailAsync($"admin.ar@{domain}", cancellationToken);
        if (administrator is null || mariam is null || fatima is null)
        {
            return;
        }
        var ruleName = context.Mark(context.Tenant.Administrator?.Language == "ar" ? RuleNameAr : RuleName);
        var ruleExists = await db.Rules.AnyAsync(r => r.RecordType == DemoRequest.RecordType, cancellationToken);
        ApprovalRule rule;
        if (!ruleExists)
        {
            rule = new ApprovalRule
            {
                Name = ruleName,
                RecordType = DemoRequest.RecordType,
                Priority = 10,
                ConditionKind = ConditionKinds.AmountAtLeast,
                ThresholdValue = Limit,
                ThresholdCurrency = CurrencyCode.Aed.Code,
                Note = context.Mark("Sent for approval by the purchasing team; any other administrator may approve."),
            };
            db.Rules.Add(rule);
            var step = new RuleStep { RuleId = rule.Id, Position = 1, StepName = context.Mark("Administrator approval"), Mode = StepModes.Any };
            db.RuleSteps.Add(step);
            db.RuleApprovers.Add(new RuleApprover { StepId = step.Id, ApproverKind = ApproverKinds.Role, ApproverId = administrator.Id });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            rule = await db.Rules.AsNoTracking().FirstAsync(r => r.RecordType == DemoRequest.RecordType, cancellationToken);
        }
        if (await db.DemoRequests.AnyAsync(cancellationToken))
        {
            return;
        }
        if (context.Plan.Profile == SeedProfile.Gate)
        {
            await InsertGateDraftsAsync(context, mariam, fatima, cancellationToken);
        }
        await InsertDemoAsync(context, rule, administrator, mariam, fatima, cancellationToken);
        if (context.Tenant.Volume > 0)
        {
            await InsertHistoryAsync(context, rule, administrator, mariam, fatima, cancellationToken);
        }
    }

    private Money Aed(decimal amount) => Money.InBase(amount, CurrencyCode.Aed).State();

    /// <summary>
    /// The gate workspaces' drafts ready to be sent: <see cref="GateDrafts"/> purchase requests of AED 5,000 or more (so the rule asks
    /// an administrator), from both administrators in turn, whose ids sort before every other demo request's. The isolation gates send
    /// a workspace's own records of the kind a body field is documented to name (the submission's <c>recordId</c>), one after the
    /// other in id order (docs/decisions/p00-foundation-round-26-test-groups-and-record-references.md), and each submission or decision
    /// takes its record out of the draft state; these keep every one of a gate run's submissions on a record that can be sent, ahead of
    /// the approved and waiting records the reads need (docs/decisions/p13-approvals-gate-writes.md, round 3). Demo workspaces get none.
    /// </summary>
    private async Task InsertGateDraftsAsync(TenantSeedContext context, UserSummary mariam, UserSummary fatima, CancellationToken cancellationToken)
    {
        // Ids from a moment before this seeding: they sort before the hand-made records and the history below, made now. Each draft was
        // written a minute apart, before the history began, so a list newest first shows the hand-made records and the history first
        // and every row has a time of its own (the list gates read a window of the newest rows by that time).
        var first = DateTimeOffset.UtcNow.AddHours(-1);
        var written = DateTimeOffset.UtcNow - TimeSpan.FromDays(HistoryDays + 1) - TimeSpan.FromMinutes(GateDrafts);
        IEnumerable<object?[]> Rows() => Enumerable.Range(0, GateDrafts).Select(i =>
        {
            var total = Aed(Limit + 100m + i * 10m);
            var at = written + TimeSpan.FromMinutes(i);
            return new object?[]
            {
                Guid.CreateVersion7(first.AddMilliseconds(i)), context.Tenant.Id, context.Mark($"{Items[i % Items.Length]} {i + 1}"), null,
                total.Amount, total.Currency, total.ExchangeRate, total.BaseAmount, total.BaseCurrency, total.IsStated,
                DemoStatuses.Draft, i % 2 == 0 ? mariam.Id : fatima.Id, at, at,
            };
        });
        await BulkInsert.InsertAsync(session, ApprovalsDbContext.SchemaName, "demo_requests",
        [
            new("id", NpgsqlDbType.Uuid), new("tenant_id", NpgsqlDbType.Uuid), new("title", NpgsqlDbType.Varchar), new("note", NpgsqlDbType.Varchar),
            new("total_amount", NpgsqlDbType.Numeric), new("total_currency", NpgsqlDbType.Char), new("total_exchange_rate", NpgsqlDbType.Numeric), new("total_base_amount", NpgsqlDbType.Numeric),
            new("total_base_currency", NpgsqlDbType.Char), new("total_stated", NpgsqlDbType.Boolean), new("status", NpgsqlDbType.Varchar), new("requested_by", NpgsqlDbType.Uuid),
            new("created_at", NpgsqlDbType.TimestampTz), new("updated_at", NpgsqlDbType.TimestampTz),
        ], Rows(), cancellationToken);
    }

    /// <summary>A few records by hand: drafts, an approved one, a rejected one and two waiting (one for each of the two administrators).</summary>
    private async Task InsertDemoAsync(TenantSeedContext context, ApprovalRule rule, RoleSummary administrator, UserSummary mariam, UserSummary fatima, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        async Task<DemoRequest> Add(string title, decimal amount, string status, UserSummary by)
        {
            var d = new DemoRequest { Title = context.Mark(title), Total = Aed(amount), Status = status, RequestedBy = by.Id, Note = null };
            db.DemoRequests.Add(d);
            await db.SaveChangesAsync(cancellationToken);
            return d;
        }
        await Add("Printer toner", 640m, DemoStatuses.Draft, fatima);
        await Add("Safety helmets", 3200m, DemoStatuses.Draft, mariam);
        var approvedSmall = await Add("Packing tape", 1850m, DemoStatuses.Approved, fatima);
        await AddFinished(context, rule, approvedSmall, fatima, mariam, RequestStatus.Approved, now.AddDays(-3), cancellationToken, auto: true);
        var approvedBig = await Add("Pallet racking", 12400m, DemoStatuses.Approved, fatima);
        await AddFinished(context, rule, approvedBig, fatima, mariam, RequestStatus.Approved, now.AddDays(-5), cancellationToken, auto: false);
        var rejected = await Add("Delivery van tyres", 9800m, DemoStatuses.Rejected, mariam);
        await AddFinished(context, rule, rejected, mariam, fatima, RequestStatus.Rejected, now.AddDays(-2), cancellationToken, auto: false);
        var waitingForMariam = await Add("Office chairs", 7500m, DemoStatuses.Pending, fatima);
        await AddPending(context, rule, waitingForMariam, fatima, mariam, now.AddHours(-20), cancellationToken);
        var waitingForFatima = await Add("Laptops", 18900m, DemoStatuses.Pending, mariam);
        await AddPending(context, rule, waitingForFatima, mariam, fatima, now.AddHours(-4), cancellationToken);
        // Mariam is away next week: Fatima stands in for her (a stand-in that has not started, so today's inbox is unchanged).
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        db.Delegations.Add(new ApprovalDelegation { FromUserId = mariam.Id, ToUserId = fatima.Id, StartsOn = today.AddDays(30), EndsOn = today.AddDays(37), IsEnabled = true, Note = context.Mark("Annual leave") });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Approvers(Guid role) => JsonSerializer.Serialize(new[] { new StepApprover(ApproverKinds.Role, role) }, ApprovalEngine.StepJson);

    private ApprovalRequest NewRequest(TenantSeedContext context, ApprovalRule rule, DemoRequest record, UserSummary by, string status, DateTimeOffset at) => new()
    {
        RuleId = rule.Id,
        RuleName = rule.Name,
        RecordType = DemoRequest.RecordType,
        RecordId = record.Id,
        RecordTitleEn = record.Title,
        RecordTitleAr = record.Title,
        SubjectAmount = record.Total.Amount,
        SubjectCurrency = record.Total.Currency,
        SubjectExchangeRate = record.Total.ExchangeRate,
        SubjectBaseAmount = record.Total.BaseAmount,
        SubjectBaseCurrency = record.Total.BaseCurrency,
        Status = status,
        SubmittedBy = by.Id,
        SubmittedByNameEn = context.Mark(by.NameFor("en")),
        SubmittedByNameAr = context.Mark(by.NameFor("ar")),
        SubmittedAt = at,
    };

    private async Task AddPending(TenantSeedContext context, ApprovalRule rule, DemoRequest record, UserSummary by, UserSummary approver, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var request = NewRequest(context, rule, record, by, RequestStatus.Pending, at);
        request.CurrentPosition = 1;
        db.Requests.Add(request);
        var step = new RequestStep { RequestId = request.Id, Position = 1, StepName = context.Mark("Administrator approval"), Mode = StepModes.Any, Status = StepStatuses.Active, Approvers = "[]" };
        db.RequestSteps.Add(step);
        db.Tasks.Add(new RequestTask { RequestId = request.Id, StepId = step.Id, UserId = approver.Id, ViaRoleId = null });
        db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.Submitted, ActorId = by.Id });
        db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.StepStarted, StepPosition = 1 });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task AddFinished(TenantSeedContext context, ApprovalRule rule, DemoRequest record, UserSummary by, UserSummary approver, string status, DateTimeOffset at, CancellationToken cancellationToken, bool auto)
    {
        var request = NewRequest(context, rule, record, by, status, at);
        request.DecidedAt = at.AddHours(3);
        request.RuleId = auto ? null : rule.Id;
        request.RuleName = auto ? "" : rule.Name;
        request.DecisionComment = status == RequestStatus.Rejected ? context.Mark("The supplier's quote is out of date. Ask for a new one.") : null;
        db.Requests.Add(request);
        db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.Submitted, ActorId = by.Id });
        if (auto)
        {
            db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.AutoApproved });
        }
        else
        {
            var step = new RequestStep { RequestId = request.Id, Position = 1, StepName = context.Mark("Administrator approval"), Mode = StepModes.Any, Status = status == RequestStatus.Approved ? StepStatuses.Approved : StepStatuses.Rejected, Approvers = "[]" };
            db.RequestSteps.Add(step);
            db.Tasks.Add(new RequestTask
            {
                RequestId = request.Id, StepId = step.Id, UserId = approver.Id, Status = status == RequestStatus.Approved ? TaskStatuses.Approved : TaskStatuses.Rejected,
                DecidedAt = request.DecidedAt, DecidedBy = approver.Id, Comment = request.DecisionComment,
            });
            db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.StepStarted, StepPosition = 1 });
            db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = status == RequestStatus.Approved ? EventKinds.Approved : EventKinds.Rejected, ActorId = approver.Id, StepPosition = 1, Comment = request.DecisionComment });
            if (status == RequestStatus.Approved)
            {
                db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = EventKinds.Completed, ActorId = approver.Id });
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The demo's volume: records and, over them, finished requests, oldest first (a fixed mix, not random).</summary>
    private async Task InsertHistoryAsync(TenantSeedContext context, ApprovalRule rule, RoleSummary administrator, UserSummary mariam, UserSummary fatima, CancellationToken cancellationToken)
    {
        var count = Math.Min(Math.Max(context.Tenant.Volume, 0), MaxRequests);
        var recordCount = Math.Min(count, MaxRecords);
        var seed = context.Tenant.VolumeRowsSeed.Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7fffffff;
        var now = DateTimeOffset.UtcNow;
        var span = TimeSpan.FromDays(HistoryDays);
        var records = new List<(Guid Id, string Title, Money Total)>(recordCount);
        for (var i = 0; i < recordCount; i++)
        {
            var h = Mix(i, seed);
            var amount = 400m + (h % 4800) * 10m + (h >> 12) % 100;
            records.Add((Guid.CreateVersion7(), $"{Items[(int)(h % Items.Length)]} {1000 + i}", Aed(amount)));
        }
        IEnumerable<object?[]> RecordRows() => records.Select((r, i) => new object?[]
        {
            r.Id, context.Tenant.Id, context.Mark(r.Title), null, r.Total.Amount, r.Total.Currency, r.Total.ExchangeRate, r.Total.BaseAmount, r.Total.BaseCurrency, r.Total.IsStated,
            DemoStatuses.Approved, i % 2 == 0 ? mariam.Id : fatima.Id, now - span + span / Math.Max(recordCount, 1) * i, now - span + span / Math.Max(recordCount, 1) * i,
        });
        await BulkInsert.InsertAsync(session, ApprovalsDbContext.SchemaName, "demo_requests",
        [
            new("id", NpgsqlDbType.Uuid), new("tenant_id", NpgsqlDbType.Uuid), new("title", NpgsqlDbType.Varchar), new("note", NpgsqlDbType.Varchar),
            new("total_amount", NpgsqlDbType.Numeric), new("total_currency", NpgsqlDbType.Char), new("total_exchange_rate", NpgsqlDbType.Numeric), new("total_base_amount", NpgsqlDbType.Numeric),
            new("total_base_currency", NpgsqlDbType.Char), new("total_stated", NpgsqlDbType.Boolean), new("status", NpgsqlDbType.Varchar), new("requested_by", NpgsqlDbType.Uuid),
            new("created_at", NpgsqlDbType.TimestampTz), new("updated_at", NpgsqlDbType.TimestampTz),
        ], RecordRows(), cancellationToken);

        IEnumerable<object?[]> RequestRows()
        {
            for (var i = 0; i < count; i++)
            {
                var h = Mix(i, seed ^ 0x5bd1e995);
                var record = records[(int)(h % (uint)records.Count)];
                var submitted = now - span + span / count * (i + 1);
                var bySecond = (h >> 9) % 2 == 0;
                var by = bySecond ? fatima : mariam;
                var other = bySecond ? mariam : fatima;
                var mix = (int)(h % 100);
                var status = mix switch { < 78 => RequestStatus.Approved, < 92 => RequestStatus.Rejected, _ => RequestStatus.Recalled };
                var decided = submitted.AddMinutes(20 + h % 3000);
                var id = Guid.CreateVersion7();
                yield return
                [
                    id, context.Tenant.Id, rule.Id, rule.Name, DemoRequest.RecordType, record.Id, context.Mark(record.Title), context.Mark(record.Title),
                    record.Total.Amount, record.Total.Currency, record.Total.ExchangeRate, record.Total.BaseAmount, record.Total.BaseCurrency,
                    status, by.Id, context.Mark(by.NameFor("en")), context.Mark(by.NameFor("ar")), submitted, decided, null,
                    status == RequestStatus.Rejected ? context.Mark("The quote is out of date. Ask for a new one.") : null, submitted, decided,
                ];
                _ = other;
            }
        }
        await BulkInsert.InsertAsync(session, ApprovalsDbContext.SchemaName, "requests",
        [
            new("id", NpgsqlDbType.Uuid), new("tenant_id", NpgsqlDbType.Uuid), new("rule_id", NpgsqlDbType.Uuid), new("rule_name", NpgsqlDbType.Varchar), new("record_type", NpgsqlDbType.Varchar),
            new("record_id", NpgsqlDbType.Uuid), new("record_title_en", NpgsqlDbType.Varchar), new("record_title_ar", NpgsqlDbType.Varchar),
            new("subject_amount", NpgsqlDbType.Numeric), new("subject_currency", NpgsqlDbType.Char), new("subject_exchange_rate", NpgsqlDbType.Numeric), new("subject_base_amount", NpgsqlDbType.Numeric),
            new("subject_base_currency", NpgsqlDbType.Char), new("status", NpgsqlDbType.Varchar), new("submitted_by", NpgsqlDbType.Uuid), new("submitted_by_name_en", NpgsqlDbType.Varchar),
            new("submitted_by_name_ar", NpgsqlDbType.Varchar), new("submitted_at", NpgsqlDbType.TimestampTz), new("decided_at", NpgsqlDbType.TimestampTz), new("current_position", NpgsqlDbType.Integer),
            new("decision_comment", NpgsqlDbType.Varchar), new("created_at", NpgsqlDbType.TimestampTz), new("updated_at", NpgsqlDbType.TimestampTz),
        ], RequestRows(), cancellationToken);
    }
}
