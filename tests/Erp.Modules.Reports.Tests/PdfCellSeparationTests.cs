using Erp.Modules.Reports.Pdf;
using UglyToad.PdfPig;
using Xunit;

namespace Erp.Modules.Reports.Tests;

/// <summary>Neighbouring cells stay apart in the text a reader extracts from a page: a number
/// that ends one cell and a date that starts the next must not read as one number
/// ('100' + '01/11/2026' as '10001/11/2026'), in either language.</summary>
public sealed class PdfCellSeparationTests(FontsFixture fixture) : IClassFixture<FontsFixture>
{
    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void A_number_ending_one_cell_and_a_date_starting_the_next_do_not_run_together(string language)
    {
        var sample = RenderingTests.Sample(language, 1, grouped: false);
        var ar = language == "ar";
        var date = ar ? "01/11/2026 ،11:09 م" : "01/11/2026, 11:09 PM";
        var columns = new List<ReportDocumentColumn>
        {
            new("job", "Job", "text", "start", false),
            new("progress", "Progress", "number", "end", false),
            new("finished", "Finished", "text", "start", false),
            new("started", "Started", "text", "start", false),
        };
        var rows = new List<ReportDocumentRow>
        {
            new([new ReportCell("a", ar ? "فحص ذاتي" : "Self check"), new ReportCell("100", "100"), new ReportCell("d", date), new ReportCell("d", date)]),
            new([new ReportCell("a", ar ? "كشف" : "Statement"), new ReportCell("1", "1"), new ReportCell("200", "200"), new ReportCell("d", "02/12/2026")]),
        };
        var document = sample with
        {
            Columns = columns,
            Groups = [new ReportDocumentGroup(null, 2, "2", rows, [null, null, null, null])],
            Totals = [null, null, null, null],
            RowCount = 2,
            MatchCount = 2,
        };
        var bytes = new PdfReportRenderer(fixture.Fonts).Render(document);
        using var pdf = PdfDocument.Open(bytes);
        var text = string.Concat(pdf.GetPages().Select(p => p.Text));
        Assert.DoesNotContain("10001/11", text, StringComparison.Ordinal);
        Assert.DoesNotContain("120002", text, StringComparison.Ordinal);
    }
}
