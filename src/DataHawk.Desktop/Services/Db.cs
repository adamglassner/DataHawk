using System.Data;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using DataHawk.Models;

namespace DataHawk.Services;

public sealed class WrongPasswordException(string message) : Exception(message);

/// <summary>A problem with what someone asked for (a name in use, data that doesn't fit…), shown to them as-is.</summary>
public sealed class DbUserException(string message) : Exception(message);

/// <summary>
/// An open DataHawk database: a SQLite file (SQLCipher when it has a password) plus DataHawk's own system tables
/// (_dh_info, _dh_tables, _dh_fields, _dh_objects, _dh_relationships, _dh_attachments) that hold what SQLite doesn't:
/// Access-style field types and properties, saved queries, forms, reports, macros and modules, and relationships.
/// Plain SQLite files open too; the system tables are added the first time something needs saving.
/// </summary>
public sealed partial class DhDatabase : IDisposable
{
    public const string Extension = ".dhdb";
    public const string Filter = "DataHawk databases (*.dhdb)|*.dhdb|SQLite databases (*.db;*.sqlite;*.sqlite3;*.db3)|*.db;*.sqlite;*.sqlite3;*.db3|All files (*.*)|*.*";
    public const string SaveFilter = "DataHawk database (*.dhdb)|*.dhdb";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static DhDatabase() => SQLitePCL.Batteries_V2.Init();

    public string FilePath { get; private set; }
    public string Title => Path.GetFileNameWithoutExtension(FilePath);
    public string FileName => Path.GetFileName(FilePath);
    public SqliteConnection Connection { get; private set; }
    public string? Password { get; private set; }
    public bool Encrypted => !string.IsNullOrEmpty(Password);
    public List<TableDef> Tables { get; } = [];
    public List<DbObject> Objects { get; } = [];
    public List<Relationship> Relationships { get; } = [];
    public List<TableLink> Links { get; private set; } = [];
    public DateTime Opened { get; } = DateTime.Now;
    public bool IsDisposed { get; private set; }

    /// <summary>Raised after tables, relationships or saved objects change.</summary>
    public event Action? Changed;

    private DhDatabase(string path, SqliteConnection connection, string? password)
    {
        FilePath = path;
        Connection = connection;
        Password = password;
    }

    // ===== Opening and creating =====

    public static SqliteConnection Connect(string path, string? password, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var b = new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false };
        if (!string.IsNullOrEmpty(password)) b.Password = password;
        var c = new SqliteConnection(b.ToString());
        c.Open();
        return c;
    }

    /// <summary>Opens a database. Throws <see cref="WrongPasswordException"/> when it has a password and none (or the
    /// wrong one) was given.</summary>
    public static DhDatabase Open(string path, string? password = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"{path} isn't there anymore.", path);
        SqliteConnection c;
        try { c = Connect(path, password); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            throw new WrongPasswordException(string.IsNullOrEmpty(password) ? "This database has a password." : "That password isn't right. Try again.");
        }
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master";
            cmd.ExecuteScalar();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            c.Dispose();
            throw new WrongPasswordException(string.IsNullOrEmpty(password) ? "This database has a password." : "That password isn't right. Try again.");
        }
        var db = new DhDatabase(path, c, password);
        db.Configure(c);
        db.Load();
        return db;
    }

    /// <summary>Creates a new, empty database (replacing any file at that path).</summary>
    public static DhDatabase Create(string path, string? password = null)
    {
        if (File.Exists(path)) File.Delete(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var c = Connect(path, password, SqliteOpenMode.ReadWriteCreate);
        var db = new DhDatabase(path, c, password);
        db.Configure(c);
        db.EnsureMetadata("main");
        db.SetInfo("created", DateTime.Now.ToString(Values.DateStore, Inv));
        db.SetInfo("app", $"DataHawk {App.VersionText}");
        db.Load();
        return db;
    }

    private void Configure(SqliteConnection c)
    {
        Exec(c, "PRAGMA foreign_keys = ON");
        Exec(c, "PRAGMA busy_timeout = 5000");
        if (App.Settings.SharedDatabases) { try { Exec(c, "PRAGMA journal_mode = WAL"); } catch { /* read-only media */ } }
        SqlFunctions.Register(c, this);
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        try { Connection.Dispose(); } catch { /* already gone */ }
    }

    /// <summary>Closes and reopens the connection (after the file was replaced, or links changed).</summary>
    public void Reconnect(string? password = null, string? newPath = null)
    {
        try { Connection.Dispose(); } catch { }
        if (newPath != null) FilePath = newPath;
        if (password != null) Password = password.Length == 0 ? null : password;
        Connection = Connect(FilePath, Password);
        Configure(Connection);
        Load();
    }

    // ===== Running SQL =====

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public SqliteCommand Command(string sql, IEnumerable<KeyValuePair<string, object?>>? parameters = null)
    {
        var cmd = Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _tx?.Inner;
        if (parameters != null)
            foreach (var (k, v) in parameters) cmd.Parameters.AddWithValue(k.StartsWith('@') ? k : "@" + k, Values.ToDb(v));
        return cmd;
    }

    private static IEnumerable<KeyValuePair<string, object?>> P((string Name, object? Value)[] ps) => ps.Select(p => new KeyValuePair<string, object?>(p.Name, p.Value));

    public int Exec(string sql, params (string Name, object? Value)[] ps)
    {
        using var cmd = Command(sql, P(ps));
        return cmd.ExecuteNonQuery();
    }

    public object? Scalar(string sql, params (string Name, object? Value)[] ps)
    {
        using var cmd = Command(sql, P(ps));
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    public List<object?[]> Rows(string sql, params (string Name, object? Value)[] ps)
    {
        using var cmd = Command(sql, P(ps));
        using var r = cmd.ExecuteReader();
        var list = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    /// <summary>Runs a query into a DataTable of plain (object) columns.</summary>
    public DataTable Query(string sql, IEnumerable<KeyValuePair<string, object?>>? parameters = null, int limit = int.MaxValue)
    {
        using var cmd = Command(sql, parameters);
        using var r = cmd.ExecuteReader();
        var t = new DataTable();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < r.FieldCount; i++)
        {
            string n = r.GetName(i);
            if (n.Length == 0) n = "Expr" + (i + 1);
            string unique = n;
            for (int k = 1; !names.Add(unique); k++) unique = $"{n}{k}";
            t.Columns.Add(unique, typeof(object));
        }
        int count = 0;
        while (r.Read() && count++ < limit)
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? DBNull.Value : r.GetValue(i);
            t.Rows.Add(row);
        }
        return t;
    }

    private Tx? _tx;
    public bool InTransaction => _tx != null;

    /// <summary>Starts a transaction every command joins until it's committed or disposed (rolled back). Nested calls
    /// join the outer transaction.</summary>
    public Tx Begin()
    {
        if (_tx != null) return new Tx(this, null);
        _tx = new Tx(this, Connection.BeginTransaction());
        return _tx;
    }

    public sealed class Tx : IDisposable
    {
        private readonly DhDatabase _db;
        private bool _done;
        internal SqliteTransaction? Inner { get; }
        internal Tx(DhDatabase db, SqliteTransaction? inner) { _db = db; Inner = inner; }

        public void Commit()
        {
            if (Inner == null || _done) return;
            Inner.Commit();
            End();
        }

        public void Rollback()
        {
            if (Inner == null || _done) return;
            try { Inner.Rollback(); } catch { }
            End();
        }

        private void End()
        {
            _done = true;
            if (_db._tx == this) _db._tx = null;
            Inner?.Dispose();
        }

        public void Dispose()
        {
            if (Inner != null && !_done) Rollback();
        }
    }

    // ===== Names =====

    public static string? NameProblem(string name, string what = "name")
    {
        if (string.IsNullOrWhiteSpace(name)) return $"Type a {what}.";
        if (name.Length > 64) return $"A {what} can be up to 64 characters long.";
        if (name != name.TrimStart()) return $"A {what} can't start with a space.";
        if (name.IndexOfAny(['.', '!', '`', '[', ']', '\n', '\r', '\t']) >= 0) return $"A {what} can't contain . ! ` [ or ].";
        if (name.StartsWith("_dh_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("__dh", StringComparison.OrdinalIgnoreCase))
            return $"That {what} is reserved for DataHawk.";
        return null;
    }

    public TableDef? Table(string name) => Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
    public DbObject? Object(ObjectKind kind, string name) => Objects.FirstOrDefault(o => o.Kind == kind && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
    public IEnumerable<DbObject> ObjectsOf(ObjectKind kind) => Objects.Where(o => o.Kind == kind).OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>True when a table or query already uses the name (they share one namespace, like Access).</summary>
    public bool NameInUse(string name, ObjectKind kind, string? except = null)
    {
        if (except != null && string.Equals(name, except, StringComparison.OrdinalIgnoreCase)) return false;
        if (kind is ObjectKind.Table or ObjectKind.Query)
            return Table(name) != null || Object(ObjectKind.Query, name) != null;
        return Object(kind, name) != null;
    }

    public string UniqueName(string baseName, ObjectKind kind)
    {
        if (!NameInUse(baseName, kind)) return baseName;
        for (int i = 1; ; i++) if (!NameInUse($"{baseName}{i}", kind)) return $"{baseName}{i}";
    }

    /// <summary>All record sources: tables, then queries.</summary>
    public IEnumerable<string> RecordSources => Tables.Select(t => t.Name).Concat(ObjectsOf(ObjectKind.Query).Select(q => q.Name));

    // ===== System tables =====

    private static string M(string schema, string table) => schema is "" or "main" ? table : Sql.Q(schema) + "." + table;

    public bool HasMetadata(string schema = "main")
    {
        try { return Convert.ToInt64(Scalar($"SELECT count(*) FROM {M(schema, "sqlite_master")} WHERE type='table' AND name='_dh_fields'"), Inv) > 0; }
        catch { return false; }
    }

    public void EnsureMetadata(string schema = "main")
    {
        if (HasMetadata(schema)) return;
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_info")} (key TEXT PRIMARY KEY, value TEXT)");
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_tables")} (name TEXT PRIMARY KEY COLLATE NOCASE, description TEXT, created TEXT, modified TEXT)");
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_fields")} (table_name TEXT NOT NULL COLLATE NOCASE, field_name TEXT NOT NULL COLLATE NOCASE, position INTEGER, def TEXT NOT NULL, PRIMARY KEY(table_name, field_name))");
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_objects")} (kind TEXT NOT NULL, name TEXT NOT NULL COLLATE NOCASE, description TEXT, definition TEXT, created TEXT, modified TEXT, PRIMARY KEY(kind, name))");
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_relationships")} (id INTEGER PRIMARY KEY AUTOINCREMENT, primary_table TEXT, primary_field TEXT, related_table TEXT, related_field TEXT, enforce INTEGER, cascade_update INTEGER, cascade_delete INTEGER)");
        Exec($"CREATE TABLE IF NOT EXISTS {M(schema, "_dh_attachments")} (id INTEGER PRIMARY KEY AUTOINCREMENT, table_name TEXT COLLATE NOCASE, field_name TEXT COLLATE NOCASE, row_key INTEGER, file_name TEXT, data BLOB, added TEXT)");
        if (schema == "main")
        {
            // A plain SQLite file becoming a DataHawk database: write down what was worked out about its tables.
            foreach (var t in Tables.Where(t => t.Schema == "main")) SaveTableMeta(t);
            foreach (var r in Relationships.Where(r => r.Id == 0).ToList()) SaveRelationshipMeta(r);
        }
    }

    public string? GetInfo(string key, string schema = "main")
    {
        if (!HasMetadata(schema)) return null;
        return Scalar($"SELECT value FROM {M(schema, "_dh_info")} WHERE key=@k", ("k", key)) as string;
    }

    public void SetInfo(string key, string? value, string schema = "main")
    {
        EnsureMetadata(schema);
        if (value == null) Exec($"DELETE FROM {M(schema, "_dh_info")} WHERE key=@k", ("k", key));
        else Exec($"INSERT INTO {M(schema, "_dh_info")} (key, value) VALUES (@k, @v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("k", key), ("v", value));
    }

    public T GetInfoJson<T>(string key) where T : new() => Defs.Read<T>(GetInfo(key));
    public void SetInfoJson<T>(string key, T value) => SetInfo(key, Defs.Write(value));

    // ===== Loading =====

    /// <summary>Reads every table, saved object, relationship and link again.</summary>
    public void Load()
    {
        Tables.Clear();
        Objects.Clear();
        Relationships.Clear();
        Links = HasMetadata() ? GetInfoJson<List<TableLink>>("links") : [];
        AttachLinks();

        var schemas = new List<string> { "main" };
        schemas.AddRange(Links.Where(l => l.Kind == "DataHawk" && l.Alias.Length > 0 && IsAttached(l.Alias)).Select(l => l.Alias).Distinct());
        foreach (var schema in schemas) LoadTables(schema);

        // Linked copies (ODBC, CSV, Excel, Access) are ordinary tables marked with where they come from.
        foreach (var l in Links.Where(l => l.Kind != "DataHawk"))
            if (Table(l.LocalName) is { } t) t.LinkSource = $"{l.Kind}: {Path.GetFileName(l.Source)}";

        if (HasMetadata())
        {
            foreach (var r in Rows("SELECT kind, name, description, definition, created, modified FROM _dh_objects"))
            {
                if (!Enum.TryParse<ObjectKind>(Convert.ToString(r[0], Inv), out var kind)) continue;
                Objects.Add(new DbObject
                {
                    Kind = kind, Name = Convert.ToString(r[1], Inv) ?? "", Description = Convert.ToString(r[2], Inv) ?? "", Definition = Convert.ToString(r[3], Inv) ?? "",
                    Created = Values.ParseDate(Convert.ToString(r[4], Inv) ?? "") ?? DateTime.Now, Modified = Values.ParseDate(Convert.ToString(r[5], Inv) ?? "") ?? DateTime.Now,
                });
            }
        }
        foreach (var schema in schemas) LoadRelationships(schema);
        Changed?.Invoke();
    }

    private bool IsAttached(string alias) => Rows("PRAGMA database_list").Any(r => string.Equals(Convert.ToString(r[1], Inv), alias, StringComparison.OrdinalIgnoreCase));

    private void AttachLinks()
    {
        foreach (var l in Links.Where(l => l.Kind == "DataHawk" && l.Alias.Length > 0))
        {
            if (IsAttached(l.Alias)) continue;
            if (!File.Exists(l.Source)) continue;
            try
            {
                string? pw = l.IsBackEnd ? Password : LinkPasswords.TryGetValue(l.Source, out var p) ? p : null;
                Exec($"ATTACH DATABASE @p AS {Sql.Q(l.Alias)} KEY @k", ("p", l.Source), ("k", pw ?? ""));
            }
            catch { /* shown as missing in the linked table manager */ }
        }
    }

    /// <summary>Passwords typed for linked databases this session.</summary>
    public Dictionary<string, string> LinkPasswords { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadTables(string schema)
    {
        var meta = new Dictionary<string, List<FieldDef>>(StringComparer.OrdinalIgnoreCase);
        var info = new Dictionary<string, (string Desc, DateTime Created, DateTime Modified)>(StringComparer.OrdinalIgnoreCase);
        bool hasMeta = HasMetadata(schema);
        if (hasMeta)
        {
            foreach (var r in Rows($"SELECT table_name, def FROM {M(schema, "_dh_fields")} ORDER BY table_name, position"))
            {
                try
                {
                    var f = JsonSerializer.Deserialize<FieldDef>(Convert.ToString(r[1], Inv) ?? "{}", Defs.Json);
                    if (f == null) continue;
                    string tn = Convert.ToString(r[0], Inv) ?? "";
                    if (!meta.TryGetValue(tn, out var list)) meta[tn] = list = [];
                    list.Add(f);
                }
                catch { /* damaged entry: the field is worked out from SQLite instead */ }
            }
            foreach (var r in Rows($"SELECT name, description, created, modified FROM {M(schema, "_dh_tables")}"))
                info[Convert.ToString(r[0], Inv) ?? ""] = (Convert.ToString(r[1], Inv) ?? "", Values.ParseDate(Convert.ToString(r[2], Inv) ?? "") ?? DateTime.Now, Values.ParseDate(Convert.ToString(r[3], Inv) ?? "") ?? DateTime.Now);
        }

        var link = Links.FirstOrDefault(l => string.Equals(l.Alias, schema, StringComparison.OrdinalIgnoreCase));
        foreach (var r in Rows($"SELECT name, sql FROM {M(schema, "sqlite_master")} WHERE type='table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND name NOT LIKE '\\_dh\\_%' ESCAPE '\\' AND name NOT LIKE '\\_\\_dh%' ESCAPE '\\' ORDER BY name COLLATE NOCASE"))
        {
            string name = Convert.ToString(r[0], Inv) ?? "";
            string ddl = Convert.ToString(r[1], Inv) ?? "";
            var t = new TableDef { Name = name, Schema = schema };
            if (info.TryGetValue(name, out var i)) { t.Description = i.Desc; t.Created = i.Created; t.Modified = i.Modified; }
            if (link != null && !link.IsBackEnd) t.LinkSource = $"DataHawk: {Path.GetFileName(link.Source)}";
            meta.TryGetValue(name, out var defs);
            foreach (var c in Rows($"PRAGMA {Sql.Q(schema)}.table_info({Sql.Q(name)})"))
            {
                string col = Convert.ToString(c[1], Inv) ?? "";
                string type = (Convert.ToString(c[2], Inv) ?? "").ToUpperInvariant();
                bool notNull = Convert.ToInt64(c[3] ?? 0L, Inv) != 0;
                long pk = Convert.ToInt64(c[5] ?? 0L, Inv);
                var f = defs?.FirstOrDefault(d => string.Equals(d.Name, col, StringComparison.OrdinalIgnoreCase)) ?? Infer(col, type, pk > 0, ddl);
                f.Name = col;
                f.PrimaryKey = pk > 0;
                if (notNull && !f.PrimaryKey) f.Required = true;
                t.Fields.Add(f);
            }
            try { t.RowCount = Convert.ToInt64(Scalar($"SELECT count(*) FROM {t.Q}") ?? 0L, Inv); } catch { }
            Tables.Add(t);
        }
    }

    /// <summary>Works out an Access-style type for a column DataHawk didn't make.</summary>
    private static FieldDef Infer(string name, string type, bool pk, string ddl)
    {
        var f = new FieldDef { Name = name };
        if (pk && type.Contains("INT") && (ddl.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase) || type == "INTEGER")) { f.Type = FieldType.AutoNumber; return f; }
        if (type.Contains("BOOL")) f.Type = FieldType.YesNo;
        else if (type.Contains("DATE") || type.Contains("TIME")) f.Type = FieldType.DateTime;
        else if (type.Contains("MONEY") || type.Contains("CURRENCY") || type.Contains("DECIMAL") || type == "NUMERIC") f.Type = FieldType.Currency;
        else if (type.Contains("INT")) { f.Type = FieldType.Number; f.Size = "Long Integer"; }
        else if (type.Contains("REAL") || type.Contains("FLOA") || type.Contains("DOUB")) { f.Type = FieldType.Number; f.Size = "Double"; }
        else if (type.Contains("CLOB") || type.Contains("TEXT") && !type.Contains("(") || type.Length == 0 || type.Contains("BLOB")) f.Type = FieldType.LongText;
        else
        {
            f.Type = FieldType.ShortText;
            int open = type.IndexOf('('), close = type.IndexOf(')');
            if (open > 0 && close > open && int.TryParse(type[(open + 1)..close], out int n)) f.Size = Math.Min(n, 255).ToString(Inv);
        }
        return f;
    }

    private void LoadRelationships(string schema)
    {
        if (HasMetadata(schema))
        {
            foreach (var r in Rows($"SELECT id, primary_table, primary_field, related_table, related_field, enforce, cascade_update, cascade_delete FROM {M(schema, "_dh_relationships")} ORDER BY id"))
            {
                Relationships.Add(new Relationship
                {
                    Id = Convert.ToInt64(r[0], Inv), PrimaryTable = Convert.ToString(r[1], Inv) ?? "", PrimaryField = Convert.ToString(r[2], Inv) ?? "",
                    RelatedTable = Convert.ToString(r[3], Inv) ?? "", RelatedField = Convert.ToString(r[4], Inv) ?? "",
                    EnforceIntegrity = Convert.ToInt64(r[5] ?? 0L, Inv) != 0, CascadeUpdate = Convert.ToInt64(r[6] ?? 0L, Inv) != 0, CascadeDelete = Convert.ToInt64(r[7] ?? 0L, Inv) != 0,
                });
            }
            return;
        }
        // No DataHawk system tables: relationships come from the file's foreign keys.
        foreach (var t in Tables.Where(t => t.Schema == schema))
        {
            foreach (var fk in Rows($"PRAGMA {Sql.Q(schema)}.foreign_key_list({Sql.Q(t.Name)})"))
            {
                string parent = Convert.ToString(fk[2], Inv) ?? "";
                string from = Convert.ToString(fk[3], Inv) ?? "";
                string? to = fk[4] as string;
                if (string.IsNullOrEmpty(to)) to = Table(parent)?.Key?.Name ?? "";
                Relationships.Add(new Relationship
                {
                    PrimaryTable = parent, PrimaryField = to, RelatedTable = t.Name, RelatedField = from, EnforceIntegrity = true,
                    CascadeUpdate = string.Equals(Convert.ToString(fk[5], Inv), "CASCADE", StringComparison.OrdinalIgnoreCase),
                    CascadeDelete = string.Equals(Convert.ToString(fk[6], Inv), "CASCADE", StringComparison.OrdinalIgnoreCase),
                });
            }
        }
    }

    public void RefreshCounts()
    {
        foreach (var t in Tables)
            try { t.RowCount = Convert.ToInt64(Scalar($"SELECT count(*) FROM {t.Q}") ?? 0L, Inv); } catch { }
    }

    public void RaiseChanged() => Changed?.Invoke();

    // ===== Saving metadata =====

    private void SaveTableMeta(TableDef t)
    {
        EnsureMetadata(t.Schema);
        Exec($"DELETE FROM {M(t.Schema, "_dh_fields")} WHERE table_name=@t", ("t", t.Name));
        int pos = 0;
        foreach (var f in t.Fields)
            Exec($"INSERT INTO {M(t.Schema, "_dh_fields")} (table_name, field_name, position, def) VALUES (@t, @f, @p, @d)",
                ("t", t.Name), ("f", f.Name), ("p", pos++), ("d", JsonSerializer.Serialize(f, Defs.Json)));
        Exec($"INSERT INTO {M(t.Schema, "_dh_tables")} (name, description, created, modified) VALUES (@n, @d, @c, @m) ON CONFLICT(name) DO UPDATE SET description=excluded.description, modified=excluded.modified",
            ("n", t.Name), ("d", t.Description), ("c", t.Created.ToString(Values.DateStore, Inv)), ("m", DateTime.Now.ToString(Values.DateStore, Inv)));
    }

    private string SchemaOf(string table) => Table(table)?.Schema ?? "main";

    private void SaveRelationshipMeta(Relationship r)
    {
        string schema = SchemaOf(r.RelatedTable);
        EnsureMetadata(schema);
        if (r.Id == 0)
        {
            Exec($"INSERT INTO {M(schema, "_dh_relationships")} (primary_table, primary_field, related_table, related_field, enforce, cascade_update, cascade_delete) VALUES (@a,@b,@c,@d,@e,@f,@g)",
                ("a", r.PrimaryTable), ("b", r.PrimaryField), ("c", r.RelatedTable), ("d", r.RelatedField), ("e", r.EnforceIntegrity), ("f", r.CascadeUpdate), ("g", r.CascadeDelete));
            r.Id = Convert.ToInt64(Scalar("SELECT last_insert_rowid()") ?? 0L, Inv);
        }
        else
        {
            Exec($"UPDATE {M(schema, "_dh_relationships")} SET primary_table=@a, primary_field=@b, related_table=@c, related_field=@d, enforce=@e, cascade_update=@f, cascade_delete=@g WHERE id=@id",
                ("a", r.PrimaryTable), ("b", r.PrimaryField), ("c", r.RelatedTable), ("d", r.RelatedField), ("e", r.EnforceIntegrity), ("f", r.CascadeUpdate), ("g", r.CascadeDelete), ("id", r.Id));
        }
    }

    // ===== Tables =====

    /// <summary>The CREATE TABLE statement for a design, with foreign keys for the relationships that enforce
    /// referential integrity on it.</summary>
    public string CreateSql(TableDef t, string name, IEnumerable<Relationship>? relationships = null)
    {
        var cols = new List<string>();
        var keys = t.Fields.Where(f => f.PrimaryKey).ToList();
        bool autoKey = keys.Count == 1 && keys[0].Type == FieldType.AutoNumber;
        foreach (var f in t.Fields)
        {
            string type = f.Type == FieldType.Lookup ? LookupSqlType(f) : f.SqlType;
            string col = $"{Sql.Q(f.Name)} {type}";
            if (f.Type == FieldType.AutoNumber && autoKey) col += " PRIMARY KEY AUTOINCREMENT";
            else
            {
                if (f.Required) col += " NOT NULL";
                if (Values.SqlDefault(f) is { } def) col += $" DEFAULT {def}";
                if (f.IsText) col += " COLLATE NOCASE";
            }
            cols.Add(col);
        }
        if (keys.Count > 0 && !autoKey) cols.Add($"PRIMARY KEY ({string.Join(", ", keys.Select(k => Sql.Q(k.Name)))})");
        foreach (var r in relationships ?? Relationships)
        {
            if (!r.EnforceIntegrity || !string.Equals(r.RelatedTable, t.Name, StringComparison.OrdinalIgnoreCase) && !string.Equals(r.RelatedTable, name, StringComparison.OrdinalIgnoreCase)) continue;
            var parent = Table(r.PrimaryTable);
            if (parent != null && parent.Schema != t.Schema) continue;  // SQLite keys can't cross databases
            if (t.Field(r.RelatedField) == null) continue;
            string parentName = string.Equals(r.PrimaryTable, t.Name, StringComparison.OrdinalIgnoreCase) ? name : r.PrimaryTable;
            cols.Add($"FOREIGN KEY ({Sql.Q(r.RelatedField)}) REFERENCES {Sql.Q(parentName)} ({Sql.Q(r.PrimaryField)})" +
                (r.CascadeUpdate ? " ON UPDATE CASCADE" : "") + (r.CascadeDelete ? " ON DELETE CASCADE" : ""));
        }
        return $"CREATE TABLE {Sql.Q(t.Schema, name)} (\n  {string.Join(",\n  ", cols)}\n)";
    }

    private string LookupSqlType(FieldDef f)
    {
        var target = LookupTarget(f);
        return target == null ? "INTEGER" : target.Type == FieldType.Lookup ? "INTEGER" : target.Type == FieldType.AutoNumber ? "INTEGER" : target.SqlType;
    }

    public FieldDef? LookupTarget(FieldDef f) => f.Type == FieldType.Lookup && Table(f.LookupTable) is { } lt ? lt.Field(f.LookupField) ?? lt.Key : null;

    public Type ClrType(FieldDef f) => Values.ClrType(f, LookupTarget(f));

    private void CreateIndexes(TableDef t, string name)
    {
        foreach (var f in t.Fields.Where(f => !f.PrimaryKey && (f.Indexed || f.Unique)))
            Exec($"CREATE {(f.Unique ? "UNIQUE " : "")}INDEX IF NOT EXISTS {Sql.Q(t.Schema, $"ix_{name}_{f.Name}")} ON {Sql.Q(name)} ({Sql.Q(f.Name)})");
    }

    /// <summary>Checks a design before it's written. Returns a problem to show, or null.</summary>
    public string? DesignProblem(TableDef t, string? originalName = null)
    {
        if (NameProblem(t.Name, "table name") is { } p) return p;
        if (NameInUse(t.Name, ObjectKind.Table, originalName)) return $"There's already a table or query called {t.Name}.";
        if (t.Fields.Count == 0) return "Add at least one field.";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in t.Fields)
        {
            if (NameProblem(f.Name, "field name") is { } fp) return $"{fp} ({(f.Name.Length > 0 ? f.Name : "a field without a name")})";
            if (!names.Add(f.Name)) return $"There are two fields called {f.Name}.";
            if (f.Type == FieldType.ShortText && f.Size.Length > 0 && (!int.TryParse(f.Size, out int n) || n < 1 || n > 255)) return $"{f.Name}: Field Size for Short Text is a number from 1 to 255.";
            if (f.Type == FieldType.Lookup)
            {
                if (Table(f.LookupTable) is not { } lt) return $"{f.Name}: choose the table the lookup comes from.";
                if (lt.Field(f.LookupField) == null && lt.Key == null) return $"{f.Name}: {lt.Name} has no field called {f.LookupField}.";
            }
        }
        var autos = t.Fields.Where(f => f.Type == FieldType.AutoNumber).ToList();
        if (autos.Count > 1) return "A table can have only one AutoNumber field.";
        if (autos.Count == 1 && !autos[0].PrimaryKey) return $"{autos[0].Name} is an AutoNumber field, so it has to be the primary key.";
        if (autos.Count == 1 && t.Fields.Count(f => f.PrimaryKey) > 1) return "An AutoNumber field can't share the primary key with other fields.";
        return null;
    }

    public TableDef CreateTable(TableDef t)
    {
        if (DesignProblem(t) is { } p) throw new DbUserException(p);
        EnsureMetadata(t.Schema);
        using (var tx = Begin())
        {
            Exec(CreateSql(t, t.Name));
            CreateIndexes(t, t.Name);
            t.Created = t.Modified = DateTime.Now;
            SaveTableMeta(t);
            tx.Commit();
        }
        Load();
        return Table(t.Name)!;
    }

    /// <summary>
    /// Writes a changed design: renames the table if needed, then rebuilds it with the new fields and copies the
    /// records across, converting values to new types. <paramref name="confirmLoss"/> is asked before values that
    /// don't fit the new design are deleted (return false to stop). Returns false when stopped.
    /// </summary>
    public bool ApplyDesign(TableDef before, TableDef after, Func<string, bool>? confirmLoss = null)
    {
        if (DesignProblem(after, before.Name) is { } problem) throw new DbUserException(problem);
        after.Schema = before.Schema;
        string schema = before.Schema;
        Macros.DropDataMacros(this);
        try { return ApplyDesignCore(before, after, confirmLoss, schema); }
        finally { Macros.InstallDataMacros(this); }
    }

    private bool ApplyDesignCore(TableDef before, TableDef after, Func<string, bool>? confirmLoss, string schema)
    {

        // Rename first (SQLite updates other tables' foreign keys to follow).
        if (!string.Equals(before.Name, after.Name, StringComparison.Ordinal))
        {
            if (string.Equals(before.Name, after.Name, StringComparison.OrdinalIgnoreCase))
            {
                // Only the capitals changed: SQLite needs a stop in between.
                Exec($"ALTER TABLE {Sql.Q(schema, before.Name)} RENAME TO {Sql.Q("__dh_case")}");
                Exec($"ALTER TABLE {Sql.Q(schema, "__dh_case")} RENAME TO {Sql.Q(after.Name)}");
            }
            else
                Exec($"ALTER TABLE {Sql.Q(schema, before.Name)} RENAME TO {Sql.Q(after.Name)}");
            RenameInMetadata(schema, before.Name, after.Name);
        }
        string name = after.Name;

        // Read the records with the old design.
        var rows = new List<(long RowId, Dictionary<string, object?> Values)>();
        using (var cmd = Command($"SELECT rowid, * FROM {Sql.Q(schema, name)}"))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < r.FieldCount; i++) values[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
                rows.Add((r.GetInt64(0), values));
            }
        }

        // Work out the new values.
        int lost = 0, truncated = 0;
        var lostFields = new HashSet<string>();
        var newRows = new List<(long RowId, object?[] Values)>();
        var types = after.Fields.Select(ClrType).ToList();
        foreach (var (rowId, values) in rows)
        {
            var nv = new object?[after.Fields.Count];
            for (int i = 0; i < after.Fields.Count; i++)
            {
                var f = after.Fields[i];
                string source = f.OriginalName ?? f.Name;
                if (!values.TryGetValue(source, out var raw) || raw == null)
                {
                    nv[i] = null;
                    continue;
                }
                var v = Values.FromDb(types[i], raw);
                if (v == null) { lost++; lostFields.Add(f.Name); }
                else if (v is string s && f.MaxLength is int max && s.Length > max) { v = s[..max]; truncated++; lostFields.Add(f.Name); }
                nv[i] = v;
            }
            newRows.Add((rowId, nv));
        }

        // Required fields and keys have to work with the records there are.
        for (int i = 0; i < after.Fields.Count; i++)
        {
            var f = after.Fields[i];
            if (f.Type == FieldType.AutoNumber) continue;
            int empty = newRows.Count(r => r.Values[i] == null || r.Values[i] is string s && s.Length == 0 && f.PrimaryKey);
            if ((f.Required || f.PrimaryKey) && empty > 0)
                throw new DbUserException($"{f.Name} is {(f.PrimaryKey ? "part of the primary key" : "required")}, but {empty} record{(empty == 1 ? " has" : "s have")} no value in it. Fill {(empty == 1 ? "it" : "them")} in first.");
        }
        var keyIdx = after.Fields.Select((f, i) => (f, i)).Where(x => x.f.PrimaryKey).Select(x => x.i).ToList();
        if (keyIdx.Count > 0 && after.Fields[keyIdx[0]].Type != FieldType.AutoNumber)
        {
            var seen = new HashSet<string>();
            foreach (var r in newRows)
                if (!seen.Add(string.Join("\u0001", keyIdx.Select(i => Convert.ToString(r.Values[i], Inv)))))
                    throw new DbUserException($"The primary key has to be different for every record, but some records have the same {string.Join(" and ", keyIdx.Select(i => after.Fields[i].Name))}.");
        }
        foreach (var (f, i) in after.Fields.Select((f, i) => (f, i)).Where(x => x.f.Unique && !x.f.PrimaryKey))
        {
            var vals = newRows.Select(r => r.Values[i]).Where(v => v != null).Select(v => Convert.ToString(v, Inv)!.ToLowerInvariant()).ToList();
            if (vals.Count != vals.Distinct().Count()) throw new DbUserException($"{f.Name} is set to No Duplicates, but some records have the same value in it.");
        }
        if ((lost > 0 || truncated > 0) && confirmLoss != null)
        {
            string msg = (lost > 0 ? $"{lost} value{(lost == 1 ? "" : "s")} can't be converted to the new data type{(lost == 1 ? "" : "s")} and will be deleted" : "") +
                (lost > 0 && truncated > 0 ? ", and " : "") + (truncated > 0 ? $"{truncated} piece{(truncated == 1 ? "" : "s")} of text will be cut to the new Field Size" : "") +
                $" ({string.Join(", ", lostFields)}). Continue?";
            if (!confirmLoss(msg)) return false;
        }

        bool aliasKey = keyIdx.Count == 1 && after.Fields[keyIdx[0]].Type == FieldType.AutoNumber;
        Exec("PRAGMA foreign_keys = OFF");
        try
        {
            using var tx = Begin();
            string temp = "__dh_rebuild";
            Exec($"DROP TABLE IF EXISTS {Sql.Q(schema, temp)}");
            var withName = after.Clone();
            Exec(CreateSql(withName, temp));
            string cols = string.Join(", ", after.Fields.Select(f => Sql.Q(f.Name)));
            string ps = string.Join(", ", after.Fields.Select((_, i) => "@v" + i));
            string insert = aliasKey
                ? $"INSERT INTO {Sql.Q(schema, temp)} ({cols}) VALUES ({ps})"
                : $"INSERT INTO {Sql.Q(schema, temp)} (rowid, {cols}) VALUES (@rid, {ps})";
            using (var cmd = Command(insert))
            {
                for (int i = 0; i < after.Fields.Count; i++) cmd.Parameters.Add(new SqliteParameter("@v" + i, DBNull.Value));
                if (!aliasKey) cmd.Parameters.Add(new SqliteParameter("@rid", 0L));
                foreach (var (rowId, values) in newRows)
                {
                    for (int i = 0; i < values.Length; i++)
                    {
                        object? v = values[i];
                        if (v == null && after.Fields[i].Type == FieldType.YesNo) v = false;
                        cmd.Parameters["@v" + i].Value = Values.ToDb(v);
                    }
                    if (!aliasKey) cmd.Parameters["@rid"].Value = rowId;
                    else if (values[keyIdx[0]] == null) cmd.Parameters["@v" + keyIdx[0]].Value = rowId;
                    cmd.ExecuteNonQuery();
                }
            }
            Exec($"DROP TABLE {Sql.Q(schema, name)}");
            Exec($"ALTER TABLE {Sql.Q(schema, temp)} RENAME TO {Sql.Q(name)}");
            CreateIndexes(after, name);

            var bad = Rows($"PRAGMA {Sql.Q(schema)}.foreign_key_check({Sql.Q(name)})");
            if (bad.Count > 0)
            {
                tx.Rollback();
                throw new DbUserException($"{bad.Count} record{(bad.Count == 1 ? "" : "s")} in {name} would no longer match the related table ({Convert.ToString(bad[0][2], Inv)}).");
            }

            // Field renames and removals in the system tables.
            foreach (var f in after.Fields.Where(f => f.OriginalName != null && !string.Equals(f.OriginalName, f.Name, StringComparison.OrdinalIgnoreCase)))
                RenameFieldInMetadata(schema, name, f.OriginalName!, f.Name);
            after.Modified = DateTime.Now;
            SaveTableMeta(after);
            tx.Commit();
        }
        finally
        {
            Exec("PRAGMA foreign_keys = ON");
        }
        Load();
        Macros.InstallDataMacros(this);
        return true;
    }

    /// <summary>Rebuilds a table with its current design (after its relationships changed, so the keys follow).</summary>
    public void RebuildTable(string table)
    {
        var t = Table(table);
        if (t == null || t.IsLinked && t.Schema == "main") return;
        var copy = t.Clone();
        foreach (var f in copy.Fields) f.OriginalName = f.Name;
        ApplyDesign(t, copy);
    }

    public void DeleteTable(string table)
    {
        var t = Table(table) ?? throw new DbUserException($"There's no table called {table}.");
        var related = Relationships.Where(r => r.Involves(t.Name)).ToList();
        foreach (var r in related) DeleteRelationshipMeta(r);
        Exec("PRAGMA foreign_keys = OFF");
        try
        {
            Exec($"DROP TABLE {t.Q}");
            if (HasMetadata(t.Schema))
            {
                Exec($"DELETE FROM {M(t.Schema, "_dh_fields")} WHERE table_name=@t", ("t", t.Name));
                Exec($"DELETE FROM {M(t.Schema, "_dh_tables")} WHERE name=@t", ("t", t.Name));
                Exec($"DELETE FROM {M(t.Schema, "_dh_attachments")} WHERE table_name=@t", ("t", t.Name));
            }
            Links.RemoveAll(l => l.Kind != "DataHawk" && string.Equals(l.LocalName, t.Name, StringComparison.OrdinalIgnoreCase));
            SaveLinks();
        }
        finally { Exec("PRAGMA foreign_keys = ON"); }
        Load();
        // Tables that pointed at it lose those foreign keys.
        foreach (var other in related.Where(r => !string.Equals(r.RelatedTable, t.Name, StringComparison.OrdinalIgnoreCase)).Select(r => r.RelatedTable).Distinct(StringComparer.OrdinalIgnoreCase))
            RebuildTable(other);
    }

    public void RenameTable(string oldName, string newName)
    {
        var t = Table(oldName) ?? throw new DbUserException($"There's no table called {oldName}.");
        var after = t.Clone();
        after.Name = newName;
        foreach (var f in after.Fields) f.OriginalName = f.Name;
        ApplyDesign(t, after);
    }

    public void SetTableDescription(string table, string description)
    {
        var t = Table(table);
        if (t == null) return;
        t.Description = description;
        SaveTableMeta(t);
        Changed?.Invoke();
    }

    /// <summary>Saves datasheet column widths (and other display-only field properties) without rebuilding.</summary>
    public void SaveFieldDisplay(TableDef t)
    {
        SaveTableMeta(t);
    }

    private void RenameInMetadata(string schema, string oldName, string newName)
    {
        if (!HasMetadata(schema)) return;
        Exec($"UPDATE {M(schema, "_dh_fields")} SET table_name=@n WHERE table_name=@o", ("n", newName), ("o", oldName));
        Exec($"UPDATE {M(schema, "_dh_tables")} SET name=@n WHERE name=@o", ("n", newName), ("o", oldName));
        Exec($"UPDATE {M(schema, "_dh_attachments")} SET table_name=@n WHERE table_name=@o", ("n", newName), ("o", oldName));
        Exec($"UPDATE {M(schema, "_dh_relationships")} SET primary_table=@n WHERE primary_table=@o", ("n", newName), ("o", oldName));
        Exec($"UPDATE {M(schema, "_dh_relationships")} SET related_table=@n WHERE related_table=@o", ("n", newName), ("o", oldName));
        foreach (var r in Relationships)
        {
            if (string.Equals(r.PrimaryTable, oldName, StringComparison.OrdinalIgnoreCase)) r.PrimaryTable = newName;
            if (string.Equals(r.RelatedTable, oldName, StringComparison.OrdinalIgnoreCase)) r.RelatedTable = newName;
        }
        if (Table(oldName) is { } t) t.Name = newName;
        RenameInObjects(oldName, newName);
        // Lookup fields that pointed at it.
        foreach (var other in Tables.Where(x => x.Schema == schema))
        {
            bool changed = false;
            foreach (var f in other.Fields.Where(f => f.Type == FieldType.Lookup && string.Equals(f.LookupTable, oldName, StringComparison.OrdinalIgnoreCase)))
            {
                f.LookupFrom = newName + "." + f.LookupField;
                changed = true;
            }
            if (changed) SaveTableMeta(other);
        }
    }

    private void RenameFieldInMetadata(string schema, string table, string oldField, string newField)
    {
        if (!HasMetadata(schema)) return;
        Exec($"UPDATE {M(schema, "_dh_attachments")} SET field_name=@n WHERE table_name=@t AND field_name=@o", ("n", newField), ("t", table), ("o", oldField));
        Exec($"UPDATE {M(schema, "_dh_relationships")} SET primary_field=@n WHERE primary_table=@t AND primary_field=@o", ("n", newField), ("t", table), ("o", oldField));
        Exec($"UPDATE {M(schema, "_dh_relationships")} SET related_field=@n WHERE related_table=@t AND related_field=@o", ("n", newField), ("t", table), ("o", oldField));
    }

    /// <summary>Name AutoCorrect: queries, forms and reports that use a renamed table or query follow it.</summary>
    public void RenameInObjects(string oldName, string newName)
    {
        if (!HasMetadata()) return;
        foreach (var o in Objects.ToList())
        {
            string d = o.Definition;
            string q = JsonSerializer.Serialize(oldName), nq = JsonSerializer.Serialize(newName);
            foreach (var key in new[] { "Name", "RecordSource", "Table", "Left", "Right", "SubformSource", "Target", "DataTable" })
                d = d.Replace($"\"{key}\":{q}", $"\"{key}\":{nq}");
            d = d.Replace(Sql.Q(oldName), Sql.Q(newName));
            if (d != o.Definition)
            {
                o.Definition = d;
                Exec("UPDATE _dh_objects SET definition=@d WHERE kind=@k AND name=@n", ("d", d), ("k", o.Kind.ToString()), ("n", o.Name));
            }
        }
    }

    // ===== Relationships =====

    /// <summary>Checks a relationship. Returns a problem to show, or null.</summary>
    public string? RelationshipProblem(Relationship r, Relationship? except = null)
    {
        var p = Table(r.PrimaryTable);
        var q = Table(r.RelatedTable);
        if (p == null || q == null) return "Choose both tables.";
        var pf = p.Field(r.PrimaryField);
        var qf = q.Field(r.RelatedField);
        if (pf == null || qf == null) return "Choose the field to join on in each table.";
        if (Relationships.Any(x => x != except && x.Id != except?.Id && string.Equals(x.PrimaryTable, r.PrimaryTable, StringComparison.OrdinalIgnoreCase) && string.Equals(x.RelatedTable, r.RelatedTable, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.PrimaryField, r.PrimaryField, StringComparison.OrdinalIgnoreCase) && string.Equals(x.RelatedField, r.RelatedField, StringComparison.OrdinalIgnoreCase)))
            return "Those tables are already joined on those fields.";
        if (r.EnforceIntegrity)
        {
            if (p.Schema != q.Schema) return "Referential integrity can't be enforced between tables in different database files.";
            if (!(pf.PrimaryKey && p.Keys.Count == 1) && !pf.Unique)
                return $"To enforce referential integrity, {r.PrimaryField} has to be the primary key of {r.PrimaryTable} (or have No Duplicates).";
            bool numeric(FieldDef f) => f.IsNumeric || f.Type is FieldType.Lookup;
            if (numeric(pf) != numeric(qf) && !(pf.IsText && qf.IsText) && !(qf.Type == FieldType.Lookup))
                return $"{r.PrimaryTable}.{r.PrimaryField} and {r.RelatedTable}.{r.RelatedField} have different data types.";
            long orphans = Convert.ToInt64(Scalar($"SELECT count(*) FROM {q.Q} c WHERE c.{Sql.Q(r.RelatedField)} IS NOT NULL AND NOT EXISTS (SELECT 1 FROM {p.Q} p WHERE p.{Sql.Q(r.PrimaryField)} = c.{Sql.Q(r.RelatedField)})") ?? 0L, Inv);
            if (orphans > 0)
                return $"{orphans} record{(orphans == 1 ? "" : "s")} in {r.RelatedTable} {(orphans == 1 ? "has a" : "have")} {r.RelatedField} that isn't in {r.PrimaryTable}, so referential integrity can't be enforced yet. Fix or delete {(orphans == 1 ? "it" : "them")} first, or turn off Enforce Referential Integrity.";
        }
        return null;
    }

    public void AddRelationship(Relationship r)
    {
        if (RelationshipProblem(r) is { } p) throw new DbUserException(p);
        EnsureMetadata();
        SaveRelationshipMeta(r);
        Relationships.Add(r);
        if (r.EnforceIntegrity) RebuildTable(r.RelatedTable);
        else Load();
    }

    public void UpdateRelationship(Relationship r)
    {
        var existing = Relationships.FirstOrDefault(x => x.Id == r.Id) ?? throw new DbUserException("That relationship isn't there anymore.");
        if (RelationshipProblem(r, existing) is { } p) throw new DbUserException(p);
        SaveRelationshipMeta(r);
        int i = Relationships.IndexOf(existing);
        Relationships[i] = r;
        RebuildTable(r.RelatedTable);
        if (!string.Equals(existing.RelatedTable, r.RelatedTable, StringComparison.OrdinalIgnoreCase)) RebuildTable(existing.RelatedTable);
    }

    public void DeleteRelationship(Relationship r)
    {
        DeleteRelationshipMeta(r);
        Relationships.RemoveAll(x => x.Id == r.Id && x.Id != 0 || x == r);
        if (r.EnforceIntegrity && Table(r.RelatedTable) != null) RebuildTable(r.RelatedTable);
        else Load();
    }

    private void DeleteRelationshipMeta(Relationship r)
    {
        string schema = SchemaOf(r.RelatedTable);
        if (r.Id != 0 && HasMetadata(schema)) Exec($"DELETE FROM {M(schema, "_dh_relationships")} WHERE id=@id", ("id", r.Id));
    }

    // ===== Saved objects =====

    public DbObject SaveObject(ObjectKind kind, string name, string definition, string? description = null, string? originalName = null)
    {
        if (NameProblem(name, Glyphs.Singular(kind) + " name") is { } p) throw new DbUserException(p);
        if (originalName == null || !string.Equals(originalName, name, StringComparison.OrdinalIgnoreCase))
            if (NameInUse(name, kind)) throw new DbUserException(kind == ObjectKind.Query ? $"There's already a table or query called {name}." : $"There's already a {Glyphs.Singular(kind)} called {name}.");
        EnsureMetadata();
        var existing = originalName != null ? Object(kind, originalName) : Object(kind, name);
        var now = DateTime.Now;
        if (existing != null)
        {
            Exec("UPDATE _dh_objects SET name=@n, definition=@d, description=@desc, modified=@m WHERE kind=@k AND name=@o",
                ("n", name), ("d", definition), ("desc", description ?? existing.Description), ("m", now.ToString(Values.DateStore, Inv)), ("k", kind.ToString()), ("o", existing.Name));
            string old = existing.Name;
            existing.Name = name;
            existing.Definition = definition;
            if (description != null) existing.Description = description;
            existing.Modified = now;
            if (!string.Equals(old, name, StringComparison.Ordinal) && kind == ObjectKind.Query) RenameInObjects(old, name);
            Changed?.Invoke();
            if (kind == ObjectKind.Macro) Macros.InstallDataMacros(this);
            return existing;
        }
        var o = new DbObject { Kind = kind, Name = name, Definition = definition, Description = description ?? "", Created = now, Modified = now };
        Exec("INSERT INTO _dh_objects (kind, name, description, definition, created, modified) VALUES (@k, @n, @desc, @d, @c, @m)",
            ("k", kind.ToString()), ("n", name), ("desc", o.Description), ("d", definition), ("c", now.ToString(Values.DateStore, Inv)), ("m", now.ToString(Values.DateStore, Inv)));
        Objects.Add(o);
        Changed?.Invoke();
        if (kind == ObjectKind.Macro) Macros.InstallDataMacros(this);
        return o;
    }

    public void DeleteObject(ObjectKind kind, string name)
    {
        if (kind == ObjectKind.Table) { DeleteTable(name); return; }
        if (!HasMetadata()) return;
        Exec("DELETE FROM _dh_objects WHERE kind=@k AND name=@n", ("k", kind.ToString()), ("n", name));
        Objects.RemoveAll(o => o.Kind == kind && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
        Changed?.Invoke();
        if (kind == ObjectKind.Macro) Macros.InstallDataMacros(this);
    }

    public void RenameObject(ObjectKind kind, string oldName, string newName)
    {
        if (kind == ObjectKind.Table) { RenameTable(oldName, newName); return; }
        var o = Object(kind, oldName) ?? throw new DbUserException($"There's no {Glyphs.Singular(kind)} called {oldName}.");
        SaveObject(kind, newName, o.Definition, o.Description, oldName);
    }

    public void SetObjectDescription(ObjectKind kind, string name, string description)
    {
        if (kind == ObjectKind.Table) { SetTableDescription(name, description); return; }
        if (Object(kind, name) is { } o) SaveObject(kind, name, o.Definition, description, name);
    }

    /// <summary>Copies a table (design and, optionally, records) or a saved object under a new name.</summary>
    public void Duplicate(ObjectKind kind, string name, string newName, bool withData = true)
    {
        if (kind != ObjectKind.Table)
        {
            var o = Object(kind, name) ?? throw new DbUserException($"There's no {Glyphs.Singular(kind)} called {name}.");
            SaveObject(kind, newName, o.Definition, o.Description);
            return;
        }
        var t = Table(name) ?? throw new DbUserException($"There's no table called {name}.");
        var copy = t.Clone();
        copy.Name = newName;
        copy.Schema = "main";
        copy.LinkSource = "";
        CreateTable(copy);
        if (withData)
        {
            string cols = string.Join(", ", t.Fields.Select(f => Sql.Q(f.Name)));
            Exec($"INSERT INTO {Sql.Q(newName)} ({cols}) SELECT {cols} FROM {t.Q}");
        }
        Load();
    }

    // ===== Links =====

    public void SaveLinks()
    {
        SetInfoJson("links", Links);
    }

    /// <summary>Links a table in another DataHawk (or SQLite) database. It stays live: changes show both ways.</summary>
    public void LinkDatabase(string path, string? password = null)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase)) throw new DbUserException("That's this database.");
        var existing = Links.FirstOrDefault(l => l.Kind == "DataHawk" && string.Equals(l.Source, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) throw new DbUserException($"{Path.GetFileName(path)} is already linked.");
        if (password != null) LinkPasswords[path] = password;
        string alias = "link" + (Links.Count(l => l.Kind == "DataHawk") + 1);
        while (Links.Any(l => l.Alias == alias)) alias += "x";
        try { Exec($"ATTACH DATABASE @p AS {Sql.Q(alias)} KEY @k", ("p", path), ("k", password ?? "")); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26) { throw new WrongPasswordException("That database has a password."); }
        try { Scalar($"SELECT count(*) FROM {Sql.Q(alias)}.sqlite_master"); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            try { Exec($"DETACH DATABASE {Sql.Q(alias)}"); } catch { }
            throw new WrongPasswordException("That database has a password.");
        }
        var clash = Rows($"SELECT name FROM {Sql.Q(alias)}.sqlite_master WHERE type='table' AND name NOT LIKE '\\_dh\\_%' ESCAPE '\\' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\'")
            .Select(r => Convert.ToString(r[0], Inv) ?? "").Where(n => Table(n) != null).ToList();
        if (clash.Count > 0)
        {
            try { Exec($"DETACH DATABASE {Sql.Q(alias)}"); } catch { }
            throw new DbUserException($"This database already has {(clash.Count == 1 ? "a table" : "tables")} called {string.Join(", ", clash)}. Rename {(clash.Count == 1 ? "it" : "them")} first.");
        }
        Links.Add(new TableLink { Kind = "DataHawk", Source = path, Alias = alias, LastRefreshed = DateTime.Now });
        SaveLinks();
        Load();
    }

    public void RemoveLink(TableLink link)
    {
        Links.Remove(link);
        if (link.Kind == "DataHawk")
        {
            try { Exec($"DETACH DATABASE {Sql.Q(link.Alias)}"); } catch { }
        }
        SaveLinks();
        Load();
    }

    public void Relink(TableLink link, string newPath)
    {
        if (link.Kind == "DataHawk")
        {
            try { Exec($"DETACH DATABASE {Sql.Q(link.Alias)}"); } catch { }
            link.Source = newPath;
            SaveLinks();
            Load();
            if (!IsAttached(link.Alias)) throw new DbUserException($"Couldn't open {Path.GetFileName(newPath)}.");
        }
        else
        {
            link.Source = newPath;
            SaveLinks();
        }
    }

    public bool LinkIsMissing(TableLink link) => link.Kind == "DataHawk" ? !IsAttached(link.Alias) : link.Kind != "ODBC" && !File.Exists(link.Source);

    // ===== Whole-file operations =====

    /// <summary>Writes a copy of the database to another file, encrypted with <paramref name="password"/> (or not, when empty).</summary>
    public void ExportTo(string path, string? password)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path)) File.Delete(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try { Exec($"ATTACH DATABASE {Sql.Str(path)} AS __dh_export KEY {Sql.Str(password ?? "")}"); }
        catch (SqliteException ex) { throw new DbUserException($"Couldn't create {Path.GetFileName(path)}{(string.IsNullOrEmpty(password) ? "" : " (encrypted)")}: {ex.Message}"); }
        try { Scalar("SELECT sqlcipher_export('__dh_export')"); }
        finally { Exec("DETACH DATABASE __dh_export"); }
    }

    /// <summary>Adds, changes or removes the password (empty removes it). The file is rewritten.</summary>
    public void SetPassword(string? newPassword)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"DataHawk-{Guid.NewGuid():N}.dhdb");
        ExportTo(temp, newPassword);
        string path = FilePath;
        Connection.Dispose();
        File.Copy(temp, path, overwrite: true);
        try { File.Delete(temp); } catch (IOException) { }
        Reconnect(newPassword ?? "");
    }

    /// <summary>Compact &amp; repair: checks the file, rebuilds indexes and gives back unused space. Returns (before, after) sizes and problems found.</summary>
    public (long Before, long After, List<string> Problems) CompactAndRepair()
    {
        long before = new FileInfo(FilePath).Length;
        var problems = Rows("PRAGMA integrity_check").Select(r => Convert.ToString(r[0], Inv) ?? "").Where(s => s != "ok").ToList();
        Exec("REINDEX");
        Exec("VACUUM");
        try { Exec("PRAGMA optimize"); } catch { }
        long after = new FileInfo(FilePath).Length;
        Load();
        return (before, after, problems);
    }

    /// <summary>A copy of the database next to it (or where asked), with the date in its name.</summary>
    public string Backup(string? path = null)
    {
        path ??= Path.Combine(Path.GetDirectoryName(FilePath)!, $"{Title}_{DateTime.Now:yyyy-MM-dd_HHmm}{Path.GetExtension(FilePath)}");
        ExportTo(path, Password);
        return path;
    }

    public long FileSize => File.Exists(FilePath) ? new FileInfo(FilePath).Length : 0;
}
