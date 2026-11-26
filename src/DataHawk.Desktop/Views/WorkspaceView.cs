using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views;

public enum TableView { Datasheet, Design }

/// <summary>
/// The database workspace, laid out like Microsoft Access: a toolbar on top, the Navigation Pane with every table,
/// query, form, report and macro on the left, open tables as tabs in the middle (Datasheet or Design view) with the
/// record navigator under the datasheet, and table details on the right.
/// Browsing works on the sample databases (open and close tabs, move between records, sort, search, Design view and
/// field properties); editing records and designing tables are coming soon.
/// </summary>
public sealed class WorkspaceView : UserControl
{
    private const double SelectorWidth = 30, RowHeight = 31, AddColumnWidth = 128;

    public Database Database { get; private set; }
    public DbTable? Table { get; private set; }
    public TableView View { get; private set; } = TableView.Datasheet;
    public bool NavPaneOpen { get; private set; } = true;
    public bool InfoPanelOpen { get; private set; }
    /// <summary>1-based position of the current record among the visible (sorted, filtered) records; 0 when there are none.</summary>
    public int CurrentRecord { get; private set; }
    public int SortField { get; private set; } = -1;
    public bool SortAscending { get; private set; } = true;
    public string Search { get; private set; } = "";
    public int SelectedField { get; private set; }
    public string NavFilter { get; private set; } = "";
    public int VisibleRowCount => _order.Count;
    public int TabCount => Main.OpenTables.Count;
    public int NavTableCount { get; private set; }
    /// <summary>The record (row of values) at the current position, or null.</summary>
    public object?[]? CurrentValues => Table != null && CurrentRecord > 0 ? Table.Rows[_order[CurrentRecord - 1]] : null;
    public IEnumerable<object?[]> VisibleRows => Table == null ? Enumerable.Empty<object?[]>() : _order.Select(i => Table!.Rows[i]);

    private static MainWindow Main => MainWindow.Instance!;

    private readonly List<int> _order = [];
    private readonly List<Border> _rowBorders = [];
    private readonly List<Border> _designRows = [];
    private readonly HashSet<ObjectKind> _collapsed = [];

    private readonly ColumnDefinition _navCol = new() { Width = GridLength.Auto };
    private readonly Border _navPane = new() { Width = 252, BorderThickness = new Thickness(0, 0, 1, 0) };
    private readonly Border _navRail = new() { Width = 40, BorderThickness = new Thickness(0, 0, 1, 0), Visibility = Visibility.Collapsed };
    private readonly StackPanel _navList = new() { Margin = new Thickness(8, 0, 8, 12) };
    private readonly Border _infoPanel = new() { Width = 310, BorderThickness = new Thickness(1, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ContentControl _infoHost = new() { Focusable = false };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly ContentControl _contextTools = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _dbButton = new() { Style = Ui.S("BaseButton"), Padding = new Thickness(8, 6, 10, 6), Margin = new Thickness(0, 0, 14, 0) };
    private readonly Dictionary<TableView, RadioButton> _viewButtons = [];
    private readonly Button _infoButton = new() { Style = Ui.S("BaseButton"), Padding = new Thickness(7), MinHeight = 32, MinWidth = 32, ToolTip = "Table details", Margin = new Thickness(2, 0, 0, 0) };
    private readonly TextBlock _status = Ui.Text("", muted: true, size: 12);
    private readonly TextBox _recordBox = new() { Width = 92, MinHeight = 28, Padding = new Thickness(4, 2, 4, 2), HorizontalContentAlignment = HorizontalAlignment.Center, IsReadOnly = true };
    private readonly Border _filterChip = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 9, 3), Margin = new Thickness(12, 0, 12, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
    private FrameworkElement? _navigator;
    private TextBox? _searchBox;
    private ScrollViewer? _sheetScroll;
    private bool _settingSearch;

    public WorkspaceView(DbTable? open = null)
    {
        Database = open?.Database ?? Main.CurrentDatabase;
        Main.SetCurrentDatabase(Database);
        Focusable = true;
        FocusVisualStyle = null;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(BuildToolbar().At(0, 0));
        root.Children.Add(BuildBody().At(0, 1));
        root.Children.Add(BuildStatusBar().At(0, 2));
        Content = root;

        var target = open ?? Main.ActiveTable ?? (Main.OpenTables.Count == 0 ? Database.First : null);
        BuildNavPane();
        if (target != null) OpenTable(target);
        else Activate(null);
        Loaded += (_, _) => Focus();
    }

    // ===== Public actions (also used by the self-test) =====

    /// <summary>Opens a table of this database as a tab (or switches to its tab).</summary>
    public void OpenTable(DbTable table)
    {
        if (table.Database != Database)
        {
            Main.SetCurrentDatabase(table.Database);
            Database = table.Database;
            UpdateDbButton();
            BuildNavPane();
        }
        if (!Main.OpenTables.Contains(table)) Main.OpenTables.Add(table);
        Activate(table);
    }

    public void CloseTable(DbTable table)
    {
        int i = Main.OpenTables.IndexOf(table);
        if (i < 0) return;
        Main.OpenTables.RemoveAt(i);
        if (Table == table)
            Activate(Main.OpenTables.Count == 0 ? null : Main.OpenTables[Math.Min(i, Main.OpenTables.Count - 1)]);
        else
            BuildTabs();
    }

    public void SetView(TableView view)
    {
        View = view;
        if (_viewButtons.TryGetValue(view, out var rb)) rb.IsChecked = true;
        BuildContextTools();
        BuildContent();
        UpdateStatus();
    }

    public void SelectRecord(int position)
    {
        if (_order.Count == 0) { CurrentRecord = 0; UpdateNavigator(); return; }
        CurrentRecord = Math.Clamp(position, 1, _order.Count);
        for (int i = 0; i < _rowBorders.Count; i++) PaintRow(i);
        if (CurrentRecord - 1 < _rowBorders.Count) _rowBorders[CurrentRecord - 1].BringIntoView();
        UpdateNavigator();
        if (InfoPanelOpen) BuildInfo();
    }

    public void FirstRecord() => SelectRecord(1);
    public void LastRecord() => SelectRecord(_order.Count);
    public void NextRecord() => SelectRecord(CurrentRecord + 1);
    public void PreviousRecord() => SelectRecord(CurrentRecord - 1);

    public void SortBy(int field, bool ascending)
    {
        if (Table == null || field < 0 || field >= Table.Fields.Length) return;
        SortField = field;
        SortAscending = ascending;
        Refresh(keepCurrent: true);
    }

    public void ClearSort()
    {
        SortField = -1;
        SortAscending = true;
        Refresh(keepCurrent: true);
    }

    public void SetSearch(string text)
    {
        Search = text.Trim();
        if (_searchBox != null && _searchBox.Text != text)
        {
            _settingSearch = true;
            _searchBox.Text = text;
            _settingSearch = false;
        }
        Refresh(keepCurrent: false);
    }

    public void SelectField(int index)
    {
        if (Table == null) return;
        SelectedField = Math.Clamp(index, 0, Table.Fields.Length - 1);
        if (View == TableView.Design) BuildContent();
    }

    public void SetNavPane(bool open)
    {
        NavPaneOpen = open;
        _navPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _navRail.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetInfoPanel(bool open)
    {
        InfoPanelOpen = open && Table != null;
        _infoPanel.Visibility = InfoPanelOpen ? Visibility.Visible : Visibility.Collapsed;
        SetActive(_infoButton, InfoPanelOpen);
        if (InfoPanelOpen) BuildInfo();
    }

    public void SetNavFilter(string text)
    {
        NavFilter = text.Trim();
        BuildNavPane();
    }

    public void ToggleObjectGroup(ObjectKind kind)
    {
        if (!_collapsed.Remove(kind)) _collapsed.Add(kind);
        BuildNavPane();
    }

    // ===== State =====

    private void Activate(DbTable? table)
    {
        Table = table;
        Main.ActiveTable = table;
        SortField = -1;
        SortAscending = true;
        Search = "";
        SelectedField = 0;
        if (_searchBox != null) { _settingSearch = true; _searchBox.Text = ""; _settingSearch = false; }
        BuildTabs();
        BuildNavPane();
        Refresh(keepCurrent: false);
        BuildContextTools();
        if (InfoPanelOpen || table == null) SetInfoPanel(InfoPanelOpen);
    }

    /// <summary>Works out which records show and in what order, then rebuilds the view.</summary>
    private void Refresh(bool keepCurrent)
    {
        object?[]? keep = keepCurrent ? CurrentValues : null;
        _order.Clear();
        if (Table != null)
        {
            IEnumerable<int> rows = Enumerable.Range(0, Table.RecordCount);
            if (Search.Length > 0)
                rows = rows.Where(i => Table.Fields.Select((f, c) => Values.Show(f, Table.Rows[i][c])).Any(s => s.Contains(Search, StringComparison.CurrentCultureIgnoreCase)));
            var list = rows.ToList();
            if (SortField >= 0)
            {
                int c = SortField;
                // Stable sort: ties keep their original order.
                list = (SortAscending
                    ? list.OrderBy(i => Table.Rows[i][c], Comparer<object?>.Create(Values.Compare))
                    : list.OrderByDescending(i => Table.Rows[i][c], Comparer<object?>.Create(Values.Compare))).ToList();
            }
            _order.AddRange(list);
        }
        int position = keep != null ? _order.FindIndex(i => Table!.Rows[i] == keep) + 1 : 0;
        CurrentRecord = _order.Count == 0 ? 0 : position > 0 ? position : 1;
        BuildContent();
        UpdateStatus();
    }

    // ===== Toolbar =====

    private FrameworkElement BuildToolbar()
    {
        var bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 10, 16, 10) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(Ui.ToolButton("Refreshing linked data", Ic.Sync, "Refresh all"));
        right.Children.Add(Ui.ToolButton("Printing", Ic.Print, "Print (Ctrl+P)"));
        right.Children.Add(Ui.ToolButton("Exporting", Ic.Export, "Export"));
        right.Children.Add(Ui.Separator().Also(s => { s.Height = 22; s.Margin = new Thickness(8, 4, 8, 4); }));
        _infoButton.Content = Ui.Icon(Ic.PanelRight, 16);
        _infoButton.Click += (_, _) => SetInfoPanel(!InfoPanelOpen);
        System.Windows.Automation.AutomationProperties.SetName(_infoButton, "Table details");
        SetActive(_infoButton, false);
        right.Children.Add(_infoButton);
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);

        _dbButton.Click += (_, _) => ShowDatabaseMenu();
        System.Windows.Automation.AutomationProperties.SetName(_dbButton, "Switch database");
        UpdateDbButton();
        DockPanel.SetDock(_dbButton, Dock.Left);
        dock.Children.Add(_dbButton);

        var groups = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var views = new StackPanel { Orientation = Orientation.Horizontal };
        views.Children.Add(ViewRadio(TableView.Datasheet, Ic.Table, "Datasheet", "Datasheet view: the records"));
        views.Children.Add(ViewRadio(TableView.Design, Ic.Design, "Design", "Design view: the fields and their properties"));
        groups.Children.Add(Group(views));
        groups.Children.Add(_contextTools);
        var create = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        create.Children.Add(Ui.SoonButton("Creating queries", Ic.Query, "Query").Also(b => b.Margin = new Thickness(0, 0, 6, 0)));
        create.Children.Add(Ui.SoonButton("Creating tables", Ic.TableAdd, "New table", "PrimaryButton"));
        groups.Children.Add(create);
        dock.Children.Add(groups);

        bar.Child = dock;
        return bar;
    }

    /// <summary>Toolbar buttons that depend on the view: record and sort tools in Datasheet view, field tools in Design view.</summary>
    private void BuildContextTools()
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (View == TableView.Datasheet)
        {
            var records = new StackPanel { Orientation = Orientation.Horizontal };
            records.Children.Add(Ui.ToolButton("Adding records", Ic.RowAdd, "New record (Ctrl++)"));
            records.Children.Add(Ui.ToolButton("Saving records", Ic.Save, "Save record (Shift+Enter)"));
            records.Children.Add(Ui.ToolButton("Deleting records", Ic.RowDelete, "Delete record"));
            records.Children.Add(Ui.ToolButton("The totals row", Ic.Totals, "Totals"));
            sp.Children.Add(Group(records));

            var sort = new StackPanel { Orientation = Orientation.Horizontal };
            sort.Children.Add(Tool(Ic.SortAsc, "Sort ascending (A to Z) by the current column", () => SortBy(SortField >= 0 ? SortField : DefaultSortField(), true)));
            sort.Children.Add(Tool(Ic.SortDesc, "Sort descending (Z to A) by the current column", () => SortBy(SortField >= 0 ? SortField : DefaultSortField(), false)));
            sort.Children.Add(Tool(Ic.Sort, "Remove sort", ClearSort));
            sort.Children.Add(Ui.ToolButton("Filtering by selection", Ic.Filter, "Filter"));
            sort.Children.Add(Tool(Ic.FilterOff, "Remove filter and search", () => SetSearch("")));
            sp.Children.Add(Group(sort));

            var find = new StackPanel { Orientation = Orientation.Horizontal };
            find.Children.Add(Tool(Ic.Search, "Find (Ctrl+F)", () => _searchBox?.Focus()));
            find.Children.Add(Ui.ToolButton("Replace", Ic.Edit, "Replace (Ctrl+H)"));
            sp.Children.Add(Group(find));
        }
        else
        {
            var fields = new StackPanel { Orientation = Orientation.Horizontal };
            fields.Children.Add(Ui.ToolButton("Changing the primary key", Ic.Key, "Primary key"));
            fields.Children.Add(Ui.ToolButton("Inserting fields", Ic.RowAdd, "Insert rows"));
            fields.Children.Add(Ui.ToolButton("Deleting fields", Ic.RowDelete, "Delete rows"));
            fields.Children.Add(Ui.ToolButton("The expression builder", Ic.Calculator, "Builder"));
            fields.Children.Add(Ui.ToolButton("Indexes", Ic.Lightning, "Indexes"));
            sp.Children.Add(Group(fields));
            var check = new StackPanel { Orientation = Orientation.Horizontal };
            check.Children.Add(Ui.ToolButton("Testing validation rules", Ic.Verified, "Test validation rules"));
            check.Children.Add(Tool(Ic.Relationships, "Relationships", () => Main.OpenRelationships(Database)));
            sp.Children.Add(Group(check));
        }
        _contextTools.Content = sp;
    }

    private int DefaultSortField() => Table?.KeyIndex is int k && k >= 0 ? k : 0;

    private static FrameworkElement Group(UIElement content)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(content);
        sp.Children.Add(Ui.Separator().Also(s => { s.Margin = new Thickness(8, 4, 8, 4); s.Height = 22; }));
        return sp;
    }

    private static Button Tool(string glyph, string tip, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(7), MinHeight = 32, MinWidth = 32, ToolTip = tip, Content = Ui.Icon(glyph, 15) };
        b.SetResourceReference(ForegroundProperty, "Brush.Text");
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    private RadioButton ViewRadio(TableView view, string glyph, string label, string tip)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Ui.Icon(glyph, 14).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var rb = new RadioButton { Style = Ui.S("ChipRadio"), GroupName = "TableView" + GetHashCode(), IsChecked = view == View, ToolTip = tip, Content = content, Margin = new Thickness(0, 0, 4, 0) };
        rb.Checked += (_, _) => { if (View != view) SetView(view); };
        System.Windows.Automation.AutomationProperties.SetName(rb, label + " view");
        _viewButtons[view] = rb;
        return rb;
    }

    private static void SetActive(Button b, bool active)
    {
        b.SetResourceReference(BackgroundProperty, active ? "Brush.AccentSoft" : "Brush.Transparent");
        b.SetResourceReference(ForegroundProperty, active ? "Brush.Accent" : "Brush.TextMuted");
    }

    private void UpdateDbButton()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Ic.Database, 18, null, filled: true).Also(i => { i.Foreground = Ui.Hex(Database.Color); i.Margin = new Thickness(0, 0, 9, 0); }));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260 };
        texts.Children.Add(Ui.Text(Database.Title, size: 15, weight: FontWeights.Bold).Also(t => t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont")));
        texts.Children.Add(Ui.Text(Database.FileName, muted: true, size: 11.5));
        row.Children.Add(texts);
        row.Children.Add(Ui.Icon(Ic.ChevronDown, 12, "Brush.TextMuted").Also(i => i.Margin = new Thickness(10, 2, 0, 0)));
        _dbButton.Content = row;
        _dbButton.ToolTip = $"{Database.TablesText} · {Database.RecordCount} records · {Database.SizeText}";
    }

    private void ShowDatabaseMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _dbButton, Placement = PlacementMode.Bottom };
        foreach (var db in SampleDatabases.Recent)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(Ui.Dot(db.Color, 10).Also(x => x.Margin = new Thickness(0, 0, 10, 0)));
            header.Children.Add(new TextBlock { Text = db.Title, FontWeight = db == Database ? FontWeights.SemiBold : FontWeights.Normal });
            var item = new MenuItem { Header = header };
            var target = db;
            item.Click += (_, _) => { if (target != Database) OpenTable(target.First); };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var open = new MenuItem { Header = "Open a database…" };
        open.Click += (_, _) => Toaster.Soon("Opening your own databases");
        menu.Items.Add(open);
        menu.IsOpen = true;
    }

    // ===== Body =====

    private FrameworkElement BuildBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(_navCol);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _navPane.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        _navPane.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        _navPane.Child = BuildNavShell();
        _navRail.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        _navRail.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var railStack = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        railStack.Children.Add(Tool(Ic.PanelLeft, "Show the Navigation Pane (F11)", () => SetNavPane(true)).Also(b => b.HorizontalAlignment = HorizontalAlignment.Center));
        railStack.Children.Add(new TextBlock
        {
            Text = "Navigation Pane", FontSize = 12, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            LayoutTransform = new RotateTransform(90),
        }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted")));
        _navRail.Child = railStack;
        var navHost = new Grid();
        navHost.Children.Add(_navPane);
        navHost.Children.Add(_navRail);
        grid.Children.Add(navHost.At(0));

        var center = new DockPanel();
        var tabBar = new Border { Padding = new Thickness(14, 8, 14, 0), BorderThickness = new Thickness(0, 0, 0, 1) };
        tabBar.SetResourceReference(Border.BackgroundProperty, "Brush.Canvas");
        tabBar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        tabBar.Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _tabs };
        DockPanel.SetDock(tabBar, Dock.Top);
        center.Children.Add(tabBar);
        _navigator = BuildNavigator();
        DockPanel.SetDock(_navigator, Dock.Bottom);
        center.Children.Add(_navigator);
        _body.SetResourceReference(BackgroundProperty, "Brush.Surface");
        center.Children.Add(_body);
        grid.Children.Add(center.At(1));

        _infoPanel.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        _infoPanel.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        _infoPanel.Child = _infoHost;
        grid.Children.Add(_infoPanel.At(2));
        return grid;
    }

    // ===== Navigation Pane =====

    private FrameworkElement BuildNavShell()
    {
        var dock = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(16, 14, 10, 8) };
        head.Children.Add(Tool(Ic.PanelLeft, "Hide the Navigation Pane (F11)", () => SetNavPane(false)).Also(b => { DockPanel.SetDock(b, Dock.Right); b.SetResourceReference(ForegroundProperty, "Brush.TextMuted"); }));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text("All DataHawk Objects", size: 14, weight: FontWeights.SemiBold));
        titles.Children.Add(Ui.Text("Grouped by object type", muted: true, size: 11.5));
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        var search = SearchField("Search…", t => SetNavFilter(t), out _);
        search.Margin = new Thickness(12, 0, 12, 10);
        DockPanel.SetDock(search, Dock.Top);
        dock.Children.Add(search);

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _navList });
        return dock;
    }

    private static string Plural(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "Tables",
        ObjectKind.Query => "Queries",
        ObjectKind.Form => "Forms",
        ObjectKind.Report => "Reports",
        ObjectKind.Macro => "Macros",
        _ => "Modules",
    };

    public static string GlyphFor(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => Ic.Table,
        ObjectKind.Query => Ic.Query,
        ObjectKind.Form => Ic.Form,
        ObjectKind.Report => Ic.Report,
        ObjectKind.Macro => Ic.Macro,
        _ => Ic.Code,
    };

    private void BuildNavPane()
    {
        _navList.Children.Clear();
        NavTableCount = 0;
        bool Match(string name) => NavFilter.Length == 0 || name.Contains(NavFilter, StringComparison.CurrentCultureIgnoreCase);

        foreach (var kind in Enum.GetValues<ObjectKind>())
        {
            var names = kind == ObjectKind.Table
                ? Database.Tables.Select(t => (Name: t.Name, Description: t.Description, Table: (DbTable?)t)).ToList()
                : Database.ObjectsOf(kind).Select(o => (Name: o.Name, Description: o.Description, Table: (DbTable?)null)).ToList();
            var shown = names.Where(n => Match(n.Name)).ToList();
            if (names.Count == 0 || (NavFilter.Length > 0 && shown.Count == 0)) continue;
            bool collapsed = _collapsed.Contains(kind) && NavFilter.Length == 0;

            var head = new DockPanel();
            head.Children.Add(Ui.Text(shown.Count.ToString(), muted: true, size: 11.5).Also(t => DockPanel.SetDock(t, Dock.Right)));
            head.Children.Add(Ui.Icon(collapsed ? Ic.ChevronRight : Ic.ChevronDown, 10, "Brush.TextMuted").Also(i => { i.Width = 18; DockPanel.SetDock(i, Dock.Left); }));
            head.Children.Add(Ui.Text(Plural(kind).ToUpperInvariant(), muted: true, size: 11, weight: FontWeights.SemiBold));
            var headButton = new Button { Style = Ui.S("BaseButton"), Content = head, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 6, 0, 2) };
            var k = kind;
            headButton.Click += (_, _) => ToggleObjectGroup(k);
            System.Windows.Automation.AutomationProperties.SetName(headButton, Plural(kind));
            _navList.Children.Add(headButton);
            if (collapsed) continue;

            foreach (var (name, description, table) in shown)
            {
                bool active = table != null && table == Table;
                var row = new DockPanel();
                row.Children.Add(Ui.Icon(GlyphFor(kind), 15, active ? "Brush.Accent" : "Brush.TextMuted", filled: active).Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
                if (table != null)
                    row.Children.Add(Ui.Text(table.RecordCount.ToString(), muted: true, size: 11).Also(t => { t.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(t, Dock.Right); }));
                row.Children.Add(Ui.Text(name, size: 13, weight: active ? FontWeights.SemiBold : FontWeights.Normal));
                var b = new Button
                {
                    Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 1),
                    ToolTip = description.Length > 0 ? description : name,
                };
                if (active) b.SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
                System.Windows.Automation.AutomationProperties.SetName(b, name);
                if (table != null)
                {
                    var t = table;
                    b.Click += (_, _) => OpenTable(t);
                    NavTableCount++;
                }
                else
                {
                    string what = $"Opening {Plural(kind).ToLowerInvariant()}";
                    b.Click += (_, _) => Toaster.Soon(what);
                }
                _navList.Children.Add(b);
            }
        }
        if (_navList.Children.Count == 0)
            _navList.Children.Add(Ui.Text("Nothing matches.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(8, 10, 8, 0)));
    }

    // ===== Tabs =====

    private void BuildTabs()
    {
        _tabs.Children.Clear();
        foreach (var t in Main.OpenTables)
        {
            bool active = t == Table;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(Ic.Table, 14, active ? "Brush.Accent" : "Brush.TextMuted", filled: active).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
            row.Children.Add(Ui.Text(t.Name, size: 13, weight: active ? FontWeights.SemiBold : FontWeights.Normal, brushKey: active ? "Brush.Text" : "Brush.TextMuted"));
            var close = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(5), MinHeight = 22, MinWidth = 22, Margin = new Thickness(8, 0, 0, 0), Content = Ui.Icon(Ic.Dismiss, 10), ToolTip = $"Close {t.Name}" };
            close.SetResourceReference(ForegroundProperty, "Brush.TextMuted");
            var target = t;
            close.Click += (_, e) => { e.Handled = true; CloseTable(target); };
            System.Windows.Automation.AutomationProperties.SetName(close, $"Close {t.Name}");
            row.Children.Add(close);
            var tab = new Border
            {
                CornerRadius = new CornerRadius(10, 10, 0, 0), Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 0, 3, -1),
                BorderThickness = new Thickness(1, 1, 1, 0), Cursor = Cursors.Hand, Child = row, ToolTip = $"{t.Name}: {t.RecordCountText}",
            };
            tab.SetResourceReference(Border.BackgroundProperty, active ? "Brush.Surface" : "Brush.Transparent");
            tab.SetResourceReference(Border.BorderBrushProperty, active ? "Brush.Border" : "Brush.Transparent");
            tab.MouseLeftButtonUp += (_, _) => { if (target != Table) Activate(target); };
            tab.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTable(target); };
            _tabs.Children.Add(tab);
        }
        var add = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(7), MinHeight = 30, MinWidth = 30, Margin = new Thickness(4, 0, 0, 4), Content = Ui.Icon(Ic.Add, 13), ToolTip = "Open a table", VerticalAlignment = VerticalAlignment.Center };
        add.SetResourceReference(ForegroundProperty, "Brush.TextMuted");
        add.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = add, Placement = PlacementMode.Bottom };
            foreach (var table in Database.Tables)
            {
                var item = new MenuItem { Header = table.Name };
                var t = table;
                item.Click += (_, _) => OpenTable(t);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        System.Windows.Automation.AutomationProperties.SetName(add, "Open a table");
        _tabs.Children.Add(add);
    }

    // ===== Content =====

    private void BuildContent()
    {
        _rowBorders.Clear();
        _designRows.Clear();
        _sheetScroll = null;
        if (_navigator != null) _navigator.Visibility = Table != null && View == TableView.Datasheet ? Visibility.Visible : Visibility.Collapsed;
        if (Table == null) { _body.Content = EmptyState(); return; }
        _body.Content = View == TableView.Datasheet ? BuildDatasheet(Table) : BuildDesign(Table);
        if (InfoPanelOpen) BuildInfo();
    }

    private FrameworkElement EmptyState()
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
        var tile = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(16), HorizontalAlignment = HorizontalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Table, 28, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        sp.Children.Add(tile);
        sp.Children.Add(Ui.Text("No tables open", size: 17, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 14, 0, 4); }));
        sp.Children.Add(Ui.Text($"Pick a table from {Database.Title} to open it.", muted: true).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 0, 0, 16); }));
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var table in Database.Tables)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(Ic.Table, 14).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
            row.Children.Add(new TextBlock { Text = table.Name, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = Ui.S("GhostButton"), Content = row, Margin = new Thickness(4) };
            var t = table;
            b.Click += (_, _) => OpenTable(t);
            wrap.Children.Add(b);
        }
        sp.Children.Add(wrap);
        return sp;
    }

    // ----- Datasheet -----

    private Grid ColumnGrid(DbTable t)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SelectorWidth) });
        foreach (var f in t.Fields) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(f.Width) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AddColumnWidth) });
        return g;
    }

    private static Border Cell(UIElement? child, bool lastRowLine = true)
    {
        var b = new Border { BorderThickness = new Thickness(0, 0, 1, lastRowLine ? 1 : 0), Child = child, ClipToBounds = true };
        b.SetResourceReference(Border.BorderBrushProperty, "Brush.GridLine");
        return b;
    }

    private FrameworkElement BuildDatasheet(DbTable t)
    {
        var header = ColumnGrid(t);
        header.Children.Add(HeaderCell(null).At(0));
        for (int c = 0; c < t.Fields.Length; c++) header.Children.Add(HeaderCell(c).At(c + 1));
        var addCol = new DockPanel { Margin = new Thickness(10, 0, 8, 0) };
        addCol.Children.Add(Ui.Icon(Ic.ChevronDown, 10, "Brush.TextMuted").Also(i => { DockPanel.SetDock(i, Dock.Right); }));
        addCol.Children.Add(Ui.Text("Click to Add", muted: true, size: 12.5));
        var addCell = Cell(addCol);
        addCell.Cursor = Cursors.Hand;
        addCell.ToolTip = "Add a field";
        addCell.MouseLeftButtonUp += (_, _) => Toaster.Soon("Adding fields");
        header.Children.Add(addCell.At(t.Fields.Length + 1));
        var headerBorder = new Border { Child = header, Height = 36, BorderThickness = new Thickness(0, 0, 0, 1) };
        headerBorder.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        headerBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var headerScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = headerBorder };

        var rows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < _order.Count; i++) rows.Children.Add(DataRow(t, i));
        rows.Children.Add(NewRecordRow(t));
        if (_order.Count == 0 && Search.Length > 0)
            rows.Children.Add(Ui.Text($"No records contain “{Search}”.", muted: true).Also(x => x.Margin = new Thickness(SelectorWidth + 12, 16, 0, 0)));
        var body = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new Border { Child = rows, Padding = new Thickness(0, 0, 0, 24) },
        };
        body.ScrollChanged += (_, e) => headerScroll.ScrollToHorizontalOffset(e.HorizontalOffset);
        _sheetScroll = body;

        var dock = new DockPanel();
        DockPanel.SetDock(headerScroll, Dock.Top);
        dock.Children.Add(headerScroll);
        dock.Children.Add(body);
        Dispatcher.BeginInvoke(new Action(() => { if (CurrentRecord > 0 && CurrentRecord <= _rowBorders.Count) _rowBorders[CurrentRecord - 1].BringIntoView(); }), System.Windows.Threading.DispatcherPriority.Loaded);
        UpdateNavigator();
        return dock;
    }

    private Border HeaderCell(int? column)
    {
        if (column is not int c) return Cell(null);
        var f = Table!.Fields[c];
        var dock = new DockPanel { Margin = new Thickness(10, 0, 8, 0) };
        if (SortField == c)
            dock.Children.Add(Ui.Icon(SortAscending ? Ic.ChevronUp : Ic.ChevronDown, 11, "Brush.Accent").Also(i => { i.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(i, Dock.Right); }));
        if (f.PrimaryKey)
            dock.Children.Add(Ui.Icon(Ic.Key, 12, "Brush.Amber", filled: true).Also(i => { i.Margin = new Thickness(0, 0, 6, 0); DockPanel.SetDock(i, Dock.Left); }));
        dock.Children.Add(Ui.Text(f.Caption.Length > 0 ? f.Caption : f.Name, size: 12.5, weight: FontWeights.SemiBold).Also(x => { if (f.IsNumeric || f.Type == FieldType.DateTime) x.HorizontalAlignment = HorizontalAlignment.Right; }));
        var cell = Cell(dock);
        cell.Background = Brushes.Transparent;
        cell.Cursor = Cursors.Hand;
        cell.ToolTip = $"{f.Name} · {f.TypeText}" + (f.Description.Length > 0 ? $"\n{f.Description}" : "") + "\nClick to sort";
        cell.MouseLeftButtonUp += (_, _) => SortBy(c, SortField != c || !SortAscending);
        System.Windows.Automation.AutomationProperties.SetName(cell, f.Name);
        return cell;
    }

    private FrameworkElement DataRow(DbTable t, int position)
    {
        var values = t.Rows[_order[position]];
        var g = ColumnGrid(t);
        g.Children.Add(Cell(null).At(0));
        for (int c = 0; c < t.Fields.Length; c++) g.Children.Add(Cell(Value(t.Fields[c], c < values.Length ? values[c] : null)).At(c + 1));
        g.Children.Add(Cell(null).At(t.Fields.Length + 1));
        var row = new Border { Height = RowHeight, Child = g, Cursor = Cursors.Arrow };
        int pos = position + 1;
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) Toaster.Soon("Editing records");
            else SelectRecord(pos);
        };
        _rowBorders.Add(row);
        PaintRow(position);
        return row;
    }

    private void PaintRow(int index)
    {
        var row = _rowBorders[index];
        bool current = index == CurrentRecord - 1;
        row.SetResourceReference(Border.BackgroundProperty, current ? "Brush.RowSelected" : index % 2 == 1 ? "Brush.Bg" : "Brush.Surface");
        if (row.Child is Grid g && g.Children[0] is Border selector)
        {
            selector.Child = current ? Ui.Icon(Ic.ChevronRight, 11, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center) : null;
            selector.SetResourceReference(Border.BackgroundProperty, current ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
        }
    }

    private static FrameworkElement? Value(Field f, object? v)
    {
        var margin = new Thickness(10, 0, 10, 0);
        switch (f.Type)
        {
            case FieldType.YesNo:
                return Ui.Icon(v is true ? Ic.Checked : Ic.Unchecked, 16, v is true ? "Brush.Accent" : "Brush.TextMuted", filled: v is true)
                    .Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.ToolTip = v is true ? "Yes" : "No"; });
            case FieldType.Attachment:
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = margin, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.Icon(Ic.Attach, 13, "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 4, 0)));
                sp.Children.Add(Ui.Text(Values.Show(f, v), muted: true, size: 12.5));
                return sp;
            case FieldType.Hyperlink:
                if (v == null) return null;
                var link = Ui.Text(Values.Show(f, v), size: 13, brushKey: "Brush.Link").Also(x => { x.Margin = margin; x.TextDecorations = TextDecorations.Underline; x.Cursor = Cursors.Hand; x.ToolTip = "Opening links is coming soon"; });
                return link;
            default:
                if (v == null) return null;
                var text = Ui.Text(Values.Show(f, v).Replace('\n', ' '), size: 13).Also(x => x.Margin = margin);
                if (f.IsNumeric || f.Type == FieldType.DateTime) text.HorizontalAlignment = HorizontalAlignment.Right;
                if (f.Type == FieldType.LongText) text.ToolTip = Values.Show(f, v);
                return text;
        }
    }

    private FrameworkElement NewRecordRow(DbTable t)
    {
        var g = ColumnGrid(t);
        var star = Cell(Ui.Icon(Ic.Add, 11, "Brush.TextMuted").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        star.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        g.Children.Add(star.At(0));
        for (int c = 0; c < t.Fields.Length; c++)
        {
            var f = t.Fields[c];
            var text = f.Type == FieldType.AutoNumber ? Ui.Text("(New)", muted: true, size: 13).Also(x => { x.Margin = new Thickness(10, 0, 10, 0); x.HorizontalAlignment = HorizontalAlignment.Right; })
                : f.DefaultValue.Length > 0 && !f.DefaultValue.StartsWith('=') && f.Type != FieldType.YesNo ? Ui.Text(f.DefaultValue, muted: true, size: 13).Also(x => { x.Margin = new Thickness(10, 0, 10, 0); x.HorizontalAlignment = HorizontalAlignment.Right; })
                : null;
            g.Children.Add(Cell(text).At(c + 1));
        }
        g.Children.Add(Cell(null).At(t.Fields.Length + 1));
        var row = new Border { Height = RowHeight, Child = g, Cursor = Cursors.Hand, ToolTip = "New record" };
        row.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        row.MouseLeftButtonUp += (_, _) => Toaster.Soon("Adding records");
        return row;
    }

    // ----- Record navigator -----

    private FrameworkElement BuildNavigator()
    {
        var bar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text("Record:", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 8, 0)));
        sp.Children.Add(Small(Ic.First, "First record (Ctrl+Home)", FirstRecord));
        sp.Children.Add(Small(Ic.ChevronLeft, "Previous record (Up)", PreviousRecord));
        _recordBox.Margin = new Thickness(4, 0, 4, 0);
        _recordBox.FontSize = 12.5;
        System.Windows.Automation.AutomationProperties.SetName(_recordBox, "Current record");
        sp.Children.Add(_recordBox);
        sp.Children.Add(Small(Ic.ChevronRight, "Next record (Down)", NextRecord));
        sp.Children.Add(Small(Ic.Last, "Last record (Ctrl+End)", LastRecord));
        sp.Children.Add(Small(Ic.Add, "New (blank) record", () => Toaster.Soon("Adding records")));

        _filterChip.MouseLeftButtonUp += FilterChip_Click;
        sp.Children.Add(_filterChip);

        var search = SearchField("Search this table", t => { if (!_settingSearch) SetSearch(t); }, out var box);
        search.Width = 220;
        _searchBox = box;
        sp.Children.Add(search);
        bar.Child = sp;
        return bar;
    }

    private void FilterChip_Click(object sender, MouseButtonEventArgs e) { if (Search.Length > 0) SetSearch(""); }

    private static Button Small(string glyph, string tip, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), MinHeight = 28, MinWidth = 28, ToolTip = tip, Content = Ui.Icon(glyph, 12) };
        b.SetResourceReference(ForegroundProperty, "Brush.Text");
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    private void UpdateNavigator()
    {
        _recordBox.Text = _order.Count == 0 ? "0 of 0" : $"{CurrentRecord} of {_order.Count}";
        bool filtered = Search.Length > 0;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(filtered ? Ic.Filter : Ic.FilterOff, 12, filtered ? "Brush.Accent" : "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        row.Children.Add(Ui.Text(filtered ? "Filtered" : "No Filter", size: 12, brushKey: filtered ? "Brush.Accent" : "Brush.TextMuted"));
        _filterChip.Child = row;
        _filterChip.SetResourceReference(Border.BackgroundProperty, filtered ? "Brush.AccentSoft" : "Brush.Transparent");
        _filterChip.ToolTip = filtered ? "Click to remove the search filter" : "No filter applied";
        UpdateStatus();
    }

    /// <summary>A real search box with a placeholder and a magnifier.</summary>
    private static Grid SearchField(string placeholder, Action<string> changed, out TextBox box)
    {
        var grid = new Grid();
        var tb = new TextBox { Padding = new Thickness(28, 5, 8, 5), MinHeight = 30, FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(tb, placeholder);
        var hint = Ui.Text(placeholder, muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(30, 0, 0, 0); t.IsHitTestVisible = false; });
        tb.TextChanged += (_, _) => { hint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; changed(tb.Text); };
        grid.Children.Add(tb);
        grid.Children.Add(hint);
        grid.Children.Add(Ui.Icon(Ic.Search, 13, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(10, 0, 0, 0); i.IsHitTestVisible = false; }));
        box = tb;
        return grid;
    }

    // ----- Design view -----

    private FrameworkElement BuildDesign(DbTable t)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var columns = new (string Title, GridLength Width)[] { ("", new GridLength(SelectorWidth)), ("Field Name", new GridLength(210)), ("Data Type", new GridLength(170)), ("Description (optional)", new GridLength(1, GridUnitType.Star)) };
        Grid Cols()
        {
            var g = new Grid();
            foreach (var (_, w) in columns) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            return g;
        }

        var list = new StackPanel();
        var head = Cols();
        for (int i = 0; i < columns.Length; i++)
            head.Children.Add(Cell(Ui.Text(columns[i].Title, size: 12.5, weight: FontWeights.SemiBold).Also(x => x.Margin = new Thickness(10, 0, 8, 0))).At(i));
        var headBorder = new Border { Child = head, Height = 36, BorderThickness = new Thickness(0, 0, 0, 1) };
        headBorder.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        headBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        list.Children.Add(headBorder);

        for (int i = 0; i < t.Fields.Length; i++)
        {
            var f = t.Fields[i];
            bool selected = i == SelectedField;
            var g = Cols();
            var sel = Cell(f.PrimaryKey ? Ui.Icon(Ic.Key, 13, "Brush.Amber", filled: true).Also(k => { k.HorizontalAlignment = HorizontalAlignment.Center; k.ToolTip = "Primary key"; })
                : selected ? Ui.Icon(Ic.ChevronRight, 11, "Brush.Accent").Also(k => k.HorizontalAlignment = HorizontalAlignment.Center) : null);
            sel.SetResourceReference(Border.BackgroundProperty, selected ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
            g.Children.Add(sel.At(0));
            g.Children.Add(Cell(Ui.Text(f.Name, size: 13, weight: selected ? FontWeights.SemiBold : FontWeights.Normal).Also(x => x.Margin = new Thickness(10, 0, 8, 0))).At(1));
            var type = new DockPanel { Margin = new Thickness(10, 0, 8, 0) };
            type.Children.Add(Ui.Icon(f.Glyph, 13, "Brush.TextMuted").Also(k => { k.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(k, Dock.Left); }));
            if (selected) type.Children.Add(Ui.Icon(Ic.ChevronDown, 10, "Brush.TextMuted").Also(k => DockPanel.SetDock(k, Dock.Right)));
            type.Children.Add(Ui.Text(f.TypeText, size: 13));
            g.Children.Add(Cell(type).At(2));
            g.Children.Add(Cell(Ui.Text(f.Description, size: 13, muted: true).Also(x => x.Margin = new Thickness(10, 0, 8, 0))).At(3));
            var row = new Border { Height = RowHeight, Child = g };
            row.SetResourceReference(Border.BackgroundProperty, selected ? "Brush.RowSelected" : "Brush.Surface");
            int index = i;
            row.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Toaster.Soon("Changing fields"); else SelectField(index); };
            System.Windows.Automation.AutomationProperties.SetName(row, f.Name);
            _designRows.Add(row);
            list.Children.Add(row);
        }
        var blank = Cols();
        blank.Children.Add(Cell(Ui.Icon(Ic.Add, 11, "Brush.TextMuted").Also(k => k.HorizontalAlignment = HorizontalAlignment.Center)).At(0));
        blank.Children.Add(Cell(Ui.Text("Add a field", muted: true, size: 13).Also(x => x.Margin = new Thickness(10, 0, 8, 0))).At(1));
        blank.Children.Add(Cell(null).At(2));
        blank.Children.Add(Cell(null).At(3));
        var blankRow = new Border { Height = RowHeight, Child = blank, Cursor = Cursors.Hand };
        blankRow.MouseLeftButtonUp += (_, _) => Toaster.Soon("Adding fields");
        list.Children.Add(blankRow);

        grid.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = list }.At(0, 0));
        grid.Children.Add(FieldProperties(t.Fields[Math.Clamp(SelectedField, 0, t.Fields.Length - 1)]).At(0, 1));
        return grid;
    }

    private static FrameworkElement FieldProperties(Field f)
    {
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 14, 18, 16) };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(Ui.Text("FIELD PROPERTIES", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 14, 0)));
        head.Children.Add(Ui.Chip("General", Ic.TableSettings));
        if (f.Type == FieldType.Lookup) head.Children.Add(Ui.Chip("Lookup", Ic.DbLink).Also(c => c.Margin = new Thickness(6, 0, 0, 0)));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        var help = new Border { Width = 300, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(18, 0, 0, 0) };
        help.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        var hs = new StackPanel();
        var hh = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        hh.Children.Add(Ui.Icon(f.Glyph, 15, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        hh.Children.Add(Ui.Text(f.TypeText, size: 13.5, weight: FontWeights.SemiBold));
        hs.Children.Add(hh);
        hs.Children.Add(Ui.Wrap(TypeHelp(f.Type), muted: true, size: 12.5, lineHeight: 18));
        help.Child = hs;
        DockPanel.SetDock(help, Dock.Right);
        dock.Children.Add(help);

        var props = new List<(string, string)>
        {
            ("Field Size", f.SizeText),
            ("Format", f.FormatText),
            ("Caption", f.Caption),
            ("Default Value", f.DefaultValue),
            ("Validation Rule", f.ValidationRule),
            ("Required", f.Required || f.PrimaryKey ? "Yes" : "No"),
            ("Indexed", f.Indexed),
        };
        if (f.Type == FieldType.Lookup)
        {
            var parts = f.LookupFrom.Split('.');
            props.Add(("Row Source", parts.Length == 2 ? $"SELECT [{parts[1]}] FROM [{parts[0]}]" : f.LookupFrom));
            props.Add(("Display Control", "Combo Box"));
        }
        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        int r = 0;
        foreach (var (name, value) in props)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.GridLine");
            Grid.SetColumnSpan(line, 2);
            table.Children.Add(line.At(0, r));
            table.Children.Add(Ui.Text(name, muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 5, 8, 5)).At(0, r));
            table.Children.Add(Ui.Text(value.Length > 0 ? value : "—", muted: value.Length == 0, size: 12.5).Also(t => t.Margin = new Thickness(0, 5, 8, 5)).At(1, r));
            r++;
        }
        dock.Children.Add(table);
        border.Child = dock;
        return border;
    }

    private static string TypeHelp(FieldType type) => type switch
    {
        FieldType.AutoNumber => "A unique number DataHawk adds for each new record. It can't be changed, which makes it a good primary key.",
        FieldType.ShortText => "Letters and numbers up to 255 characters: names, codes, phone numbers. Set Field Size to limit the length.",
        FieldType.LongText => "Long notes and descriptions, up to about 1 GB of text, with optional rich-text formatting.",
        FieldType.Number => "Numbers you might calculate with. Field Size picks the range: Integer, Long Integer, Double and more.",
        FieldType.Currency => "Money, stored exactly to 4 decimal places so totals never round wrong.",
        FieldType.DateTime => "Dates and times, shown in the format you pick (Short Date, General Date…).",
        FieldType.YesNo => "A check box for things that are either true or false.",
        FieldType.Hyperlink => "A web address, email address or file path that opens when clicked.",
        FieldType.Attachment => "Pictures, documents and other files stored with the record, like email attachments.",
        _ => "A value picked from another table. This links the tables together (see Relationships).",
    };

    // ===== Details panel =====

    private void BuildInfo()
    {
        if (Table == null) { _infoHost.Content = null; return; }
        var t = Table;
        var sp = new StackPanel { Margin = new Thickness(18, 16, 18, 20) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Tool(Ic.Dismiss, "Close details", () => SetInfoPanel(false)).Also(b => { DockPanel.SetDock(b, Dock.Right); b.SetResourceReference(ForegroundProperty, "Brush.TextMuted"); }));
        head.Children.Add(Ui.Text("Table details", size: 14, weight: FontWeights.SemiBold));
        sp.Children.Add(head);

        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        title.Children.Add(Ui.Icon(Ic.Table, 18, "Brush.Accent", filled: true).Also(i => i.Margin = new Thickness(0, 0, 9, 0)));
        title.Children.Add(Ui.Text(t.Name, size: 17, weight: FontWeights.Bold));
        sp.Children.Add(title);
        if (t.Description.Length > 0) sp.Children.Add(Ui.Wrap(t.Description, muted: true, size: 12.5, lineHeight: 18).Also(x => x.Margin = new Thickness(0, 0, 0, 14)));

        sp.Children.Add(new TextBlock { Text = "ABOUT", Style = Ui.S("SectionLabel") });
        sp.Children.Add(KeyValue("Records", t.RecordCount.ToString()));
        sp.Children.Add(KeyValue("Fields", t.Fields.Length.ToString()));
        sp.Children.Add(KeyValue("Primary key", t.Key?.Name ?? "None"));
        sp.Children.Add(KeyValue("Modified", When.Ago(t.Modified)));
        sp.Children.Add(KeyValue("Database", t.Database.FileName));

        var rels = t.Database.Relationships.Where(r => r.PrimaryTable == t.Name || r.RelatedTable == t.Name).ToList();
        sp.Children.Add(new TextBlock { Text = "RELATIONSHIPS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 8) });
        if (rels.Count == 0) sp.Children.Add(Ui.Text("Not linked to other tables.", muted: true, size: 12.5));
        foreach (var r in rels)
        {
            bool one = r.PrimaryTable == t.Name;
            string other = one ? r.RelatedTable : r.PrimaryTable;
            var row = new DockPanel();
            row.Children.Add(Ui.Icon(Ic.Link, 14, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(other, size: 13, weight: FontWeights.SemiBold));
            texts.Children.Add(Ui.Text(one ? $"One {t.Name} record to many ({r.RelatedField})" : $"Many to one, by {r.RelatedField}", muted: true, size: 11.5));
            row.Children.Add(texts);
            var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, -10, 0), ToolTip = $"Open {other}" };
            var target = t.Database.Table(other);
            b.Click += (_, _) => { if (target != null) OpenTable(target); };
            sp.Children.Add(b);
        }
        sp.Children.Add(new Button { Style = Ui.S("LinkButton"), Content = "Show all relationships", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }
            .Also(b => b.Click += (_, _) => Main.OpenRelationships(t.Database)));

        var used = t.Database.Objects.Where(o => o.Source == t.Name).ToList();
        if (used.Count > 0)
        {
            sp.Children.Add(new TextBlock { Text = "USED BY", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 8) });
            foreach (var o in used)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                row.Children.Add(Ui.Icon(GlyphFor(o.Kind), 14, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
                row.Children.Add(Ui.Text(o.Kind.ToString().ToLowerInvariant(), muted: true, size: 11.5).Also(x => DockPanel.SetDock(x, Dock.Right)));
                row.Children.Add(Ui.Text(o.Name, size: 13).Also(x => x.ToolTip = o.Description));
                sp.Children.Add(row);
            }
        }

        if (View == TableView.Datasheet && CurrentValues is { } values)
        {
            sp.Children.Add(new TextBlock { Text = $"RECORD {CurrentRecord} OF {_order.Count}", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 8) });
            for (int c = 0; c < t.Fields.Length; c++)
                sp.Children.Add(KeyValue(t.Fields[c].Name, Values.Show(t.Fields[c], c < values.Length ? values[c] : null)));
        }
        _infoHost.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = sp };
    }

    private static FrameworkElement KeyValue(string key, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(Ui.Text(key, muted: true, size: 12.5).At(0));
        g.Children.Add(Ui.Text(value.Length > 0 ? value : "—", size: 12.5).Also(t => { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; }).At(1));
        return g;
    }

    // ===== Status bar and keys =====

    private FrameworkElement BuildStatusBar()
    {
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(22, 7, 22, 7) };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Ui.Icon(Ic.Lock, 12, "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        right.Children.Add(Ui.Text("Preview: sample database, changes aren't saved", muted: true, size: 12));
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        dock.Children.Add(_status);
        border.Child = dock;
        return border;
    }

    private void UpdateStatus()
    {
        if (Table == null) { _status.Text = $"{Database.Title}  ·  {Database.TablesText}  ·  no tables open"; return; }
        string text = View == TableView.Datasheet ? "Datasheet View" : "Design View";
        text += $"  ·  {Table.Name}  ·  {Table.RecordCountText}  ·  {Table.Fields.Length} fields";
        if (SortField >= 0) text += $"  ·  sorted by {Table.Fields[SortField].Name} {(SortAscending ? "A to Z" : "Z to A")}";
        if (Search.Length > 0) text += $"  ·  {_order.Count} match “{Search}”";
        _status.Text = text;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        bool typing = Keyboard.FocusedElement is TextBox;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        bool handled = true;
        if (ctrl && e.Key == Key.F) _searchBox?.Focus();
        else if (e.Key == Key.F11) SetNavPane(!NavPaneOpen);
        else if (e.Key == Key.Escape && Search.Length > 0) SetSearch("");
        else if (typing) handled = false;
        else if (View == TableView.Datasheet)
        {
            switch (e.Key)
            {
                case Key.Down: NextRecord(); break;
                case Key.Up: PreviousRecord(); break;
                case Key.PageDown: SelectRecord(CurrentRecord + 10); break;
                case Key.PageUp: SelectRecord(CurrentRecord - 10); break;
                case Key.Home when ctrl: FirstRecord(); break;
                case Key.End when ctrl: LastRecord(); break;
                default: handled = false; break;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Down: SelectField(SelectedField + 1); break;
                case Key.Up: SelectField(SelectedField - 1); break;
                default: handled = false; break;
            }
        }
        e.Handled = handled;
        base.OnPreviewKeyDown(e);
    }
}
