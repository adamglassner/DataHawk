using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Services.Scripting;

namespace DataHawk.Views.Editors;

/// <summary>
/// The macro builder: a list of actions (open a form, run SQL, show a message, export…), each with its arguments, an
/// optional condition and a comment. A macro can instead be a data macro that runs when records in a table are added,
/// changed or deleted. A macro called AutoExec runs when the database opens.
/// </summary>
public sealed class MacroEditor : DocumentEditor
{
    public MacroDef Def { get; private set; }
    private readonly ContentControl _host = new() { Focusable = false };

    public override string[] Views => ["Design"];

    public MacroEditor(DhDatabase db, string? name, MacroDef? start = null) : base(db, ObjectKind.Macro, name ?? "")
    {
        if (name != null)
        {
            var o = db.Object(ObjectKind.Macro, name) ?? throw new DbUserException($"There's no macro called {name}.");
            Def = Macros.Def(o);
        }
        else
        {
            Def = start ?? new MacroDef { Actions = [new MacroAction { Action = "MessageBox", Args = { ["Message"] = "Hello from DataHawk!", ["Type"] = "Information" } }] };
            IsDirty = true;
        }
        Content = _host;
        SetView("Design");
    }

    public override void SetView(string view)
    {
        View = "Design";
        Build();
        RaiseChanged();
    }

    private void Build()
    {
        var sp = new StackPanel { Margin = new Thickness(24, 18, 24, 30), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(KindCard());
        for (int i = 0; i < Def.Actions.Count; i++) sp.Children.Add(ActionCard(i));
        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var pick = new ComboBox { Width = 260, ToolTip = "Pick an action to add" };
        foreach (var a in Macros.Actions.Where(a => a.DataMacro == Def.IsDataMacro))
            pick.Items.Add(a.Name);
        pick.SelectedIndex = 0;
        add.Children.Add(pick);
        add.Children.Add(Ui.LabeledButton("Add action", Ic.Add, () => AddAction(pick.SelectedItem as string ?? "MessageBox"), "GhostButton").Also(b => b.Margin = new Thickness(8, 0, 0, 0)));
        sp.Children.Add(add);
        _host.Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Tools = ToolRow(
            Tool(Ic.Play, "Run", Run, Def.IsDataMacro ? "Data macros run by themselves when records change" : "Run the macro (F5)"),
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Sep(),
            Tool(Ic.Add, "Add action", () => AddAction(Def.IsDataMacro ? "RunDataSQL" : "MessageBox"), "Add an action at the end"),
            Tool(Ic.Check, "Check", Check, "Look for mistakes"));
        Status = $"Macro  ·  {Caption}  ·  {Def.Actions.Count} action{(Def.Actions.Count == 1 ? "" : "s")}" + (Def.IsDataMacro ? $"  ·  runs {Def.DataEvent} on {Def.DataTable}" : Caption.Equals("AutoExec", StringComparison.OrdinalIgnoreCase) ? "  ·  runs when the database opens" : "");
    }

    private FrameworkElement KindCard()
    {
        var sp = new StackPanel();
        var seg = HawkDialog.Choices(["Runs when you start it", "Runs when records change (data macro)"], Def.IsDataMacro ? 1 : 0);
        seg.Changed += () =>
        {
            if (seg.SelectedIndex == 1)
            {
                Def.DataTable = Db.Tables.FirstOrDefault(t => !t.IsLinked)?.Name ?? "";
                Def.DataEvent = "AfterInsert";
                if (Def.DataTable.Length == 0) { HawkDialog.Info("Add a table first", "A data macro runs when records in a table change."); seg.Select(0); return; }
            }
            else { Def.DataTable = ""; Def.DataEvent = ""; }
            MarkDirty();
            Build();
        };
        sp.Children.Add(seg);
        if (Def.IsDataMacro)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var table = new ComboBox { Width = 220 };
            foreach (var t in Db.Tables.Where(t => !t.IsLinked)) table.Items.Add(t.Name);
            table.SelectedItem = Def.DataTable;
            table.SelectionChanged += (_, _) => { Def.DataTable = table.SelectedItem as string ?? ""; MarkDirty(); };
            var ev = new ComboBox { Width = 160, Margin = new Thickness(8, 0, 0, 0) };
            foreach (var e in Macros.DataEvents) ev.Items.Add(e);
            ev.SelectedItem = Def.DataEvent;
            ev.SelectionChanged += (_, _) => { Def.DataEvent = ev.SelectedItem as string ?? "AfterInsert"; MarkDirty(); };
            row.Children.Add(Ui.Text("Table", muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0); }));
            row.Children.Add(table);
            row.Children.Add(Ui.Text("Event", muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(16, 0, 8, 0); }));
            row.Children.Add(ev);
            sp.Children.Add(row);
            sp.Children.Add(Ui.Wrap("Data macros run inside the database every time a record is added, changed or deleted, even from a query or code. Use [New].[Field] and [Old].[Field] in RunDataSQL and SetField.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
            if (Macros.DataMacroProblems.FirstOrDefault(p => p.StartsWith(ObjectName + ":", StringComparison.OrdinalIgnoreCase)) is { } problem)
                sp.Children.Add(Ui.Wrap(problem, size: 12.5).Also(t => { t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger"); t.Margin = new Thickness(0, 8, 0, 0); }));
        }
        else
            sp.Children.Add(Ui.Wrap("Actions run from top to bottom. Leave Condition blank to always run an action, or type something like DCount(\"*\", \"Books\", \"[InStock] < 5\") > 0. A macro named AutoExec runs when the database opens.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        return Ui.Card(sp, new Thickness(18, 14, 18, 14)).Also(c => c.Margin = new Thickness(0, 0, 0, 14));
    }

    private FrameworkElement ActionCard(int index)
    {
        var a = Def.Actions[index];
        var info = Macros.Info(a.Action);
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Ui.IconAction(Ic.ArrowUp, "Move up", () => Move(index, -1), 12));
        buttons.Children.Add(Ui.IconAction(Ic.ArrowDown, "Move down", () => Move(index, 1), 12));
        buttons.Children.Add(Ui.IconAction(Ic.Duplicate, "Duplicate", () => { Def.Actions.Insert(index + 1, a.Clone()); MarkDirty(); Build(); }, 12));
        buttons.Children.Add(Ui.IconAction(Ic.Delete, "Delete", () => { Def.Actions.RemoveAt(index); MarkDirty(); Build(); }, 12));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(Ui.Text($"{index + 1}", muted: true, size: 13, weight: FontWeights.SemiBold).Also(t => { t.Width = 24; t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); }));
        var action = new ComboBox { Width = 230 };
        foreach (var x in Macros.Actions.Where(x => x.DataMacro == Def.IsDataMacro || x.Name == a.Action)) action.Items.Add(x.Name);
        action.SelectedItem = info?.Name ?? a.Action;
        action.SelectionChanged += (_, _) => { a.Action = action.SelectedItem as string ?? a.Action; a.Args.Clear(); MarkDirty(); Build(); };
        head.Children.Add(new StackPanel { Orientation = Orientation.Horizontal }.Also(s =>
        {
            s.Children.Add(action);
            if (info != null) s.Children.Add(Ui.Text(info.Description, muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(12, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 440; }));
        }));
        sp.Children.Add(head);
        var args = new Grid { Margin = new Thickness(24, 0, 0, 0) };
        args.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        args.ColumnDefinitions.Add(new ColumnDefinition());
        int r = 0;
        void Row(string label, FrameworkElement editor)
        {
            args.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            args.Children.Add(Ui.Text(label, muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 4, 8, 4); }).At(0, r));
            editor.Margin = new Thickness(0, 3, 0, 3);
            args.Children.Add(editor.At(1, r));
            r++;
        }
        foreach (var arg in info?.Args ?? [])
        {
            string value = a.Arg(arg.Name);
            FrameworkElement editor;
            IEnumerable<string>? items = arg.Kind switch
            {
                "table" => Db.Tables.Select(t => t.Name),
                "query" => Db.ObjectsOf(ObjectKind.Query).Select(o => o.Name),
                "form" => Db.ObjectsOf(ObjectKind.Form).Select(o => o.Name),
                "report" => Db.ObjectsOf(ObjectKind.Report).Select(o => o.Name),
                "macro" => Db.ObjectsOf(ObjectKind.Macro).Where(o => o.Name != ObjectName).Select(o => o.Name),
                "source" => Db.RecordSources,
                "function" => Functions(),
                "choice" => arg.Choices,
                _ => null,
            };
            if (items != null)
            {
                var cb = new ComboBox { IsEditable = arg.Kind is "function" or "source", Text = value };
                foreach (var i in items) cb.Items.Add(i);
                if (cb.IsEditable) cb.Text = value;
                else cb.SelectedItem = cb.Items.Cast<string>().FirstOrDefault(i => i.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? (arg.Kind == "choice" ? cb.Items.Cast<string>().FirstOrDefault() : null);
                cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string s) { a.Args[arg.Name] = s; MarkDirty(); } };
                if (cb.IsEditable) cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { a.Args[arg.Name] = cb.Text; MarkDirty(); }));
                editor = cb;
            }
            else if (arg.Kind == "file")
            {
                var dock = new DockPanel();
                var box = new TextBox { Text = value };
                box.TextChanged += (_, _) => { a.Args[arg.Name] = box.Text; MarkDirty(); };
                var browse = Ui.IconAction(Ic.FolderOpen, "Browse", () =>
                {
                    string? p = a.Action == "ImportText" ? FileActions.PickFile("CSV and text files (*.csv;*.txt)|*.csv;*.txt|All files (*.*)|*.*", "Choose the file")
                        : FileActions.PickSavePath("Export.xlsx", "Excel workbook (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|JSON (*.json)|*.json|XML (*.xml)|*.xml|Web page (*.html)|*.html", "Export to");
                    if (p != null) box.Text = p;
                }, 13);
                DockPanel.SetDock(browse, Dock.Right);
                dock.Children.Add(browse);
                dock.Children.Add(box);
                editor = dock;
            }
            else
            {
                var box = new TextBox { Text = value, AcceptsReturn = arg.Kind == "sql", TextWrapping = arg.Kind == "sql" ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = arg.Kind == "sql" ? 56 : 0 };
                if (arg.Kind == "sql") box.SetResourceReference(FontFamilyProperty, "CodeFont");
                if (arg.Hint.Length > 0) box.ToolTip = "Example: " + arg.Hint;
                box.TextChanged += (_, _) => { a.Args[arg.Name] = box.Text; MarkDirty(); };
                editor = box;
            }
            Row(arg.Name, editor);
        }
        var cond = new TextBox { Text = a.Condition, ToolTip = "Run this action only when this is true. Blank means always." };
        cond.TextChanged += (_, _) => { a.Condition = cond.Text; MarkDirty(); };
        Row("Condition", cond);
        var comment = new TextBox { Text = a.Comment };
        comment.TextChanged += (_, _) => { a.Comment = comment.Text; MarkDirty(); };
        Row("Comment", comment);
        sp.Children.Add(args);
        if (info == null) sp.Children.Add(Ui.Text($"DataHawk doesn't know the action {a.Action}. Pick another.", size: 12.5, brushKey: "Brush.Danger"));
        return Ui.Card(sp, new Thickness(16, 12, 16, 14)).Also(c => c.Margin = new Thickness(0, 0, 0, 10));
    }

    private List<string> Functions()
    {
        try { return new BasicRuntime(Db, new QuietHost()).ProcedureList.Where(p => p.IsFunction).Select(p => p.Name + "()").ToList(); }
        catch (BasicException) { return []; }
    }

    public void AddAction(string name)
    {
        var a = new MacroAction { Action = name };
        foreach (var arg in Macros.Info(name)?.Args ?? [])
            if (arg.Kind == "choice" && arg.Choices?.Length > 0) a.Args[arg.Name] = arg.Choices[0];
        Def.Actions.Add(a);
        MarkDirty();
        Build();
    }

    private void Move(int index, int delta)
    {
        int to = index + delta;
        if (to < 0 || to >= Def.Actions.Count) return;
        (Def.Actions[index], Def.Actions[to]) = (Def.Actions[to], Def.Actions[index]);
        MarkDirty();
        Build();
    }

    private void Check()
    {
        var problems = new List<string>();
        for (int i = 0; i < Def.Actions.Count; i++)
        {
            var a = Def.Actions[i];
            var info = Macros.Info(a.Action);
            if (info == null) { problems.Add($"Action {i + 1}: {a.Action} isn't an action DataHawk knows."); continue; }
            var first = info.Args.FirstOrDefault();
            if (first != null && first.Kind is not "choice" && a.Arg(first.Name).Trim().Length == 0 && a.Action is not ("CloseWindow" or "MessageBox"))
                problems.Add($"Action {i + 1} ({a.Action}): fill in {first.Name}.");
            if (first?.Kind is "table" or "query" or "form" or "report" or "macro" && a.Arg(first.Name).Length > 0)
            {
                var kind = first.Kind switch { "table" => ObjectKind.Table, "query" => ObjectKind.Query, "form" => ObjectKind.Form, "report" => ObjectKind.Report, _ => ObjectKind.Macro };
                bool exists = kind == ObjectKind.Table ? Db.Table(a.Arg(first.Name)) != null : Db.Object(kind, a.Arg(first.Name)) != null;
                if (!exists) problems.Add($"Action {i + 1} ({a.Action}): there's no {Glyphs.Singular(kind)} called {a.Arg(first.Name)}.");
            }
            if (a.Condition.Trim().Length > 0 && BasicRuntime.Check("x = " + a.Condition) is { } e) problems.Add($"Action {i + 1}: the condition has a problem: {e.Message}");
        }
        if (Def.IsDataMacro && Def.Actions.Any(a => Macros.Info(a.Action) is { DataMacro: false } && a.Action != "RunSQL")) problems.Add("Data macros can only use SetField and RunDataSQL.");
        if (problems.Count == 0) HawkDialog.Info("No problems found", "The macro looks ready to run.", Ic.CheckCircle);
        else HawkDialog.Error($"{problems.Count} problem{(problems.Count == 1 ? "" : "s")}", string.Join("\n", problems.Take(10)));
    }

    public void Run()
    {
        if (Def.IsDataMacro) { HawkDialog.Info("Data macros run by themselves", $"This one runs every time a record is {(Def.DataEvent switch { "AfterUpdate" => "changed", "AfterDelete" => "deleted", _ => "added" })} in {Def.DataTable}. Save it, then change some records to see it work."); return; }
        if (IsDirty && !Save()) return;
        var host = (IAppHost?)MainWindow.Instance ?? new QuietHost();
        Macros.Run(Db, ObjectName, Def, host, MainWindow.Instance?.Runtime);
    }

    public override bool Save()
    {
        string? name = IsNew ? AskName(Db.UniqueName("Macro1", ObjectKind.Macro)) : ObjectName;
        if (name == null) return false;
        Db.SaveObject(ObjectKind.Macro, name, Defs.Write(Def), originalName: IsNew ? null : ObjectName);
        ObjectName = name;
        Macros.InstallDataMacros(Db);
        MarkClean();
        Db.RaiseChanged();
        if (Macros.DataMacroProblems.FirstOrDefault(p => p.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) is { } problem)
            HawkDialog.Error("The data macro was saved but can't run yet", problem);
        else Toaster.Show($"{name} saved.");
        Build();
        return true;
    }
}
