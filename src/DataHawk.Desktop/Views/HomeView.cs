using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views;

/// <summary>Home: greeting with quick actions, recent databases, recently changed tables, the objects that are
/// coming soon and templates. Uses the sample databases.</summary>
public sealed class HomeView : UserControl
{
    public HomeView()
    {
        var root = new StackPanel();
        root.Children.Add(Hero());

        root.Children.Add(SectionHeader("Recent databases", "All databases", () => MainWindow.Instance?.GoTo("databases")));
        var recent = SampleDatabases.Recent.Take(4).ToList();
        var cards = new UniformGrid { Columns = recent.Count, Margin = new Thickness(0, 0, -14, 22) };
        foreach (var d in recent) cards.Children.Add(DbCard(d).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
        root.Children.Add(cards);

        var mid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.Children.Add(RecentTables().At(0));
        mid.Children.Add(Objects().At(2));
        mid.Children.Add(TemplatesCard().At(4));
        root.Children.Add(mid);
        Content = root;
    }

    private static FrameworkElement Hero()
    {
        var hero = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(30, 26, 30, 26), Margin = new Thickness(0, 0, 0, 26) };
        hero.SetResourceReference(Border.BackgroundProperty, "Brush.Hero");
        var dock = new DockPanel();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(HeroAction(Ic.Add, "Blank database", () => Toaster.Soon("Creating a new database")));
        actions.Children.Add(HeroAction(Ic.FolderOpen, "Open", () => Toaster.Soon("Opening your own databases")));
        actions.Children.Add(HeroAction(Ic.Table, "Tables", () => MainWindow.Instance?.GoTo("tables")));
        actions.Children.Add(HeroAction(Ic.Relationships, "Relationships", () => MainWindow.Instance?.GoTo("relationships")));
        DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(actions);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        int hour = DateTime.Now.Hour;
        string greeting = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        var title = new TextBlock { Text = greeting, FontSize = 30, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText");
        text.Children.Add(title);
        var all = SampleDatabases.All;
        text.Children.Add(Ui.Text($"{DateTime.Now:dddd, MMMM d}", size: 14, brushKey: "Brush.HeroMuted").Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        text.Children.Add(Ui.Text($"{all.Length} sample databases · {all.Sum(d => d.Tables.Length)} tables · {all.Sum(d => d.RecordCount)} records", size: 13, brushKey: "Brush.HeroMuted").Also(t => t.Margin = new Thickness(0, 3, 0, 0)));
        dock.Children.Add(text);
        hero.Child = dock;
        return hero;
    }

    private static Button HeroAction(string glyph, string label, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Width = 112, Padding = new Thickness(8, 12, 8, 10), Margin = new Thickness(8, 0, 0, 0) };
        b.SetResourceReference(BackgroundProperty, "Brush.SidebarCard");
        var sp = new StackPanel();
        sp.Children.Add(Ui.Icon(glyph, 22, "Brush.Highlight").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Text(label, size: 12.5, brushKey: "Brush.HeroText").Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 7, 0, 0); }));
        b.Content = sp;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    private static DockPanel SectionHeader(string title, string? link, Action? onLink)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        if (link != null)
        {
            var b = new Button { Style = Ui.S("LinkButton"), Content = link };
            b.Click += (_, _) => onLink?.Invoke();
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        dock.Children.Add(new TextBlock { Text = title, Style = Ui.S("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        return dock;
    }

    /// <summary>A little picture of the database's first table: a colored header row and a few rows of cells.</summary>
    private static FrameworkElement MiniSheet(Database d)
    {
        var t = d.First;
        int cols = Math.Min(4, t.Fields.Length);
        var g = new Grid { Margin = new Thickness(14, 14, 14, 0) };
        for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 1 ? 1.6 : 1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        var head = new Border { Background = Ui.Hex(d.Color), CornerRadius = new CornerRadius(6, 6, 0, 0) };
        Grid.SetColumnSpan(head, cols);
        g.Children.Add(head);
        for (int c = 0; c < cols; c++)
            g.Children.Add(new TextBlock { Text = t.Fields[c].Name, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White, Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.At(c));
        for (int r = 0; r < 4 && r < t.RecordCount; r++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            line.SetResourceReference(Border.BackgroundProperty, r % 2 == 0 ? "Brush.Surface" : "Brush.Bg");
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.GridLine");
            Grid.SetColumnSpan(line, cols);
            g.Children.Add(line.At(0, r + 1));
            for (int c = 0; c < cols; c++)
                g.Children.Add(Ui.Text(Values.Show(t.Fields[c], t.Rows[r][c]), size: 9.5).Also(x => x.Margin = new Thickness(6, 0, 4, 0)).At(c, r + 1));
        }
        return g;
    }

    private static FrameworkElement DbCard(Database d)
    {
        var sp = new StackPanel();
        var preview = new Border { Height = 136, CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 14), Child = MiniSheet(d) };
        preview.SetResourceReference(Border.BackgroundProperty, "Brush.Canvas");
        sp.Children.Add(preview);

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        top.Children.Add(Ui.Dot(d.Color, 8).Also(x => { x.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(x, Dock.Left); }));
        if (d.Starred) top.Children.Add(Ui.Icon(Ic.Star, 13, "Brush.Amber", filled: true).Also(i => DockPanel.SetDock(i, Dock.Right)));
        top.Children.Add(Ui.Text(d.Template.Length > 0 ? d.Template : "Database", muted: true, size: 11.5));
        sp.Children.Add(top);
        sp.Children.Add(Ui.Text(d.Title, size: 14.5, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Text(d.FileName, muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 2, 0, 10)));
        var foot = new DockPanel();
        foot.Children.Add(Ui.Text(When.Ago(d.LastOpened), muted: true, size: 11.5).Also(t => DockPanel.SetDock(t, Dock.Right)));
        foot.Children.Add(Ui.Text($"{d.TablesText} · {d.RecordCount} records", size: 11.5, brushKey: "Brush.Accent"));
        sp.Children.Add(foot);

        var button = new Button { Style = Ui.S("CardButton"), Content = new Border { Style = Ui.S("Card"), Padding = new Thickness(14, 14, 14, 14), Child = sp }, ToolTip = d.Description };
        button.Click += (_, _) => MainWindow.Instance?.OpenDatabase(d);
        System.Windows.Automation.AutomationProperties.SetName(button, d.Title);
        return button;
    }

    private static Button Row(string glyph, string glyphBrush, string title, string subtitle, string right, Action click, string? rightBrush = null, bool filled = false)
    {
        var b = new Button { Style = Ui.S("BaseButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, -10, 0) };
        var row = new DockPanel();
        row.Children.Add(Ui.Icon(glyph, 16, glyphBrush, filled).Also(i => { i.Margin = new Thickness(0, 0, 11, 0); DockPanel.SetDock(i, Dock.Left); }));
        row.Children.Add(Ui.Text(right, muted: rightBrush == null, size: 12, brushKey: rightBrush).Also(x => { x.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); }));
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5));
        texts.Children.Add(Ui.Text(subtitle, muted: true, size: 11.5));
        row.Children.Add(texts);
        b.Content = row;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    private static FrameworkElement RecentTables()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.History, "Recently changed tables"));
        foreach (var t in SampleDatabases.All.SelectMany(d => d.Tables).OrderByDescending(t => t.Modified).Take(5))
        {
            var target = t;
            sp.Children.Add(Row(Ic.Table, "Brush.Accent", t.Name, $"{t.Database.Title} · {t.RecordCountText}", When.Ago(t.Modified), () => MainWindow.Instance?.OpenTable(target)));
        }
        return Ui.Card(sp);
    }

    private static FrameworkElement Objects()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Apps, "Queries, forms and reports", "SOON"));
        foreach (var kind in new[] { ObjectKind.Query, ObjectKind.Form, ObjectKind.Report, ObjectKind.Macro })
        {
            var objects = SampleDatabases.All.SelectMany(d => d.ObjectsOf(kind)).ToList();
            var module = ModuleCatalog.Find(ModuleCatalog.KeyFor(kind))!;
            string example = objects.Count > 0 ? string.Join(", ", objects.Take(2).Select(o => o.Name)) : "";
            sp.Children.Add(Row(WorkspaceView.GlyphFor(kind), "Brush.Accent", module.Title, example, $"{objects.Count} saved", () => MainWindow.Instance?.GoTo(module.Key)));
        }
        return Ui.Card(sp);
    }

    private static FrameworkElement TemplatesCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Sparkle, "Templates", null, new Button { Style = Ui.S("LinkButton"), Content = "See all" }
            .Also(b => b.Click += (_, _) => MainWindow.Instance?.GoTo("databases"))));
        foreach (var (name, glyph, description) in DatabasesView.Templates.Skip(1).Take(4))
        {
            string feature = $"The {name} template";
            sp.Children.Add(Row(glyph, "Brush.Accent", name, description, "Soon", () => Toaster.Soon(feature)));
        }
        return Ui.Card(sp);
    }
}
