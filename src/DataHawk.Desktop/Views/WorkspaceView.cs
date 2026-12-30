using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>
/// The Access-style workspace: the Navigation Pane (every table, query, form, report, macro and module, with search
/// and right-click actions) beside document tabs for whatever is open, each with its views and toolbar.
/// </summary>
public sealed class WorkspaceView : UserControl
{
    private readonly MainWindow _main;
    private readonly DhDatabase _db;
    private readonly StackPanel _nav = new();
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _toolbar = new() { Focusable = false };
    private readonly ContentControl _views = new() { Focusable = false };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly TextBlock _status = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private TextBox? _filter;
    private static readonly HashSet<ObjectKind> Collapsed = [];
    private DocumentEditor? _shown;

    public WorkspaceView(MainWindow main, DhDatabase db)
    {
        _main = main;
        _db = db;
        Focusable = false;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(App.Settings.NavPaneWidth is > 150 and < 600 ? App.Settings.NavPaneWidth : 260), MinWidth = 160 });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(NavPane().At(0));
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Style = Ui.S("GridGripper") };
        splitter.DragCompleted += (_, _) => App.Settings.NavPaneWidth = root.ColumnDefinitions[0].ActualWidth;
        root.Children.Add(splitter.At(1));
        root.Children.Add(Documents().At(2));
        Content = root;
        _db.Changed += OnDbChanged;
        _main.TabsChanged += Refresh;
        Unloaded += (_, _) => { _db.Changed -= OnDbChanged; _main.TabsChanged -= Refresh; if (_shown != null) _shown.Changed -= OnEditorChanged; };
        Loaded += (_, _) => { if (!_db.IsDisposed) { _db.Changed -= OnDbChanged; _db.Changed += OnDbChanged; _main.TabsChanged -= Refresh; _main.TabsChanged += Refresh; } };
        BuildNav();
        Refresh();
    }

    private void OnDbChanged() => Dispatcher.BeginInvoke(BuildNav);

    // ===================== Navigation Pane =====================

    private FrameworkElement NavPane()
    {
        var border = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(14, 14, 10, 8) };
        var add = Ui.IconAction(Ic.Add, "Create a table, query, form, report, macro or module", ShowCreateMenu, 14);
        DockPanel.SetDock(add, Dock.Right);
        head.Children.Add(add);
        head.Children.Add(Ui.Text("All DataHawk Objects", size: 13, weight: FontWeights.SemiBold).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; }));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        var search = Ui.SearchField("Search…", out var box);
        box.TextChanged += (_, _) => BuildNav();
        _filter = box;
        search.Margin = new Thickness(12, 0, 12, 8);
        DockPanel.SetDock(search, Dock.Top);
        dock.Children.Add(search);
        dock.Children.Add(new ScrollViewer { Content = _nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        border.Child = dock;
        return border;
    }

    private void ShowCreateMenu()
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Add(string header, Action a)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => DocumentEditor.Guard(a);
            menu.Items.Add(item);
        }
        Add("Table (Design view)", () => _main.NewTable());
        Add("Table from a file…", () => _main.GoTo("external"));
        Add("Query (Design view)", () => _main.NewQuery());
        Add("Query in SQL", () => _main.NewQuery(sql: true));
        Add("Form…", () => _main.NewForm());
        Add("Report…", () => _main.NewReport(null));
        Add("Macro", () => _main.NewMacro());
        Add("Module", () => _main.NewModule());
        menu.IsOpen = true;
    }

    public void BuildNav()
    {
        if (_db.IsDisposed) return;
        _nav.Children.Clear();
        string q = _filter?.Text.Trim() ?? "";
        foreach (var kind in Enum.GetValues<ObjectKind>())
        {
            var names = kind == ObjectKind.Table
                ? _db.Tables.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t => (t.Name, t.Description, Linked: t.IsLinked)).ToList()
                : _db.ObjectsOf(kind).Select(o => (o.Name, o.Description, Linked: false)).ToList();
            var shown = q.Length == 0 ? names : names.Where(n => n.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (q.Length > 0 && shown.Count == 0) continue;
            bool collapsed = Collapsed.Contains(kind) && q.Length == 0;
            var header = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(12, 7, 10, 7), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 6, 4, 0) };
            var hd = new DockPanel();
            hd.Children.Add(Ui.Text(names.Count.ToString(), muted: true, size: 11.5).Also(t => { DockPanel.SetDock(t, Dock.Right); t.VerticalAlignment = VerticalAlignment.Center; }));
            hd.Children.Add(Ui.Icon(collapsed ? Ic.ChevronRight : Ic.ChevronDown, 10, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(i, Dock.Left); }));
            hd.Children.Add(Ui.Text(Glyphs.Plural(kind).ToUpperInvariant(), muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
            header.Content = hd;
            var k = kind;
            header.Click += (_, _) => { if (!Collapsed.Remove(k)) Collapsed.Add(k); BuildNav(); };
            System.Windows.Automation.AutomationProperties.SetName(header, Glyphs.Plural(kind));
            _nav.Children.Add(header);
            if (collapsed) continue;
            foreach (var (name, description, linked) in shown) _nav.Children.Add(NavItem(kind, name, description, linked));
            if (names.Count == 0)
            {
                var create = Ui.LabeledButton($"New {Glyphs.Singular(kind)}", Ic.Add, () => _main.NewObject(kind), "LinkButton");
                create.Margin = new Thickness(36, 2, 0, 4);
                create.HorizontalAlignment = HorizontalAlignment.Left;
                _nav.Children.Add(create);
            }
        }
    }

    private FrameworkElement NavItem(ObjectKind kind, string name, string description, bool linked)
    {
        bool active = _main.ActiveTab is { } t && t.Kind == kind && t.ObjectName.Equals(name, StringComparison.OrdinalIgnoreCase);
        bool open = _main.Tabs.Any(t => t.Kind == kind && t.ObjectName.Equals(name, StringComparison.OrdinalIgnoreCase));
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(30, 6, 10, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 0, 4, 0) };
        if (active) b.SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
        var row = new DockPanel();
        if (linked) row.Children.Add(Ui.Icon(Ic.Link, 11, "Brush.TextMuted").Also(i => { DockPanel.SetDock(i, Dock.Right); i.ToolTip = "Linked table"; }));
        string glyph = kind == ObjectKind.Macro && _db.Object(kind, name) is { } mo && Macros.Def(mo).IsDataMacro ? Ic.DbLightning : kind == ObjectKind.Table && linked ? Ic.TableLink : Glyphs.For(kind);
        row.Children.Add(Ui.Icon(glyph, 14, active ? "Brush.Accent" : "Brush.TextMuted").Also(i => { i.Margin = new Thickness(0, 0, 9, 0); DockPanel.SetDock(i, Dock.Left); }));
        row.Children.Add(Ui.Text(name, size: 13, weight: open ? FontWeights.SemiBold : FontWeights.Normal).Also(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; }));
        b.Content = row;
        b.ToolTip = description.Length > 0 ? $"{name}\n{description}" : $"{name} ({Glyphs.Singular(kind)})";
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => DocumentEditor.Guard(() => _main.OpenObject(kind, name));
        b.MouseRightButtonUp += (_, e) => { ShowItemMenu(kind, name, b); e.Handled = true; };
        b.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F2) { DocumentEditor.Guard(() => _main.RenameObject(kind, name)); e.Handled = true; }
            else if (e.Key == Key.Delete) { DocumentEditor.Guard(() => _main.DeleteObject(kind, name)); e.Handled = true; }
        };
        return b;
    }

    private void ShowItemMenu(ObjectKind kind, string name, FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target };
        void Add(string header, Action a, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => DocumentEditor.Guard(a);
            menu.Items.Add(item);
        }
        switch (kind)
        {
            case ObjectKind.Table:
                Add("Open", () => _main.OpenObject(kind, name, "Datasheet"));
                Add("Design View", () => _main.OpenObject(kind, name, "Design"));
                menu.Items.Add(new Separator());
                Add("Create a form", () => _main.NewForm(name));
                Add("Create a report", () => _main.NewReport(name));
                Add("Create a query", () => _main.NewQuery(table: name));
                break;
            case ObjectKind.Query:
                Add("Open", () => _main.OpenObject(kind, name, "Datasheet"));
                Add("Design View", () => _main.OpenObject(kind, name, "Design"));
                Add("SQL View", () => _main.OpenObject(kind, name, "SQL"));
                menu.Items.Add(new Separator());
                Add("Create a form", () => _main.NewForm(name));
                Add("Create a report", () => _main.NewReport(name));
                break;
            case ObjectKind.Form:
                Add("Open", () => _main.OpenObject(kind, name, "Form"));
                Add("Layout View", () => _main.OpenObject(kind, name, "Layout"));
                Add("Datasheet View", () => _main.OpenObject(kind, name, "Datasheet"));
                break;
            case ObjectKind.Report:
                Add("Print Preview", () => _main.OpenObject(kind, name, "Preview"));
                Add("Design View", () => _main.OpenObject(kind, name, "Design"));
                Add("Print", () => _main.OpenObject(kind, name, "Print"));
                break;
            case ObjectKind.Macro:
                Add("Run", () => _main.RunMacro(name));
                Add("Design View", () => _main.OpenObject(kind, name, "Design"));
                break;
            case ObjectKind.Module:
                Add("Open", () => _main.OpenObject(kind, name));
                break;
        }
        menu.Items.Add(new Separator());
        if (kind is ObjectKind.Table or ObjectKind.Query or ObjectKind.Report) Add("Export…", () => _main.ExportObject(kind, name));
        Add("Rename", () => _main.RenameObject(kind, name));
        Add("Copy", () => _main.DuplicateObject(kind, name));
        Add("Delete", () => _main.DeleteObject(kind, name));
        menu.Items.Add(new Separator());
        Add("Description…", () => _main.EditDescription(kind, name));
        Add("Object dependencies…", () => _main.ShowDependencies(kind, name));
        if (kind == ObjectKind.Table && _db.Table(name) is { IsLinked: true }) Add("Linked Table Manager", () => _main.GoTo("external"));
        menu.IsOpen = true;
    }

    // ===================== Documents =====================

    private FrameworkElement Documents()
    {
        var dock = new DockPanel();
        var tabBar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 8, 8, 0) };
        tabBar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        tabBar.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        tabBar.Child = new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        DockPanel.SetDock(tabBar, Dock.Top);
        dock.Children.Add(tabBar);
        var tools = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6, 10, 6) };
        tools.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        tools.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        var td = new DockPanel();
        DockPanel.SetDock(_views, Dock.Right);
        td.Children.Add(_views);
        td.Children.Add(_toolbar);
        tools.Child = td;
        DockPanel.SetDock(tools, Dock.Top);
        dock.Children.Add(tools);
        var statusBar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 5, 14, 5), Child = _status };
        statusBar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        statusBar.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        DockPanel.SetDock(statusBar, Dock.Bottom);
        dock.Children.Add(statusBar);
        var bodyBorder = new Border { Child = _body };
        bodyBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        dock.Children.Add(bodyBorder);
        return dock;
    }

    /// <summary>Redraws the tabs and shows the active document.</summary>
    public void Refresh()
    {
        _tabs.Children.Clear();
        foreach (var t in _main.Tabs) _tabs.Children.Add(TabButton(t));
        var active = _main.ActiveTab;
        if (!ReferenceEquals(active, _shown))
        {
            if (_shown != null) _shown.Changed -= OnEditorChanged;
            _shown = active;
            if (_shown != null) _shown.Changed += OnEditorChanged;
            DetachFromParent(active);
            _body.Content = active ?? (object)Empty();
        }
        else if (active == null) _body.Content = Empty();
        UpdateChrome();
        BuildNav();
    }

    private static void DetachFromParent(FrameworkElement? el)
    {
        if (el?.Parent is ContentControl cc) cc.Content = null;
        else if (el?.Parent is Decorator d) d.Child = null;
        else if (el?.Parent is Panel p) p.Children.Remove(el);
    }

    private void OnEditorChanged() => Dispatcher.BeginInvoke(() =>
    {
        UpdateChrome();
        // Captions and dirty marks on the tabs.
        for (int i = 0; i < _tabs.Children.Count && i < _main.Tabs.Count; i++)
            if (ReferenceEquals(_main.Tabs[i], _shown)) { _tabs.Children.RemoveAt(i); _tabs.Children.Insert(i, TabButton(_shown!)); }
        _main.UpdateTitle();
    });

    private void UpdateChrome()
    {
        var a = _main.ActiveTab;
        if (a == null)
        {
            _toolbar.Content = ToolbarForEmpty();
            _views.Content = null;
            _status.Text = $"{_db.Title}  ·  {_db.Tables.Count} tables  ·  {_db.Objects.Count} other objects  ·  {ToolText.Size(_db.FileSize)}" + (_db.Encrypted ? "  ·  encrypted" : "");
            return;
        }
        if (!ReferenceEquals(_toolbar.Content, a.Tools)) { DetachFromParent(a.Tools); _toolbar.Content = a.Tools; }
        if (a.Views.Length > 1)
        {
            var seg = HawkDialog.Choices(a.Views.Select(v => v == "Preview" ? "Print Preview" : v), Math.Max(0, Array.IndexOf(a.Views, a.View)));
            seg.Margin = new Thickness(8, 4, 0, 0);
            seg.Changed += () => DocumentEditor.Guard(() =>
            {
                string v = a.Views[seg.SelectedIndex];
                if (v != a.View) a.SetView(v);
                UpdateChrome();
            });
            _views.Content = seg;
        }
        else _views.Content = null;
        _status.Text = a.Status;
    }

    private FrameworkElement ToolbarForEmpty()
    {
        var w = new WrapPanel();
        void Add(string glyph, string label, Action a)
        {
            var b = Ui.LabeledButton(label, glyph, a, "BaseButton");
            b.Padding = new Thickness(9, 6, 10, 6);
            b.Margin = new Thickness(0, 0, 2, 0);
            w.Children.Add(b);
        }
        Add(Ic.TableAdd, "New table", () => _main.NewTable());
        Add(Ic.Query, "New query", () => _main.NewQuery());
        Add(Ic.Form, "New form", () => _main.NewForm());
        Add(Ic.Report, "New report", () => _main.NewReport(null));
        Add(Ic.Import, "Import", () => _main.GoTo("external"));
        return w;
    }

    private FrameworkElement Empty()
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460 };
        sp.Children.Add(Ui.Icon(Ic.Database, 38, "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 12); }));
        sp.Children.Add(Ui.Text(_db.Title, size: 20, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); }));
        sp.Children.Add(Ui.Wrap(_db.Tables.Count == 0
            ? "This database is empty. Create a table, or import one from Excel, CSV or Access."
            : "Pick something in the Navigation Pane to open it. Right-click for Design view, rename, export and more.", muted: true, lineHeight: 20).Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 8, 0, 18); }));
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(Ui.LabeledButton("New table", Ic.TableAdd, () => _main.NewTable(), "PrimaryButton"));
        row.Children.Add(Ui.LabeledButton("Import data", Ic.Import, () => _main.GoTo("external")).Also(b => b.Margin = new Thickness(8, 0, 0, 0)));
        sp.Children.Add(row);
        return sp;
    }

    private FrameworkElement TabButton(DocumentEditor t)
    {
        bool active = ReferenceEquals(t, _main.ActiveTab);
        var b = new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Padding = new Thickness(12, 7, 6, 7), Margin = new Thickness(0, 0, 2, 0), Cursor = Cursors.Hand, BorderThickness = new Thickness(1, 1, 1, 0) };
        b.SetResourceReference(Border.BackgroundProperty, active ? "Brush.Surface" : "Brush.Transparent");
        b.SetResourceReference(Border.BorderBrushProperty, active ? "Brush.Border" : "Brush.Transparent");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Glyphs.For(t.Kind), 13, active ? "Brush.Accent" : "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
        row.Children.Add(Ui.Text(t.Caption, size: 13, weight: active ? FontWeights.SemiBold : FontWeights.Normal).Also(x => { x.MaxWidth = 200; x.TextTrimming = TextTrimming.CharacterEllipsis; x.VerticalAlignment = VerticalAlignment.Center; }));
        if (t.IsDirty) row.Children.Add(Ui.Dot("#C2410C", 7).Also(d => { d.Margin = new Thickness(7, 0, 0, 0); d.ToolTip = "Not saved"; }));
        var close = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(5), Margin = new Thickness(6, 0, 0, 0), Content = Ui.Icon(Ic.Dismiss, 10), ToolTip = "Close (Ctrl+W)" };
        close.Click += (_, _) => DocumentEditor.Guard(() => _main.CloseTab(t));
        System.Windows.Automation.AutomationProperties.SetName(close, "Close " + t.Caption);
        row.Children.Add(close);
        b.Child = row;
        b.ToolTip = $"{t.Caption} ({Glyphs.Singular(t.Kind)}, {t.View} view)";
        b.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not DependencyObject d || !close.IsAncestorOf(d)) _main.Activate(t); };
        b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) DocumentEditor.Guard(() => _main.CloseTab(t)); };
        return b;
    }
}
