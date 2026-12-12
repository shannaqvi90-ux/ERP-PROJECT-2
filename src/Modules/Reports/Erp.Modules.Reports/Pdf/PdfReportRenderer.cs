namespace Erp.Modules.Reports.Pdf;

/// <summary>
/// Lays a <see cref="ReportDocument"/> out on A4 pages: the letterhead (issuer, title, subject),
/// the parameters it ran with and a record's facts, then the table with its header repeated on
/// every page, group headings with counts, group and grand totals, and on every page who printed
/// it, when, and "page x of y". An Arabic document is mirrored: columns run from the right, text
/// starts at the right edge, numbers keep to the end side; each value keeps its own direction
/// (an English name reads left to right inside it). Wide tables turn the page to landscape.
/// </summary>
public sealed class PdfReportRenderer(PdfFonts fonts)
{
    private const decimal Margin = 36;
    private const decimal FooterHeight = 22;
    private const decimal CellPadX = 4;
    private const decimal CellPadY = 3;
    private const decimal BodySize = 8.5m;
    private const decimal HeaderSize = 8;
    private const decimal PortraitWidth = 595.28m;
    private const decimal PortraitHeight = 841.89m;

    /// <summary>The most characters of one cell laid out: a cell shows at most 12 lines of a column
    /// at most 260 points wide, far fewer characters than this. A longer value is cut before any
    /// shaping, so a report's work never grows with the length of one value.</summary>
    private const int CellCharacters = 2_000;

    /// <summary>The most characters of one value measured for its column's natural width (capped at
    /// 260 points, which no more characters than this can exceed).</summary>
    private const int MeasuredCharacters = 300;

    /// <summary>The document as a PDF in memory (a short document, tests).</summary>
    public byte[] Render(ReportDocument document)
    {
        using var output = new MemoryStream();
        Render(document, output, CancellationToken.None);
        return output.ToArray();
    }

    /// <summary>Writes the document as a PDF to <paramref name="output"/>, page by page: each page
    /// is written out when the next one starts, so the memory a document takes does not grow with
    /// its pages (a list of 100,000 rows is some 2,000 pages). Stops when the request is cancelled.</summary>
    public void Render(ReportDocument document, Stream output, CancellationToken cancellationToken) =>
        new Layout(document, new TextShaper(fonts), output, cancellationToken).Render();

    private sealed class Layout
    {
        private readonly ReportDocument _doc;
        private readonly TextShaper _shaper;
        private readonly bool _rtl;
        private readonly PdfWriter _writer;
        private readonly decimal _pageWidth;
        private readonly decimal _pageHeight;
        private readonly decimal[] _widths;

        /// <summary>The columns laid out, by index into the document's columns: a grouped document
        /// leaves out the grouping column (its value heads each group already; critic p06 round 6),
        /// unless it carries a total or is the only column.</summary>
        private readonly int[] _shown;
        private PdfPage _page = null!;
        private decimal _y;
        private bool _inTable;

        private readonly CancellationToken _cancellationToken;

        public Layout(ReportDocument document, TextShaper shaper, Stream output, CancellationToken cancellationToken)
        {
            _doc = document;
            _cancellationToken = cancellationToken;
            _shaper = shaper;
            _rtl = document.RightToLeft;
            _shown = ShownColumns(document);
            _writer = new PdfWriter(document.Subject is null ? document.Title : $"{document.Title} \u00B7 {document.Subject}", document.Language, _rtl, output);
            var natural = NaturalWidths();
            var portrait = PortraitWidth - 2 * Margin;
            var landscape = PortraitHeight - 2 * Margin;
            var landscapePage = natural.Sum() > portrait * 1.05m && _shown.Length > 3;
            _pageWidth = landscapePage ? PortraitHeight : PortraitWidth;
            _pageHeight = landscapePage ? PortraitWidth : PortraitHeight;
            _widths = Fit(natural, landscapePage ? landscape : portrait);
        }

        private decimal Available => _pageWidth - 2 * Margin;

        public void Render()
        {
            NewPage();
            Letterhead();
            if (_doc.Columns.Count > 0)
            {
                TableHeader();
                _inTable = true;
                var grouped = _doc.GroupBy is not null;
                foreach (var group in _doc.Groups)
                {
                    if (grouped)
                    {
                        Band($"{group.Label} \u00B7 {group.CountText}", 0.93m, bold: true, keepWithNext: true);
                    }
                    foreach (var row in group.Rows)
                    {
                        _cancellationToken.ThrowIfCancellationRequested();
                        Row(_shown.Select(i => row.Cells[i].Text).ToList(), bold: false, shade: null);
                    }
                    if (grouped && _doc.Columns.Any(c => c.Total))
                    {
                        TotalRow(group.Totals, $"{_doc.Texts.Total} \u00B7 {group.Label}", 0.97m);
                    }
                }
                if (_doc.RowCount == 0)
                {
                    Paragraph(_doc.Texts.Empty, BodySize, bold: false, gray: 0.35m);
                }
                else if (_doc.Columns.Any(c => c.Total))
                {
                    TotalRow(_doc.Totals, _doc.Texts.Total, 0.9m, rule: true);
                }
                _inTable = false;
            }
            var pages = _writer.Pages;
            for (var i = 0; i < pages.Count; i++)
            {
                Footer(pages[i], i + 1, pages.Count);
                _writer.Flush(pages[i]);
            }
            _writer.Finish(_doc.PrintedAt);
        }

        private void NewPage()
        {
            _page = _writer.AddPage(_pageWidth, _pageHeight);
            _y = _pageHeight - Margin;
        }

        /// <summary>Starts a new page when the next <paramref name="height"/> points do not fit,
        /// repeating the table's header row inside a table.</summary>
        private void Ensure(decimal height)
        {
            if (_y - height >= Margin + FooterHeight)
            {
                return;
            }
            NewPage();
            if (_inTable)
            {
                TableHeader();
            }
        }

        /// <summary>The physical left edge of a box that starts <paramref name="start"/> points from
        /// the document's start edge (the right edge in Arabic).</summary>
        private decimal X(decimal start, decimal width) => _rtl ? _pageWidth - Margin - start - width : Margin + start;

        private void Letterhead()
        {
            Paragraph(_doc.Issuer, 9, bold: true, gray: 0.35m);
            _y -= 2;
            Paragraph(_doc.Title, 16, bold: true, gray: 0);
            if (_doc.Subject is { } subject)
            {
                Paragraph(subject, 11, bold: false, gray: 0.15m);
            }
            _y -= 4;
            if (_doc.Facts.Count > 0)
            {
                Facts(_doc.Facts, 9);
                _y -= 6;
            }
            if (_doc.Parameters.Count > 0)
            {
                Facts(_doc.Parameters, 8);
            }
            foreach (var note in _doc.Notes)
            {
                _y -= 2;
                Paragraph(note, 8, bold: false, gray: 0.35m);
            }
            if (_doc.Columns.Count > 0)
            {
                Paragraph(_doc.RowCountText, 8, bold: false, gray: 0.35m);
            }
            _y -= 6;
        }

        private void Paragraph(string text, decimal size, bool bold, decimal gray)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            foreach (var line in _shaper.Wrap(text, size, bold, _rtl, Available))
            {
                var height = size * 1.45m;
                Ensure(height);
                _page.Text(line, X(0, line.Width), _y - size * 1.05m, gray);
                _y -= height;
            }
        }

        /// <summary>Label and value pairs in two columns: labels in bold at the start side.</summary>
        private void Facts(IReadOnlyList<ReportDocumentFact> facts, decimal size)
        {
            var labelWidth = Math.Min(Available * 0.3m, facts.Max(f => _shaper.Shape(f.Label, size, true, _rtl).Width) + 10);
            foreach (var fact in facts)
            {
                var label = _shaper.Wrap(fact.Label, size, true, _rtl, labelWidth - 6);
                var value = _shaper.Wrap(fact.Text, size, false, _rtl, Available - labelWidth);
                var lines = Math.Max(label.Count, value.Count);
                var lineHeight = size * 1.45m;
                Ensure(lines * lineHeight);
                for (var i = 0; i < lines; i++)
                {
                    var baseline = _y - size * 1.05m - i * lineHeight;
                    if (i < label.Count)
                    {
                        _page.Text(label[i], X(0, label[i].Width), baseline, 0.3m);
                    }
                    if (i < value.Count)
                    {
                        _page.Text(value[i], X(labelWidth, value[i].Width), baseline);
                    }
                }
                _y -= lines * lineHeight;
            }
        }

        private void TableHeader()
        {
            Row(_shown.Select(i => _doc.Columns[i].Label).ToList(), bold: true, shade: 0.9m, size: HeaderSize, repeat: false);
        }

        /// <summary>A full-width band (a group's heading). With <paramref name="keepWithNext"/> it
        /// moves to the next page together with at least one row.</summary>
        private void Band(string text, decimal shade, bool bold, bool keepWithNext)
        {
            var lines = _shaper.Wrap(text, BodySize, bold, _rtl, Available - 2 * CellPadX);
            var height = lines.Count * BodySize * 1.45m + 2 * CellPadY;
            Ensure(height + (keepWithNext ? BodySize * 1.45m + 2 * CellPadY : 0));
            _page.FillRectangle(Margin, _y - height, Available, height, shade);
            for (var i = 0; i < lines.Count; i++)
            {
                _page.Text(lines[i], X(CellPadX, lines[i].Width), _y - CellPadY - BodySize * 1.05m - i * BodySize * 1.45m);
            }
            _y -= height;
        }

        private void TotalRow(IReadOnlyList<ReportCell?> totals, string label, decimal shade, bool rule = false)
        {
            var cells = _shown.Select(i => totals[i]?.Text ?? "").ToList();
            var first = cells.FindIndex(c => c.Length > 0);
            // The label goes in the first column when that column has no total of its own.
            if (first != 0)
            {
                cells[0] = label;
            }
            Row(cells, bold: true, shade: shade, rule: rule);
        }

        private void Row(IReadOnlyList<string> cells, bool bold, decimal? shade, decimal size = BodySize, bool repeat = true, bool rule = false)
        {
            var wrapped = cells.Select((text, i) => _shaper.Wrap(Cut(text, CellCharacters), size, bold, _rtl, _widths[i] - 2 * CellPadX, maxLines: 12)).ToList();
            var lineHeight = size * 1.45m;
            var height = wrapped.Max(w => w.Count) * lineHeight + 2 * CellPadY;
            if (repeat)
            {
                Ensure(height);
            }
            if (shade is { } gray)
            {
                _page.FillRectangle(Margin, _y - height, Available, height, gray);
            }
            if (rule)
            {
                _page.Line(Margin, _y, Margin + Available, _y, 0.2m, 0.8m);
            }
            // Cells are written left to right on the page in either direction, so a reader that
            // extracts the page text sees the gap between cells and keeps their values apart
            // (right-to-left pages would otherwise run neighbouring cells together: '1' '200' '02/12/2026').
            var starts = new decimal[wrapped.Count];
            for (var c = 1; c < wrapped.Count; c++)
            {
                starts[c] = starts[c - 1] + _widths[c - 1];
            }
            for (var k = 0; k < wrapped.Count; k++)
            {
                var c = _rtl ? wrapped.Count - 1 - k : k;
                var start = starts[c];
                var end = _doc.Columns[_shown[c]].Align == "end";
                for (var l = 0; l < wrapped[c].Count; l++)
                {
                    var line = wrapped[c][l];
                    var offset = end ? _widths[c] - CellPadX - line.Width : CellPadX;
                    _page.Text(line, X(start + offset, line.Width), _y - CellPadY - size * 1.05m - l * lineHeight);
                }
                if (wrapped[c].Count > 0)
                {
                    // A space after the cell's text (see PdfPage.Space): the next cell's text starts after it. The last cell
                    // written has one too, or it runs into the first cell of the next row: on an Arabic page the first column
                    // is written last, so 'Safety helmets 1000' and the next row's '12/09/2026' read as '100012/09/2026'.
                    _page.Space(wrapped[c][0], X(start + _widths[c] - CellPadX, 2), _y - CellPadY - size * 1.05m);
                }
            }
            _y -= height;
            _page.Line(Margin, _y, Margin + Available, _y, 0.82m, 0.4m);
        }

        private void Footer(PdfPage page, int number, int count)
        {
            const decimal size = 7.5m;
            var baseline = Margin - 4;
            page.Line(Margin, baseline + size * 1.6m, page.Width - Margin, baseline + size * 1.6m, 0.8m, 0.4m);
            var printed = _shaper.Shape(_doc.Texts.Printed, size, false, _rtl);
            var pageText = _shaper.Shape(_doc.Texts.Page
                .Replace("{page}", new ReportFormatter(_doc.Language, _doc.Numerals, TimeZoneInfo.Utc).Integer(number), StringComparison.Ordinal)
                .Replace("{pages}", new ReportFormatter(_doc.Language, _doc.Numerals, TimeZoneInfo.Utc).Integer(count), StringComparison.Ordinal), size, false, _rtl);
            var startX = _rtl ? page.Width - Margin - printed.Width : Margin;
            var endX = _rtl ? Margin : page.Width - Margin - pageText.Width;
            page.Text(printed, startX, baseline, 0.35m);
            page.Text(pageText, endX, baseline, 0.35m);
        }

        /// <summary>Each column's natural width: its widest header or value (over a sample of rows).</summary>
        private decimal[] NaturalWidths()
        {
            var widths = new decimal[_shown.Length];
            for (var s = 0; s < widths.Length; s++)
            {
                var c = _shown[s];
                var width = _shaper.Shape(_doc.Columns[c].Label, HeaderSize, true, _rtl).Width;
                foreach (var row in _doc.Groups.SelectMany(g => g.Rows).Take(300))
                {
                    width = Math.Max(width, _shaper.Shape(Cut(row.Cells[c].Text, MeasuredCharacters), BodySize, false, _rtl).Width);
                }
                if (_doc.Totals[c] is { } total)
                {
                    width = Math.Max(width, _shaper.Shape(total.Text, BodySize, true, _rtl).Width);
                }
                widths[s] = Math.Clamp(width + 2 * CellPadX + 1, 36, 260);
            }
            return widths;
        }

        private static int[] ShownColumns(ReportDocument document)
        {
            var all = Enumerable.Range(0, document.Columns.Count).ToArray();
            if (document.GroupBy is null)
            {
                return all;
            }
            var shown = all.Where(i => document.Columns[i].Key != document.GroupBy || document.Columns[i].Total).ToArray();
            return shown.Length == 0 ? all : shown;
        }

        /// <summary>At most <paramref name="max"/> characters of the text, never half of a surrogate pair.</summary>
        private static string Cut(string text, int max)
        {
            if (text.Length <= max)
            {
                return text;
            }
            var end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
            return text[..end];
        }

        /// <summary>Widths that fill the line: extra room goes to every column alike; a table too
        /// wide is narrowed in proportion (its text wraps).</summary>
        private static decimal[] Fit(decimal[] natural, decimal available)
        {
            var sum = natural.Sum();
            if (sum <= 0)
            {
                return natural;
            }
            if (sum <= available)
            {
                var extra = (available - sum) / natural.Length;
                return natural.Select(w => w + extra).ToArray();
            }
            return natural.Select(w => w * available / sum).ToArray();
        }
    }
}
