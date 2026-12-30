using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Services.Scripting;

namespace DataHawk.Views.Editors;

/// <summary>
/// A form in Form view (one record at a time, with text boxes, drop-downs, check boxes, buttons that run macros or
/// code, subforms and the record navigator; or a tabular, datasheet or split layout), Layout view (move, resize, add
/// and set up controls) or Datasheet view.
/// </summary>
public sealed class FormEditor : DocumentEditor
{
    public FormDef Def { get; private set; }
    public TableData? Data { get; private set; }
    public DataTable? ReadOnlyData { get; private set; }
    public string Where { get; private set; }
    private readonly ContentControl _host = new() { Focusable = false };
    private Canvas? _canvas;
    private DataGrid? _grid;
    private TextBlock? _recordText;
    private int _index;
    private readonly List<(FormControl Control, FrameworkElement Element)> _live = [];
    private readonly List<(FormControl Control, DataGrid Grid, TableData? Data)> _subforms = [];

    // Layout view
    private FormControl? _selected;
    private readonly ContentControl _props = new() { Focusable = false };

    public override string[] Views => ["Form", "Layout", "Datasheet"];

    public FormEditor(DhDatabase db, string? name, string view = "Form", string where = "", FormDef? start = null) : base(db, ObjectKind.Form, name ?? "")
    {
        Where = where;
        if (name != null)
        {
            var o = db.Object(ObjectKind.Form, name) ?? throw new DbUserException($"There's no form called {name}.");
            Def = Forms.Def(o);
        }
        else
        {
            Def = start ?? new FormDef { Title = "New form" };
            IsDirty = true;
        }
        Content = _host;
        SetView(view is "Layout" or "Design" ? "Layout" : view == "Datasheet" ? "Datasheet" : "Form");
        if (View == "Form" && Def.OnOpen.Trim().Length > 0)
            Dispatcher.BeginInvoke(() => Guard(() => MainWindow.Instance?.RunCommand(Def.OnOpen, this)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public override void SetView(string view)
    {
        if (View == "Form" || View == "Datasheet") CommitEdits();
        View = view;
        _live.Clear();
        _subforms.Clear();
        _canvas = null;
        _grid = null;
        if (view == "Layout") BuildLayout();
        else { LoadData(); if (view == "Datasheet") BuildDatasheet(); else BuildForm(); }
        RaiseChanged();
    }

    // ===================== Data =====================

    public TableDef? SourceTable => Db.Table(Def.RecordSource);
    public bool CanEdit => Data != null && Def.AllowEdits && !(SourceTable?.IsLinked == true && SourceTable.Schema == "main");
    public DataView? RecordView => Data?.View ?? ReadOnlyData?.DefaultView;
    public int RecordCount => RecordView?.Count ?? 0;

    public DataRowView? Current => RecordView is { } v && _index >= 0 && _index < v.Count ? v[_index] : null;

    private void LoadData()
    {
        Data = null;
        ReadOnlyData = null;
        if (Def.RecordSource.Trim().Length == 0) return;
        try
        {
            if (SourceTable is { } t)
            {
                string? where = Where.Trim().Length > 0 ? Queries.Prepare(Where, Db, QueryEditor.Ask)?.Sql : null;
                Data = TableData.Load(Db, t, where);
                Data.SaveFailed += (_, message) => HawkDialog.Error("This record wasn't saved", message);
                Data.SaveSucceeded += _ => UpdateNavigator();
            }
            else
            {
                var data = Queries.SourceData(Db, Def.RecordSource, QueryEditor.Ask);
                ReadOnlyData = data ?? new DataTable();
                if (Where.Trim().Length > 0 && data != null)
                    try { ReadOnlyData.DefaultView.RowFilter = Where.Replace("\"", "'"); } catch (Exception ex) when (ex is EvaluateException or SyntaxErrorException) { }
            }
        }
        catch (Exception ex) when (ex is DbUserException or Microsoft.Data.Sqlite.SqliteException)
        {
            HawkDialog.Error("The form's records couldn't be loaded", ex.Message);
        }
        _index = Math.Clamp(_index, 0, Math.Max(0, RecordCount - 1));
    }

    private FieldDef? FieldFor(string name) => SourceTable?.Field(name);

    // ===================== Form view =====================

    private void BuildForm()
    {
        var dock = new DockPanel();
        dock.Children.Add(Navigator().Also(n => DockPanel.SetDock(n, Dock.Bottom)));
        string layout = Def.Layout;
        if (layout == "Tabular")
        {
            dock.Children.Add(Header());
            dock.Children.Add(MakeGrid());
        }
        else if (layout == "Split")
        {
            var split = new Grid();
            split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.2, GridUnitType.Star) });
            split.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            split.Children.Add(FormSurface().At(0, 0));
            split.Children.Add(new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Style = Ui.S("GridGripper") }.At(0, 1));
            split.Children.Add(MakeGrid().At(0, 2));
            dock.Children.Add(split);
        }
        else if (layout == "Datasheet") dock.Children.Add(MakeGrid());
        else dock.Children.Add(FormSurface());
        _host.Content = dock;
        Tools = ToolRow(
            Tool(Ic.RowAdd, "New", NewRecord, "New record"),
            Tool(Ic.RowDelete, "Delete", DeleteRecord, "Delete this record"),
            Tool(Ic.Save, "Save record", SaveRecord, "Save this record now (Shift+Enter)"),
            Tool(Ic.Refresh, "Refresh", Requery, "Read the records again (F5)"),
            Sep(),
            Tool(Ic.Search, "Find", Find, "Find a record (Ctrl+F)"),
            Tool(Ic.Filter, "Filter", FilterBySelection, "Show only records with the value in the focused box"),
            Tool(Ic.FilterOff, "Clear filter", ClearFilter, "Show all records", false),
            Sep(),
            Tool(Ic.Layout, "Layout", () => SetView("Layout"), "Change how the form looks"),
            Tool(Ic.Print, "Print", Print, "Print this record"));
        Show(_index);
        PreviewKeyDown -= Form_KeyDown;
        PreviewKeyDown += Form_KeyDown;
    }

    private void Form_KeyDown(object sender, KeyEventArgs e)
    {
        if (View != "Form") return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.PageDown && _canvas != null) { Show(_index + 1); e.Handled = true; }
        else if (e.Key == Key.PageUp && _canvas != null) { Show(_index - 1); e.Handled = true; }
        else if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { SaveRecord(); e.Handled = true; }
        else if (ctrl && e.Key == Key.F) { Guard(Find); e.Handled = true; }
        else if (e.Key == Key.F5) { Requery(); e.Handled = true; }
        else if (e.Key == Key.Escape && Current is { } drv && drv.IsEdit) { drv.CancelEdit(); Show(_index); e.Handled = true; }
    }

    private FrameworkElement Header()
    {
        var b = new Border { Padding = new Thickness(22, 14, 22, 12) };
        b.Child = Ui.Text(Def.Title.Length > 0 ? Def.Title : Caption, size: 20, weight: FontWeights.SemiBold).Also(t => t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"));
        DockPanel.SetDock(b, Dock.Top);
        return b;
    }

    private DataGrid MakeGrid()
    {
        DataGrid grid;
        if (Data != null && SourceTable is { } t)
        {
            grid = new DataGrid
            {
                AutoGenerateColumns = false,
                ItemsSource = Data.View,
                CanUserAddRows = Def.AllowAdditions && CanEdit,
                CanUserDeleteRows = false,
                IsReadOnly = !CanEdit,
                SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
                FontSize = App.Settings.DatasheetFontSize,
            };
            var fields = Def.Controls.Where(c => c.Field.Length > 0 && c.Kind != "Subform").Select(c => t.Field(c.Field)).OfType<FieldDef>().Distinct().ToList();
            if (fields.Count == 0) fields = t.Fields;
            foreach (var f in fields) grid.Columns.Add(TableEditor.MakeColumn(Db, t, f, Data.View, null));
        }
        else grid = ResultGrid.Make(ReadOnlyData ?? new DataTable());
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedItem is DataRowView drv && RecordView != null)
            {
                int i = RecordView.Cast<DataRowView>().ToList().IndexOf(drv);
                if (i >= 0 && i != _index) { _index = i; if (_canvas != null) Bind(); UpdateNavigator(); }
            }
        };
        grid.CurrentCellChanged += (_, _) =>
        {
            if (grid.CurrentItem is DataRowView drv && RecordView != null)
            {
                int i = RecordView.Cast<DataRowView>().ToList().IndexOf(drv);
                if (i >= 0 && i != _index) { _index = i; if (_canvas != null) Bind(); UpdateNavigator(); }
            }
        };
        _grid = grid;
        return grid;
    }

    private FrameworkElement FormSurface()
    {
        _canvas = new Canvas { Width = Math.Max(Def.Width, Def.Controls.Select(c => c.X + c.W).DefaultIfEmpty(0).Max() + 24), Height = Math.Max(Def.Height, Def.Controls.Select(c => c.Y + c.H).DefaultIfEmpty(0).Max() + 24) };
        foreach (var c in Def.Controls.OrderBy(c => c.Kind == "Line" ? 0 : 1)) AddLive(c);
        var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(0), Margin = new Thickness(22, 18, 22, 18), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var inner = new StackPanel();
        var title = new Border { Padding = new Thickness(22, 16, 22, 14), CornerRadius = new CornerRadius(14, 14, 0, 0) };
        if (Def.Color.Length > 0) try { title.Background = Ui.Hex(Def.Color); } catch { title.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft"); }
        else title.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        title.Child = Ui.Text(Def.Title.Length > 0 ? Def.Title : Caption, size: 19, weight: FontWeights.SemiBold, brushKey: Def.Color.Length > 0 ? null : "Brush.Text").Also(t =>
        {
            t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            if (Def.Color.Length > 0) t.Foreground = Brushes.White;
        });
        inner.Children.Add(title);
        inner.Children.Add(new Border { Padding = new Thickness(12, 10, 12, 12), Child = _canvas });
        card.Child = inner;
        if (Def.RecordSource.Length == 0)
            inner.Children.Add(Ui.Text("This form isn't connected to a table or query. Set its Record Source in Layout view.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(22, 0, 22, 14)));
        return new ScrollViewer { Content = card, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private void AddLive(FormControl c)
    {
        FrameworkElement el;
        var f = FieldFor(c.Field);
        bool editable = CanEdit && !c.Locked && f?.Type != FieldType.AutoNumber;
        switch (c.Kind)
        {
            case "Label":
                el = new TextBlock { Text = c.Caption, FontSize = c.FontSize, FontWeight = c.Bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Padding = new Thickness(0, 6, 0, 0) };
                el.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
                break;
            case "Line":
                el = new Rectangle { Height = Math.Max(1, c.H) };
                el.SetResourceReference(Shape.FillProperty, "Brush.Border");
                break;
            case "Button":
            {
                var b = new Button { Content = c.Caption.Length > 0 ? c.Caption : c.Name, Style = Ui.S(c.Bold ? "PrimaryButton" : "GhostButton"), FontSize = c.FontSize };
                var control = c;
                b.Click += (_, _) => Guard(() => ClickButton(control));
                el = b;
                break;
            }
            case "CheckBox":
                el = new CheckBox { Content = c.Caption, IsEnabled = editable, VerticalAlignment = VerticalAlignment.Center, FontSize = c.FontSize };
                break;
            case "ComboBox":
            {
                var items = f != null ? TableData.LookupItems(Db, f) : [];
                el = new ComboBox { ItemsSource = items, SelectedValuePath = "Key", DisplayMemberPath = "Text", IsEnabled = editable, FontSize = c.FontSize, IsEditable = false };
                break;
            }
            case "Subform":
                el = Subform(c);
                break;
            default:
            {
                bool multi = f?.Type == FieldType.LongText || c.H > 44;
                var tb = new TextBox
                {
                    IsReadOnly = !editable,
                    FontSize = c.FontSize,
                    FontWeight = c.Bold ? FontWeights.SemiBold : FontWeights.Normal,
                    AcceptsReturn = multi,
                    TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center,
                    TextAlignment = f?.RightAligned == true ? TextAlignment.Right : TextAlignment.Left,
                };
                if (!editable) tb.SetResourceReference(BackgroundProperty, "Brush.SurfaceAlt");
                if (f?.Type == FieldType.Attachment) { tb.IsReadOnly = true; tb.Cursor = Cursors.Hand; tb.ToolTip = "Double-click to add or open files"; tb.MouseDoubleClick += (_, _) => Guard(() => { if (Current is { } d && Data != null) { SaveRecord(); AttachmentsDialog.Show(Data, d.Row, c.Field); Bind(); } }); }
                el = tb;
                break;
            }
        }
        el.Width = Math.Max(4, c.W);
        if (c.Kind != "Line") el.Height = Math.Max(4, c.H);
        el.ToolTip ??= f != null && f.Description.Length > 0 ? f.Description : null;
        Canvas.SetLeft(el, c.X);
        Canvas.SetTop(el, c.Y);
        _canvas!.Children.Add(el);
        _live.Add((c, el));
    }

    private FrameworkElement Subform(FormControl c)
    {
        var border = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), ClipToBounds = true };
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();
        dock.Children.Add(Ui.Text(c.Caption.Length > 0 ? c.Caption : c.SubformSource, size: 12.5, weight: FontWeights.SemiBold).Also(t => { t.Margin = new Thickness(10, 6, 10, 6); DockPanel.SetDock(t, Dock.Top); }));
        var grid = new DataGrid { AutoGenerateColumns = false, FontSize = Math.Max(11, App.Settings.DatasheetFontSize - 1), SelectionUnit = DataGridSelectionUnit.CellOrRowHeader, BorderThickness = new Thickness(0, 1, 0, 0) };
        dock.Children.Add(grid);
        border.Child = dock;
        _subforms.Add((c, grid, null));
        return border;
    }

    private void BindSubforms()
    {
        for (int i = 0; i < _subforms.Count; i++)
        {
            var (c, grid, _) = _subforms[i];
            object? master = Current != null && c.LinkMasterField.Length > 0 && Current.Row.Table.Columns.Contains(c.LinkMasterField) ? Current[c.LinkMasterField] : null;
            string source = c.SubformSource;
            // A subform can name a form (use its record source) or a table or query.
            if (Db.Object(ObjectKind.Form, source) is { } fo) source = Forms.Def(fo).RecordSource;
            grid.Columns.Clear();
            if (Db.Table(source) is { } t)
            {
                string? where = null;
                var ps = new List<KeyValuePair<string, object?>>();
                if (c.LinkChildField.Length > 0)
                {
                    where = $"{Sql.Q(c.LinkChildField)} = @master";
                    ps.Add(new("@master", master is null or DBNull ? null : Values.ToDb(master)));
                }
                var data = TableData.Load(Db, t, where, ps);
                if (c.LinkChildField.Length > 0 && master is not (null or DBNull))
                {
                    var linkValue = master;
                    data.Table.TableNewRow += (_, e) => { try { e.Row[c.LinkChildField] = linkValue; } catch { } };
                }
                data.SaveFailed += (_, m) => HawkDialog.Error("This record wasn't saved", m);
                data.SaveSucceeded += _ => Db.RaiseChanged();
                grid.ItemsSource = data.View;
                grid.CanUserAddRows = CanEdit && master is not (null or DBNull);
                grid.IsReadOnly = !CanEdit;
                foreach (var f in t.Fields.Where(f => !f.Name.Equals(c.LinkChildField, StringComparison.OrdinalIgnoreCase) && f.Type != FieldType.AutoNumber))
                    grid.Columns.Add(TableEditor.MakeColumn(Db, t, f, data.View, null));
                _subforms[i] = (c, grid, data);
            }
            else
            {
                var dt = Queries.SourceData(Db, source, QueryEditor.Ask) ?? new DataTable();
                if (c.LinkChildField.Length > 0 && dt.Columns.Contains(c.LinkChildField))
                    dt.DefaultView.RowFilter = master is null or DBNull ? "1 = 0" : $"[{c.LinkChildField}] = {(master is string s ? "'" + s.Replace("'", "''") + "'" : Convert.ToString(master, CultureInfo.InvariantCulture))}";
                var g = ResultGrid.Make(dt);
                grid.IsReadOnly = true;
                grid.ItemsSource = dt.DefaultView;
                foreach (var col in g.Columns.ToList()) { g.Columns.Remove(col); grid.Columns.Add(col); }
                _subforms[i] = (c, grid, null);
            }
        }
    }

    private void Bind()
    {
        var drv = Current;
        var view = RecordView;
        foreach (var (c, el) in _live)
        {
            if (c.Field.Length == 0 || view == null) continue;
            if (drv == null || !drv.Row.Table.Columns.Contains(c.Field))
            {
                el.DataContext = null;
                if (el is TextBox tb0) { BindingOperations.ClearBinding(tb0, TextBox.TextProperty); tb0.Text = ""; }
                continue;
            }
            el.DataContext = drv;
            var f = FieldFor(c.Field);
            var path = TableEditor.PathFor(view, c.Field);
            switch (el)
            {
                case TextBox tb:
                    if (f != null && f.Type != FieldType.Attachment && tb.IsReadOnly == false)
                        tb.SetBinding(TextBox.TextProperty, new Binding { Path = path, Converter = new EditConverter(f, Db.ClrType(f)), Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnExceptions = true });
                    else if (f != null)
                        tb.SetBinding(TextBox.TextProperty, new Binding { Path = path, Converter = new ShowConverter(f), Mode = BindingMode.OneWay });
                    else tb.SetBinding(TextBox.TextProperty, new Binding { Path = path, Converter = ResultConverter.Instance, Mode = BindingMode.OneWay });
                    break;
                case ComboBox cb:
                    cb.SetBinding(Selector.SelectedValueProperty, new Binding { Path = path, Converter = NullConverter.Instance, Mode = CanEdit ? BindingMode.TwoWay : BindingMode.OneWay });
                    break;
                case CheckBox ch:
                    ch.SetBinding(ToggleButton.IsCheckedProperty, new Binding { Path = path, Converter = BoolConverter.Instance, Mode = CanEdit ? BindingMode.TwoWay : BindingMode.OneWay });
                    break;
            }
            Highlight(c, el);
        }
        BindSubforms();
    }

    private void Highlight(FormControl c, FrameworkElement el)
    {
        if (c.HighlightWhen.Trim().Length == 0 || el is not Control ctl) return;
        bool on = Matches(c.HighlightWhen);
        if (on)
        {
            try { ctl.Foreground = Ui.Hex(c.HighlightColor.Length > 0 ? c.HighlightColor : "#C2410C"); } catch { }
            ctl.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            ctl.SetResourceReference(ForegroundProperty, "Brush.Text");
            ctl.FontWeight = c.Bold ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    /// <summary>Whether the current record meets a condition like [Stock] &lt; 5.</summary>
    public bool Matches(string condition)
    {
        if (Current is not { } drv) return false;
        try
        {
            var table = drv.Row.Table;
            var copy = table.Clone();
            copy.ImportRow(drv.Row);
            string c = condition.Trim().TrimStart('=').Replace("\"", "'");
            return copy.Select(c).Length > 0;
        }
        catch (Exception ex) when (ex is EvaluateException or SyntaxErrorException or InvalidCastException or ArgumentException) { return false; }
    }

    private void ClickButton(FormControl c)
    {
        string action = c.OnClick.Trim();
        if (action.Length == 0) { Toaster.Show("This button doesn't do anything yet. Set its On Click in Layout view."); return; }
        SaveRecord();
        MainWindow.Instance?.RunCommand(action, this);
    }

    // ----- Navigation -----

    private FrameworkElement Navigator()
    {
        var bar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Ui.Text("Record:", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(0, 0, 8, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
        sp.Children.Add(Ui.IconAction(Ic.First, "First record", () => Show(0), 12));
        sp.Children.Add(Ui.IconAction(Ic.ChevronLeft, "Previous record (Page Up)", () => Show(_index - 1), 12));
        _recordText = Ui.Text("", size: 12.5).Also(t => { t.MinWidth = 90; t.TextAlignment = TextAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; });
        sp.Children.Add(_recordText);
        sp.Children.Add(Ui.IconAction(Ic.ChevronRight, "Next record (Page Down)", () => Show(_index + 1), 12));
        sp.Children.Add(Ui.IconAction(Ic.Last, "Last record", () => Show(RecordCount - 1), 12));
        sp.Children.Add(Ui.IconAction(Ic.Add, "New record", NewRecord, 12));
        if (Where.Length > 0 || RecordView?.RowFilter.Length > 0)
            sp.Children.Add(Ui.Chip("Filtered", Ic.Filter).Also(c => { c.Margin = new Thickness(12, 0, 0, 0); c.Cursor = Cursors.Hand; c.MouseLeftButtonUp += (_, _) => ClearFilter(); }));
        bar.Child = sp;
        return bar;
    }

    /// <summary>Shows a record (0-based). Saves the one being left.</summary>
    public void Show(int index)
    {
        CommitCurrent();
        int n = RecordCount;
        _index = n == 0 ? 0 : Math.Clamp(index, 0, n - 1);
        if (_canvas != null) Bind();
        if (_grid != null && Current is { } drv && !ReferenceEquals(_grid.SelectedItem, drv))
        {
            _grid.SelectedItem = drv;
            _grid.ScrollIntoView(drv);
        }
        UpdateNavigator();
    }

    private void CommitCurrent()
    {
        if (_canvas != null && Keyboard.FocusedElement is TextBox tb && _canvas.IsAncestorOf(tb))
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (Current is { IsEdit: true } drv) { try { drv.EndEdit(); } catch (Exception ex) when (ex is DataException or InvalidOperationException) { HawkDialog.Error("This record wasn't saved", ex.Message); } }
        _grid?.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private void UpdateNavigator()
    {
        if (_recordText == null) return;
        int n = RecordCount;
        bool isNew = Current is { IsNew: true };
        _recordText.Text = n == 0 ? "0 of 0" : isNew ? $"(New) of {n - 1}" : $"{_index + 1} of {n}";
        Status = $"Form View  ·  {Caption}  ·  {Def.RecordSource}" + (Data == null && ReadOnlyData != null ? "  ·  read-only (a query)" : "") + (Data?.Pending > 0 ? $"  ·  {Data.Pending} not saved" : "");
    }

    public int CurrentIndex => _index;

    public void NewRecord()
    {
        if (Data == null || !Def.AllowAdditions || !CanEdit) { HawkDialog.Info("Can't add records here", Data == null ? "This form shows query results, which can't be added to. Base the form on a table to add records." : "This form doesn't allow new records."); return; }
        CommitCurrent();
        var drv = Data.View.AddNew();
        _index = Data.View.Cast<DataRowView>().ToList().IndexOf(drv);
        if (_index < 0) _index = Data.View.Count - 1;
        if (_canvas != null) Bind();
        UpdateNavigator();
        Dispatcher.BeginInvoke(() =>
        {
            var first = _live.Select(l => l.Element).OfType<TextBox>().FirstOrDefault(t => !t.IsReadOnly);
            first?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Sets a field of the current record (macros' SetField, Me!Field = value).</summary>
    public void SetField(string field, object? value)
    {
        if (Current is not { } drv || Data == null) throw new DbUserException("There's no record to change.");
        if (!drv.Row.Table.Columns.Contains(field)) throw new DbUserException($"The form has no field called {field}.");
        var f = FieldFor(field);
        object? v = value;
        if (f != null && value is string s && Values.TryParse(Db.ClrType(f), s, out var parsed)) v = parsed;
        if (f != null && Values.IsNumber(value ?? "")) v = Convert.ChangeType(value, Db.ClrType(f), CultureInfo.InvariantCulture);
        drv[field] = v ?? DBNull.Value;
        Bind();
    }

    public object? GetField(string field)
    {
        if (Current is not { } drv) return DBNull.Value;
        if (!drv.Row.Table.Columns.Contains(field)) throw new DbUserException($"The form has no field called {field}.");
        return drv[field];
    }

    public void SaveRecord()
    {
        CommitCurrent();
        if (Data == null) return;
        if (Current is { } drv && drv.Row.RowState is DataRowState.Added or DataRowState.Modified)
        {
            var error = Data.Save(drv.Row);
            if (error != null) HawkDialog.Error("This record wasn't saved", error);
        }
        UpdateNavigator();
    }

    public void DeleteRecord()
    {
        if (Data == null || !Def.AllowDeletions || !CanEdit || Current is not { } drv) return;
        if (drv.IsNew) { drv.CancelEdit(); Show(_index); return; }
        if (App.Settings.ConfirmDeletes && !SelfTest.IsRunning && !HawkDialog.Confirm("Delete this record?", "Once it's deleted, you can't undo it.", "Delete", glyph: Ic.Delete, danger: true)) return;
        var problem = Data.Delete([drv.Row]);
        if (problem != null) HawkDialog.Error("Couldn't delete", problem);
        Db.RaiseChanged();
        Show(_index);
    }

    public override void CommitEdits()
    {
        if (View is "Form" or "Datasheet") { CommitCurrent(); Data?.SaveAll(); }
    }

    public override void Requery()
    {
        if (View == "Layout") return;
        CommitEdits();
        SetView(View);
    }

    private void Find()
    {
        if (RecordView == null) return;
        string? text = HawkDialog.Input("Find", "Finds the next record with this text in any field.", "", "Find next", label: "Find what", glyph: Ic.Search);
        if (string.IsNullOrWhiteSpace(text)) return;
        var rows = RecordView.Cast<DataRowView>().ToList();
        for (int k = 1; k <= rows.Count; k++)
        {
            int i = (_index + k) % rows.Count;
            foreach (DataColumn col in rows[i].Row.Table.Columns)
                if (col.ColumnName != TableData.RowId && Convert.ToString(rows[i][col.ColumnName], CultureInfo.CurrentCulture)?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true)
                {
                    Show(i);
                    return;
                }
        }
        Toaster.Show($"“{text}” wasn't found.");
    }

    private void FilterBySelection()
    {
        if (RecordView == null || Current == null) return;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        var c = _live.FirstOrDefault(l => ReferenceEquals(l.Element, focused) || focused != null && l.Element.IsAncestorOf(focused)).Control;
        if (c == null || c.Field.Length == 0) { Toaster.Show("Click in a box with the value to filter by first."); return; }
        var v = Current[c.Field];
        CommitCurrent();
        RecordView.RowFilter = v is DBNull ? $"[{c.Field}] IS NULL" : $"[{c.Field}] = {(v is string s ? "'" + s.Replace("'", "''") + "'" : v is DateTime d ? "#" + d.ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture) + "#" : v is bool b ? (b ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture))}";
        _index = 0;
        BuildForm();
    }

    private void ClearFilter()
    {
        if (RecordView != null) RecordView.RowFilter = "";
        if (Where.Length > 0) { Where = ""; LoadData(); }
        _index = 0;
        BuildForm();
    }

    /// <summary>Moves to the first record matching a filter (DoCmd.GoToRecord / FindRecord style).</summary>
    public void GoToRecord(string where)
    {
        if (RecordView == null) return;
        var table = RecordView.ToTable();
        var hits = table.Select(where.Replace("\"", "'"));
        if (hits.Length == 0) return;
        var rows = RecordView.Cast<DataRowView>().ToList();
        int i = rows.FindIndex(r => r.Row.Table.Columns.Contains(TableData.RowId) ? Equals(r[TableData.RowId], hits[0][TableData.RowId]) : r.Row.ItemArray.SequenceEqual(hits[0].ItemArray));
        if (i >= 0) Show(i);
    }

    public override void Print()
    {
        CommitEdits();
        if (Current == null) return;
        var def = new ReportDef { Kind = "Columnar", Title = Def.Title.Length > 0 ? Def.Title : Caption, ShowDate = true, Columns = Def.Controls.Where(c => c.Field.Length > 0 && c.Kind is "TextBox" or "ComboBox" or "CheckBox").Select(c => new ReportColumn { Field = c.Field, Caption = CaptionFor(c) }).ToList() };
        var one = Current.Row.Table.Clone();
        one.ImportRow(Current.Row);
        Reports.Print(Reports.Layout(Db, def, one, def.Title), def.Title);
    }

    private string CaptionFor(FormControl c) => Def.Controls.FirstOrDefault(l => l.Kind == "Label" && Math.Abs(l.Y - c.Y) < 4 && l.X < c.X)?.Caption.TrimEnd(':') ?? FieldFor(c.Field)?.DisplayName ?? c.Field;

    // ===================== Datasheet =====================

    private void BuildDatasheet()
    {
        var dock = new DockPanel();
        dock.Children.Add(Navigator().Also(n => DockPanel.SetDock(n, Dock.Bottom)));
        dock.Children.Add(MakeGrid());
        _host.Content = dock;
        Tools = ToolRow(
            Tool(Ic.Form, "Form view", () => SetView("Form"), "One record at a time"),
            Tool(Ic.Refresh, "Refresh", Requery, "Read the records again"));
        UpdateNavigator();
    }

    // ===================== Layout view =====================

    private Canvas? _design;

    private void BuildLayout()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        root.Children.Add(Toolbox().At(0));
        _design = new Canvas { Width = Def.Width, Height = Def.Height, Background = Brushes.Transparent, ClipToBounds = true };
        _design.SetResourceReference(BackgroundProperty, "Brush.Surface");
        _design.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _design) { _selected = null; DrawDesign(); } };
        var sheet = new Border { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _design };
        sheet.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var grid = new Border();
        grid.Background = DotGrid();
        grid.Child = new ScrollViewer { Content = sheet, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        root.Children.Add(grid.At(1));
        var propsBorder = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(16, 14, 16, 14) };
        propsBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        propsBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        propsBorder.Child = new ScrollViewer { Content = Detach(_props), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        root.Children.Add(propsBorder.At(2));
        _host.Content = root;
        DrawDesign();
        Tools = ToolRow(
            Tool(Ic.Save, "Save", () => Save(), "Save (Ctrl+S)"),
            Tool(Ic.Form, "Form view", () => { if (IsDirty && !Save()) return; SetView("Form"); }, "Save and open in Form view"),
            Sep(),
            Tool(Ic.Wand, "Auto layout", AutoLayout, "Lay out every field again in a neat column"),
            Tool(Ic.Delete, "Delete", DeleteSelected, "Delete the selected control (Delete)"),
            Tool(Ic.Duplicate, "Duplicate", DuplicateSelected, "Duplicate the selected control"));
        Status = $"Layout View  ·  {Caption}  ·  drag controls to move them, drag the corner to resize, arrow keys nudge";
        PreviewKeyDown -= Layout_KeyDown;
        PreviewKeyDown += Layout_KeyDown;
    }

    private static Brush DotGrid()
    {
        var b = new DrawingBrush { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        b.Drawing = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), null, new EllipseGeometry(new Point(1, 1), 0.9, 0.9));
        return b;
    }

    private void Layout_KeyDown(object sender, KeyEventArgs e)
    {
        if (View != "Layout" || _selected == null || Keyboard.FocusedElement is TextBox or ComboBox) return;
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 2;
        bool size = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Left: if (size) _selected.W = Math.Max(10, _selected.W - step); else _selected.X = Math.Max(0, _selected.X - step); break;
            case Key.Right: if (size) _selected.W += step; else _selected.X += step; break;
            case Key.Up: if (size) _selected.H = Math.Max(4, _selected.H - step); else _selected.Y = Math.Max(0, _selected.Y - step); break;
            case Key.Down: if (size) _selected.H += step; else _selected.Y += step; break;
            case Key.Delete: DeleteSelected(); e.Handled = true; return;
            default: return;
        }
        e.Handled = true;
        MarkDirty();
        DrawDesign();
    }

    private FrameworkElement Toolbox()
    {
        var b = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 14, 12, 14) };
        b.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        b.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("CONTROLS", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 8)));
        (string Kind, string Glyph, string Label)[] kinds = [("Label", Ic.TextField, "Label"), ("TextBox", Ic.TextBox, "Text box"), ("ComboBox", Ic.List, "Drop-down"), ("CheckBox", Ic.Checked, "Check box"), ("Button", Ic.ButtonCtl, "Button"), ("Subform", Ic.Table, "Subform"), ("Line", Ic.BarH, "Line")];
        foreach (var (kind, glyph, label) in kinds)
            sp.Children.Add(Ui.LabeledButton(label, glyph, () => AddControl(kind), "BaseButton").Also(x => { x.Padding = new Thickness(8, 6, 8, 6); x.HorizontalAlignment = HorizontalAlignment.Stretch; x.HorizontalContentAlignment = HorizontalAlignment.Left; x.Margin = new Thickness(0, 0, 0, 2); }));
        sp.Children.Add(Ui.Text("FIELDS", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 16, 0, 8)));
        var fields = Def.RecordSource.Length > 0 ? Queries.FieldsOf(Db, Def.RecordSource) : [];
        if (fields.Count == 0) sp.Children.Add(Ui.Wrap("Choose a Record Source in the form's properties to add its fields.", muted: true, size: 12));
        foreach (var f in fields)
        {
            bool used = Def.Controls.Any(c => c.Field.Equals(f, StringComparison.OrdinalIgnoreCase));
            string name = f;
            sp.Children.Add(Ui.LabeledButton(f, used ? Ic.Check : Ic.Add, () => AddField(name), "BaseButton").Also(x => { x.Padding = new Thickness(8, 6, 8, 6); x.HorizontalAlignment = HorizontalAlignment.Stretch; x.HorizontalContentAlignment = HorizontalAlignment.Left; x.Opacity = used ? 0.6 : 1; x.ToolTip = used ? "Already on the form (click to add again)" : "Add to the form"; }));
        }
        b.Child = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        return b;
    }

    private double NextY() => Def.Controls.Select(c => c.Y + c.H).DefaultIfEmpty(10).Max() + 10;

    public FormControl AddControl(string kind)
    {
        var c = new FormControl { Kind = kind, Name = UniqueControlName(kind), X = 20, Y = NextY(), W = 200, H = 30 };
        switch (kind)
        {
            case "Label": c.Caption = "Label"; c.W = 140; break;
            case "Button": c.Caption = "Button"; c.W = 140; c.H = 34; break;
            case "CheckBox": c.Caption = "Check box"; c.W = 180; break;
            case "Subform": c.W = Math.Max(400, Def.Width - 40); c.H = 180; c.Caption = "Related records"; break;
            case "Line": c.W = Math.Max(200, Def.Width - 40); c.H = 1; break;
        }
        Def.Controls.Add(c);
        Grow(c);
        _selected = c;
        MarkDirty();
        if (View == "Layout") BuildLayout();
        return c;
    }

    private void AddField(string field)
    {
        var f = Db.Table(Def.RecordSource)?.Field(field);
        double y = NextY();
        var label = new FormControl { Kind = "Label", Name = UniqueControlName("Label"), Caption = (f?.DisplayName ?? field) + ":", X = 20, Y = y, W = 140, H = 30 };
        var box = new FormControl { Kind = Forms.KindFor(f), Name = UniqueControlName(field.Replace(" ", "")), Field = field, X = 170, Y = y, W = f?.Type == FieldType.LongText ? 360 : 240, H = f?.Type == FieldType.LongText ? 72 : 30 };
        if (box.Kind == "CheckBox") { box.Caption = ""; box.W = 40; }
        Def.Controls.Add(label);
        Def.Controls.Add(box);
        Grow(box);
        _selected = box;
        MarkDirty();
        BuildLayout();
    }

    private void Grow(FormControl c)
    {
        Def.Width = Math.Max(Def.Width, c.X + c.W + 20);
        Def.Height = Math.Max(Def.Height, c.Y + c.H + 20);
    }

    private string UniqueControlName(string baseName)
    {
        int n = 1;
        string name = baseName;
        while (Def.Controls.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = baseName + ++n;
        return name;
    }

    private void DeleteSelected()
    {
        if (_selected == null) return;
        Def.Controls.Remove(_selected);
        _selected = null;
        MarkDirty();
        BuildLayout();
    }

    private void DuplicateSelected()
    {
        if (_selected == null) return;
        var c = _selected.Clone();
        c.Name = UniqueControlName(c.Name);
        c.Y = NextY();
        Def.Controls.Add(c);
        Grow(c);
        _selected = c;
        MarkDirty();
        BuildLayout();
    }

    private void AutoLayout()
    {
        if (Def.RecordSource.Length == 0) { HawkDialog.Info("Choose a record source", "Set the form's Record Source first."); return; }
        if (Def.Controls.Count > 0 && !SelfTest.IsRunning && !HawkDialog.Confirm("Lay out the form again?", "Every control is replaced with one for each field.", "Lay out")) return;
        var fresh = Forms.AutoForm(Db, Def.RecordSource, Def.Layout, title: Def.Title);
        Def.Controls = fresh.Controls;
        Def.Width = fresh.Width;
        Def.Height = fresh.Height;
        _selected = null;
        MarkDirty();
        BuildLayout();
    }

    private void DrawDesign()
    {
        if (_design == null) return;
        _design.Children.Clear();
        _design.Width = Def.Width;
        _design.Height = Def.Height;
        foreach (var c in Def.Controls) _design.Children.Add(DesignBox(c));
        // The form's size handle.
        var corner = new Border { Width = 12, Height = 12, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize the form" };
        corner.SetResourceReference(Border.BackgroundProperty, "Brush.Border");
        Canvas.SetLeft(corner, Def.Width - 12);
        Canvas.SetTop(corner, Def.Height - 12);
        Drag(corner, (dx, dy) => { Def.Width = Math.Max(240, Def.Width + dx); Def.Height = Math.Max(160, Def.Height + dy); });
        _design.Children.Add(corner);
        BuildProps();
    }

    private FrameworkElement DesignBox(FormControl c)
    {
        bool selected = c == _selected;
        var g = new Grid { Width = Math.Max(6, c.W), Height = Math.Max(c.Kind == "Line" ? 6 : 6, c.H), Cursor = Cursors.SizeAll };
        UIElement face = c.Kind switch
        {
            "Label" => Ui.Text(c.Caption, muted: true, size: c.FontSize, weight: c.Bold ? FontWeights.SemiBold : FontWeights.Normal).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; }),
            "Line" => new Rectangle { Height = Math.Max(1, c.H), VerticalAlignment = VerticalAlignment.Center }.Also(r => r.SetResourceReference(Shape.FillProperty, "Brush.TextMuted")),
            "Button" => new Border { CornerRadius = new CornerRadius(8), Child = Ui.Text(c.Caption, size: c.FontSize).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }) }.Also(b => b.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft")),
            "CheckBox" => new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }.Also(s => { s.Children.Add(Ui.Icon(Ic.Unchecked, 15, "Brush.TextMuted")); s.Children.Add(Ui.Text(" " + (c.Caption.Length > 0 ? c.Caption : c.Field), size: c.FontSize)); }),
            "Subform" => new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = new StackPanel { Margin = new Thickness(10) }.Also(s => { s.Children.Add(Ui.Text(c.Caption, size: 12.5, weight: FontWeights.SemiBold)); s.Children.Add(Ui.Text($"Subform: {(c.SubformSource.Length > 0 ? c.SubformSource : "(choose a source)")}" + (c.LinkChildField.Length > 0 ? $"\nLinked by {c.LinkMasterField} → {c.LinkChildField}" : ""), muted: true, size: 12)); }) }.Also(b => b.SetResourceReference(Border.BorderBrushProperty, "Brush.Border")),
            _ => new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 0, 8, 0), Child = Ui.Text(c.Field.Length > 0 ? c.Field : "(unbound)", size: c.FontSize, brushKey: "Brush.TextMuted").Also(t => { t.VerticalAlignment = c.H > 44 ? VerticalAlignment.Top : VerticalAlignment.Center; t.Margin = new Thickness(0, c.H > 44 ? 6 : 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; }) }.Also(b => { b.SetResourceReference(Border.BorderBrushProperty, "Brush.Border"); b.SetResourceReference(Border.BackgroundProperty, "Brush.Bg"); }),
        };
        g.Children.Add(face);
        var outline = new Border { BorderThickness = new Thickness(selected ? 2 : 0), CornerRadius = new CornerRadius(4), Margin = new Thickness(-3), IsHitTestVisible = false };
        outline.SetResourceReference(Border.BorderBrushProperty, "Brush.Accent");
        g.Children.Add(outline);
        var hit = new Border { Background = Brushes.Transparent };
        g.Children.Add(hit);
        if (selected)
        {
            var handle = new Border { Width = 9, Height = 9, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -6, -6), Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize" };
            handle.SetResourceReference(Border.BackgroundProperty, "Brush.Accent");
            Drag(handle, (dx, dy) => { c.W = Math.Max(10, c.W + dx); c.H = Math.Max(c.Kind == "Line" ? 1 : 10, c.H + dy); });
            g.Children.Add(handle);
        }
        Canvas.SetLeft(g, c.X);
        Canvas.SetTop(g, c.Y);
        hit.MouseLeftButtonDown += (_, e) =>
        {
            if (_selected != c) { _selected = c; DrawDesign(); }
            e.Handled = true;
        };
        Drag(hit, (dx, dy) => { c.X = Math.Max(0, c.X + dx); c.Y = Math.Max(0, c.Y + dy); }, () => { _selected = c; });
        return g;
    }

    /// <summary>Mouse dragging that snaps to a 4px grid and redraws when it ends.</summary>
    private void Drag(FrameworkElement el, Action<double, double> move, Action? start = null)
    {
        Point? from = null;
        Point origin = default;
        bool moved = false;
        el.MouseLeftButtonDown += (_, e) =>
        {
            start?.Invoke();
            from = e.GetPosition(_design);
            origin = from.Value;
            moved = false;
            el.CaptureMouse();
            e.Handled = true;
        };
        el.MouseMove += (_, e) =>
        {
            if (from is not { } f || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_design);
            double dx = Math.Round((p.X - f.X) / 4) * 4, dy = Math.Round((p.Y - f.Y) / 4) * 4;
            if (dx == 0 && dy == 0) return;
            move(dx, dy);
            from = new Point(f.X + dx, f.Y + dy);
            moved = true;
            if (el.Parent is Panel || el.Parent is Grid)
            {
                // Move the visual without rebuilding everything while dragging.
                var box = el.Parent as FrameworkElement;
                if (box != null && box.Parent == _design && el.Cursor != Cursors.SizeNWSE) { Canvas.SetLeft(box, Canvas.GetLeft(box) + dx); Canvas.SetTop(box, Canvas.GetTop(box) + dy); }
                else if (box != null && el.Cursor == Cursors.SizeNWSE && box.Parent == _design) { box.Width = Math.Max(6, box.Width + dx); box.Height = Math.Max(6, box.Height + dy); }
            }
        };
        el.MouseLeftButtonUp += (_, _) =>
        {
            el.ReleaseMouseCapture();
            from = null;
            if (moved) { MarkDirty(); DrawDesign(); }
        };
    }

    private void BuildProps()
    {
        var sp = new StackPanel();
        var c = _selected;
        TextBox Box(string value, Action<string> set)
        {
            var b = new TextBox { Text = value };
            b.TextChanged += (_, _) => { set(b.Text); MarkDirty(); };
            b.LostFocus += (_, _) => DrawDesignKeepFocus();
            return b;
        }
        ComboBox Combo(IEnumerable<string> items, string value, Action<string> set, bool editable = false)
        {
            var cb = new ComboBox { IsEditable = editable };
            foreach (var i in items) cb.Items.Add(i);
            if (editable) cb.Text = value; else cb.SelectedItem = cb.Items.Cast<string>().FirstOrDefault(i => i.Equals(value, StringComparison.OrdinalIgnoreCase));
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string s) { set(s); MarkDirty(); DrawDesignKeepFocus(); } };
            if (editable) cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { set(cb.Text); MarkDirty(); }));
            return cb;
        }
        CheckBox Check(string text, bool on, Action<bool> set)
        {
            var ch = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 2, 0, 8) };
            ch.Click += (_, _) => { set(ch.IsChecked == true); MarkDirty(); DrawDesignKeepFocus(); };
            return ch;
        }
        string Num(double v) => v.ToString("0.#", CultureInfo.CurrentCulture);
        double Parse(string s, double fallback) => double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var d) ? d : fallback;

        if (c == null)
        {
            sp.Children.Add(Ui.Text("FORM", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
            sp.Children.Add(HawkDialog.Field("Record Source", Combo(Db.RecordSources, Def.RecordSource, v => { Def.RecordSource = v; Dispatcher.BeginInvoke(BuildLayout); }), "The table or query whose records the form shows."));
            sp.Children.Add(HawkDialog.Field("Title", Box(Def.Title, v => Def.Title = v)));
            sp.Children.Add(HawkDialog.Field("Default view", Combo(["Columnar", "Tabular", "Datasheet", "Split"], Def.Layout, v => Def.Layout = v), "Columnar shows one record; Tabular and Datasheet show many; Split shows both."));
            sp.Children.Add(HawkDialog.Field("Header color", Combo(["", "#0E7C86", "#2563EB", "#7C3AED", "#C2410C", "#15803D", "#BE185D", "#334155"], Def.Color, v => Def.Color = v, editable: true), "Blank uses the theme accent."));
            sp.Children.Add(Check("Allow edits", Def.AllowEdits, v => Def.AllowEdits = v));
            sp.Children.Add(Check("Allow additions", Def.AllowAdditions, v => Def.AllowAdditions = v));
            sp.Children.Add(Check("Allow deletions", Def.AllowDeletions, v => Def.AllowDeletions = v));
            sp.Children.Add(HawkDialog.Field("On Open", Commands(Def.OnOpen, v => Def.OnOpen = v), "A macro, or =Function() from a module, to run when the form opens."));
            sp.Children.Add(Ui.Wrap("Click a control to change it.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
            _props.Content = sp;
            return;
        }
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Ui.IconAction(Ic.Dismiss, "Back to the form's properties", () => { _selected = null; DrawDesign(); }, 12).Also(b => DockPanel.SetDock(b, Dock.Right)));
        head.Children.Add(Ui.Text(c.Kind.ToUpperInvariant(), muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        sp.Children.Add(head);
        sp.Children.Add(HawkDialog.Field("Name", Box(c.Name, v => c.Name = v.Trim())));
        var fields = Def.RecordSource.Length > 0 ? Queries.FieldsOf(Db, Def.RecordSource) : [];
        if (c.Kind is "TextBox" or "ComboBox" or "CheckBox") sp.Children.Add(HawkDialog.Field("Field", Combo(new[] { "" }.Concat(fields), c.Field, v => c.Field = v), "The field the control shows and changes."));
        if (c.Kind is "Label" or "Button" or "CheckBox" or "Subform") sp.Children.Add(HawkDialog.Field("Caption", Box(c.Caption, v => c.Caption = v)));
        if (c.Kind == "Button") sp.Children.Add(HawkDialog.Field("On Click", Commands(c.OnClick, v => c.OnClick = v), "A macro to run, or =Function() from a module."));
        if (c.Kind == "Subform")
        {
            var sources = Db.RecordSources.Concat(Db.ObjectsOf(ObjectKind.Form).Select(o => o.Name)).Distinct().ToList();
            sp.Children.Add(HawkDialog.Field("Source", Combo(sources, c.SubformSource, v => c.SubformSource = v), "A table, query or form with the related records."));
            sp.Children.Add(HawkDialog.Field("Link master field", Combo(fields, c.LinkMasterField, v => c.LinkMasterField = v), "A field on this form…"));
            var childFields = c.SubformSource.Length > 0 ? Queries.FieldsOf(Db, Db.Object(ObjectKind.Form, c.SubformSource) is { } fo ? Forms.Def(fo).RecordSource : c.SubformSource) : [];
            sp.Children.Add(HawkDialog.Field("Link child field", Combo(childFields, c.LinkChildField, v => c.LinkChildField = v), "…that matches this field in the subform."));
        }
        var pos = new Grid();
        for (int i = 0; i < 4; i++) pos.ColumnDefinitions.Add(new ColumnDefinition());
        pos.Children.Add(HawkDialog.Field("Left", Box(Num(c.X), v => c.X = Math.Max(0, Parse(v, c.X)))).Also(x => x.Margin = new Thickness(0, 0, 6, 0)).At(0));
        pos.Children.Add(HawkDialog.Field("Top", Box(Num(c.Y), v => c.Y = Math.Max(0, Parse(v, c.Y)))).Also(x => x.Margin = new Thickness(0, 0, 6, 0)).At(1));
        pos.Children.Add(HawkDialog.Field("Width", Box(Num(c.W), v => c.W = Math.Max(4, Parse(v, c.W)))).Also(x => x.Margin = new Thickness(0, 0, 6, 0)).At(2));
        pos.Children.Add(HawkDialog.Field("Height", Box(Num(c.H), v => c.H = Math.Max(1, Parse(v, c.H)))).At(3));
        sp.Children.Add(pos);
        if (c.Kind != "Line" && c.Kind != "Subform")
        {
            sp.Children.Add(HawkDialog.Field("Font size", Combo(["11", "12", "13", "14", "16", "18", "20", "24"], Num(c.FontSize), v => c.FontSize = Math.Clamp(Parse(v, c.FontSize), 8, 48), editable: true)));
            sp.Children.Add(Check(c.Kind == "Button" ? "Highlighted (accent color)" : "Bold", c.Bold, v => c.Bold = v));
        }
        if (c.Kind is "TextBox" or "ComboBox" or "CheckBox") sp.Children.Add(Check("Locked (can't be changed)", c.Locked, v => c.Locked = v));
        if (c.Kind is "TextBox" or "ComboBox")
        {
            sp.Children.Add(HawkDialog.Field("Highlight when", Box(c.HighlightWhen, v => c.HighlightWhen = v), "Conditional formatting: a condition like [Stock] < 5 or [Paid] = False."));
            sp.Children.Add(HawkDialog.Field("Highlight color", Combo(["#C2410C", "#B91C1C", "#15803D", "#2563EB", "#7C3AED"], c.HighlightColor, v => c.HighlightColor = v, editable: true)));
        }
        _props.Content = sp;
    }

    private void DrawDesignKeepFocus()
    {
        if (_design == null) return;
        _design.Children.Clear();
        foreach (var c in Def.Controls) _design.Children.Add(DesignBox(c));
    }

    private ComboBox Commands(string value, Action<string> set)
    {
        var cb = new ComboBox { IsEditable = true, Text = value };
        foreach (var m in Db.ObjectsOf(ObjectKind.Macro).Where(m => !Macros.Def(m).IsDataMacro)) cb.Items.Add(m.Name);
        try
        {
            var rt = new BasicRuntime(Db, new QuietHost());
            foreach (var p in rt.ProcedureList.Where(p => p.IsFunction)) cb.Items.Add($"={p.Name}()");
        }
        catch (BasicException) { }
        cb.Text = value;
        cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { set(cb.Text.Trim()); MarkDirty(); }));
        return cb;
    }

    // ===================== Save =====================

    public override bool Save()
    {
        if (View != "Layout") { CommitEdits(); if (!IsDirty) return true; }
        string? name = IsNew ? AskName(Db.UniqueName(Def.RecordSource.Length > 0 ? Def.RecordSource : "Form1", ObjectKind.Form)) : ObjectName;
        if (name == null) return false;
        Db.SaveObject(ObjectKind.Form, name, Defs.Write(Def), originalName: IsNew ? null : ObjectName);
        ObjectName = name;
        MarkClean();
        Db.RaiseChanged();
        Toaster.Show($"{name} saved.");
        return true;
    }

    public override bool CanClose()
    {
        if (View != "Layout")
        {
            CommitCurrent();
            if (Data != null && Data.Pending > 0)
            {
                var problems = Data.SaveAll();
                if (problems.Count > 0 && HawkDialog.Choose("A record wasn't saved", problems[0] + "\n\nClose anyway and lose the change?", ["Keep editing", "Close anyway"], 0, 0, Ic.Warning) != 1) return false;
            }
        }
        return base.CanClose();
    }
}

/// <summary>"Me" in module code run from a form: Me!Field, Me.Field, Me.Requery, Me.Dirty, Me.NewRecord…</summary>
public sealed class FormObject(FormEditor form) : BasicObject
{
    public FormEditor Form => form;
    public override string TypeName => "Form";

    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "name" => form.ObjectName,
        "recordsource" => form.Def.RecordSource,
        "dirty" => form.Data?.Pending > 0 || form.Current?.IsEdit == true,
        "newrecord" => form.Current?.IsNew == true,
        "recordcount" => (double)form.RecordCount,
        "currentrecord" => (double)(form.CurrentIndex + 1),
        "requery" or "refresh" => Invoke(name, [], rt),
        _ => form.GetField(name),
    };

    public override void Set(string name, object? value, BasicRuntime rt) => form.SetField(name, value);

    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        switch (name.ToLowerInvariant())
        {
            case "requery": form.Requery(); return null;
            case "refresh": form.Requery(); return null;
            case "undo": form.Current?.CancelEdit(); return null;
            case "setfocus": return null;
            default: return Get(name, rt);
        }
    }

    public override object? Index(List<object?> args, BasicRuntime rt) => form.GetField(Convert.ToString(args.FirstOrDefault(), CultureInfo.InvariantCulture) ?? "");
    public override void SetIndex(List<object?> args, object? value, BasicRuntime rt) => form.SetField(Convert.ToString(args.FirstOrDefault(), CultureInfo.InvariantCulture) ?? "", value);
}
