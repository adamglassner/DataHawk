using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using DataHawk.Models;
using DataHawk.Services.Scripting;
using DataHawk.Views;
using DataHawk.Views.Editors;

namespace DataHawk.Services;

/// <summary>
/// <c>DataHawk.exe --self-test &lt;file&gt;</c>: builds every template database in a temporary folder and exercises the
/// engine (records, validation, design changes, relationships, queries, Access SQL, HawkBasic, macros and data macros,
/// reports and PDF, import/export, linking, encryption, compact, split, analyzers), then drives the UI in light and
/// dark mode: every page, and every table, query, form, report, macro and module in each of its views. Writes
/// PASS/FAIL lines to the file and exits with the number of failures. Used by CI.
/// </summary>
public static class SelfTest
{
    public static string? OutputFile { get; set; }
    public static bool IsRunning => OutputFile != null;

    private static readonly List<string> Lines = [];
    private static readonly List<string> Logged = [];
    private static int _failures;
    private static string _temp = "";

    public static void RecordUnhandled(Exception ex) => Fail("unhandled", ex);
    public static void Log(string text) { Logged.Add(text); if (Logged.Count > 500) Logged.RemoveAt(0); }

    /// <summary>Answers for parameter prompts while testing.</summary>
    public static string ParameterAnswer(string prompt) => prompt.Contains("date", StringComparison.OrdinalIgnoreCase) ? DateTime.Today.ToString("d") : "a";

    private static void Pass(string what) => Lines.Add($"PASS  {what}");

    private static void Fail(string what, Exception ex)
    {
        _failures++;
        var inner = ex is System.Reflection.TargetInvocationException { InnerException: { } ie } ? ie : ex;
        Lines.Add($"FAIL  {what}: {inner.GetType().Name}: {inner.Message}" + (inner.StackTrace is { } st ? " @ " + string.Join(" | ", st.Split('\n').Take(3).Select(s => s.Trim())) : ""));
    }

    private static async Task Check(string what, Func<Task> action)
    {
        try { await action(); Pass(what); }
        catch (Exception ex) { Fail(what, ex); }
    }

    private static Task Check(string what, Action action) => Check(what, () => { action(); return Task.CompletedTask; });

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static Task Idle() => Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static string Temp(string name) => Path.Combine(_temp, name);

    private static DhDatabase Make(string template, string file, bool data = true, string? password = null) =>
        Templates.Create(Templates.Find(template) ?? throw new InvalidOperationException("No template " + template), Temp(file), data, password);

    private static long Count(DhDatabase db, string table, string where = "1=1") => Convert.ToInt64(db.Scalar($"SELECT count(*) FROM {Sql.Q(table)} WHERE {where}"));

    public static async Task<int> RunAsync(MainWindow window)
    {
        Lines.Add($"DataHawk {App.VersionText} self-test, {DateTime.Now:yyyy-MM-dd h:mm tt}");
        _temp = Path.Combine(Path.GetTempPath(), "DataHawkSelfTest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_temp);
        HawkDialog.AutoAnswer = _ => null;
        FileActions.AutoPath = title => Temp("picked-" + title.Replace(' ', '-').Replace("?", "") + ".dhdb");
        App.Settings.ConfirmDeletes = false;
        App.Settings.RecentFiles.Clear();
        try
        {
            EngineTests();
            await UiTests(window);
        }
        catch (Exception ex) { Fail("self-test stopped", ex); }
        Lines.Add("");
        Lines.Add($"{Lines.Count(l => l.StartsWith("PASS"))} passed, {_failures} failed");
        try { File.WriteAllLines(OutputFile!, Lines); } catch { }
        try { window.CloseAllTabs(ask: false); window.CloseDatabase(); } catch { }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_temp, true); } catch { }
        return _failures;
    }

    // ===================== Engine =====================

    private static void EngineTests()
    {
        // Every template, with and without sample data.
        foreach (var t in Templates.All)
        {
            Check($"template {t.Name} builds", () =>
            {
                using var db = Templates.Create(t, Temp($"t-{t.Name.Replace(' ', '_').Replace('&', 'n')}.dhdb"));
                foreach (var table in db.Tables)
                {
                    Expect(table.Fields.Count(f => f.PrimaryKey) >= 1, $"{table.Name} has no primary key");
                    Expect(table.Fields.Select(f => f.Name.ToLowerInvariant()).Distinct().Count() == table.Fields.Count, $"{table.Name} has duplicate fields");
                }
                Expect(db.Rows("PRAGMA foreign_key_check").Count == 0, "sample records break referential integrity");
                foreach (var o in db.ObjectsOf(ObjectKind.Query)) Queries.Run(db, o.Name, ParameterAnswer, _ => false);
                foreach (var o in db.ObjectsOf(ObjectKind.Report))
                {
                    var def = Reports.Def(o);
                    var data = Reports.Data(db, def, "", ParameterAnswer) ?? throw new InvalidOperationException($"{o.Name}: no data");
                    Expect(Reports.Layout(db, def, data, o.Name).Count > 0, $"report {o.Name} has no pages");
                }
                foreach (var o in db.ObjectsOf(ObjectKind.Module)) Expect(BasicRuntime.Check(o.Definition) == null, $"module {o.Name}: {BasicRuntime.Check(o.Definition)}");
                Expect(Macros.DataMacroProblems.Count == 0, "data macro problem: " + string.Join("; ", Macros.DataMacroProblems));
            });
            Check($"template {t.Name} without sample data", () =>
            {
                using var db = Templates.Create(t, Temp($"e-{t.Name.Replace(' ', '_').Replace('&', 'n')}.dhdb"), sampleData: false);
                Expect(db.Tables.All(x => x.RowCount == 0), "has records");
            });
        }

        using var shop = Make("Orders", "shop.dhdb");

        Check("records: add, change, validate, delete", () =>
        {
            var books = shop.Table("Books")!;
            var data = TableData.Load(shop, books);
            data.AutoSave = false;
            int before = data.Table.Rows.Count;
            var row = data.Table.NewRow();
            row["Title"] = "Self-test Book";
            row["Price"] = 12.5m;
            row["InStock"] = 4L;
            row["SupplierID"] = Convert.ToInt64(shop.Scalar("SELECT min(SupplierID) FROM Suppliers"));
            data.Table.Rows.Add(row);
            string? inserted = data.Save(row);
            Expect(inserted == null, "insert failed: " + inserted);
            Expect(data.RowIdOf(row) > 0, "no rowid after insert");
            Expect(Convert.ToInt64(row["BookID"]) > 0, "AutoNumber not read back");
            row["InStock"] = -1L;
            Expect(data.Save(row) != null, "validation rule >=0 wasn't enforced");
            row.RejectChanges();
            var bad = data.Table.NewRow();
            data.Table.Rows.Add(bad);
            Expect(data.Save(bad) != null, "required Title wasn't enforced");
            bad.Delete();
            bad.AcceptChanges();
            Expect(data.Delete([row]) == null, "delete failed");
            Expect(Count(shop, "Books") == before, "record count wrong after delete");
        });

        Check("referential integrity and cascade delete", () =>
        {
            long orders = Count(shop, "Orders");
            bool refused = false;
            try { shop.Exec("INSERT INTO [Orders] (CustomerID, OrderDate) VALUES (999999, '2026-01-01 00:00:00')"); }
            catch (Microsoft.Data.Sqlite.SqliteException) { refused = true; }
            Expect(refused, "an order for a missing customer was allowed");
            long order = Convert.ToInt64(shop.Scalar("SELECT OrderID FROM [Order Details] LIMIT 1"));
            shop.Exec("DELETE FROM [Orders] WHERE OrderID = @o", ("o", order));
            Expect(Count(shop, "Order Details", $"OrderID = {order}") == 0, "order details weren't cascade-deleted");
            Expect(Count(shop, "Orders") == orders - 1, "order not deleted");
        });

        Check("data macro runs when records change", () =>
        {
            long book = Convert.ToInt64(shop.Scalar("SELECT BookID FROM Books WHERE InStock >= 3 LIMIT 1"));
            long stock = Convert.ToInt64(shop.Scalar("SELECT InStock FROM Books WHERE BookID = @b", ("b", book)));
            long order = Convert.ToInt64(shop.Scalar("SELECT OrderID FROM Orders LIMIT 1"));
            shop.Exec("INSERT INTO [Order Details] (OrderID, BookID, Quantity, UnitPrice, Discount) VALUES (@o, @b, 2, 10, 0)", ("o", order), ("b", book));
            long after = Convert.ToInt64(shop.Scalar("SELECT InStock FROM Books WHERE BookID = @b", ("b", book)));
            Expect(after == stock - 2, $"stock went {stock} → {after}, expected {stock - 2}");
        });

        Check("table design: add, rename, retype and delete fields", () =>
        {
            var t = new TableDef { Name = "Gadgets", Fields = [new FieldDef { Name = "ID", Type = FieldType.AutoNumber, PrimaryKey = true }, new FieldDef { Name = "Name", Type = FieldType.ShortText, Size = "50" }, new FieldDef { Name = "Qty", Type = FieldType.ShortText, Size = "10" }] };
            shop.CreateTable(t);
            shop.Exec("INSERT INTO Gadgets (Name, Qty) VALUES ('Widget', '5'), ('Sprocket', '12')");
            var before = shop.Table("Gadgets")!;
            var after = before.Clone();
            foreach (var f in after.Fields) f.OriginalName = f.Name;
            after.Fields[1].Name = "Title";
            after.Fields[2].Type = FieldType.Number;
            after.Fields[2].Size = "Long Integer";
            after.Fields.Add(new FieldDef { Name = "Added", Type = FieldType.DateTime, DefaultValue = "=Date()" });
            Expect(shop.ApplyDesign(before, after, _ => true), "design not applied");
            var g = shop.Table("Gadgets")!;
            Expect(g.Field("Title") != null && g.Field("Name") == null, "rename didn't happen");
            Expect(Convert.ToInt64(shop.Scalar("SELECT sum(Qty) FROM Gadgets")) == 17, "values lost when the type changed");
            var again = g.Clone();
            foreach (var f in again.Fields) f.OriginalName = f.Name;
            again.Fields.RemoveAll(f => f.Name == "Added");
            shop.ApplyDesign(g, again, _ => true);
            Expect(shop.Table("Gadgets")!.Field("Added") == null, "field not deleted");
            shop.RenameTable("Gadgets", "Gizmos");
            Expect(shop.Table("Gizmos") != null && Count(shop, "Gizmos") == 2, "table rename lost records");
            shop.DeleteTable("Gizmos");
            Expect(shop.Table("Gizmos") == null, "table not deleted");
        });

        Check("relationships: add, refuse bad ones, delete", () =>
        {
            var r = new Relationship { PrimaryTable = "Customers", PrimaryField = "CustomerID", RelatedTable = "Orders", RelatedField = "CustomerID" };
            Expect(shop.RelationshipProblem(r) != null, "a duplicate relationship was allowed");
            var existing = shop.Relationships.First(x => x.PrimaryTable == "Suppliers");
            shop.DeleteRelationship(existing);
            Expect(!shop.Relationships.Any(x => x.PrimaryTable == "Suppliers"), "relationship not deleted");
            shop.AddRelationship(new Relationship { PrimaryTable = "Suppliers", PrimaryField = "SupplierID", RelatedTable = "Books", RelatedField = "SupplierID", EnforceIntegrity = true });
            Expect(shop.Relationships.Any(x => x.PrimaryTable == "Suppliers"), "relationship not added");
        });

        Check("Access SQL: dates, wildcards, IIf, Nz, Format, TOP, parameters", () =>
        {
            var r = Queries.RunSql(shop, "SELECT TOP 3 [Title], IIf([InStock] > 0, \"Yes\", \"No\") AS Avail, Nz([Author], \"?\") AS A, Format([Price], \"Currency\") AS P FROM [Books] WHERE [Title] Like \"*\" ORDER BY [Title]");
            Expect(r.Data.Rows.Count == 3, $"TOP 3 returned {r.Data.Rows.Count}");
            var d = Queries.RunSql(shop, "SELECT count(*) AS N FROM [Orders] WHERE [OrderDate] >= #1/1/2000# AND [OrderDate] < DateAdd(\"d\", 1, Date())");
            Expect(Convert.ToInt64(d.Data.Rows[0][0]) == Count(shop, "Orders"), "date literal or DateAdd wrong");
            var p = Queries.RunSql(shop, "SELECT * FROM [Books] WHERE [Author] Like \"*\" & [Which author?] & \"*\"", _ => "zzzz-nobody");
            Expect(p.Data.Rows.Count == 0, "parameter not used");
            var j = Queries.RunSql(shop, "SELECT c.[LastName] & \", \" & c.[FirstName] AS Who, Year([OrderDate]) AS Y FROM [Customers] AS c INNER JOIN [Orders] AS o ON c.[CustomerID] = o.[CustomerID]");
            Expect(j.Data.Rows.Count > 0, "join returned nothing");
        });

        Check("queries: designer, totals, crosstab, saved query as a source", () =>
        {
            var q = new QueryDef
            {
                Type = QueryType.Totals,
                Tables = [new QueryTable { Name = "Books" }],
                Columns = [new QueryColumn { Field = "Genre", Table = "Books", Total = "Group By", Sort = "Ascending" }, new QueryColumn { Field = "InStock", Table = "Books", Total = "Sum" }],
            };
            var r = Queries.Run(shop, q);
            Expect(r.Data.Rows.Count > 1, "totals query returned too little");
            shop.SaveObject(ObjectKind.Query, "Stock by Genre", Defs.Write(q));
            var nested = Queries.RunSql(shop, "SELECT count(*) FROM [Stock by Genre]");
            Expect(Convert.ToInt64(nested.Data.Rows[0][0]) == r.Data.Rows.Count, "saved query as a table gave a different count");
            var x = Queries.Run(shop, "Copies Sold by Genre", ParameterAnswer);
            Expect(x.Data.Columns.Count >= 2, "crosstab has no columns");
            var unmatched = Queries.Run(shop, new QueryDef
            {
                Tables = [new QueryTable { Name = "Customers" }, new QueryTable { Name = "Orders" }],
                Joins = [new QueryJoin { Left = "Customers", LeftField = "CustomerID", Right = "Orders", RightField = "CustomerID", Kind = "Left" }],
                Columns = [new QueryColumn { Field = "*", Table = "Customers" }, new QueryColumn { Field = "OrderID", Table = "Orders", Show = false, Criteria = "Is Null" }],
            });
            Expect(unmatched.Data.Columns.Count > 3, "left join query failed");
        });

        Check("action queries: confirm, cancel, update, make table, append, delete", () =>
        {
            long paid = Count(shop, "Orders", "Paid = 1 AND ShippedDate IS NULL");
            var cancelled = Queries.Run(shop, "Mark Paid Orders Shipped", ParameterAnswer, _ => false);
            Expect(cancelled.Cancelled && Count(shop, "Orders", "Paid = 1 AND ShippedDate IS NULL") == paid, "a cancelled update changed records");
            var done = Queries.Run(shop, "Mark Paid Orders Shipped", ParameterAnswer, _ => true);
            Expect(done.Affected == paid && Count(shop, "Orders", "Paid = 1 AND ShippedDate IS NULL") == 0, $"update changed {done.Affected} of {paid}");
            var make = Queries.Run(shop, new QueryDef { Type = QueryType.MakeTable, Target = "Cheap Books", Tables = [new QueryTable { Name = "Books" }], Columns = [new QueryColumn { Field = "Title", Table = "Books" }, new QueryColumn { Field = "Price", Table = "Books", Criteria = "<15" }] }, null, _ => true);
            Expect(shop.Table("Cheap Books") != null && make.Affected == Count(shop, "Cheap Books"), "make-table failed");
            var append = Queries.RunSql(shop, "INSERT INTO [Cheap Books] ([Title], [Price]) SELECT [Title], [Price] FROM [Books] WHERE [Price] >= 15", null, _ => true);
            Expect(append.Affected == Count(shop, "Books", "Price >= 15"), "append count wrong");
            Queries.RunSql(shop, "DELETE FROM [Cheap Books]", null, _ => true);
            Expect(Count(shop, "Cheap Books") == 0, "delete query left records");
            shop.DeleteTable("Cheap Books");
        });

        Check("HawkBasic: functions, recordsets, DLookup, errors, Immediate", () =>
        {
            var host = new QuietHost();
            var rt = new BasicRuntime(shop, host);
            Expect(rt.Problems.Count == 0, "module problems: " + string.Join("; ", rt.Problems));
            Expect(Convert.ToDouble(rt.Call("MemberPrice", 20.0, true)) == 18, "MemberPrice wrong");
            rt.Execute("? 2 + 3 * 4");
            Expect(host.Log.Any(l => l.Contains("14")), "Immediate ? didn't print 14");
            rt.Execute("Dim n As Long\nn = 0\nDim rs\nSet rs = CurrentDb.OpenRecordset(\"SELECT * FROM Books\")\nDo Until rs.EOF\n  n = n + 1\n  rs.MoveNext\nLoop\nDebug.Print \"count=\" & n");
            Expect(host.Log.Any(l => l == $"Debug: count={Count(shop, "Books")}"), "recordset loop counted wrong: " + string.Join(", ", host.Log));
            rt.Execute("Debug.Print DCount(\"*\", \"Customers\") & \"|\" & DLookup(\"[LastName]\", \"Customers\", \"[CustomerID] = 1\")");
            Expect(host.Log.Last().StartsWith($"Debug: {Count(shop, "Customers")}|"), "DCount/DLookup wrong: " + host.Log.Last());
            rt.Execute("On Error Resume Next\nDim x\nx = 1 / 0\nDebug.Print \"err=\" & (Err.Number <> 0)");
            Expect(host.Log.Last() == "Debug: err=True", "On Error Resume Next didn't set Err: " + host.Log.Last());
            rt.Execute("Dim s, i\ns = \"\"\nFor i = 1 To 5\n  Select Case i\n    Case 1, 2: s = s & \"a\"\n    Case Is > 4: s = s & \"c\"\n    Case Else: s = s & \"b\"\n  End Select\nNext\nDebug.Print s");
            Expect(host.Log.Last() == "Debug: aabbc", "Select Case wrong: " + host.Log.Last());
            Expect(BasicRuntime.Check("Sub X()\nIf True Then\nEnd Sub") != null, "a missing End If wasn't caught");
            bool threw = false;
            try { rt.Execute("Err.Raise 5, , \"boom\""); } catch (BasicException) { threw = true; }
            Expect(threw, "Err.Raise didn't stop the code");
        });

        Check("macros: actions, conditions, RunCode, RunSQL", () =>
        {
            var host = new QuietHost();
            Macros.Run(shop, "Check Stock", host);
            var def = new MacroDef
            {
                Actions =
                [
                    new MacroAction { Action = "MessageBox", Args = { ["Message"] = "hello" } },
                    new MacroAction { Action = "MessageBox", Args = { ["Message"] = "skipped" }, Condition = "1 = 2" },
                    new MacroAction { Action = "RunSQL", Args = { ["SQL statement"] = "UPDATE [Customers] SET [Notes] = 'macro' WHERE [CustomerID] = 1" } },
                    new MacroAction { Action = "OpenForm", Args = { ["Form name"] = "Customer Details", ["Where condition"] = "[CustomerID] = 1" } },
                    new MacroAction { Action = "RunCode", Args = { ["Function name"] = "MemberPrice(10, False)" } },
                    new MacroAction { Action = "StopMacro" },
                    new MacroAction { Action = "MessageBox", Args = { ["Message"] = "after stop" } },
                ],
            };
            Macros.Run(shop, "Test", def, host);
            Expect(host.Log.Any(l => l.Contains("hello")) && !host.Log.Any(l => l.Contains("skipped")) && !host.Log.Any(l => l.Contains("after stop")), "conditions or StopMacro wrong: " + string.Join(", ", host.Log));
            Expect((shop.Scalar("SELECT Notes FROM Customers WHERE CustomerID = 1") as string) == "macro", "RunSQL didn't run");
            Expect(host.Log.Any(l => l.StartsWith("Open Form Customer Details")), "OpenForm didn't open");
        });

        Check("reports: layout every kind, PDF", () =>
        {
            foreach (var kind in new[] { "Tabular", "Columnar", "Labels", "Summary" })
            {
                var def = Reports.AutoReport(shop, "Books");
                def.Kind = kind;
                def.GroupBy = kind is "Tabular" or "Summary" ? ["Genre"] : [];
                def.LabelTemplate = "[Title]\n[Author]";
                def.Chart = kind == "Tabular" ? new ReportChart { Category = "Genre", Value = "InStock", Aggregate = "Sum" } : null;
                var data = Reports.Data(shop, def) ?? throw new InvalidOperationException("no data");
                var pages = Reports.Layout(shop, def, data, "Books");
                Expect(pages.Count > 0 && pages[0].Ops.Count > 5, $"{kind} report is empty");
                string pdf = Temp($"books-{kind}.pdf");
                Reports.SavePdf(pages, pdf, "Books");
                Expect(new FileInfo(pdf).Length > 1000 && File.ReadAllBytes(pdf)[..4].SequenceEqual("%PDF"u8.ToArray()), $"{kind} PDF not written");
            }
        });

        Check("export and import: Excel, CSV, JSON, XML, HTML, DataHawk", () =>
        {
            long books = Count(shop, "Books");
            foreach (var ext in new[] { ".xlsx", ".csv", ".json", ".xml", ".txt" })
            {
                string file = Temp("books" + ext);
                ImportExport.Export(shop, "Books", file);
                Expect(File.Exists(file), $"{ext} not written");
                var r = ImportExport.ImportFile(shop, file, "Books" + ext.TrimStart('.').ToUpperInvariant());
                Expect(r.Rows == books, $"{ext} round trip: {r.Rows} of {books} records");
                Expect(r.Errors.Count == 0, $"{ext}: {string.Join("; ", r.Errors.Take(3))}");
            }
            ImportExport.Export(shop, "Books", Temp("books.html"));
            Expect(File.ReadAllText(Temp("books.html")).Contains("<table"), "HTML not written");
            ImportExport.Export(shop, "Top Customers", Temp("top.dhdb"));
            using (var other = DhDatabase.Open(Temp("top.dhdb"))) Expect(other.Tables.Count == 1 && other.Tables[0].RowCount > 0, "export to DataHawk failed");
            using var target = Make("Blank database", "import-target.dhdb");
            var done = ImportExport.ImportDataHawk(target, shop.FilePath, null, ["Customers", "Orders"], [(ObjectKind.Query, "Unpaid Orders")]);
            Expect(target.Table("Orders")?.RowCount == shop.Table("Orders")?.RowCount, "imported Orders count differs");
            Expect(target.Relationships.Any(r => r.RelatedTable == "Orders"), "relationship not imported");
            Queries.Run(target, "Unpaid Orders");
        });

        Check("linked tables: link, query through, relink, remove", () =>
        {
            using var front = Make("Blank database", "front.dhdb");
            front.LinkDatabase(shop.FilePath);
            Expect(front.Table("Books") is { IsLinked: true }, "Books not linked");
            Expect(Convert.ToInt64(Queries.RunSql(front, "SELECT count(*) FROM [Books]").Data.Rows[0][0]) == Count(shop, "Books"), "query through the link counted wrong");
            front.Reconnect();
            Expect(front.Table("Books") != null, "link lost after reopening");
            var link = front.Links.First();
            front.RemoveLink(link);
            Expect(front.Table("Books") == null, "link not removed");
            File.WriteAllText(Temp("people.csv"), "Name,Age\nAnn,31\nBo,42\n");
            ImportExport.LinkCopy(front, "File", Temp("people.csv"), "", "People");
            File.AppendAllText(Temp("people.csv"), "Cy,27\n");
            Expect(ImportExport.Refresh(front, front.Links.First()) == 3, "linked CSV didn't refresh");
        });

        Check("encryption: encrypt, wrong password, decrypt", () =>
        {
            string path;
            using (var db = Make("Contacts", "secret.dhdb"))
            {
                path = db.FilePath;
                db.ExportTo(Temp("secret-copy.dhdb"), "hawk-1234");
                using (var copy = DhDatabase.Open(Temp("secret-copy.dhdb"), "hawk-1234")) Expect(copy.Tables.Count == db.Tables.Count, "encrypted copy incomplete");
                db.SetPassword("hawk-1234");
            }
            bool refused = false;
            try { DhDatabase.Open(path).Dispose(); } catch (WrongPasswordException) { refused = true; }
            Expect(refused, "opened without the password");
            refused = false;
            try { DhDatabase.Open(path, "nope").Dispose(); } catch (WrongPasswordException) { refused = true; }
            Expect(refused, "opened with the wrong password");
            using (var db = DhDatabase.Open(path, "hawk-1234"))
            {
                Expect(db.Tables.Count > 0 && db.Encrypted, "encrypted database empty");
                db.SetPassword("");
            }
            using (var db = DhDatabase.Open(path)) Expect(!db.Encrypted && db.Tables.Count > 0, "decrypt failed");
            using var created = Make("Tasks & issues", "made-secret.dhdb", password: "pw-5678");
            Expect(created.Encrypted, "template with a password isn't encrypted");
        });

        Check("tools: compact, back up, analyze, document, dependencies, split", () =>
        {
            using var db = Make("Orders", "tools.dhdb");
            var (before, after, problems) = db.CompactAndRepair();
            Expect(problems.Count == 0 && after > 0, "compact found problems: " + string.Join("; ", problems));
            string backup = db.Backup(Temp("tools-backup.dhdb"));
            using (var b = DhDatabase.Open(backup)) Expect(b.Tables.Count == db.Tables.Count, "backup incomplete");
            Tools.AnalyzeTables(db);
            Tools.AnalyzePerformance(db);
            Expect(Tools.Document(db).Contains("Order Details"), "documenter left out a table");
            Expect(Tools.UsedBy(db, ObjectKind.Table, "Books").Count > 0, "nothing uses Books?");
            Tools.Split(db, Temp("tools_be.dhdb"));
            Expect(Tools.IsSplit(db) && db.Table("Books") is { Schema: "be" }, "split didn't link the back end");
            Expect(Queries.Run(db, "Low Stock Books").Data.Columns.Count > 0, "query broke after splitting");
            long n = Count(db, "Books");
            db.Exec("INSERT INTO [Books] (Title, Price, InStock, SupplierID) SELECT 'Split test', 5, 1, min(SupplierID) FROM [Suppliers]");
            using (var be = DhDatabase.Open(Temp("tools_be.dhdb"))) Expect(Count(be, "Books") == n + 1, "insert didn't reach the back end");
        });

        Check("forms: auto form, subform, mail merge", () =>
        {
            var f = Forms.AutoForm(shop, "Customers");
            Expect(f.Controls.Count(c => c.Field.Length > 0) == shop.Table("Customers")!.Fields.Count, "auto form missed fields");
            Forms.AddSubform(f, "Orders", "CustomerID", "CustomerID", "Orders");
            shop.SaveObject(ObjectKind.Form, "Test Form", Defs.Write(f));
            Expect(Forms.Def(shop.Object(ObjectKind.Form, "Test Form")!).Controls.Any(c => c.Kind == "Subform"), "subform not saved");
            File.WriteAllText(Temp("letter.txt"), "Dear «FirstName» {LastName},\n");
            int n = ImportExport.MailMerge(shop, "Customers", Temp("letter.txt"), Temp("letters.txt"));
            Expect(n == Count(shop, "Customers") && File.ReadAllText(Temp("letters.txt")).Contains("Dear "), "mail merge wrong");
        });

        Check("attachments: add, list, read, remove", () =>
        {
            var data = TableData.Load(shop, shop.Table("Books")!);
            var row = data.Table.Rows[0];
            File.WriteAllBytes(Temp("cover.png"), [1, 2, 3, 4, 5]);
            data.AddAttachment(row, "Cover", Temp("cover.png"));
            var list = data.Attachments("Cover", data.RowIdOf(row));
            Expect(list.Count == 1 && data.AttachmentData(list[0].Id).Length == 5, "attachment not stored");
            data.RemoveAttachment(row, "Cover", list[0].Id);
            Expect(data.Attachments("Cover", data.RowIdOf(row)).Count == 0, "attachment not removed");
        });
    }

    // ===================== UI =====================

    private static async Task UiTests(MainWindow window)
    {
        string path = Temp("ui.dhdb");
        using (var db = Make("Orders", "ui.dhdb")) { }
        await Check("open a database", async () =>
        {
            Expect(window.OpenDatabase(path), "OpenDatabase returned false");
            await Idle();
            Expect(window.Db != null && window.CurrentPage is WorkspaceView, "workspace not shown");
        });
        if (window.Db == null) return;
        var db2 = window.Db;

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            await Idle();
            foreach (var m in ModuleCatalog.Sidebar.Append(ModuleCatalog.Settings))
                await Check($"{mode}: {m.Title} page", async () =>
                {
                    window.GoTo(m.Key, force: true);
                    await Idle();
                    Expect(window.CurrentPage != null, "no page");
                });

            foreach (var t in db2.Tables.ToList())
                await Check($"{mode}: table {t.Name}", async () =>
                {
                    window.OpenObject(ObjectKind.Table, t.Name, "Datasheet");
                    await Idle();
                    var ed = window.ActiveTab as TableEditor ?? throw new InvalidOperationException("no table tab");
                    Expect(ed.RecordCount == t.RowCount, $"datasheet shows {ed.RecordCount} of {t.RowCount}");
                    if (ed.RecordCount > 1)
                    {
                        ed.GoTo(ed.RecordCount - 1);
                        ed.GoTo(0);
                        foreach (var f in t.Fields.Where(f => f.Type != FieldType.Attachment).Take(4))
                        {
                            ed.SortBy(f.Name, System.ComponentModel.ListSortDirection.Descending);
                            await Idle();
                            ed.SortBy(f.Name, System.ComponentModel.ListSortDirection.Ascending);
                        }
                        ed.ClearSort();
                        ed.SetSearch("e");
                        await Idle();
                        Expect(ed.RecordCount <= t.RowCount, "search showed more records");
                        ed.ClearFilters();
                        ed.SetTotals(true);
                        await Idle();
                        ed.SetTotals(false);
                    }
                    ed.SetView("Design");
                    await Idle();
                    Expect(ed.Draft?.Fields.Count == t.Fields.Count, "design shows the wrong fields");
                    for (int i = 0; i < Math.Min(4, t.Fields.Count); i++) { ed.Select(i); await Idle(); }
                    ed.SetView("Datasheet");
                    await Idle();
                    window.CloseTab(ed);
                });

            foreach (var o in db2.Objects.ToList())
                await Check($"{mode}: {Glyphs.Singular(o.Kind)} {o.Name}", async () =>
                {
                    window.OpenObject(o.Kind, o.Name);
                    await Idle();
                    var ed = window.ActiveTab ?? throw new InvalidOperationException("nothing opened");
                    foreach (var v in ed.Views)
                    {
                        if (v == ed.View) continue;
                        ed.SetView(v);
                        await Idle();
                    }
                    if (ed is FormEditor fe && fe.RecordCount > 1) { fe.SetView("Form"); await Idle(); fe.Show(1); fe.Show(fe.RecordCount - 1); await Idle(); }
                    if (ed is ReportEditor re) { re.SetView("Preview"); await Idle(); Expect(re.Problem == null, "report problem: " + re.Problem); }
                    if (ed is QueryEditor qe) { qe.SetView("Datasheet"); await Idle(); }
                    Expect(window.CloseTab(ed, ask: false), "tab didn't close");
                });
        }
        App.ApplyTheme(AppTheme.Light);

        await Check("edit a record in a datasheet and a form", async () =>
        {
            window.OpenObject(ObjectKind.Table, "Customers");
            await Idle();
            var ed = (TableEditor)window.ActiveTab!;
            var drv = ed.Data!.View[0];
            drv.BeginEdit();
            drv["City"] = "Testville";
            drv.EndEdit();
            await Idle();
            await Idle();
            Expect((db2.Scalar("SELECT City FROM Customers WHERE rowid = @r", ("r", drv[TableData.RowId])) as string) == "Testville", "datasheet edit not saved");
            window.CloseTab(ed);
            window.OpenObject(ObjectKind.Form, "Customer Details");
            await Idle();
            var fe = (FormEditor)window.ActiveTab!;
            int before = fe.RecordCount;
            fe.NewRecord();
            fe.SetField("FirstName", "Self");
            fe.SetField("LastName", "Test");
            fe.SaveRecord();
            await Idle();
            Expect(Count(db2, "Customers", "LastName = 'Test'") == 1, "form didn't add the record");
            fe.DeleteRecord();
            await Idle();
            Expect(Count(db2, "Customers", "LastName = 'Test'") == 0, "form didn't delete the record");
            window.CloseTab(fe, ask: false);
        });

        await Check("new table, query, report, macro and module from the UI", async () =>
        {
            window.NewTable();
            await Idle();
            var te = (TableEditor)window.ActiveTab!;
            te.InsertField(1);
            Expect(te.Save(), "new table not saved");
            Expect(db2.Table(te.ObjectName) != null, "new table missing");
            window.CloseTab(te, ask: false);
            window.NewQuery(table: "Books");
            await Idle();
            var qe = (QueryEditor)window.ActiveTab!;
            qe.SetView("Datasheet");
            await Idle();
            Expect(qe.Result?.Data.Rows.Count == Count(db2, "Books"), "new query results wrong");
            Expect(qe.Save(), "query not saved");
            window.CloseTab(qe, ask: false);
            window.NewMacro();
            await Idle();
            var me = (MacroEditor)window.ActiveTab!;
            Expect(me.Save(), "macro not saved");
            window.CloseTab(me, ask: false);
            window.NewModule();
            await Idle();
            var mo = (ModuleEditor)window.ActiveTab!;
            Expect(mo.Save(), "module not saved");
            Expect(window.Runtime?.HasProcedure("Greeting") == true, "module not loaded");
            window.CloseTab(mo, ask: false);
            Wizards.Report(window, "Books");
            await Idle();
            var re = (ReportEditor)window.ActiveTab!;
            Expect(re.Pages.Count > 0, "wizard report has no pages");
            Expect(re.Save(), "report not saved");
            window.CloseTab(re, ask: false);
            Wizards.Form(window, "Books");
            await Idle();
            Expect(window.ActiveTab is FormEditor { RecordCount: > 0 }, "wizard form shows no records");
            window.CloseTab(window.ActiveTab!, ask: false);
        });

        await Check("rename, copy and delete objects", async () =>
        {
            window.DuplicateObject(ObjectKind.Query, "Unpaid Orders");
            Expect(db2.Object(ObjectKind.Query, "Copy of Unpaid Orders") != null, "copy missing");
            HawkDialog.AutoAnswer = t => t.StartsWith("Rename") ? null : null;
            db2.RenameObject(ObjectKind.Query, "Copy of Unpaid Orders", "Unpaid 2");
            window.DeleteObject(ObjectKind.Query, "Unpaid 2");
            Expect(db2.Object(ObjectKind.Query, "Unpaid 2") == null, "delete didn't happen");
            await Idle();
        });

        await Check("close the database", async () =>
        {
            window.CloseAllTabs(ask: false);
            Expect(window.CloseDatabase(), "close refused");
            await Idle();
            Expect(window.Db == null, "still open");
            window.GoTo("home", force: true);
            await Idle();
        });
    }
}
