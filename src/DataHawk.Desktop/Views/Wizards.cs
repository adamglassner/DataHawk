using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views;

/// <summary>The wizards: simple, find-duplicates, find-unmatched and crosstab queries, forms, reports and labels.</summary>
public static class Wizards
{
    private static ComboBox Sources(DhDatabase db, string? pick, bool tablesOnly = false)
    {
        var cb = new ComboBox { MinWidth = 320 };
        foreach (var s in tablesOnly ? db.Tables.Select(t => t.Name) : db.RecordSources) cb.Items.Add(s);
        cb.SelectedItem = pick ?? (cb.Items.Count > 0 ? cb.Items[0] : null);
        return cb;
    }

    private static (StackPanel Panel, Func<List<string>> Picked) FieldChecks(Func<List<string>> fields, ComboBox? source, bool all = true)
    {
        var panel = new StackPanel();
        var list = new WrapPanel { MaxWidth = 460 };
        void Fill()
        {
            list.Children.Clear();
            foreach (var f in fields()) list.Children.Add(new CheckBox { Content = f, Tag = f, IsChecked = all, Margin = new Thickness(0, 3, 14, 3), MinWidth = 130 });
        }
        Fill();
        if (source != null) source.SelectionChanged += (_, _) => Fill();
        var toggles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        toggles.Children.Add(Ui.LabeledButton("All", null, () => { foreach (var c in list.Children.OfType<CheckBox>()) c.IsChecked = true; }, "LinkButton"));
        toggles.Children.Add(Ui.LabeledButton("None", null, () => { foreach (var c in list.Children.OfType<CheckBox>()) c.IsChecked = false; }, "LinkButton").Also(b => b.Margin = new Thickness(12, 0, 0, 0)));
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(toggles);
        return (panel, () => list.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList());
    }

    // ===== Queries =====

    public static void Query(MainWindow main)
    {
        var db = main.Db!;
        var kinds = new[] { "Simple query", "Find duplicates", "Find unmatched", "Crosstab" };
        var kind = HawkDialog.Choices(kinds);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Which wizard?", kind));
        body.Children.Add(Ui.Wrap("Simple: pick fields from a table or query (with totals if you like). Find duplicates: records with the same value. Find unmatched: records with no related record in another table. Crosstab: a summary grid like a pivot table.", muted: true, size: 12.5));
        if (!HawkDialog.Form("Query Wizard", null, body, "Next", Ic.Wand)) return;
        switch (kind.SelectedIndex)
        {
            case 0: Simple(main); break;
            case 1: Duplicates(main); break;
            case 2: Unmatched(main); break;
            default: Crosstab(main); break;
        }
    }

    private static void Simple(MainWindow main)
    {
        var db = main.Db!;
        var source = Sources(db, null);
        var (panel, picked) = FieldChecks(() => source.SelectedItem is string s ? Queries.FieldsOf(db, s) : [], source);
        var totals = HawkDialog.Check("Summary: total the numbers, grouped by the text fields");
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Table or query", source));
        body.Children.Add(HawkDialog.Field("Fields", panel));
        body.Children.Add(totals);
        if (!HawkDialog.Form("Simple Query", null, body, "Finish", Ic.Query, () => picked().Count > 0)) return;
        string src = (string)source.SelectedItem;
        var q = new QueryDef { Type = totals.IsChecked == true ? QueryType.Totals : QueryType.Select, Tables = [new QueryTable { Name = src }] };
        var t = db.Table(src);
        foreach (var f in picked())
        {
            var fd = t?.Field(f);
            var c = new QueryColumn { Field = f, Table = src };
            if (q.Type == QueryType.Totals) c.Total = fd != null && (fd.Type is FieldType.Currency || fd.Type == FieldType.Number && !fd.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase)) ? "Sum" : "Group By";
            q.Columns.Add(c);
        }
        main.OpenNew(new Editors.QueryEditor(db, null, "Datasheet", q));
    }

    private static void Duplicates(MainWindow main)
    {
        var db = main.Db!;
        var source = Sources(db, null);
        var (panel, picked) = FieldChecks(() => source.SelectedItem is string s ? Queries.FieldsOf(db, s) : [], source, all: false);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Look in", source));
        body.Children.Add(HawkDialog.Field("Fields that might be duplicated", panel));
        if (!HawkDialog.Form("Find Duplicates", "Shows values that appear more than once, and how many times.", body, "Finish", Ic.Copy, () => picked().Count > 0)) return;
        string src = (string)source.SelectedItem;
        var fields = picked();
        string cols = string.Join(", ", fields.Select(Sql.Q));
        var q = new QueryDef { SqlMode = true, Sql = $"SELECT {cols}, Count(*) AS [Count] FROM {Sql.Q(src)} GROUP BY {cols} HAVING Count(*) > 1 ORDER BY Count(*) DESC" };
        main.OpenNew(new Editors.QueryEditor(db, null, "Datasheet", q));
    }

    private static void Unmatched(MainWindow main)
    {
        var db = main.Db!;
        var first = Sources(db, null);
        var second = Sources(db, db.RecordSources.Skip(1).FirstOrDefault());
        var f1 = new ComboBox();
        var f2 = new ComboBox();
        void Fill(ComboBox src, ComboBox field)
        {
            field.Items.Clear();
            if (src.SelectedItem is string s) foreach (var f in Queries.FieldsOf(db, s)) field.Items.Add(f);
            if (field.Items.Count > 0) field.SelectedIndex = 0;
        }
        first.SelectionChanged += (_, _) => Fill(first, f1);
        second.SelectionChanged += (_, _) => Fill(second, f2);
        Fill(first, f1);
        Fill(second, f2);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Records in", first));
        body.Children.Add(HawkDialog.Field("that have no match in", second));
        body.Children.Add(HawkDialog.Field($"Matching field in the first", f1));
        body.Children.Add(HawkDialog.Field($"Matching field in the second", f2));
        if (!HawkDialog.Form("Find Unmatched", "For example, customers who have never placed an order.", body, "Finish", Ic.Unlink, () => first.SelectedItem != null && second.SelectedItem != null && !Equals(first.SelectedItem, second.SelectedItem))) return;
        string a = (string)first.SelectedItem, b = (string)second.SelectedItem;
        var q = new QueryDef
        {
            Tables = [new QueryTable { Name = a }, new QueryTable { Name = b }],
            Joins = [new QueryJoin { Left = a, LeftField = (string)f1.SelectedItem, Right = b, RightField = (string)f2.SelectedItem, Kind = "Left" }],
            Columns = [new QueryColumn { Field = "*", Table = a }, new QueryColumn { Field = (string)f2.SelectedItem, Table = b, Show = false, Criteria = "Is Null" }],
        };
        main.OpenNew(new Editors.QueryEditor(db, null, "Datasheet", q));
    }

    private static void Crosstab(MainWindow main)
    {
        var db = main.Db!;
        var source = Sources(db, null);
        var rows = new ComboBox();
        var cols = new ComboBox();
        var value = new ComboBox();
        var agg = HawkDialog.Choices(["Sum", "Count", "Avg", "Min", "Max"]);
        void Fill()
        {
            foreach (var cb in new[] { rows, cols, value }) cb.Items.Clear();
            if (source.SelectedItem is not string s) return;
            foreach (var f in Queries.FieldsOf(db, s)) { rows.Items.Add(f); cols.Items.Add(f); value.Items.Add(f); }
            if (rows.Items.Count > 0) rows.SelectedIndex = Math.Min(1, rows.Items.Count - 1);
            if (cols.Items.Count > 0) cols.SelectedIndex = Math.Min(2, cols.Items.Count - 1);
            if (value.Items.Count > 0) value.SelectedIndex = value.Items.Count - 1;
        }
        source.SelectionChanged += (_, _) => Fill();
        Fill();
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Table or query", source));
        body.Children.Add(HawkDialog.Field("Row headings", rows));
        body.Children.Add(HawkDialog.Field("Column headings", cols));
        body.Children.Add(HawkDialog.Field("Value", value));
        body.Children.Add(HawkDialog.Field("Calculate", agg));
        if (!HawkDialog.Form("Crosstab Query", "Like a pivot table: one row per row heading, one column per column heading.", body, "Finish", Ic.Grid, () => rows.SelectedItem != null && cols.SelectedItem != null && value.SelectedItem != null)) return;
        string src = (string)source.SelectedItem;
        var q = new QueryDef
        {
            Type = QueryType.Crosstab,
            Tables = [new QueryTable { Name = src }],
            Columns =
            [
                new QueryColumn { Field = (string)rows.SelectedItem, Table = src, Crosstab = "Row Heading", Total = "Group By" },
                new QueryColumn { Field = (string)cols.SelectedItem, Table = src, Crosstab = "Column Heading", Total = "Group By" },
                new QueryColumn { Field = (string)value.SelectedItem, Table = src, Crosstab = "Value", Total = agg.SelectedText },
            ],
        };
        main.OpenNew(new Editors.QueryEditor(db, null, "Datasheet", q));
    }

    // ===== Forms =====

    public static void Form(MainWindow main, string? source = null)
    {
        var db = main.Db!;
        if (db.RecordSources.FirstOrDefault() == null) { HawkDialog.Info("Add a table first", "A form shows the records of a table or query."); return; }
        var src = Sources(db, source);
        var (panel, picked) = FieldChecks(() => src.SelectedItem is string s ? Queries.FieldsOf(db, s) : [], src);
        var layouts = new[] { "Columnar", "Tabular", "Datasheet", "Split" };
        var layout = HawkDialog.Choices(["One record (columnar)", "Multiple items (tabular)", "Datasheet", "Split form"]);
        var title = new TextBox { Text = source ?? "" };
        src.SelectionChanged += (_, _) => title.Text = src.SelectedItem as string ?? "";
        if (title.Text.Length == 0) title.Text = src.SelectedItem as string ?? "";
        var sub = new ComboBox();
        sub.Items.Add("(none)");
        void FillSub()
        {
            while (sub.Items.Count > 1) sub.Items.RemoveAt(1);
            if (src.SelectedItem is string s) foreach (var r in db.Relationships.Where(r => r.PrimaryTable.Equals(s, StringComparison.OrdinalIgnoreCase))) sub.Items.Add(r.RelatedTable);
            sub.SelectedIndex = 0;
        }
        src.SelectionChanged += (_, _) => FillSub();
        FillSub();
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Records from", src));
        body.Children.Add(HawkDialog.Field("Fields", panel));
        body.Children.Add(HawkDialog.Field("Layout", layout));
        body.Children.Add(HawkDialog.Field("Show related records (subform)", sub, "Tables related to this one, like a customer's orders."));
        body.Children.Add(HawkDialog.Field("Title", title));
        if (!HawkDialog.Form("Form Wizard", null, body, "Finish", Ic.FormNew, () => picked().Count > 0)) return;
        string s2 = (string)src.SelectedItem;
        var def = Services.Forms.AutoForm(db, s2, layouts[layout.SelectedIndex], picked(), title.Text.Trim());
        if (sub.SelectedItem is string child && child != "(none)" && db.Relationships.FirstOrDefault(r => r.PrimaryTable.Equals(s2, StringComparison.OrdinalIgnoreCase) && r.RelatedTable == child) is { } rel)
            Services.Forms.AddSubform(def, child, rel.PrimaryField, rel.RelatedField, child);
        main.OpenNew(new Editors.FormEditor(db, null, "Form", start: def));
    }

    // ===== Reports =====

    public static void Report(MainWindow main, string? source = null)
    {
        var db = main.Db!;
        if (db.RecordSources.FirstOrDefault() == null) { HawkDialog.Info("Add a table first", "A report prints the records of a table or query."); return; }
        var src = Sources(db, source);
        var (panel, picked) = FieldChecks(() => src.SelectedItem is string s ? Queries.FieldsOf(db, s).Take(8).ToList() : [], src);
        var group = new ComboBox();
        var sort = new ComboBox();
        void Fill()
        {
            group.Items.Clear(); sort.Items.Clear();
            group.Items.Add("(none)"); sort.Items.Add("(none)");
            if (src.SelectedItem is string s) foreach (var f in Queries.FieldsOf(db, s)) { group.Items.Add(f); sort.Items.Add(f); }
            group.SelectedIndex = 0; sort.SelectedIndex = 0;
        }
        src.SelectionChanged += (_, _) => Fill();
        Fill();
        var kinds = new[] { "Tabular", "Columnar", "Summary", "Labels" };
        var kind = HawkDialog.Choices(["Rows (tabular)", "One record per block", "Group totals only", "Mailing labels"]);
        var landscape = HawkDialog.Check("Landscape");
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Records from", src));
        body.Children.Add(HawkDialog.Field("Fields", panel));
        body.Children.Add(HawkDialog.Field("Group by", group));
        body.Children.Add(HawkDialog.Field("Sort by", sort));
        body.Children.Add(HawkDialog.Field("Kind", kind));
        body.Children.Add(landscape);
        if (!HawkDialog.Form("Report Wizard", null, body, "Finish", Ic.Report, () => picked().Count > 0)) return;
        string s2 = (string)src.SelectedItem;
        var def = Reports.AutoReport(db, s2);
        var t = db.Table(s2);
        def.Kind = kinds[kind.SelectedIndex];
        def.Columns = picked().Select(f => new ReportColumn { Field = f, Total = t?.Field(f)?.Type == FieldType.Currency ? "Sum" : "None" }).ToList();
        def.GroupBy = group.SelectedItem is string g && g != "(none)" ? [g] : [];
        def.Sort = sort.SelectedItem is string so && so != "(none)" ? [new ReportSort { Field = so }] : [];
        def.Landscape = landscape.IsChecked == true;
        if (def.Kind == "Labels") def.LabelTemplate = string.Join("\n", picked().Take(4).Select(f => $"[{f}]"));
        if (def.Kind == "Summary" && def.GroupBy.Count == 0 && picked().Count > 0) def.GroupBy = [picked()[0]];
        main.OpenNew(new Editors.ReportEditor(db, null, "Preview", start: def));
    }
}
