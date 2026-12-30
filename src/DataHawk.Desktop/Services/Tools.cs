using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>A suggestion from the table or performance analyzer, with an optional fix.</summary>
public sealed record Suggestion(string Title, string Detail, string Severity, Action? Fix = null, string FixLabel = "");

/// <summary>Database tools: object dependencies, the table and performance analyzers, the documenter and splitting a
/// database into a back end (the tables) and a front end (everything else).</summary>
public static class Tools
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ===== Dependencies =====

    private static bool Mentions(DbObject o, string name)
    {
        string d = o.Definition;
        return d.Contains(JsonSerializer.Serialize(name), StringComparison.OrdinalIgnoreCase) || d.Contains(Sql.Q(name), StringComparison.OrdinalIgnoreCase)
            || o.Kind == ObjectKind.Module && d.Contains("\"" + name + "\"", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Objects that use <paramref name="name"/> (a table, query, form, report or macro).</summary>
    public static List<(ObjectKind Kind, string Name)> UsedBy(DhDatabase db, ObjectKind kind, string name)
    {
        var list = new List<(ObjectKind, string)>();
        foreach (var o in db.Objects)
        {
            if (o.Kind == kind && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (Mentions(o, name)) list.Add((o.Kind, o.Name));
        }
        if (kind == ObjectKind.Table)
        {
            foreach (var r in db.Relationships.Where(r => r.Involves(name)))
            {
                string other = string.Equals(r.PrimaryTable, name, StringComparison.OrdinalIgnoreCase) ? r.RelatedTable : r.PrimaryTable;
                if (!list.Contains((ObjectKind.Table, other))) list.Add((ObjectKind.Table, other));
            }
            foreach (var t in db.Tables.Where(t => t.Fields.Any(f => f.Type == FieldType.Lookup && string.Equals(f.LookupTable, name, StringComparison.OrdinalIgnoreCase))))
                if (!list.Contains((ObjectKind.Table, t.Name))) list.Add((ObjectKind.Table, t.Name));
        }
        return list.Distinct().ToList();
    }

    /// <summary>Objects that <paramref name="name"/> uses.</summary>
    public static List<(ObjectKind Kind, string Name)> Uses(DhDatabase db, ObjectKind kind, string name)
    {
        var list = new List<(ObjectKind, string)>();
        if (kind == ObjectKind.Table)
        {
            if (db.Table(name) is { } t)
                foreach (var f in t.Fields.Where(f => f.Type == FieldType.Lookup && f.LookupTable.Length > 0)) list.Add((ObjectKind.Table, f.LookupTable));
            return list.Distinct().ToList();
        }
        var o = db.Object(kind, name);
        if (o == null) return list;
        foreach (var t in db.Tables) if (Mentions(o, t.Name)) list.Add((ObjectKind.Table, t.Name));
        foreach (var other in db.Objects.Where(x => x != o && x.Kind != ObjectKind.Module)) if (Mentions(o, other.Name)) list.Add((other.Kind, other.Name));
        return list.Distinct().ToList();
    }

    // ===== Analyzers =====

    public static List<Suggestion> AnalyzeTables(DhDatabase db)
    {
        var list = new List<Suggestion>();
        foreach (var t in db.Tables.Where(t => !t.IsLinked))
        {
            if (t.Key == null)
                list.Add(new Suggestion($"{t.Name} has no primary key", "Every table should have a field (or fields) that's different for every record. Add an AutoNumber ID field and make it the primary key.", "Warning",
                    () =>
                    {
                        var after = t.Clone();
                        foreach (var f in after.Fields) f.OriginalName = f.Name;
                        string id = after.Field("ID") == null ? "ID" : db.UniqueName(t.Name + "ID", ObjectKind.Table);
                        after.Fields.Insert(0, new FieldDef { Name = id, Type = FieldType.AutoNumber, PrimaryKey = true, Description = "Added by the table analyzer" });
                        db.ApplyDesign(t, after);
                    }, "Add an ID field"));
            if (t.RowCount == 0) list.Add(new Suggestion($"{t.Name} is empty", "It has no records yet. If it isn't needed, you can delete it.", "Info"));
            foreach (var f in t.Fields.Where(f => f.Type == FieldType.ShortText && !f.PrimaryKey && f.ValueList.Length == 0))
            {
                if (t.RowCount < 12) break;
                long distinct = Convert.ToInt64(db.Scalar($"SELECT count(DISTINCT {Sql.Q(f.Name)}) FROM {t.Q}") ?? 0L, Inv);
                long filled = Convert.ToInt64(db.Scalar($"SELECT count({Sql.Q(f.Name)}) FROM {t.Q}") ?? 0L, Inv);
                if (distinct > 0 && distinct <= 8 && filled >= distinct * 3 && distinct < t.RowCount / 2)
                {
                    var values = db.Rows($"SELECT DISTINCT {Sql.Q(f.Name)} FROM {t.Q} WHERE {Sql.Q(f.Name)} IS NOT NULL ORDER BY 1").Select(r => Convert.ToString(r[0], Inv) ?? "").ToList();
                    list.Add(new Suggestion($"{t.Name}.{f.Name} repeats a few values", $"It only ever holds {string.Join(", ", values)}. A value list makes those quicker to enter and keeps the spelling the same.", "Idea",
                        () =>
                        {
                            var after = t.Clone();
                            foreach (var x in after.Fields) x.OriginalName = x.Name;
                            after.Field(f.Name)!.ValueList = string.Join(";", values);
                            db.ApplyDesign(t, after);
                        }, "Use a value list"));
                }
            }
            foreach (var f in t.Fields.Where(f => !f.PrimaryKey && f.Type is FieldType.Number && f.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase) && f.Name.Length > 2))
            {
                string target = f.Name[..^2];
                var other = db.Tables.FirstOrDefault(x => x != t && (string.Equals(x.Key?.Name, f.Name, StringComparison.OrdinalIgnoreCase)));
                if (other != null && !db.Relationships.Any(r => string.Equals(r.RelatedTable, t.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(r.RelatedField, f.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var rel = new Relationship { PrimaryTable = other.Name, PrimaryField = other.Key!.Name, RelatedTable = t.Name, RelatedField = f.Name, EnforceIntegrity = true };
                    string? problem = db.RelationshipProblem(rel);
                    list.Add(new Suggestion($"{t.Name}.{f.Name} looks like it points at {other.Name}", problem == null ? $"Join it to {other.Name}.{other.Key.Name} so the two tables can be used together in queries, forms and reports, and so records can't point at a missing {target}." : $"Joining it to {other.Name} would help, but first: {problem}", "Idea",
                        problem == null ? () => db.AddRelationship(rel) : null, "Create the relationship"));
                }
            }
        }
        return list;
    }

    public static List<Suggestion> AnalyzePerformance(DhDatabase db)
    {
        var list = new List<Suggestion>();
        foreach (var r in db.Relationships)
        {
            var t = db.Table(r.RelatedTable);
            var f = t?.Field(r.RelatedField);
            if (t == null || f == null || f.PrimaryKey || f.Indexed || f.Unique) continue;
            list.Add(new Suggestion($"Index {t.Name}.{f.Name}", $"It joins {t.Name} to {r.PrimaryTable}. An index makes queries, forms and reports that use the two together faster.", "Idea",
                () =>
                {
                    var after = t.Clone();
                    foreach (var x in after.Fields) x.OriginalName = x.Name;
                    after.Field(f.Name)!.Indexed = true;
                    db.ApplyDesign(t, after);
                }, "Add the index"));
        }
        foreach (var o in db.ObjectsOf(ObjectKind.Query))
        {
            var q = Queries.Def(o);
            if (q.SqlMode) continue;
            foreach (var c in q.Columns.Where(c => c.Criteria.Trim().Length > 0 || c.Sort.Length > 0))
            {
                var t = db.Table(c.Table);
                var f = t?.Field(c.Field.Trim('[', ']'));
                if (t == null || f == null || f.PrimaryKey || f.Indexed || f.Unique || t.RowCount < 500 || f.Type == FieldType.LongText) continue;
                list.Add(new Suggestion($"Index {t.Name}.{f.Name}", $"The query {o.Name} {(c.Criteria.Length > 0 ? "picks records" : "sorts")} by it, and {t.Name} has {t.RowCount:#,##0} records.", "Idea",
                    () =>
                    {
                        var after = t.Clone();
                        foreach (var x in after.Fields) x.OriginalName = x.Name;
                        after.Field(f.Name)!.Indexed = true;
                        db.ApplyDesign(t, after);
                    }, "Add the index"));
            }
        }
        long size = db.FileSize;
        long free = 0;
        try { free = Convert.ToInt64(db.Scalar("PRAGMA freelist_count") ?? 0L, Inv) * Convert.ToInt64(db.Scalar("PRAGMA page_size") ?? 4096L, Inv); } catch { }
        if (free > 512 * 1024 || size > 0 && free > size / 5)
            list.Add(new Suggestion("Compact the database", $"About {ToolText.Size(free)} of the file is unused space left by deleted records.", "Idea", () => db.CompactAndRepair(), "Compact & repair"));
        foreach (var p in Macros.DataMacroProblems) list.Add(new Suggestion("A data macro isn't working", p, "Warning"));
        return list.DistinctBy(s => s.Title).ToList();
    }

    // ===== Documenter =====

    public static string Document(DhDatabase db)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(E(db.Title)).Append(" – Database documenter</title><style>")
          .Append("body{font-family:'Segoe UI',system-ui,sans-serif;margin:36px auto;max-width:1000px;color:#132225;line-height:1.45}h1{font-size:26px;margin:0}h2{font-size:19px;color:#0E7C86;border-bottom:2px solid #0E7C86;padding-bottom:4px;margin-top:36px}h3{font-size:15px;margin:22px 0 6px}")
          .Append("table{border-collapse:collapse;font-size:12.5px;width:100%;margin:6px 0 12px}th{background:#E9F1F1;text-align:left;padding:6px 9px}td{padding:5px 9px;border-bottom:1px solid #D9E5E5;vertical-align:top}.m{color:#566B6E}pre{background:#F2F6F6;padding:10px 12px;border-radius:8px;font-size:12px;white-space:pre-wrap}")
          .Append("@media print{h2{page-break-before:always}}</style></head><body>");
        sb.Append("<h1>").Append(E(db.Title)).Append("</h1><p class=\"m\">").Append(E(db.FilePath)).Append(" · documented ").Append(DateTime.Now.ToString("MMMM d, yyyy, h:mm tt", CultureInfo.CurrentCulture))
          .Append($" · {db.Tables.Count} tables, {db.ObjectsOf(ObjectKind.Query).Count()} queries, {db.ObjectsOf(ObjectKind.Form).Count()} forms, {db.ObjectsOf(ObjectKind.Report).Count()} reports, {db.ObjectsOf(ObjectKind.Macro).Count()} macros, {db.ObjectsOf(ObjectKind.Module).Count()} modules</p>");

        sb.Append("<h2>Tables</h2>");
        foreach (var t in db.Tables)
        {
            sb.Append("<h3>").Append(E(t.Name)).Append("</h3>");
            if (t.Description.Length > 0) sb.Append("<p class=\"m\">").Append(E(t.Description)).Append("</p>");
            sb.Append($"<p class=\"m\">{t.RecordCountText}" + (t.IsLinked ? $" · linked ({E(t.LinkSource)})" : "") + "</p>");
            sb.Append("<table><tr><th>Field</th><th>Data type</th><th>Size / format</th><th>Required</th><th>Indexed</th><th>Default</th><th>Validation</th><th>Description</th></tr>");
            foreach (var f in t.Fields)
                sb.Append("<tr><td>").Append(f.PrimaryKey ? "🔑 " : "").Append(E(f.Name)).Append("</td><td>").Append(E(f.TypeText + (f.Type == FieldType.Lookup ? " (" + f.LookupFrom + ")" : ""))).Append("</td><td>")
                  .Append(E(string.Join(" / ", new[] { f.SizeText, f.FormatText }.Where(x => x.Length > 0)))).Append("</td><td>").Append(f.Required || f.PrimaryKey ? "Yes" : "No").Append("</td><td>").Append(E(f.IndexedText)).Append("</td><td>")
                  .Append(E(f.DefaultValue)).Append("</td><td>").Append(E(f.ValidationRule)).Append("</td><td>").Append(E(f.Description)).Append("</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("<h2>Relationships</h2><table><tr><th>One</th><th>Many</th><th>Referential integrity</th><th>Cascade update</th><th>Cascade delete</th></tr>");
        foreach (var r in db.Relationships)
            sb.Append("<tr><td>").Append(E(r.PrimaryTable + "." + r.PrimaryField)).Append("</td><td>").Append(E(r.RelatedTable + "." + r.RelatedField)).Append("</td><td>")
              .Append(r.EnforceIntegrity ? "Yes" : "No").Append("</td><td>").Append(r.CascadeUpdate ? "Yes" : "No").Append("</td><td>").Append(r.CascadeDelete ? "Yes" : "No").Append("</td></tr>");
        sb.Append("</table>");

        sb.Append("<h2>Queries</h2>");
        foreach (var o in db.ObjectsOf(ObjectKind.Query))
        {
            var q = Queries.Def(o);
            sb.Append("<h3>").Append(E(o.Name)).Append($" <span class=\"m\">({q.Type})</span></h3>");
            if (o.Description.Length > 0) sb.Append("<p class=\"m\">").Append(E(o.Description)).Append("</p>");
            sb.Append("<pre>").Append(E(Queries.BuildSql(q, db))).Append("</pre>");
        }

        sb.Append("<h2>Forms</h2>");
        foreach (var o in db.ObjectsOf(ObjectKind.Form))
        {
            var f = Defs.Read<FormDef>(o.Definition);
            sb.Append("<h3>").Append(E(o.Name)).Append("</h3><p class=\"m\">Record source: ").Append(E(f.RecordSource)).Append($" · {f.Layout} layout · {f.Controls.Count} controls</p>");
            sb.Append("<table><tr><th>Control</th><th>Kind</th><th>Field</th><th>On click</th></tr>");
            foreach (var c in f.Controls) sb.Append("<tr><td>").Append(E(c.Name.Length > 0 ? c.Name : c.Caption)).Append("</td><td>").Append(E(c.Kind)).Append("</td><td>").Append(E(c.Field.Length > 0 ? c.Field : c.SubformSource)).Append("</td><td>").Append(E(c.OnClick)).Append("</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("<h2>Reports</h2>");
        foreach (var o in db.ObjectsOf(ObjectKind.Report))
        {
            var r = Reports.Def(o);
            sb.Append("<h3>").Append(E(o.Name)).Append("</h3><p class=\"m\">Record source: ").Append(E(r.RecordSource)).Append($" · {r.Kind}").Append(r.GroupBy.Count > 0 ? " · grouped by " + E(string.Join(", ", r.GroupBy)) : "")
              .Append(" · fields: ").Append(E(string.Join(", ", r.Columns.Select(c => c.Field)))).Append("</p>");
        }

        sb.Append("<h2>Macros</h2>");
        foreach (var o in db.ObjectsOf(ObjectKind.Macro))
        {
            var m = Macros.Def(o);
            sb.Append("<h3>").Append(E(o.Name)).Append(m.IsDataMacro ? $" <span class=\"m\">(data macro: {E(m.DataEvent)} on {E(m.DataTable)})</span>" : "").Append("</h3><table><tr><th>#</th><th>Action</th><th>Arguments</th><th>Condition</th></tr>");
            int i = 1;
            foreach (var a in m.Actions)
                sb.Append($"<tr><td>{i++}</td><td>").Append(E(a.Action)).Append("</td><td>").Append(E(string.Join("; ", a.Args.Where(x => x.Value.Length > 0).Select(x => $"{x.Key}: {x.Value}")))).Append("</td><td>").Append(E(a.Condition)).Append("</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("<h2>Modules</h2>");
        foreach (var o in db.ObjectsOf(ObjectKind.Module))
            sb.Append("<h3>").Append(E(o.Name)).Append("</h3><pre>").Append(E(o.Definition)).Append("</pre>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    // ===== Split =====

    public static bool IsSplit(DhDatabase db) => db.Links.Any(l => l.IsBackEnd);

    /// <summary>Moves the tables into a back-end file (to keep on a shared drive) and links them, so this file keeps
    /// the queries, forms, reports, macros and modules.</summary>
    public static void Split(DhDatabase db, string backEnd)
    {
        if (IsSplit(db)) throw new DbUserException("This database is already split.");
        if (string.Equals(Path.GetFullPath(backEnd), Path.GetFullPath(db.FilePath), StringComparison.OrdinalIgnoreCase)) throw new DbUserException("Choose a different file for the back end.");
        var local = db.Tables.Where(t => t.Schema == "main" && !t.IsLinked).ToList();
        if (local.Count == 0) throw new DbUserException("There are no tables to move.");
        db.EnsureMetadata();
        db.ExportTo(backEnd, db.Password);
        using (var be = DhDatabase.Open(backEnd, db.Password))
        {
            be.Exec("DELETE FROM _dh_objects");
            be.SetInfo("links", null);
            be.SetInfo("frontend", db.FilePath);
            foreach (var t in be.Tables.Where(t => local.All(l => !string.Equals(l.Name, t.Name, StringComparison.OrdinalIgnoreCase))).ToList()) be.DeleteTable(t.Name);
        }
        db.Exec("PRAGMA foreign_keys = OFF");
        try
        {
            using (var tx = db.Begin())
            {
                foreach (var t in local) db.Exec($"DROP TABLE {Sql.Q(t.Name)}");
                foreach (var table in new[] { "_dh_fields", "_dh_tables", "_dh_relationships", "_dh_attachments" }) db.Exec($"DELETE FROM {table}");
                tx.Commit();
            }
        }
        finally { db.Exec("PRAGMA foreign_keys = ON"); }
        db.Links.RemoveAll(l => l.Kind != "DataHawk" && local.Any(t => string.Equals(t.Name, l.LocalName, StringComparison.OrdinalIgnoreCase)));
        db.Links.Add(new TableLink { Kind = "DataHawk", Source = backEnd, Alias = "be", IsBackEnd = true, LastRefreshed = DateTime.Now });
        db.SaveLinks();
        db.Load();
        Macros.InstallDataMacros(db);
        try { db.Exec("VACUUM"); } catch { }
    }
}

public static class ToolText
{
    public static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024:0.0} MB" : $"{Math.Max(1, bytes / 1024.0):0} KB";
}
