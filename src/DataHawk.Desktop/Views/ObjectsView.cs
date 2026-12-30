using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>The Queries, Forms, Reports, Macros and Modules pages: every object of one kind, with ways to make more.</summary>
public sealed class ObjectsView : UserControl
{
    public ObjectsView(MainWindow main, DhDatabase db, ModuleInfo module)
    {
        var kind = module.Kind ?? ObjectKind.Query;
        var sp = new StackPanel();
        var actions = new List<UIElement>();
        switch (kind)
        {
            case ObjectKind.Query:
                actions.Add(PagePart.Action("Query Wizard", Ic.Wand, () => Wizards.Query(main)));
                actions.Add(PagePart.Action("SQL", Ic.Code, () => main.NewQuery(sql: true)));
                actions.Add(PagePart.Action("Query Design", Ic.Add, () => main.NewQuery(), primary: true));
                break;
            case ObjectKind.Form:
                actions.Add(PagePart.Action("Form Wizard", Ic.Wand, () => Wizards.Form(main)));
                actions.Add(PagePart.Action("Blank form", Ic.Layout, () => main.OpenNew(new FormEditor(db, null, "Layout"))));
                actions.Add(PagePart.Action("New form", Ic.Add, () => main.NewForm(), primary: true));
                break;
            case ObjectKind.Report:
                actions.Add(PagePart.Action("Report Wizard", Ic.Wand, () => Wizards.Report(main)));
                actions.Add(PagePart.Action("Labels", Ic.Tag, () => main.NewReport(null, labels: true)));
                actions.Add(PagePart.Action("New report", Ic.Add, () => main.NewReport(null), primary: true));
                break;
            case ObjectKind.Macro:
                actions.Add(PagePart.Action("Data macro", Ic.DbLightning, () => main.NewMacro(data: true)));
                actions.Add(PagePart.Action("New macro", Ic.Add, () => main.NewMacro(), primary: true));
                break;
            default:
                actions.Add(PagePart.Action("Immediate window", Ic.Console, () => main.OpenImmediate()));
                actions.Add(PagePart.Action("New module", Ic.Add, () => main.NewModule(), primary: true));
                break;
        }
        sp.Children.Add(PagePart.Header(module.Title, module.Tagline, actions.ToArray()));
        var objects = db.ObjectsOf(kind).ToList();
        if (objects.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(20, 30, 20, 30), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(Ui.Icon(module.Glyph, 34, "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 10); }));
            empty.Children.Add(Ui.Text($"No {module.Title.ToLowerInvariant()} yet", size: 16, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            empty.Children.Add(Ui.Wrap(Hint(kind), muted: true, lineHeight: 20).Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 520; t.Margin = new Thickness(0, 8, 0, 0); }));
            sp.Children.Add(Ui.Card(empty));
        }
        else
        {
            var list = new StackPanel();
            foreach (var o in objects)
            {
                var obj = o;
                string detail = Detail(db, o);
                var buttons = new List<UIElement>();
                switch (kind)
                {
                    case ObjectKind.Query:
                        buttons.Add(Ui.IconAction(Ic.Design, "Design view", () => main.OpenObject(kind, obj.Name, "Design"), 13));
                        buttons.Add(Ui.IconAction(Ic.Code, "SQL view", () => main.OpenObject(kind, obj.Name, "SQL"), 13));
                        break;
                    case ObjectKind.Form:
                        buttons.Add(Ui.IconAction(Ic.Layout, "Layout view", () => main.OpenObject(kind, obj.Name, "Layout"), 13));
                        break;
                    case ObjectKind.Report:
                        buttons.Add(Ui.IconAction(Ic.Design, "Design view", () => main.OpenObject(kind, obj.Name, "Design"), 13));
                        buttons.Add(Ui.IconAction(Ic.Print, "Print", () => main.OpenObject(kind, obj.Name, "Print"), 13));
                        break;
                    case ObjectKind.Macro:
                        if (!Macros.Def(o).IsDataMacro) buttons.Add(Ui.IconAction(Ic.Play, "Run", () => main.RunMacro(obj.Name), 13));
                        buttons.Add(Ui.IconAction(Ic.Edit, "Edit", () => main.OpenObject(kind, obj.Name, "Design"), 13));
                        break;
                }
                buttons.Add(Ui.IconAction(Ic.Rename, "Rename", () => main.RenameObject(kind, obj.Name), 13));
                buttons.Add(Ui.IconAction(Ic.Duplicate, "Copy", () => main.DuplicateObject(kind, obj.Name), 13));
                buttons.Add(Ui.IconAction(Ic.Delete, "Delete", () => main.DeleteObject(kind, obj.Name), 13));
                string glyph = kind == ObjectKind.Macro && Macros.Def(o).IsDataMacro ? Ic.DbLightning : module.Glyph;
                list.Children.Add(PagePart.Row(glyph, o.Name, detail, () => main.OpenObject(kind, obj.Name), buttons.ToArray()));
            }
            sp.Children.Add(Ui.Card(list, new Thickness(6, 4, 6, 4)));
        }
        if (kind == ObjectKind.Macro && Macros.DataMacroProblems.Count > 0)
        {
            sp.Children.Add(PagePart.Section("PROBLEMS").Also(s => s.Margin = new Thickness(0, 20, 0, 10)));
            foreach (var p in Macros.DataMacroProblems) sp.Children.Add(Ui.Wrap(p, size: 12.5).Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger")));
        }
        if (kind == ObjectKind.Module && main.Runtime is { Problems.Count: > 0 } rt)
        {
            sp.Children.Add(PagePart.Section("PROBLEMS").Also(s => s.Margin = new Thickness(0, 20, 0, 10)));
            foreach (var p in rt.Problems) sp.Children.Add(Ui.Wrap($"{p.Procedure}: {p}", size: 12.5).Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger")));
        }
        Content = sp;
    }

    private static string Hint(ObjectKind kind) => kind switch
    {
        ObjectKind.Query => "A query picks the records you want: customers in one city, orders this month, totals by category. Start with the wizard or the designer.",
        ObjectKind.Form => "A form shows one record at a time with labels and boxes, which is friendlier than a datasheet for typing in records.",
        ObjectKind.Report => "A report lays your records out for printing or PDF, with groups, totals, charts and page numbers.",
        ObjectKind.Macro => "A macro runs a list of actions: open a form, run an update, show a message, export a file. Name one AutoExec to run it when the database opens.",
        _ => "A module holds HawkBasic code, the VBA-style language: functions you can use in queries and forms, and Subs to automate anything.",
    };

    private static string Detail(DhDatabase db, DbObject o)
    {
        string changed = "changed " + When.Ago(o.Modified).ToLowerInvariant();
        string what = o.Kind switch
        {
            ObjectKind.Query => Queries.Def(o) is var q ? $"{Editors.QueryEditor.TypeLabel(q)} query" + (q.SqlMode ? " (SQL)" : q.Tables.Count > 0 ? " on " + string.Join(", ", q.Tables.Select(t => t.Name)) : "") : "",
            ObjectKind.Form => Forms.Def(o) is var f ? $"{f.Layout} form on {(f.RecordSource.Length > 0 ? f.RecordSource : "nothing yet")}" : "",
            ObjectKind.Report => Reports.Def(o) is var r ? $"{r.Kind} report on {(r.RecordSource.Length > 0 ? r.RecordSource : "nothing yet")}" + (r.GroupBy.Count > 0 ? $", grouped by {string.Join(", ", r.GroupBy)}" : "") : "",
            ObjectKind.Macro => Macros.Def(o) is var m ? (m.IsDataMacro ? $"Data macro: {m.DataEvent} on {m.DataTable}" : $"{m.Actions.Count} action{(m.Actions.Count == 1 ? "" : "s")}" + (o.Name.Equals("AutoExec", StringComparison.OrdinalIgnoreCase) ? ", runs when the database opens" : "")) : "",
            _ => $"{System.Text.RegularExpressions.Regex.Matches(o.Definition, @"^\s*(Public\s+|Private\s+)?(Sub|Function)\s", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count} procedures",
        };
        return (o.Description.Length > 0 ? o.Description + "  ·  " : "") + what + "  ·  " + changed;
    }
}
