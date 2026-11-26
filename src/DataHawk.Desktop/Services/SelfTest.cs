using System.IO;
using System.Windows;
using System.Windows.Threading;
using DataHawk.Models;
using DataHawk.Views;

namespace DataHawk.Services;

/// <summary>
/// <c>DataHawk.exe --self-test &lt;file&gt;</c>: checks the sample data, then opens every page in light and dark mode,
/// every table in Datasheet and Design view, moves through every record, sorts by every field both ways, searches,
/// opens and closes tabs, and draws every relationships diagram. Writes PASS/FAIL lines to the file and exits with
/// the number of failures. Used by CI.
/// </summary>
public static class SelfTest
{
    public static string? OutputFile { get; set; }
    public static bool IsRunning => OutputFile != null;

    private static readonly List<string> Lines = [];
    private static int _failures;

    public static void RecordUnhandled(Exception ex) => Fail("unhandled", ex);

    private static void Pass(string what) => Lines.Add($"PASS  {what}");

    private static void Fail(string what, Exception ex)
    {
        _failures++;
        Lines.Add($"FAIL  {what}: {ex.GetType().Name}: {ex.Message}");
    }

    private static async Task Check(string what, Func<Task> action)
    {
        try { await action(); Pass(what); }
        catch (Exception ex) { Fail(what, ex); }
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static Task Idle() => Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static async Task<WorkspaceView> Workspace(MainWindow window, DbTable table)
    {
        window.OpenTable(table);
        await Idle();
        var view = window.CurrentPage as WorkspaceView ?? throw new InvalidOperationException("Tables page not shown");
        Expect(view.Table == table, $"opened {table.Name} but the workspace shows {view.Table?.Name ?? "nothing"}");
        return view;
    }

    private static bool IsSorted(WorkspaceView view, int field, bool ascending)
    {
        var values = view.VisibleRows.Select(r => r[field]).ToList();
        for (int i = 1; i < values.Count; i++)
        {
            int c = Values.Compare(values[i - 1], values[i]);
            if (ascending ? c > 0 : c < 0) return false;
        }
        return true;
    }

    public static async Task<int> RunAsync(MainWindow window)
    {
        Lines.Add($"DataHawk {App.VersionText} self-test, {DateTime.Now:yyyy-MM-dd h:mm tt}");

        await Check("sample databases are well formed", () =>
        {
            foreach (var d in SampleDatabases.All)
            {
                Expect(d.Tables.Length > 0, $"{d.FileName} has no tables");
                Expect(d.First.Database == d, $"{d.FileName}: start table isn't linked");
                foreach (var t in d.Tables)
                {
                    Expect(t.Database == d, $"{t.Name} isn't linked to {d.FileName}");
                    Expect(t.Fields.Count(f => f.PrimaryKey) == 1, $"{d.Title}.{t.Name} should have exactly one primary key");
                    Expect(t.Fields.Select(f => f.Name).Distinct().Count() == t.Fields.Length, $"{d.Title}.{t.Name} has duplicate field names");
                    Expect(d.Diagram.ContainsKey(t.Name), $"{d.Title}.{t.Name} has no place in the relationships diagram");
                    var keys = new HashSet<object?>();
                    foreach (var row in t.Rows)
                    {
                        Expect(row.Length == t.Fields.Length, $"{d.Title}.{t.Name}: a record has {row.Length} values for {t.Fields.Length} fields");
                        Expect(keys.Add(row[t.KeyIndex]), $"{d.Title}.{t.Name}: duplicate key {row[t.KeyIndex]}");
                        for (int c = 0; c < t.Fields.Length; c++)
                        {
                            var f = t.Fields[c];
                            var v = row[c];
                            if ((f.Required || f.PrimaryKey) && f.Type != FieldType.YesNo) Expect(v != null, $"{d.Title}.{t.Name}.{f.Name} is required but empty");
                            if (v == null) continue;
                            bool ok = f.Type switch
                            {
                                FieldType.AutoNumber or FieldType.Lookup or FieldType.Attachment => v is int,
                                FieldType.Number => v is int or double,
                                FieldType.Currency => v is decimal,
                                FieldType.DateTime => v is DateTime,
                                FieldType.YesNo => v is bool,
                                _ => v is string,
                            };
                            Expect(ok, $"{d.Title}.{t.Name}.{f.Name}: {v.GetType().Name} value for a {f.TypeText} field");
                        }
                    }
                }
                foreach (var r in d.Relationships)
                {
                    var p = d.Table(r.PrimaryTable) ?? throw new InvalidOperationException($"{d.Title}: relationship from missing table {r.PrimaryTable}");
                    var q = d.Table(r.RelatedTable) ?? throw new InvalidOperationException($"{d.Title}: relationship to missing table {r.RelatedTable}");
                    int pi = p.IndexOf(r.PrimaryField), qi = q.IndexOf(r.RelatedField);
                    Expect(pi >= 0 && p.Fields[pi].PrimaryKey, $"{d.Title}: {r.PrimaryTable}.{r.PrimaryField} isn't the primary key");
                    Expect(qi >= 0, $"{d.Title}: {r.RelatedTable}.{r.RelatedField} doesn't exist");
                    var ids = p.Rows.Select(x => x[pi]).ToHashSet();
                    foreach (var row in q.Rows)
                        Expect(row[qi] == null || ids.Contains(row[qi]), $"{d.Title}: {r.RelatedTable}.{r.RelatedField} = {row[qi]} has no matching {r.PrimaryTable} (referential integrity)");
                    Expect(q.Fields[qi].Type == FieldType.Lookup && q.Fields[qi].LookupFrom == $"{r.PrimaryTable}.{r.PrimaryField}", $"{d.Title}: {r.RelatedTable}.{r.RelatedField} should be a lookup to {r.PrimaryTable}.{r.PrimaryField}");
                }
                foreach (var o in d.Objects.Where(o => o.Source.Length > 0))
                    Expect(d.Table(o.Source) != null || d.Objects.Any(x => x.Name == o.Source), $"{d.Title}: {o.Name} is based on missing {o.Source}");
            }
            return Task.CompletedTask;
        });

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            foreach (var module in ModuleCatalog.All)
            {
                await Check($"{mode}: {module.Title}", async () =>
                {
                    window.GoTo(module.Key, force: true);
                    await Idle();
                    Expect(window.CurrentPage != null, "no page shown");
                });
            }

            foreach (var db in SampleDatabases.All)
            {
                foreach (var table in db.Tables)
                {
                    await Check($"{mode}: browse {db.Title}.{table.Name}", async () =>
                    {
                        var view = await Workspace(window, table);
                        Expect(view.View == TableView.Datasheet, "doesn't open in Datasheet view");
                        Expect(view.VisibleRowCount == table.RecordCount, $"{view.VisibleRowCount} rows shown for {table.RecordCount} records");
                        Expect(view.CurrentRecord == (table.RecordCount > 0 ? 1 : 0), $"starts on record {view.CurrentRecord}");
                        for (int i = 2; i <= table.RecordCount; i++) { view.NextRecord(); Expect(view.CurrentRecord == i, $"Next went to {view.CurrentRecord}, expected {i}"); }
                        view.NextRecord();
                        Expect(view.CurrentRecord == table.RecordCount, "Next went past the last record");
                        view.FirstRecord();
                        Expect(view.CurrentRecord == 1, "First record");
                        view.PreviousRecord();
                        Expect(view.CurrentRecord == 1, "Previous went before the first record");
                        view.LastRecord();
                        Expect(view.CurrentRecord == table.RecordCount, "Last record");
                        view.SelectRecord(999);
                        Expect(view.CurrentRecord == table.RecordCount, "record 999 wasn't clamped");
                        await Idle();
                    });

                    await Check($"{mode}: sort {db.Title}.{table.Name} by every field", async () =>
                    {
                        var view = await Workspace(window, table);
                        for (int f = 0; f < table.Fields.Length; f++)
                        {
                            view.SelectRecord(Math.Min(2, table.RecordCount));
                            var current = view.CurrentValues;
                            view.SortBy(f, true);
                            Expect(IsSorted(view, f, true), $"{table.Fields[f].Name} A to Z isn't in order");
                            Expect(view.CurrentValues == current, $"sorting by {table.Fields[f].Name} lost the current record");
                            view.SortBy(f, false);
                            Expect(IsSorted(view, f, false), $"{table.Fields[f].Name} Z to A isn't in order");
                            Expect(view.VisibleRowCount == table.RecordCount, "sorting changed the number of records");
                        }
                        view.ClearSort();
                        Expect(view.SortField == -1, "Remove sort didn't");
                        Expect(view.VisibleRows.First() == table.Rows[0], "Remove sort didn't restore the original order");
                        await Idle();
                    });

                    await Check($"{mode}: search and Design view on {db.Title}.{table.Name}", async () =>
                    {
                        var view = await Workspace(window, table);
                        var sample = Values.Show(table.Fields[1], table.Rows[0][1]);
                        if (sample.Length > 0)
                        {
                            view.SetSearch(sample);
                            await Idle();
                            Expect(view.VisibleRowCount >= 1 && view.VisibleRowCount <= table.RecordCount, $"search for “{sample}” found {view.VisibleRowCount}");
                            Expect(view.VisibleRows.Any(r => r == table.Rows[0]), $"search for “{sample}” missed the record it came from");
                        }
                        view.SetSearch("zzqx-nothing-matches");
                        Expect(view.VisibleRowCount == 0 && view.CurrentRecord == 0, "a search with no matches still shows records");
                        view.NextRecord();
                        view.SetSearch("");
                        Expect(view.VisibleRowCount == table.RecordCount, "clearing the search didn't bring every record back");

                        view.SetView(TableView.Design);
                        await Idle();
                        Expect(view.View == TableView.Design, "Design view not shown");
                        for (int f = 0; f < table.Fields.Length; f++) { view.SelectField(f); Expect(view.SelectedField == f, $"field {f} not selected"); }
                        view.SelectField(99);
                        Expect(view.SelectedField == table.Fields.Length - 1, "field 99 wasn't clamped");
                        view.SetInfoPanel(true);
                        await Idle();
                        Expect(view.InfoPanelOpen, "details panel didn't open");
                        view.SetView(TableView.Datasheet);
                        view.SetInfoPanel(false);
                        await Idle();
                    });
                }

                await Check($"{mode}: tabs and Navigation Pane in {db.Title}", async () =>
                {
                    var view = await Workspace(window, db.Tables[0]);
                    foreach (var t in db.Tables) view.OpenTable(t);
                    Expect(view.TabCount == db.Tables.Length, $"{view.TabCount} tabs for {db.Tables.Length} tables");
                    view.OpenTable(db.Tables[0]);
                    Expect(view.TabCount == db.Tables.Length && view.Table == db.Tables[0], "opening an open table added a tab");
                    Expect(view.NavTableCount == db.Tables.Length, $"Navigation Pane lists {view.NavTableCount} tables");
                    view.SetNavFilter(db.Tables[^1].Name);
                    Expect(view.NavTableCount >= 1, "Navigation Pane search found nothing");
                    view.SetNavFilter("zzqx");
                    Expect(view.NavTableCount == 0, "Navigation Pane search for nonsense found tables");
                    view.SetNavFilter("");
                    view.ToggleObjectGroup(ObjectKind.Table);
                    Expect(view.NavTableCount == 0, "collapsed Tables group still lists tables");
                    view.ToggleObjectGroup(ObjectKind.Table);
                    view.SetNavPane(false);
                    Expect(!view.NavPaneOpen, "Navigation Pane didn't hide");
                    view.SetNavPane(true);

                    window.GoTo("home", force: true);
                    await Idle();
                    window.GoTo("tables", force: true);
                    await Idle();
                    view = window.CurrentPage as WorkspaceView ?? throw new InvalidOperationException("Tables page not shown");
                    Expect(view.TabCount == db.Tables.Length, "tabs weren't kept while visiting Home");

                    foreach (var t in Enumerable.Reverse(db.Tables).ToList()) view.CloseTable(t);
                    await Idle();
                    Expect(view.TabCount == 0 && view.Table == null, "closing every tab left something open");
                    view.OpenTable(db.First);
                    Expect(view.TabCount == 1, "reopening a table after closing all tabs");
                });

                await Check($"{mode}: relationships in {db.Title}", async () =>
                {
                    window.OpenRelationships(db);
                    await Idle();
                    var view = window.CurrentPage as RelationshipsView ?? throw new InvalidOperationException("Relationships page not shown");
                    Expect(view.Database == db, "wrong database");
                    Expect(view.BoxCount == db.Tables.Length, $"{view.BoxCount} boxes for {db.Tables.Length} tables");
                    Expect(view.LineCount == db.Relationships.Length, $"{view.LineCount} lines for {db.Relationships.Length} relationships");
                    foreach (var r in db.Relationships) { view.Select(r); Expect(view.Selected == r, "relationship not selected"); }
                    view.Select(null);
                    var name = db.Tables[0].Name;
                    var before = view.PositionOf(name);
                    view.MoveTable(name, before.X + 50, before.Y + 30);
                    await Idle();
                    Expect(Math.Abs(view.PositionOf(name).X - before.X - 50) < 0.1, "dragging a table didn't move it");
                    view.ResetLayout();
                    Expect(Math.Abs(view.PositionOf(name).X - before.X) < 0.1, "Reset layout didn't put the table back");
                });
            }

            await Check($"{mode}: Databases filters", async () =>
            {
                window.GoTo("databases", force: true);
                await Idle();
                var view = window.CurrentPage as DatabasesView ?? throw new InvalidOperationException("Databases page not shown");
                foreach (var f in Enum.GetValues<DbFilter>())
                {
                    view.SetFilter(f);
                    int expected = SampleDatabases.All.Count(d => DatabasesView.Matches(d, f));
                    Expect(view.RowCount == expected, $"filter {DatabasesView.Label(f)}: {view.RowCount} rows, expected {expected}");
                }
                view.SetFilter(DbFilter.All);
                Expect(view.RowCount == SampleDatabases.All.Length, "All databases doesn't list every database");
            });

            await Check($"{mode}: open a database from the sidebar list", async () =>
            {
                var db = SampleDatabases.Fleet;
                window.OpenDatabase(db);
                await Idle();
                var view = window.CurrentPage as WorkspaceView ?? throw new InvalidOperationException("Tables page not shown");
                Expect(window.CurrentDatabase == db && view.Table == db.First, $"opened {view.Table?.Name}");
            });

            await Check($"{mode}: toast", async () => { Toaster.Soon("Self-test"); await Idle(); });
        }
        Lines.Add(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
        try { File.WriteAllLines(OutputFile!, Lines); } catch { /* nothing else we can do */ }
        return _failures;
    }
}
