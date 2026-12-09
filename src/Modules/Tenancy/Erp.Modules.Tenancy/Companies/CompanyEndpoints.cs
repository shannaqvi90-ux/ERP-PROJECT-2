using System.ComponentModel.DataAnnotations;
using Validator = Erp.Kernel.Http.Validator;
using System.Security.Cryptography;
using Erp.Kernel.Data;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Erp.Modules.Tenancy.Access;

namespace Erp.Modules.Tenancy.Companies;

/// <summary>A company as the company form shows it. <c>everyBranch</c> is false when the caller works
/// in only some of its branches: they read the company but may not change the company itself (its
/// record or logo), which every branch shares. <c>everyCompany</c> is false when the caller works in
/// only some companies of the workspace: they may not change a company code (codes are unique across
/// the workspace). <c>arabicLegalNameRequired</c> is the company's own setting that makes the
/// Arabic legal name required. <c>taxRegistrationNumber</c> is 15 digits;
/// <c>legacyTaxRegistrationNumber</c> is a number stored before that rule that does not meet it,
/// kept until the company is saved with a valid one (it is never printed). <c>canUpdate</c> and
/// <c>canAddBranch</c> say whether the caller's roles allow changing this company and adding a
/// branch to it in this company (a role given in one company counts only there).</summary>
public sealed record CompanyDto(
    Guid Id,
    string Code,
    string LegalNameEn,
    string LegalNameAr,
    string? TradeLicenceNumber,
    string? TradeLicenceAuthority,
    [property: ApiExample("100123456700003"), RegularExpression(TenancyValidation.StoredTaxNumberPattern)] string? TaxRegistrationNumber,
    string BaseCurrency,
    int FiscalYearStartMonth,
    int FiscalYearStartDay,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    Emirate? Emirate,
    string? PoBox,
    string Country,
    string? AddressAr,
    string? Phone,
    string? Email,
    string? Website,
    bool HasLogo,
    string? LogoHash,
    bool IsActive,
    int BranchCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool EveryBranch = true,
    bool EveryCompany = true,
    bool ArabicLegalNameRequired = false,
    string? LegacyTaxRegistrationNumber = null,
    bool CanUpdate = true,
    bool CanAddBranch = true);

/// <summary>A row of the companies list. <c>everyBranch</c> is false where the caller works in only
/// some of the company's branches: they may not change the company or add a branch to it.
/// <c>everyCompany</c> (the same on every row) is false when the caller works in only some companies
/// of the workspace: they may not create a company or change a company code. <c>canUpdate</c> and
/// <c>canAddBranch</c> say whether the caller's roles allow changing the company and adding a branch
/// to it there.</summary>
public sealed record CompanyRow(
    Guid Id,
    string Code,
    string LegalNameEn,
    string LegalNameAr,
    string BaseCurrency,
    string? City,
    Emirate? Emirate,
    int BranchCount,
    bool IsActive,
    uint Version,
    bool EveryBranch = true,
    bool EveryCompany = true,
    bool CanUpdate = true,
    bool CanAddBranch = true);

/// <summary>Create or change a company. The code may be left empty (one is made from the English
/// name); the legal name in English is required, the Arabic one is recommended, and required
/// while <c>arabicLegalNameRequired</c> is on (left out: off for a new company, unchanged on a
/// change). The tax registration number is 15 digits; spaces and dashes typed between them are
/// removed. On change, <c>version</c> is the version that was read.</summary>
public sealed record SaveCompanyRequest(
    [property: ApiExample("AN-DXB"), StringLength(20, MinimumLength = 2), RegularExpression(TenancyValidation.CodePattern)] string? Code,
    [property: ApiExample("Al Noor Trading LLC"), StringLength(200, MinimumLength = 1)] string? LegalNameEn,
    [property: StringLength(200)] string? LegalNameAr,
    [property: StringLength(50)] string? TradeLicenceNumber,
    [property: StringLength(100)] string? TradeLicenceAuthority,
    [property: ApiExample("100123456700003"), StringLength(TenancyValidation.TaxNumberTypedMaxLength), RegularExpression(TenancyValidation.TaxNumberPattern)] string? TaxRegistrationNumber,
    [property: ApiExample("AED"), RegularExpression("^[A-Z]{3}$")] string? BaseCurrency,
    [property: Range(1, 12)] int? FiscalYearStartMonth,
    [property: Range(1, 31)] int? FiscalYearStartDay,
    [property: StringLength(200)] string? AddressLine1,
    [property: StringLength(200)] string? AddressLine2,
    [property: StringLength(100)] string? City,
    Emirate? Emirate,
    [property: ApiExample("12345"), RegularExpression(TenancyValidation.PoBoxPattern)] string? PoBox,
    [property: ApiExample("AE"), RegularExpression("^[A-Z]{2}$")] string? Country,
    [property: StringLength(400)] string? AddressAr,
    [property: ApiExample("+971 4 123 4567"), RegularExpression(TenancyValidation.PhonePattern)] string? Phone,
    [property: ApiExample("accounts@example.ae"), StringLength(254)] string? Email,
    [property: ApiExample("https://www.example.ae"), RegularExpression(TenancyValidation.WebsitePattern)] string? Website,
    bool? IsActive,
    uint? Version,
    bool? ArabicLegalNameRequired = null);

/// <summary>A company logo: PNG, JPEG or WebP, at most 512 KB, as base64.</summary>
public sealed record UploadLogoRequest(
    [property: ApiExample("image/png"), RegularExpression("^image/(png|jpeg|webp)$")] string? ContentType,
    [property: ApiExample(CompanyLogo.ExamplePng), RegularExpression(CompanyLogo.DataPattern)] string? Data);

internal static class CompanyEndpoints
{
    public const int MaxPageSize = 200;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/companies", List)
            .WithName("tenancy.companies.list")
            .WithSummary("Companies the caller may work in, a page at a time: word search on code and legal names, filters, sort, keyset or offset paging and grouping (the list query contract); by code by default.")
            .RequirePermission(TenancyPermissions.CompaniesRead);

        group.MapGet("/companies/{id:guid}", Get)
            .WithName("tenancy.companies.get")
            .WithSummary("One company the caller may work in.")
            .RequirePermission(TenancyPermissions.CompaniesRead);

        group.MapPost("/companies", Create)
            .WithName("tenancy.companies.create")
            .WithSummary("Create a company. Only a caller who works in every company of the workspace (company codes are unique across it). The creator may work in the new company (all branches) from then on, and so may every other user who worked in every company and holds at least the creator's permissions (the workspace's other administrators keep the whole workspace).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(TenancyPermissions.CompaniesCreate);

        group.MapPut("/companies/{id:guid}", Update)
            .WithName("tenancy.companies.update")
            .WithSummary("Change a company the caller may work in, or deactivate it (isActive false). Needs every branch of the company (the record is shared by all of them); changing the code needs every company of the workspace.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(TenancyPermissions.CompaniesUpdate);

        group.MapGet("/companies/{id:guid}/logo", GetLogo)
            .WithName("tenancy.companies.logo.get")
            .WithSummary("The company's logo image (PNG, JPEG or WebP).")
            .Produces(StatusCodes.Status200OK, contentType: "image/png", additionalContentTypes: ["image/jpeg", "image/webp"])
            .Surface(SurfaceKind.File)
            .RequirePermission(TenancyPermissions.CompaniesRead);

        group.MapPut("/companies/{id:guid}/logo", PutLogo)
            .WithName("tenancy.companies.logo.put")
            .WithSummary("Replace the company's logo: PNG, JPEG or WebP, at most 512 KB, base64 in data. Needs every branch of the company.")
            .ProducesValidationProblem()
            .Surface(SurfaceKind.File)
            .RequirePermission(TenancyPermissions.CompaniesUpdate);

        group.MapDelete("/companies/{id:guid}/logo", DeleteLogo)
            .WithName("tenancy.companies.logo.delete")
            .WithSummary("Remove the company's logo. Needs every branch of the company.")
            .Surface(SurfaceKind.File)
            .RequirePermission(TenancyPermissions.CompaniesUpdate);
    }

    private static async Task<Results<Ok<ListPage<CompanyRow>>, ProblemHttpResult>> List(
        TenancyDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    /// <summary>One page of the companies list exactly as the endpoint serves it (reports print it too).</summary>
    internal static async Task<ListResult<CompanyRow>> PageAsync(TenancyDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<Company>(CompaniesList.Key).QueryAsync(ListRows(db.Companies), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (CompanyRow)null!);
        }
        var ids = result.Rows.Select(c => c.Id).ToList();
        var branches = await db.Branches.AsNoTracking().Where(b => ids.Contains(b.CompanyId))
            .GroupBy(b => b.CompanyId).Select(g => new { CompanyId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.CompanyId, g => g.Count, cancellationToken);
        var branchScope = http.RequestServices.GetRequiredService<TenancyBranchScope>();
        var session = http.RequestServices.GetRequiredService<ErpDbSession>();
        var everyCompany = await CompanyAccessRules.ScopeHoldsEveryCompanyAsync(db, session, session, cancellationToken, branchScope.WorkspaceCompanies);
        var places = http.RequestServices.GetRequiredService<ICompanyPermissions>();
        var updates = await places.CompaniesAsync(TenancyPermissions.CompaniesUpdate, cancellationToken);
        var adds = await places.CompaniesAsync(TenancyPermissions.BranchesCreate, cancellationToken);
        return result.Map(c => new CompanyRow(c.Id, c.Code, c.LegalNameEn, c.LegalNameAr, c.BaseCurrency, c.City,
            TenancyValidation.ParseEmirate(c.Emirate), branches.GetValueOrDefault(c.Id), c.IsActive, c.Version, branchScope.HoldsEveryBranch(c.Id), everyCompany,
            updates is null || updates.Contains(c.Id), adds is null || adds.Contains(c.Id)));
    }

    /// <summary>The columns a list row needs, never the logo bytes (up to 512 KB a company): a
    /// list page reads only these, and filters, sort and paging compose over the projection.</summary>
    internal static IQueryable<Company> ListRows(IQueryable<Company> companies) =>
        companies.AsNoTracking().Select(c => new Company
        {
            Id = c.Id,
            TenantId = c.TenantId,
            CompanyId = c.CompanyId,
            Code = c.Code,
            LegalNameEn = c.LegalNameEn,
            LegalNameAr = c.LegalNameAr,
            BaseCurrency = c.BaseCurrency,
            City = c.City,
            Emirate = c.Emirate,
            IsActive = c.IsActive,
            Version = c.Version,
        });

    private static async Task<Results<Ok<CompanyDto>, ProblemHttpResult>> Get(Guid id, TenancyDbContext db, TenancyBranchScope branchScope, ErpDbSession session,
        HttpContext http, CancellationToken cancellationToken)
    {
        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (company is null)
        {
            return Problems.NotFound(http);
        }
        return TypedResults.Ok(await ToDtoAsync(db, branchScope, session, http.RequestServices.GetRequiredService<ICompanyPermissions>(), company, cancellationToken));
    }

    private static async Task<Results<Created<CompanyDto>, ProblemHttpResult>> Create(
        SaveCompanyRequest request, TenancyDbContext db, ErpDbSession session, ICurrentUser caller, IUserDirectory users, TenancyBranchScope branchScope,
        HttpContext http, CancellationToken cancellationToken)
    {
        var validator = Validate(request, http, requireVersion: false)
            .ArabicLegalNameWhenRequired(request.ArabicLegalNameRequired ?? false, request.LegalNameAr);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        // Company codes are unique across the workspace: only someone who sees every company may
        // pick one, or a refusal would tell them a company they cannot see uses it. (Judged after
        // the body: the G2 gate reads a 403 to an empty body as the permission refusing it.)
        if (!await CompanyAccessRules.ScopeHoldsEveryCompanyAsync(db, session, session, cancellationToken))
        {
            return Problems.Forbidden(http, "tenancy.companyNeedsEveryCompany");
        }
        var code = TenancyValidation.NormalizeCode(request.Code);
        if (string.IsNullOrEmpty(code))
        {
            // No code typed: one is made from the name, unique among the companies in sight.
            var taken = await db.Companies.AsNoTracking().Select(c => c.Code).ToListAsync(cancellationToken);
            code = TenancyValidation.SuggestCode(request.LegalNameEn, taken, "CO");
        }
        else if (await db.Companies.AnyAsync(c => c.Code == code, cancellationToken))
        {
            return Problems.Conflict(http, "tenancy.companyCodeTaken");
        }
        var company = new Company();
        company.CompanyId = company.Id;
        Apply(company, request, code);
        // Whoever works in every company now and holds at least the creator's permissions (the
        // workspace's other administrators) works in the new one too: otherwise the first new
        // company would take the whole workspace from them, and with it the right to create
        // companies and to be managed by anyone but the creator. Users holding less are given it
        // by hand on the access screen.
        var companiesBefore = await db.Tenants.AsNoTracking().Where(t => t.Id == session.TenantId).Select(t => t.CompanyCount).SingleAsync(cancellationToken);
        var everywhere = await db.CompanyTotals.AsNoTracking().Where(t => t.CompanyCount >= companiesBefore && t.UserId != caller.UserId)
            .Select(t => t.UserId).ToListAsync(cancellationToken);
        var peers = new List<Guid>();
        foreach (var user in everywhere)
        {
            var held = await users.GetPermissionsAsync(user, cancellationToken);
            if (caller.Permissions.All(held.Contains))
            {
                peers.Add(user);
            }
        }
        // The creator works in the new company from now on; it joins this request's scope so the
        // company and the access to it can be written.
        await session.IncludeNewCompanyAsync(company.Id, cancellationToken);
        db.Companies.Add(company);
        db.CompanyAccess.Add(new UserCompanyAccess { UserId = caller.UserId, CompanyId = company.Id, AllBranches = true });
        db.CompanyAccess.AddRange(peers.Select(user => new UserCompanyAccess { UserId = user, CompanyId = company.Id, AllBranches = true }));
        await db.SaveChangesAsync(cancellationToken);
        // Other modules' defaults for the new company (its document sequences), in this transaction.
        var created = new CompanyInfo(company.Id, company.Code, company.LegalNameEn, company.LegalNameAr, company.BaseCurrency,
            company.FiscalYearStartMonth, company.FiscalYearStartDay, company.Country, company.IsActive);
        foreach (var handler in http.RequestServices.GetServices<ICompanyCreatedHandler>())
        {
            await handler.CompanyCreatedAsync(created, cancellationToken);
        }
        return TypedResults.Created($"/api/tenancy/companies/{company.Id}", await ToDtoAsync(db, branchScope, session, http.RequestServices.GetRequiredService<ICompanyPermissions>(), company, cancellationToken));
    }

    private static async Task<Results<Ok<CompanyDto>, ProblemHttpResult>> Update(
        Guid id, SaveCompanyRequest request, TenancyDbContext db, ErpDbSession session, TenancyBranchScope branchScope, HttpContext http,
        CancellationToken cancellationToken)
    {
        var validator = Validate(request, http, requireVersion: true);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var company = await db.Companies.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (company is null)
        {
            return Problems.NotFound(http);
        }
        // The permission counts only in the companies whose roles grant it.
        if (!session.PermitsCompany(company.Id))
        {
            return Problems.Forbidden(http, CompanyPermissionWriteException.Code);
        }
        // The company record is shared by every branch: someone limited to some branches reads it
        // but does not change it.
        if (!branchScope.HoldsEveryBranch(company.Id))
        {
            return Problems.Forbidden(http, "tenancy.companyNeedsEveryBranch");
        }
        // The company's own setting, as this change leaves it, may require the Arabic legal name.
        validator.ArabicLegalNameWhenRequired(request.ArabicLegalNameRequired ?? company.ArabicLegalNameRequired, request.LegalNameAr);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var code = TenancyValidation.NormalizeCode(request.Code) is { Length: > 0 } typed ? typed : company.Code;
        if (code != company.Code && !await CompanyAccessRules.ScopeHoldsEveryCompanyAsync(db, session, session, cancellationToken))
        {
            return Problems.Forbidden(http, "tenancy.companyNeedsEveryCompany");
        }
        if (code != company.Code && await db.Companies.AnyAsync(c => c.Code == code && c.Id != id, cancellationToken))
        {
            return Problems.Conflict(http, "tenancy.companyCodeTaken");
        }
        db.Entry(company).Property(c => c.Version).OriginalValue = request.Version!.Value;
        Apply(company, request, code);
        db.Entry(company).Property(c => c.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(db, branchScope, session, http.RequestServices.GetRequiredService<ICompanyPermissions>(), company, cancellationToken));
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetLogo(
        Guid id, TenancyDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var logo = await db.Companies.AsNoTracking().Where(c => c.Id == id && c.Logo != null)
            .Select(c => new { c.Logo, c.LogoContentType, c.LogoHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (logo is null)
        {
            return Problems.NotFound(http);
        }
        http.Response.Headers.ContentDisposition = "inline";
        return TypedResults.File(logo.Logo!, logo.LogoContentType, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{logo.LogoHash}\""));
    }

    private static async Task<Results<Ok<CompanyDto>, ProblemHttpResult>> PutLogo(
        Guid id, UploadLogoRequest request, TenancyDbContext db, TenancyBranchScope branchScope, ErpDbSession session, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http)
            .Required("contentType", request.ContentType)
            .OneOf("contentType", request.ContentType, CompanyLogo.ContentTypes)
            .Required("data", request.Data);
        byte[]? bytes = null;
        if (!string.IsNullOrWhiteSpace(request.Data))
        {
            bytes = CompanyLogo.Decode(request.Data);
            validator.Must(bytes is not null, "data", "tenancyLogoEncoding")
                .Must(bytes is null || bytes.Length <= CompanyLogo.MaxBytes, "data", "tenancyLogoTooLarge", CompanyLogo.MaxBytes / 1024)
                .Must(bytes is null || request.ContentType is null || CompanyLogo.Matches(bytes, request.ContentType), "data", "tenancyLogoType");
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var company = await db.Companies.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (company is null)
        {
            return Problems.NotFound(http);
        }
        if (!session.PermitsCompany(company.Id))
        {
            return Problems.Forbidden(http, CompanyPermissionWriteException.Code);
        }
        if (!branchScope.HoldsEveryBranch(company.Id))
        {
            return Problems.Forbidden(http, "tenancy.companyNeedsEveryBranch");
        }
        company.Logo = bytes;
        company.LogoContentType = request.ContentType;
        company.LogoHash = CompanyLogo.Hash(company.Id, bytes!);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(db, branchScope, session, http.RequestServices.GetRequiredService<ICompanyPermissions>(), company, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteLogo(Guid id, TenancyDbContext db, TenancyBranchScope branchScope, ErpDbSession session, HttpContext http,
        CancellationToken cancellationToken)
    {
        var company = await db.Companies.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (company is null)
        {
            return Problems.NotFound(http);
        }
        if (!session.PermitsCompany(company.Id))
        {
            return Problems.Forbidden(http, CompanyPermissionWriteException.Code);
        }
        if (!branchScope.HoldsEveryBranch(company.Id))
        {
            return Problems.Forbidden(http, "tenancy.companyNeedsEveryBranch");
        }
        if (company.Logo is not null)
        {
            company.Logo = null;
            company.LogoContentType = null;
            company.LogoHash = null;
            await db.SaveChangesAsync(cancellationToken);
        }
        return TypedResults.NoContent();
    }

    private static Validator Validate(SaveCompanyRequest request, HttpContext http, bool requireVersion)
    {
        var validator = new Validator(http)
            .Code("code", TenancyValidation.NormalizeCode(request.Code))
            .LegalNames(request.LegalNameEn, request.LegalNameAr)
            .MaxLength("tradeLicenceNumber", request.TradeLicenceNumber, 50)
            .MaxLength("tradeLicenceAuthority", request.TradeLicenceAuthority, 100)
            .TaxNumber(request.TaxRegistrationNumber)
            .Currency(TenancyValidation.Clean(request.BaseCurrency)?.ToUpperInvariant())
            .FiscalYearStart(request.FiscalYearStartMonth, request.FiscalYearStartDay)
            .Address(AddressOf(request))
            .Website(request.Website)
            .Required("isActive", request.IsActive);
        if (requireVersion)
        {
            validator.Required("version", request.Version);
        }
        return validator;
    }

    private static AddressFields AddressOf(SaveCompanyRequest r) =>
        new(r.AddressLine1, r.AddressLine2, r.City, r.Emirate, r.PoBox, TenancyValidation.Clean(r.Country)?.ToUpperInvariant(), r.AddressAr, r.Phone, r.Email);

    private static void Apply(Company company, SaveCompanyRequest r, string code)
    {
        company.Code = code;
        company.LegalNameEn = r.LegalNameEn?.Trim() ?? "";
        company.LegalNameAr = r.LegalNameAr?.Trim() ?? "";
        company.TradeLicenceNumber = TenancyValidation.Clean(r.TradeLicenceNumber);
        company.TradeLicenceAuthority = TenancyValidation.Clean(r.TradeLicenceAuthority);
        company.TaxRegistrationNumber = TenancyValidation.NormalizeTaxNumber(r.TaxRegistrationNumber);
        if (company.TaxRegistrationNumber is not null)
        {
            // A valid number replaces one kept from before the 15-digit rule.
            company.LegacyTaxRegistrationNumber = null;
        }
        if (r.ArabicLegalNameRequired is { } arabicRequired)
        {
            company.ArabicLegalNameRequired = arabicRequired;
        }
        company.BaseCurrency = r.BaseCurrency!.Trim().ToUpperInvariant();
        company.FiscalYearStartMonth = r.FiscalYearStartMonth!.Value;
        company.FiscalYearStartDay = r.FiscalYearStartDay!.Value;
        company.AddressLine1 = TenancyValidation.Clean(r.AddressLine1);
        company.AddressLine2 = TenancyValidation.Clean(r.AddressLine2);
        company.City = TenancyValidation.Clean(r.City);
        company.Emirate = TenancyValidation.EmirateValue(r.Emirate);
        company.PoBox = TenancyValidation.Clean(r.PoBox);
        company.Country = r.Country!.Trim().ToUpperInvariant();
        company.AddressAr = TenancyValidation.Clean(r.AddressAr);
        company.Phone = TenancyValidation.Clean(r.Phone);
        company.Email = TenancyValidation.Clean(r.Email);
        company.Website = TenancyValidation.Clean(r.Website);
        company.IsActive = r.IsActive!.Value;
    }

    internal static async Task<CompanyDto> ToDtoAsync(TenancyDbContext db, TenancyBranchScope branchScope, ErpDbSession session, ICompanyPermissions places, Company c, CancellationToken cancellationToken)
    {
        var branches = await db.Branches.CountAsync(b => b.CompanyId == c.Id, cancellationToken);
        var everyCompany = await CompanyAccessRules.ScopeHoldsEveryCompanyAsync(db, session, session, cancellationToken);
        var canUpdate = await places.HoldsAsync(TenancyPermissions.CompaniesUpdate, c.Id, cancellationToken);
        var canAddBranch = await places.HoldsAsync(TenancyPermissions.BranchesCreate, c.Id, cancellationToken);
        return new CompanyDto(c.Id, c.Code, c.LegalNameEn, c.LegalNameAr, c.TradeLicenceNumber, c.TradeLicenceAuthority, c.TaxRegistrationNumber,
            c.BaseCurrency, c.FiscalYearStartMonth, c.FiscalYearStartDay, c.AddressLine1, c.AddressLine2, c.City,
            TenancyValidation.ParseEmirate(c.Emirate), c.PoBox, c.Country, c.AddressAr, c.Phone, c.Email, c.Website,
            c.Logo is not null || c.LogoHash is not null, c.LogoHash, c.IsActive, branches, c.CreatedAt, c.UpdatedAt, c.Version,
            branchScope.HoldsEveryBranch(c.Id), everyCompany, c.ArabicLegalNameRequired, c.LegacyTaxRegistrationNumber, canUpdate, canAddBranch);
    }
}

/// <summary>Logo uploads: only raster images whose bytes match their declared type.</summary>
internal static class CompanyLogo
{
    public const int MaxBytes = 512 * 1024;

    public static readonly IReadOnlyList<string> ContentTypes = ["image/png", "image/jpeg", "image/webp"];

    /// <summary>Base64, optionally as a data URL of one of the accepted types.</summary>
    public const string DataPattern = "^(data:image/(png|jpeg|webp);base64,)?[A-Za-z0-9+/]+={0,2}$";

    /// <summary>A valid 1×1 PNG (the documented example).</summary>
    public const string ExamplePng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    /// <summary>The logo's version tag (ETag, audit trail): SHA-256 over the company id and the
    /// image bytes, hex. Keyed by the company, so two companies (of any workspaces) with the same
    /// image never share a tag and a tag says nothing about another company's logo.</summary>
    public static string Hash(Guid companyId, byte[] logo)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(companyId.ToByteArray(bigEndian: true));
        sha.AppendData(logo);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    public static byte[]? Decode(string data)
    {
        var text = data.Trim();
        var comma = text.IndexOf(',', StringComparison.Ordinal);
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
        {
            text = text[(comma + 1)..];
        }
        if (text.Length > (MaxBytes + 3) / 3 * 4 + 16)
        {
            // Too large to be a valid logo; report it as too large without decoding it.
            return new byte[MaxBytes + 1];
        }
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool Matches(byte[] bytes, string contentType) => contentType switch
    {
        "image/png" => bytes.Length > 8 && bytes.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "image/jpeg" => bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
        "image/webp" => bytes.Length > 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8),
        _ => false,
    };
}
