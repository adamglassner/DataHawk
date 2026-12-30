using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views.Editors;

/// <summary>
/// Something open in a workspace tab: a table, query, form, report, macro or module, in one of its views. The
/// workspace shows <see cref="Content"/> with <see cref="Tools"/> in the toolbar and <see cref="Status"/> at the bottom.
/// </summary>
public abstract class DocumentEditor : UserControl
{
    protected DocumentEditor(DhDatabase db, ObjectKind kind, string name)
    {
        Db = db;
        Kind = kind;
        ObjectName = name;
        Focusable = true;
        FocusVisualStyle = null;
    }

    public DhDatabase Db { get; }
    public ObjectKind Kind { get; }
    /// <summary>The saved name; empty for something new that hasn't been saved yet.</summary>
    public string ObjectName { get; protected set; }
    /// <summary>"Datasheet", "Design", "SQL", "Form", "Layout", "Preview"…</summary>
    public string View { get; protected set; } = "";
    public bool IsNew => ObjectName.Length == 0;
    public string Caption => IsNew ? $"{Glyphs.Singular(Kind)[..1].ToUpperInvariant()}{Glyphs.Singular(Kind)[1..]}{NewNumber}" : ObjectName;
    public int NewNumber { get; set; } = 1;

    /// <summary>Design changes that haven't been saved (records save themselves, like Access).</summary>
    public bool IsDirty { get; protected set; }

    /// <summary>Raised when the caption, status, dirty state or toolbar change.</summary>
    public event Action? Changed;
    protected void RaiseChanged() => Changed?.Invoke();

    private FrameworkElement? _tools;
    public FrameworkElement? Tools
    {
        get => _tools;
        protected set { _tools = value; RaiseChanged(); }
    }

    private string _status = "";
    public string Status
    {
        get => _status;
        protected set { _status = value; RaiseChanged(); }
    }

    /// <summary>The views this kind of object has, for the view switcher (first is the normal one).</summary>
    public abstract string[] Views { get; }

    public abstract void SetView(string view);

    /// <summary>Saves the design. Returns false when it couldn't (or was cancelled).</summary>
    public virtual bool Save() { IsDirty = false; RaiseChanged(); return true; }

    /// <summary>Saves under a new name.</summary>
    public virtual bool SaveAs(string name) => false;

    /// <summary>Re-reads the records (Refresh / Requery).</summary>
    public virtual void Requery() { }

    /// <summary>Asks to save unsaved changes. Returns false to keep the tab open.</summary>
    public virtual bool CanClose()
    {
        CommitEdits();
        if (!IsDirty) return true;
        int choice = HawkDialog.Choose($"Save changes to {Caption}?", "You've changed its design. If you don't save, the changes are lost.", ["Cancel", "Don't save", "Save"], defaultIndex: 2, cancelIndex: 0, glyph: Ic.Save);
        if (choice == 2) return Save();
        return choice == 1;
    }

    /// <summary>Finishes any edit in progress (a record being typed in).</summary>
    public virtual void CommitEdits() { }

    public virtual void Print() => Toaster.Show("This view can't be printed. Make a report to print records.");

    /// <summary>Called when the object was renamed from the Navigation Pane.</summary>
    public virtual void Renamed(string newName)
    {
        ObjectName = newName;
        RaiseChanged();
    }

    protected void MarkDirty()
    {
        if (IsDirty) return;
        IsDirty = true;
        RaiseChanged();
    }

    protected void MarkClean()
    {
        IsDirty = false;
        RaiseChanged();
    }

    /// <summary>Asks for a name for something new. Null when cancelled.</summary>
    protected string? AskName(string suggestion)
    {
        string what = Glyphs.Singular(Kind);
        string? name = suggestion;
        while (true)
        {
            name = HawkDialog.Input($"Save {what}", $"What should this {what} be called?", name ?? "", "Save", label: $"{what[..1].ToUpperInvariant()}{what[1..]} name", glyph: Ic.Save);
            if (name == null) return null;
            name = name.Trim();
            string? problem = DhDatabase.NameProblem(name, what + " name") ?? (Db.NameInUse(name, Kind) ? (Kind == ObjectKind.Query || Kind == ObjectKind.Table ? $"There's already a table or query called {name}." : $"There's already a {what} called {name}.") : null);
            if (problem == null) return name;
            HawkDialog.Error("Choose another name", problem);
        }
    }

    /// <summary>Takes an element out of whatever it's in, so it can be put somewhere else.</summary>
    protected static T Detach<T>(T el) where T : FrameworkElement
    {
        switch (el.Parent)
        {
            case Panel p: p.Children.Remove(el); break;
            case ContentControl cc: cc.Content = null; break;
            case Decorator d: d.Child = null; break;
            case ItemsControl ic: ic.Items.Remove(el); break;
        }
        return el;
    }

    // ===== Toolbar helpers =====

    protected static Button Tool(string glyph, string label, Action click, string? tip = null, bool showLabel = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(glyph, 15).Also(i => i.Margin = new Thickness(0, 0, showLabel ? 6 : 0, 0)));
        if (showLabel) row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(showLabel ? 9 : 7, 6, showLabel ? 10 : 7, 6), MinHeight = 32, ToolTip = tip ?? label, Content = row, Margin = new Thickness(0, 0, 2, 0) };
        b.SetResourceReference(ForegroundProperty, "Brush.Text");
        b.Click += (_, _) => Guard(click);
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    protected static FrameworkElement Sep() => Ui.Separator().Also(s => { s.Height = 22; s.Margin = new Thickness(6, 4, 6, 4); });

    protected static WrapPanel ToolRow(params UIElement[] items)
    {
        var w = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    /// <summary>Runs something and shows any problem in a dialog instead of crashing.</summary>
    public static void Guard(Action action, string title = "That didn't work")
    {
        try { action(); }
        catch (DbUserException ex) { HawkDialog.Error(title, ex.Message); }
        catch (WrongPasswordException ex) { HawkDialog.Error("Password needed", ex.Message); }
        catch (DataHawk.Services.Scripting.BasicException ex) { HawkDialog.Error("There's a problem in the code", (ex.Procedure.Length > 0 ? ex.Procedure + ", " : "") + ex.ToString()); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { HawkDialog.Error(title, ex.Message.Replace("SQLite Error 1: ", "").Replace("SQLite Error 19: ", "")); }
        catch (System.IO.IOException ex) { HawkDialog.Error(title, ex.Message); }
        catch (UnauthorizedAccessException ex) { HawkDialog.Error(title, ex.Message); }
        catch (InvalidOperationException ex) { HawkDialog.Error(title, ex.Message); }
        catch (FormatException ex) { HawkDialog.Error(title, ex.Message); }
    }
}
