using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>
/// The Relationships window: every table as a box you can drag around, with lines for each relationship (1 and ∞
/// ends). Drag a field onto a field in another table to relate them; click a line or a row in the list to change it.
/// </summary>
public sealed class RelationshipsView : UserControl
{
    private readonly MainWindow _main;
    private readonly DhDatabase _db;
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    private readonly StackPanel _list = new();
    private Dictionary<string, double[]> _layout = new(StringComparer.OrdinalIgnoreCase);
    private const double BoxWidth = 200, HeadHeight = 36, RowHeight = 24;

    public RelationshipsView(MainWindow main, DhDatabase db)
    {
        _main = main;
        _db = db;
        _layout = new Dictionary<string, double[]>(db.GetInfoJson<Dictionary<string, double[]>>("relationshipLayout"), StringComparer.OrdinalIgnoreCase);
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        var left = new DockPanel();
        var bar = new Border { Padding = new Thickness(16, 10, 16, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        var tools = new WrapPanel();
        void Tool(string glyph, string label, Action a)
        {
            var b = Ui.LabeledButton(label, glyph, a, "BaseButton");
            b.Padding = new Thickness(9, 6, 10, 6);
            tools.Children.Add(b);
        }
        Tool(Ic.Add, "Add relationship", () => Edit(null));
        Tool(Ic.Layout, "Arrange", Arrange);
        Tool(Ic.Print, "Print report", PrintReport);
        tools.Children.Add(Ui.Text("Drag a field onto the matching field in another table to relate them.", muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); }));
        bar.Child = tools;
        DockPanel.SetDock(bar, Dock.Top);
        left.Children.Add(bar);
        var scroll = new ScrollViewer { Content = _canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.SetResourceReference(BackgroundProperty, "Brush.Canvas");
        left.Children.Add(scroll);
        root.Children.Add(left.At(0));
        var side = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(16, 16, 16, 16) };
        side.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        side.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        side.Child = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        root.Children.Add(side.At(1));
        Content = root;
        Draw();
    }

    private double[] Pos(string table)
    {
        if (_layout.TryGetValue(table, out var p) && p.Length == 2) return p;
        int i = _db.Tables.FindIndex(t => t.Name.Equals(table, StringComparison.OrdinalIgnoreCase));
        p = [30 + (i % 4) * (BoxWidth + 70), 30 + (i / 4) * 280];
        _layout[table] = p;
        return p;
    }

    private void Arrange()
    {
        // Tables with the most relationships in the middle row, others around them.
        _layout.Clear();
        var ordered = _db.Tables.OrderByDescending(t => _db.Relationships.Count(r => r.Involves(t.Name))).ThenBy(t => t.Name).ToList();
        for (int i = 0; i < ordered.Count; i++) _layout[ordered[i].Name] = [30 + (i % 4) * (BoxWidth + 80), 30 + (i / 4) * Math.Max(220, ordered.Max(t => t.Fields.Count) * RowHeight + 70)];
        SaveLayout();
        Draw();
    }

    private void SaveLayout()
    {
        try { _db.SetInfoJson("relationshipLayout", _layout); } catch (Microsoft.Data.Sqlite.SqliteException) { }
    }

    public void Draw()
    {
        _canvas.Children.Clear();
        double maxX = 600, maxY = 400;
        foreach (var t in _db.Tables)
        {
            var p = Pos(t.Name);
            var box = TableBox(t);
            Canvas.SetLeft(box, p[0]);
            Canvas.SetTop(box, p[1]);
            Panel.SetZIndex(box, 2);
            _canvas.Children.Add(box);
            maxX = Math.Max(maxX, p[0] + BoxWidth + 60);
            maxY = Math.Max(maxY, p[1] + HeadHeight + Math.Min(t.Fields.Count, 14) * RowHeight + 60);
        }
        foreach (var r in _db.Relationships) DrawLine(r);
        _canvas.Width = maxX;
        _canvas.Height = maxY;
        BuildList();
    }

    private Point FieldPoint(string table, string field, bool rightSide)
    {
        var t = _db.Table(table);
        var p = Pos(table);
        int i = Math.Min(Math.Max(0, t?.IndexOf(field) ?? 0), 13);
        return new Point(p[0] + (rightSide ? BoxWidth : 0), p[1] + HeadHeight + i * RowHeight + RowHeight / 2 + 4);
    }

    private void DrawLine(Relationship r)
    {
        var pp = Pos(r.PrimaryTable);
        var rp = Pos(r.RelatedTable);
        bool primaryLeft = pp[0] <= rp[0];
        var a = FieldPoint(r.PrimaryTable, r.PrimaryField, primaryLeft);
        var b = FieldPoint(r.RelatedTable, r.RelatedField, !primaryLeft);
        double bend = Math.Max(40, Math.Abs(b.X - a.X) / 2);
        var fig = new PathFigure { StartPoint = a };
        fig.Segments.Add(new BezierSegment(new Point(a.X + (primaryLeft ? bend : -bend), a.Y), new Point(b.X + (primaryLeft ? -bend : bend), b.Y), b, true));
        var path = new Path { Data = new PathGeometry([fig]), StrokeThickness = r.EnforceIntegrity ? 2.2 : 1.4, Cursor = Cursors.Hand, ToolTip = r.Text + "\nClick to change" };
        path.SetResourceReference(Shape.StrokeProperty, r.EnforceIntegrity ? "Brush.Accent" : "Brush.TextMuted");
        if (!r.EnforceIntegrity) path.StrokeDashArray = [4, 3];
        var rel = r;
        path.MouseLeftButtonUp += (_, _) => DocumentEditor.Guard(() => Edit(rel));
        var hit = new Path { Data = path.Data, StrokeThickness = 10, Stroke = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = path.ToolTip };
        hit.MouseLeftButtonUp += (_, _) => DocumentEditor.Guard(() => Edit(rel));
        _canvas.Children.Add(path);
        _canvas.Children.Add(hit);
        if (r.EnforceIntegrity)
        {
            AddEnd("1", a, primaryLeft);
            AddEnd("∞", b, !primaryLeft);
        }
    }

    private void AddEnd(string text, Point at, bool rightSide)
    {
        var t = Ui.Text(text, size: text == "∞" ? 16 : 12, weight: FontWeights.SemiBold, brushKey: "Brush.Accent");
        Canvas.SetLeft(t, at.X + (rightSide ? 6 : -16));
        Canvas.SetTop(t, at.Y - (text == "∞" ? 22 : 18));
        _canvas.Children.Add(t);
    }

    private FrameworkElement TableBox(TableDef t)
    {
        var card = new Border { Width = BoxWidth, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = 0.12, Direction = 270 };
        var sp = new StackPanel();
        var head = new Border { Height = HeadHeight, Padding = new Thickness(12, 0, 8, 0), CornerRadius = new CornerRadius(10, 10, 0, 0), Cursor = Cursors.SizeAll, ToolTip = "Drag to move. Double-click to open." };
        head.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        var hd = new DockPanel();
        hd.Children.Add(Ui.Icon(t.IsLinked ? Ic.TableLink : Ic.Table, 13, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 8, 0); i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); }));
        hd.Children.Add(Ui.Text(t.Name, size: 13, weight: FontWeights.SemiBold).Also(x => { x.VerticalAlignment = VerticalAlignment.Center; x.TextTrimming = TextTrimming.CharacterEllipsis; }));
        head.Child = hd;
        sp.Children.Add(head);
        foreach (var f in t.Fields.Take(14))
        {
            var row = new Border { Height = RowHeight, Padding = new Thickness(12, 0, 10, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, AllowDrop = true, ToolTip = $"{f.Name} ({f.TypeText})\nDrag onto a field in another table to relate them" };
            var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (f.PrimaryKey) r.Children.Add(Ui.Icon(Ic.Key, 10, "Brush.Amber", true).Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
            r.Children.Add(Ui.Text(f.Name, size: 12.5, weight: f.PrimaryKey ? FontWeights.SemiBold : FontWeights.Normal));
            row.Child = r;
            string field = f.Name;
            row.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                DragDrop.DoDragDrop(row, new DataObject("dh-field", $"{t.Name}\n{field}"), DragDropEffects.Link);
            };
            row.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent("dh-field") ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
            row.Drop += (_, e) =>
            {
                if (e.Data.GetData("dh-field") is not string s) return;
                var parts = s.Split('\n');
                if (parts.Length != 2 || parts[0].Equals(t.Name, StringComparison.OrdinalIgnoreCase)) return;
                e.Handled = true;
                var from = _db.Table(parts[0]);
                // Whichever side is the primary key is the "one" side.
                bool fromIsKey = from?.Field(parts[1])?.PrimaryKey == true || t.Field(field)?.PrimaryKey != true;
                var rel = fromIsKey
                    ? new Relationship { PrimaryTable = parts[0], PrimaryField = parts[1], RelatedTable = t.Name, RelatedField = field, EnforceIntegrity = true }
                    : new Relationship { PrimaryTable = t.Name, PrimaryField = field, RelatedTable = parts[0], RelatedField = parts[1], EnforceIntegrity = true };
                Dispatcher.BeginInvoke(() => DocumentEditor.Guard(() => Edit(null, rel)));
            };
            row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Brush.HoverOverlay");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            sp.Children.Add(row);
        }
        if (t.Fields.Count > 14) sp.Children.Add(Ui.Text($"+{t.Fields.Count - 14} more", muted: true, size: 11.5).Also(x => x.Margin = new Thickness(12, 2, 0, 4)));
        sp.Children.Add(new Border { Height = 6 });
        card.Child = sp;

        Point? start = null;
        double[] origin = [0, 0];
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { DocumentEditor.Guard(() => _main.OpenObject(ObjectKind.Table, t.Name)); return; }
            start = e.GetPosition(_canvas);
            origin = (double[])Pos(t.Name).Clone();
            head.CaptureMouse();
            e.Handled = true;
        };
        head.MouseMove += (_, e) =>
        {
            if (start is not { } s || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_canvas);
            double x = Math.Max(0, Math.Round((origin[0] + p.X - s.X) / 10) * 10), y = Math.Max(0, Math.Round((origin[1] + p.Y - s.Y) / 10) * 10);
            _layout[t.Name] = [x, y];
            Canvas.SetLeft(card, x);
            Canvas.SetTop(card, y);
        };
        head.MouseLeftButtonUp += (_, _) =>
        {
            if (start == null) return;
            start = null;
            head.ReleaseMouseCapture();
            SaveLayout();
            Draw();
        };
        return card;
    }

    private void BuildList()
    {
        _list.Children.Clear();
        _list.Children.Add(Ui.Text("RELATIONSHIPS", muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        if (_db.Relationships.Count == 0)
            _list.Children.Add(Ui.Wrap("No relationships yet. Relate tables so queries join them automatically, lookups work, and related records stay consistent.", muted: true, size: 12.5));
        foreach (var r in _db.Relationships.OrderBy(r => r.PrimaryTable).ThenBy(r => r.RelatedTable))
        {
            var rel = r;
            var sp = new StackPanel();
            sp.Children.Add(Ui.Text($"{r.PrimaryTable} → {r.RelatedTable}", size: 13, weight: FontWeights.SemiBold));
            sp.Children.Add(Ui.Text($"{r.PrimaryField} = {r.RelatedField}", muted: true, size: 12));
            var flags = new List<string>();
            if (r.EnforceIntegrity) flags.Add("Integrity");
            if (r.CascadeUpdate) flags.Add("Cascade update");
            if (r.CascadeDelete) flags.Add("Cascade delete");
            if (flags.Count > 0) sp.Children.Add(Ui.Text(string.Join(" · ", flags), size: 11.5, brushKey: "Brush.Accent"));
            var b = new Button { Style = Ui.S("RowButton"), Padding = new Thickness(8, 8, 8, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = sp, ToolTip = "Click to change" };
            b.Click += (_, _) => DocumentEditor.Guard(() => Edit(rel));
            _list.Children.Add(b);
        }
        var unrelated = _db.Tables.Where(t => !_db.Relationships.Any(r => r.Involves(t.Name))).Select(t => t.Name).ToList();
        if (unrelated.Count > 0 && _db.Tables.Count > 1)
            _list.Children.Add(Ui.Wrap("Not related to anything: " + string.Join(", ", unrelated), muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 14, 0, 0)));
    }

    /// <summary>The Edit Relationships dialog. <paramref name="existing"/> null makes a new one (from <paramref name="start"/>).</summary>
    public void Edit(Relationship? existing, Relationship? start = null)
    {
        if (_db.Tables.Count < 2) { HawkDialog.Info("Add another table", "A relationship links two tables. This database has fewer than two."); return; }
        var r = existing?.Clone() ?? start ?? new Relationship { PrimaryTable = _db.Tables[0].Name, RelatedTable = _db.Tables[1].Name, EnforceIntegrity = true };
        var pt = new ComboBox();
        var pf = new ComboBox();
        var rt = new ComboBox();
        var rf = new ComboBox();
        foreach (var t in _db.Tables) { pt.Items.Add(t.Name); rt.Items.Add(t.Name); }
        void Fill(ComboBox table, ComboBox field, string? pick)
        {
            field.Items.Clear();
            if (table.SelectedItem is string name && _db.Table(name) is { } td) foreach (var f in td.Fields) field.Items.Add(f.Name);
            field.SelectedItem = pick ?? (table == pt ? _db.Table(table.SelectedItem as string ?? "")?.Key?.Name : null);
            if (field.SelectedIndex < 0 && field.Items.Count > 0) field.SelectedIndex = 0;
        }
        pt.SelectedItem = r.PrimaryTable;
        rt.SelectedItem = r.RelatedTable;
        Fill(pt, pf, r.PrimaryField.Length > 0 ? r.PrimaryField : null);
        Fill(rt, rf, r.RelatedField.Length > 0 ? r.RelatedField : pf.SelectedItem as string);
        pt.SelectionChanged += (_, _) => Fill(pt, pf, null);
        rt.SelectionChanged += (_, _) => Fill(rt, rf, pf.SelectedItem as string);
        var integrity = HawkDialog.Check("Enforce referential integrity", r.EnforceIntegrity);
        var cu = HawkDialog.Check("Cascade update related fields", r.CascadeUpdate);
        var cd = HawkDialog.Check("Cascade delete related records", r.CascadeDelete);
        void Enable() { cu.IsEnabled = cd.IsEnabled = integrity.IsChecked == true; }
        integrity.Click += (_, _) => Enable();
        Enable();
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.Children.Add(new StackPanel().Also(s => { s.Children.Add(HawkDialog.Field("Table (the “one” side)", pt)); s.Children.Add(HawkDialog.Field("Field", pf)); }).At(0));
        g.Children.Add(new StackPanel().Also(s => { s.Children.Add(HawkDialog.Field("Related table (the “many” side)", rt)); s.Children.Add(HawkDialog.Field("Field", rf)); }).At(2));
        var body = new StackPanel();
        body.Children.Add(g);
        body.Children.Add(integrity);
        body.Children.Add(cu);
        body.Children.Add(cd);
        var err = Ui.Wrap("", size: 12.5);
        err.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        body.Children.Add(err);
        bool delete = false;
        if (existing != null)
            body.Children.Add(Ui.LabeledButton("Delete this relationship", Ic.Delete, () => { delete = true; HawkDialog.CloseCurrent(true); }, "GhostButton").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 10, 0, 0); }));
        Relationship Read() => new()
        {
            Id = r.Id,
            PrimaryTable = pt.SelectedItem as string ?? "",
            PrimaryField = pf.SelectedItem as string ?? "",
            RelatedTable = rt.SelectedItem as string ?? "",
            RelatedField = rf.SelectedItem as string ?? "",
            EnforceIntegrity = integrity.IsChecked == true,
            CascadeUpdate = integrity.IsChecked == true && cu.IsChecked == true,
            CascadeDelete = integrity.IsChecked == true && cd.IsChecked == true,
        };
        if (!HawkDialog.Form(existing == null ? "Create relationship" : "Edit relationship", "Records in the related table point at one record in the first table.", body, existing == null ? "Create" : "OK", Ic.Relationships, () =>
        {
            if (delete) return true;
            var problem = _db.RelationshipProblem(Read(), existing);
            err.Text = problem ?? "";
            return problem == null;
        })) return;
        if (delete && existing != null)
        {
            if (!SelfTest.IsRunning && !HawkDialog.Confirm("Delete this relationship?", existing.Text, "Delete", glyph: Ic.Delete, danger: true)) return;
            _db.DeleteRelationship(existing);
        }
        else if (existing == null) _db.AddRelationship(Read());
        else
        {
            var updated = Read();
            existing.PrimaryTable = updated.PrimaryTable; existing.PrimaryField = updated.PrimaryField;
            existing.RelatedTable = updated.RelatedTable; existing.RelatedField = updated.RelatedField;
            existing.EnforceIntegrity = updated.EnforceIntegrity; existing.CascadeUpdate = updated.CascadeUpdate; existing.CascadeDelete = updated.CascadeDelete;
            _db.UpdateRelationship(existing);
        }
        _db.RaiseChanged();
        Draw();
    }

    private void PrintReport()
    {
        var data = new System.Data.DataTable();
        foreach (var c in new[] { "Table", "Field", "Related table", "Related field", "Rules" }) data.Columns.Add(c);
        foreach (var r in _db.Relationships)
            data.Rows.Add(r.PrimaryTable, r.PrimaryField, r.RelatedTable, r.RelatedField, string.Join(", ", new[] { r.EnforceIntegrity ? "Integrity" : "", r.CascadeUpdate ? "Cascade update" : "", r.CascadeDelete ? "Cascade delete" : "" }.Where(s => s.Length > 0)));
        var def = new ReportDef { Title = $"Relationships for {_db.Title}", Columns = data.Columns.Cast<System.Data.DataColumn>().Select(c => new ReportColumn { Field = c.ColumnName }).ToList(), GrandTotals = false, GroupTotals = false };
        Reports.Print(Reports.Layout(_db, def, data, def.Title), def.Title);
    }
}
