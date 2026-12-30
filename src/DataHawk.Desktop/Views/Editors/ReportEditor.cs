using System.Data;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views.Editors;

/// <summary>
/// A report in Print Preview (pages as they'll print, zoom, print, save as PDF) or Design view (record source,
/// columns, grouping, sorting, totals, labels, chart and page setup, with a live preview beside it).
/// </summary>
public sealed class ReportEditor : DocumentEditor
{
    public ReportDef Def { get; private set; }
    public List<ReportPage> Pages { get; private set; } = [];
    public string Where { get; private set; }
    public string? Problem { get; private set; }
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly StackPanel _pagesPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 24) };
    private double _zoom = 1;
    private TextBlock? _zoomText;
    private readonly ContentControl _props = new() { Focusable = false };
    private readonly System.Windows.Threading.DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(450) };

    public override string[] Views => ["Preview", "Design"];

    public ReportEditor(DhDatabase db, string? name, string view = "Preview", string where = "", ReportDef? start = null) : base(db, ObjectKind.Report, name ?? "")
    {
        Where = where;
        if (name != null)
        {
            var o = db.Object(ObjectKind.Report, name) ?? throw new DbUserException($"There's no report called {name}.");
            Def = Reports.Def(o);
        }
        else
        {
            Def = start ?? new ReportDef { Title = "New report" };
            IsDirty = true;
            if (start == null) view = "Design";
        }
        _refresh.Tick += (_, _) => { _refresh.Stop(); Render(); };
        Content = _host;
        SetView(view == "Design" ? "Design" : "Preview");
    }

    public override void SetView(string view)
    {
        View = view;
        if (view == "Design") BuildDesign(); else BuildPreview();
        RaiseChanged();
    }

    /// <summary>Lays out the pages again from the current records.</summary>
    public void Render()
    {
        Problem = null;
        Pages = [];
        try
        {
            if (Def.RecordSource.Trim().Length == 0) Problem = "Choose a Record Source (a table or query) for the report.";
            else
            {
                var data = Reports.Data(Db, Def, Where, QueryEditor.Ask);
                if (data == null) Problem = "A parameter was cancelled.";
                else Pages = Reports.Layout(Db, Def, data, Def.Title.Length > 0 ? Def.Title : Caption);
            }
        }
        catch (Exception ex) when (ex is DbUserException or Microsoft.Data.Sqlite.SqliteException or EvaluateException or FormatException or InvalidOperationException)
        {
            Problem = ex.Message.Replace("SQLite Error 1: ", "");
        }
        DrawPages();
        Status = (View == "Design" ? "Design View" : "Print Preview") + $"  ·  {Caption}  ·  " + (Problem ?? $"{Pages.Count} page{(Pages.Count == 1 ? "" : "s")}");
    }

    private void DrawPages()
    {
        _pagesPanel.Children.Clear();
        if (Problem != null)
        {
            _pagesPanel.Children.Add(Ui.Text(Problem, muted: true).Also(t => { t.Margin = new Thickness(0, 40, 0, 0); t.MaxWidth = 460; t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; }));
            return;
        }
        double zoom = View == "Design" ? 0.62 : _zoom;
        int shown = 0;
        foreach (var page in Pages)
        {
            if (++shown > 60) { _pagesPanel.Children.Add(Ui.Text($"…and {Pages.Count - 60} more pages (print or save a PDF to see them all).", muted: true)); break; }
            var host = new PageVisual(page) { Width = page.Width * 96 / 72, Height = page.Height * 96 / 72, LayoutTransform = new ScaleTransform(zoom, zoom) };
            var sheet = new Border
            {
                Background = Brushes.White,
                Child = host,
                Margin = new Thickness(0, 0, 0, 18),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.18, Direction = 270 },
            };
            _pagesPanel.Children.Add(sheet);
        }
        if (_zoomText != null) _zoomText.Text = $"{_zoom * 100:0}%";
    }

    /// <summary>Draws one page of report ops.</summary>
    private sealed class PageVisual(ReportPage page) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => Reports.Draw(dc, page);
    }

    // ===================== Preview =====================

    private void BuildPreview()
    {
        var dock = new DockPanel();
        var scroll = new ScrollViewer { Content = _pagesPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.SetResourceReference(BackgroundProperty, "Brush.Canvas");
        DetachPages();
        dock.Children.Add(scroll);
        _host.Content = dock;
        _zoomText = Ui.Text("100%", size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.MinWidth = 44; t.TextAlignment = TextAlignment.Center; });
        Tools = ToolRow(
            Tool(Ic.Print, "Print", Print, "Print (Ctrl+P)"),
            Tool(Ic.Pdf, "PDF", SavePdf, "Save as a PDF"),
            Tool(Ic.Export, "Export", () => MainWindow.Instance?.ExportObject(ObjectKind.Report, ObjectName), "Export the report's records"),
            Sep(),
            Tool(Ic.ZoomOut, "Zoom out", () => SetZoom(_zoom - 0.15), "Zoom out", false),
            _zoomText,
            Tool(Ic.ZoomIn, "Zoom in", () => SetZoom(_zoom + 0.15), "Zoom in", false),
            Tool(Ic.PageFit, "Fit", () => SetZoom(0.75), "Fit the page", false),
            Sep(),
            Tool(Ic.Refresh, "Refresh", Render, "Read the records again"),
            Tool(Ic.Design, "Design", () => SetView("Design"), "Design view"));
        Render();
    }

    private void DetachPages()
    {
        if (_pagesPanel.Parent is ScrollViewer sv) sv.Content = null;
        else if (_pagesPanel.Parent is Decorator d) d.Child = null;
        else if (_pagesPanel.Parent is Panel p) p.Children.Remove(_pagesPanel);
    }

    private void SetZoom(double z)
    {
        _zoom = Math.Clamp(z, 0.3, 2.5);
        DrawPages();
    }

    public override void Requery() => Render();

    public override void Print()
    {
        if (Pages.Count == 0) Render();
        if (Problem != null) { HawkDialog.Error("The report can't be printed", Problem); return; }
        Reports.Print(Pages, Caption);
    }

    public void SavePdf()
    {
        if (Pages.Count == 0) Render();
        if (Problem != null) { HawkDialog.Error("The report can't be saved", Problem); return; }
        string? path = FileActions.PickSavePath(FileActions.SafeFileName(Caption) + ".pdf", "PDF (*.pdf)|*.pdf", "Save as PDF");
        if (path == null) return;
        Reports.SavePdf(Pages, path, Caption);
        Toaster.Show($"Saved {Path.GetFileName(path)}.");
        if (!SelfTest.IsRunning) FileActions.Open(path);
    }

    // ===================== Design =====================

    private void BuildDesign()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var propsBorder = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(18, 14, 18, 14) };
        propsBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        propsBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        propsBorder.Child = new ScrollViewer { Content = Detach(_props), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        root.Children.Add(propsBorder.At(0));
        DetachPages();
        var scroll = new ScrollViewer { Content = _pagesPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.SetResourceReference(BackgroundProperty, "Brush.Canvas");
        root.Children.Add(scroll.At(1));
        _host.Content = root;
        BuildProps();
        Tools = ToolRow(
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Tool(Ic.Eye, "Preview", () => SetView("Preview"), "Print Preview"),
            Sep(),
            Tool(Ic.Wand, "All fields", AllFields, "Use every field as a column"));
        Render();
    }

    private void Edited() { MarkDirty(); _refresh.Stop(); _refresh.Start(); }

    private List<string> SourceFields => Def.RecordSource.Length > 0 ? Queries.FieldsOf(Db, Def.RecordSource) : [];

    private void AllFields()
    {
        Def.Columns = SourceFields.Select(f => new ReportColumn { Field = f, Total = Db.Table(Def.RecordSource)?.Field(f)?.Type == FieldType.Currency ? "Sum" : "None" }).ToList();
        MarkDirty();
        BuildDesign();
    }

    private void BuildProps()
    {
        var sp = new StackPanel();
        TextBox Box(string value, Action<string> set, bool multi = false)
        {
            var b = new TextBox { Text = value, AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multi ? 64 : 0 };
            b.TextChanged += (_, _) => { set(b.Text); Edited(); };
            return b;
        }
        ComboBox Combo(IEnumerable<string> items, string value, Action<string> set, bool rebuild = false, bool editable = false)
        {
            var cb = new ComboBox { IsEditable = editable };
            foreach (var i in items) cb.Items.Add(i);
            if (editable) cb.Text = value; else cb.SelectedItem = cb.Items.Cast<string>().FirstOrDefault(i => i.Equals(value, StringComparison.OrdinalIgnoreCase));
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string s) { set(s); Edited(); if (rebuild) Dispatcher.BeginInvoke(BuildProps); } };
            if (editable) cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { set(cb.Text); Edited(); }));
            return cb;
        }
        CheckBox Check(string text, bool on, Action<bool> set)
        {
            var ch = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 2, 0, 8) };
            ch.Click += (_, _) => { set(ch.IsChecked == true); Edited(); };
            return ch;
        }
        FrameworkElement Section(string title) => Ui.Text(title, muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 14, 0, 8));

        var fields = SourceFields;
        sp.Children.Add(Section("REPORT"));
        sp.Children.Add(HawkDialog.Field("Record Source", Combo(Db.RecordSources, Def.RecordSource, v => { Def.RecordSource = v; if (Def.Columns.Count == 0) Def.Columns = Queries.FieldsOf(Db, v).Take(6).Select(f => new ReportColumn { Field = f }).ToList(); }, rebuild: true)));
        sp.Children.Add(HawkDialog.Field("Title", Box(Def.Title, v => Def.Title = v)));
        sp.Children.Add(HawkDialog.Field("Kind", Combo(["Tabular", "Columnar", "Labels", "Summary"], Def.Kind, v => Def.Kind = v, rebuild: true), "Tabular lists records in rows; Columnar puts one record per block; Labels prints mailing labels; Summary shows only group totals."));

        if (Def.Kind == "Labels")
        {
            sp.Children.Add(HawkDialog.Field("Label text", Box(Def.LabelTemplate, v => Def.LabelTemplate = v, multi: true), "Use [Field] for values, like [FirstName] [LastName], one line each."));
            sp.Children.Add(HawkDialog.Field("Labels across", Combo(["1", "2", "3", "4"], Def.LabelColumns.ToString(), v => Def.LabelColumns = int.Parse(v))));
            sp.Children.Add(HawkDialog.Field("Label height (points)", Combo(["72", "96", "120", "144"], Def.LabelHeight.ToString("0"), v => Def.LabelHeight = double.TryParse(v, out var h) ? Math.Clamp(h, 36, 400) : 96, editable: true)));
        }
        else
        {
            sp.Children.Add(Section("COLUMNS"));
            for (int i = 0; i < Def.Columns.Count; i++)
            {
                var col = Def.Columns[i];
                int index = i;
                var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Combo(fields, col.Field, v => col.Field = v).Also(c => c.Margin = new Thickness(0, 0, 4, 0)).At(0));
                g.Children.Add(Combo(["None", "Sum", "Avg", "Count", "Min", "Max"], col.Total, v => col.Total = v).Also(c => { c.Margin = new Thickness(0, 0, 4, 0); c.ToolTip = "Total"; }).At(1));
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                actions.Children.Add(Ui.IconAction(Ic.ArrowUp, "Move up", () => { if (index > 0) { (Def.Columns[index], Def.Columns[index - 1]) = (Def.Columns[index - 1], Def.Columns[index]); Edited(); BuildProps(); } }, 11));
                actions.Children.Add(Ui.IconAction(Ic.Edit, "Caption and width", () => EditColumn(col), 11));
                actions.Children.Add(Ui.IconAction(Ic.Delete, "Remove", () => { Def.Columns.RemoveAt(index); Edited(); BuildProps(); }, 11));
                g.Children.Add(actions.At(2));
                sp.Children.Add(g);
            }
            sp.Children.Add(Ui.LabeledButton("Add column", Ic.Add, () => { Def.Columns.Add(new ReportColumn { Field = fields.FirstOrDefault(f => Def.Columns.All(c => c.Field != f)) ?? "" }); Edited(); BuildProps(); }, "GhostButton").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));

            sp.Children.Add(Section("GROUPING AND SORTING"));
            sp.Children.Add(HawkDialog.Field("Group by", Combo(new[] { "(none)" }.Concat(fields), Def.GroupBy.FirstOrDefault() ?? "(none)", v => Def.GroupBy = v == "(none)" ? [] : [v])));
            sp.Children.Add(HawkDialog.Field("Then group by", Combo(new[] { "(none)" }.Concat(fields), Def.GroupBy.Skip(1).FirstOrDefault() ?? "(none)", v => { var first = Def.GroupBy.FirstOrDefault(); Def.GroupBy = first == null ? [] : v == "(none)" ? [first] : [first, v]; })));
            var sort = Def.Sort.FirstOrDefault();
            sp.Children.Add(HawkDialog.Field("Sort by", Combo(new[] { "(none)" }.Concat(fields), sort?.Field ?? "(none)", v => { bool desc = Def.Sort.FirstOrDefault()?.Descending ?? false; Def.Sort = v == "(none)" ? [] : [new ReportSort { Field = v, Descending = desc }]; })));
            sp.Children.Add(Check("Largest / newest / Z first", sort?.Descending ?? false, v => { if (Def.Sort.Count > 0) Def.Sort[0].Descending = v; }));
            sp.Children.Add(Check("Totals for each group", Def.GroupTotals, v => Def.GroupTotals = v));
            sp.Children.Add(Check("Grand totals at the end", Def.GrandTotals, v => Def.GrandTotals = v));

            sp.Children.Add(Section("CHART"));
            var chart = Def.Chart;
            sp.Children.Add(Check("Show a bar chart at the top", chart != null, v => { Def.Chart = v ? new ReportChart { Category = Def.GroupBy.FirstOrDefault() ?? fields.FirstOrDefault() ?? "", Value = Def.Columns.FirstOrDefault(c => c.Total != "None")?.Field ?? "", Aggregate = "Sum" } : null; Dispatcher.BeginInvoke(BuildProps); }));
            if (chart != null)
            {
                sp.Children.Add(HawkDialog.Field("Bars for each", Combo(fields, chart.Category, v => chart.Category = v)));
                sp.Children.Add(HawkDialog.Field("Value", Combo(new[] { "" }.Concat(fields), chart.Value, v => chart.Value = v), "Blank counts records."));
                sp.Children.Add(HawkDialog.Field("Measure", Combo(["Sum", "Avg", "Count", "Min", "Max"], chart.Aggregate, v => chart.Aggregate = v)));
                sp.Children.Add(HawkDialog.Field("Chart title", Box(chart.Title, v => chart.Title = v)));
            }
        }

        sp.Children.Add(Section("PAGE"));
        sp.Children.Add(Check("Landscape", Def.Landscape, v => Def.Landscape = v));
        sp.Children.Add(Check("Print the date", Def.ShowDate, v => Def.ShowDate = v));
        sp.Children.Add(Check("Page numbers", Def.ShowPageNumbers, v => Def.ShowPageNumbers = v));
        sp.Children.Add(HawkDialog.Field("Font size", Combo(["8", "9", "10", "11", "12", "14"], Def.FontSize.ToString("0", CultureInfo.InvariantCulture), v => Def.FontSize = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 10)));
        sp.Children.Add(HawkDialog.Field("Accent color", Combo(["", "#0E7C86", "#2563EB", "#7C3AED", "#C2410C", "#15803D", "#334155"], Def.Color, v => Def.Color = v, editable: true), "Blank uses teal."));
        sp.Children.Add(HawkDialog.Field("Footer text", Box(Def.Footer, v => Def.Footer = v)));
        _props.Content = sp;
    }

    private void EditColumn(ReportColumn col)
    {
        var caption = new TextBox { Text = col.Caption, MinWidth = 280 };
        var width = HawkDialog.Choices(["Narrow", "Normal", "Wide", "Widest"], col.Width switch { < 0.9 => 0, < 1.4 => 1, < 2.4 => 2, _ => 3 });
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Heading", caption, "Blank uses the field's caption."));
        body.Children.Add(HawkDialog.Field("Width", width));
        if (!HawkDialog.Form($"Column: {col.Field}", null, body, "OK", Ic.Edit)) return;
        col.Caption = caption.Text.Trim();
        col.Width = width.SelectedIndex switch { 0 => 0.6, 1 => 1, 2 => 2, _ => 3 };
        Edited();
    }

    public override bool Save()
    {
        string? name = IsNew ? AskName(Db.UniqueName(Def.Title.Length > 0 ? Def.Title : "Report1", ObjectKind.Report)) : ObjectName;
        if (name == null) return false;
        Db.SaveObject(ObjectKind.Report, name, Defs.Write(Def), originalName: IsNew ? null : ObjectName);
        ObjectName = name;
        MarkClean();
        Db.RaiseChanged();
        Toaster.Show($"{name} saved.");
        return true;
    }
}
