using System.Data;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using DataHawk.Models;

namespace DataHawk.Services;

public enum OpKind { Text, Line, Rect }

/// <summary>One thing drawn on a report page. Units are points (1/72 inch).</summary>
public sealed class ReportOp
{
    public OpKind Kind { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    public string Text { get; init; } = "";
    public double Size { get; init; } = 10;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; init; } = "#132225";
    public string Fill { get; init; } = "";
    /// <summary>"Left", "Right" or "Center".</summary>
    public string Align { get; init; } = "Left";
    public double Thickness { get; init; } = 0.75;
}

public sealed class ReportPage
{
    public double Width { get; init; }
    public double Height { get; init; }
    public List<ReportOp> Ops { get; } = [];
}

/// <summary>
/// Lays reports out into pages (title, column headings, groups with headers and subtotals, grand totals, a chart,
/// page numbers), as tabular, columnar, summary or mailing-label reports. The same pages are shown in Print Preview,
/// printed, and saved as PDF (with PDFsharp).
/// </summary>
public static class Reports
{
    public const double Margin = 40;
    private static readonly CultureInfo Cul = CultureInfo.CurrentCulture;
    public const string Font = "Segoe UI";

    public static ReportDef Def(DbObject o) => Defs.Read<ReportDef>(o.Definition);

    /// <summary>The records a report shows (filtered by <paramref name="where"/>, e.g. from OpenReport).</summary>
    public static DataTable? Data(DhDatabase db, ReportDef def, string where = "", Queries.AskParameter? ask = null)
    {
        if (def.RecordSource.Length == 0) throw new DbUserException("Choose a table or query for the report (Record Source).");
        if (db.Table(def.RecordSource) == null && db.Object(ObjectKind.Query, def.RecordSource) == null) throw new DbUserException($"There's no table or query called {def.RecordSource}.");
        if (where.Trim().Length == 0) return Queries.SourceData(db, def.RecordSource, ask);
        var r = Queries.RunSql(db, $"SELECT * FROM {Sql.Q(def.RecordSource)} WHERE {where}", ask);
        if (r.Cancelled) return null;
        return db.Table(def.RecordSource) is { } t ? Queries.Typed(db, t, r.Data) : r.Data;
    }

    private static double Measure(string text, double size, bool bold)
    {
        if (text.Length == 0) return 0;
        var ft = new FormattedText(text, Cul, FlowDirection.LeftToRight, new Typeface(new FontFamily(Font), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Brushes.Black, 1.0);
        return ft.WidthIncludingTrailingWhitespace;
    }

    private static string Fit(string text, double width, double size, bool bold)
    {
        if (Measure(text, size, bold) <= width) return text;
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Measure(text[..mid] + "…", size, bold) <= width) lo = mid; else hi = mid - 1;
        }
        return lo <= 0 ? "" : text[..lo].TrimEnd() + "…";
    }

    private static List<string> Wrap(string text, double width, double size, bool bold)
    {
        var lines = new List<string>();
        foreach (var para in text.Replace("\r", "").Split('\n'))
        {
            var words = para.Split(' ');
            var line = "";
            foreach (var w in words)
            {
                string candidate = line.Length == 0 ? w : line + " " + w;
                if (Measure(candidate, size, bold) <= width || line.Length == 0) line = candidate;
                else { lines.Add(line); line = w; }
            }
            lines.Add(line);
        }
        return lines;
    }

    private sealed class Writer(ReportDef def, string title, DataTable data)
    {
        public readonly List<ReportPage> Pages = [];
        public readonly double PageW = def.Landscape ? 792 : 612, PageH = def.Landscape ? 612 : 792;
        public ReportPage Page = null!;
        public double Y;
        public readonly string Accent = def.Color.Length > 0 ? def.Color : "#0E7C86";
        public readonly double Size = def.FontSize is > 5 and < 30 ? def.FontSize : 10;
        public double Bottom => PageH - Margin - 22;
        public double Left => Margin;
        public double Right => PageW - Margin;
        public double Width => PageW - 2 * Margin;
        public Action? OnNewPage;

        public void NewPage()
        {
            Page = new ReportPage { Width = PageW, Height = PageH };
            Pages.Add(Page);
            Y = Margin;
            if (Pages.Count == 1) Header();
            OnNewPage?.Invoke();
        }

        private void Header()
        {
            Text(Left, Y, Width * 0.7, title, Size * 2.1, bold: true, color: Accent);
            if (def.ShowDate) Text(Right - 220, Y + 6, 220, DateTime.Now.ToString("MMMM d, yyyy, h:mm tt", Cul), Size * 0.9, color: "#566B6E", align: "Right");
            Y += Size * 2.1 * 1.5;
            Text(Left, Y, Width, $"{data.Rows.Count:#,##0} record{(data.Rows.Count == 1 ? "" : "s")}", Size * 0.95, color: "#566B6E");
            Y += Size * 1.6;
            Line(Left, Y, Right, Y, Accent, 1.5);
            Y += Size;
        }

        public void Need(double height)
        {
            if (Y + height > Bottom) NewPage();
        }

        public void Text(double x, double y, double w, string text, double size, bool bold = false, string color = "#132225", string align = "Left", bool italic = false)
        {
            Page.Ops.Add(new ReportOp { Kind = OpKind.Text, X = x, Y = y, W = w, H = size * 1.4, Text = Fit(text, w, size, bold), Size = size, Bold = bold, Color = color, Align = align, Italic = italic });
        }

        public void Line(double x1, double y1, double x2, double y2, string color = "#D9E5E5", double thickness = 0.75)
        {
            Page.Ops.Add(new ReportOp { Kind = OpKind.Line, X = x1, Y = y1, W = x2, H = y2, Color = color, Thickness = thickness });
        }

        public void Rect(double x, double y, double w, double h, string fill)
        {
            Page.Ops.Add(new ReportOp { Kind = OpKind.Rect, X = x, Y = y, W = w, H = h, Fill = fill });
        }

        public void Footers()
        {
            int n = Pages.Count;
            for (int i = 0; i < n; i++)
            {
                var p = Pages[i];
                double y = PageH - Margin - 8;
                p.Ops.Add(new ReportOp { Kind = OpKind.Line, X = Left, Y = y - 6, W = Right, H = y - 6, Color = "#D9E5E5" });
                p.Ops.Add(new ReportOp { Kind = OpKind.Text, X = Left, Y = y, W = Width * 0.6, H = 12, Text = def.Footer.Length > 0 ? def.Footer : title, Size = 8, Color = "#566B6E" });
                if (def.ShowPageNumbers)
                    p.Ops.Add(new ReportOp { Kind = OpKind.Text, X = Right - 160, Y = y, W = 160, H = 12, Text = $"Page {i + 1} of {n}", Size = 8, Color = "#566B6E", Align = "Right" });
            }
        }
    }

    /// <summary>Formats a value for the report, using the table's field formats when there are any.</summary>
    private static string Show(DhDatabase db, TableDef? t, string field, object? v)
    {
        var f = t?.Field(field);
        if (f != null) return Values.Show(f, v);
        return ImportExport.Display(v);
    }

    private static bool IsNumber(object? v) => v is long or double or decimal or int;

    private static object? Aggregate(string kind, IEnumerable<object?> values)
    {
        var list = values.Where(v => v != null && v is not DBNull).ToList();
        if (kind == "Count") return (long)list.Count;
        var nums = list.Where(IsNumber).Select(v => Convert.ToDecimal(v, CultureInfo.InvariantCulture)).ToList();
        if (kind is "Min" or "Max" && nums.Count == 0 && list.Count > 0)
        {
            var sorted = list.OrderBy(x => x, Comparer<object?>.Create(Values.Compare)).ToList();
            return kind == "Min" ? sorted[0] : sorted[^1];
        }
        if (nums.Count == 0) return null;
        return kind switch
        {
            "Sum" => nums.Sum(),
            "Average" => nums.Average(),
            "Min" => nums.Min(),
            "Max" => nums.Max(),
            _ => null,
        };
    }

    private static string ShowTotal(DhDatabase db, TableDef? t, ReportColumn c, object? v)
    {
        if (v == null) return "";
        if (c.Total == "Count") return Convert.ToString(v, Cul) ?? "";
        var f = t?.Field(c.Field);
        if (f != null && v is decimal d && f.Type is FieldType.Currency or FieldType.Number)
        {
            if (f.Type == FieldType.Currency || f.Format.Length > 0) return Values.Show(f, f.Type == FieldType.Currency ? d : (object)(double)d);
            return c.Total == "Average" ? d.ToString("#,##0.##", Cul) : d.ToString("#,##0.##", Cul);
        }
        return v is decimal m ? m.ToString("#,##0.##", Cul) : ImportExport.Display(v);
    }

    /// <summary>Lays out the whole report.</summary>
    public static List<ReportPage> Layout(DhDatabase db, ReportDef def, DataTable data, string title)
    {
        var t = db.Table(def.RecordSource);
        title = def.Title.Length > 0 ? def.Title : title;
        var columns = def.Columns.Where(c => data.Columns.Contains(c.Field)).ToList();
        if (columns.Count == 0 && def.Kind != "Labels")
            columns = data.Columns.Cast<DataColumn>().Take(def.Landscape ? 9 : 6).Select(c => new ReportColumn { Field = c.ColumnName }).ToList();
        var groups = def.GroupBy.Where(g => data.Columns.Contains(g)).ToList();

        // Sort: groups first, then the sort fields.
        var rows = data.Rows.Cast<DataRow>().ToList();
        var keys = groups.Select(g => (Field: g, Desc: false)).Concat(def.Sort.Where(s => data.Columns.Contains(s.Field)).Select(s => (s.Field, Desc: s.Descending))).ToList();
        if (keys.Count > 0)
        {
            rows.Sort((a, b) =>
            {
                foreach (var (field, desc) in keys)
                {
                    int c = Values.Compare(a[field], b[field]);
                    if (c != 0) return desc ? -c : c;
                }
                return 0;
            });
        }

        var w = new Writer(def, title, data);
        w.NewPage();
        if (def.Chart is { } chart && data.Columns.Contains(chart.Category)) DrawChart(w, db, t, chart, rows);

        switch (def.Kind)
        {
            case "Labels": Labels(w, db, t, def, rows, data); break;
            case "Columnar": Columnar(w, db, t, columns, rows); break;
            default: Tabular(w, db, t, def, columns, groups, rows, summary: def.Kind == "Summary"); break;
        }
        w.Footers();
        return w.Pages;
    }

    private static void Tabular(Writer w, DhDatabase db, TableDef? t, ReportDef def, List<ReportColumn> columns, List<string> groups, List<DataRow> rows, bool summary)
    {
        double total = columns.Sum(c => c.Width > 0 ? c.Width : 1);
        var widths = columns.Select(c => (c.Width > 0 ? c.Width : 1) / total * w.Width).ToList();
        var xs = new List<double>();
        double x = w.Left;
        foreach (var cw in widths) { xs.Add(x); x += cw; }
        bool RightAlign(ReportColumn c) => t?.Field(c.Field) is { } f ? f.RightAligned : rows.Take(20).Any(r => IsNumber(r[c.Field]) || r[c.Field] is DateTime);
        double rowH = w.Size * 1.75;
        bool anyTotals = columns.Any(c => c.Total != "None" && c.Total.Length > 0);

        void ColumnHeads()
        {
            w.Rect(w.Left, w.Y, w.Width, rowH + 2, "#E9F1F1");
            for (int i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                string caption = c.Caption.Length > 0 ? c.Caption : t?.Field(c.Field)?.DisplayName ?? c.Field;
                w.Text(xs[i] + 4, w.Y + (rowH + 2 - w.Size * 1.4) / 2, widths[i] - 8, caption, w.Size * 0.95, bold: true, align: RightAlign(c) ? "Right" : "Left");
            }
            w.Y += rowH + 6;
        }
        w.OnNewPage = () => { if (!summary || groups.Count == 0) ColumnHeads(); };
        if (!summary || groups.Count == 0) ColumnHeads();

        void TotalsLine(string label, List<DataRow> set, bool grand)
        {
            if (!anyTotals && groups.Count == 0) return;
            w.Need(rowH * 1.6);
            if (grand) w.Line(w.Left, w.Y, w.Right, w.Y, w.Accent, 1.2);
            w.Y += 3;
            bool first = true;
            for (int i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                if (c.Total is "None" or "")
                {
                    if (first && i == 0) { w.Text(xs[i] + 4, w.Y, widths[i] - 8, label, w.Size * 0.95, bold: true, color: grand ? w.Accent : "#132225"); first = false; }
                    continue;
                }
                var v = Aggregate(c.Total, set.Select(r => r[c.Field]));
                string prefix = c.Total switch { "Sum" => "", "Count" => "Count: ", "Average" => "Avg: ", "Min" => "Min: ", "Max" => "Max: ", _ => "" };
                w.Text(xs[i] + 4, w.Y, widths[i] - 8, prefix + ShowTotal(db, t, c, v), w.Size * 0.95, bold: true, align: "Right", color: grand ? w.Accent : "#132225");
            }
            if (first && columns.Count > 0 && columns[0].Total is not ("None" or ""))
                w.Text(w.Left - 0, w.Y - w.Size * 1.3, w.Width, label, w.Size * 0.8, color: "#566B6E");
            w.Y += rowH + (grand ? 4 : 8);
        }

        int alt = 0;
        void Detail(DataRow r)
        {
            w.Need(rowH);
            if (alt++ % 2 == 1) w.Rect(w.Left, w.Y - 2, w.Width, rowH, "#F6F9F9");
            for (int i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                w.Text(xs[i] + 4, w.Y + (rowH - w.Size * 1.4) / 2 - 2, widths[i] - 8, Show(db, t, c.Field, r[c.Field]), w.Size, align: RightAlign(c) ? "Right" : "Left");
            }
            w.Y += rowH;
        }

        void Level(int level, List<DataRow> set)
        {
            if (level >= groups.Count)
            {
                if (!summary) foreach (var r in set) Detail(r);
                return;
            }
            string g = groups[level];
            foreach (var chunk in Chunk(set, g))
            {
                w.Need(rowH * 2.4);
                double indent = level * 14;
                w.Y += level == 0 ? 6 : 2;
                w.Rect(w.Left + indent, w.Y, 3, w.Size * 1.5, w.Accent);
                string value = Show(db, t, g, chunk[0][g]);
                w.Text(w.Left + indent + 10, w.Y, w.Width - indent - 10, $"{(t?.Field(g)?.DisplayName ?? g)}: {(value.Length > 0 ? value : "(blank)")}", w.Size * (level == 0 ? 1.2 : 1.05), bold: true, color: level == 0 ? w.Accent : "#132225");
                w.Text(w.Right - 150, w.Y + 2, 150, $"{chunk.Count} record{(chunk.Count == 1 ? "" : "s")}", w.Size * 0.85, color: "#566B6E", align: "Right");
                w.Y += w.Size * 2;
                alt = 0;
                Level(level + 1, chunk);
                if (def.GroupTotals && anyTotals) TotalsLine($"Total for {value}", chunk, grand: false);
                else w.Y += 4;
            }
        }

        Level(0, rows);
        if (def.GrandTotals && anyTotals) TotalsLine("Grand total", rows, grand: true);
        if (rows.Count == 0) { w.Need(40); w.Text(w.Left, w.Y + 8, w.Width, "No records to show.", w.Size * 1.1, italic: true, color: "#566B6E"); }
    }

    private static IEnumerable<List<DataRow>> Chunk(List<DataRow> rows, string field)
    {
        var current = new List<DataRow>();
        object? last = null;
        bool first = true;
        foreach (var r in rows)
        {
            if (!first && Values.Compare(last, r[field]) != 0) { yield return current; current = []; }
            current.Add(r);
            last = r[field];
            first = false;
        }
        if (current.Count > 0) yield return current;
    }

    private static void Columnar(Writer w, DhDatabase db, TableDef? t, List<ReportColumn> columns, List<DataRow> rows)
    {
        double labelW = Math.Min(170, w.Width * 0.32);
        double lineH = w.Size * 1.7;
        foreach (var r in rows)
        {
            w.Need(lineH * columns.Count + 18);
            w.Rect(w.Left, w.Y, 3, lineH * columns.Count, w.Accent);
            foreach (var c in columns)
            {
                string caption = c.Caption.Length > 0 ? c.Caption : t?.Field(c.Field)?.DisplayName ?? c.Field;
                w.Text(w.Left + 12, w.Y, labelW - 12, caption, w.Size, color: "#566B6E");
                w.Text(w.Left + labelW, w.Y, w.Width - labelW, Show(db, t, c.Field, r[c.Field]).Replace('\n', ' '), w.Size, bold: true);
                w.Y += lineH;
            }
            w.Y += 6;
            w.Line(w.Left, w.Y, w.Right, w.Y);
            w.Y += 12;
        }
    }

    private static void Labels(Writer w, DhDatabase db, TableDef? t, ReportDef def, List<DataRow> rows, DataTable data)
    {
        int across = Math.Clamp(def.LabelColumns, 1, 5);
        double gap = 10;
        double lw = (w.Width - gap * (across - 1)) / across;
        double lh = Math.Clamp(def.LabelHeight, 40, 400) * 0.75;
        string template = def.LabelTemplate.Trim().Length > 0 ? def.LabelTemplate
            : string.Join("\n", data.Columns.Cast<DataColumn>().Take(4).Select(c => "{" + c.ColumnName + "}"));
        int col = 0;
        foreach (var r in rows)
        {
            if (col == 0) w.Need(lh + gap);
            double x = w.Left + col * (lw + gap);
            w.Line(x, w.Y, x + lw, w.Y, "#D9E5E5");
            w.Line(x, w.Y + lh, x + lw, w.Y + lh, "#D9E5E5");
            w.Line(x, w.Y, x, w.Y + lh, "#D9E5E5");
            w.Line(x + lw, w.Y, x + lw, w.Y + lh, "#D9E5E5");
            string text = template;
            foreach (DataColumn c in data.Columns) text = text.Replace("{" + c.ColumnName + "}", Show(db, t, c.ColumnName, r[c]), StringComparison.OrdinalIgnoreCase);
            double y = w.Y + 8;
            bool firstLine = true;
            foreach (var line in Wrap(text.Trim(), lw - 16, w.Size, false))
            {
                if (y + w.Size * 1.4 > w.Y + lh - 4) break;
                w.Text(x + 8, y, lw - 16, line, w.Size, bold: firstLine);
                firstLine = false;
                y += w.Size * 1.45;
            }
            col++;
            if (col >= across) { col = 0; w.Y += lh + gap; }
        }
    }

    private static void DrawChart(Writer w, DhDatabase db, TableDef? t, ReportChart chart, List<DataRow> rows)
    {
        var groups = rows.GroupBy(r => Show(db, t, chart.Category, r[chart.Category]))
            .Select(g => (Label: g.Key.Length > 0 ? g.Key : "(blank)", Value: Convert.ToDouble(Aggregate(chart.Aggregate == "Average" ? "Average" : chart.Aggregate, chart.Aggregate == "Count" || chart.Value.Length == 0 ? g.Select(r => (object?)1L) : g.Select(r => r.Table.Columns.Contains(chart.Value) ? r[chart.Value] : null)) ?? 0m, CultureInfo.InvariantCulture)))
            .OrderByDescending(g => g.Value).Take(12).ToList();
        if (chart.Aggregate == "Count") groups = rows.GroupBy(r => Show(db, t, chart.Category, r[chart.Category])).Select(g => (Label: g.Key.Length > 0 ? g.Key : "(blank)", Value: (double)g.Count())).OrderByDescending(g => g.Value).Take(12).ToList();
        if (groups.Count == 0) return;
        double barH = 14, gap = 6;
        double height = groups.Count * (barH + gap) + 34;
        w.Need(height);
        string caption = chart.Title.Length > 0 ? chart.Title : $"{(chart.Aggregate == "Count" ? "Count" : chart.Aggregate + " of " + chart.Value)} by {chart.Category}";
        w.Text(w.Left, w.Y, w.Width, caption, w.Size * 1.1, bold: true);
        w.Y += w.Size * 2;
        double labelW = Math.Min(160, w.Width * 0.3);
        double max = Math.Max(1e-9, groups.Max(g => Math.Abs(g.Value)));
        double barMax = w.Width - labelW - 80;
        var valueField = t?.Field(chart.Value);
        foreach (var (label, value) in groups)
        {
            w.Text(w.Left, w.Y, labelW - 8, label, w.Size * 0.9, align: "Right");
            double len = Math.Max(2, Math.Abs(value) / max * barMax);
            w.Rect(w.Left + labelW, w.Y + 1, len, barH - 2, w.Accent);
            string shown = chart.Aggregate != "Count" && valueField?.Type == FieldType.Currency ? ((decimal)value).ToString("C0", Cul) : value.ToString("#,##0.##", Cul);
            w.Text(w.Left + labelW + len + 6, w.Y, 80, shown, w.Size * 0.85, color: "#566B6E");
            w.Y += barH + gap;
        }
        w.Y += 12;
    }

    // ===== Output =====

    private static Brush BrushOf(string hex)
    {
        try { return new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.Black; }
    }

    /// <summary>Draws a page (in points) onto a WPF drawing context scaled to DIPs.</summary>
    public static void Draw(DrawingContext dc, ReportPage page)
    {
        double s = 96.0 / 72.0;
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, page.Width, page.Height));
        foreach (var op in page.Ops)
        {
            switch (op.Kind)
            {
                case OpKind.Rect:
                    dc.DrawRectangle(BrushOf(op.Fill), null, new Rect(op.X, op.Y, Math.Max(0, op.W), Math.Max(0, op.H)));
                    break;
                case OpKind.Line:
                    dc.DrawLine(new Pen(BrushOf(op.Color), op.Thickness), new Point(op.X, op.Y), new Point(op.W, op.H));
                    break;
                case OpKind.Text:
                    if (op.Text.Length == 0) break;
                    var ft = new FormattedText(op.Text, Cul, FlowDirection.LeftToRight,
                        new Typeface(new FontFamily(Font), op.Italic ? FontStyles.Italic : FontStyles.Normal, op.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                        op.Size, BrushOf(op.Color), 1.0);
                    double tx = op.Align switch { "Right" => op.X + op.W - ft.WidthIncludingTrailingWhitespace, "Center" => op.X + (op.W - ft.WidthIncludingTrailingWhitespace) / 2, _ => op.X };
                    dc.DrawText(ft, new Point(tx, op.Y));
                    break;
            }
        }
        dc.Pop();
    }

    public static DrawingVisual Visual(ReportPage page)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) Draw(dc, page);
        return v;
    }

    public static void SavePdf(List<ReportPage> pages, string path, string title)
    {
        var doc = new PdfSharp.Pdf.PdfDocument();
        doc.Info.Title = title;
        doc.Info.Creator = $"DataHawk {App.VersionText}";
        foreach (var page in pages)
        {
            var p = doc.AddPage();
            p.Width = PdfSharp.Drawing.XUnit.FromPoint(page.Width);
            p.Height = PdfSharp.Drawing.XUnit.FromPoint(page.Height);
            using var g = PdfSharp.Drawing.XGraphics.FromPdfPage(p);
            foreach (var op in page.Ops)
            {
                switch (op.Kind)
                {
                    case OpKind.Rect:
                        g.DrawRectangle(new PdfSharp.Drawing.XSolidBrush(XColor(op.Fill)), op.X, op.Y, Math.Max(0, op.W), Math.Max(0, op.H));
                        break;
                    case OpKind.Line:
                        g.DrawLine(new PdfSharp.Drawing.XPen(XColor(op.Color), op.Thickness), op.X, op.Y, op.W, op.H);
                        break;
                    case OpKind.Text:
                        if (op.Text.Length == 0) break;
                        var style = (op.Bold ? PdfSharp.Drawing.XFontStyleEx.Bold : PdfSharp.Drawing.XFontStyleEx.Regular) | (op.Italic ? PdfSharp.Drawing.XFontStyleEx.Italic : 0);
                        var font = new PdfSharp.Drawing.XFont(Font, op.Size, style);
                        var format = op.Align switch { "Right" => PdfSharp.Drawing.XStringFormats.TopRight, "Center" => PdfSharp.Drawing.XStringFormats.TopCenter, _ => PdfSharp.Drawing.XStringFormats.TopLeft };
                        g.DrawString(op.Text, font, new PdfSharp.Drawing.XSolidBrush(XColor(op.Color)), new PdfSharp.Drawing.XRect(op.X, op.Y, Math.Max(1, op.W), Math.Max(1, op.H)), format);
                        break;
                }
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        doc.Save(path);
    }

    private static PdfSharp.Drawing.XColor XColor(string hex)
    {
        try
        {
            var c = (System.Windows.Media.Color)ColorConverter.ConvertFromString(hex);
            return PdfSharp.Drawing.XColor.FromArgb(c.A, c.R, c.G, c.B);
        }
        catch { return PdfSharp.Drawing.XColors.Black; }
    }

    /// <summary>Prints the pages (asking which printer).</summary>
    public static bool Print(List<ReportPage> pages, string title, bool ask = true)
    {
        var dlg = new System.Windows.Controls.PrintDialog();
        if (ask && dlg.ShowDialog() != true) return false;
        dlg.PrintDocument(new Paginator(pages), title);
        return true;
    }

    private sealed class Paginator(List<ReportPage> pages) : System.Windows.Documents.DocumentPaginator
    {
        public override System.Windows.Documents.DocumentPage GetPage(int pageNumber)
        {
            var p = pages[pageNumber];
            var size = new Size(p.Width * 96 / 72, p.Height * 96 / 72);
            return new System.Windows.Documents.DocumentPage(Visual(p), size, new Rect(size), new Rect(size));
        }
        public override bool IsPageCountValid => true;
        public override int PageCount => pages.Count;
        public override Size PageSize { get => pages.Count > 0 ? new Size(pages[0].Width * 96 / 72, pages[0].Height * 96 / 72) : new Size(816, 1056); set { } }
        public override System.Windows.Documents.IDocumentPaginatorSource? Source => null;
    }

    /// <summary>A report definition made from a table or query (the report wizard's starting point).</summary>
    public static ReportDef AutoReport(DhDatabase db, string source)
    {
        var fields = Queries.FieldsOf(db, source);
        var t = db.Table(source);
        var def = new ReportDef { RecordSource = source, Title = source };
        foreach (var f in fields.Take(7))
        {
            var fd = t?.Field(f);
            def.Columns.Add(new ReportColumn
            {
                Field = f,
                Width = fd?.Type is FieldType.LongText ? 2 : fd?.Type is FieldType.YesNo or FieldType.AutoNumber ? 0.6 : 1,
                Total = fd?.Type == FieldType.Currency ? "Sum" : "None",
            });
        }
        return def;
    }
}
