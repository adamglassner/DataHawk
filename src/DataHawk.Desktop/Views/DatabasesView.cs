using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views;

public enum DbFilter { All, Recent, Starred, Shared }

/// <summary>Every sample database as a list with working filters (click one to open it), plus templates for new
/// databases. Opening your own files and creating databases are coming soon.</summary>
public sealed class DatabasesView : UserControl
{
    public DbFilter Filter { get; private set; } = DbFilter.All;
    public int RowCount { get; private set; }

    private readonly UniformGrid _kpis = new() { Rows = 1, Margin = new Thickness(0, 0, -14, 18) };
    private readonly StackPanel _rows = new();
    private readonly Dictionary<DbFilter, RadioButton> _chips = [];
    private bool _refreshing;

    private static readonly (string Title, double Width)[] Columns =
    [
        ("Name", -2.6), ("Tables", 76), ("Records", 86), ("Size", 84), ("Opened", 150), ("Template", 120), ("", 48),
    ];

    public static readonly (string Name, string Glyph, string Description)[] Templates =
    [
        ("Blank database", Ic.Database, "Start from nothing and add your own tables"),
        ("Contacts", Ic.People, "People, companies, phone numbers and notes"),
        ("Orders", Ic.Money, "Customers, products, orders and invoices"),
        ("Events", Ic.Calendar, "Events, attendees and sign-ups"),
        ("Asset tracking", Ic.Tag, "Equipment, where it is, who has it and its value"),
        ("Tasks & issues", Ic.Check, "Tasks or issues with owners, status and due dates"),
        ("Students", Ic.Person, "Students, classes, grades and attendance"),
        ("Recipes", Ic.Document, "Recipes, ingredients and meal plans"),
    ];

    public static string Label(DbFilter f) => f switch
    {
        DbFilter.All => "All databases",
        DbFilter.Recent => "Opened this week",
        DbFilter.Starred => "Starred",
        _ => "Shared",
    };

    public static bool Matches(Database d, DbFilter f) => f switch
    {
        DbFilter.All => true,
        DbFilter.Recent => d.LastOpened >= DateTime.Now.AddDays(-7),
        DbFilter.Starred => d.Starred,
        _ => d.Shared,
    };

    public DatabasesView()
    {
        var root = new StackPanel();
        root.Children.Add(Header());
        root.Children.Add(_kpis);
        root.Children.Add(Filters());
        var table = new StackPanel();
        table.Children.Add(TableHeader());
        table.Children.Add(_rows);
        root.Children.Add(new Border { Style = Ui.S("Card"), Padding = new Thickness(0, 0, 0, 6), ClipToBounds = true, Child = table });
        root.Children.Add(TemplatesSection());
        Content = root;
        BuildKpis();
        Refresh();
    }

    public void SetFilter(DbFilter filter)
    {
        Filter = filter;
        if (_chips.TryGetValue(filter, out var rb)) rb.IsChecked = true;
        Refresh();
    }

    private static FrameworkElement Header()
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Ui.SoonButton("Opening your own databases", Ic.FolderOpen, "Open").Also(b => b.Margin = new Thickness(0, 0, 8, 0)));
        buttons.Children.Add(Ui.SoonButton("Creating a new database", Ic.Add, "Blank database", "PrimaryButton"));
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);

        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.FolderOpen, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = "Databases", Style = Ui.S("PageTitle") });
        titleRow.Children.Add(Ui.Pill("PREVIEW").Also(p => p.Margin = new Thickness(12, 0, 0, 0)));
        titles.Children.Add(titleRow);
        titles.Children.Add(new TextBlock { Text = "Every database you've opened. Click one to open its tables.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        return header;
    }

    private void BuildKpis()
    {
        var dbs = SampleDatabases.All;
        Kpi("Databases", dbs.Length.ToString(), null);
        Kpi("Tables", dbs.Sum(d => d.Tables.Length).ToString(), null);
        Kpi("Records", dbs.Sum(d => d.RecordCount).ToString("#,##0"), "Brush.Accent");
        Kpi("Relationships", dbs.Sum(d => d.Relationships.Length).ToString(), null);
    }

    private void Kpi(string label, string value, string? brush)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Style = Ui.S("Muted"), FontSize = 13 });
        var number = new TextBlock { Text = value, Style = Ui.S("BigNumber") };
        if (brush != null) number.SetResourceReference(TextBlock.ForegroundProperty, brush);
        sp.Children.Add(number);
        _kpis.Children.Add(Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
    }

    private FrameworkElement Filters()
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var f in Enum.GetValues<DbFilter>())
        {
            int count = SampleDatabases.All.Count(d => Matches(d, f));
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = Label(f), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = count.ToString(), Opacity = 0.65, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = content, GroupName = "DbFilter" + GetHashCode(), IsChecked = f == Filter };
            var filter = f;
            rb.Checked += (_, _) => { if (!_refreshing) { Filter = filter; Refresh(); } };
            System.Windows.Automation.AutomationProperties.SetName(rb, Label(f));
            _chips[f] = rb;
            wrap.Children.Add(rb);
        }
        return wrap;
    }

    private static Grid ColumnGrid()
    {
        var g = new Grid();
        foreach (var (_, w) in Columns)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : new GridLength(w) });
        return g;
    }

    private static FrameworkElement TableHeader()
    {
        var border = new Border { CornerRadius = new CornerRadius(14, 14, 0, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        var g = ColumnGrid();
        for (int i = 0; i < Columns.Length; i++)
        {
            var t = Ui.Text(Columns[i].Title.ToUpperInvariant(), muted: true, size: 11, weight: FontWeights.SemiBold);
            t.Margin = new Thickness(i == 0 ? 20 : 8, 12, 8, 12);
            g.Children.Add(t.At(i));
        }
        border.Child = g;
        return border;
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            _rows.Children.Clear();
            RowCount = 0;
            foreach (var d in SampleDatabases.Recent.Where(d => Matches(d, Filter)))
            {
                _rows.Children.Add(Row(d));
                RowCount++;
            }
            if (RowCount == 0)
            {
                var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 40) };
                empty.Children.Add(Ui.Icon(Ic.Database, 26, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
                empty.Children.Add(Ui.Text("No databases here", size: 15, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 8, 0, 0); }));
                _rows.Children.Add(empty);
            }
        }
        finally { _refreshing = false; }
    }

    private static FrameworkElement Row(Database d)
    {
        var g = ColumnGrid();
        var name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(Ui.Icon(Ic.Database, 20, null, filled: true).Also(i => { i.Foreground = Ui.Hex(d.Color); i.Margin = new Thickness(0, 0, 12, 0); }));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(d.Title, size: 13.5, weight: FontWeights.SemiBold));
        var sub = new StackPanel { Orientation = Orientation.Horizontal };
        sub.Children.Add(Ui.Text(d.FileName, muted: true, size: 11.5));
        if (d.Shared) sub.Children.Add(Ui.Icon(Ic.People, 12, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(8, 0, 0, 0); i.ToolTip = "Shared"; }));
        texts.Children.Add(sub);
        name.Children.Add(texts);
        g.Children.Add(name.At(0));

        g.Children.Add(Cell(d.Tables.Length.ToString()).At(1));
        g.Children.Add(Cell(d.RecordCount.ToString("#,##0")).At(2));
        g.Children.Add(Cell(d.SizeText).At(3));
        g.Children.Add(Cell(When.Ago(d.LastOpened)).At(4));
        g.Children.Add(Cell(d.Template.Length > 0 ? d.Template : "—", muted: d.Template.Length == 0).At(5));
        g.Children.Add(Ui.Icon(Ic.Star, 15, d.Starred ? "Brush.Amber" : "Brush.Skeleton", filled: d.Starred).Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.ToolTip = d.Starred ? "Starred" : "Not starred"; }).At(6));

        var b = new Button { Style = Ui.S("RowButton"), Content = g, MinHeight = 56, Padding = new Thickness(0, 6, 0, 6), ToolTip = $"{d.Description}\nOpen {d.FileName}" };
        b.Click += (_, _) => MainWindow.Instance?.OpenDatabase(d);
        System.Windows.Automation.AutomationProperties.SetName(b, d.Title);
        return b;
    }

    private static TextBlock Cell(string text, bool muted = false) => Ui.Text(text, muted, size: 12.5).Also(t => t.Margin = new Thickness(8, 0, 8, 0));

    private static FrameworkElement TemplatesSection()
    {
        var sp = new StackPanel { Margin = new Thickness(0, 26, 0, 0) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock { Text = "Start from a template", Style = Ui.S("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Ui.Pill().Also(p => p.Margin = new Thickness(10, 0, 0, 0)));
        sp.Children.Add(head);
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -14, 0) };
        foreach (var (title, glyph, description) in Templates)
        {
            var c = new StackPanel();
            var tile = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
            tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
            tile.Child = Ui.Icon(glyph, 19, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
            c.Children.Add(tile);
            c.Children.Add(Ui.Text(title, size: 14, weight: FontWeights.SemiBold));
            c.Children.Add(Ui.Wrap(description, muted: true, size: 12.5, lineHeight: 17).Also(t => t.Margin = new Thickness(0, 3, 0, 0)));
            var b = new Button { Style = Ui.S("CardButton"), Content = new Border { Style = Ui.S("Card"), Padding = new Thickness(16), Child = c, MinHeight = 150 }, Margin = new Thickness(0, 0, 14, 14), Tag = $"The {title} template" };
            if (title == "Blank database") b.Tag = "Creating a new database";
            b.Click += (s, _) => Toaster.Soon(s);
            System.Windows.Automation.AutomationProperties.SetName(b, title);
            grid.Children.Add(b);
        }
        sp.Children.Add(grid);
        return sp;
    }
}
