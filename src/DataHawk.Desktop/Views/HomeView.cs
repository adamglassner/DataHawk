using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>Shared page pieces: a title with actions, tiles and lists.</summary>
public static class PagePart
{
    public static FrameworkElement Header(string title, string? subtitle, params UIElement[] actions)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var a in actions) { if (a is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(a); }
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = title, Style = Ui.S("PageTitle"), TextTrimming = TextTrimming.CharacterEllipsis });
        if (subtitle != null) left.Children.Add(Ui.Wrap(subtitle, muted: true, size: 14).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        dock.Children.Add(left);
        return dock;
    }

    public static Button Action(string label, string glyph, Action click, bool primary = false) =>
        Ui.LabeledButton(label, glyph, click, primary ? "PrimaryButton" : "GhostButton");

    /// <summary>A clickable card with an icon tile, a title and a line of text.</summary>
    public static Button Tile(string glyph, string title, string text, Action click, string? color = null, double width = 260)
    {
        var b = new Button { Style = Ui.S("CardButton"), Width = width, Margin = new Thickness(0, 0, 14, 14), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var sp = new StackPanel();
        var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        if (color != null) tile.Background = Ui.Hex(color); else tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(glyph, 18, color != null ? null : "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; if (color != null) i.Foreground = System.Windows.Media.Brushes.White; });
        sp.Children.Add(tile);
        sp.Children.Add(Ui.Text(title, size: 14.5, weight: FontWeights.SemiBold).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
        sp.Children.Add(Ui.Wrap(text, muted: true, size: 12.5, lineHeight: 18).Also(t => { t.Margin = new Thickness(0, 4, 0, 0); t.MaxHeight = 54; }));
        b.Content = Ui.Card(sp, new Thickness(18, 16, 18, 16)).Also(c => c.MinHeight = 150);
        b.Click += (_, _) => DocumentEditor.Guard(click);
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    public static FrameworkElement Section(string title, UIElement? right = null)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 8, 0, 12) };
        if (right != null) { DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right); }
        dock.Children.Add(new TextBlock { Text = title, Style = Ui.S("SectionLabel"), VerticalAlignment = VerticalAlignment.Center });
        return dock;
    }

    /// <summary>A list row with an icon, title, detail and optional buttons.</summary>
    public static Button Row(string glyph, string title, string detail, Action click, params UIElement[] right)
    {
        var b = new Button { Style = Ui.S("RowButton"), Padding = new Thickness(14, 10, 10, 10), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var dock = new DockPanel();
        var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var x in right) r.Children.Add(x);
        DockPanel.SetDock(r, Dock.Right);
        dock.Children.Add(r);
        dock.Children.Add(Ui.Icon(glyph, 16, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 14, 0); i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); }));
        var t = new StackPanel();
        t.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold).Also(x => x.TextTrimming = TextTrimming.CharacterEllipsis));
        if (detail.Length > 0) t.Children.Add(Ui.Text(detail, muted: true, size: 12).Also(x => x.TextTrimming = TextTrimming.CharacterEllipsis));
        dock.Children.Add(t);
        b.Content = dock;
        b.Click += (_, e) => { if (e.OriginalSource is Button ob && ob != b) return; DocumentEditor.Guard(click); };
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    public static FrameworkElement Templates(MainWindow main, int take = 99)
    {
        var wrap = new WrapPanel();
        foreach (var t in Models.Templates.All.Take(take))
        {
            var template = t;
            wrap.Children.Add(Tile(t.Glyph, t.Name, t.Description, () => main.NewDatabase(template), t.Name == "Blank database" ? null : t.Color, 232));
        }
        return wrap;
    }

    public static FrameworkElement Recent(MainWindow main, int take = 8)
    {
        var sp = new StackPanel();
        var files = App.Settings.RecentFiles.OrderByDescending(r => r.Pinned).ThenByDescending(r => r.Opened).Take(take).ToList();
        if (files.Count == 0) sp.Children.Add(Ui.Text("Databases you open show up here.", muted: true).Also(t => t.Margin = new Thickness(4, 0, 0, 8)));
        foreach (var f in files)
        {
            var file = f;
            bool exists = f.Exists;
            var pin = Ui.IconAction(f.Pinned ? Ic.Pin : Ic.Pin, f.Pinned ? "Unpin" : "Pin to the top", () => { file.Pinned = !file.Pinned; App.Settings.Save(); main.RefreshPage(); }, 12);
            if (!f.Pinned) pin.Opacity = 0.45;
            var folder = Ui.IconAction(Ic.FolderOpen, "Show in folder", () => FileActions.Reveal(file.Path), 12);
            var remove = Ui.IconAction(Ic.Dismiss, "Remove from the list", () => { App.Settings.RecentFiles.Remove(file); App.Settings.Save(); main.RefreshPage(); }, 11);
            string detail = exists ? $"{Path.GetDirectoryName(f.Path)}  ·  {ToolText.Size(new FileInfo(f.Path).Length)}  ·  opened {When.Ago(f.Opened).ToLowerInvariant()}" : "Not found. It may have been moved or deleted.";
            var row = Row(exists ? Ic.Database : Ic.Warning, f.Title, detail, () => main.OpenDatabase(file.Path), pin, folder, remove);
            if (!exists) row.Opacity = 0.6;
            sp.Children.Add(row);
        }
        return Ui.Card(sp, new Thickness(6, 4, 6, 4));
    }
}

/// <summary>Home: the open database at a glance, or a welcome with templates and recent databases.</summary>
public sealed class HomeView : UserControl
{
    public HomeView(MainWindow main)
    {
        var db = main.Db;
        var sp = new StackPanel();
        if (db == null)
        {
            sp.Children.Add(PagePart.Header("Welcome to DataHawk", "Build databases with tables, queries, forms, reports, macros and code, like Microsoft Access, in files you own (.dhdb).",
                PagePart.Action("Open…", Ic.FolderOpen, () => main.OpenDatabaseDialog()),
                PagePart.Action("Blank database", Ic.Add, () => main.NewDatabase(Models.Templates.All[0]), primary: true)));
            sp.Children.Add(PagePart.Section("START FROM A TEMPLATE"));
            sp.Children.Add(PagePart.Templates(main));
            sp.Children.Add(PagePart.Section("RECENT", Ui.LabeledButton("All databases", Ic.ChevronRight, () => main.GoTo("databases"), "LinkButton")));
            sp.Children.Add(PagePart.Recent(main, 6));
            Content = sp;
            return;
        }
        string detail = $"{db.FilePath}  ·  {ToolText.Size(db.FileSize)}" + (db.Encrypted ? "  ·  encrypted" : "") + (Services.Tools.IsSplit(db) ? "  ·  split (front end)" : "");
        sp.Children.Add(PagePart.Header(db.Title, detail,
            PagePart.Action("Close database", Ic.Dismiss, () => main.CloseDatabase()),
            PagePart.Action("Open workspace", Ic.Table, () => main.GoTo("workspace"), primary: true)));
        var tiles = new WrapPanel();
        void Count(ObjectKind kind, string key)
        {
            int n = kind == ObjectKind.Table ? db.Tables.Count : db.ObjectsOf(kind).Count();
            string extra = kind == ObjectKind.Table ? $"{db.Tables.Sum(t => t.RowCount):#,##0} records" : n == 0 ? "None yet" : string.Join(", ", db.ObjectsOf(kind).Take(3).Select(o => o.Name));
            tiles.Children.Add(PagePart.Tile(Glyphs.For(kind), $"{n} {(n == 1 ? Glyphs.Singular(kind) : Glyphs.Plural(kind).ToLowerInvariant())}", extra, () => main.GoTo(key), width: 200));
        }
        Count(ObjectKind.Table, "workspace");
        Count(ObjectKind.Query, "queries");
        Count(ObjectKind.Form, "forms");
        Count(ObjectKind.Report, "reports");
        Count(ObjectKind.Macro, "macros");
        Count(ObjectKind.Module, "modules");
        sp.Children.Add(tiles);

        var two = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        two.ColumnDefinitions.Add(new ColumnDefinition());
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        two.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        left.Children.Add(PagePart.Section("CREATE"));
        var create = new StackPanel();
        create.Children.Add(PagePart.Row(Ic.TableAdd, "Table", "Design the fields, then type in records", () => main.NewTable()));
        create.Children.Add(PagePart.Row(Ic.Query, "Query", "Pick records, join tables, total and change data", () => main.NewQuery()));
        create.Children.Add(PagePart.Row(Ic.Form, "Form", "A screen for entering records, made for you", () => main.NewForm()));
        create.Children.Add(PagePart.Row(Ic.Report, "Report", "Grouped, totalled pages to print or save as PDF", () => main.NewReport(null)));
        create.Children.Add(PagePart.Row(Ic.Import, "Import data", "From Excel, CSV, JSON, XML, Access or another database", () => main.GoTo("external")));
        left.Children.Add(Ui.Card(create, new Thickness(6, 4, 6, 4)));
        two.Children.Add(left.At(0));
        var right = new StackPanel();
        right.Children.Add(PagePart.Section("RECENTLY CHANGED"));
        var recent = new StackPanel();
        var changed = db.Objects.OrderByDescending(o => o.Modified).Take(4).Select(o => (o.Kind, o.Name, o.Modified))
            .Concat(db.Tables.Where(t => t.Modified > DateTime.MinValue).OrderByDescending(t => t.Modified).Take(3).Select(t => (Kind: ObjectKind.Table, t.Name, t.Modified)))
            .OrderByDescending(x => x.Modified).Take(6).ToList();
        if (changed.Count == 0) recent.Children.Add(Ui.Text("Nothing yet.", muted: true).Also(t => t.Margin = new Thickness(14, 10, 14, 10)));
        foreach (var (kind, name, modified) in changed)
            recent.Children.Add(PagePart.Row(Glyphs.For(kind), name, $"{Glyphs.Singular(kind)}  ·  changed {When.Ago(modified).ToLowerInvariant()}", () => main.OpenObject(kind, name)));
        right.Children.Add(Ui.Card(recent, new Thickness(6, 4, 6, 4)));
        two.Children.Add(right.At(2));
        sp.Children.Add(two);
        sp.Children.Add(PagePart.Section("OTHER DATABASES", Ui.LabeledButton("All databases", Ic.ChevronRight, () => main.GoTo("databases"), "LinkButton")).Also(s => s.Margin = new Thickness(0, 26, 0, 12)));
        sp.Children.Add(PagePart.Recent(main, 4));
        Content = sp;
    }
}

/// <summary>Every database you've opened, and the templates.</summary>
public sealed class DatabasesView : UserControl
{
    public DatabasesView(MainWindow main)
    {
        var sp = new StackPanel();
        sp.Children.Add(PagePart.Header("Databases", "Open a database file, start a new one, or pick up where you left off.",
            PagePart.Action("Open…", Ic.FolderOpen, () => main.OpenDatabaseDialog()),
            PagePart.Action("Blank database", Ic.Add, () => main.NewDatabase(Models.Templates.All[0]), primary: true)));
        sp.Children.Add(PagePart.Section("RECENT AND PINNED"));
        sp.Children.Add(PagePart.Recent(main, 25));
        sp.Children.Add(PagePart.Section("TEMPLATES").Also(s => s.Margin = new Thickness(0, 26, 0, 12)));
        sp.Children.Add(PagePart.Templates(main));
        sp.Children.Add(Ui.Wrap("DataHawk databases are single .dhdb files (SQLite inside, so other tools can read them too). DataHawk also opens .db and .sqlite files, and imports Access .accdb and .mdb databases from External Data.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        Content = sp;
    }
}

/// <summary>Shown on pages that need a database when none is open.</summary>
public sealed class NoDatabaseView : UserControl
{
    public NoDatabaseView(MainWindow main, ModuleInfo module)
    {
        var sp = new StackPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0) };
        sp.Children.Add(Ui.Icon(module.Glyph, 40, "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 14); }));
        sp.Children.Add(Ui.Text(module.Title, size: 22, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); }));
        sp.Children.Add(Ui.Wrap(module.Tagline + " Open or create a database first.", muted: true, lineHeight: 20).Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 8, 0, 20); }));
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(PagePart.Action("Open…", Ic.FolderOpen, () => main.OpenDatabaseDialog()));
        row.Children.Add(PagePart.Action("New database", Ic.Add, () => main.GoTo("databases"), primary: true).Also(b => b.Margin = new Thickness(8, 0, 0, 0)));
        sp.Children.Add(row);
        var recent = App.Settings.RecentFiles.Where(r => r.Exists).Take(4).ToList();
        if (recent.Count > 0)
        {
            sp.Children.Add(PagePart.Section("RECENT").Also(s => s.Margin = new Thickness(0, 30, 0, 10)));
            sp.Children.Add(PagePart.Recent(main, 4));
        }
        Content = sp;
    }
}
