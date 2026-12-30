using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;
using DataHawk.Views.Editors;

namespace DataHawk.Views;

/// <summary>External Data: import (CSV, Excel, JSON, XML, DataHawk/SQLite, Access, ODBC), link, export, saved
/// imports and exports, the Linked Table Manager and mail merge.</summary>
public sealed class ExternalDataView : UserControl
{
    private readonly MainWindow _main;
    private readonly DhDatabase _db;

    public ExternalDataView(MainWindow main, DhDatabase db)
    {
        _main = main;
        _db = db;
        var sp = new StackPanel();
        sp.Children.Add(PagePart.Header("External Data", "Bring data in from other files and databases, link to them, or send your data out.",
            PagePart.Action("Export…", Ic.Export, () => Export(null)),
            PagePart.Action("Import…", Ic.Import, () => Import(), primary: true)));
        var tiles = new WrapPanel();
        tiles.Children.Add(PagePart.Tile(Ic.Grid, "Excel or CSV", "Import a sheet or a CSV/text file into a new or existing table.", () => Import("Excel and text files (*.xlsx;*.csv;*.txt;*.tsv)|*.xlsx;*.csv;*.txt;*.tsv"), width: 220));
        tiles.Children.Add(PagePart.Tile(Ic.Database, "Access database", "Copy tables, relationships and queries from an .accdb or .mdb file.", () => Import("Access databases (*.accdb;*.mdb)|*.accdb;*.mdb"), width: 220));
        tiles.Children.Add(PagePart.Tile(Ic.DbMultiple, "DataHawk or SQLite", "Import tables and objects, or link to tables in another .dhdb or .sqlite file.", () => Import("DataHawk and SQLite (*.dhdb;*.db;*.sqlite;*.sqlite3)|*.dhdb;*.db;*.sqlite;*.sqlite3"), width: 220));
        tiles.Children.Add(PagePart.Tile(Ic.Braces, "JSON or XML", "Import records from a .json or .xml file.", () => Import("JSON and XML (*.json;*.xml)|*.json;*.xml"), width: 220));
        tiles.Children.Add(PagePart.Tile(Ic.Plug, "ODBC database", "SQL Server, MySQL, PostgreSQL… through an ODBC connection.", Odbc, width: 220));
        tiles.Children.Add(PagePart.Tile(Ic.MailTemplate, "Mail merge", "Fill a Word, web or text template once for every record.", MailMerge, width: 220));
        sp.Children.Add(tiles);

        // Linked tables
        sp.Children.Add(PagePart.Section("LINKED TABLE MANAGER").Also(s => s.Margin = new Thickness(0, 14, 0, 12)));
        var links = new StackPanel();
        if (db.Links.Count == 0) links.Children.Add(Ui.Text("No linked tables. Import a DataHawk or SQLite database and choose Link to use its tables live, or link to Excel, CSV, Access or ODBC for a copy that refreshes.", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(14, 12, 14, 12); t.TextWrapping = TextWrapping.Wrap; }));
        foreach (var l in db.Links)
        {
            var link = l;
            bool missing = db.LinkIsMissing(l);
            string what = l.Kind == "DataHawk"
                ? $"{(l.IsBackEnd ? "Back end" : "Live link")}  ·  {db.Tables.Count(t => t.Schema == l.Alias)} tables"
                : $"{l.Kind} copy of {(l.SourceTable.Length > 0 ? l.SourceTable : Path.GetFileName(l.Source))} as {l.LocalName}  ·  refreshed {When.Ago(l.LastRefreshed).ToLowerInvariant()}" + (l.RefreshOnOpen ? " · refreshes on open" : "");
            var buttons = new List<UIElement>();
            if (l.Kind != "DataHawk") buttons.Add(Ui.IconAction(Ic.Refresh, "Refresh now", () => { int n = ImportExport.Refresh(db, link); db.Load(); db.RaiseChanged(); Toaster.Show($"{link.LocalName} refreshed: {n:#,##0} records."); main.RefreshPage(); }, 13));
            if (l.Kind != "ODBC") buttons.Add(Ui.IconAction(Ic.FolderLink, "Relink (the file moved)", () => Relink(link), 13));
            buttons.Add(Ui.IconAction(Ic.Unlink, "Remove the link", () => RemoveLink(link), 13));
            links.Children.Add(PagePart.Row(missing ? Ic.Warning : Ic.Link, l.Kind == "DataHawk" ? Path.GetFileName(l.Source) : l.LocalName, (missing ? "NOT FOUND  ·  " : "") + what + "  ·  " + l.Source, () => { }, buttons.ToArray()));
        }
        sp.Children.Add(Ui.Card(links, new Thickness(6, 4, 6, 4)));

        // Saved imports and exports
        sp.Children.Add(PagePart.Section("SAVED IMPORTS AND EXPORTS").Also(s => s.Margin = new Thickness(0, 22, 0, 12)));
        var specs = new StackPanel();
        var all = ImportExport.Specs(db);
        if (all.Count == 0) specs.Children.Add(Ui.Text("Tick “Save these steps” when you import or export to run it again with one click (or from a macro).", muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(14, 12, 14, 12); t.TextWrapping = TextWrapping.Wrap; }));
        foreach (var s in all)
        {
            var spec = s;
            string detail = $"{s.Direction} {s.Format}  ·  {(s.Direction == "Import" ? $"{Path.GetFileName(s.Source)} → {s.Target}" : $"{s.Object} → {Path.GetFileName(s.Target)}")}" + (s.LastRun > DateTime.MinValue ? $"  ·  last run {When.Ago(s.LastRun).ToLowerInvariant()}" : "");
            specs.Children.Add(PagePart.Row(s.Direction == "Import" ? Ic.Import : Ic.Export, s.Name, detail, () => RunSpec(spec),
                Ui.IconAction(Ic.Play, "Run", () => RunSpec(spec), 13),
                Ui.IconAction(Ic.Delete, "Delete", () => { ImportExport.DeleteSpec(db, spec.Name); main.RefreshPage(); }, 13)));
        }
        sp.Children.Add(Ui.Card(specs, new Thickness(6, 4, 6, 4)));

        // Export shortcuts
        sp.Children.Add(PagePart.Section("EXPORT").Also(s => s.Margin = new Thickness(0, 22, 0, 12)));
        var exp = new StackPanel();
        foreach (var src in db.RecordSources.Take(12))
        {
            string name = src;
            exp.Children.Add(PagePart.Row(db.Table(src) != null ? Ic.Table : Ic.Query, src, db.Table(src) is { } t ? t.RecordCountText : "Query", () => Export(name),
                Ui.IconAction(Ic.Export, "Export", () => Export(name), 13)));
        }
        if (db.RecordSources.Count() > 12) exp.Children.Add(Ui.Text("Right-click any table or query in the Navigation Pane to export it.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(14, 8, 14, 10)));
        sp.Children.Add(Ui.Card(exp, new Thickness(6, 4, 6, 4)));
        Content = sp;
    }

    private void Done(string message)
    {
        _db.Load();
        _db.RaiseChanged();
        Toaster.Show(message);
        _main.RefreshPage();
    }

    // ===================== Import =====================

    public void Import(string? filter = null)
    {
        string? path = FileActions.PickFile(filter ?? ImportExport.ImportFilter, "Import from");
        if (path == null) return;
        ImportPath(path);
    }

    public void ImportPath(string path)
    {
        string format = ImportExport.FormatOf(path);
        switch (format)
        {
            case "DataHawk": ImportDatabase(path); return;
            case "Access": ImportAccess(path); return;
        }
        // CSV, text, Excel, JSON, XML
        string? sheet = null;
        var sheets = format == "Excel" ? ImportExport.ExcelSheets(path) : [];
        var sheetBox = new ComboBox();
        foreach (var s in sheets) sheetBox.Items.Add(s);
        if (sheets.Count > 0) sheetBox.SelectedIndex = 0;
        var header = HawkDialog.Check("The first row has the field names", true);
        var delimiters = new[] { ",", "\t", ";", "|" };
        var delim = HawkDialog.Choices(["Comma", "Tab", "Semicolon", "Pipe"], Math.Max(0, Array.IndexOf(delimiters, ImportExport.GuessDelimiter(path).ToString())));
        var into = HawkDialog.Choices(["A new table", "Add to a table", "Link (refreshing copy)"]);
        var name = new TextBox { Text = UniqueTable(ImportExport.CleanName(Path.GetFileNameWithoutExtension(path))) };
        var existing = new ComboBox();
        foreach (var t in _db.Tables.Where(t => !t.IsLinked)) existing.Items.Add(t.Name);
        if (existing.Items.Count > 0) existing.SelectedIndex = 0;
        var save = HawkDialog.Check("Save these steps to run again later");
        var preview = new ContentControl { MaxHeight = 190, Margin = new Thickness(0, 0, 0, 10) };
        void Preview()
        {
            try
            {
                var raw = ImportExport.Read(path, sheetBox.SelectedItem as string, header.IsChecked == true, delimiters[delim.SelectedIndex][0], limit: 6);
                var dt = new DataTable();
                foreach (var c in raw.Columns) dt.Columns.Add(c);
                foreach (var r in raw.Rows) dt.Rows.Add(r.Select(v => v ?? DBNull.Value).Take(raw.Columns.Count).ToArray());
                preview.Content = ResultGrid.Make(dt, fontSize: 12).Also(g => g.MaxHeight = 190);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or System.Text.Json.JsonException or System.Xml.XmlException or DbUserException or InvalidOperationException)
            {
                preview.Content = Ui.Wrap("Couldn't read it: " + ex.Message, size: 12.5);
            }
        }
        header.Click += (_, _) => Preview();
        delim.Changed += Preview;
        sheetBox.SelectionChanged += (_, _) => Preview();
        Preview();
        var body = new StackPanel { Width = 520 };
        body.Children.Add(HawkDialog.Field("Preview", preview));
        if (sheets.Count > 1) body.Children.Add(HawkDialog.Field("Sheet", sheetBox));
        if (format == "CSV") body.Children.Add(HawkDialog.Field("Separated by", delim));
        if (format is "CSV" or "Excel") body.Children.Add(header);
        body.Children.Add(HawkDialog.Field("Put the records in", into));
        var nameField = HawkDialog.Field("New table name", name);
        var existingField = HawkDialog.Field("Table", existing);
        body.Children.Add(nameField);
        body.Children.Add(existingField);
        void Toggle() { existingField.Visibility = into.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed; nameField.Visibility = into.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible; save.Visibility = into.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible; }
        into.Changed += Toggle;
        Toggle();
        body.Children.Add(save);
        var err = Ui.Wrap("", size: 12.5);
        err.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        body.Children.Add(err);
        if (!HawkDialog.Form($"Import {Path.GetFileName(path)}", null, body, "Import", Ic.Import, () =>
        {
            if (into.SelectedIndex == 1) return existing.SelectedItem != null;
            string? p = DhDatabase.NameProblem(name.Text.Trim(), "table name") ?? (_db.NameInUse(name.Text.Trim(), ObjectKind.Table) ? "There's already a table or query with that name." : null);
            err.Text = p ?? "";
            return p == null;
        })) return;
        sheet = sheetBox.SelectedItem as string;
        string target = into.SelectedIndex == 1 ? (string)existing.SelectedItem : name.Text.Trim();
        if (into.SelectedIndex == 2)
        {
            var lr = ImportExport.LinkCopy(_db, format == "Excel" ? "Excel" : "File", path, sheet ?? "", target);
            Done($"Linked {target}: {lr.Rows:#,##0} records.");
            return;
        }
        var result = ImportExport.ImportFile(_db, path, target, append: into.SelectedIndex == 1, sheet: sheet, header: header.IsChecked == true, delimiter: delimiters[delim.SelectedIndex][0]);
        if (save.IsChecked == true)
            ImportExport.SaveSpec(_db, new TransferSpec { Name = $"Import {Path.GetFileNameWithoutExtension(path)}", Direction = "Import", Format = format, Source = path, Target = target, Object = sheet ?? "", Append = into.SelectedIndex == 1, FirstRowHasNames = header.IsChecked == true, Delimiter = delimiters[delim.SelectedIndex], LastRun = DateTime.Now, LastCount = result.Rows });
        Done(result.Summary);
        if (result.Errors.Count > 0) HawkDialog.Info("Some values didn't fit", string.Join("\n", result.Errors.Take(12)) + (result.Errors.Count > 12 ? $"\n…and {result.Errors.Count - 12} more." : ""), Ic.Warning);
        _main.OpenObject(ObjectKind.Table, target);
    }

    private string UniqueTable(string baseName)
    {
        string n = baseName.Length > 0 ? baseName : "Imported";
        string name = n;
        int i = 1;
        while (_db.NameInUse(name, ObjectKind.Table)) name = n + ++i;
        return name;
    }

    private void ImportDatabase(string path)
    {
        string? password = null;
        DhDatabase? other = null;
        while (other == null)
        {
            try { other = DhDatabase.Open(path, password); }
            catch (WrongPasswordException)
            {
                password = HawkDialog.Password("Password needed", $"{Path.GetFileName(path)} is encrypted. Type its password.", password == null ? null : "That password isn't right.");
                if (password == null) return;
            }
        }
        List<string> tables;
        List<DbObject> objects;
        using (other)
        {
            tables = other.Tables.Where(t => t.Schema == "main").Select(t => t.Name).ToList();
            objects = other.Objects.ToList();
        }
        var mode = HawkDialog.Choices(["Import (copy them in)", "Link (use them live)"]);
        var checks = new StackPanel();
        foreach (var t in tables) checks.Children.Add(new CheckBox { Content = "Table: " + t, Tag = (ObjectKind.Table, t), IsChecked = true, Margin = new Thickness(0, 2, 0, 2) });
        foreach (var o in objects) checks.Children.Add(new CheckBox { Content = $"{Glyphs.Singular(o.Kind)[..1].ToUpperInvariant()}{Glyphs.Singular(o.Kind)[1..]}: {o.Name}", Tag = (o.Kind, o.Name), IsChecked = true, Margin = new Thickness(0, 2, 0, 2) });
        var body = new StackPanel { Width = 460 };
        body.Children.Add(HawkDialog.Field("How", mode, "Linking keeps the tables in the other file, so changes show up in both. Objects (queries, forms…) can only be imported."));
        body.Children.Add(HawkDialog.Field("What", new ScrollViewer { Content = checks, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
        var rels = HawkDialog.Check("Include the relationships between them", true);
        body.Children.Add(rels);
        if (!HawkDialog.Form($"Get data from {Path.GetFileName(path)}", null, body, "OK", Ic.DbMultiple)) return;
        if (mode.SelectedIndex == 1)
        {
            _db.LinkDatabase(path, password);
            Done($"Linked {tables.Count} table{(tables.Count == 1 ? "" : "s")} from {Path.GetFileName(path)}.");
            return;
        }
        var picked = checks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => ((ObjectKind, string))c.Tag).ToList();
        var done = ImportExport.ImportDataHawk(_db, path, password, picked.Where(p => p.Item1 == ObjectKind.Table).Select(p => p.Item2), picked.Where(p => p.Item1 != ObjectKind.Table), rels.IsChecked == true);
        Done($"Imported {done.Count} object{(done.Count == 1 ? "" : "s")}.");
        _main.RebuildRuntime();
    }

    private void ImportAccess(string path)
    {
        string? password = null;
        List<string> tables;
        while (true)
        {
            try { tables = ImportExport.AccessTables(path, password); break; }
            catch (WrongPasswordException)
            {
                password = HawkDialog.Password("Password needed", $"{Path.GetFileName(path)} has a database password.", password == null ? null : "That password isn't right.");
                if (password == null) return;
            }
        }
        var checks = new StackPanel();
        foreach (var t in tables) checks.Children.Add(new CheckBox { Content = t, Tag = t, IsChecked = true, Margin = new Thickness(0, 2, 0, 2) });
        var queries = HawkDialog.Check("Also import queries (saved as SQL)", true);
        var link = HawkDialog.Check("Link instead (a copy that refreshes from the Access file)");
        var body = new StackPanel { Width = 420 };
        body.Children.Add(HawkDialog.Field("Tables", new ScrollViewer { Content = checks, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
        body.Children.Add(queries);
        body.Children.Add(link);
        if (!HawkDialog.Form($"Import from {Path.GetFileName(path)}", "Copies the tables, their fields and relationships into this database.", body, "Import", Ic.Database)) return;
        var picked = checks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        if (link.IsChecked == true)
        {
            foreach (var t in picked) ImportExport.LinkCopy(_db, "Access", path, t, UniqueTable(ImportExport.CleanName(t)), password);
            Done($"Linked {picked.Count} table{(picked.Count == 1 ? "" : "s")} from Access.");
            return;
        }
        var done = ImportExport.ImportAccess(_db, path, password, picked, queries.IsChecked == true);
        Done($"Imported {done.Count} object{(done.Count == 1 ? "" : "s")} from Access.");
    }

    private void Odbc()
    {
        var conn = new TextBox { MinWidth = 440, Text = "DSN=", ToolTip = "A DSN, or a full connection string like Driver={SQL Server};Server=…;Database=…;Trusted_Connection=yes;" };
        var tables = new ComboBox();
        var status = Ui.Wrap("", muted: true, size: 12.5);
        var connect = Ui.LabeledButton("Connect", Ic.Plug, () =>
        {
            tables.Items.Clear();
            try
            {
                foreach (var t in ImportExport.OdbcTables(conn.Text.Trim())) tables.Items.Add(t);
                if (tables.Items.Count > 0) tables.SelectedIndex = 0;
                status.Text = $"{tables.Items.Count} tables found.";
            }
            catch (Exception ex) when (ex is System.Data.Odbc.OdbcException or InvalidOperationException or ArgumentException or DbUserException) { status.Text = "Couldn't connect: " + ex.Message; }
        }, "GhostButton").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 10); });
        var name = new TextBox();
        tables.SelectionChanged += (_, _) => name.Text = tables.SelectedItem is string s ? UniqueTable(ImportExport.CleanName(s.Split('.').Last())) : "";
        var mode = HawkDialog.Choices(["Import", "Link (refreshing copy)"]);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Connection", conn));
        body.Children.Add(connect);
        body.Children.Add(status);
        body.Children.Add(HawkDialog.Field("Table", tables));
        body.Children.Add(HawkDialog.Field("Name here", name));
        body.Children.Add(HawkDialog.Field("How", mode));
        if (!HawkDialog.Form("ODBC database", "Needs the ODBC driver for that database installed on this computer.", body, "OK", Ic.Plug, () => tables.SelectedItem != null && name.Text.Trim().Length > 0)) return;
        string target = name.Text.Trim();
        if (mode.SelectedIndex == 1)
        {
            var r = ImportExport.LinkCopy(_db, "ODBC", conn.Text.Trim(), (string)tables.SelectedItem, target);
            Done($"Linked {target}: {r.Rows:#,##0} records.");
        }
        else
        {
            var raw = ImportExport.ReadOdbc(conn.Text.Trim(), (string)tables.SelectedItem);
            var r = ImportExport.ImportRows(_db, target, raw, append: false);
            Done(r.Summary);
        }
    }

    private void Relink(TableLink link)
    {
        string? path = FileActions.PickFile(link.Kind == "DataHawk" ? "DataHawk and SQLite (*.dhdb;*.db;*.sqlite)|*.dhdb;*.db;*.sqlite" : "All files (*.*)|*.*", "Where is " + Path.GetFileName(link.Source) + " now?");
        if (path == null) return;
        if (link.Kind == "DataHawk") _db.Relink(link, path);
        else { link.Source = path; _db.SaveLinks(); ImportExport.Refresh(_db, link); }
        Done("Relinked.");
    }

    private void RemoveLink(TableLink link)
    {
        string what = link.Kind == "DataHawk" ? $"The tables from {Path.GetFileName(link.Source)} disappear from this database (the file isn't changed)." : $"{link.LocalName} stays as an ordinary table but stops refreshing.";
        if (!SelfTest.IsRunning && !HawkDialog.Confirm("Remove the link?", what, "Remove", glyph: Ic.Unlink)) return;
        _db.RemoveLink(link);
        Done("Link removed.");
    }

    private void RunSpec(TransferSpec spec)
    {
        string message = ImportExport.RunSpec(_db, spec);
        Done(message);
    }

    // ===================== Export =====================

    public void Export(string? source)
    {
        var src = new ComboBox { MinWidth = 300 };
        foreach (var s in _db.RecordSources) src.Items.Add(s);
        src.SelectedItem = source ?? (src.Items.Count > 0 ? src.Items[0] : null);
        var formats = new[] { ".xlsx", ".csv", ".txt", ".json", ".xml", ".html", ".pdf", ".dhdb" };
        var format = HawkDialog.Choices(["Excel", "CSV", "Text", "JSON", "XML", "Web page", "PDF", "DataHawk"]);
        var save = HawkDialog.Check("Save these steps to run again later");
        var open = HawkDialog.Check("Open the file when it's done", !SelfTest.IsRunning);
        var body = new StackPanel();
        body.Children.Add(HawkDialog.Field("Table or query", src));
        body.Children.Add(HawkDialog.Field("Format", format, "PDF makes a quick report of the records. DataHawk copies the table (or query results) into another .dhdb file."));
        body.Children.Add(save);
        body.Children.Add(open);
        if (!HawkDialog.Form("Export", null, body, "Next", Ic.Export, () => src.SelectedItem != null)) return;
        string name = (string)src.SelectedItem;
        string ext = formats[format.SelectedIndex];
        string? path = FileActions.PickSavePath(FileActions.SafeFileName(name) + ext, $"{format.SelectedText} (*{ext})|*{ext}", "Export to");
        if (path == null) return;
        ExportTo(name, path);
        if (save.IsChecked == true && ext != ".pdf")
            ImportExport.SaveSpec(_db, new TransferSpec { Name = $"Export {name} to {format.SelectedText}", Direction = "Export", Format = ImportExport.FormatOf(path), Object = name, Target = path, LastRun = DateTime.Now });
        Toaster.Show($"Exported {name} to {Path.GetFileName(path)}.");
        if (open.IsChecked == true && ext != ".dhdb") FileActions.Open(path);
        _main.RefreshPage();
    }

    public void ExportTo(string source, string path)
    {
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var def = _db.Object(ObjectKind.Report, source) is { } ro ? Reports.Def(ro) : Reports.AutoReport(_db, source);
            var data = Reports.Data(_db, def, "", QueryEditor.Ask);
            if (data == null) return;
            Reports.SavePdf(Reports.Layout(_db, def, data, def.Title.Length > 0 ? def.Title : source), path, source);
            return;
        }
        ImportExport.Export(_db, source, path, QueryEditor.Ask);
    }

    // ===================== Mail merge =====================

    private void MailMerge()
    {
        var src = new ComboBox { MinWidth = 300 };
        foreach (var s in _db.RecordSources) src.Items.Add(s);
        if (src.Items.Count > 0) src.SelectedIndex = 0;
        var template = new TextBox { MinWidth = 300 };
        var browse = Ui.LabeledButton("Choose…", Ic.FolderOpen, () => { if (FileActions.PickFile("Templates (*.docx;*.html;*.htm;*.txt)|*.docx;*.html;*.htm;*.txt", "Choose the template") is { } p) template.Text = p; }, "GhostButton").Also(b => { b.Margin = new Thickness(0, 6, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; });
        var fields = Ui.Wrap("", muted: true, size: 12);
        void Fields() => fields.Text = src.SelectedItem is string s ? "Placeholders: " + string.Join(", ", Queries.FieldsOf(_db, s).Select(f => $"«{f}»")) : "";
        src.SelectionChanged += (_, _) => Fields();
        Fields();
        var body = new StackPanel { Width = 460 };
        body.Children.Add(HawkDialog.Field("Records from", src));
        body.Children.Add(HawkDialog.Field("Template", new StackPanel().Also(s => { s.Children.Add(template); s.Children.Add(browse); }), "A Word document (.docx), web page or text file with «Field» or {Field} where values go."));
        body.Children.Add(fields);
        if (!HawkDialog.Form("Mail merge", "Makes one document with a page for every record.", body, "Next", Ic.MailTemplate, () => src.SelectedItem != null && File.Exists(template.Text.Trim()))) return;
        string ext = Path.GetExtension(template.Text);
        string? output = FileActions.PickSavePath(Path.GetFileNameWithoutExtension(template.Text) + " (merged)" + ext, $"Same as the template (*{ext})|*{ext}", "Save the merged document");
        if (output == null) return;
        int n = ImportExport.MailMerge(_db, (string)src.SelectedItem, template.Text.Trim(), output);
        Toaster.Show($"Merged {n:#,##0} record{(n == 1 ? "" : "s")} into {Path.GetFileName(output)}.");
        if (!SelfTest.IsRunning) FileActions.Open(output);
    }
}
