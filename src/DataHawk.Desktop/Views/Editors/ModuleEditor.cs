using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Services.Scripting;
using ICSharpCode.AvalonEdit;

namespace DataHawk.Views.Editors;

/// <summary>
/// A module of HawkBasic code (a VBA-style language: Sub, Function, Dim, If, For, Do, Select Case, MsgBox, DLookup,
/// DoCmd, CurrentDb recordsets…). Run a Sub, check for mistakes, and try statements in the Immediate window.
/// </summary>
public sealed class ModuleEditor : DocumentEditor
{
    /// <summary>Debug.Print output from anywhere, shown in every open Immediate window.</summary>
    public static event Action<string>? Printed;
    public static void Emit(string text) => Printed?.Invoke(text);

    public string Code => _editor.Text;
    private readonly TextEditor _editor;
    private readonly TextBox _immediate = new() { AcceptsReturn = false, MinHeight = 34 };
    private readonly TextBox _output = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0) };
    private readonly ComboBox _procs = new() { Width = 240, ToolTip = "Go to a procedure" };
    private readonly Action<string> _printed;

    public override string[] Views => ["Code"];

    public override void SetView(string view) { }

    public ModuleEditor(DhDatabase db, string? name, string? start = null) : base(db, ObjectKind.Module, name ?? "")
    {
        string code;
        if (name != null) code = (db.Object(ObjectKind.Module, name) ?? throw new DbUserException($"There's no module called {name}.")).Definition;
        else
        {
            code = start ?? "Option Compare Database\n\n' Functions here can be used in queries, forms (=MyFunction()), macros (RunCode) and other code.\n\nPublic Function Greeting(name As String) As String\n    Greeting = \"Hello, \" & name & \"!\"\nEnd Function\n\nPublic Sub SayHello()\n    MsgBox Greeting(\"DataHawk\"), vbInformation, \"Hello\"\nEnd Sub\n";
            IsDirty = true;
        }
        _editor = QueryEditor.CodeBox(code, "VB");
        _editor.TextChanged += (_, _) => { MarkDirty(); RefreshProcs(); };
        _editor.PreviewKeyDown += (_, e) => { if (e.Key == Key.F5) { Guard(RunCurrent); e.Handled = true; } };
        _output.SetResourceReference(FontFamilyProperty, "CodeFont");
        _output.SetResourceReference(BackgroundProperty, "Brush.Bg");
        _output.SetResourceReference(ForegroundProperty, "Brush.Text");
        _immediate.SetResourceReference(FontFamilyProperty, "CodeFont");
        _immediate.ToolTip = "Type a statement and press Enter. ? 2+2 prints a value.";
        _immediate.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Guard(RunImmediate); e.Handled = true; } };
        _procs.SelectionChanged += (_, _) => { if (_procs.SelectedItem is string p) GoToProcedure(p); };
        _printed = text => Dispatcher.Invoke(() => Append(text));
        Printed += _printed;
        Content = BuildLayout();
        View = "Code";
        RefreshProcs();
        Tools = ToolRow(
            Tool(Ic.Play, "Run", RunCurrent, "Run the Sub the cursor is in (F5)"),
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Sep(),
            Tool(Ic.Check, "Check", CheckCode, "Look for mistakes"),
            Tool(Ic.Broom, "Clear", () => _output.Clear(), "Clear the Immediate window"),
            Tool(Ic.Help, "Help", ShowHelp, "What HawkBasic can do"));
        Status = $"Module  ·  {Caption}";
    }

    public void Detach() => Printed -= _printed;

    private FrameworkElement BuildLayout()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 90 });
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 8, 14, 8) };
        bar.Children.Add(Ui.Text("Procedure", muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0); }));
        bar.Children.Add(_procs);
        root.Children.Add(bar.At(0, 0));
        root.Children.Add(_editor.At(0, 1));
        root.Children.Add(new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Style = Ui.S("GridGripper") }.At(0, 2));
        var imm = new DockPanel();
        var head = Ui.Text("IMMEDIATE", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => { t.Margin = new Thickness(14, 6, 14, 4); DockPanel.SetDock(t, Dock.Top); });
        imm.Children.Add(head);
        var input = new DockPanel { Margin = new Thickness(12, 4, 12, 10) };
        input.Children.Add(Ui.Text("›", size: 16, brushKey: "Brush.Accent").Also(t => { t.Margin = new Thickness(2, 0, 8, 0); t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); }));
        input.Children.Add(_immediate);
        DockPanel.SetDock(input, Dock.Bottom);
        imm.Children.Add(input);
        imm.Children.Add(_output.Also(o => o.Margin = new Thickness(12, 0, 12, 0)));
        var immBorder = new Border { Child = imm };
        immBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        root.Children.Add(immBorder.At(0, 3));
        return root;
    }

    private void Append(string text)
    {
        _output.AppendText((_output.Text.Length > 0 ? "\n" : "") + text);
        _output.ScrollToEnd();
    }

    private void RefreshProcs()
    {
        var names = System.Text.RegularExpressions.Regex.Matches(_editor.Text, @"^\s*(?:Public\s+|Private\s+)?(?:Sub|Function)\s+(\w+)", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();
        if (names.SequenceEqual(_procs.Items.Cast<string>())) return;
        _procs.Items.Clear();
        foreach (var n in names) _procs.Items.Add(n);
    }

    private void GoToProcedure(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(_editor.Text, $@"^\s*(?:Public\s+|Private\s+)?(?:Sub|Function)\s+{System.Text.RegularExpressions.Regex.Escape(name)}\b", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return;
        _editor.CaretOffset = m.Index + m.Length - name.Length;
        _editor.ScrollToLine(_editor.Document.GetLineByOffset(_editor.CaretOffset).LineNumber);
        _editor.Focus();
    }

    /// <summary>The Sub the cursor is in (or the first Sub).</summary>
    public string? CurrentProcedure()
    {
        string text = _editor.Text;
        int caret = Math.Min(_editor.CaretOffset, text.Length);
        var all = System.Text.RegularExpressions.Regex.Matches(text, @"^\s*(?:Public\s+|Private\s+)?(Sub|Function)\s+(\w+)\s*\(([^)]*)\)", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        System.Text.RegularExpressions.Match? best = null;
        foreach (System.Text.RegularExpressions.Match m in all) if (m.Index <= caret) best = m;
        best ??= all.FirstOrDefault(m => m.Groups[1].Value.Equals("Sub", StringComparison.OrdinalIgnoreCase));
        return best?.Groups[2].Value;
    }

    public void RunCurrent()
    {
        if (BasicRuntime.Check(_editor.Text) is { } problem) { ShowProblem(problem); return; }
        if (IsDirty && !Save()) return;
        string? proc = CurrentProcedure();
        if (proc == null) { HawkDialog.Info("Nothing to run", "Write a Sub, put the cursor in it, and click Run."); return; }
        var rt = MainWindow.Instance?.Runtime ?? new BasicRuntime(Db, new QuietHost());
        rt.LoadModules();
        try
        {
            var result = rt.Call(proc);
            if (result is not null) Append($"{proc} returned {Show(result)}");
            Status = $"Module  ·  {Caption}  ·  ran {proc}";
        }
        catch (BasicException ex) { ShowProblem(ex); }
    }

    private static string Show(object? v) => v switch { null => "Nothing", DBNull => "Null", string s => "\"" + s + "\"", bool b => b ? "True" : "False", DateTime d => d.ToString("g"), _ => Convert.ToString(v, System.Globalization.CultureInfo.CurrentCulture) ?? "" };

    public void RunImmediate()
    {
        string line = _immediate.Text.Trim();
        if (line.Length == 0) return;
        Append("› " + line);
        _immediate.Clear();
        var rt = MainWindow.Instance?.Runtime ?? new BasicRuntime(Db, new QuietHost());
        if (IsDirty) rt.LoadModules();
        try { rt.Execute(line); }
        catch (BasicException ex) { Append("Error: " + ex.Message); }
    }

    private void ShowProblem(BasicException e)
    {
        if (e.Line > 0 && e.Procedure is "" or "Check" || e.Procedure.Equals(ObjectName, StringComparison.OrdinalIgnoreCase))
        {
            int line = Math.Clamp(e.Line, 1, _editor.Document.LineCount);
            var l = _editor.Document.GetLineByNumber(line);
            _editor.Select(l.Offset, l.Length);
            _editor.ScrollToLine(line);
        }
        HawkDialog.Error("There's a problem in the code", e.ToString());
    }

    private void CheckCode()
    {
        if (BasicRuntime.Check(_editor.Text) is { } p) ShowProblem(p);
        else HawkDialog.Info("No problems found", $"{_procs.Items.Count} procedure{(_procs.Items.Count == 1 ? "" : "s")}, ready to run.", Ic.CheckCircle);
    }

    private static void ShowHelp() => HawkDialog.Info("HawkBasic", string.Join("\n",
        "Statements: Dim, Const, ReDim, If/ElseIf/Else, Select Case, For/Next, For Each, Do/Loop, While/Wend, Exit, On Error, GoTo.",
        "Messages: MsgBox, InputBox, Debug.Print (shows here).",
        "Data: DLookup, DCount, DSum, DAvg, DMin, DMax; CurrentDb.Execute \"SQL\"; Set rs = CurrentDb.OpenRecordset(\"Table\") then rs!Field, rs.MoveNext, rs.EOF, rs.AddNew, rs.Edit, rs.Update.",
        "DoCmd: OpenForm, OpenReport, OpenTable, OpenQuery, Close, RunSQL, RunMacro, SetWarnings, TransferText, OutputTo, Requery, Beep.",
        "Forms: Me!Field reads and changes the current record of the form that ran the code.",
        "Functions: text (Left, Mid, InStr, Replace, Trim, Format…), dates (Date, Now, DateAdd, DateDiff, Year…), numbers (Round, Int, Abs…), conversion (CStr, CLng, CDbl, CDate, Nz, IIf)."), Ic.Code);

    public override bool Save()
    {
        if (BasicRuntime.Check(_editor.Text) is { } problem && !SelfTest.IsRunning &&
            HawkDialog.Choose("The code has a problem", problem + "\n\nSave it anyway? It won't run until it's fixed.", ["Cancel", "Save anyway"], 1, 0, Ic.Warning) != 1) return false;
        string? name = IsNew ? AskName(Db.UniqueName("Module1", ObjectKind.Module)) : ObjectName;
        if (name == null) return false;
        Db.SaveObject(ObjectKind.Module, name, _editor.Text, originalName: IsNew ? null : ObjectName);
        ObjectName = name;
        MarkClean();
        MainWindow.Instance?.Runtime?.LoadModules();
        Db.RaiseChanged();
        Toaster.Show($"{name} saved.");
        return true;
    }

    public override bool CanClose()
    {
        bool ok = base.CanClose();
        if (ok) Detach();
        return ok;
    }
}
