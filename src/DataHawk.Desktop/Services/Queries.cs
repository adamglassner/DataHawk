using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataHawk.Models;

namespace DataHawk.Services;

public sealed class QueryResult
{
    public DataTable Data { get; init; } = new();
    public string Sql { get; init; } = "";
    public bool IsAction { get; init; }
    public int Affected { get; init; }
    public bool Cancelled { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>
/// Saved queries: turns the designer grid into SQL, runs select, totals, crosstab and action queries (make-table,
/// append, update, delete), asks for [parameters], and lets queries use other saved queries as if they were tables.
/// </summary>
public static partial class Queries
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Asks for a parameter value; null cancels.</summary>
    public delegate string? AskParameter(string prompt);

    /// <summary>Asks to go ahead with an action query that will change <paramref name="count"/> records.</summary>
    public delegate bool ConfirmAction(string message);

    public static QueryDef Def(DbObject o) => Defs.Read<QueryDef>(o.Definition);

    public static string ColumnExpr(QueryColumn c, DhDatabase db, out string? alias)
    {
        alias = null;
        string f = c.Field.Trim();
        if (f == "*") return c.Table.Length > 0 ? Sql.Q(c.Table) + ".*" : "*";
        int colon = f.IndexOf(':');
        if (colon > 0 && !f.StartsWith('[') && f.IndexOf('(') is int p && (p < 0 || p > colon))
        {
            alias = f[..colon].Trim();
            return f[(colon + 1)..].Trim();
        }
        if (c.Table.Length > 0 && IsSimpleName(f)) return Sql.Q(c.Table) + "." + Sql.Q(f.Trim('[', ']'));
        if (IsSimpleName(f) && !f.StartsWith('[')) return Sql.Q(f);
        return f;
    }

    private static bool IsSimpleName(string f)
    {
        string t = f.Trim();
        if (t.StartsWith('[') && t.EndsWith(']') && t.IndexOf(']') == t.Length - 1) return true;
        return t.Length > 0 && t.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == ' ') && !t.Contains("  ");
    }

    private static string DefaultAlias(QueryColumn c)
    {
        string f = c.Field.Trim().Trim('[', ']');
        return c.Total switch
        {
            "Sum" => "SumOf" + f,
            "Avg" => "AvgOf" + f,
            "Count" => "CountOf" + f,
            "Min" => "MinOf" + f,
            "Max" => "MaxOf" + f,
            "First" => "FirstOf" + f,
            "Last" => "LastOf" + f,
            _ => f,
        };
    }

    private static string Aggregate(string total, string expr) => total switch
    {
        "Sum" => $"Sum({expr})",
        "Avg" => $"Avg({expr})",
        "Count" => expr == "*" || expr.EndsWith(".*") ? "Count(*)" : $"Count({expr})",
        "Min" => $"Min({expr})",
        "Max" => $"Max({expr})",
        "First" => $"Min({expr})",
        "Last" => $"Max({expr})",
        _ => expr,
    };

    private static string FromClause(QueryDef q)
    {
        if (q.Tables.Count == 0) return "";
        var included = new List<string> { q.Tables[0].Name };
        var sb = new StringBuilder(Sql.Q(q.Tables[0].Name));
        var used = new HashSet<QueryJoin>();
        var pending = q.Tables.Skip(1).Select(t => t.Name).ToList();
        while (pending.Count > 0)
        {
            bool progress = false;
            foreach (var name in pending.ToList())
            {
                var joins = q.Joins.Where(j => !used.Contains(j) &&
                    (string.Equals(j.Right, name, StringComparison.OrdinalIgnoreCase) && included.Contains(j.Left, StringComparer.OrdinalIgnoreCase) ||
                     string.Equals(j.Left, name, StringComparison.OrdinalIgnoreCase) && included.Contains(j.Right, StringComparer.OrdinalIgnoreCase))).ToList();
                if (joins.Count == 0) continue;
                var j0 = joins[0];
                bool newIsRight = string.Equals(j0.Right, name, StringComparison.OrdinalIgnoreCase);
                string kind = j0.Kind switch
                {
                    "Left" => newIsRight ? "LEFT JOIN" : "RIGHT JOIN",
                    "Right" => newIsRight ? "RIGHT JOIN" : "LEFT JOIN",
                    _ => "INNER JOIN",
                };
                var on = joins.Select(j => $"{Sql.Q(j.Left)}.{Sql.Q(j.LeftField)} = {Sql.Q(j.Right)}.{Sql.Q(j.RightField)}");
                sb.Append($" {kind} {Sql.Q(name)} ON {string.Join(" AND ", on)}");
                foreach (var j in joins) used.Add(j);
                included.Add(name);
                pending.Remove(name);
                progress = true;
            }
            if (!progress)
            {
                // Tables with no join: every combination (like Access).
                var name = pending[0];
                sb.Append($", {Sql.Q(name)}");
                included.Add(name);
                pending.RemoveAt(0);
            }
        }
        return sb.ToString();
    }

    private static string? Where(QueryDef q, DhDatabase db, bool totals, bool having)
    {
        var and1 = new List<string>();
        var and2 = new List<string>();
        foreach (var c in q.Columns.Where(c => c.Field.Length > 0 && c.Crosstab != "Value"))
        {
            bool aggregate = totals && c.Total is not ("Group By" or "Where" or "Expression");
            if (having != aggregate) continue;
            string expr = ColumnExpr(c, db, out _);
            if (aggregate) expr = Aggregate(c.Total, expr);
            if (c.Criteria.Trim().Length > 0) and1.Add("(" + AccessSql.Criteria(expr, c.Criteria) + ")");
            if (c.Or.Trim().Length > 0) and2.Add("(" + AccessSql.Criteria(expr, c.Or) + ")");
        }
        if (and1.Count == 0 && and2.Count == 0) return null;
        if (and2.Count == 0) return string.Join(" AND ", and1);
        if (and1.Count == 0) return string.Join(" AND ", and2);
        return $"({string.Join(" AND ", and1)}) OR ({string.Join(" AND ", and2)})";
    }

    /// <summary>The Access-style SQL for a query (what SQL view shows).</summary>
    public static string BuildSql(QueryDef q, DhDatabase db)
    {
        if (q.SqlMode) return q.Sql;
        if (q.Tables.Count == 0) return "";
        var cols = q.Columns.Where(c => c.Field.Trim().Length > 0).ToList();
        string from = FromClause(q);
        bool totals = q.Type == QueryType.Totals;
        string? where = Where(q, db, totals, having: false);
        string first = Sql.Q(q.Tables[0].Name);
        switch (q.Type)
        {
            case QueryType.Update:
            {
                var sets = cols.Where(c => c.UpdateTo.Trim().Length > 0).Select(c => $"{Sql.Q(c.Field.Trim('[', ']'))} = {c.UpdateTo.Trim()}").ToList();
                if (sets.Count == 0) return $"UPDATE {first} SET /* type a value in Update To */";
                return $"UPDATE {first} SET {string.Join(", ", sets)}" + (where != null ? $" WHERE {StripTable(where, q.Tables[0].Name)}" : "");
            }
            case QueryType.Delete:
                return $"DELETE FROM {first}" + (where != null ? $" WHERE {StripTable(where, q.Tables[0].Name)}" : "");
        }

        var select = new List<string>();
        var groupBy = new List<string>();
        foreach (var c in cols)
        {
            if (totals && c.Total == "Where") continue;
            string expr = ColumnExpr(c, db, out var alias);
            if (totals && c.Total is not ("Group By" or "Expression"))
            {
                alias ??= DefaultAlias(c);
                expr = Aggregate(c.Total, expr);
            }
            else if (totals && c.Total == "Group By") groupBy.Add(expr);
            if (!c.Show) continue;
            if (q.Type == QueryType.Append && c.AppendTo.Trim().Length == 0) continue;
            select.Add(alias != null ? $"{expr} AS {Sql.Q(alias)}" : expr);
        }
        if (select.Count == 0) select.Add("*");
        var sb = new StringBuilder("SELECT ");
        if (q.Distinct) sb.Append("DISTINCT ");
        sb.Append(string.Join(", ", select));
        sb.Append(" FROM ").Append(from);
        if (where != null) sb.Append(" WHERE ").Append(where);
        if (groupBy.Count > 0) sb.Append(" GROUP BY ").Append(string.Join(", ", groupBy));
        if (totals && Where(q, db, true, having: true) is { } having) sb.Append(" HAVING ").Append(having);
        var order = cols.Where(c => c.Sort is "Ascending" or "Descending").Select(c =>
        {
            string e = ColumnExpr(c, db, out var a);
            if (totals && c.Total is not ("Group By" or "Expression" or "Where")) e = Aggregate(c.Total, e);
            return e + (c.Sort == "Descending" ? " DESC" : "");
        }).ToList();
        if (order.Count > 0) sb.Append(" ORDER BY ").Append(string.Join(", ", order));
        if (q.Top > 0) sb.Append(" LIMIT ").Append(q.Top.ToString(Inv));
        string sql = sb.ToString();
        if (q.Type == QueryType.Append && q.Target.Length > 0)
        {
            var targets = cols.Where(c => c.Show && c.AppendTo.Trim().Length > 0).Select(c => Sql.Q(c.AppendTo.Trim('[', ']'))).ToList();
            return $"INSERT INTO {Sql.Q(q.Target)} ({string.Join(", ", targets)}) {sql}";
        }
        return sql;
    }

    private static string StripTable(string where, string table) => where.Replace(Sql.Q(table) + ".", "");

    /// <summary>Every name a query can use without it being a parameter: tables, queries, fields.</summary>
    public static HashSet<string> KnownNames(DhDatabase db)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in db.Tables)
        {
            set.Add(t.Name);
            foreach (var f in t.Fields) set.Add(f.Name);
        }
        foreach (var o in db.ObjectsOf(ObjectKind.Query))
        {
            set.Add(o.Name);
            var d = Def(o);
            foreach (var c in d.Columns)
            {
                string f = c.Field.Trim();
                int colon = f.IndexOf(':');
                if (colon > 0) set.Add(f[..colon].Trim());
                else set.Add(DefaultAlias(c));
            }
            if (d.SqlMode)
            {
                foreach (Match m in AsAlias().Matches(d.Sql)) set.Add(m.Groups[1].Value.Trim('[', ']'));
            }
        }
        return set;
    }

    [GeneratedRegex(@"\bAS\s+(\[[^\]]+\]|\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex AsAlias();

    /// <summary>Adds the saved queries a SQL statement uses as WITH clauses, so they work like tables.</summary>
    public static string WithSavedQueries(string accessSql, DhDatabase db, HashSet<string>? visiting = null)
    {
        visiting ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ctes = new List<(string Name, string Sql)>();
        Collect(accessSql, db, visiting, ctes);
        if (ctes.Count == 0) return accessSql;
        string with = string.Join(", ", ctes.Select(c => $"{Sql.Q(c.Name)} AS ({c.Sql})"));
        string trimmed = accessSql.TrimStart();
        if (trimmed.StartsWith("WITH ", StringComparison.OrdinalIgnoreCase)) return "WITH " + with + ", " + trimmed[5..];
        if (trimmed.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
        {
            // SQLite takes WITH before INSERT/UPDATE/DELETE too.
            return "WITH " + with + " " + trimmed;
        }
        return "WITH " + with + " " + trimmed;
    }

    private static void Collect(string sql, DhDatabase db, HashSet<string> visiting, List<(string Name, string Sql)> ctes)
    {
        foreach (var o in db.ObjectsOf(ObjectKind.Query))
        {
            if (ctes.Any(c => string.Equals(c.Name, o.Name, StringComparison.OrdinalIgnoreCase))) continue;
            if (db.Table(o.Name) != null) continue;
            bool used = sql.Contains(Sql.Q(o.Name), StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(sql, $@"(?<![\w\[]){Regex.Escape(o.Name)}(?![\w\]])", RegexOptions.IgnoreCase) && !o.Name.Contains(' ');
            if (!used) continue;
            var d = Def(o);
            if (d.Type is not (QueryType.Select or QueryType.Totals)) continue;
            if (!visiting.Add(o.Name)) throw new DbUserException($"{o.Name} uses itself (through other queries).");
            string inner = AccessSql.TopToLimit(BuildSql(d, db));
            Collect(inner, db, visiting, ctes);
            ctes.Add((o.Name, inner));
            visiting.Remove(o.Name);
        }
    }

    /// <summary>Turns Access SQL into SQLite SQL, asking for any parameters. Null when a prompt was cancelled.</summary>
    public static (string Sql, List<KeyValuePair<string, object?>> Parameters)? Prepare(string accessSql, DhDatabase db, AskParameter? ask)
    {
        string full = WithSavedQueries(AccessSql.TopToLimit(accessSql), db);
        var t = AccessSql.Translate(full, KnownNames(db));
        var ps = new List<KeyValuePair<string, object?>>();
        for (int i = 0; i < t.Parameters.Count; i++)
        {
            string? value = ask == null ? "" : ask(t.Parameters[i]);
            if (value == null) return null;
            ps.Add(new("@p" + i, AccessSql.ParameterValue(value)));
        }
        return (t.Sql, ps);
    }

    /// <summary>Runs a saved query by name.</summary>
    public static QueryResult Run(DhDatabase db, string name, AskParameter? ask = null, ConfirmAction? confirm = null, int limit = int.MaxValue)
    {
        var o = db.Object(ObjectKind.Query, name) ?? throw new DbUserException($"There's no query called {name}.");
        return Run(db, Def(o), ask, confirm, limit);
    }

    public static bool IsActionSql(string sql)
    {
        string t = Regex.Replace(sql.TrimStart(), @"^WITH\s.*?\)\s*(?=INSERT|UPDATE|DELETE|SELECT|REPLACE)", "", RegexOptions.IgnoreCase | RegexOptions.Singleline).TrimStart();
        foreach (var k in new[] { "INSERT", "UPDATE", "DELETE", "REPLACE", "CREATE", "DROP", "ALTER" })
            if (t.StartsWith(k, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static QueryResult Run(DhDatabase db, QueryDef q, AskParameter? ask = null, ConfirmAction? confirm = null, int limit = int.MaxValue)
    {
        if (q.Type == QueryType.Crosstab && !q.SqlMode) return RunCrosstab(db, q, ask, limit);
        if (q.Type == QueryType.MakeTable && !q.SqlMode) return RunMakeTable(db, q, ask, confirm);
        string sql = BuildSql(q, db);
        if (sql.Trim().Length == 0) throw new DbUserException("Add a table and some fields to the query first.");
        return RunSql(db, sql, ask, confirm, limit);
    }

    /// <summary>Runs SQL (Access style). Action statements are run in a transaction and need <paramref name="confirm"/>.</summary>
    public static QueryResult RunSql(DhDatabase db, string sql, AskParameter? ask = null, ConfirmAction? confirm = null, int limit = int.MaxValue)
    {
        var prepared = Prepare(sql, db, ask);
        if (prepared == null) return new QueryResult { Cancelled = true, Sql = sql };
        var (text, ps) = prepared.Value;
        if (IsActionSql(text))
        {
            using var tx = db.Begin();
            int n;
            using (var cmd = db.Command(text, ps)) n = cmd.ExecuteNonQuery();
            string verb = Verb(text);
            if (confirm != null && !confirm($"You're about to {verb} {n} record{(n == 1 ? "" : "s")}. Once you click Yes, you can't undo it."))
            {
                tx.Rollback();
                return new QueryResult { Cancelled = true, Sql = text, IsAction = true, Affected = 0 };
            }
            tx.Commit();
            if (Regex.IsMatch(text, @"^\s*(CREATE|DROP|ALTER)\b", RegexOptions.IgnoreCase)) db.Load();
            else db.RefreshCounts();
            db.RaiseChanged();
            return new QueryResult { Sql = text, IsAction = true, Affected = n, Message = $"{n} record{(n == 1 ? "" : "s")} {Past(verb)}." };
        }
        var data = db.Query(text, ps, limit);
        return new QueryResult { Data = data, Sql = text };
    }

    private static string Verb(string sql)
    {
        string t = Regex.Replace(sql.TrimStart(), @"^WITH\s.*?\)\s*(?=INSERT|UPDATE|DELETE)", "", RegexOptions.IgnoreCase | RegexOptions.Singleline).TrimStart().ToUpperInvariant();
        if (t.StartsWith("INSERT")) return "append";
        if (t.StartsWith("UPDATE")) return "update";
        if (t.StartsWith("DELETE")) return "delete";
        return "change";
    }

    private static string Past(string verb) => verb switch { "append" => "appended", "update" => "updated", "delete" => "deleted", _ => "changed" };

    private static QueryResult RunCrosstab(DhDatabase db, QueryDef q, AskParameter? ask, int limit)
    {
        var rows = q.Columns.Where(c => c.Crosstab == "Row Heading").ToList();
        var column = q.Columns.FirstOrDefault(c => c.Crosstab == "Column Heading");
        var value = q.Columns.FirstOrDefault(c => c.Crosstab == "Value");
        if (rows.Count == 0 || column == null || value == null) throw new DbUserException("A crosstab query needs at least one Row Heading, one Column Heading and one Value.");
        string from = FromClause(q);
        string? where = Where(q, db, false, false);
        string colExpr = ColumnExpr(column, db, out _);
        string valExpr = ColumnExpr(value, db, out _);
        string agg = value.Total is "Group By" or "" or "Expression" ? "Sum" : value.Total;

        var headsPrep = Prepare($"SELECT DISTINCT {colExpr} FROM {from}" + (where != null ? $" WHERE {where}" : "") + " ORDER BY 1", db, ask);
        if (headsPrep == null) return new QueryResult { Cancelled = true };
        var heads = db.Query(headsPrep.Value.Sql, headsPrep.Value.Parameters).Rows.Cast<DataRow>().Select(r => r[0]).Where(v => v is not DBNull).Take(200).ToList();

        var select = new List<string>();
        var group = new List<string>();
        foreach (var r in rows)
        {
            string e = ColumnExpr(r, db, out var alias);
            select.Add(alias != null ? $"{e} AS {Sql.Q(alias)}" : e);
            group.Add(e);
        }
        var heads2 = new List<KeyValuePair<string, object?>>();
        for (int i = 0; i < heads.Count; i++)
        {
            string label = Convert.ToString(heads[i], CultureInfo.CurrentCulture) ?? "";
            if (label.Length == 0) label = "(blank)";
            select.Add($"{Aggregate(agg, $"CASE WHEN {colExpr} = @h{i} THEN {valExpr} END")} AS {Sql.Q(label)}");
            heads2.Add(new("@h" + i, heads[i]));
        }
        select.Add($"{Aggregate(agg, valExpr)} AS {Sql.Q("Total")}");
        string sql = $"SELECT {string.Join(", ", select)} FROM {from}" + (where != null ? $" WHERE {where}" : "") + $" GROUP BY {string.Join(", ", group)} ORDER BY {string.Join(", ", group)}";
        var prepared = Prepare(sql, db, ask);
        if (prepared == null) return new QueryResult { Cancelled = true };
        var all = prepared.Value.Parameters.Concat(heads2).ToList();
        return new QueryResult { Data = db.Query(prepared.Value.Sql, all, limit), Sql = prepared.Value.Sql };
    }

    private static QueryResult RunMakeTable(DhDatabase db, QueryDef q, AskParameter? ask, ConfirmAction? confirm)
    {
        if (q.Target.Trim().Length == 0) throw new DbUserException("Type the name of the new table (Make Table).");
        var copy = Defs.Read<QueryDef>(Defs.Write(q));
        copy.Type = QueryType.Select;
        var prepared = Prepare(BuildSql(copy, db), db, ask);
        if (prepared == null) return new QueryResult { Cancelled = true };
        var data = db.Query(prepared.Value.Sql, prepared.Value.Parameters);
        if (confirm != null && !confirm($"You're about to paste {data.Rows.Count} record{(data.Rows.Count == 1 ? "" : "s")} into a new table, {q.Target}." + (db.Table(q.Target) != null ? $" The {q.Target} table that's there now will be deleted first." : "")))
            return new QueryResult { Cancelled = true, IsAction = true };
        int n = MakeTable(db, q.Target, data);
        return new QueryResult { IsAction = true, Affected = n, Sql = prepared.Value.Sql, Message = $"{n} record{(n == 1 ? "" : "s")} pasted into {q.Target}." };
    }

    /// <summary>Creates (or replaces) a table from query results, working out field types from the values.</summary>
    public static int MakeTable(DhDatabase db, string name, DataTable data)
    {
        if (db.Table(name) != null) db.DeleteTable(name);
        var def = new TableDef { Name = name, Description = $"Made by a query on {DateTime.Now:d}" };
        var types = new List<Type>();
        foreach (DataColumn col in data.Columns)
        {
            var f = InferField(col.ColumnName, data.Rows.Cast<DataRow>().Select(r => r[col]));
            def.Fields.Add(f);
            types.Add(Values.ClrType(f));
        }
        db.CreateTable(def);
        int n = 0;
        using (var tx = db.Begin())
        {
            string sql = $"INSERT INTO {Sql.Q(name)} ({string.Join(", ", def.Fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", def.Fields.Select((_, i) => "@v" + i))})";
            using var cmd = db.Command(sql);
            for (int i = 0; i < def.Fields.Count; i++) cmd.Parameters.AddWithValue("@v" + i, DBNull.Value);
            foreach (DataRow r in data.Rows)
            {
                for (int i = 0; i < def.Fields.Count; i++) cmd.Parameters["@v" + i].Value = Values.ToDb(Values.FromDb(types[i], r[i]));
                cmd.ExecuteNonQuery();
                n++;
            }
            tx.Commit();
        }
        db.Load();
        return n;
    }

    /// <summary>A field type that fits every value (used by make-table queries and imports).</summary>
    public static FieldDef InferField(string name, IEnumerable<object?> values, int sample = 2000)
    {
        bool allInt = true, allNum = true, allDate = true, allBool = true, any = false;
        int maxLen = 0;
        foreach (var raw in values.Take(sample))
        {
            if (raw == null || raw is DBNull) continue;
            string s = Convert.ToString(raw, Inv)?.Trim() ?? "";
            if (s.Length == 0) continue;
            any = true;
            maxLen = Math.Max(maxLen, s.Length);
            if (raw is long or int) { allDate = false; allBool = false; continue; }
            if (raw is double or decimal) { allInt = false; allDate = false; allBool = false; continue; }
            if (raw is bool) { allInt = allNum = allDate = false; continue; }
            if (raw is DateTime) { allInt = allNum = allBool = false; continue; }
            if (!long.TryParse(s, NumberStyles.Integer, Inv, out _)) allInt = false;
            if (!double.TryParse(s, NumberStyles.Float, Inv, out _) || s.StartsWith('0') && s.Length > 1 && !s.StartsWith("0.")) { allNum = false; allInt = false; }
            if (!(s.Length >= 6 && Values.ParseDate(s) != null && (s.Contains('-') || s.Contains('/')))) allDate = false;
            if (s.ToLowerInvariant() is not ("true" or "false" or "yes" or "no")) allBool = false;
        }
        var f = new FieldDef { Name = name };
        if (!any) { f.Type = FieldType.ShortText; return f; }
        if (allBool) f.Type = FieldType.YesNo;
        else if (allInt) { f.Type = FieldType.Number; f.Size = "Long Integer"; }
        else if (allNum) { f.Type = FieldType.Number; f.Size = "Double"; }
        else if (allDate) f.Type = FieldType.DateTime;
        else if (maxLen > 255) f.Type = FieldType.LongText;
        else f.Type = FieldType.ShortText;
        return f;
    }

    /// <summary>The fields a saved query (or table) gives, for forms, reports and other queries.</summary>
    public static List<string> FieldsOf(DhDatabase db, string source)
    {
        if (db.Table(source) is { } t) return t.Fields.Select(f => f.Name).ToList();
        if (db.Object(ObjectKind.Query, source) is not { } o) return [];
        try
        {
            var q = Def(o);
            var prepared = Prepare(BuildSql(q, db), db, _ => "");
            if (prepared == null || IsActionSql(prepared.Value.Sql)) return [];
            using var cmd = db.Command(prepared.Value.Sql + (prepared.Value.Sql.Contains(" LIMIT ", StringComparison.OrdinalIgnoreCase) ? "" : " LIMIT 0"), prepared.Value.Parameters);
            using var r = cmd.ExecuteReader();
            return Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToList();
        }
        catch { return []; }
    }

    /// <summary>Records of a table or select query (for forms and reports). Parameters are asked through <paramref name="ask"/>.</summary>
    public static DataTable? SourceData(DhDatabase db, string source, AskParameter? ask = null)
    {
        if (db.Table(source) is { } t)
        {
            string cols = string.Join(", ", t.Fields.Select(f => Sql.Q(f.Name)));
            var raw = db.Query($"SELECT {cols} FROM {t.Q}");
            return Typed(db, t, raw);
        }
        if (db.Object(ObjectKind.Query, source) is null) return null;
        var result = Run(db, source, ask);
        return result.Cancelled ? null : result.Data;
    }

    /// <summary>A query result with a table's field types (so dates and numbers sort and total properly).</summary>
    public static DataTable Typed(DhDatabase db, TableDef t, DataTable raw)
    {
        var typed = new DataTable(t.Name);
        var types = t.Fields.Select(db.ClrType).ToList();
        foreach (var (f, type) in t.Fields.Zip(types)) typed.Columns.Add(f.Name, type).Caption = f.DisplayName;
        typed.BeginLoadData();
        foreach (DataRow r in raw.Rows)
            typed.LoadDataRow(types.Select((type, i) => Values.FromDb(type, r[i]) ?? (object)DBNull.Value).ToArray(), true);
        typed.EndLoadData();
        return typed;
    }
}
