using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Kernel.Money;
using Erp.Kernel.Security;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Engine;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Approvals.Rules;

/// <summary>A row of the rules list (its keys are the list's column keys: <c>ruleName</c>, <c>ruleRecordType</c>, <c>conditionKind</c>, <c>thresholdValue</c>, <c>thresholdCurrency</c>, <c>rulePriority</c>).</summary>
public sealed record RuleRow(
    Guid Id,
    string RuleName,
    string RuleRecordType,
    string RecordTypeNameEn,
    string RecordTypeNameAr,
    string ConditionKind,
    string? ThresholdValue,
    string? ThresholdCurrency,
    int RulePriority,
    bool IsEnabled,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool CanUpdate);

/// <summary>A person or a role that approves a step, with the name to show.</summary>
public sealed record ApproverDto(string Kind, Guid Id, string NameEn, string NameAr, string? Email);

/// <summary>A step of a rule: <c>approvers</c> to show (names), and <c>roleIds</c> and <c>userIds</c>, the same approvers as the
/// rule form sends them back (an edit and save sends the step as read).</summary>
public sealed record RuleStepDto(int Position, string StepName, string Mode, IReadOnlyList<ApproverDto> Approvers, IReadOnlyList<Guid> RoleIds, IReadOnlyList<Guid> UserIds);

/// <summary>A rule as its form shows it.</summary>
public sealed record RuleDto(
    Guid Id,
    string RuleName,
    string RecordType,
    string RecordTypeNameEn,
    string RecordTypeNameAr,
    bool IsEnabled,
    int Priority,
    string ConditionKind,
    [property: Description("The amount a record's base-currency amount is compared with; for a rule that applies to every record, the amount it keeps unused (null when it was given none).")] string? ThresholdValue,
    string? ThresholdCurrency,
    string? Note,
    IReadOnlyList<RuleStepDto> Steps,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool CanUpdate);

/// <summary>A step of a rule as the form sends it: who approves it, as roles (everyone holding the role who may decide) and as named
/// people, together at least one and at most the step's limit.</summary>
public sealed record StepInput(
    [property: ApiExample("Finance manager"), StringLength(ApprovalsDbContext.NameLength), Description("Optional: a step left unnamed is called \"Step n\" in the language of the person saving the rule.")] string? StepName,
    [property: AllowedTextValues(StepModes.Any, StepModes.All), Description("any: one approval completes the step; all: every approver, in parallel, must approve.")] string? Mode,
    [property: Description("Roles that approve the step: everyone holding one of them who may decide.")] IReadOnlyList<Guid>? RoleIds,
    [property: Description("People who approve the step.")] IReadOnlyList<Guid>? UserIds);

/// <summary>Add or change a rule. Steps run one after the other in the order given (a rule with none says "no approval needed": a record that meets it is approved at once, which lets a rule for small amounts sit above a rule for large ones); replacing the steps never changes requests already waiting.</summary>
public sealed record SaveRuleRequest(
    [property: ApiExample("Purchase requests over 5,000"), StringLength(ApprovalsDbContext.NameLength), RegularExpression(@"^\S(.*\S)?$"), Description("Unique in the workspace; no blank at either end.")] string? RuleName,
    [property: ApiExample("approvals.demo_requests"), StringLength(ApprovalsDbContext.TypeLength)] string? RecordType,
    bool? IsEnabled,
    [property: Range(1, 9999), ApiExample("100"), Description("Rules are tried in this order, lowest first; the first whose condition a record meets applies. Left out, 100.")] int? Priority,
    [property: AllowedTextValues(ConditionKinds.Always, ConditionKinds.AmountAtLeast, ConditionKinds.AmountAbove)] string? ConditionKind,
    [property: ApiExample("5000"), Description("In the workspace's base currency; required unless the condition is always. A rule whose condition is always keeps the amount it was given (unused), so switching the condition back finds it again.")] decimal? ThresholdValue,
    [property: StringLength(ApprovalsDbContext.NoteLength)] string? Note,
    IReadOnlyList<StepInput>? Steps,
    uint? Version);

/// <summary>A kind of record that can be sent for approval.</summary>
public sealed record ApprovableRecordTypeDto(string Key, string NameEn, string NameAr, bool HasAmount, bool CanSubmit);

public sealed record ApproverChoices(IReadOnlyList<ApproverDto> People, IReadOnlyList<ApproverDto> Roles);

internal static class RuleEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/rules", List)
            .WithName("approvals.rules.list")
            .WithSummary("The workspace's approval rules, a page at a time: word search on name and kind of record, filters, sort, paging and grouping (the list query contract); in the order they are tried by default.")
            .RequirePermission(ApprovalsPermissions.RulesRead);

        group.MapGet("/rules/{id:guid}", Get)
            .WithName("approvals.rules.get")
            .WithSummary("One rule with its steps and approvers.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(ApprovalsPermissions.RulesRead);

        group.MapPost("/rules", Create)
            .WithName("approvals.rules.create")
            .WithSummary("Add a rule: which records of a kind need approval (every one, or those over an amount) and the steps that approve them.")
            .ProducesValidationProblem()
            .RequirePermission(ApprovalsPermissions.RulesCreate);

        group.MapPut("/rules/{id:guid}", Update)
            .WithName("approvals.rules.update")
            .WithSummary("Change a rule, its steps and approvers, or switch it off. Requests already waiting keep the steps they were sent with. The version is the one read.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.RulesUpdate);

        group.MapGet("/record-types", RecordTypes)
            .WithName("approvals.recordTypes.list")
            .WithSummary("The kinds of record that can be sent for approval, with whether the caller may send them.")
            .RequirePermission(ApprovalsPermissions.RulesRead);

        group.MapGet("/approvers", Approvers)
            .WithName("approvals.approvers.search")
            .WithSummary("People and roles a step can name, found by name (people also by e-mail for a caller who may read people; the first 20 of each). People's addresses are shown only to a caller who may read people.")
            .RequirePermission(ApprovalsPermissions.RulesRead);
    }

    private static async Task<Results<Ok<ListPage<RuleRow>>, ProblemHttpResult>> List(
        ApprovalsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<RuleRow>> PageAsync(ApprovalsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<ApprovalRule>(RulesList.Key).QueryAsync(db.Rules.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (RuleRow)null!);
        }
        var types = http.RequestServices.GetRequiredService<ApprovableTypes>();
        var strings = http.RequestServices.GetRequiredService<StringCatalog>();
        var can = http.RequestServices.GetRequiredService<ICurrentUser>().Has(ApprovalsPermissions.RulesUpdate);
        return result.Map(r =>
        {
            var type = types.Find(r.RecordType);
            return new RuleRow(r.Id, r.Name, r.RecordType, Label(strings, type, r.RecordType, Languages.English), Label(strings, type, r.RecordType, Languages.Arabic),
                r.ConditionKind, r.ConditionKind == ConditionKinds.Always ? null : Dec(r.ThresholdValue), r.ConditionKind == ConditionKinds.Always ? null : r.ThresholdCurrency, r.Priority, r.IsEnabled, r.UpdatedAt, r.Version, can);
        });
    }

    internal static string? Dec(decimal? value) => value?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Label(StringCatalog strings, ApprovableType? type, string key, string language) => type is null ? key : strings.Get(type.LabelKey, language);

    private static async Task<Results<Ok<RuleDto>, ProblemHttpResult>> Get(Guid id, ApprovalsDbContext db, IUserDirectory users, ApprovableTypes types, StringCatalog strings, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var rule = await db.Rules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return rule is null ? Problems.NotFound(http) : TypedResults.Ok(await ToDtoAsync(rule, db, users, types, strings, user, cancellationToken));
    }

    private static async Task<RuleDto> ToDtoAsync(ApprovalRule rule, ApprovalsDbContext db, IUserDirectory users, ApprovableTypes types, StringCatalog strings, ICurrentUser user, CancellationToken cancellationToken)
    {
        var steps = await db.RuleSteps.AsNoTracking().Where(s => s.RuleId == rule.Id).OrderBy(s => s.Position).ToListAsync(cancellationToken);
        var stepIds = steps.Select(s => s.Id).ToList();
        var approvers = await db.RuleApprovers.AsNoTracking().Where(a => stepIds.Contains(a.StepId)).ToListAsync(cancellationToken);
        var people = await users.GetAsync([.. approvers.Where(a => a.ApproverKind == ApproverKinds.User).Select(a => a.ApproverId).Distinct()], cancellationToken);
        var roles = await users.GetRolesAsync([.. approvers.Where(a => a.ApproverKind == ApproverKinds.Role).Select(a => a.ApproverId).Distinct()], cancellationToken);
        var type = types.Find(rule.RecordType);
        return new RuleDto(rule.Id, rule.Name, rule.RecordType, Label(strings, type, rule.RecordType, Languages.English), Label(strings, type, rule.RecordType, Languages.Arabic),
            rule.IsEnabled, rule.Priority, rule.ConditionKind, Dec(rule.ThresholdValue ?? rule.KeptThresholdValue), rule.ThresholdCurrency, rule.Note,
            [.. steps.Select(s =>
            {
                var named = approvers.Where(a => a.StepId == s.Id).Select(a => Describe(a.ApproverKind, a.ApproverId, people, roles, user)).OrderBy(a => a.NameEn, StringComparer.Ordinal).ThenBy(a => a.Id).ToList();
                return new RuleStepDto(s.Position, s.StepName, s.Mode, named,
                    [.. named.Where(a => a.Kind == ApproverKinds.Role).Select(a => a.Id)], [.. named.Where(a => a.Kind == ApproverKinds.User).Select(a => a.Id)]);
            })],
            rule.CreatedAt, rule.UpdatedAt, rule.Version, user.Has(ApprovalsPermissions.RulesUpdate));
    }

    internal static ApproverDto Describe(string kind, Guid id, IReadOnlyDictionary<Guid, UserSummary> people, IReadOnlyDictionary<Guid, RoleSummary> roles, ICurrentUser user)
    {
        if (kind == ApproverKinds.Role)
        {
            return roles.TryGetValue(id, out var role) ? new ApproverDto(kind, id, role.NameEn, role.NameFor("ar"), null) : new ApproverDto(kind, id, "?", "?", null);
        }
        return people.TryGetValue(id, out var person) ? new ApproverDto(kind, id, person.DisplayName, person.NameFor("ar"), PeopleShown.EmailFor(user, person)) : new ApproverDto(kind, id, "?", "?", null);
    }

    private static async Task<Results<Created<RuleDto>, ProblemHttpResult>> Create(
        SaveRuleRequest request, ApprovalsDbContext db, IUserDirectory users, ApprovableTypes types, StringCatalog strings, ICompanyDirectory companies, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var checkedRule = await CheckAsync(request, null, db, users, types, companies, http, cancellationToken);
        if (checkedRule.Problem is { } problem)
        {
            return problem;
        }
        var rule = new ApprovalRule();
        Apply(rule, request, checkedRule.BaseCurrency);
        db.Rules.Add(rule);
        ReplaceSteps(db, rule, request, strings, Languages.ForRequest(http));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/approvals/rules/{rule.Id}", await ToDtoAsync(rule, db, users, types, strings, user, cancellationToken));
    }

    private static async Task<Results<Ok<RuleDto>, ProblemHttpResult>> Update(
        Guid id, SaveRuleRequest request, ApprovalsDbContext db, IUserDirectory users, ApprovableTypes types, StringCatalog strings, ICompanyDirectory companies, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return Problems.NotFound(http);
        }
        var checkedRule = await CheckAsync(request, rule, db, users, types, companies, http, cancellationToken);
        if (checkedRule.Problem is { } problem)
        {
            return problem;
        }
        db.Entry(rule).Property(r => r.Version).OriginalValue = request.Version!.Value;
        Apply(rule, request, checkedRule.BaseCurrency);
        var oldSteps = await db.RuleSteps.Where(s => s.RuleId == id).ToListAsync(cancellationToken);
        db.RuleSteps.RemoveRange(oldSteps);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        rule = await db.Rules.SingleAsync(r => r.Id == id, cancellationToken);
        ReplaceSteps(db, rule, request, strings, Languages.ForRequest(http));
        db.Entry(rule).Property(r => r.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(rule, db, users, types, strings, user, cancellationToken));
    }

    private static void Apply(ApprovalRule rule, SaveRuleRequest request, string baseCurrency)
    {
        rule.Name = request.RuleName!.Trim();
        rule.RecordType = request.RecordType!;
        rule.IsEnabled = request.IsEnabled ?? true;
        rule.Priority = request.Priority ?? 100;
        rule.ConditionKind = request.ConditionKind!;
        // A rule for every record keeps the amount it was given apart, unused (never compared, never listed), so an edit that
        // switches the condition back to an amount finds it again.
        var threshold = request.ThresholdValue is { } given ? decimal.Round(given, Money.BaseAmountScale) : (decimal?)null;
        var always = request.ConditionKind == ConditionKinds.Always;
        rule.ThresholdValue = always ? null : threshold;
        rule.KeptThresholdValue = always ? threshold : null;
        rule.ThresholdCurrency = threshold is null ? null : baseCurrency;
        rule.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
    }

    private static void ReplaceSteps(ApprovalsDbContext db, ApprovalRule rule, SaveRuleRequest request, StringCatalog strings, string language)
    {
        var position = 0;
        foreach (var input in request.Steps!)
        {
            position++;
            // An unnamed step is called "Step n", as if the person saving had typed it in their language: the name is the
            // rule's own text from then on (requests, notifications and the history show it as written).
            var name = string.IsNullOrWhiteSpace(input.StepName) ? strings.Get("approvals.step.defaultName", language, position) : input.StepName.Trim();
            var step = new RuleStep { RuleId = rule.Id, Position = position, StepName = name, Mode = input.Mode ?? StepModes.Any };
            db.RuleSteps.Add(step);
            foreach (var roleId in (input.RoleIds ?? []).Distinct())
            {
                db.RuleApprovers.Add(new RuleApprover { StepId = step.Id, ApproverKind = ApproverKinds.Role, ApproverId = roleId });
            }
            foreach (var userId in (input.UserIds ?? []).Distinct())
            {
                db.RuleApprovers.Add(new RuleApprover { StepId = step.Id, ApproverKind = ApproverKinds.User, ApproverId = userId });
            }
        }
    }

    private sealed record Checked(ProblemHttpResult? Problem, string BaseCurrency);

    private static async Task<Checked> CheckAsync(SaveRuleRequest request, ApprovalRule? existing, ApprovalsDbContext db, IUserDirectory users, ApprovableTypes types, ICompanyDirectory companies, HttpContext http, CancellationToken cancellationToken)
    {
        var name = request.RuleName?.Trim();
        var validator = new Validator(http).Required("ruleName", name).Required("recordType", request.RecordType).Required("conditionKind", request.ConditionKind);
        validator.Must(request.Steps is not null, "steps", "required");
        if (existing is not null)
        {
            validator.Required("version", request.Version);
        }
        var type = request.RecordType is null ? null : types.Find(request.RecordType);
        if (request.RecordType is not null)
        {
            validator.Must(type is not null, "recordType", "approvalsUnknownRecordType");
        }
        if (request.ConditionKind is not null)
        {
            validator.OneOf("conditionKind", request.ConditionKind, ConditionKinds.All);
            if (request.ConditionKind != ConditionKinds.Always)
            {
                validator.Required("thresholdValue", request.ThresholdValue);
                validator.Must(type is null or { HasAmount: true }, "conditionKind", "approvalsKindHasNoAmount");
            }
        }
        validator.Must(request.Priority is null or (>= 1 and <= 9999), "priority", "approvalsPriorityRange", 1, 9999);
        // A kept amount (condition always) is checked like a used one: it may be used again.
        validator.Must(request.ThresholdValue is not { } negative || negative >= 0, "thresholdValue", "approvalsThresholdNegative");
        validator.Must(request.ThresholdValue is not { } large || large <= Money.MaxBaseAmount, "thresholdValue", "approvalsThresholdTooLarge");
        if (request.Steps is { } steps)
        {
            validator.Must(steps.Count <= ApprovalsDbContext.MaxSteps, "steps", "approvalsStepCount", ApprovalsDbContext.MaxSteps);
            for (var i = 0; i < Math.Min(steps.Count, ApprovalsDbContext.MaxSteps + 1); i++)
            {
                var step = steps[i];
                var field = $"steps[{i}]";
                validator.Must(step.StepName is null || step.StepName.Trim().Length <= ApprovalsDbContext.NameLength, field + ".stepName", "approvalsStepNameLong", ApprovalsDbContext.NameLength);
                validator.Must(step.Mode is null or StepModes.Any or StepModes.All, field + ".mode", "approvalsStepMode");
                var roleIds = (step.RoleIds ?? []).Distinct().ToList();
                var peopleIds = (step.UserIds ?? []).Distinct().ToList();
                var count = roleIds.Count + peopleIds.Count;
                validator.Must(count is >= 1 and <= ApprovalsDbContext.MaxApproversPerStep, field + ".approvers", "approvalsApproverCount", ApprovalsDbContext.MaxApproversPerStep);
                if (roleIds.Contains(Guid.Empty) || peopleIds.Contains(Guid.Empty))
                {
                    validator.Add(field + ".approvers", "approvalsApproverInvalid");
                }
                else if (count is >= 1 and <= ApprovalsDbContext.MaxApproversPerStep)
                {
                    var people = await users.GetAsync(peopleIds, cancellationToken);
                    var roles = await users.GetRolesAsync(roleIds, cancellationToken);
                    validator.Must(peopleIds.All(people.ContainsKey) && roleIds.All(roles.ContainsKey), field + ".approvers", "approvalsApproverUnknown");
                }
            }
        }
        if (validator.IsValid && name is not null)
        {
            var exists = await db.Rules.AnyAsync(r => r.Name == name && (existing == null || r.Id != existing.Id), cancellationToken);
            validator.Must(!exists, "ruleName", "approvalsRuleNameTaken");
        }
        var working = await companies.GetWorkingAsync(cancellationToken);
        var baseCurrency = working?.BaseCurrency is { } code && CurrencyCode.IsKnown(code) ? code : CurrencyCode.Aed.Code;
        return new Checked(validator.IsValid ? null : validator.ToResult(), baseCurrency);
    }

    private static Ok<IReadOnlyList<ApprovableRecordTypeDto>> RecordTypes(ApprovableTypes types, StringCatalog strings, ICurrentUser user) =>
        TypedResults.Ok<IReadOnlyList<ApprovableRecordTypeDto>>([.. types.All.Select(t => new ApprovableRecordTypeDto(t.Key, strings.Get(t.LabelKey, Languages.English), strings.Get(t.LabelKey, Languages.Arabic), t.HasAmount, user.Has(t.SubmitPermission)))]);

    private static async Task<Ok<ApproverChoices>> Approvers(string? search, IUserDirectory users, ICurrentUser user, CancellationToken cancellationToken)
    {
        var term = search?.Trim();
        if (term is { Length: > 100 })
        {
            term = term[..100];
        }
        var page = await users.SearchAsync(term, 0, 20, cancellationToken);
        var roles = await users.SearchRolesAsync(term, 20, cancellationToken);
        return TypedResults.Ok(new ApproverChoices(
            [.. page.Items.Where(u => PeopleShown.Findable(user, u, term)).Select(u => new ApproverDto(ApproverKinds.User, u.Id, u.DisplayName, u.NameFor("ar"), PeopleShown.EmailFor(user, u)))],
            [.. roles.Select(r => new ApproverDto(ApproverKinds.Role, r.Id, r.NameEn, r.NameFor("ar"), null))]));
    }
}
