using System.Data;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>A lookup choice: the stored value and what's shown for it.</summary>
public sealed record LookupItem(object? Key, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A file kept in an Attachment field.</summary>
public sealed record AttachmentInfo(long Id, string FileName, long Size, DateTime Added);

/// <summary>
/// The records of one table in memory (a DataTable with typed columns) for datasheets and forms. Changes are written to
/// the database a record at a time, like Access: when you leave a record, or when <see cref="Save"/> is called.
/// Required fields, Field Size, validation rules and referential integrity are checked, and problems come back as
/// plain sentences.
/// </summary>
public sealed partial class TableData
{
    public const string RowId = "__rowid";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public DhDatabase Db { get; }
    public TableDef Def { get; }
    public DataTable Table { get; } = new();
    public DataView View { get; }
    /// <summary>When true, records are written as soon as they're committed (on the UI thread, just after).</summary>
    public bool AutoSave { get; set; } = true;
    /// <summary>Raised when a record couldn't be written (the message says why).</summary>
    public event Action<DataRow, string>? SaveFailed;
    /// <summary>Raised after a record was written.</summary>
    public event Action<DataRow>? SaveSucceeded;
    public string? Where { get; }

    private bool _suspend;
    private readonly Dictionary<string, (string Sql, List<string> Refs)?> _rules = [];

    private TableData(DhDatabase db, TableDef def, string? where)
    {
        Db = db;
        Def = def;
        Where = where;
        View = new DataView(Table);
    }

    public static TableData Load(DhDatabase db, TableDef def, string? where = null, IEnumerable<KeyValuePair<string, object?>>? parameters = null)
    {
        var d = new TableData(db, def, where);
        d.Build(parameters);
        return d;
    }

    private void Build(IEnumerable<KeyValuePair<string, object?>>? parameters)
    {
        Table.TableName = Def.Name;
        Table.Columns.Add(RowId, typeof(long));
        var types = new List<Type>();
        foreach (var f in Def.Fields)
        {
            var type = Db.ClrType(f);
            types.Add(type);
            var col = Table.Columns.Add(f.Name, type);
            col.Caption = f.DisplayName;
            col.AllowDBNull = true;
            if (f.Type == FieldType.AutoNumber || f.Type == FieldType.Attachment) col.ReadOnly = false;
        }
        string cols = string.Join(", ", Def.Fields.Select(f => Sql.Q(f.Name)));
        using (var cmd = Db.Command($"SELECT rowid, {cols} FROM {Def.Q}{(Where is { Length: > 0 } ? " WHERE " + Where : "")}", parameters))
        using (var r = cmd.ExecuteReader())
        {
            Table.BeginLoadData();
            var values = new object?[Def.Fields.Count + 1];
            while (r.Read())
            {
                values[0] = r.GetInt64(0);
                for (int i = 0; i < Def.Fields.Count; i++)
                    values[i + 1] = r.IsDBNull(i + 1) ? DBNull.Value : Values.FromDb(types[i], r.GetValue(i + 1)) ?? (object)DBNull.Value;
                Table.LoadDataRow(values, true);
            }
            Table.EndLoadData();
        }
        Table.AcceptChanges();
        Table.TableNewRow += (_, e) =>
        {
            _suspend = true;
            try
            {
                for (int i = 0; i < Def.Fields.Count; i++)
                    if (Values.DefaultFor(Def.Fields[i], types[i]) is { } v) e.Row[Def.Fields[i].Name] = v;
                if (Def.Fields.FirstOrDefault(f => f.Type == FieldType.Attachment) is not null)
                    foreach (var f in Def.Fields.Where(f => f.Type == FieldType.Attachment)) e.Row[f.Name] = 0L;
            }
            finally { _suspend = false; }
        };
        Table.RowChanged += (_, e) =>
        {
            if (_suspend || !AutoSave) return;
            if (e.Action is not (DataRowAction.Add or DataRowAction.Change)) return;
            var row = e.Row;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (row.RowState is DataRowState.Added or DataRowState.Modified)
                {
                    var error = Save(row);
                    if (error != null) SaveFailed?.Invoke(row, error);
                    else SaveSucceeded?.Invoke(row);
                }
            });
        };
    }

    public long RowIdOf(DataRow row) => row[RowId] is long l ? l : 0;

    public DataRow? FindByRowId(long id) => Table.Rows.Cast<DataRow>().FirstOrDefault(r => r.RowState != DataRowState.Deleted && RowIdOf(r) == id);

    // ===== Checking a record =====

    /// <summary>What's wrong with a record, or null. Checks required fields, Field Size, data types and validation rules.</summary>
    public string? Validate(DataRow row)
    {
        for (int i = 0; i < Def.Fields.Count; i++)
        {
            var f = Def.Fields[i];
            object v = row[f.Name];
            bool empty = v is DBNull || v is string s0 && s0.Length == 0;
            if (f.Type == FieldType.AutoNumber) continue;
            if (empty && (f.Required || f.PrimaryKey) && f.Type != FieldType.YesNo)
                return $"{f.DisplayName} needs a value.";
            if (v is string s && f.MaxLength is int max && s.Length > max)
                return $"{f.DisplayName} can be up to {max} characters long (this is {s.Length}).";
            if (!empty && f.ValidationRule.Trim().Length > 0)
            {
                var ok = CheckRule(f, row);
                if (ok == false)
                    return f.ValidationText.Trim().Length > 0 ? f.ValidationText.Trim() : $"The value in {f.DisplayName} doesn't fit its validation rule: {f.ValidationRule}";
            }
        }
        return null;
    }

    [GeneratedRegex(@"\[([^\]]+)\]")]
    private static partial Regex FieldRef();

    /// <summary>Runs a field's validation rule through SQLite. Null when the rule itself doesn't make sense.</summary>
    public bool? CheckRule(FieldDef f, DataRow row)
    {
        if (!_rules.TryGetValue(f.Name, out var compiled))
        {
            compiled = Compile(f.ValidationRule);
            _rules[f.Name] = compiled;
        }
        if (compiled is not { } c) return null;
        try
        {
            using var cmd = Db.Command($"SELECT CASE WHEN ({c.Sql}) THEN 1 ELSE 0 END");
            cmd.Parameters.AddWithValue("@__v", Values.ToDb(row[f.Name]));
            for (int i = 0; i < c.Refs.Count; i++)
                cmd.Parameters.AddWithValue("@f" + i, Def.Field(c.Refs[i]) is { } rf ? Values.ToDb(row[rf.Name]) : DBNull.Value);
            return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L, Inv) == 1;
        }
        catch { return null; }
    }

    private (string Sql, List<string> Refs)? Compile(string rule)
    {
        var refs = new List<string>();
        string cond = AccessSql.Criteria("@__v", rule);
        cond = FieldRef().Replace(cond, m =>
        {
            string name = m.Groups[1].Value;
            if (Def.Field(name) == null) return m.Value;
            int i = refs.FindIndex(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) { refs.Add(name); i = refs.Count - 1; }
            return "@f" + i;
        });
        try
        {
            string sql = AccessSql.Translate(cond).Sql;
            return (sql, refs);
        }
        catch { return null; }
    }

    /// <summary>Checks a validation rule's wording (for Design view). Returns a problem, or null.</summary>
    public static string? RuleProblem(DhDatabase db, TableDef def, FieldDef f)
    {
        if (f.ValidationRule.Trim().Length == 0) return null;
        var d = new TableData(db, def, null);
        var c = d.Compile(f.ValidationRule);
        if (c == null) return $"The validation rule for {f.Name} doesn't make sense.";
        try
        {
            using var cmd = db.Command($"SELECT CASE WHEN ({c.Value.Sql}) THEN 1 ELSE 0 END");
            cmd.Parameters.AddWithValue("@__v", DBNull.Value);
            for (int i = 0; i < c.Value.Refs.Count; i++) cmd.Parameters.AddWithValue("@f" + i, DBNull.Value);
            cmd.ExecuteScalar();
            return null;
        }
        catch (Exception ex) { return $"The validation rule for {f.Name} doesn't make sense ({ex.Message.Replace("SQLite Error 1: ", "")})."; }
    }

    // ===== Writing =====

    /// <summary>Writes an added or changed record. Returns a problem (and marks the row with it), or null when saved.</summary>
    public string? Save(DataRow row)
    {
        if (row.RowState is not (DataRowState.Added or DataRowState.Modified)) return null;
        var problem = Validate(row);
        if (problem != null) { row.RowError = problem; return problem; }
        try
        {
            if (row.RowState == DataRowState.Added) Insert(row);
            else Update(row);
            _suspend = true;
            try
            {
                row.ClearErrors();
                row.AcceptChanges();
            }
            finally { _suspend = false; }
            Def.RowCount = Def.RowCount + 0;
            return null;
        }
        catch (SqliteException ex)
        {
            string msg = Friendly(ex, row);
            row.RowError = msg;
            return msg;
        }
    }

    private void Insert(DataRow row)
    {
        var fields = Def.Fields.Where(f => !(f.Type == FieldType.AutoNumber && row[f.Name] is DBNull)).ToList();
        string sql = fields.Count == 0
            ? $"INSERT INTO {Def.Q} DEFAULT VALUES"
            : $"INSERT INTO {Def.Q} ({string.Join(", ", fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", fields.Select((_, i) => "@v" + i))})";
        using (var cmd = Db.Command(sql))
        {
            for (int i = 0; i < fields.Count; i++) cmd.Parameters.AddWithValue("@v" + i, ToDb(fields[i], row[fields[i].Name]));
            cmd.ExecuteNonQuery();
        }
        long rid = Convert.ToInt64(Db.Scalar("SELECT last_insert_rowid()") ?? 0L, Inv);
        Def.RowCount++;
        _suspend = true;
        try
        {
            row[RowId] = rid;
            ReadBack(row, rid);
        }
        finally { _suspend = false; }
    }

    /// <summary>Values the database filled in (AutoNumber, defaults) copied back into the row.</summary>
    private void ReadBack(DataRow row, long rid)
    {
        string cols = string.Join(", ", Def.Fields.Select(f => Sql.Q(f.Name)));
        var r = Db.Rows($"SELECT {cols} FROM {Def.Q} WHERE rowid=@r", ("r", rid)).FirstOrDefault();
        if (r == null) return;
        for (int i = 0; i < Def.Fields.Count; i++)
        {
            var type = Table.Columns[Def.Fields[i].Name]!.DataType;
            row[Def.Fields[i].Name] = Values.FromDb(type, r[i]) ?? (object)DBNull.Value;
        }
    }

    private void Update(DataRow row)
    {
        var changed = Def.Fields.Where(f => !Equals(row[f.Name, DataRowVersion.Original], row[f.Name, DataRowVersion.Current])).ToList();
        if (changed.Count == 0) return;
        string sql = $"UPDATE {Def.Q} SET {string.Join(", ", changed.Select((f, i) => $"{Sql.Q(f.Name)} = @v{i}"))} WHERE rowid = @rid";
        using var cmd = Db.Command(sql);
        for (int i = 0; i < changed.Count; i++) cmd.Parameters.AddWithValue("@v" + i, ToDb(changed[i], row[changed[i].Name]));
        cmd.Parameters.AddWithValue("@rid", RowIdOf(row));
        if (cmd.ExecuteNonQuery() == 0) throw new SqliteException("This record was deleted by someone else.", 1);
        // A cascading update may have changed the key's rowid alias: read back.
        if (changed.Any(f => f.PrimaryKey))
        {
            _suspend = true;
            try { ReadBack(row, RowIdOf(row)); } finally { _suspend = false; }
        }
    }

    private static object ToDb(FieldDef f, object v)
    {
        if (v is DBNull) return f.Type == FieldType.YesNo ? 0L : DBNull.Value;
        if (v is string s && s.Length == 0 && !f.IsText) return DBNull.Value;
        return Values.ToDb(v);
    }

    /// <summary>Deletes records. Returns a problem (nothing is deleted then), or null.</summary>
    public string? Delete(IList<DataRow> rows)
    {
        var real = rows.Where(r => r.RowState != DataRowState.Detached && r.RowState != DataRowState.Deleted).ToList();
        if (real.Count == 0) return null;
        try
        {
            using (var tx = Db.Begin())
            {
                foreach (var row in real.Where(r => r.RowState != DataRowState.Added))
                {
                    Db.Exec($"DELETE FROM {Def.Q} WHERE rowid=@r", ("r", RowIdOf(row)));
                    if (Db.HasMetadata(Def.Schema))
                        Db.Exec($"DELETE FROM {(Def.Schema == "main" ? "" : Sql.Q(Def.Schema) + ".")}_dh_attachments WHERE table_name=@t AND row_key=@r", ("t", Def.Name), ("r", RowIdOf(row)));
                }
                tx.Commit();
            }
            _suspend = true;
            try
            {
                foreach (var row in real)
                {
                    bool added = row.RowState == DataRowState.Added;
                    row.Delete();
                    if (!added) row.AcceptChanges();
                    else if (row.RowState != DataRowState.Detached) row.AcceptChanges();
                }
            }
            finally { _suspend = false; }
            Def.RowCount = Math.Max(0, Def.RowCount - real.Count);
            return null;
        }
        catch (SqliteException ex)
        {
            return Friendly(ex, null);
        }
    }

    /// <summary>Puts a record back the way it was before it was changed (Esc in Access).</summary>
    public void Undo(DataRow row)
    {
        _suspend = true;
        try
        {
            row.ClearErrors();
            row.RejectChanges();
        }
        finally { _suspend = false; }
    }

    /// <summary>Writes every record that's waiting. Returns the problems.</summary>
    public List<string> SaveAll()
    {
        var problems = new List<string>();
        foreach (var row in Table.Rows.Cast<DataRow>().Where(r => r.RowState is DataRowState.Added or DataRowState.Modified).ToList())
            if (Save(row) is { } p) problems.Add(p);
        return problems;
    }

    public int Pending => Table.Rows.Cast<DataRow>().Count(r => r.RowState is DataRowState.Added or DataRowState.Modified);

    /// <summary>A database error as a sentence about this table.</summary>
    /// <summary>The field named in a constraint message like "NOT NULL constraint failed: Books.Title".</summary>
    private FieldDef? ColumnIn(string message)
    {
        int i = message.IndexOf("failed: ", StringComparison.Ordinal);
        string rest = i >= 0 ? message[(i + 8)..].Trim().TrimEnd('\'', '.') : message;
        foreach (var part in rest.Split(','))
        {
            string p = part.Trim();
            string col = p.StartsWith(Def.Name + ".", StringComparison.OrdinalIgnoreCase) ? p[(Def.Name.Length + 1)..] : p.Contains('.') ? p[(p.LastIndexOf('.') + 1)..] : p;
            if (Def.Field(col.Trim('\'', ' ')) is { } f) return f;
        }
        return null;
    }

    public string Friendly(SqliteException ex, DataRow? row)
    {
        int code = ex.SqliteExtendedErrorCode;
        switch (code)
        {
            case 787: // foreign key
                if (row == null)
                {
                    var children = Db.Relationships.Where(r => r.EnforceIntegrity && string.Equals(r.PrimaryTable, Def.Name, StringComparison.OrdinalIgnoreCase) && !r.CascadeDelete).Select(r => r.RelatedTable).Distinct().ToList();
                    return $"This record can't be deleted because {(children.Count > 0 ? string.Join(" and ", children) : "another table")} has records that use it.";
                }
                foreach (var r in Db.Relationships.Where(r => r.EnforceIntegrity && string.Equals(r.RelatedTable, Def.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var v = row[r.RelatedField];
                    if (v is DBNull) continue;
                    var parent = Db.Table(r.PrimaryTable);
                    if (parent == null) continue;
                    long n = Convert.ToInt64(Db.Scalar($"SELECT count(*) FROM {parent.Q} WHERE {Sql.Q(r.PrimaryField)} = @v", ("v", Values.ToDb(v))) ?? 0L, Inv);
                    if (n == 0) return $"There's no record in {r.PrimaryTable} with {r.PrimaryField} {v}. Pick one that's there, or add it to {r.PrimaryTable} first.";
                }
                if (Db.Relationships.Any(r => r.EnforceIntegrity && string.Equals(r.PrimaryTable, Def.Name, StringComparison.OrdinalIgnoreCase)))
                    return "This key can't be changed because other tables have records that use it.";
                return "This change doesn't match a related table.";
            case 1555 or 2067: // primary key, unique
                var key = ColumnIn(ex.Message);
                return key != null ? $"Another record already has this {key.DisplayName}. It has to be different for every record." : "Another record already has the same key. It has to be different for every record.";
            case 1299: // not null
                var field = ColumnIn(ex.Message);
                return $"{field?.DisplayName ?? "A required field"} needs a value.";
            case 275:
                return "The record doesn't pass a check on the table.";
        }
        if (ex.SqliteErrorCode == 5 || ex.SqliteErrorCode == 6) return "Someone else is changing this database right now. Try again in a moment.";
        if (ex.SqliteErrorCode == 8) return "This database is read-only.";
        return ex.Message.Replace("SQLite Error 19: ", "").Replace("SQLite Error 1: ", "");
    }

    // ===== Lookups =====

    /// <summary>The choices for a Lookup field (or a value list), with what to show for each.</summary>
    public static List<LookupItem> LookupItems(DhDatabase db, FieldDef f)
    {
        var list = new List<LookupItem>();
        if (f.Type == FieldType.ShortText && f.ValueList.Trim().Length > 0)
        {
            foreach (var v in f.ValueList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) list.Add(new LookupItem(v, v));
            return list;
        }
        if (f.Type != FieldType.Lookup || db.Table(f.LookupTable) is not { } t) return list;
        var key = t.Field(f.LookupField) ?? t.Key;
        if (key == null) return list;
        var shown = (f.LookupDisplay.Length > 0 ? t.Field(f.LookupDisplay) : null) ?? t.Fields.Where(x => x.Type == FieldType.ShortText).Take(2).LastOrDefault(x => x.Name.Contains("Last", StringComparison.OrdinalIgnoreCase)) ?? t.DisplayField ?? key;
        var first = t.Fields.FirstOrDefault(x => x.Type == FieldType.ShortText && x.Name.Contains("First", StringComparison.OrdinalIgnoreCase));
        var last = t.Fields.FirstOrDefault(x => x.Type == FieldType.ShortText && x.Name.Contains("Last", StringComparison.OrdinalIgnoreCase));
        string display = f.LookupDisplay.Length == 0 && first != null && last != null
            ? $"COALESCE({Sql.Q(first.Name)},'') || ' ' || COALESCE({Sql.Q(last.Name)},'')"
            : Sql.Q(shown.Name);
        var type = Values.ClrType(key);
        try
        {
            foreach (var r in db.Rows($"SELECT {Sql.Q(key.Name)}, {display} FROM {t.Q} ORDER BY 2 COLLATE NOCASE LIMIT 5000"))
            {
                var k = Values.FromDb(type == typeof(long) || key.Type == FieldType.AutoNumber ? typeof(long) : type, r[0]);
                string text = Convert.ToString(r[1], CultureInfo.CurrentCulture) ?? "";
                if (shown != key && key.Type == FieldType.AutoNumber) text = text.Trim();
                list.Add(new LookupItem(k, text.Length > 0 ? text : Convert.ToString(k, Inv) ?? ""));
            }
        }
        catch { /* the lookup table changed; no choices */ }
        return list;
    }

    // ===== Attachments =====

    private string A => Def.Schema == "main" ? "_dh_attachments" : Sql.Q(Def.Schema) + "._dh_attachments";

    public List<AttachmentInfo> Attachments(string field, long rowId)
    {
        if (!Db.HasMetadata(Def.Schema)) return [];
        return Db.Rows($"SELECT id, file_name, length(data), added FROM {A} WHERE table_name=@t AND field_name=@f AND row_key=@r ORDER BY id", ("t", Def.Name), ("f", field), ("r", rowId))
            .Select(r => new AttachmentInfo(Convert.ToInt64(r[0], Inv), Convert.ToString(r[1], Inv) ?? "", Convert.ToInt64(r[2] ?? 0L, Inv), Values.ParseDate(Convert.ToString(r[3], Inv) ?? "") ?? DateTime.Now)).ToList();
    }

    public void AddAttachment(DataRow row, string field, string path)
    {
        Db.EnsureMetadata(Def.Schema);
        long rid = RowIdOf(row);
        if (rid == 0) throw new DbUserException("Save the record first, then add files to it.");
        Db.Exec($"INSERT INTO {A} (table_name, field_name, row_key, file_name, data, added) VALUES (@t, @f, @r, @n, @d, @a)",
            ("t", Def.Name), ("f", field), ("r", rid), ("n", Path.GetFileName(path)), ("d", File.ReadAllBytes(path)), ("a", DateTime.Now.ToString(Values.DateStore, Inv)));
        UpdateAttachmentCount(row, field);
    }

    public void RemoveAttachment(DataRow row, string field, long id)
    {
        Db.Exec($"DELETE FROM {A} WHERE id=@id", ("id", id));
        UpdateAttachmentCount(row, field);
    }

    public byte[] AttachmentData(long id) => Db.Scalar($"SELECT data FROM {A} WHERE id=@id", ("id", id)) as byte[] ?? [];

    private void UpdateAttachmentCount(DataRow row, string field)
    {
        long rid = RowIdOf(row);
        long n = Convert.ToInt64(Db.Scalar($"SELECT count(*) FROM {A} WHERE table_name=@t AND field_name=@f AND row_key=@r", ("t", Def.Name), ("f", field), ("r", rid)) ?? 0L, Inv);
        Db.Exec($"UPDATE {Def.Q} SET {Sql.Q(field)} = @n WHERE rowid=@r", ("n", n), ("r", rid));
        _suspend = true;
        try
        {
            row[field] = n;
            row.AcceptChanges();
        }
        finally { _suspend = false; }
    }
}
