using System.IO;
using System.Text.RegularExpressions;
using DataHawk.Models;
using DataHawk.Services.Scripting;

namespace DataHawk.Services;

/// <summary>One argument of a macro action, and what kind of value it takes (for the macro builder).</summary>
public sealed record MacroArg(string Name, string Kind, string Hint = "", string[]? Choices = null);

public sealed record MacroActionInfo(string Name, string Description, MacroArg[] Args, bool DataMacro = false);

/// <summary>
/// Macros: lists of actions (open a form, run SQL, show a message, export…) run from buttons, other macros, module code
/// or AutoExec when a database opens. Data macros (After Insert, After Update, After Delete) become SQLite triggers, so
/// they run however the records change.
/// </summary>
public static partial class Macros
{
    public static readonly string[] Views = ["Normal", "Design", "Preview", "Datasheet"];
    public static readonly string[] Kinds = ["Table", "Query", "Form", "Report", "Macro", "Module"];
    public static readonly string[] DataEvents = ["AfterInsert", "AfterUpdate", "AfterDelete"];

    public static readonly MacroActionInfo[] Actions =
    [
        new("OpenTable", "Opens a table.", [new("Table name", "table"), new("View", "choice", "", ["Datasheet", "Design"])]),
        new("OpenQuery", "Opens (runs) a query.", [new("Query name", "query"), new("View", "choice", "", ["Datasheet", "Design"])]),
        new("OpenForm", "Opens a form, optionally showing only some records.", [new("Form name", "form"), new("View", "choice", "", ["Normal", "Design"]), new("Where condition", "text", "[City] = 'Salem'")]),
        new("OpenReport", "Opens a report.", [new("Report name", "report"), new("View", "choice", "", ["Preview", "Print", "Design"]), new("Where condition", "text", "[Paid] = False")]),
        new("CloseWindow", "Closes an open table, query, form or report (or the current one).", [new("Object type", "choice", "", ["", "Table", "Query", "Form", "Report"]), new("Object name", "text")]),
        new("RunSQL", "Runs an action query written in SQL.", [new("SQL statement", "sql", "UPDATE [Books] SET [InStock] = 0 WHERE [InStock] < 0")]),
        new("MessageBox", "Shows a message.", [new("Message", "text"), new("Title", "text"), new("Type", "choice", "", ["Information", "Warning", "Critical", "None"])]),
        new("RunMacro", "Runs another macro.", [new("Macro name", "macro")]),
        new("RunCode", "Calls a function in a module.", [new("Function name", "function", "MyFunction()")]),
        new("ExportWithFormatting", "Exports a table or query to a file (.csv, .xlsx, .json, .xml or .html).", [new("Object name", "source"), new("Output file", "file", @"C:\Exports\Orders.xlsx")]),
        new("ImportText", "Imports a CSV or text file into a table.", [new("File", "file"), new("Table", "text")]),
        new("Requery", "Refreshes the records in the open table or form.", []),
        new("Beep", "Makes a sound.", []),
        new("StopMacro", "Stops the macro.", []),
        new("QuitApp", "Closes DataHawk.", []),
        new("SetField", "Data macros: sets a field of the record that changed.", [new("Field", "text"), new("Value", "text", "Now()")], DataMacro: true),
        new("RunDataSQL", "Data macros: runs SQL. Use [New].[Field] and [Old].[Field] for the record that changed.", [new("SQL statement", "sql", "UPDATE [Books] SET [InStock] = [InStock] - [New].[Quantity] WHERE [BookID] = [New].[BookID]")], DataMacro: true),
    ];

    public static MacroActionInfo? Info(string action) => Actions.FirstOrDefault(a => string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));

    public static MacroDef Def(DbObject o) => Defs.Read<MacroDef>(o.Definition);

    /// <summary>Runs a saved macro by name.</summary>
    public static void Run(DhDatabase db, string name, IAppHost host, BasicRuntime? rt = null, int depth = 0)
    {
        var o = db.Object(ObjectKind.Macro, name) ?? throw new DbUserException($"There's no macro called {name}.");
        var def = Def(o);
        if (def.IsDataMacro) throw new DbUserException($"{name} is a data macro: it runs by itself when records in {def.DataTable} change.");
        Run(db, o.Name, def, host, rt, depth);
    }

    public static void Run(DhDatabase db, string name, MacroDef def, IAppHost host, BasicRuntime? rt = null, int depth = 0)
    {
        if (depth > 20) throw new DbUserException("Macros call each other too many times.");
        rt ??= new BasicRuntime(db, host);
        for (int i = 0; i < def.Actions.Count; i++)
        {
            var a = def.Actions[i];
            if (a.Action.Length == 0) continue;
            try
            {
                if (a.Condition.Trim().Length > 0 && !BasicRuntime.Bool(rt.Evaluate(a.Condition))) continue;
                if (!RunAction(db, a, host, rt, depth)) return;
            }
            catch (Exception ex) when (ex is BasicException or DbUserException or Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                throw new DbUserException($"{name}, action {i + 1} ({a.Action}): {ex.Message}");
            }
        }
    }

    /// <summary>Runs one action. Returns false when the macro should stop.</summary>
    private static bool RunAction(DhDatabase db, MacroAction a, IAppHost host, BasicRuntime rt, int depth)
    {
        string A(int i) => Info(a.Action) is { } info && i < info.Args.Length ? a.Arg(info.Args[i].Name) : "";
        switch (a.Action)
        {
            case "OpenTable": host.OpenObject(ObjectKind.Table, A(0), A(1) == "Design" ? "Design" : "Normal"); break;
            case "OpenQuery": host.OpenObject(ObjectKind.Query, A(0), A(1) == "Design" ? "Design" : "Normal"); break;
            case "OpenForm": host.OpenObject(ObjectKind.Form, A(0), A(1).Length > 0 ? A(1) : "Normal", A(2)); break;
            case "OpenReport": host.OpenObject(ObjectKind.Report, A(0), A(1).Length > 0 ? A(1) : "Preview", A(2)); break;
            case "CloseWindow":
                host.CloseObject(Enum.TryParse<ObjectKind>(A(0), out var k) ? k : null, A(1).Length > 0 ? A(1) : null);
                break;
            case "RunSQL":
                Queries.RunSql(db, A(0), p => host.InputBox(p, "Enter Parameter Value", ""), rt.Warnings ? msg => host.MessageBox(msg, 4 + 48, "DataHawk") == 6 : null);
                break;
            case "MessageBox":
                int icon = A(2) switch { "Warning" => 48, "Critical" => 16, "None" => 0, _ => 64 };
                host.MessageBox(A(0), icon, A(1).Length > 0 ? A(1) : "DataHawk");
                break;
            case "RunMacro": Run(db, A(0), host, rt, depth + 1); break;
            case "RunCode": rt.CallExpression(A(0).Contains('(') ? A(0) : A(0) + "()"); break;
            case "ExportWithFormatting": host.Export(A(0), A(1)); break;
            case "ImportText": ImportExport.ImportFile(db, A(0), A(1), append: db.Table(A(1)) != null); host.Requery(); break;
            case "Requery": host.Requery(); break;
            case "Beep": host.Beep(); break;
            case "StopMacro": return false;
            case "QuitApp": host.Quit(); return false;
            case "SetField" or "RunDataSQL": throw new DbUserException("This action only works in data macros.");
            default: throw new DbUserException($"DataHawk doesn't know the action {a.Action}.");
        }
        return true;
    }

    /// <summary>Runs AutoExec when the database opens (if there is one).</summary>
    public static void RunAutoExec(DhDatabase db, IAppHost host)
    {
        if (db.Object(ObjectKind.Macro, "AutoExec") is { } o && !Def(o).IsDataMacro) Run(db, o.Name, Def(o), host);
    }

    // ===== Data macros =====

    public static List<string> DataMacroProblems { get; } = [];

    [GeneratedRegex(@"\[(New|Old)\]\.", RegexOptions.IgnoreCase)]
    private static partial Regex NewOld();

    private static string TriggerSql(string accessSql) => AccessSql.Translate(NewOld().Replace(accessSql, m => m.Groups[1].Value.ToUpperInvariant() + ".")).Sql;

    /// <summary>The CREATE TRIGGER statement for a data macro.</summary>
    public static string TriggerFor(DhDatabase db, string name, MacroDef def)
    {
        var t = db.Table(def.DataTable) ?? throw new DbUserException($"The data macro {name} is for {def.DataTable}, which isn't there.");
        string when = def.DataEvent switch { "AfterInsert" => "AFTER INSERT", "AfterUpdate" => "AFTER UPDATE", "AfterDelete" => "AFTER DELETE", _ => throw new DbUserException($"Pick when {name} runs.") };
        string row = def.DataEvent == "AfterDelete" ? "OLD" : "NEW";
        var body = new List<string>();
        foreach (var a in def.Actions.Where(a => a.Action.Length > 0))
        {
            string cond = a.Condition.Trim().Length > 0 ? TriggerSql(a.Condition) : "";
            string stmt = a.Action switch
            {
                "SetField" when def.DataEvent != "AfterDelete" => $"UPDATE {Sql.Q(t.Name)} SET {Sql.Q(a.Arg("Field").Trim('[', ']'))} = {TriggerSql(a.Arg("Value"))} WHERE rowid = NEW.rowid",
                "SetField" => throw new DbUserException("SetField can't be used after a record is deleted."),
                "RunDataSQL" or "RunSQL" => TriggerSql(a.Arg("SQL statement")),
                _ => throw new DbUserException($"{a.Action} can't be used in a data macro. Use SetField or RunDataSQL."),
            };
            if (cond.Length > 0)
            {
                // Conditions become part of the statement: only rows where it holds.
                stmt = Regex.IsMatch(stmt, @"\bWHERE\b", RegexOptions.IgnoreCase) ? Regex.Replace(stmt, @"\bWHERE\b", $"WHERE ({cond}) AND", RegexOptions.IgnoreCase) :
                    stmt.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ? stmt : stmt + $" WHERE ({cond})";
            }
            body.Add(stmt.TrimEnd(';') + ";");
        }
        if (body.Count == 0) throw new DbUserException($"{name} has no actions.");
        string schema = t.Schema == "main" ? "" : Sql.Q(t.Schema) + ".";
        return $"CREATE TRIGGER {schema}{Sql.Q("dh_macro_" + name)} {when} ON {Sql.Q(t.Name)} FOR EACH ROW BEGIN {string.Join(" ", body)} END";
    }

    /// <summary>Rewrites the triggers for every data macro (after macros or tables change).</summary>
    /// <summary>Removes every data macro's trigger (before tables are rebuilt or renamed; SQLite checks triggers then).</summary>
    public static void DropDataMacros(DhDatabase db)
    {
        foreach (var schema in new[] { "main" }.Concat(db.Tables.Select(t => t.Schema).Where(s => s != "main").Distinct()))
        {
            string m = schema == "main" ? "sqlite_master" : Sql.Q(schema) + ".sqlite_master";
            foreach (var r in db.Rows($"SELECT name FROM {m} WHERE type='trigger' AND name LIKE 'dh\\_macro\\_%' ESCAPE '\\'"))
                db.Exec($"DROP TRIGGER IF EXISTS {(schema == "main" ? "" : Sql.Q(schema) + ".")}{Sql.Q(Convert.ToString(r[0]) ?? "")}");
        }
    }

    public static void InstallDataMacros(DhDatabase db)
    {
        DataMacroProblems.Clear();
        try
        {
            DropDataMacros(db);
            foreach (var o in db.ObjectsOf(ObjectKind.Macro))
            {
                var def = Def(o);
                if (!def.IsDataMacro) continue;
                try { db.Exec(TriggerFor(db, o.Name, def)); }
                catch (Exception ex) { DataMacroProblems.Add($"{o.Name}: {ex.Message.Replace("SQLite Error 1: ", "")}"); }
            }
        }
        catch (Exception ex) { DataMacroProblems.Add(ex.Message); }
    }
}
