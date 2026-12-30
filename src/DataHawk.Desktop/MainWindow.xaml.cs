using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Services.Scripting;
using DataHawk.Views;
using DataHawk.Views.Editors;

namespace DataHawk;

public partial class MainWindow : Window, IAppHost
{
    public static MainWindow? Instance { get; private set; }
    /// <summary>Databases to open once the window is up (from the command line, Explorer, or a second launch).</summary>
    public static List<string> PendingFiles { get; } = [];

    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.8) };

    /// <summary>The open database, or null.</summary>
    public DhDatabase? Db { get; private set; }
    /// <summary>Runs module code, macros' RunCode and form buttons for the open database.</summary>
    public BasicRuntime? Runtime { get; private set; }

    /// <summary>Everything open in the workspace, in tab order.</summary>
    public List<DocumentEditor> Tabs { get; } = [];
    public DocumentEditor? ActiveTab { get; private set; }
    public event Action? TabsChanged;

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); HideToast(); };
        NavList.ItemsSource = ModuleCatalog.Sidebar;
        App.ThemeChanged += OnThemeChanged;
        SourceInitialized += (_, _) => SystemTheme.ApplyTitleBar(this, App.IsDark);
        UpdateThemeButton();
        RestorePlacement();
        UpdateStatusCard();
        BuildRecentList();

        Loaded += async (_, _) =>
        {
            if (SelfTest.IsRunning) { Application.Current.Shutdown(await SelfTest.RunAsync(this)); return; }
            if (Screenshots.IsRunning) { Application.Current.Shutdown(await Screenshots.RunAsync(this)); return; }
            if (PendingFiles.Count > 0) OpenPendingFiles();
            else if (App.Settings.ReopenLastDatabase && App.Settings.LastDatabase.Length > 0 && File.Exists(App.Settings.LastDatabase))
                DocumentEditor.Guard(() => OpenDatabase(App.Settings.LastDatabase, quiet: true), "Couldn't reopen the last database");
        };
        GoTo(App.StartPage ?? "home");
    }

    // ===================== Pages =====================

    private string? _currentKey;
    private bool _selecting;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_selecting) return;
        if (sender is FrameworkElement { DataContext: ModuleInfo module } && module.Key != _currentKey) Show(module);
    }

    public string? CurrentKey => _currentKey;

    /// <summary>Shows a page by key ("home", "workspace", "queries", "external", "settings"…).</summary>
    public void GoTo(string key, bool force = false)
    {
        var module = ModuleCatalog.Find(key) ?? ModuleCatalog.Home;
        _selecting = true;
        try
        {
            if (module == ModuleCatalog.Settings) foreach (var m in ModuleCatalog.Sidebar) m.IsSelected = false;
            else module.IsSelected = true;
        }
        finally { _selecting = false; }
        if (force || _currentKey != module.Key) Show(module);
    }

    /// <summary>Builds the current page again (after something changed).</summary>
    public void RefreshPage()
    {
        if (_currentKey == null) return;
        if (_currentKey == "workspace" && CurrentPage is WorkspaceView w) { w.Refresh(); return; }
        if (ModuleCatalog.Find(_currentKey) is { } m) Show(m, animate: false);
    }

    private void Show(ModuleInfo module, bool animate = true)
    {
        _currentKey = module.Key;
        FrameworkElement page;
        if (module.NeedsDatabase && Db == null) page = new NoDatabaseView(this, module);
        else page = module.Key switch
        {
            "home" => new HomeView(this),
            "workspace" => new WorkspaceView(this, Db!),
            "relationships" => new RelationshipsView(this, Db!),
            "external" => new ExternalDataView(this, Db!),
            "tools" => new ToolsView(this, Db!),
            "databases" => new DatabasesView(this),
            "settings" => new SettingsView(this),
            _ when module.Kind != null => new ObjectsView(this, Db!, module),
            _ => new HomeView(this),
        };
        SetPage(page, animate);
        BuildRecentList();
    }

    public object? CurrentPage => PageHost.Content is ScrollViewer { Content: ContentControl { Content: var inner } } ? inner : PageHost.Content;

    private void SetPage(FrameworkElement page, bool animate)
    {
        FrameworkElement host = page is WorkspaceView or RelationshipsView
            ? page
            : new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(40, 32, 40, 36),
                Focusable = false,
                Content = new ContentControl { MaxWidth = 1240, Content = page, Focusable = false },
            };
        // The workspace hands its editors back when it's replaced, so they can move into the next one.
        PageHost.Content = host;
        if (!animate || SelfTest.IsRunning || Screenshots.IsRunning) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        PageShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    public void BuildRecentList()
    {
        RecentList.Children.Clear();
        var files = App.Settings.RecentFiles.OrderByDescending(r => r.Pinned).ThenByDescending(r => r.Opened).Take(5).ToList();
        if (files.Count == 0)
        {
            var hint = new TextBlock { Text = "Databases you open show up here.", FontSize = 12, Margin = new Thickness(14, 2, 8, 0), TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SidebarMuted");
            RecentList.Children.Add(hint);
        }
        foreach (var f in files)
        {
            bool current = Db != null && string.Equals(Db.FilePath, f.Path, StringComparison.OrdinalIgnoreCase);
            var row = new DockPanel();
            if (f.Pinned)
            {
                var pin = Ui.Icon(Ic.Pin, 11, "Brush.SidebarMuted");
                DockPanel.SetDock(pin, Dock.Right);
                row.Children.Add(pin);
            }
            row.Children.Add(new Border { Width = 18, Margin = new Thickness(0, 0, 12, 0), Child = Ui.Icon(current ? Ic.Database : Ic.Database, 14, current ? "Brush.Highlight" : "Brush.SidebarMuted", current).Also(d => d.HorizontalAlignment = HorizontalAlignment.Center) });
            row.Children.Add(new TextBlock { Text = f.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal, Opacity = f.Exists ? 1 : 0.5 });
            var b = new Button
            {
                Style = (Style)FindResource("SidebarButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(14, 8, 14, 8),
                ToolTip = $"{f.Path}\nOpened {When.Ago(f.Opened).ToLowerInvariant()}" + (f.Exists ? "" : "\n(Not found)"),
            };
            if (current) b.SetResourceReference(BackgroundProperty, "Brush.SidebarSelected");
            System.Windows.Automation.AutomationProperties.SetName(b, f.Title);
            var path = f.Path;
            b.Click += (_, _) => DocumentEditor.Guard(() => OpenDatabase(path), "Couldn't open the database");
            RecentList.Children.Add(b);
        }
    }

    private void UpdateStatusCard()
    {
        if (Db == null)
        {
            StatusGlyph.Text = Ic.Database;
            StatusTitle.Text = "No database open";
            SyncDetail.Text = "Create a database or open one to get started.";
        }
        else
        {
            StatusGlyph.Text = Db.Encrypted ? Ic.Lock : Ic.Database;
            StatusTitle.Text = Db.Title;
            int objects = Db.Objects.Count;
            SyncDetail.Text = $"{Db.Tables.Count} table{(Db.Tables.Count == 1 ? "" : "s")} · {objects} other object{(objects == 1 ? "" : "s")} · {ToolText.Size(Db.FileSize)}" + (Db.Encrypted ? " · encrypted" : "");
        }
        UpdateTitle();
    }

    public void UpdateTitle()
    {
        string t = Db == null ? "DataHawk" : $"{Db.Title} - DataHawk";
        if (ActiveTab != null) t = $"{ActiveTab.Caption}{(ActiveTab.IsDirty ? " *" : "")} - {t}";
        Title = t;
    }

    // ===================== Databases =====================

    public void OpenDatabaseDialog()
    {
        string? path = FileActions.PickFile(DhDatabase.Filter.Replace("|All files", "|Access databases (*.accdb;*.mdb)|*.accdb;*.mdb|All files"), "Open a database");
        if (path != null) DocumentEditor.Guard(() => OpenDatabase(path), "Couldn't open the database");
    }

    /// <summary>Opens a database file (asking for its password if it has one). Access files are converted to a new .dhdb.</summary>
    public bool OpenDatabase(string path, string? password = null, bool quiet = false)
    {
        path = Path.GetFullPath(path);
        if (Db != null && string.Equals(Db.FilePath, path, StringComparison.OrdinalIgnoreCase)) { GoTo("workspace"); return true; }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".accdb" or ".mdb") return ConvertAccess(path);
        if (ext is ".csv" or ".xlsx" or ".json" or ".xml" or ".txt" or ".tsv")
        {
            if (Db == null) { HawkDialog.Info("Open a database first", $"{Path.GetFileName(path)} is a data file. Open or create a database, then import it from External Data."); return false; }
            GoTo("external");
            if (CurrentPage is ExternalDataView ev) ev.ImportPath(path);
            return true;
        }
        if (!File.Exists(path))
        {
            if (!quiet && App.Settings.FindRecent(path) is { } missing && HawkDialog.Choose("Database not found", $"{path} isn't there anymore. Remove it from the recent list?", ["Keep", "Remove"], 1, 0, Ic.Warning) == 1)
            { App.Settings.RecentFiles.Remove(missing); App.Settings.Save(); BuildRecentList(); }
            else if (!quiet && App.Settings.FindRecent(path) == null) HawkDialog.Error("Database not found", $"{path} isn't there.");
            return false;
        }
        DhDatabase? db = null;
        string? error = null;
        while (db == null)
        {
            try { db = DhDatabase.Open(path, password); }
            catch (WrongPasswordException ex)
            {
                password = HawkDialog.Password("Password needed", $"{Path.GetFileName(path)} is encrypted. Type its password to open it.", password == null ? null : ex.Message);
                if (password == null) return false;
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode is 26 or 11)
            {
                error = $"{Path.GetFileName(path)} isn't a database DataHawk can open, or it's damaged.";
                break;
            }
        }
        if (db == null) { if (error != null) HawkDialog.Error("Couldn't open the database", error); return false; }
        if (!CloseDatabase()) { db.Dispose(); return false; }
        Attach(db);
        App.Settings.Remember(path);
        App.Settings.LastDatabase = path;
        App.Settings.Save();
        try { ImportExport.RefreshOnOpen(db); } catch { }
        if (db.Links.Any(l => db.LinkIsMissing(l)))
            ShowToast("Some linked tables can't be found. Open External Data to relink them.");
        GoTo("workspace", force: true);
        RunAutoExecIfAllowed();
        return true;
    }

    private void Attach(DhDatabase db)
    {
        Db = db;
        Macros.InstallDataMacros(db);
        Runtime = new BasicRuntime(db, this);
        db.Changed += OnDbChanged;
        UpdateStatusCard();
        BuildRecentList();
    }

    private void OnDbChanged() => Dispatcher.BeginInvoke(UpdateStatusCard);

    public void RebuildRuntime()
    {
        if (Db == null) return;
        Runtime = new BasicRuntime(Db, this);
    }

    private void RunAutoExecIfAllowed()
    {
        if (Db?.Object(ObjectKind.Macro, "AutoExec") is not { } o || Macros.Def(o).IsDataMacro) return;
        bool run = App.Settings.RunAutoExec == "Always" || App.Settings.IsTrusted(Db.FilePath);
        if (!run && App.Settings.RunAutoExec == "Ask" && !SelfTest.IsRunning)
        {
            int c = HawkDialog.Choose("Run this database's AutoExec macro?", $"{Db.Title} has a macro that runs when it opens. Only run it if you trust where the database came from.", ["Don't run", "Trust this folder", "Run"], 2, 0, Ic.Macro);
            if (c == 1)
            {
                App.Settings.TrustedFolders.Add(Path.GetDirectoryName(Db.FilePath)!);
                App.Settings.Save();
            }
            run = c is 1 or 2;
        }
        if (run) DocumentEditor.Guard(() => Macros.RunAutoExec(Db, this), "The AutoExec macro stopped");
    }

    private bool ConvertAccess(string path)
    {
        string target = Path.ChangeExtension(path, DhDatabase.Extension);
        if (!HawkDialog.Confirm("Convert this Access database?", $"DataHawk copies the tables, relationships and queries from {Path.GetFileName(path)} into a new DataHawk database, {Path.GetFileName(target)}. The Access file isn't changed.", "Convert", glyph: Ic.Database)) return false;
        string? password = null;
        List<string> tables;
        while (true)
        {
            try { tables = ImportExport.AccessTables(path, password); break; }
            catch (WrongPasswordException)
            {
                password = HawkDialog.Password("Password needed", $"{Path.GetFileName(path)} has a database password.", password == null ? null : "That password isn't right.");
                if (password == null) return false;
            }
        }
        if (File.Exists(target))
        {
            string? other = FileActions.PickSavePath(Path.GetFileName(target), DhDatabase.SaveFilter, "Save the DataHawk database as");
            if (other == null) return false;
            target = other;
        }
        if (!CloseDatabase()) return false;
        var db = DhDatabase.Create(target);
        try { ImportExport.ImportAccess(db, path, password, tables, queries: true); }
        catch { db.Dispose(); throw; }
        db.Load();
        db.Dispose();
        return OpenDatabase(target);
    }

    /// <summary>The new-database dialog: name, folder, sample data and an optional password.</summary>
    public void NewDatabase(Template template)
    {
        bool blank = template.Build == null;
        var name = new TextBox { Text = Unique(App.Settings.NewDatabaseFolder, blank ? "Database" : template.SampleName.Length > 0 ? template.SampleName : template.Name), MinWidth = 340 };
        string folder = App.Settings.NewDatabaseFolder;
        var folderText = Ui.Text(folder, muted: true, size: 12.5).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        var folderRow = new DockPanel();
        folderRow.Children.Add(Ui.LabeledButton("Change…", Ic.FolderOpen, () => { if (FileActions.PickFolder("Save the database in") is { } p) { folder = p; folderText.Text = p; } }, "GhostButton").Also(b => DockPanel.SetDock(b, Dock.Right)));
        folderRow.Children.Add(folderText.Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        var sample = HawkDialog.Check("Fill it with sample records", true);
        var encrypt = HawkDialog.Check("Encrypt it with a password");
        var pw = new PasswordBox { MinWidth = 340, Visibility = Visibility.Collapsed };
        encrypt.Click += (_, _) => pw.Visibility = encrypt.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var err = Ui.Wrap("", size: 12.5);
        err.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("File name", name));
        body.Children.Add(HawkDialog.Field("Folder", folderRow));
        if (!blank) body.Children.Add(sample);
        body.Children.Add(encrypt);
        body.Children.Add(pw);
        body.Children.Add(err);
        string Path1() => Path.Combine(folder, FileActions.SafeFileName(name.Text.Trim()) + DhDatabase.Extension);
        if (!HawkDialog.Form(blank ? "New blank database" : $"New database: {template.Name}", template.Description, body, "Create", template.Glyph, () =>
        {
            err.Text = name.Text.Trim().Length == 0 ? "Type a name." : File.Exists(Path1()) ? "There's already a database with that name there." : encrypt.IsChecked == true && pw.Password.Length < 4 ? "Use a password of at least 4 characters." : "";
            return err.Text.Length == 0;
        })) return;
        if (!CloseDatabase()) return;
        string path = Path1();
        string? password = encrypt.IsChecked == true ? pw.Password : null;
        var db = Templates.Create(template, path, sample.IsChecked == true, password);
        db.Dispose();
        OpenDatabase(path, password);
        if (Db != null && Db.Tables.Count == 0) NewTable();
        else if (Db?.ObjectsOf(ObjectKind.Form).FirstOrDefault() is { } first) OpenObject(ObjectKind.Form, first.Name);
    }

    private static string Unique(string folder, string baseName)
    {
        string n = baseName;
        int i = 1;
        while (File.Exists(Path.Combine(folder, n + DhDatabase.Extension))) n = $"{baseName} {++i}";
        return n;
    }

    /// <summary>Closes the open database (asking to save designs). False when cancelled.</summary>
    public bool CloseDatabase()
    {
        if (Db == null) return true;
        if (!CloseAllTabs(ask: true)) return false;
        var db = Db;
        db.Changed -= OnDbChanged;
        if (App.Settings.CompactOnClose) { try { db.CompactAndRepair(); } catch { } }
        db.Dispose();
        Db = null;
        Runtime = null;
        App.Settings.LastDatabase = "";
        App.Settings.Save();
        UpdateStatusCard();
        BuildRecentList();
        if (_currentKey != null && ModuleCatalog.Find(_currentKey)?.NeedsDatabase == true) GoTo("home", force: true);
        else RefreshPage();
        return true;
    }

    public void OpenPendingFiles()
    {
        var files = PendingFiles.ToList();
        PendingFiles.Clear();
        foreach (var f in files.Take(1)) DocumentEditor.Guard(() => OpenDatabase(f), "Couldn't open the database");
    }

    // ===================== Tabs =====================

    private DocumentEditor? Find(ObjectKind kind, string name) =>
        Tabs.FirstOrDefault(t => t.Kind == kind && !t.IsNew && t.ObjectName.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens a table, query, form, report, macro or module in a tab (or switches to it).</summary>
    public void OpenObject(ObjectKind kind, string name, string view = "", string where = "")
    {
        if (Db == null) throw new DbUserException("Open a database first.");
        if (kind == ObjectKind.Report && view == "Print")
        {
            var r = new ReportEditor(Db, name, "Preview", where);
            r.Print();
            return;
        }
        if (kind == ObjectKind.Table && Db.Table(name) == null) throw new DbUserException($"There's no table called {name}.");
        if (kind != ObjectKind.Table && Db.Object(kind, name) == null) throw new DbUserException($"There's no {Glyphs.Singular(kind)} called {name}.");
        view = view switch { "Normal" => "", "Design" when kind == ObjectKind.Form => "Layout", _ => view };
        if (Find(kind, name) is { } open)
        {
            if (where.Length > 0 && open is FormEditor) { CloseTab(open); }
            else
            {
                if (view.Length > 0 && view != open.View && open.Views.Contains(view)) open.SetView(view);
                Activate(open);
                if (open is ReportEditor re && where.Length == 0) re.Render();
                return;
            }
        }
        DocumentEditor editor = kind switch
        {
            ObjectKind.Table => new TableEditor(Db, name, view.Length > 0 ? view : "Datasheet"),
            ObjectKind.Query => new QueryEditor(Db, name, view.Length > 0 ? view : "Datasheet"),
            ObjectKind.Form => new FormEditor(Db, name, view.Length > 0 ? view : "Form", where),
            ObjectKind.Report => new ReportEditor(Db, name, view.Length > 0 ? view : "Preview", where),
            ObjectKind.Macro => new MacroEditor(Db, name),
            _ => new ModuleEditor(Db, name),
        };
        OpenNew(editor);
    }

    /// <summary>Adds an editor as a new tab and shows it.</summary>
    public void OpenNew(DocumentEditor editor)
    {
        if (editor.IsNew) editor.NewNumber = Tabs.Count(t => t.IsNew && t.Kind == editor.Kind) + 1;
        Tabs.Add(editor);
        Activate(editor);
    }

    public void Activate(DocumentEditor editor)
    {
        ActiveTab = editor;
        if (_currentKey != "workspace") GoTo("workspace");
        TabsChanged?.Invoke();
        UpdateTitle();
        Dispatcher.BeginInvoke(() => editor.Focus(), DispatcherPriority.Input);
    }

    public bool CloseTab(DocumentEditor editor, bool ask = true)
    {
        if (ask && !editor.CanClose()) return false;
        if (editor is ModuleEditor me) me.Detach();
        int i = Tabs.IndexOf(editor);
        Tabs.Remove(editor);
        if (ReferenceEquals(ActiveTab, editor)) ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Clamp(i, 0, Tabs.Count - 1)];
        TabsChanged?.Invoke();
        UpdateTitle();
        return true;
    }

    public bool CloseAllTabs(bool ask)
    {
        foreach (var t in Tabs.ToList())
        {
            if (ask && !t.CanClose()) { Activate(t); return false; }
            if (t is ModuleEditor me) me.Detach();
            Tabs.Remove(t);
        }
        ActiveTab = null;
        TabsChanged?.Invoke();
        UpdateTitle();
        return true;
    }

    // ===================== Creating =====================

    private DhDatabase NeedDb() => Db ?? throw new DbUserException("Open or create a database first.");

    public void NewObject(ObjectKind kind)
    {
        switch (kind)
        {
            case ObjectKind.Table: NewTable(); break;
            case ObjectKind.Query: NewQuery(); break;
            case ObjectKind.Form: NewForm(); break;
            case ObjectKind.Report: NewReport(null); break;
            case ObjectKind.Macro: NewMacro(); break;
            default: NewModule(); break;
        }
    }

    public void NewTable() => OpenNew(new TableEditor(NeedDb(), null, "Design"));

    public void NewQuery(bool sql = false, string? table = null)
    {
        var db = NeedDb();
        var q = new QueryDef();
        if (table != null)
        {
            q.Tables.Add(new QueryTable { Name = table });
            q.Columns.Add(new QueryColumn { Field = "*", Table = table });
        }
        if (sql) { q.SqlMode = true; q.Sql = table != null ? $"SELECT * FROM {Sql.Q(table)}" : "SELECT * FROM "; }
        OpenNew(new QueryEditor(db, null, sql ? "SQL" : "Design", q));
    }

    public void NewForm(string? source = null)
    {
        NeedDb();
        Wizards.Form(this, source);
    }

    public void NewReport(string? source, bool labels = false)
    {
        var db = NeedDb();
        if (labels)
        {
            string src = source ?? db.RecordSources.FirstOrDefault() ?? "";
            var def = Reports.AutoReport(db, src);
            def.Kind = "Labels";
            def.Title = "Labels";
            def.LabelTemplate = string.Join("\n", Queries.FieldsOf(db, src).Where(f => !f.EndsWith("ID", StringComparison.OrdinalIgnoreCase)).Take(4).Select(f => $"[{f}]"));
            OpenNew(new ReportEditor(db, null, "Design", start: def));
            return;
        }
        Wizards.Report(this, source);
    }

    public void NewMacro(bool data = false)
    {
        var db = NeedDb();
        MacroDef? def = null;
        if (data)
        {
            var t = db.Tables.FirstOrDefault(t => !t.IsLinked) ?? throw new DbUserException("Add a table first: data macros run when its records change.");
            def = new MacroDef { DataTable = t.Name, DataEvent = "AfterUpdate", Actions = [new MacroAction { Action = "RunDataSQL" }] };
        }
        OpenNew(new MacroEditor(db, null, def));
    }

    public void NewModule() => OpenNew(new ModuleEditor(NeedDb(), null));

    public void OpenImmediate()
    {
        var db = NeedDb();
        if (Tabs.OfType<ModuleEditor>().FirstOrDefault() is { } m) { Activate(m); return; }
        if (db.ObjectsOf(ObjectKind.Module).FirstOrDefault() is { } first) OpenObject(ObjectKind.Module, first.Name);
        else NewModule();
    }

    // ===================== Object actions =====================

    public void RunMacro(string name)
    {
        var db = NeedDb();
        Macros.Run(db, name, this, Runtime);
    }

    /// <summary>Runs a form button's or On Open's command: a macro name, or =Function() from a module.</summary>
    public void RunCommand(string command, FormEditor? form)
    {
        var db = NeedDb();
        command = command.Trim();
        if (command.Length == 0) return;
        if (command.StartsWith('=') || command.EndsWith(')'))
        {
            Runtime ??= new BasicRuntime(db, this);
            var previous = Runtime.Me;
            Runtime.Me = form != null ? new FormObject(form) : previous;
            try { Runtime.CallExpression(command); }
            finally { Runtime.Me = previous; }
        }
        else if (db.Object(ObjectKind.Macro, command) != null)
        {
            Runtime ??= new BasicRuntime(db, this);
            var previous = Runtime.Me;
            Runtime.Me = form != null ? new FormObject(form) : previous;
            try { Macros.Run(db, command, this, Runtime); }
            finally { Runtime.Me = previous; }
        }
        else if (Runtime?.HasProcedure(command) == true) Runtime.Call(command);
        else throw new DbUserException($"There's no macro or function called {command}.");
        form?.Requery();
    }

    public void RenameObject(ObjectKind kind, string name)
    {
        var db = NeedDb();
        string what = Glyphs.Singular(kind);
        string? newName = HawkDialog.Input($"Rename {what}", null, name, "Rename", label: "New name", glyph: Ic.Rename);
        if (newName == null || newName.Trim() == name) return;
        newName = newName.Trim();
        if (DhDatabase.NameProblem(newName, what + " name") is { } p) { HawkDialog.Error("Choose another name", p); return; }
        if (!newName.Equals(name, StringComparison.OrdinalIgnoreCase) && db.NameInUse(newName, kind)) { HawkDialog.Error("Choose another name", $"There's already something called {newName}."); return; }
        if (Find(kind, name) is { IsDirty: true } dirty && !dirty.Save()) return;
        if (kind == ObjectKind.Table) db.RenameTable(name, newName);
        else db.RenameObject(kind, name, newName);
        if (Find(kind, name) is { } open) open.Renamed(newName);
        Macros.InstallDataMacros(db);
        if (kind == ObjectKind.Module) RebuildRuntime();
        db.RaiseChanged();
        TabsChanged?.Invoke();
        RefreshPage();
    }

    public void DuplicateObject(ObjectKind kind, string name)
    {
        var db = NeedDb();
        string suggestion = db.UniqueName("Copy of " + name, kind);
        var box = new TextBox { Text = suggestion, MinWidth = 320 };
        var withData = HawkDialog.Check("Copy the records too", true);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Name of the copy", box));
        if (kind == ObjectKind.Table) body.Children.Add(withData);
        string? problem = null;
        if (!HawkDialog.Form($"Copy {name}", null, body, "Copy", Ic.Duplicate, () =>
        {
            problem = DhDatabase.NameProblem(box.Text.Trim()) ?? (db.NameInUse(box.Text.Trim(), kind) ? "That name is taken." : null);
            if (problem != null) HawkDialog.Error("Choose another name", problem);
            return problem == null;
        })) return;
        db.Duplicate(kind, name, box.Text.Trim(), withData.IsChecked == true);
        if (kind == ObjectKind.Module) RebuildRuntime();
        db.RaiseChanged();
        RefreshPage();
        Toaster.Show($"Copied to {box.Text.Trim()}.");
    }

    public void DeleteObject(ObjectKind kind, string name)
    {
        var db = NeedDb();
        var users = Services.Tools.UsedBy(db, kind, name);
        string message = kind == ObjectKind.Table
            ? $"Its {db.Table(name)?.RowCount ?? 0:#,##0} records and any relationships are deleted too. This can't be undone."
            : "This can't be undone.";
        if (users.Count > 0) message += $"\n\nUsed by: {string.Join(", ", users.Take(6).Select(u => u.Name))}{(users.Count > 6 ? "…" : "")}. They may stop working.";
        if (db.Table(name) is { IsLinked: true, Schema: not "main" }) message = "This removes the link to the table; the table in the other database isn't changed.";
        if (!SelfTest.IsRunning && !HawkDialog.Confirm($"Delete {name}?", message, "Delete", glyph: Ic.Delete, danger: true)) return;
        if (Find(kind, name) is { } open) CloseTab(open, ask: false);
        if (kind == ObjectKind.Table) db.DeleteTable(name);
        else db.DeleteObject(kind, name);
        if (kind == ObjectKind.Macro) Macros.InstallDataMacros(db);
        if (kind == ObjectKind.Module) RebuildRuntime();
        db.RaiseChanged();
        RefreshPage();
    }

    public void EditDescription(ObjectKind kind, string name)
    {
        var db = NeedDb();
        string current = kind == ObjectKind.Table ? db.Table(name)?.Description ?? "" : db.Object(kind, name)?.Description ?? "";
        string? d = HawkDialog.Input($"Description of {name}", "Shown when you point at it in the Navigation Pane.", current, "Save", multiline: true, label: "Description", glyph: Ic.Info);
        if (d == null) return;
        if (kind == ObjectKind.Table) db.SetTableDescription(name, d.Trim());
        else db.SetObjectDescription(kind, name, d.Trim());
        db.RaiseChanged();
        RefreshPage();
    }

    public void ShowDependencies(ObjectKind kind, string name)
    {
        var db = NeedDb();
        var usedBy = Services.Tools.UsedBy(db, kind, name);
        var uses = Services.Tools.Uses(db, kind, name);
        var sp = new StackPanel { MinWidth = 380 };
        void List(string title, List<(ObjectKind Kind, string Name)> items)
        {
            sp.Children.Add(Ui.Text(title, muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 6, 0, 6)));
            if (items.Count == 0) sp.Children.Add(Ui.Text("Nothing", muted: true, size: 12.5));
            foreach (var (k, n) in items)
            {
                var row = Ui.LabeledButton($"{n}  ({Glyphs.Singular(k)})", Glyphs.For(k), () => { HawkDialog.CloseCurrent(false); OpenObject(k, n); }, "LinkButton");
                row.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(row);
            }
        }
        List("USED BY", usedBy);
        List("USES", uses);
        HawkDialog.Form($"Dependencies: {name}", null, sp, "Close", Ic.Branch);
    }

    public void ExportObject(ObjectKind kind, string name)
    {
        NeedDb();
        GoTo("external");
        if (CurrentPage is ExternalDataView ev) ev.Export(kind == ObjectKind.Report ? (Db!.Object(ObjectKind.Report, name) is { } r ? Reports.Def(r).RecordSource : name) : name);
    }

    // ===================== IAppHost (macros and code) =====================

    public int MessageBox(string text, int buttons, string title)
    {
        int set = buttons & 7, icon = buttons & 0x70;
        string glyph = icon switch { 16 => Ic.ErrorCircle, 32 => Ic.Help, 48 => Ic.Warning, _ => Ic.Info };
        if (SelfTest.IsRunning) { SelfTest.Log("MsgBox: " + text); return set switch { 1 => 1, 3 or 4 => 6, 5 => 4, _ => 1 }; }
        string t = string.IsNullOrWhiteSpace(title) ? "DataHawk" : title;
        switch (set)
        {
            case 1: return HawkDialog.Choose(t, text, ["Cancel", "OK"], 1, 0, glyph) == 1 ? 1 : 2;
            case 3: return HawkDialog.Choose(t, text, ["Cancel", "No", "Yes"], 2, 0, glyph) switch { 2 => 6, 1 => 7, _ => 2 };
            case 4: return HawkDialog.Choose(t, text, ["No", "Yes"], 1, 0, glyph) == 1 ? 6 : 7;
            case 5: return HawkDialog.Choose(t, text, ["Cancel", "Retry"], 1, 0, glyph) == 1 ? 4 : 2;
            case 2: return HawkDialog.Choose(t, text, ["Abort", "Retry", "Ignore"], 1, 0, glyph) switch { 0 => 3, 1 => 4, _ => 5 };
            default: HawkDialog.Info(t, text, glyph); return 1;
        }
    }

    public string? InputBox(string prompt, string title, string defaultValue) =>
        SelfTest.IsRunning ? defaultValue : HawkDialog.Input(string.IsNullOrWhiteSpace(title) ? "DataHawk" : title, prompt, defaultValue, "OK", glyph: Ic.Edit);

    public void DebugPrint(string text)
    {
        if (SelfTest.IsRunning) SelfTest.Log("Debug: " + text);
        ModuleEditor.Emit(text);
    }

    void IAppHost.OpenObject(ObjectKind kind, string name, string view, string where) => OpenObject(kind, name, view, where);

    public void CloseObject(ObjectKind? kind, string? name)
    {
        var target = kind == null || string.IsNullOrEmpty(name) ? ActiveTab : Tabs.FirstOrDefault(t => t.Kind == kind && t.ObjectName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (target != null) CloseTab(target);
    }

    public void Requery() => ActiveTab?.Requery();
    public void Beep() => System.Media.SystemSounds.Beep.Play();
    public void Quit() { if (!SelfTest.IsRunning) Close(); }

    public void Export(string source, string path)
    {
        var db = NeedDb();
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var def = db.Object(ObjectKind.Report, source) is { } ro ? Reports.Def(ro) : Reports.AutoReport(db, source);
            var data = Reports.Data(db, def, "", QueryEditor.Ask);
            if (data != null) Reports.SavePdf(Reports.Layout(db, def, data, def.Title.Length > 0 ? def.Title : source), path, source);
            return;
        }
        ImportExport.Export(db, source, path, QueryEditor.Ask);
    }

    public void Status(string text) => ShowToast(text);

    // ===================== Search =====================

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildSearch();
    }

    private readonly List<(string Title, string Detail, string Glyph, Action Go)> _hits = [];

    private void BuildSearch()
    {
        _hits.Clear();
        SearchResults.Children.Clear();
        string q = SearchBox.Text.Trim();
        if (q.Length == 0) { SearchPopup.IsOpen = false; return; }
        if (Db != null)
        {
            foreach (var t in Db.Tables.Where(t => t.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            { var n = t.Name; _hits.Add((n, $"Table · {t.RecordCountText}", Ic.Table, () => OpenObject(ObjectKind.Table, n))); }
            foreach (var o in Db.Objects.Where(o => o.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).OrderBy(o => o.Kind))
            { var k = o.Kind; var n = o.Name; _hits.Add((n, Glyphs.Singular(k), Glyphs.For(k), () => OpenObject(k, n))); }
            foreach (var t in Db.Tables)
                foreach (var f in t.Fields.Where(f => f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
                { var tn = t.Name; _hits.Add(($"{t.Name}.{f.Name}", $"Field · {f.TypeText}", f.Glyph, () => OpenObject(ObjectKind.Table, tn, "Design"))); }
        }
        foreach (var m in ModuleCatalog.Sidebar.Append(ModuleCatalog.Settings).Where(m => m.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
        { var key = m.Key; _hits.Add((m.Title, "Page", m.Glyph, () => GoTo(key))); }
        foreach (var r in App.Settings.RecentFiles.Where(r => r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(4))
        { var p = r.Path; _hits.Add((r.Title, "Database", Ic.Database, () => OpenDatabase(p))); }
        if (_hits.Count == 0) SearchResults.Children.Add(Ui.Text($"Nothing called “{q}”.", muted: true).Also(t => t.Margin = new Thickness(8)));
        foreach (var (title, detail, glyph, go) in _hits.Take(30))
        {
            var row = new DockPanel();
            row.Children.Add(Ui.Icon(glyph, 14, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Text(detail, muted: true, size: 11.5).Also(t => { DockPanel.SetDock(t, Dock.Right); t.VerticalAlignment = VerticalAlignment.Center; }));
            row.Children.Add(Ui.Text(title, size: 13).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
            var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(10, 7, 10, 7), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = row };
            var action = go;
            b.Click += (_, _) => { SearchPopup.IsOpen = false; SearchBox.Text = ""; DocumentEditor.Guard(action); };
            SearchResults.Children.Add(b);
        }
        SearchPopup.IsOpen = true;
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _hits.Count > 0)
        {
            var go = _hits[0].Go;
            SearchPopup.IsOpen = false;
            SearchBox.Text = "";
            DocumentEditor.Guard(go);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape) { SearchBox.Text = ""; SearchPopup.IsOpen = false; Keyboard.ClearFocus(); e.Handled = true; }
    }

    // ===================== Drag and drop =====================

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        var f = files[0];
        Dispatcher.BeginInvoke(() => DocumentEditor.Guard(() => OpenDatabase(f), "Couldn't open that file"));
    }

    // ===================== Sidebar buttons =====================

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = OpenButton, Placement = PlacementMode.Bottom };
        void Add(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => DocumentEditor.Guard(action);
            menu.Items.Add(item);
        }
        Add("Blank database…   Ctrl+N", () => NewDatabase(Templates.All[0]));
        Add("From a template", () => GoTo("databases"));
        Add("Open a database…   Ctrl+O", OpenDatabaseDialog);
        menu.Items.Add(new Separator());
        Add("New table", NewTable, Db != null);
        Add("New query", () => NewQuery(), Db != null);
        Add("New form…", () => NewForm(), Db != null);
        Add("New report…", () => NewReport(null), Db != null);
        Add("Import data…", () => GoTo("external"), Db != null);
        if (Db != null)
        {
            menu.Items.Add(new Separator());
            Add($"Close {Db.Title}", () => CloseDatabase());
        }
        menu.IsOpen = true;
    }

    private void AllDatabases_Click(object sender, RoutedEventArgs e) => GoTo("databases");
    private void Settings_Click(object sender, RoutedEventArgs e) => GoTo("settings");
    private void Theme_Click(object sender, RoutedEventArgs e) => App.SetThemePreference(App.IsDark ? AppTheme.Light : AppTheme.Dark);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.N: DocumentEditor.Guard(() => NewDatabase(Templates.All[0])); e.Handled = true; break;
                case Key.O: OpenDatabaseDialog(); e.Handled = true; break;
                case Key.S when ActiveTab != null && _currentKey == "workspace": DocumentEditor.Guard(() => ActiveTab.Save(), "Couldn't save"); e.Handled = true; break;
                case Key.P when ActiveTab != null && _currentKey == "workspace": DocumentEditor.Guard(ActiveTab.Print, "Couldn't print"); e.Handled = true; break;
                case Key.W when ActiveTab != null && _currentKey == "workspace": DocumentEditor.Guard(() => CloseTab(ActiveTab)); e.Handled = true; break;
                case Key.K: SearchBox.Focus(); e.Handled = true; break;
                case Key.OemComma: GoTo("settings"); e.Handled = true; break;
                case Key.Tab when Tabs.Count > 1 && ActiveTab != null: Activate(Tabs[(Tabs.IndexOf(ActiveTab) + 1) % Tabs.Count]); e.Handled = true; break;
            }
        }
        else if (e.Key == Key.F5 && ActiveTab is QueryEditor q && _currentKey == "workspace") { DocumentEditor.Guard(q.Run); e.Handled = true; }
        else if (e.Key == Key.F5 && ActiveTab is MacroEditor m && _currentKey == "workspace") { DocumentEditor.Guard(m.Run); e.Handled = true; }
        else if (e.Key == Key.F11 && _currentKey != "workspace" && Db != null) { GoTo("workspace"); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        UpdateThemeButton();
        SystemTheme.ApplyTitleBar(this, App.IsDark);
        if (_currentKey is not "workspace") RefreshPage();
    }

    private void UpdateThemeButton()
    {
        ThemeGlyph.Text = App.IsDark ? Ic.Sun : Ic.Moon;
        ThemeLabel.Text = App.IsDark ? "Light mode" : "Dark mode";
        ThemeButton.ToolTip = App.IsDark ? "Switch to light mode" : "Switch to dark mode";
    }

    // ===================== Toast =====================

    public void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        ToastShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (Toast.Opacity == 0) Toast.Visibility = Visibility.Collapsed; };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    // ===================== Window placement and closing =====================

    private void RestorePlacement()
    {
        var s = App.Settings;
        if (s.WindowWidth is double w && s.WindowHeight is double h && s.WindowLeft is double l && s.WindowTop is double t)
        {
            if (l + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && t >= SystemParameters.VirtualScreenTop - 10 &&
                l + w > SystemParameters.VirtualScreenLeft + 100 && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t; Width = Math.Max(w, MinWidth); Height = Math.Max(h, MinHeight);
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private bool _closing;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closing && !SelfTest.IsRunning && !Screenshots.IsRunning)
        {
            string? last = Db?.FilePath;
            if (!CloseAllTabs(ask: true)) { e.Cancel = true; return; }
            if (Db != null)
            {
                Db.Changed -= OnDbChanged;
                if (App.Settings.CompactOnClose) { try { Db.CompactAndRepair(); } catch { } }
                Db.Dispose();
                Db = null;
            }
            App.Settings.LastDatabase = last ?? "";
            _closing = true;
        }
        var s = App.Settings;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = r.Left; s.WindowTop = r.Top; s.WindowWidth = r.Width; s.WindowHeight = r.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        s.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        App.ThemeChanged -= OnThemeChanged;
        Db?.Dispose();
        base.OnClosed(e);
        Application.Current.Shutdown();
    }
}
