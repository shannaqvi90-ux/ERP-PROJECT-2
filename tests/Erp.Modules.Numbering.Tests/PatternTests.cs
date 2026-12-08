using System.Text.Json;
using Erp.Modules.Numbering.Contracts;
using Erp.Testing;

namespace Erp.Modules.Numbering.Tests;

/// <summary>The pattern rules, from the examples the web screen's preview is held to as well.</summary>
public sealed class PatternTests
{
    private static readonly JsonElement Examples =
        JsonDocument.Parse(File.ReadAllText(Repo.PathOf("tests", "Erp.Modules.Numbering.Tests", "pattern-examples.json"))).RootElement;

    [Fact]
    public void Every_shared_example_formats_to_its_number()
    {
        var count = 0;
        foreach (var e in Examples.GetProperty("formats").EnumerateArray())
        {
            var number = NumberPattern.Format(e.GetProperty("prefix").GetString()!, e.GetProperty("suffix").GetString()!, e.GetProperty("padding").GetInt32(),
                DateOnly.Parse(e.GetProperty("date").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                e.GetProperty("branch").ValueKind == JsonValueKind.Null ? null : e.GetProperty("branch").GetString(), e.GetProperty("value").GetInt64());
            Assert.Equal(e.GetProperty("number").GetString(), number);
            count++;
        }
        Assert.True(count >= 7);
    }

    [Fact]
    public void Every_shared_example_falls_in_its_period()
    {
        foreach (var e in Examples.GetProperty("periods").EnumerateArray())
        {
            Assert.Equal(e.GetProperty("period").GetString(),
                NumberPattern.PeriodOf(e.GetProperty("reset").GetString()!, DateOnly.Parse(e.GetProperty("date").GetString()!, System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    [Fact]
    public void Every_shared_check_finds_exactly_its_problems()
    {
        var count = 0;
        foreach (var e in Examples.GetProperty("checks").EnumerateArray())
        {
            var found = NumberPattern.Check(e.GetProperty("prefix").GetString(), e.GetProperty("suffix").GetString(), e.GetProperty("padding").GetInt32(),
                e.GetProperty("reset").GetString(), e.GetProperty("perBranch").GetBoolean(),
                workspace: e.TryGetProperty("workspace", out var w) && w.GetBoolean()).Select(p => $"{p.Field} {p.Code}").ToList();
            var expected = e.GetProperty("problems").EnumerateArray().Select(p => $"{p[0].GetString()} {p[1].GetString()}").ToList();
            Assert.True(expected.SequenceEqual(found), $"{e}: expected [{string.Join(", ", expected)}], found [{string.Join(", ", found)}]");
            count++;
        }
        Assert.True(count >= 21);
    }

    /// <summary>Owner rule 8 (docs/compliance/vat-tax-document-numbering.md), which runs count as a typed
    /// year (docs/decisions/p10-numbering-two-digit-year.md): the shared examples, refused and kept, which
    /// the web screen is held to as well.</summary>
    [Fact]
    public void A_year_typed_as_text_is_found_in_four_or_two_digits_and_lawful_numbers_that_only_look_like_one_are_kept()
    {
        var refused = 0;
        var kept = 0;
        foreach (var e in Examples.GetProperty("literalYears").EnumerateArray())
        {
            var today = DateOnly.Parse(e.GetProperty("today").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var found = NumberPattern.LiteralYear(e.GetProperty("prefix").GetString(), e.GetProperty("suffix").GetString(), today);
            var expected = e.GetProperty("found");
            if (expected.ValueKind == JsonValueKind.Null)
            {
                Assert.True(found is null, $"{e}: found {found}");
                kept++;
            }
            else
            {
                Assert.Equal((expected[0].GetString()!, expected[1].GetString()!), found);
                refused++;
            }
        }
        Assert.True(refused >= 15 && kept >= 10, $"{refused} refused, {kept} kept");
    }

    [Fact]
    public void A_workspace_type_has_no_branch_and_a_tax_type_is_never_workspace_wide()
    {
        var contact = new NumberedDocumentType("contacts.contact", "x", "CT-", 6, NumberReset.Never, true, Scope: NumberScope.Workspace);
        Assert.Empty(contact.Problems());
        Assert.True(contact.WorkspaceWide);
        Assert.Contains((contact with { Prefix = "CT-{BRANCH}-" }).Problems(), p => p.Contains("numberingWorkspaceNoBranch", StringComparison.Ordinal));
        Assert.Contains((contact with { Tax = true }).Problems(), p => p.Contains("per company", StringComparison.Ordinal));
        Assert.Contains((contact with { Scope = "branch" }).Problems(), p => p.Contains("scope", StringComparison.Ordinal));
        Assert.Equal(Guid.Empty, NumberRequest.ForWorkspace("contacts.contact", new DateOnly(2026, 1, 1)).CompanyId);
    }

    [Fact]
    public void A_value_wider_than_its_digits_keeps_every_digit_and_the_padding_is_held_to_its_range()
    {
        Assert.Equal("A-1234567", NumberPattern.Format("A-", "", 3, new DateOnly(2026, 1, 1), null, 1_234_567));
        Assert.Equal("999999999999999999", NumberPattern.Format("", "", 12, new DateOnly(2026, 1, 1), null, NumberPattern.MaxValue));
        // A branch token with no branch prints nothing in its place (a preview before a branch exists).
        Assert.Equal("DN--001", NumberPattern.Format("DN-{BRANCH}-", "", 3, new DateOnly(2026, 1, 1), null, 1));
    }

    [Fact]
    public void Document_type_keys_are_module_and_kind_in_lower_camel_case()
    {
        Assert.True(NumberPattern.IsDocumentTypeKey("purchasing.order"));
        Assert.True(NumberPattern.IsDocumentTypeKey("sales.creditNote"));
        Assert.False(NumberPattern.IsDocumentTypeKey("Purchasing.order"));
        Assert.False(NumberPattern.IsDocumentTypeKey("purchasing"));
        Assert.False(NumberPattern.IsDocumentTypeKey("purchasing.order.line"));
        Assert.Empty(new NumberedDocumentType("purchasing.order", "x", "PO-{YYYY}-", 5, NumberReset.Yearly, false).Problems());
        Assert.NotEmpty(new NumberedDocumentType("purchasing.order", "x", "PO-", 5, NumberReset.Yearly, false).Problems());
    }

    [Fact]
    public void A_tax_document_type_that_may_skip_numbers_is_a_defect_in_its_definition()
    {
        var gapless = new NumberedDocumentType("sales.invoice", "numbering.documentType.sales.invoice", "INV-{YYYY}-", 5, NumberReset.Yearly, Gapless: true, Tax: true);
        Assert.Empty(gapless.Problems());
        var skipping = gapless with { Gapless = false };
        Assert.Contains(skipping.Problems(), p => p.Contains("gapless", StringComparison.Ordinal));
    }

    [Fact]
    public void The_value_inside_a_number_is_read_back_only_for_the_exact_text_the_pattern_prints()
    {
        Assert.Equal(100001, NumberPattern.ValueIn("INV-2026-100001", "INV-2026-", "", 6));
        Assert.Null(NumberPattern.ValueIn("INV-2026-100001", "INV-2026-", "", 7));
        Assert.Equal(7, NumberPattern.ValueIn("INV-2026-00007/DXB", "INV-2026-", "/DXB", 5));
        Assert.Null(NumberPattern.ValueIn("INV-2026-00007", "INV-2026-", "/DXB", 5));
        Assert.Null(NumberPattern.ValueIn("INV-2026-", "INV-2026-", "", 5));
        Assert.Null(NumberPattern.ValueIn("INV-2026-0A007", "INV-2026-", "", 5));
        Assert.Null(NumberPattern.ValueIn("INV-2026-00000", "INV-2026-", "", 5));
        var (prefix, suffix) = NumberPattern.Affixes("P{YY}{MM}-{BRANCH}", "/{YYYY}", new DateOnly(2026, 3, 4), "DXB");
        Assert.Equal(("P2603-DXB", "/2026"), (prefix, suffix));
    }
}
