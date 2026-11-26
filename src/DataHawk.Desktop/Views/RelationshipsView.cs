using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views;

/// <summary>
/// The Relationships window: every table of a database as a box with its fields, joined by one-to-many lines
/// (1 on the primary key, ∞ on the related field). Boxes can be dragged around; the list on the right shows the
/// details of each relationship. Creating and editing relationships is coming soon.
/// </summary>
public sealed class RelationshipsView : UserControl
{
    public const double BoxWidth = 214, HeaderHeight = 40, FieldHeight = 26, BoxPadding = 8;

    public Database Database { get; private set; }
    public Relationship? Selected { get; private set; }
    public int BoxCount => _boxes.Count;
    public int LineCount => _lines.Count;

    /// <summary>Where boxes were dragged to, per database, kept while the app is open.</summary>
    private static readonly Dictionary<Database, Dictionary<string, Point>> Layouts = [];

    private readonly Canvas _canvas = new();
    private readonly Dictionary<string, Border> _boxes = [];
    private readonly Dictionary<Relationship, (Polyline Line, TextBlock One, TextBlock Many)> _lines = [];
    private readonly Dictionary<Relationship, Border> _cards = [];
    private readonly StackPanel _list = new();
    private readonly Dictionary<Database, RadioButton> _dbChips = [];
    private string? _dragging;
    private Point _dragOffset;

    private Dictionary<string, Point> Positions
    {
        get
        {
            if (!Layouts.TryGetValue(Database, out var p))
            {
                p = [];
                int i = 0;
                foreach (var t in Database.Tables)
                {
                    p[t.Name] = Database.Diagram.TryGetValue(t.Name, out var xy) ? new Point(xy.X, xy.Y) : new Point(40 + i % 4 * 280, 40 + i / 4 * 300);
                    i++;
                }
                Layouts[Database] = p;
            }
            return p;
        }
    }

    public RelationshipsView(Database database)
    {
        Database = database;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(BuildToolbar().At(0, 0));

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _canvas };
        scroll.SetResourceReference(BackgroundProperty, "Brush.Canvas");
        body.Children.Add(scroll.At(0));
        var side = new Border { Width = 330, BorderThickness = new Thickness(1, 0, 0, 0) };
        side.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        side.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        side.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _list };
        body.Children.Add(side.At(1));
        root.Children.Add(body.At(0, 1));
        Content = root;

        _canvas.MouseMove += OnDragMove;
        _canvas.MouseLeftButtonUp += OnDragEnd;
        _canvas.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _canvas) Select(null); };
        _canvas.Background = Brushes.Transparent;
        Build();
    }

    // ===== Public actions (also used by the self-test) =====

    public void ShowDatabase(Database database)
    {
        Database = database;
        MainWindow.Instance?.SetCurrentDatabase(database);
        if (_dbChips.TryGetValue(database, out var rb)) rb.IsChecked = true;
        Selected = null;
        Build();
    }

    public void Select(Relationship? relationship)
    {
        Selected = relationship;
        foreach (var (r, (line, one, many)) in _lines)
        {
            bool on = r == relationship;
            line.SetResourceReference(Shape.StrokeProperty, on ? "Brush.Accent" : "Brush.TextMuted");
            line.StrokeThickness = on ? 3 : 1.8;
            line.Opacity = relationship == null || on ? 1 : 0.45;
            one.SetResourceReference(TextBlock.ForegroundProperty, on ? "Brush.Accent" : "Brush.TextMuted");
            many.SetResourceReference(TextBlock.ForegroundProperty, on ? "Brush.Accent" : "Brush.TextMuted");
        }
        foreach (var (name, box) in _boxes)
        {
            bool on = relationship != null && (relationship.PrimaryTable == name || relationship.RelatedTable == name);
            box.SetResourceReference(Border.BorderBrushProperty, on ? "Brush.Accent" : "Brush.Border");
            box.BorderThickness = new Thickness(on ? 2 : 1);
        }
        foreach (var (r, card) in _cards)
            card.SetResourceReference(Border.BorderBrushProperty, r == relationship ? "Brush.Accent" : "Brush.Border");
        if (relationship != null && _cards.TryGetValue(relationship, out var c)) c.BringIntoView();
    }

    public void MoveTable(string table, double x, double y)
    {
        if (!_boxes.TryGetValue(table, out var box)) return;
        var p = new Point(Math.Max(0, x), Math.Max(0, y));
        Positions[table] = p;
        Canvas.SetLeft(box, p.X);
        Canvas.SetTop(box, p.Y);
        DrawLines();
    }

    public Point PositionOf(string table) => Positions.TryGetValue(table, out var p) ? p : new Point(double.NaN, double.NaN);

    /// <summary>Puts every box back where the database's saved layout has it.</summary>
    public void ResetLayout()
    {
        Layouts.Remove(Database);
        Build();
    }

    // ===== Building =====

    private FrameworkElement BuildToolbar()
    {
        var bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 12, 16, 12) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var dock = new DockPanel();

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var reset = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Put the tables back in their saved places" };
        reset.Content = new StackPanel { Orientation = Orientation.Horizontal }.Also(sp =>
        {
            sp.Children.Add(Ui.Icon(Ic.Compact, 14).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
            sp.Children.Add(new TextBlock { Text = "Reset layout", VerticalAlignment = VerticalAlignment.Center });
        });
        reset.Click += (_, _) => ResetLayout();
        right.Children.Add(reset);
        right.Children.Add(Ui.SoonButton("Relationship reports", Ic.Report, "Report").Also(b => b.Margin = new Thickness(0, 0, 8, 0)));
        right.Children.Add(Ui.SoonButton("Adding tables to the diagram", Ic.TableAdd, "Add tables").Also(b => b.Margin = new Thickness(0, 0, 8, 0)));
        right.Children.Add(Ui.SoonButton("Creating relationships", Ic.Link, "New relationship", "PrimaryButton"));
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);

        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        title.Children.Add(Ui.Icon(Ic.Relationships, 20, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 10, 0)));
        title.Children.Add(Ui.Text("Relationships", size: 18, weight: FontWeights.Bold).Also(t => t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont")));
        title.Children.Add(Ui.Pill("PREVIEW").Also(p => p.Margin = new Thickness(10, 0, 0, 0)));
        DockPanel.SetDock(title, Dock.Left);
        dock.Children.Add(title);

        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var db in SampleDatabases.Recent)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Dot(db.Color, 9).Also(d => d.Margin = new Thickness(0, 0, 8, 0)));
            content.Children.Add(new TextBlock { Text = db.Title, VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = content, GroupName = "RelDb" + GetHashCode(), IsChecked = db == Database };
            var target = db;
            rb.Checked += (_, _) => { if (target != Database) ShowDatabase(target); };
            System.Windows.Automation.AutomationProperties.SetName(rb, db.Title);
            _dbChips[db] = rb;
            chips.Children.Add(rb);
        }
        dock.Children.Add(chips);
        bar.Child = dock;
        return bar;
    }

    private void Build()
    {
        _canvas.Children.Clear();
        _boxes.Clear();
        _lines.Clear();
        foreach (var r in Database.Relationships)
        {
            var line = new Polyline { StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = true, Cursor = Cursors.Hand, ToolTip = Describe(r) };
            line.SetResourceReference(Shape.StrokeProperty, "Brush.TextMuted");
            var rel = r;
            line.MouseLeftButtonDown += (_, e) => { e.Handled = true; Select(rel); };
            var one = new TextBlock { Text = "1", FontSize = 13, FontWeight = FontWeights.Bold };
            var many = new TextBlock { Text = "∞", FontSize = 16, FontWeight = FontWeights.Bold };
            _canvas.Children.Add(line);
            _canvas.Children.Add(one);
            _canvas.Children.Add(many);
            _lines[r] = (line, one, many);
        }
        foreach (var t in Database.Tables)
        {
            var box = Box(t);
            var p = Positions[t.Name];
            Canvas.SetLeft(box, p.X);
            Canvas.SetTop(box, p.Y);
            _canvas.Children.Add(box);
            _boxes[t.Name] = box;
        }
        DrawLines();
        BuildList();
        Select(Selected);
    }

    private Border Box(DbTable t)
    {
        var sp = new StackPanel();
        var head = new Border { Height = HeaderHeight, CornerRadius = new CornerRadius(11, 11, 0, 0), Padding = new Thickness(12, 0, 8, 0), Cursor = Cursors.SizeAll, Background = Ui.Hex(t.Database.Color) };
        var hd = new DockPanel();
        var open = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(5), MinHeight = 24, MinWidth = 24, Content = Ui.Icon(Ic.Table, 13), Foreground = Brushes.White, ToolTip = $"Open {t.Name}", VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => MainWindow.Instance?.OpenTable(t);
        System.Windows.Automation.AutomationProperties.SetName(open, $"Open {t.Name}");
        DockPanel.SetDock(open, Dock.Right);
        hd.Children.Add(open);
        hd.Children.Add(new TextBlock { Text = t.Name, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Child = hd;
        string name = t.Name;
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { MainWindow.Instance?.OpenTable(t); return; }
            _dragging = name;
            var p = Positions[name];
            var m = e.GetPosition(_canvas);
            _dragOffset = new Point(m.X - p.X, m.Y - p.Y);
            _canvas.CaptureMouse();
            e.Handled = true;
        };
        sp.Children.Add(head);

        var fields = new StackPanel { Margin = new Thickness(0, 0, 0, BoxPadding) };
        foreach (var f in t.Fields)
        {
            bool linked = Database.Relationships.Any(r => (r.PrimaryTable == t.Name && r.PrimaryField == f.Name) || (r.RelatedTable == t.Name && r.RelatedField == f.Name));
            var row = new DockPanel { Height = FieldHeight, Margin = new Thickness(10, 0, 10, 0), ToolTip = $"{f.Name} · {f.TypeText}" };
            row.Children.Add(new Border
            {
                Width = 20, Child = f.PrimaryKey ? Ui.Icon(Ic.Key, 11, "Brush.Amber", filled: true) : null, VerticalAlignment = VerticalAlignment.Center,
            }.Also(b => DockPanel.SetDock(b, Dock.Left)));
            row.Children.Add(Ui.Icon(f.Glyph, 11, "Brush.TextMuted").Also(i => { DockPanel.SetDock(i, Dock.Right); i.Opacity = 0.7; }));
            row.Children.Add(Ui.Text(f.Name, size: 12.5, weight: linked || f.PrimaryKey ? FontWeights.SemiBold : FontWeights.Normal, brushKey: linked ? "Brush.Accent" : null));
            fields.Children.Add(row);
        }
        sp.Children.Add(fields);

        var box = new Border
        {
            Width = BoxWidth, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = sp,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.16, Direction = 270 },
        };
        box.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        box.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        System.Windows.Automation.AutomationProperties.SetName(box, t.Name);
        return box;
    }

    private double FieldY(string table, string field)
    {
        var t = Database.Table(table);
        int i = t?.IndexOf(field) ?? 0;
        return Positions[table].Y + HeaderHeight + Math.Max(0, i) * FieldHeight + FieldHeight / 2;
    }

    private void DrawLines()
    {
        double maxX = 0, maxY = 0;
        foreach (var t in Database.Tables)
        {
            var p = Positions[t.Name];
            maxX = Math.Max(maxX, p.X + BoxWidth);
            maxY = Math.Max(maxY, p.Y + HeaderHeight + t.Fields.Length * FieldHeight + BoxPadding);
        }
        _canvas.Width = maxX + 160;
        _canvas.Height = maxY + 160;

        foreach (var (r, (line, one, many)) in _lines)
        {
            if (!Positions.ContainsKey(r.PrimaryTable) || !Positions.ContainsKey(r.RelatedTable)) continue;
            var a = Positions[r.PrimaryTable];
            var b = Positions[r.RelatedTable];
            double ay = FieldY(r.PrimaryTable, r.PrimaryField), by = FieldY(r.RelatedTable, r.RelatedField);
            var points = new PointCollection();
            double ax, bx, aStub, bStub;
            if (a.X + BoxWidth + 24 <= b.X)            // primary on the left
            {
                ax = a.X + BoxWidth; bx = b.X; aStub = ax + 16; bStub = bx - 16;
                double mid = (aStub + bStub) / 2;
                points.Add(new Point(ax, ay)); points.Add(new Point(aStub, ay)); points.Add(new Point(mid, ay));
                points.Add(new Point(mid, by)); points.Add(new Point(bStub, by)); points.Add(new Point(bx, by));
                Place(one, ax + 5, ay - 20);
                Place(many, bx - 18, by - 22);
            }
            else if (b.X + BoxWidth + 24 <= a.X)       // primary on the right
            {
                ax = a.X; bx = b.X + BoxWidth; aStub = ax - 16; bStub = bx + 16;
                double mid = (aStub + bStub) / 2;
                points.Add(new Point(ax, ay)); points.Add(new Point(aStub, ay)); points.Add(new Point(mid, ay));
                points.Add(new Point(mid, by)); points.Add(new Point(bStub, by)); points.Add(new Point(bx, by));
                Place(one, ax - 13, ay - 20);
                Place(many, bx + 5, by - 22);
            }
            else                                        // overlapping: loop around the right side
            {
                ax = a.X + BoxWidth; bx = b.X + BoxWidth;
                double outX = Math.Max(ax, bx) + 34;
                points.Add(new Point(ax, ay)); points.Add(new Point(outX, ay)); points.Add(new Point(outX, by)); points.Add(new Point(bx, by));
                Place(one, ax + 5, ay - 20);
                Place(many, bx + 5, by - 22);
            }
            line.Points = points;
        }
    }

    private static void Place(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (_dragging == null || e.LeftButton != MouseButtonState.Pressed) return;
        var m = e.GetPosition(_canvas);
        MoveTable(_dragging, m.X - _dragOffset.X, m.Y - _dragOffset.Y);
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_dragging == null) return;
        _dragging = null;
        _canvas.ReleaseMouseCapture();
    }

    // ===== Side list =====

    public static string Describe(Relationship r) =>
        $"{r.PrimaryTable}.{r.PrimaryField} → {r.RelatedTable}.{r.RelatedField}\nOne-to-many" +
        (r.EnforceIntegrity ? " · referential integrity enforced" : "");

    private void BuildList()
    {
        _list.Children.Clear();
        _cards.Clear();
        var sp = _list;
        sp.Margin = new Thickness(18, 16, 18, 20);
        sp.Children.Add(Ui.Text(Database.Title, size: 15, weight: FontWeights.Bold));
        sp.Children.Add(Ui.Text($"{Database.TablesText} · {Database.Relationships.Length} relationships", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 2, 0, 14)));
        sp.Children.Add(new TextBlock { Text = "RELATIONSHIPS", Style = Ui.S("SectionLabel") });
        foreach (var r in Database.Relationships)
        {
            var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 0, 0, 10), Cursor = Cursors.Hand };
            card.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
            card.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            var c = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(Ui.Text(r.PrimaryTable, size: 13.5, weight: FontWeights.SemiBold));
            top.Children.Add(Ui.Text("  1 → ∞  ", size: 12.5, brushKey: "Brush.Accent", weight: FontWeights.SemiBold));
            top.Children.Add(Ui.Text(r.RelatedTable, size: 13.5, weight: FontWeights.SemiBold));
            c.Children.Add(top);
            c.Children.Add(Ui.Text($"{r.PrimaryField} = {r.RelatedField}", muted: true, size: 12));
            var flags = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            flags.Children.Add(Flag("Integrity", r.EnforceIntegrity));
            flags.Children.Add(Flag("Cascade update", r.CascadeUpdate));
            flags.Children.Add(Flag("Cascade delete", r.CascadeDelete));
            c.Children.Add(flags);
            card.Child = c;
            card.ToolTip = r.CascadeDelete ? $"Deleting a {r.PrimaryTable} record also deletes its {r.RelatedTable} records." : $"A {r.PrimaryTable} record can't be deleted while {r.RelatedTable} records use it.";
            var rel = r;
            card.MouseLeftButtonUp += (_, _) => Select(Selected == rel ? null : rel);
            card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Toaster.Soon("Editing relationships"); };
            _cards[r] = card;
            sp.Children.Add(card);
        }
        if (Database.Relationships.Length == 0) sp.Children.Add(Ui.Text("No relationships yet.", muted: true));

        var tip = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 0) };
        tip.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        var tipText = new StackPanel();
        tipText.Children.Add(Ui.Text("Tip", size: 12.5, weight: FontWeights.SemiBold, brushKey: "Brush.Accent"));
        tipText.Children.Add(Ui.Wrap("Drag a table by its title to move it. Double-click a title to open the table. Click a line or a card to see which fields it joins.", size: 12.5, lineHeight: 18));
        tip.Child = tipText;
        sp.Children.Add(tip);
    }

    private static FrameworkElement Flag(string text, bool on)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 2) };
        row.Children.Add(Ui.Icon(on ? Ic.Checked : Ic.Unchecked, 13, on ? "Brush.Accent" : "Brush.TextMuted", filled: on).Also(i => i.Margin = new Thickness(0, 0, 5, 0)));
        row.Children.Add(Ui.Text(text, size: 11.5, muted: !on));
        return row;
    }
}
