using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DataHawk.Models;
using DataHawk.Services;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;

namespace DataHawk.Views.Editors;

/// <summary>
/// A query in Datasheet view (its results), Design view (tables, joins and the design grid with criteria, sorting,
/// totals, crosstab headings and action-query settings) or SQL view (Access-style SQL).
/// </summary>
public sealed class QueryEditor : DocumentEditor
{
    public QueryDef Def { get; private set; }
    public QueryResult? Result { get; private set; }
    private readonly ContentControl _host = new() { Focusable = false };
    private TextEditor? _sql;

    public override string[] Views => ["Datasheet", "Design", "SQL"];

    public QueryEditor(DhDatabase db, string? name, string view = "Datasheet", QueryDef? start = null) : base(db, ObjectKind.Query, name ?? "")
    {
        if (name != null)
        {
            var o = db.Object(ObjectKind.Query, name) ?? throw new DbUserException($"There's no query called {name}.");
            Def = Queries.Def(o);
        }
        else
        {
            Def = start ?? new QueryDef();
            IsDirty = true;
            if (start == null) view = "Design";
        }
        Content = _host;
        SetView(view is "Design" or "SQL" ? view : "Datasheet");
    }

    public static string? Ask(string prompt) => SelfTest.IsRunning ? SelfTest.ParameterAnswer(prompt) : HawkDialog.Input("Enter Parameter Value", prompt, "", "OK", label: prompt, glyph: Ic.Query);

    public static bool ConfirmAction(string message) =>
        SelfTest.IsRunning || !App.Settings.ConfirmActionQueries || HawkDialog.Confirm("Run this action query?", message, "Yes", "No", Ic.Warning);

    public bool IsAction => Def.Type is QueryType.MakeTable or QueryType.Append or QueryType.Update or QueryType.Delete
        || Def.SqlMode && Queries.IsActionSql(Def.Sql);

    public override void SetView(string view)
    {
        if (View == "SQL" && view != "SQL") TakeSql();
        if (view == "Design" && Def.SqlMode)
        {
            int c = HawkDialog.Choose("This query is written in SQL", "Design view shows queries built in the designer. Go back to the designer version? Your SQL changes are lost.", ["Stay in SQL", "Use the designer"], 0, 0, Ic.Code);
            if (c != 1) { if (View.Length == 0) view = "SQL"; else return; }
            else { Def.SqlMode = false; Def.Sql = ""; MarkDirty(); }
        }
        View = view;
        switch (view)
        {
            case "Design": BuildDesign(); break;
            case "SQL": BuildSql(); break;
            default: BuildDatasheet(); break;
        }
        RaiseChanged();
    }

    private void TakeSql()
    {
        if (_sql == null) return;
        string text = _sql.Text.Trim();
        string built = Def.SqlMode ? Def.Sql : SafeBuild();
        if (text != built.Trim())
        {
            Def.SqlMode = true;
            Def.Sql = text;
            MarkDirty();
        }
    }

    private string SafeBuild()
    {
        try { return Queries.BuildSql(Def, Db); }
        catch (DbUserException) { return ""; }
    }

    public string CurrentSql => View == "SQL" && _sql != null ? _sql.Text : Def.SqlMode ? Def.Sql : SafeBuild();

    // ===================== Datasheet =====================

    private void BuildDatasheet()
    {
        Tools = ToolRow(
            Tool(Ic.Play, IsAction ? "Run" : "Run again", Run, IsAction ? "Run the action query (changes records)" : "Run the query again (F5)"),
            Tool(Ic.Design, "Design", () => SetView("Design"), "Design view"),
            Tool(Ic.Code, "SQL", () => SetView("SQL"), "SQL view"),
            Sep(),
            Tool(Ic.Export, "Export", ExportResults, "Export these results"),
            Tool(Ic.Report, "Report", MakeReport, "Make a report from this query"),
            Tool(Ic.Print, "Print", Print, "Print the results"));
        if (IsAction)
        {
            var sp = new StackPanel { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Icon(Ic.Lightning, 34, "Brush.Amber").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 12); }));
            sp.Children.Add(Ui.Text($"{TypeLabel(Def)} query", size: 18, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            sp.Children.Add(Ui.Wrap(ActionHelp(), muted: true, size: 13.5, lineHeight: 20).Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 8, 0, 18); }));
            var run = Ui.LabeledButton("Run it now", Ic.Play, () => Guard(Run), "PrimaryButton").Also(b => b.HorizontalAlignment = HorizontalAlignment.Center);
            sp.Children.Add(run);
            if (Result is { IsAction: true, Message.Length: > 0 }) sp.Children.Add(Ui.Text(Result.Message, size: 13, brushKey: "Brush.Accent").Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 14, 0, 0); }));
            _host.Content = sp;
            Status = $"{TypeLabel(Def)} query  ·  {Caption}";
            return;
        }
        try
        {
            Result = Queries.Run(Db, Def, Ask);
            if (Result.Cancelled) { _host.Content = Message(Ic.Query, "The query didn't run", "A parameter was cancelled. Click Run again to answer it."); Status = "Cancelled"; return; }
            _host.Content = ResultGrid.WithStatus(Result.Data, "No records match this query.");
            Status = $"Datasheet View  ·  {Caption}  ·  {Result.Data.Rows.Count:#,##0} records  ·  query results can't be edited here, open the table to change records";
        }
        catch (Exception ex) when (ex is DbUserException or Microsoft.Data.Sqlite.SqliteException or FormatException or InvalidOperationException)
        {
            _host.Content = Message(Ic.Warning, "This query has a problem", Clean(ex.Message) + "\n\nOpen Design view or SQL view to fix it.");
            Status = "The query couldn't run";
        }
    }

    private static string Clean(string m) => m.Replace("SQLite Error 1: ", "").Replace("'", "'").Trim();

    private static FrameworkElement Message(string glyph, string title, string text)
    {
        var sp = new StackPanel { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Icon(glyph, 30, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 10); }));
        sp.Children.Add(Ui.Text(title, size: 16, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Wrap(text, muted: true, lineHeight: 20).Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 8, 0, 0); }));
        return sp;
    }

    public static string TypeLabel(QueryDef q) => q.Type switch
    {
        QueryType.MakeTable => "Make Table",
        _ => q.Type.ToString(),
    };

    private string ActionHelp() => Def.Type switch
    {
        QueryType.MakeTable => $"Running it puts the results into a new table called {(Def.Target.Length > 0 ? Def.Target : "(not chosen yet)")}, replacing it if it's there.",
        QueryType.Append => $"Running it adds the results as new records in {(Def.Target.Length > 0 ? Def.Target : "(not chosen yet)")}.",
        QueryType.Update => "Running it changes the records that match the criteria, using the Update To values.",
        QueryType.Delete => "Running it deletes every record that matches the criteria.",
        _ => "Running it changes records in the database.",
    } + " You'll be told how many records will change before anything is saved.";

    public void Run()
    {
        CommitEdits();
        if (View == "SQL") TakeSql();
        if (!IsAction) { if (View == "Datasheet") BuildDatasheet(); else SetView("Datasheet"); return; }
        var r = Queries.Run(Db, Def, Ask, ConfirmAction);
        Result = r;
        if (!r.Cancelled) Toaster.Show(r.Message.Length > 0 ? r.Message : "Done.");
        if (View == "Datasheet") BuildDatasheet();
    }

    private void ExportResults()
    {
        if (IsNew) { HawkDialog.Info("Save the query first", "Save the query, then export it."); return; }
        MainWindow.Instance?.ExportObject(ObjectKind.Query, ObjectName);
    }

    private void MakeReport()
    {
        if (IsNew || IsDirty) { if (!Save()) return; }
        MainWindow.Instance?.NewReport(ObjectName);
    }

    public override void Requery() => BuildDatasheetIfShown();
    private void BuildDatasheetIfShown() { if (View == "Datasheet") BuildDatasheet(); }

    public override void Print()
    {
        if (IsAction) return;
        var r = Result ?? Queries.Run(Db, Def, Ask);
        if (r.Cancelled) return;
        var def = new ReportDef { Title = Caption, Columns = r.Data.Columns.Cast<DataColumn>().Take(8).Select(c => new ReportColumn { Field = c.ColumnName }).ToList(), GrandTotals = false, GroupTotals = false };
        Reports.Print(Reports.Layout(Db, def, r.Data, Caption), Caption);
    }

    // ===================== SQL =====================

    private void BuildSql()
    {
        _sql = CodeBox(Def.SqlMode ? Def.Sql : SafeBuild(), "TSQL");
        _sql.TextChanged += (_, _) => MarkDirty();
        var dock = new DockPanel();
        var help = new Border { Padding = new Thickness(16, 8, 16, 8), BorderThickness = new Thickness(0, 1, 0, 0) };
        help.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        help.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        help.Child = Ui.Wrap("Access SQL works here: [Field Names], #1/15/2026# dates, \"text\", Like \"A*\", IIf(), Nz(), Format(), TOP 10, and [Prompts] for parameters. Saved queries can be used like tables.", muted: true, size: 12.5);
        DockPanel.SetDock(help, Dock.Bottom);
        dock.Children.Add(help);
        dock.Children.Add(_sql);
        _host.Content = dock;
        Tools = ToolRow(
            Tool(Ic.Play, IsAction ? "Run" : "Run", Run, "Run (F5)"),
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Sep(),
            Tool(Ic.Check, "Check", CheckSql, "Check the SQL without running it"),
            Tool(Ic.Design, "Design", () => SetView("Design"), "Design view"));
        Status = $"SQL View  ·  {Caption}";
        Dispatcher.BeginInvoke(() => _sql.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    public static TextEditor CodeBox(string text, string highlighting)
    {
        var editor = new TextEditor
        {
            Text = text,
            ShowLineNumbers = true,
            FontSize = 14,
            Padding = new Thickness(10, 8, 10, 8),
            WordWrap = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(highlighting),
        };
        editor.SetResourceReference(FontFamilyProperty, "CodeFont");
        editor.SetResourceReference(BackgroundProperty, "Brush.Surface");
        editor.SetResourceReference(ForegroundProperty, "Brush.Text");
        editor.SetResourceReference(TextEditor.LineNumbersForegroundProperty, "Brush.TextMuted");
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.IndentationSize = 4;
        editor.Options.EnableHyperlinks = false;
        editor.Options.HighlightCurrentLine = true;
        editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(18, 14, 124, 134));
        editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        if (App.Current.Resources["Brush.AccentSoft"] is Brush sel) editor.TextArea.SelectionBrush = sel;
        editor.TextArea.SelectionForeground = null;
        return editor;
    }

    private void CheckSql()
    {
        TakeSql();
        string sql = CurrentSql;
        var t = AccessSql.Translate(Queries.WithSavedQueries(AccessSql.TopToLimit(sql), Db), Queries.KnownNames(Db));
        try
        {
            using var cmd = Db.Command("EXPLAIN " + t.Sql, t.Parameters.Select((p, i) => new KeyValuePair<string, object?>("@p" + i, null)));
            cmd.ExecuteNonQuery();
            HawkDialog.Info("The SQL looks right", t.Parameters.Count > 0 ? $"It asks for {t.Parameters.Count} parameter{(t.Parameters.Count == 1 ? "" : "s")}: {string.Join(", ", t.Parameters)}." : "No problems found.", Ic.CheckCircle);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { HawkDialog.Error("There's a problem in the SQL", Clean(ex.Message)); }
    }

    // ===================== Design =====================

    private static readonly string[] SortChoices = ["", "Ascending", "Descending"];
    private static readonly string[] TotalChoices = ["Group By", "Sum", "Avg", "Min", "Max", "Count", "First", "Last", "Expression", "Where"];
    private static readonly string[] CrosstabChoices = ["", "Row Heading", "Column Heading", "Value"];

    private void BuildDesign()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star), MinHeight = 200 });
        root.Children.Add(TypeBar().At(0, 0));
        root.Children.Add(TablePane().At(0, 1));
        root.Children.Add(new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, Style = Ui.S("GridGripper") }.At(0, 2));
        root.Children.Add(DesignGridPane().At(0, 3));
        _host.Content = root;
        Tools = ToolRow(
            Tool(Ic.Play, IsAction ? "Run" : "Run", Run, "Run (F5)"),
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Sep(),
            Tool(Ic.TableAdd, "Add tables", AddTables, "Add tables and queries"),
            Tool(Ic.Link, "Add join", () => EditJoin(null), "Join two tables on matching fields"),
            Tool(Ic.Add, "Add column", () => AddColumn("", Def.Tables.FirstOrDefault()?.Name ?? ""), "Add a column to the design grid"),
            Tool(Ic.Totals, "Totals", ToggleTotals, "Group and total records"),
            Sep(),
            Tool(Ic.Code, "SQL", () => SetView("SQL"), "SQL view"));
        Status = $"Design View  ·  {Caption}  ·  {TypeLabel(Def)} query";
    }

    private FrameworkElement TypeBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(16, 10, 16, 8) };
        bar.Children.Add(Ui.Text("Query type", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(0, 0, 10, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
        var types = Enum.GetValues<QueryType>();
        var seg = HawkDialog.Choices(types.Select(t => t == QueryType.MakeTable ? "Make Table" : t.ToString()), Array.IndexOf(types, Def.Type));
        seg.Changed += () =>
        {
            Def.Type = types[seg.SelectedIndex];
            if (Def.Type == QueryType.Totals) foreach (var c in Def.Columns) if (c.Total.Length == 0) c.Total = "Group By";
            MarkDirty();
            BuildDesign();
        };
        bar.Children.Add(seg);
        if (Def.Type is QueryType.MakeTable or QueryType.Append)
        {
            bar.Children.Add(Ui.Text(Def.Type == QueryType.MakeTable ? "New table" : "Append to", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(18, 0, 8, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
            var target = new ComboBox { IsEditable = Def.Type == QueryType.MakeTable, Width = 200, Text = Def.Target };
            foreach (var t in Db.Tables.Where(t => !t.IsLinked || t.Schema != "main")) target.Items.Add(t.Name);
            if (Def.Type == QueryType.Append) target.SelectedItem = Def.Target; else target.Text = Def.Target;
            target.SelectionChanged += (_, _) => { if (target.SelectedItem is string s) { Def.Target = s; MarkDirty(); if (Def.Type == QueryType.Append) BuildDesign(); } };
            target.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (target.IsEditable) { Def.Target = target.Text.Trim(); MarkDirty(); } }));
            bar.Children.Add(target);
        }
        if (Def.Type is QueryType.Select or QueryType.Totals or QueryType.MakeTable or QueryType.Append)
        {
            bar.Children.Add(Ui.Text("Top", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(18, 0, 8, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
            var top = new ComboBox { IsEditable = true, Width = 80, Text = Def.Top > 0 ? Def.Top.ToString() : "All", ToolTip = "Return only the first records" };
            foreach (var v in new[] { "All", "5", "10", "25", "100" }) top.Items.Add(v);
            top.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { Def.Top = int.TryParse(top.Text, out var n) && n > 0 ? n : 0; MarkDirty(); }));
            bar.Children.Add(top);
            var distinct = new CheckBox { Content = "Unique values", IsChecked = Def.Distinct, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Leave out duplicate rows" };
            distinct.Click += (_, _) => { Def.Distinct = distinct.IsChecked == true; MarkDirty(); };
            bar.Children.Add(distinct);
        }
        return bar;
    }

    private FrameworkElement TablePane()
    {
        var pane = new Border { Margin = new Thickness(16, 0, 16, 8), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        pane.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        pane.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();
        var joins = new WrapPanel { Margin = new Thickness(12, 4, 12, 10) };
        foreach (var j in Def.Joins)
        {
            var chip = Ui.Chip($"{j.Left}.{j.LeftField}  {(j.Kind == "Inner" ? "=" : j.Kind == "Left" ? "⟕" : "⟖")}  {j.Right}.{j.RightField}", Ic.Link).Also(c => { c.Margin = new Thickness(0, 0, 8, 4); c.Cursor = Cursors.Hand; c.ToolTip = JoinText(j) + "\nClick to change"; });
            var join = j;
            chip.MouseLeftButtonUp += (_, _) => Guard(() => EditJoin(join));
            joins.Children.Add(chip);
        }
        if (Def.Tables.Count > 1 && Def.Joins.Count == 0)
            joins.Children.Add(Ui.Text("These tables aren't joined, so every record is matched with every other one. Click Add join.", size: 12.5, brushKey: "Brush.Amber"));
        DockPanel.SetDock(joins, Dock.Bottom);
        dock.Children.Add(joins);
        var cards = new WrapPanel { Margin = new Thickness(12, 12, 12, 4) };
        foreach (var t in Def.Tables) cards.Children.Add(TableCard(t));
        var add = new Button { Style = Ui.S("GhostButton"), Width = 160, Height = 120, Margin = new Thickness(0, 0, 12, 12), Content = new StackPanel().Also(s =>
        {
            s.Children.Add(Ui.Icon(Ic.TableAdd, 22, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
            s.Children.Add(Ui.Text("Add tables", size: 12.5).Also(x => { x.Margin = new Thickness(0, 6, 0, 0); x.HorizontalAlignment = HorizontalAlignment.Center; }));
        }) };
        add.Click += (_, _) => Guard(AddTables);
        cards.Children.Add(add);
        dock.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        pane.Child = dock;
        return pane;
    }

    private static string JoinText(QueryJoin j) => j.Kind switch
    {
        "Left" => $"All records from {j.Left}, and only matching ones from {j.Right}",
        "Right" => $"All records from {j.Right}, and only matching ones from {j.Left}",
        _ => "Only records where the joined fields match",
    };

    private FrameworkElement TableCard(QueryTable qt)
    {
        var card = new Border { Width = 190, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(10, 7, 4, 6) };
        var remove = Ui.IconAction(Ic.Dismiss, "Remove from the query", () => RemoveTable(qt.Name), 11);
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        bool isQuery = Db.Table(qt.Name) == null;
        head.Children.Add(Ui.Icon(isQuery ? Ic.Query : Ic.Table, 13, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 7, 0); DockPanel.SetDock(i, Dock.Left); }));
        head.Children.Add(Ui.Text(qt.Name, size: 13, weight: FontWeights.SemiBold).Also(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; }));
        sp.Children.Add(head);
        sp.Children.Add(Ui.Separator(false));
        var list = new StackPanel();
        var fields = new List<(string Name, bool Key)> { ("*", false) };
        if (Db.Table(qt.Name) is { } td) fields.AddRange(td.Fields.Select(f => (f.Name, f.PrimaryKey)));
        else fields.AddRange(Queries.FieldsOf(Db, qt.Name).Select(f => (f, false)));
        foreach (var (name, key) in fields)
        {
            var row = new Border { Padding = new Thickness(10, 3, 10, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = name == "*" ? "All fields" : "Click to add to the grid" };
            var r = new StackPanel { Orientation = Orientation.Horizontal };
            if (key) r.Children.Add(Ui.Icon(Ic.Key, 10, "Brush.Amber", true).Also(i => i.Margin = new Thickness(0, 0, 5, 0)));
            r.Children.Add(Ui.Text(name, size: 12.5, weight: key ? FontWeights.SemiBold : FontWeights.Normal));
            row.Child = r;
            row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Brush.HoverOverlay");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            string n = name;
            row.MouseLeftButtonUp += (_, _) => Guard(() => AddColumn(n, qt.Name));
            list.Children.Add(row);
        }
        sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 2, 0, 6) });
        card.Child = sp;
        return card;
    }

    public void AddTable(string name)
    {
        if (Def.Tables.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Def.Tables.Add(new QueryTable { Name = name });
        // Join it to tables already in the query the way the relationships say.
        foreach (var other in Def.Tables.Where(t => t.Name != name))
            foreach (var r in Db.Relationships.Where(r => r.Involves(name) && r.Involves(other.Name)))
                if (!Def.Joins.Any(j => (j.Left == r.PrimaryTable && j.Right == r.RelatedTable) || (j.Left == r.RelatedTable && j.Right == r.PrimaryTable)))
                    Def.Joins.Add(new QueryJoin { Left = r.PrimaryTable, LeftField = r.PrimaryField, Right = r.RelatedTable, RightField = r.RelatedField });
        MarkDirty();
    }

    private void AddTables()
    {
        var checks = new StackPanel();
        foreach (var name in Db.RecordSources.Where(n => n != ObjectName))
        {
            bool isQuery = Db.Table(name) == null;
            checks.Children.Add(new CheckBox { Content = (isQuery ? "Query: " : "") + name, Tag = name, IsChecked = false, Margin = new Thickness(0, 3, 0, 3), IsEnabled = !Def.Tables.Any(t => t.Name == name) });
        }
        var scroll = new ScrollViewer { Content = checks, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinWidth = 320 };
        if (!HawkDialog.Form("Add tables", "Pick the tables and queries this query uses. Related tables are joined for you.", scroll, "Add", Ic.TableAdd)) return;
        foreach (var c in checks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true)) AddTable((string)c.Tag);
        BuildDesign();
    }

    private void RemoveTable(string name)
    {
        Def.Tables.RemoveAll(t => t.Name == name);
        Def.Joins.RemoveAll(j => j.Left == name || j.Right == name);
        Def.Columns.RemoveAll(c => c.Table == name);
        MarkDirty();
        BuildDesign();
    }

    private void EditJoin(QueryJoin? join)
    {
        if (Def.Tables.Count < 2) { HawkDialog.Info("Add another table", "A join connects two tables in the query. Add at least two first."); return; }
        var names = Def.Tables.Select(t => t.Name).ToList();
        var left = new ComboBox { MinWidth = 200 };
        var leftField = new ComboBox { MinWidth = 200 };
        var right = new ComboBox { MinWidth = 200 };
        var rightField = new ComboBox { MinWidth = 200 };
        foreach (var n in names) { left.Items.Add(n); right.Items.Add(n); }
        void Fill(ComboBox table, ComboBox field, string? select)
        {
            field.Items.Clear();
            if (table.SelectedItem is string t) foreach (var f in Queries.FieldsOf(Db, t)) field.Items.Add(f);
            field.SelectedItem = select;
            if (field.SelectedIndex < 0 && field.Items.Count > 0) field.SelectedIndex = 0;
        }
        left.SelectionChanged += (_, _) => Fill(left, leftField, null);
        right.SelectionChanged += (_, _) => Fill(right, rightField, null);
        left.SelectedItem = join?.Left ?? names[0];
        right.SelectedItem = join?.Right ?? names[1];
        Fill(left, leftField, join?.LeftField);
        Fill(right, rightField, join?.RightField);
        var kinds = new[] { "Inner", "Left", "Right" };
        var kind = HawkDialog.Choices(["Only matching", "All from the first", "All from the second"], Math.Max(0, Array.IndexOf(kinds, join?.Kind ?? "Inner")));
        var body = new StackPanel();
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new StackPanel().Also(s => { s.Children.Add(HawkDialog.Field("First table", left)); s.Children.Add(HawkDialog.Field("Field", leftField)); }).At(0));
        g.Children.Add(new StackPanel().Also(s => { s.Children.Add(HawkDialog.Field("Second table", right)); s.Children.Add(HawkDialog.Field("Field", rightField)); }).At(2));
        body.Children.Add(g);
        body.Children.Add(HawkDialog.Field("Include", kind));
        bool remove = false;
        if (join != null)
            body.Children.Add(Ui.LabeledButton("Remove this join", Ic.Unlink, () => { remove = true; HawkDialog.CloseCurrent(true); }, "GhostButton").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        if (!HawkDialog.Form(join == null ? "Add a join" : "Join properties", "Records are matched where the two fields are equal.", body, "OK", Ic.Link,
            () => left.SelectedItem is string l && right.SelectedItem is string r && l != r && leftField.SelectedItem != null && rightField.SelectedItem != null || remove)) return;
        if (remove && join != null) Def.Joins.Remove(join);
        else
        {
            var j = join ?? new QueryJoin();
            j.Left = (string)left.SelectedItem;
            j.LeftField = (string)leftField.SelectedItem;
            j.Right = (string)right.SelectedItem;
            j.RightField = (string)rightField.SelectedItem;
            j.Kind = kinds[kind.SelectedIndex];
            if (join == null) Def.Joins.Add(j);
        }
        MarkDirty();
        BuildDesign();
    }

    public void AddColumn(string field, string table)
    {
        var c = new QueryColumn { Field = field, Table = field.Contains(':') ? "" : table };
        if (Def.Type == QueryType.Totals) c.Total = "Group By";
        if (Def.Type == QueryType.Append && field.Length > 0 && field != "*" && Db.Table(Def.Target)?.Field(field) != null) c.AppendTo = field;
        Def.Columns.Add(c);
        MarkDirty();
        if (View == "Design") BuildDesign();
    }

    private void ToggleTotals()
    {
        Def.Type = Def.Type == QueryType.Totals ? QueryType.Select : QueryType.Totals;
        MarkDirty();
        BuildDesign();
    }

    private FrameworkElement DesignGridPane()
    {
        var rows = new List<string> { "Field", "Table" };
        if (Def.Type == QueryType.Totals || Def.Type == QueryType.Crosstab) rows.Add("Total");
        if (Def.Type == QueryType.Crosstab) rows.Add("Crosstab");
        if (Def.Type == QueryType.Update) rows.Add("Update To");
        if (Def.Type == QueryType.Append) rows.Add("Append To");
        if (Def.Type is not (QueryType.Update or QueryType.Delete)) rows.Add("Sort");
        if (Def.Type is QueryType.Select or QueryType.Totals or QueryType.MakeTable) rows.Add("Show");
        rows.Add("Criteria");
        rows.Add("or");
        var outer = new Grid { Margin = new Thickness(16, 6, 16, 14) };
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        var labels = new StackPanel();
        foreach (var r in rows) labels.Children.Add(Ui.Text(r + ":", muted: true, size: 12.5).Also(t => { t.Height = 34; t.Padding = new Thickness(0, 8, 0, 0); }));
        outer.Children.Add(labels.At(0));
        var cols = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < Def.Columns.Count; i++) cols.Children.Add(ColumnCard(i, rows));
        var addCol = Ui.IconAction(Ic.Add, "Add a column", () => AddColumn("", Def.Tables.FirstOrDefault()?.Name ?? ""), 15).Also(b => { b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(6, 4, 0, 0); });
        cols.Children.Add(addCol);
        outer.Children.Add(new ScrollViewer { Content = cols, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(1));
        if (Def.Columns.Count == 0)
        {
            var hint = Ui.Text("Click fields in the tables above to add them here. Type criteria like >100, \"Shipped\", Like \"A*\", Between #1/1/2026# And #3/31/2026#, or [Which city?] to ask when it runs.", muted: true, size: 12.5)
                .Also(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(40, 8, 0, 0); t.MaxWidth = 520; t.HorizontalAlignment = HorizontalAlignment.Left; t.VerticalAlignment = VerticalAlignment.Top; });
            outer.Children.Add(hint.At(1));
        }
        return outer;
    }

    private FrameworkElement ColumnCard(int index, List<string> rows)
    {
        var c = Def.Columns[index];
        var sp = new StackPanel { Width = 170, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var r in rows)
        {
            FrameworkElement editor;
            switch (r)
            {
                case "Field":
                {
                    var box = new ComboBox { IsEditable = true, Text = c.Field, ToolTip = "A field, *, or an expression like Total: [Quantity]*[Price]" };
                    void Fill()
                    {
                        box.Items.Clear();
                        box.Items.Add("*");
                        if (c.Table.Length > 0) foreach (var f in Queries.FieldsOf(Db, c.Table)) box.Items.Add(f);
                        else foreach (var t in Def.Tables) foreach (var f in Queries.FieldsOf(Db, t.Name)) box.Items.Add(f);
                    }
                    Fill();
                    box.Text = c.Field;
                    box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { c.Field = box.Text; MarkDirty(); }));
                    editor = box;
                    break;
                }
                case "Table":
                {
                    var box = new ComboBox();
                    box.Items.Add("");
                    foreach (var t in Def.Tables) box.Items.Add(t.Name);
                    box.SelectedItem = c.Table;
                    box.SelectionChanged += (_, _) => { c.Table = box.SelectedItem as string ?? ""; MarkDirty(); };
                    editor = box;
                    break;
                }
                case "Total": editor = Pick(TotalChoices, c.Total.Length > 0 ? c.Total : "Group By", v => c.Total = v); break;
                case "Crosstab": editor = Pick(CrosstabChoices, c.Crosstab, v => c.Crosstab = v); break;
                case "Sort": editor = Pick(SortChoices, c.Sort, v => c.Sort = v); break;
                case "Append To":
                {
                    var targetFields = Db.Table(Def.Target)?.Fields.Select(f => f.Name).ToList() ?? [];
                    editor = Pick(new[] { "" }.Concat(targetFields).ToArray(), c.AppendTo, v => c.AppendTo = v);
                    break;
                }
                case "Show":
                {
                    var check = new CheckBox { IsChecked = c.Show, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    check.Click += (_, _) => { c.Show = check.IsChecked == true; MarkDirty(); };
                    editor = new Border { Child = check, Height = 30 };
                    break;
                }
                default:
                {
                    string value = r switch { "Update To" => c.UpdateTo, "Criteria" => c.Criteria, _ => c.Or };
                    var box = new TextBox { Text = value };
                    box.TextChanged += (_, _) =>
                    {
                        switch (r) { case "Update To": c.UpdateTo = box.Text; break; case "Criteria": c.Criteria = box.Text; break; default: c.Or = box.Text; break; }
                        MarkDirty();
                    };
                    editor = box;
                    break;
                }
            }
            editor.Height = 30;
            editor.Margin = new Thickness(0, 2, 0, 2);
            sp.Children.Add(editor);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        actions.Children.Add(Ui.IconAction(Ic.ChevronLeft, "Move left", () => MoveColumn(index, -1), 11));
        actions.Children.Add(Ui.IconAction(Ic.Delete, "Remove column", () => { Def.Columns.RemoveAt(index); MarkDirty(); BuildDesign(); }, 12));
        actions.Children.Add(Ui.IconAction(Ic.ChevronRight, "Move right", () => MoveColumn(index, 1), 11));
        sp.Children.Add(actions);
        return sp;

        ComboBox Pick(string[] items, string value, Action<string> set)
        {
            var box = new ComboBox();
            foreach (var i in items) box.Items.Add(i);
            box.SelectedItem = items.Contains(value) ? value : items[0];
            box.SelectionChanged += (_, _) => { set(box.SelectedItem as string ?? ""); MarkDirty(); };
            return box;
        }
    }

    private void MoveColumn(int index, int delta)
    {
        int to = index + delta;
        if (to < 0 || to >= Def.Columns.Count) return;
        (Def.Columns[index], Def.Columns[to]) = (Def.Columns[to], Def.Columns[index]);
        MarkDirty();
        BuildDesign();
    }

    // ===================== Save =====================

    public override bool Save()
    {
        if (View == "SQL") TakeSql();
        string? name = IsNew ? AskName(Db.UniqueName("Query1", ObjectKind.Query)) : ObjectName;
        if (name == null) return false;
        Db.SaveObject(ObjectKind.Query, name, Defs.Write(Def), originalName: IsNew ? null : ObjectName);
        ObjectName = name;
        MarkClean();
        Db.RaiseChanged();
        Toaster.Show($"{name} saved.");
        return true;
    }

    public override bool SaveAs(string name)
    {
        if (View == "SQL") TakeSql();
        Db.SaveObject(ObjectKind.Query, name, Defs.Write(Def));
        ObjectName = name;
        MarkClean();
        Db.RaiseChanged();
        return true;
    }
}
