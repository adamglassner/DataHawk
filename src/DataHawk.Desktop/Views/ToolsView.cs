using System.IO;
using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>Database Tools: compact and repair, encrypt, back up, split, analyzers, the documenter and dependencies.</summary>
public sealed class ToolsView : UserControl
{
    private readonly MainWindow _main;
    private readonly DhDatabase _db;
    private readonly StackPanel _results = new();

    public ToolsView(MainWindow main, DhDatabase db)
    {
        _main = main;
        _db = db;
        var sp = new StackPanel();
        sp.Children.Add(PagePart.Header("Database Tools", $"{db.FileName}  ·  {ToolText.Size(db.FileSize)}  ·  {(db.Encrypted ? "encrypted" : "not encrypted")}" + (Services.Tools.IsSplit(db) ? "  ·  split" : "")));
        sp.Children.Add(PagePart.Section("MAINTENANCE"));
        var w1 = new WrapPanel();
        w1.Children.Add(PagePart.Tile(Ic.Compact, "Compact & Repair", "Check the file for damage, rebuild the indexes and give back unused space.", Compact, width: 232));
        w1.Children.Add(PagePart.Tile(Ic.Archive, "Back up", "Save a dated copy of the whole database.", Backup, width: 232));
        w1.Children.Add(PagePart.Tile(db.Encrypted ? Ic.Unlock : Ic.Lock, db.Encrypted ? "Change or remove password" : "Encrypt with a password", db.Encrypted ? "The file is encrypted. Change its password or decrypt it." : "Scramble the file so it can only be opened with the password (AES-256).", Password, width: 232));
        w1.Children.Add(PagePart.Tile(Ic.Split, "Split database", Services.Tools.IsSplit(db) ? "Already split. The tables are in the back end." : "Move the tables into a back-end file for a shared drive; keep forms and reports here.", Split, width: 232));
        sp.Children.Add(w1);
        sp.Children.Add(PagePart.Section("ANALYZE").Also(s => s.Margin = new Thickness(0, 12, 0, 12)));
        var w2 = new WrapPanel();
        w2.Children.Add(PagePart.Tile(Ic.TableSearch, "Analyze Table", "Find repeated values that should be their own table, missing keys and other design issues.", () => ShowSuggestions("Table analyzer", Services.Tools.AnalyzeTables(_db)), width: 232));
        w2.Children.Add(PagePart.Tile(Ic.DataUsage, "Analyze Performance", "Find fields to index, missing relationships and slow queries.", () => ShowSuggestions("Performance analyzer", Services.Tools.AnalyzePerformance(_db)), width: 232));
        w2.Children.Add(PagePart.Tile(Ic.DocSearch, "Database Documenter", "A report of every table, field, index, relationship and object.", Document, width: 232));
        w2.Children.Add(PagePart.Tile(Ic.Branch, "Object Dependencies", "Which objects use a table or query, and what each object uses.", Dependencies, width: 232));
        sp.Children.Add(w2);
        sp.Children.Add(PagePart.Section("MACROS AND CODE").Also(s => s.Margin = new Thickness(0, 12, 0, 12)));
        var w3 = new WrapPanel();
        w3.Children.Add(PagePart.Tile(Ic.Play, "Run AutoExec", db.Object(ObjectKind.Macro, "AutoExec") != null ? "Run the AutoExec macro now." : "This database has no AutoExec macro.", () => { if (db.Object(ObjectKind.Macro, "AutoExec") != null) _main.RunMacro("AutoExec"); }, width: 232));
        w3.Children.Add(PagePart.Tile(Ic.Refresh, "Reinstall data macros", Macros.DataMacroProblems.Count > 0 ? $"{Macros.DataMacroProblems.Count} data macro problem(s)." : "Rebuild the triggers for every data macro.", () => { Macros.InstallDataMacros(_db); Toaster.Show(Macros.DataMacroProblems.Count == 0 ? "Data macros are installed." : Macros.DataMacroProblems[0]); _main.RefreshPage(); }, width: 232));
        w3.Children.Add(PagePart.Tile(Ic.Console, "Immediate window", "Try HawkBasic statements and see Debug.Print output.", () => _main.OpenImmediate(), width: 232));
        w3.Children.Add(PagePart.Tile(Ic.Code, "Run SQL", "Type any SQL statement and run it against this database.", RunSql, width: 232));
        sp.Children.Add(w3);
        sp.Children.Add(_results);
        Content = sp;
    }

    private void Compact()
    {
        _main.CloseAllTabs(ask: true);
        if (_main.Tabs.Count > 0) return;
        var (before, after, problems) = _db.CompactAndRepair();
        _db.RaiseChanged();
        HawkDialog.Info("Compact & Repair finished", $"{ToolText.Size(before)} → {ToolText.Size(after)}." + (problems.Count == 0 ? " No problems found." : "\n\nProblems found:\n" + string.Join("\n", problems.Take(8))), problems.Count == 0 ? Ic.CheckCircle : Ic.Warning);
        _main.RefreshPage();
    }

    private void Backup()
    {
        string suggestion = $"{_db.Title}_{DateTime.Now:yyyy-MM-dd}{Path.GetExtension(_db.FilePath)}";
        string? path = FileActions.PickSavePath(suggestion, DhDatabase.SaveFilter, "Back up the database");
        if (path == null) return;
        _db.Backup(path);
        Toaster.Show($"Backed up to {Path.GetFileName(path)}.");
    }

    private void Password()
    {
        if (!_db.Encrypted)
        {
            var a = new PasswordBox { MinWidth = 300 };
            var b = new PasswordBox { MinWidth = 300 };
            var err = Ui.Wrap("", size: 12.5);
            err.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
            var body = new StackPanel();
            body.Children.Add(HawkDialog.Field("Password", a));
            body.Children.Add(HawkDialog.Field("Type it again", b));
            body.Children.Add(Ui.Wrap("If you forget it, the database can't be opened. DataHawk can't recover it.", muted: true, size: 12.5));
            body.Children.Add(err);
            if (!HawkDialog.Form("Encrypt with a password", null, body, "Encrypt", Ic.Lock, () =>
            {
                err.Text = a.Password.Length < 4 ? "Use at least 4 characters." : a.Password != b.Password ? "The passwords don't match." : "";
                return err.Text.Length == 0;
            })) return;
            _main.CloseAllTabs(ask: true);
            if (_main.Tabs.Count > 0) return;
            _db.SetPassword(a.Password);
            Toaster.Show("The database is encrypted.");
        }
        else
        {
            var choice = HawkDialog.Choose("Database password", "Change the password, or remove it so the file opens without one?", ["Cancel", "Remove password", "Change password"], 2, 0, Ic.Lock);
            if (choice <= 0) return;
            string? current = HawkDialog.Password("Current password", "Type the database's password to confirm.", null, "OK");
            if (current == null) return;
            if (current != _db.Password) { HawkDialog.Error("That isn't the password", "The database wasn't changed."); return; }
            string? next = null;
            if (choice == 2)
            {
                next = HawkDialog.Password("New password", "Type the new password.", null, "Change");
                if (string.IsNullOrEmpty(next)) return;
            }
            _main.CloseAllTabs(ask: true);
            if (_main.Tabs.Count > 0) return;
            _db.SetPassword(next ?? "");
            Toaster.Show(next == null ? "The password was removed." : "The password was changed.");
        }
        _main.RefreshPage();
    }

    private void Split()
    {
        if (Services.Tools.IsSplit(_db)) { HawkDialog.Info("Already split", "The tables are in " + _db.Links.First(l => l.IsBackEnd).Source + "."); return; }
        if (!SelfTest.IsRunning && !HawkDialog.Confirm("Split this database?", "The tables move into a new back-end file (put it on a shared drive). This file keeps the queries, forms, reports, macros and modules, linked to the back end. Back up first if you're unsure.", "Choose the back end…", glyph: Ic.Split)) return;
        string? path = FileActions.PickSavePath($"{_db.Title}_be{DhDatabase.Extension}", DhDatabase.SaveFilter, "Save the back end as");
        if (path == null) return;
        _main.CloseAllTabs(ask: true);
        if (_main.Tabs.Count > 0) return;
        Services.Tools.Split(_db, path);
        _db.RaiseChanged();
        HawkDialog.Info("The database is split", $"The tables are now in {Path.GetFileName(path)}. Give each person a copy of this front end; everyone shares the back end.", Ic.CheckCircle);
        _main.RefreshPage();
    }

    private void ShowSuggestions(string title, List<Suggestion> list)
    {
        _results.Children.Clear();
        _results.Children.Add(PagePart.Section(title.ToUpperInvariant()).Also(s => s.Margin = new Thickness(0, 18, 0, 12)));
        var card = new StackPanel();
        if (list.Count == 0) card.Children.Add(Ui.Text("Nothing to suggest. The design looks good.", muted: true).Also(t => t.Margin = new Thickness(14, 12, 14, 12)));
        foreach (var s in list)
        {
            var sugg = s;
            var buttons = new List<UIElement>();
            if (s.Fix != null)
                buttons.Add(Ui.LabeledButton(s.FixLabel.Length > 0 ? s.FixLabel : "Fix it", Ic.Wand, () => { sugg.Fix!(); _db.Load(); _db.RaiseChanged(); Toaster.Show("Done."); ShowSuggestions(title, title.StartsWith("Table") ? Services.Tools.AnalyzeTables(_db) : Services.Tools.AnalyzePerformance(_db)); }, "GhostButton"));
            string glyph = s.Severity switch { "Problem" => Ic.ErrorCircle, "Suggestion" => Ic.Lightning, _ => Ic.Info };
            card.Children.Add(PagePart.Row(glyph, s.Title, s.Detail, () => { }, buttons.ToArray()));
        }
        _results.Children.Add(Ui.Card(card, new Thickness(6, 4, 6, 4)));
        Dispatcher.BeginInvoke(() => _results.BringIntoView());
    }

    private void Document()
    {
        string html = Services.Tools.Document(_db);
        string? path = FileActions.PickSavePath($"{_db.Title} documentation.html", "Web page (*.html)|*.html", "Save the documentation");
        if (path == null) return;
        File.WriteAllText(path, html, System.Text.Encoding.UTF8);
        Toaster.Show($"Saved {Path.GetFileName(path)}.");
        if (!SelfTest.IsRunning) FileActions.Open(path);
    }

    private void Dependencies()
    {
        var items = new List<(ObjectKind, string)>();
        items.AddRange(_db.Tables.Select(t => (ObjectKind.Table, t.Name)));
        items.AddRange(_db.Objects.Select(o => (o.Kind, o.Name)));
        var pick = new ComboBox { MinWidth = 320 };
        foreach (var (k, n) in items) pick.Items.Add($"{Glyphs.Singular(k)}: {n}");
        if (pick.Items.Count > 0) pick.SelectedIndex = 0;
        if (!HawkDialog.Form("Object Dependencies", "Pick a table, query, form, report, macro or module.", pick, "Show", Ic.Branch, () => pick.SelectedIndex >= 0)) return;
        var (kind, name) = items[pick.SelectedIndex];
        _main.ShowDependencies(kind, name);
    }

    private void RunSql()
    {
        string? sql = HawkDialog.Input("Run SQL", "Access-style SQL. SELECT statements open as a query; others run straight away.", "", "Run", multiline: true, label: "SQL", glyph: Ic.Code);
        if (string.IsNullOrWhiteSpace(sql)) return;
        if (!Queries.IsActionSql(sql))
        {
            _main.OpenNew(new QueryEditor(_db, null, "Datasheet", new QueryDef { SqlMode = true, Sql = sql }));
            return;
        }
        var r = Queries.RunSql(_db, sql, QueryEditor.Ask, QueryEditor.ConfirmAction);
        if (!r.Cancelled) Toaster.Show(r.Message.Length > 0 ? r.Message : "Done.");
    }
}

/// <summary>Settings: theme, datasheets, confirmations, trust and files.</summary>
public sealed class SettingsView : UserControl
{
    public SettingsView(MainWindow main)
    {
        var s = App.Settings;
        var sp = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(PagePart.Header("Settings", $"DataHawk {App.VersionText}. Settings are saved for you on this computer."));
        StackPanel Card(string title)
        {
            sp.Children.Add(PagePart.Section(title).Also(x => x.Margin = new Thickness(0, 10, 0, 10)));
            var inner = new StackPanel();
            sp.Children.Add(Ui.Card(inner, new Thickness(20, 16, 20, 12)));
            return inner;
        }
        CheckBox Check(StackPanel to, string text, bool on, Action<bool> set, string? hint = null)
        {
            var c = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 2, 0, hint == null ? 10 : 2) };
            c.Click += (_, _) => { set(c.IsChecked == true); s.Save(); };
            to.Children.Add(c);
            if (hint != null) to.Children.Add(Ui.Wrap(hint, muted: true, size: 12).Also(t => t.Margin = new Thickness(26, 0, 0, 10)));
            return c;
        }

        var look = Card("APPEARANCE");
        var themes = new[] { AppTheme.System, AppTheme.Light, AppTheme.Dark };
        var theme = HawkDialog.Choices(["Match Windows", "Light", "Dark"], Math.Max(0, Array.IndexOf(themes, s.Theme)));
        theme.Changed += () => App.SetThemePreference(themes[theme.SelectedIndex]);
        look.Children.Add(HawkDialog.Field("Theme", theme));

        var sheets = Card("DATASHEETS");
        var sizes = new[] { 12.0, 13, 14, 15, 16 };
        var size = HawkDialog.Choices(sizes.Select(x => x.ToString("0")), Math.Max(0, Array.IndexOf(sizes, s.DatasheetFontSize)));
        size.Changed += () => { s.DatasheetFontSize = sizes[size.SelectedIndex]; s.Save(); };
        sheets.Children.Add(HawkDialog.Field("Text size", size));
        Check(sheets, "Show gridlines", s.Gridlines, v => s.Gridlines = v);
        Check(sheets, "Shade every other row", s.AlternateRows, v => s.AlternateRows = v);
        sheets.Children.Add(Ui.Wrap("Changes show the next time a table is opened.", muted: true, size: 12));

        var confirm = Card("CONFIRM");
        Check(confirm, "Ask before deleting records and objects", s.ConfirmDeletes, v => s.ConfirmDeletes = v);
        Check(confirm, "Ask before action queries change records", s.ConfirmActionQueries, v => s.ConfirmActionQueries = v, "Update, delete, append and make-table queries tell you how many records will change first.");

        var trust = Card("MACROS AND CODE");
        var modes = new[] { "Ask", "Always", "Never" };
        var auto = HawkDialog.Choices(["Ask each time", "Always run", "Never run"], Math.Max(0, Array.IndexOf(modes, s.RunAutoExec)));
        auto.Changed += () => { s.RunAutoExec = modes[auto.SelectedIndex]; s.Save(); };
        trust.Children.Add(HawkDialog.Field("When a database has an AutoExec macro", auto, "Databases in trusted folders always run it."));
        var folders = new StackPanel();
        void Fill()
        {
            folders.Children.Clear();
            if (s.TrustedFolders.Count == 0) folders.Children.Add(Ui.Text("No trusted folders.", muted: true, size: 12.5));
            foreach (var f in s.TrustedFolders.ToList())
            {
                var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var folder = f;
                dock.Children.Add(Ui.IconAction(Ic.Dismiss, "Remove", () => { s.TrustedFolders.Remove(folder); s.Save(); Fill(); }, 11).Also(b => DockPanel.SetDock(b, Dock.Right)));
                dock.Children.Add(Ui.Text(f, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; }));
                folders.Children.Add(dock);
            }
        }
        Fill();
        trust.Children.Add(HawkDialog.Field("Trusted folders", folders));
        trust.Children.Add(Ui.LabeledButton("Add a trusted folder…", Ic.Add, () => { if (FileActions.PickFolder("Trust databases in this folder") is { } p && !s.TrustedFolders.Contains(p)) { s.TrustedFolders.Add(p); s.Save(); Fill(); } }, "GhostButton").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 8); }));

        var files = Card("FILES");
        var folderText = Ui.Text(s.NewDatabaseFolder, size: 12.5).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        var folderRow = new DockPanel();
        folderRow.Children.Add(Ui.LabeledButton("Change…", Ic.FolderOpen, () => { if (FileActions.PickFolder("Save new databases in") is { } p) { s.DefaultFolder = p; s.Save(); folderText.Text = p; } }, "GhostButton").Also(b => DockPanel.SetDock(b, Dock.Right)));
        folderRow.Children.Add(folderText.Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        files.Children.Add(HawkDialog.Field("New databases go in", folderRow));
        Check(files, "Reopen the last database when DataHawk starts", s.ReopenLastDatabase, v => s.ReopenLastDatabase = v);
        Check(files, "Compact the database when it closes", s.CompactOnClose, v => s.CompactOnClose = v);
        Check(files, "Databases are shared by several people at once", s.SharedDatabases, v => s.SharedDatabases = v, "Uses write-ahead logging so several copies of DataHawk can work in one file on a network drive. Takes effect when a database is opened.");
        files.Children.Add(Ui.LabeledButton("Clear the recent list", Ic.Broom, () => { s.RecentFiles.RemoveAll(r => !r.Pinned); s.Save(); main.BuildRecentList(); Toaster.Show("Recent list cleared (pinned databases stay)."); }, "GhostButton").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));

        var about = Card("ABOUT");
        about.Children.Add(Ui.Wrap($"DataHawk {App.VersionText}, part of Bytehawk Studio. Databases are SQLite files (SQLCipher when encrypted). Settings are in {AppSettings.Root}.", muted: true, size: 12.5));
        Content = sp;
    }
}
