using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views.Editors;

/// <summary>
/// A table in Datasheet view (an editable grid with the record navigator, sorting, filtering, search, find and
/// replace, totals, hiding and freezing fields, attachments) or Design view (fields, data types, descriptions and
/// field properties). Records are saved as you leave them; design changes are saved with Save.
/// </summary>
public sealed class TableEditor : DocumentEditor
{
    public TableDef? Def { get; private set; }
    public TableData? Data { get; private set; }
    public DataGrid? Grid { get; private set; }
    public string Search { get; private set; } = "";
    public string Filter { get; private set; } = "";
    public bool ShowTotals { get; private set; }

    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<string, string> _totals = new(StringComparer.OrdinalIgnoreCase);
    private TextBox? _searchBox;
    private TextBlock? _recordText;
    private Border? _filterChip;
    private WrapPanel? _totalsBar;

    // Design view
    private TableDef? _draft;
    private int _selected;
    private readonly StackPanel _fieldRows = new();
    private readonly ContentControl _props = new() { Focusable = false };

    public override string[] Views => ["Datasheet", "Design"];

    public TableEditor(DhDatabase db, string? table, string view = "Datasheet") : base(db, ObjectKind.Table, table ?? "")
    {
        Def = table != null ? db.Table(table) ?? throw new DbUserException($"There's no table called {table}.") : null;
        Content = _host;
        if (Def == null)
        {
            _draft = new TableDef
            {
                Name = "",
                Fields =
                [
                    new FieldDef { Name = "ID", Type = FieldType.AutoNumber, PrimaryKey = true, Description = "Unique number for each record" },
                    new FieldDef { Name = "Name", Type = FieldType.ShortText, Size = "255" },
                ],
            };
            IsDirty = true;
            SetView("Design");
        }
        else SetView(view is "Design" ? "Design" : "Datasheet");
    }

    public override void SetView(string view)
    {
        if (view == View) return;
        if (view == "Datasheet" && View == "Design" && (IsDirty || IsNew))
        {
            if (IsNew)
            {
                if (!HawkDialog.Confirm("Save the table first", "A new table has to be saved before you can type records into it.", "Save")) return;
                if (!Save()) return;
            }
            else
            {
                int c = HawkDialog.Choose("Save the design?", "You have to save the table before switching to Datasheet view.", ["Cancel", "Save"], 1, 0, Ic.Save);
                if (c != 1 || !Save()) return;
            }
        }
        if (view == "Design" && View == "Datasheet") CommitEdits();
        View = view;
        if (view == "Design") BuildDesign();
        else BuildDatasheet();
        RaiseChanged();
    }

    // ===================== Datasheet =====================

    internal static PropertyPath PathFor(DataView view, string column)
    {
        var pd = ((ITypedList)view).GetItemProperties(null).Find(column, true);
        return pd != null ? new PropertyPath("(0)", pd) : new PropertyPath(column);
    }

    private void BuildDatasheet()
    {
        Def = Db.Table(ObjectName) ?? throw new DbUserException($"There's no table called {ObjectName}.");
        Data = TableData.Load(Db, Def);
        Data.SaveFailed += (row, message) =>
        {
            Status = "Record not saved: " + message;
            HawkDialog.Error("This record wasn't saved", message + "\n\nFix it and leave the record again, or press Esc twice to undo your changes.");
        };
        Data.SaveSucceeded += _ => { UpdateNavigator(); UpdateTotals(); };
        var view = Data.View;
        var s = App.Settings;
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            CanUserDeleteRows = false,
            CanUserSortColumns = true,
            CanUserReorderColumns = true,
            CanUserResizeColumns = true,
            SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            ItemsSource = view,
            FontSize = s.DatasheetFontSize,
            GridLinesVisibility = s.Gridlines ? DataGridGridLinesVisibility.All : DataGridGridLinesVisibility.None,
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag),
        };
        if (!s.AlternateRows) grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "Brush.Surface");
        foreach (var f in Def.Fields) grid.Columns.Add(Column(f, view));
        grid.PreparingCellForEdit += (_, e) =>
        {
            var box = FindChild<TextBox>(e.EditingElement);
            if (box != null) Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
        };
        grid.CurrentCellChanged += (_, _) => UpdateNavigator();
        grid.PreviewKeyDown += Grid_KeyDown;
        grid.Sorting += (_, _) => Dispatcher.BeginInvoke(UpdateStatus);
        grid.ContextMenuOpening += Grid_ContextMenu;
        grid.ContextMenu = new ContextMenu();
        view.ListChanged += (_, _) => { UpdateNavigator(); UpdateTotals(); };
        Grid = grid;

        var dock = new DockPanel();
        dock.Children.Add(Navigator().Also(n => DockPanel.SetDock(n, Dock.Bottom)));
        _totalsBar = new WrapPanel { Margin = new Thickness(12, 6, 12, 6), Visibility = ShowTotals ? Visibility.Visible : Visibility.Collapsed };
        var totalsBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = _totalsBar };
        totalsBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        totalsBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        DockPanel.SetDock(totalsBorder, Dock.Bottom);
        dock.Children.Add(totalsBorder);
        dock.Children.Add(grid);
        _host.Content = dock;
        Tools = DatasheetTools();
        ApplyFilter();
        UpdateNavigator();
        UpdateTotals();
        Dispatcher.BeginInvoke(() =>
        {
            if (grid.Items.Count > 0 && grid.Columns.Count > 0) GoTo(0);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static T? FindChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) return null;
        if (root is T t) return t;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindChild<T>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        if (root is ContentPresenter { Content: DependencyObject c }) return FindChild<T>(c);
        return null;
    }

    private DataGridColumn Column(FieldDef f, DataView view) => MakeColumn(Db, Def!, f, view, (drv, field) => ShowAttachments(drv, field));

    /// <summary>A datasheet column for a field (also used by subforms).</summary>
    internal static DataGridColumn MakeColumn(DhDatabase Db, TableDef Def, FieldDef f, DataView view, Action<DataRowView, FieldDef>? attach)
    {
        var path = PathFor(view, f.Name);
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        if (f.PrimaryKey) header.Children.Add(Ui.Icon(Ic.Key, 11, "Brush.Amber", true).Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        header.Children.Add(new TextBlock { Text = f.DisplayName });
        header.ToolTip = $"{f.Name} · {f.TypeText}" + (f.Description.Length > 0 ? "\n" + f.Description : "") + (f.Required ? "\nRequired" : "");
        double width = f.Width > 0 ? f.Width : f.Type switch
        {
            FieldType.YesNo => 80,
            FieldType.AutoNumber or FieldType.Number => 100,
            FieldType.Currency => 110,
            FieldType.DateTime => 120,
            FieldType.Attachment => 90,
            FieldType.LongText => 240,
            _ => 150,
        };
        width = Math.Max(width, f.DisplayName.Length * 8 + 34);
        var type = Db.ClrType(f);
        DataGridColumn column;
        switch (f.Type)
        {
            case FieldType.YesNo:
            {
                var factory = new FrameworkElementFactory(typeof(CheckBox));
                factory.SetBinding(ToggleButton.IsCheckedProperty, new Binding { Path = path, Converter = BoolConverter.Instance, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                factory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                factory.SetValue(MarginProperty, new Thickness(0));
                column = new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = factory }, SortMemberPath = f.Name };
                break;
            }
            case FieldType.Lookup:
            case FieldType.ShortText when f.ValueList.Trim().Length > 0:
            {
                var items = TableData.LookupItems(Db, f);
                column = new DataGridComboBoxColumn
                {
                    ItemsSource = items,
                    SelectedValuePath = "Key",
                    DisplayMemberPath = "Text",
                    SelectedValueBinding = new Binding { Path = path, Converter = NullConverter.Instance, Mode = BindingMode.TwoWay },
                    SortMemberPath = f.Name,
                };
                break;
            }
            case FieldType.Attachment:
            {
                var factory = new FrameworkElementFactory(typeof(Button));
                factory.SetValue(StyleProperty, Ui.S("BaseButton"));
                factory.SetValue(PaddingProperty, new Thickness(6, 2, 6, 2));
                factory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
                factory.SetValue(ToolTipProperty, "Add, open or remove files");
                factory.SetBinding(ContentProperty, new Binding { Path = path, Converter = new ShowConverter(f), Mode = BindingMode.OneWay });
                factory.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
                {
                    if (sender is FrameworkElement { DataContext: DataRowView drv } && attach != null) Guard(() => attach(drv, f));
                }));
                column = new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = factory }, IsReadOnly = true, SortMemberPath = f.Name };
                break;
            }
            case FieldType.ShortText or FieldType.Hyperlink:
            {
                var col = new DataGridTextColumn
                {
                    Binding = new Binding { Path = path, Mode = BindingMode.TwoWay, Converter = NullConverter.Instance },
                    EditingElementStyle = Ui.S("CellEditor"),
                };
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                if (f.Type == FieldType.Hyperlink)
                {
                    style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Brush.Link")));
                    style.Setters.Add(new Setter(TextBlock.TextDecorationsProperty, TextDecorations.Underline));
                }
                col.ElementStyle = style;
                column = col;
                break;
            }
            default:
            {
                var show = new FrameworkElementFactory(typeof(TextBlock));
                show.SetBinding(TextBlock.TextProperty, new Binding { Path = path, Converter = new ShowConverter(f), Mode = BindingMode.OneWay });
                show.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                if (f.RightAligned) show.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
                if (f.Type == FieldType.AutoNumber) show.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
                var edit = new FrameworkElementFactory(typeof(TextBox));
                edit.SetValue(StyleProperty, Ui.S("CellEditor"));
                edit.SetBinding(TextBox.TextProperty, new Binding { Path = path, Converter = new EditConverter(f, type), Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true });
                if (f.RightAligned) edit.SetValue(TextBox.TextAlignmentProperty, TextAlignment.Right);
                if (f.Type == FieldType.LongText) { edit.SetValue(TextBox.AcceptsReturnProperty, true); edit.SetValue(TextBox.TextWrappingProperty, TextWrapping.Wrap); }
                column = new DataGridTemplateColumn
                {
                    CellTemplate = new DataTemplate { VisualTree = show },
                    CellEditingTemplate = new DataTemplate { VisualTree = edit },
                    SortMemberPath = f.Name,
                    IsReadOnly = f.Type == FieldType.AutoNumber,
                };
                break;
            }
        }
        column.Header = header;
        column.Width = new DataGridLength(width);
        column.MinWidth = 40;
        if (Def.IsLinked && Def.Schema == "main") column.IsReadOnly = true;
        return column;
    }

    private FrameworkElement DatasheetTools()
    {
        return ToolRow(
            Tool(Ic.RowAdd, "New", NewRecord, "New record (Ctrl++)"),
            Tool(Ic.RowDelete, "Delete", DeleteSelected, "Delete the selected records (Delete)"),
            Tool(Ic.Undo, "Undo", UndoRecord, "Undo changes to this record (Esc)", false),
            Tool(Ic.Totals, "Totals", () => SetTotals(!ShowTotals), "Show totals under the datasheet"),
            Sep(),
            Tool(Ic.SortAsc, "Ascending", () => SortCurrent(ListSortDirection.Ascending), "Sort A to Z by the current column", false),
            Tool(Ic.SortDesc, "Descending", () => SortCurrent(ListSortDirection.Descending), "Sort Z to A by the current column", false),
            Tool(Ic.Sort, "Remove sort", ClearSort, "Remove sort", false),
            Tool(Ic.Filter, "Selection", FilterBySelection, "Show only records with the value in the current cell"),
            Tool(Ic.FilterOff, "Clear filter", ClearFilters, "Remove filters and search", false),
            Sep(),
            Tool(Ic.Search, "Find", () => _searchBox?.Focus(), "Find (Ctrl+F)", false),
            Tool(Ic.Edit, "Replace", FindReplace, "Find and replace (Ctrl+H)"),
            Sep(),
            Tool(Ic.TableAdd, "Add field", AddFieldQuick, "Add a field to the table"),
            Tool(Ic.Freeze, "Freeze", FreezeCurrent, "Freeze the fields up to the current one (they stay when you scroll)", false),
            Tool(Ic.EyeOff, "Hide", HideCurrent, "Hide the current field", false),
            Tool(Ic.Eye, "Unhide all", UnhideAll, "Show hidden fields", false),
            Tool(Ic.Refresh, "Refresh", Requery, "Read the records again (F5)", false));
    }

    // ----- Record navigator -----

    private FrameworkElement Navigator()
    {
        var bar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Ui.Text("Record:", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(0, 0, 8, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
        sp.Children.Add(Ui.IconAction(Ic.First, "First record (Ctrl+Home)", () => GoTo(0), 12));
        sp.Children.Add(Ui.IconAction(Ic.ChevronLeft, "Previous record", () => GoTo(CurrentIndex - 1), 12));
        _recordText = Ui.Text("", size: 12.5).Also(t => { t.MinWidth = 90; t.TextAlignment = TextAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(4, 0, 4, 0); });
        sp.Children.Add(_recordText);
        sp.Children.Add(Ui.IconAction(Ic.ChevronRight, "Next record", () => GoTo(CurrentIndex + 1), 12));
        sp.Children.Add(Ui.IconAction(Ic.Last, "Last record (Ctrl+End)", () => GoTo(RecordCount - 1), 12));
        sp.Children.Add(Ui.IconAction(Ic.Add, "New record", NewRecord, 12));
        _filterChip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 9, 3), Margin = new Thickness(12, 0, 12, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        _filterChip.MouseLeftButtonUp += (_, _) => ClearFilters();
        sp.Children.Add(_filterChip);
        var search = Ui.SearchField("Search this table", out var box, 230);
        box.TextChanged += (_, _) => { Search = box.Text.Trim(); ApplyFilter(); };
        _searchBox = box;
        sp.Children.Add(search);
        bar.Child = sp;
        return bar;
    }

    public int RecordCount => Data?.View.Count ?? 0;

    public int CurrentIndex
    {
        get
        {
            if (Grid?.CurrentItem is DataRowView drv) return Data!.View.Cast<DataRowView>().ToList().IndexOf(drv);
            return Grid?.CurrentCell.Item is DataRowView d2 ? Data!.View.Cast<DataRowView>().ToList().IndexOf(d2) : -1;
        }
    }

    /// <summary>Moves to a record (0-based, in the current sort and filter).</summary>
    public void GoTo(int index)
    {
        if (Grid == null || Data == null) return;
        int count = Data.View.Count;
        if (count == 0) return;
        index = Math.Clamp(index, 0, count - 1);
        var item = Data.View[index];
        var column = Grid.CurrentCell.Column ?? Grid.Columns.FirstOrDefault(c => c.Visibility == Visibility.Visible);
        if (column == null) return;
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        Grid.SelectedCells.Clear();
        var info = new DataGridCellInfo(item, column);
        Grid.CurrentCell = info;
        Grid.SelectedCells.Add(info);
        Grid.ScrollIntoView(item, column);
        UpdateNavigator();
    }

    private void UpdateNavigator()
    {
        if (_recordText == null || Data == null) return;
        int i = CurrentIndex;
        int n = Data.View.Count;
        _recordText.Text = n == 0 ? "0 of 0" : i < 0 ? $"(New) of {n}" : $"{i + 1} of {n}";
        bool filtered = Search.Length > 0 || Filter.Length > 0;
        if (_filterChip != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(filtered ? Ic.Filter : Ic.FilterOff, 12, filtered ? "Brush.Accent" : "Brush.TextMuted").Also(x => x.Margin = new Thickness(0, 0, 6, 0)));
            row.Children.Add(Ui.Text(filtered ? "Filtered" : "No Filter", size: 12, brushKey: filtered ? "Brush.Accent" : "Brush.TextMuted"));
            _filterChip.Child = row;
            _filterChip.SetResourceReference(Border.BackgroundProperty, filtered ? "Brush.AccentSoft" : "Brush.Transparent");
            _filterChip.ToolTip = filtered ? "Click to remove the filter and search" : "No filter";
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (View != "Datasheet" || Def == null || Data == null) return;
        string text = $"Datasheet View  ·  {Def.Name}  ·  {Data.Table.Rows.Cast<DataRow>().Count(r => r.RowState != DataRowState.Deleted):#,##0} records";
        if (Data.View.Sort.Length > 0) text += $"  ·  sorted by {Data.View.Sort.Replace("[", "").Replace("]", "").Replace(" DESC", " (Z to A)").Replace(" ASC", "")}";
        if (Search.Length > 0 || Filter.Length > 0) text += $"  ·  {Data.View.Count:#,##0} shown";
        if (Def.IsLinked) text += $"  ·  linked: {Def.LinkSource}";
        int pending = Data.Pending;
        if (pending > 0) text += $"  ·  {pending} not saved";
        Status = text;
    }

    // ----- Records -----

    public void NewRecord()
    {
        if (Grid == null) return;
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        var placeholder = CollectionView.NewItemPlaceholder;
        var column = Grid.Columns.FirstOrDefault(c => !c.IsReadOnly && c.Visibility == Visibility.Visible) ?? Grid.Columns.FirstOrDefault();
        if (column == null) return;
        Grid.ScrollIntoView(placeholder, column);
        Grid.SelectedCells.Clear();
        Grid.CurrentCell = new DataGridCellInfo(placeholder, column);
        Grid.Focus();
        Grid.BeginEdit();
    }

    private List<DataRow> SelectedRows()
    {
        if (Grid == null) return [];
        var rows = Grid.SelectedCells.Select(c => c.Item).OfType<DataRowView>().Select(v => v.Row).Distinct().ToList();
        if (rows.Count == 0 && Grid.CurrentItem is DataRowView drv) rows.Add(drv.Row);
        return rows;
    }

    public void DeleteSelected()
    {
        if (Data == null || Grid == null) return;
        Grid.CancelEdit(DataGridEditingUnit.Row);
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        if (App.Settings.ConfirmDeletes && !SelfTest.IsRunning &&
            !HawkDialog.Confirm($"Delete {(rows.Count == 1 ? "this record" : rows.Count + " records")}?", "Once they're deleted, you can't undo it.", "Delete", glyph: Ic.Delete, danger: true)) return;
        var problem = Data.Delete(rows);
        if (problem != null) HawkDialog.Error("Couldn't delete", problem);
        UpdateNavigator();
        UpdateTotals();
        Db.RaiseChanged();
    }

    public void UndoRecord()
    {
        if (Grid == null || Data == null) return;
        Grid.CancelEdit(DataGridEditingUnit.Row);
        foreach (var r in SelectedRows().Where(r => r.RowState is DataRowState.Modified or DataRowState.Added)) Data.Undo(r);
        UpdateStatus();
    }

    public override void CommitEdits()
    {
        if (Grid == null || Data == null) return;
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        var problems = Data.SaveAll();
        if (problems.Count > 0) Status = "Not saved: " + problems[0];
    }

    public override void Requery()
    {
        if (View != "Datasheet") return;
        CommitEdits();
        var saved = (Search, Filter);
        BuildDatasheet();
        (Search, Filter) = saved;
        if (_searchBox != null) _searchBox.Text = Search;
        ApplyFilter();
    }

    private void Grid_KeyDown(object sender, KeyEventArgs e)
    {
        if (Grid == null) return;
        bool editing = Keyboard.FocusedElement is TextBox or ComboBox || e.OriginalSource is TextBox;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.Delete && !editing && Grid.SelectedCells.Count > 0)
        {
            // Delete clears the cells, or deletes records when whole rows are selected (like Access).
            bool wholeRows = Grid.SelectedCells.Count >= Grid.Columns.Count(c => c.Visibility == Visibility.Visible) && Grid.SelectedCells.Select(c => c.Item).Distinct().Count() * Grid.Columns.Count(c => c.Visibility == Visibility.Visible) == Grid.SelectedCells.Count;
            if (wholeRows) { DeleteSelected(); e.Handled = true; }
        }
        else if (e.Key == Key.Escape && !editing && Grid.CurrentItem is DataRowView drv && drv.Row.RowState is DataRowState.Modified or DataRowState.Added)
        {
            Data?.Undo(drv.Row);
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add)) { NewRecord(); e.Handled = true; }
        else if (ctrl && e.Key == Key.F) { _searchBox?.Focus(); e.Handled = true; }
        else if (ctrl && e.Key == Key.H) { Guard(FindReplace); e.Handled = true; }
        else if (e.Key == Key.F5) { Requery(); e.Handled = true; }
        else if (ctrl && e.Key == Key.Home && !editing) { GoTo(0); e.Handled = true; }
        else if (ctrl && e.Key == Key.End && !editing) { GoTo(RecordCount - 1); e.Handled = true; }
    }

    // ----- Sort, filter, search -----

    private string? CurrentField => Grid?.CurrentCell.Column?.SortMemberPath is { Length: > 0 } p ? p : null;

    public void SortBy(string field, ListSortDirection direction)
    {
        if (Grid == null) return;
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        var view = CollectionViewSource.GetDefaultView(Grid.ItemsSource);
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription(field, direction));
        foreach (var c in Grid.Columns) c.SortDirection = c.SortMemberPath == field ? direction : null;
        UpdateStatus();
    }

    private void SortCurrent(ListSortDirection d)
    {
        if (CurrentField is { } f) SortBy(f, d);
        else Toaster.Show("Click a cell in the column to sort by first.");
    }

    public void ClearSort()
    {
        if (Grid == null) return;
        var view = CollectionViewSource.GetDefaultView(Grid.ItemsSource);
        view.SortDescriptions.Clear();
        foreach (var c in Grid.Columns) c.SortDirection = null;
        if (Data != null) Data.View.Sort = "";
        UpdateStatus();
    }

    private static string FilterName(string column) => "[" + column.Replace("\\", "\\\\").Replace("]", "\\]") + "]";

    private static string FilterValue(object v) => v switch
    {
        string s => "'" + s.Replace("'", "''") + "'",
        DateTime d => "#" + d.ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture) + "#",
        bool b => b ? "true" : "false",
        IFormattable x => x.ToString(null, CultureInfo.InvariantCulture),
        _ => "'" + Convert.ToString(v, CultureInfo.InvariantCulture)?.Replace("'", "''") + "'",
    };

    private static string LikeValue(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in s) sb.Append(c is '*' or '%' or '[' or ']' ? $"[{c}]" : c == '\'' ? "''" : c.ToString());
        return sb.ToString();
    }

    public void SetSearch(string text)
    {
        Search = text.Trim();
        if (_searchBox != null && _searchBox.Text != text) _searchBox.Text = text;
        ApplyFilter();
    }

    /// <summary>Filters to records where <paramref name="field"/> equals (or doesn't equal, or contains) a value.</summary>
    public void FilterBy(string field, object? value, string how = "Equals")
    {
        string col = FilterName(field);
        string cond = value is null or DBNull
            ? (how == "Does not equal" ? $"{col} IS NOT NULL" : $"{col} IS NULL")
            : how switch
            {
                "Does not equal" => $"({col} <> {FilterValue(value)} OR {col} IS NULL)",
                "Contains" => $"Convert({col}, 'System.String') LIKE '%{LikeValue(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")}%'",
                "Greater" => $"{col} >= {FilterValue(value)}",
                "Less" => $"{col} <= {FilterValue(value)}",
                _ => $"{col} = {FilterValue(value)}",
            };
        Filter = Filter.Length == 0 ? cond : $"({Filter}) AND {cond}";
        ApplyFilter();
    }

    private void FilterBySelection()
    {
        if (Grid?.CurrentCell.Item is DataRowView drv && CurrentField is { } f) FilterBy(f, drv[f]);
        else Toaster.Show("Click a cell with the value to filter by first.");
    }

    public void ClearFilters()
    {
        Filter = "";
        Search = "";
        if (_searchBox != null) _searchBox.Text = "";
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (Data == null || Def == null) return;
        Grid?.CommitEdit(DataGridEditingUnit.Row, true);
        var parts = new List<string>();
        if (Filter.Length > 0) parts.Add("(" + Filter + ")");
        if (Search.Length > 0)
        {
            string like = LikeValue(Search);
            var ors = Def.Fields.Where(f => f.Type != FieldType.Attachment).Select(f => $"Convert({FilterName(f.Name)}, 'System.String') LIKE '%{like}%'");
            parts.Add("(" + string.Join(" OR ", ors) + ")");
        }
        try { Data.View.RowFilter = string.Join(" AND ", parts); }
        catch (Exception ex) when (ex is EvaluateException or SyntaxErrorException) { Data.View.RowFilter = ""; Status = "That filter didn't work: " + ex.Message; }
        UpdateNavigator();
        UpdateTotals();
    }

    // ----- Context menus -----

    private void Grid_ContextMenu(object sender, ContextMenuEventArgs e)
    {
        if (Grid == null) return;
        var menu = new ContextMenu();
        void Add(string header, Action a, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => Guard(a);
            menu.Items.Add(item);
        }
        var cell = Grid.CurrentCell;
        string? field = CurrentField;
        object? value = cell.Item is DataRowView drv && field != null ? drv[field] : null;
        if (field != null && cell.Item is DataRowView)
        {
            string shown = value is null or DBNull ? "(blank)" : Def!.Field(field) is { } fd ? Values.Show(fd, value) : Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
            if (shown.Length > 30) shown = shown[..30] + "…";
            Add($"Equals “{shown}”", () => FilterBy(field, value));
            Add($"Does not equal “{shown}”", () => FilterBy(field, value, "Does not equal"));
            if (value is string) Add($"Contains “{shown}”", () => FilterBy(field, value, "Contains"));
            if (value is long or double or decimal or DateTime)
            {
                Add($"At least {shown}", () => FilterBy(field, value, "Greater"));
                Add($"At most {shown}", () => FilterBy(field, value, "Less"));
            }
            Add("Clear filters", ClearFilters, Filter.Length > 0 || Search.Length > 0);
            menu.Items.Add(new Separator());
            Add("Sort A to Z", () => SortBy(field, ListSortDirection.Ascending));
            Add("Sort Z to A", () => SortBy(field, ListSortDirection.Descending));
            menu.Items.Add(new Separator());
            if (Def!.Field(field) is { Type: FieldType.Hyperlink } && value is string url && url.Length > 0) Add("Open link", () => OpenLink(url));
            Add("Copy", () => ApplicationCommands.Copy.Execute(null, Grid));
            Add("Paste", () => PasteIntoCell(), Clipboard.ContainsText());
            menu.Items.Add(new Separator());
            Add("Total this field…", () => ChooseTotal(field));
            Add("Hide this field", HideCurrent);
            Add("Freeze fields up to here", FreezeCurrent);
            Add("Unfreeze all fields", () => Grid.FrozenColumnCount = 0, Grid.FrozenColumnCount > 0);
            menu.Items.Add(new Separator());
        }
        Add("New record", NewRecord);
        Add("Delete record", DeleteSelected, SelectedRows().Count > 0);
        Grid.ContextMenu = menu;
    }

    private void PasteIntoCell()
    {
        if (Grid?.CurrentCell.Item is not DataRowView drv || CurrentField is not { } field || Def?.Field(field) is not { } f) return;
        string text = Clipboard.GetText().Trim();
        var type = Db.ClrType(f);
        if (!Values.TryParse(type, text, out var v)) { HawkDialog.Error("Can't paste that here", $"“{text}” isn't a {f.TypeText.ToLowerInvariant()} value."); return; }
        drv.BeginEdit();
        drv[field] = v ?? DBNull.Value;
        drv.EndEdit();
    }

    private static void OpenLink(string url)
    {
        string target = url.Contains("://") || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || File.Exists(url) || Directory.Exists(url) ? url : url.Contains('@') ? "mailto:" + url : "https://" + url;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { HawkDialog.Error("Couldn't open the link", ex.Message); }
    }

    private void HideCurrent()
    {
        if (Grid?.CurrentCell.Column is { } c) c.Visibility = Visibility.Collapsed;
    }

    private void UnhideAll()
    {
        if (Grid == null) return;
        foreach (var c in Grid.Columns) c.Visibility = Visibility.Visible;
    }

    private void FreezeCurrent()
    {
        if (Grid?.CurrentCell.Column is { } c) Grid.FrozenColumnCount = c.DisplayIndex + 1;
    }

    // ----- Totals -----

    public void SetTotals(bool on)
    {
        ShowTotals = on;
        if (on && _totals.Count == 0 && Def != null)
        {
            foreach (var f in Def.Fields)
                if (f.Type is FieldType.Currency || f.Type == FieldType.Number && !f.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase)) _totals[f.Name] = "Sum";
            if (Def.Key is { } k) _totals[k.Name] = "Count";
        }
        if (_totalsBar != null) _totalsBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateTotals();
    }

    private void ChooseTotal(string field)
    {
        var options = new[] { "None", "Sum", "Average", "Count", "Minimum", "Maximum" };
        var choice = HawkDialog.Choices(options, Math.Max(0, Array.IndexOf(options, _totals.TryGetValue(field, out var t) ? t : "None")));
        if (!HawkDialog.Form($"Total for {field}", "Shown in the totals row under the datasheet.", choice, "OK", Ic.Totals)) return;
        if (choice.SelectedText == "None") _totals.Remove(field); else _totals[field] = choice.SelectedText;
        SetTotals(true);
    }

    public string TotalText(string field)
    {
        if (Data == null || Def?.Field(field) is not { } f || !_totals.TryGetValue(field, out var kind)) return "";
        var values = Data.View.Cast<DataRowView>().Select(v => v[field]).Where(v => v is not DBNull).ToList();
        if (kind == "Count") return values.Count.ToString("#,##0", CultureInfo.CurrentCulture);
        var nums = values.Where(v => v is long or double or decimal).Select(v => Convert.ToDecimal(v, CultureInfo.InvariantCulture)).ToList();
        if (nums.Count == 0) return "—";
        decimal result = kind switch { "Average" => nums.Average(), "Minimum" => nums.Min(), "Maximum" => nums.Max(), _ => nums.Sum() };
        return f.Type == FieldType.Currency ? Values.FormatNumber(result, f.Format.Length > 0 ? f.Format : "Currency") : result.ToString("#,##0.##", CultureInfo.CurrentCulture);
    }

    private void UpdateTotals()
    {
        if (_totalsBar == null || !ShowTotals || Def == null) return;
        _totalsBar.Children.Clear();
        _totalsBar.Children.Add(Ui.Text("TOTALS", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => { t.Margin = new Thickness(0, 4, 14, 4); t.VerticalAlignment = VerticalAlignment.Center; }));
        foreach (var f in Def.Fields.Where(f => _totals.ContainsKey(f.Name)))
        {
            var chip = Ui.Chip($"{f.DisplayName}: {TotalText(f.Name)} ({_totals[f.Name].ToLowerInvariant()})", Ic.Totals).Also(c => { c.Margin = new Thickness(0, 2, 8, 2); c.Cursor = Cursors.Hand; c.ToolTip = "Click to change"; });
            string name = f.Name;
            chip.MouseLeftButtonUp += (_, _) => ChooseTotal(name);
            _totalsBar.Children.Add(chip);
        }
        if (_totals.Count == 0) _totalsBar.Children.Add(Ui.Text("Right-click a column and choose Total this field.", muted: true, size: 12));
    }

    // ----- Find and replace -----

    private void FindReplace()
    {
        if (Data == null || Def == null) return;
        CommitEdits();
        var find = new TextBox { MinWidth = 320 };
        var replace = new TextBox { MinWidth = 320 };
        var fields = new List<string> { "All fields" };
        fields.AddRange(Def.Fields.Where(f => f.IsText).Select(f => f.Name));
        int start = CurrentField is { } cf && fields.Contains(cf) ? fields.IndexOf(cf) : 0;
        var where = HawkDialog.Choices(fields, start);
        var whole = HawkDialog.Check("Match the whole field");
        var matchCase = HawkDialog.Check("Match case");
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Find what", find));
        body.Children.Add(HawkDialog.Field("Replace with", replace));
        body.Children.Add(HawkDialog.Field("Look in", where));
        body.Children.Add(whole);
        body.Children.Add(matchCase);
        if (!HawkDialog.Form("Find and replace", "Changes text in the records shown (Short Text, Long Text and Hyperlink fields).", body, "Replace all", Ic.Edit,
            () => find.Text.Length > 0)) return;
        var targets = where.SelectedIndex == 0 ? Def.Fields.Where(f => f.IsText).Select(f => f.Name).ToList() : [where.SelectedText];
        int n = ReplaceAll(find.Text, replace.Text, targets, whole.IsChecked == true, matchCase.IsChecked == true);
        Toaster.Show(n == 0 ? $"“{find.Text}” wasn't found." : $"{n} value{(n == 1 ? "" : "s")} replaced.");
    }

    public int ReplaceAll(string find, string with, List<string> fields, bool wholeField, bool matchCase)
    {
        if (Data == null) return 0;
        var cmp = matchCase ? StringComparison.CurrentCulture : StringComparison.CurrentCultureIgnoreCase;
        int n = 0;
        foreach (var drv in Data.View.Cast<DataRowView>().ToList())
        {
            bool changed = false;
            foreach (var field in fields)
            {
                if (drv[field] is not string s) continue;
                string ns = wholeField ? (string.Equals(s, find, cmp) ? with : s) : s.Replace(find, with, cmp);
                if (ns == s) continue;
                if (!changed) drv.BeginEdit();
                drv[field] = ns;
                changed = true;
                n++;
            }
            if (changed)
            {
                drv.EndEdit();
                if (!Data.AutoSave) Data.Save(drv.Row);
            }
        }
        return n;
    }

    // ----- Attachments -----

    private void ShowAttachments(DataRowView drv, FieldDef f)
    {
        if (Data == null) return;
        Grid?.CommitEdit(DataGridEditingUnit.Row, true);
        var row = drv.Row;
        if (row.RowState is DataRowState.Added or DataRowState.Modified)
        {
            var error = Data.Save(row);
            if (error != null) { HawkDialog.Error("Save the record first", error); return; }
        }
        if (Data.RowIdOf(row) == 0) { HawkDialog.Info("Save the record first", "Type something in the new record and leave it, then add files to it."); return; }
        AttachmentsDialog.Show(Data, row, f.Name);
        UpdateTotals();
    }

    // ----- Quick field -----

    private void AddFieldQuick()
    {
        if (Def == null) return;
        if (Def.IsLinked && Def.Schema == "main") { HawkDialog.Info("Linked table", "This table is a copy of another source. Change the design there and refresh."); return; }
        CommitEdits();
        var name = new TextBox { MinWidth = 320, Text = Db.Table(Def.Name)!.Field("Field1") == null ? "Field1" : "NewField" };
        var types = new[] { FieldType.ShortText, FieldType.Number, FieldType.Currency, FieldType.DateTime, FieldType.YesNo, FieldType.LongText, FieldType.Hyperlink, FieldType.Attachment };
        var type = HawkDialog.Choices(types.Select(FieldDef.TypeName), 0);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Field name", name));
        body.Children.Add(HawkDialog.Field("Data type", type));
        string? problem = null;
        var err = Ui.Text("", size: 12.5, brushKey: "Brush.Danger");
        body.Children.Add(err);
        if (!HawkDialog.Form("Add a field", $"Adds a field to {Def.Name}. Open Design view for all the field properties.", body, "Add", Ic.TableAdd, () =>
        {
            problem = DhDatabase.NameProblem(name.Text.Trim(), "field name") ?? (Def.Field(name.Text.Trim()) != null ? "The table already has a field with that name." : null);
            err.Text = problem ?? "";
            return problem == null;
        })) return;
        var after = Def.Clone();
        foreach (var f in after.Fields) f.OriginalName = f.Name;
        var nf = new FieldDef { Name = name.Text.Trim(), Type = types[type.SelectedIndex] };
        if (nf.Type == FieldType.Number) nf.Size = "Long Integer";
        after.Fields.Add(nf);
        Db.ApplyDesign(Def, after);
        BuildDatasheet();
    }

    /// <summary>Saves datasheet column widths (Access asks; DataHawk just keeps them).</summary>
    private void SaveLayout()
    {
        if (Grid == null || Def == null) return;
        bool changed = false;
        foreach (var c in Grid.Columns)
        {
            var f = Def.Field(c.SortMemberPath);
            if (f == null || c.ActualWidth <= 0) continue;
            double w = Math.Round(c.ActualWidth);
            if (Math.Abs(w - f.Width) > 2) { f.Width = w; changed = true; }
        }
        if (changed) try { Db.SaveFieldDisplay(Def); } catch { /* widths are a nicety */ }
    }

    public override bool CanClose()
    {
        if (View == "Datasheet")
        {
            CommitEdits();
            if (Data != null && Data.Pending > 0)
            {
                int c = HawkDialog.Choose("Some records weren't saved", "They have problems (see the record with the red mark). Close anyway and lose those changes?", ["Keep editing", "Close anyway"], 0, 0, Ic.Warning);
                if (c != 1) return false;
            }
            SaveLayout();
            return true;
        }
        return base.CanClose();
    }

    // ===================== Design view =====================

    private void BuildDesign()
    {
        if (_draft == null || !IsDirty)
        {
            Def = IsNew ? null : Db.Table(ObjectName);
            _draft = Def?.Clone() ?? _draft ?? new TableDef();
            foreach (var f in _draft.Fields) f.OriginalName ??= Def != null && Def.Field(f.Name) != null ? f.Name : null;
        }
        _selected = Math.Clamp(_selected, 0, Math.Max(0, _draft.Fields.Count - 1));
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var list = new StackPanel();
        list.Children.Add(DesignHeader());
        list.Children.Add(Detach(_fieldRows));
        var add = Ui.LabeledButton("Add a field", Ic.Add, () => InsertField(_draft!.Fields.Count)).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(36, 8, 0, 16); });
        list.Children.Add(add);
        scroll.Content = list;
        grid.Children.Add(scroll.At(0, 0));
        var propsBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 14, 18, 16), Child = Detach(_props), MaxHeight = 330 };
        propsBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        propsBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        grid.Children.Add(propsBorder.At(0, 1));
        _host.Content = grid;
        BuildFieldRows();
        BuildProperties();
        Tools = ToolRow(
            Tool(Ic.Save, "Save", () => Save(), "Save the design (Ctrl+S)"),
            Sep(),
            Tool(Ic.Key, "Primary key", TogglePrimaryKey, "Make the selected field the primary key"),
            Tool(Ic.RowAdd, "Insert", () => InsertField(_selected), "Insert a field above the selected one"),
            Tool(Ic.RowDelete, "Delete", DeleteField, "Delete the selected field"),
            Tool(Ic.ArrowUp, "Up", () => MoveField(-1), "Move the field up", false),
            Tool(Ic.ArrowDown, "Down", () => MoveField(1), "Move the field down", false),
            Sep(),
            Tool(Ic.Lightning, "Indexes", ShowIndexes, "Which fields are indexed"),
            Tool(Ic.TableSettings, "Properties", TableProperties, "Table description"),
            Tool(Ic.Relationships, "Relationships", () => MainWindow.Instance?.GoTo("relationships"), "Open Relationships"));
        Status = $"Design View  ·  {(IsNew ? "new table" : ObjectName)}  ·  {_draft.Fields.Count} fields" + (IsDirty ? "  ·  not saved" : "");
    }

    private static readonly double[] DesignCols = [30, 220, 170];

    private Grid DesignGrid()
    {
        var g = new Grid();
        foreach (var w in DesignCols) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        return g;
    }

    private FrameworkElement DesignHeader()
    {
        var g = DesignGrid();
        string[] titles = ["", "Field Name", "Data Type", "Description (optional)"];
        for (int i = 0; i < titles.Length; i++) g.Children.Add(Ui.Text(titles[i], size: 12.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(i == 0 ? 0 : 10, 9, 8, 9)).At(i));
        var b = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, 1) };
        b.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        b.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        return b;
    }

    private void BuildFieldRows()
    {
        _fieldRows.Children.Clear();
        for (int i = 0; i < _draft!.Fields.Count; i++) _fieldRows.Children.Add(FieldRow(i));
    }

    private FrameworkElement FieldRow(int index)
    {
        var f = _draft!.Fields[index];
        bool selected = index == _selected;
        var g = DesignGrid();
        var key = new Border { Width = 30, Cursor = Cursors.Hand, ToolTip = f.PrimaryKey ? "Primary key" : "Select" };
        key.Child = f.PrimaryKey ? Ui.Icon(Ic.Key, 13, "Brush.Amber", true).Also(k => k.HorizontalAlignment = HorizontalAlignment.Center)
            : selected ? Ui.Icon(Ic.ChevronRight, 11, "Brush.Accent").Also(k => k.HorizontalAlignment = HorizontalAlignment.Center) : null;
        key.SetResourceReference(Border.BackgroundProperty, selected ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
        key.MouseLeftButtonDown += (_, _) => Select(index);
        g.Children.Add(key.At(0));
        var name = new TextBox { Text = f.Name, Margin = new Thickness(6, 3, 4, 3), MinHeight = 30 };
        System.Windows.Automation.AutomationProperties.SetName(name, "Field name");
        name.TextChanged += (_, _) => { f.Name = name.Text.Trim(); MarkDirty(); };
        name.GotKeyboardFocus += (_, _) => Select(index, rebuildRows: false);
        g.Children.Add(name.At(1));
        var type = new ComboBox { Margin = new Thickness(4, 3, 4, 3), MinHeight = 30 };
        foreach (var t in Enum.GetValues<FieldType>()) type.Items.Add(FieldDef.TypeName(t));
        type.SelectedIndex = (int)f.Type;
        type.SelectionChanged += (_, _) =>
        {
            var nt = (FieldType)type.SelectedIndex;
            if (nt == f.Type) return;
            f.Type = nt;
            f.Size = nt == FieldType.ShortText ? "255" : nt == FieldType.Number ? "Long Integer" : "";
            f.Format = nt == FieldType.DateTime ? "Short Date" : "";
            if (nt == FieldType.Lookup && f.LookupFrom.Length == 0 && Db.Tables.FirstOrDefault(t => t.Key != null && t.Name != _draft.Name) is { } first) f.LookupFrom = first.Name + "." + first.Key!.Name;
            MarkDirty();
            Select(index);
        };
        type.GotKeyboardFocus += (_, _) => Select(index, rebuildRows: false);
        g.Children.Add(type.At(2));
        var desc = new TextBox { Text = f.Description, Margin = new Thickness(4, 3, 8, 3), MinHeight = 30 };
        desc.TextChanged += (_, _) => { f.Description = desc.Text; MarkDirty(); };
        desc.GotKeyboardFocus += (_, _) => Select(index, rebuildRows: false);
        g.Children.Add(desc.At(3));
        var row = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, 1) };
        row.SetResourceReference(Border.BorderBrushProperty, "Brush.GridLine");
        row.SetResourceReference(Border.BackgroundProperty, selected ? "Brush.RowSelected" : "Brush.Surface");
        return row;
    }

    public void Select(int index, bool rebuildRows = true)
    {
        if (_draft == null) return;
        index = Math.Clamp(index, 0, Math.Max(0, _draft.Fields.Count - 1));
        bool changed = index != _selected;
        _selected = index;
        if (rebuildRows || changed)
        {
            // Repaint the selection marks without losing the text box being typed in.
            for (int i = 0; i < _fieldRows.Children.Count; i++)
                if (_fieldRows.Children[i] is Border b && b.Child is Grid g && g.Children[0] is Border key)
                {
                    bool sel = i == _selected;
                    b.SetResourceReference(Border.BackgroundProperty, sel ? "Brush.RowSelected" : "Brush.Surface");
                    key.SetResourceReference(Border.BackgroundProperty, sel ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
                    var f = _draft.Fields[i];
                    key.Child = f.PrimaryKey ? Ui.Icon(Ic.Key, 13, "Brush.Amber", true).Also(k => k.HorizontalAlignment = HorizontalAlignment.Center)
                        : sel ? Ui.Icon(Ic.ChevronRight, 11, "Brush.Accent").Also(k => k.HorizontalAlignment = HorizontalAlignment.Center) : null;
                }
            BuildProperties();
        }
    }

    public int SelectedField => _selected;
    public TableDef? Draft => _draft;

    private void BuildProperties()
    {
        if (_draft == null || _draft.Fields.Count == 0) { _props.Content = Ui.Text("Add a field to see its properties.", muted: true); return; }
        var f = _draft.Fields[_selected];
        var dock = new DockPanel();
        var help = new Border { Width = 300, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        help.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        var hs = new StackPanel();
        hs.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) }.Also(h =>
        {
            h.Children.Add(Ui.Icon(f.Glyph, 15, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
            h.Children.Add(Ui.Text(f.TypeText, size: 13.5, weight: FontWeights.SemiBold));
        }));
        hs.Children.Add(Ui.Wrap(TypeHelp(f.Type), muted: true, size: 12.5, lineHeight: 18));
        help.Child = hs;
        DockPanel.SetDock(help, Dock.Right);
        dock.Children.Add(help);

        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        int r = 0;
        void Row(string label, FrameworkElement editor, string? tip = null)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.Children.Add(Ui.Text(label, muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(0, 6, 8, 6); t.VerticalAlignment = VerticalAlignment.Center; if (tip != null) t.ToolTip = tip; }).At(0, r));
            editor.Margin = new Thickness(0, 3, 0, 3);
            if (tip != null) editor.ToolTip = tip;
            table.Children.Add(editor.At(1, r));
            r++;
        }
        TextBox Box(string value, Action<string> set)
        {
            var b = new TextBox { Text = value, MinHeight = 30 };
            b.TextChanged += (_, _) => { set(b.Text); MarkDirty(); };
            return b;
        }
        ComboBox Combo(IEnumerable<string> items, string value, Action<string> set, bool editable = false)
        {
            var c = new ComboBox { IsEditable = editable, MinHeight = 30 };
            foreach (var i in items) c.Items.Add(i);
            if (editable) c.Text = value; else c.SelectedItem = c.Items.Cast<string>().FirstOrDefault(i => string.Equals(i, value, StringComparison.OrdinalIgnoreCase));
            if (editable) c.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { set(c.Text); MarkDirty(); }));
            c.SelectionChanged += (_, _) => { if (c.SelectedItem is string s) { set(s); MarkDirty(); } };
            return c;
        }

        switch (f.Type)
        {
            case FieldType.ShortText: Row("Field Size", Box(f.Size.Length > 0 ? f.Size : "255", v => f.Size = v.Trim()), "Up to how many characters (1 to 255)."); break;
            case FieldType.Number: Row("Field Size", Combo(FieldDef.NumberSizes, f.SizeText, v => f.Size = v), "Whole numbers: Long Integer, Integer, Byte. Decimals: Double, Single, Decimal."); break;
        }
        string[] formats = f.Type switch
        {
            FieldType.Number or FieldType.AutoNumber => FieldDef.NumberFormats,
            FieldType.Currency => ["Currency", "Euro", "Fixed", "Standard", "General Number"],
            FieldType.DateTime => FieldDef.DateFormats,
            FieldType.YesNo => ["Yes/No", "True/False", "On/Off"],
            _ => [],
        };
        if (formats.Length > 0) Row("Format", Combo(formats, f.Format, v => f.Format = v, editable: true), "How values are shown. You can also type a pattern like 0.00 or mm/dd/yyyy.");
        Row("Caption", Box(f.Caption, v => f.Caption = v), "A friendlier name to show as the column heading and form label.");
        if (f.Type != FieldType.AutoNumber && f.Type != FieldType.Attachment)
        {
            Row("Default Value", Box(f.DefaultValue, v => f.DefaultValue = v), "Filled in for new records: a value, or =Date() or =Now().");
            Row("Validation Rule", Box(f.ValidationRule, v => f.ValidationRule = v), "A rule every value must meet, like >=0, Between 1 And 10, Like 'A*' or >=[OrderDate].");
            Row("Validation Text", Box(f.ValidationText, v => f.ValidationText = v), "The message shown when a value breaks the rule.");
            var req = new CheckBox { Content = "Yes", IsChecked = f.Required || f.PrimaryKey, IsEnabled = !f.PrimaryKey };
            req.Click += (_, _) => { f.Required = req.IsChecked == true; MarkDirty(); };
            Row("Required", req, "Every record must have a value here.");
        }
        if (!f.PrimaryKey && f.Type is not (FieldType.LongText or FieldType.Attachment))
        {
            string[] idx = ["No", "Yes (Duplicates OK)", "Yes (No Duplicates)"];
            Row("Indexed", Combo(idx, f.IndexedText, v => { f.Indexed = v != "No"; f.Unique = v == "Yes (No Duplicates)"; }), "An index makes searching, sorting and joining on this field faster. No Duplicates also stops two records having the same value.");
        }
        if (f.Type == FieldType.ShortText) Row("Value List", Box(f.ValueList, v => f.ValueList = v), "Choices separated by semicolons (Pickup;Ground;Priority). The datasheet and forms show a drop-down.");
        if (f.Type == FieldType.Lookup)
        {
            var tables = Db.Tables.Where(t => t.Name != _draft.Name).Select(t => t.Name).ToList();
            var fieldsCombo = new ComboBox { MinHeight = 30 };
            var showCombo = new ComboBox { MinHeight = 30 };
            void FillFields()
            {
                fieldsCombo.Items.Clear();
                showCombo.Items.Clear();
                showCombo.Items.Add("(first text field)");
                if (Db.Table(f.LookupTable) is { } lt)
                    foreach (var x in lt.Fields) { fieldsCombo.Items.Add(x.Name); showCombo.Items.Add(x.Name); }
                fieldsCombo.SelectedItem = f.LookupField.Length > 0 ? f.LookupField : Db.Table(f.LookupTable)?.Key?.Name;
                showCombo.SelectedItem = f.LookupDisplay.Length > 0 ? f.LookupDisplay : "(first text field)";
            }
            var tableCombo = Combo(tables, f.LookupTable, v => { f.LookupFrom = v + "." + (Db.Table(v)?.Key?.Name ?? ""); FillFields(); });
            fieldsCombo.SelectionChanged += (_, _) => { if (fieldsCombo.SelectedItem is string s && f.LookupFrom != f.LookupTable + "." + s) { f.LookupFrom = f.LookupTable + "." + s; MarkDirty(); } };
            showCombo.SelectionChanged += (_, _) => { if (showCombo.SelectedItem is string s && f.LookupDisplay != (s == "(first text field)" ? "" : s)) { f.LookupDisplay = s == "(first text field)" ? "" : s; MarkDirty(); } };
            FillFields();
            Row("Get values from", tableCombo, "The table the choices come from.");
            Row("Bound field", fieldsCombo, "The field whose value is stored (usually its primary key).");
            Row("Show", showCombo, "What's shown in the drop-down.");
        }
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Ui.Text("FIELD PROPERTIES", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 12, 0)));
        head.Children.Add(Ui.Chip(f.Name.Length > 0 ? f.Name : "(no name)", f.Glyph));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = table, MaxHeight = 270 });
        _props.Content = dock;
    }

    public static string TypeHelp(FieldType type) => type switch
    {
        FieldType.AutoNumber => "A unique number DataHawk adds for each new record. It can't be changed, which makes it a good primary key.",
        FieldType.ShortText => "Letters and numbers up to 255 characters: names, codes, phone numbers. Set Field Size to limit the length.",
        FieldType.LongText => "Long notes and descriptions, as long as you like.",
        FieldType.Number => "Numbers you might calculate with. Field Size picks whole numbers (Long Integer) or decimals (Double).",
        FieldType.Currency => "Money, stored exactly to 4 decimal places so totals never round wrong.",
        FieldType.DateTime => "Dates and times, shown in the format you pick (Short Date, General Date…).",
        FieldType.YesNo => "A check box for things that are either true or false.",
        FieldType.Hyperlink => "A web address, email address or file path that opens from the datasheet.",
        FieldType.Attachment => "Pictures, documents and other files stored with the record, like email attachments.",
        _ => "A value picked from another table. This links the tables together (see Relationships).",
    };

    public void InsertField(int index)
    {
        if (_draft == null) return;
        int n = 1;
        while (_draft.Fields.Any(f => f.Name.Equals("Field" + n, StringComparison.OrdinalIgnoreCase))) n++;
        index = Math.Clamp(index, 0, _draft.Fields.Count);
        _draft.Fields.Insert(index, new FieldDef { Name = "Field" + n, Type = FieldType.ShortText, Size = "255" });
        _selected = index;
        MarkDirty();
        BuildDesign();
    }

    public void DeleteField()
    {
        if (_draft == null || _draft.Fields.Count == 0) return;
        var f = _draft.Fields[_selected];
        if (f.OriginalName != null && Def != null && Def.RowCount > 0 && !SelfTest.IsRunning &&
            !HawkDialog.Confirm($"Delete the field {f.Name}?", $"Its values in all {Def.RowCount:#,##0} records are deleted when you save.", "Delete", glyph: Ic.Delete, danger: true)) return;
        _draft.Fields.RemoveAt(_selected);
        _selected = Math.Max(0, _selected - 1);
        MarkDirty();
        BuildDesign();
    }

    public void MoveField(int delta)
    {
        if (_draft == null) return;
        int to = _selected + delta;
        if (to < 0 || to >= _draft.Fields.Count) return;
        (_draft.Fields[_selected], _draft.Fields[to]) = (_draft.Fields[to], _draft.Fields[_selected]);
        _selected = to;
        MarkDirty();
        BuildDesign();
    }

    public void TogglePrimaryKey()
    {
        if (_draft == null || _draft.Fields.Count == 0) return;
        var f = _draft.Fields[_selected];
        bool on = !f.PrimaryKey;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) f.PrimaryKey = on; // Ctrl adds to a key with several fields
        else foreach (var x in _draft.Fields) x.PrimaryKey = x == f && on;
        MarkDirty();
        BuildDesign();
    }

    private void ShowIndexes()
    {
        if (_draft == null) return;
        var sp = new StackPanel();
        foreach (var f in _draft.Fields.Where(f => f.PrimaryKey || f.Indexed || f.Unique))
            sp.Children.Add(Ui.Text($"{(f.PrimaryKey ? "Primary key" : f.Unique ? "Unique" : "Index")}:  {f.Name}", size: 13).Also(t => t.Margin = new Thickness(0, 2, 0, 2)));
        if (sp.Children.Count == 0) sp.Children.Add(Ui.Text("No indexes yet. Set Indexed in a field's properties.", muted: true));
        HawkDialog.Form("Indexes", "Indexes make searching, sorting and joining faster.", sp, "OK", Ic.Lightning);
    }

    private void TableProperties()
    {
        if (_draft == null) return;
        var box = new TextBox { Text = _draft.Description, MinWidth = 360, MinHeight = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        if (!HawkDialog.Form("Table properties", null, HawkDialog.Field("Description", box), "OK", Ic.TableSettings)) return;
        _draft.Description = box.Text.Trim();
        MarkDirty();
    }

    public override bool Save()
    {
        if (View == "Datasheet")
        {
            CommitEdits();
            SaveLayout();
            return true;
        }
        if (_draft == null) return false;
        string? name = IsNew ? AskName(Db.UniqueName("Table1", ObjectKind.Table)) : _draft.Name;
        if (name == null) return false;
        _draft.Name = name;
        foreach (var f in _draft.Fields)
            if (Db.DesignProblem(_draft, IsNew ? null : ObjectName) is null && TableData.RuleProblem(Db, _draft, f) is { } rp) { HawkDialog.Error("Check the validation rule", rp); return false; }
        try
        {
            if (IsNew)
            {
                Db.CreateTable(_draft);
                ObjectName = name;
            }
            else
            {
                var before = Db.Table(ObjectName) ?? throw new DbUserException($"{ObjectName} isn't in the database anymore.");
                if (!Db.ApplyDesign(before, _draft, msg => SelfTest.IsRunning || HawkDialog.Confirm("Some data will be lost", msg, "Continue", glyph: Ic.Warning, danger: true))) return false;
                ObjectName = _draft.Name;
            }
        }
        catch (DbUserException ex)
        {
            HawkDialog.Error("The table couldn't be saved", ex.Message);
            return false;
        }
        Def = Db.Table(ObjectName);
        _draft = Def!.Clone();
        foreach (var f in _draft.Fields) f.OriginalName = f.Name;
        IsDirty = false;
        if (View == "Design") BuildDesign();
        RaiseChanged();
        Db.RaiseChanged();
        Toaster.Show($"{ObjectName} saved.");
        return true;
    }

    public override void Renamed(string newName)
    {
        base.Renamed(newName);
        if (_draft != null && !IsDirty) _draft.Name = newName;
    }

    public override void Print()
    {
        if (Def == null) return;
        CommitEdits();
        var def = Reports.AutoReport(Db, Def.Name);
        def.Columns = Def.Fields.Where(f => f.Type != FieldType.Attachment).Take(8).Select(f => new ReportColumn { Field = f.Name, Width = f.Type == FieldType.LongText ? 2 : 1 }).ToList();
        var data = Data != null ? Data.View.ToTable() : Queries.SourceData(Db, Def.Name);
        if (data == null) return;
        Reports.Print(Reports.Layout(Db, def, data, Def.Name), Def.Name);
    }
}
