using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DataHawk.Models;
using Values = DataHawk.Models.Values;

namespace DataHawk.Services;

public sealed class ImportResult
{
    public string Table { get; set; } = "";
    public int Rows { get; set; }
    public List<string> Errors { get; } = [];
    public bool Created { get; set; }
    public string Summary => $"{Rows:#,##0} record{(Rows == 1 ? "" : "s")} {(Created ? "imported into a new table," : "added to")} {Table}" + (Errors.Count > 0 ? $". {Errors.Count} value{(Errors.Count == 1 ? "" : "s")} didn't fit and {(Errors.Count == 1 ? "was" : "were")} left empty." : ".");
}

/// <summary>Rows read from a file: column names and text values.</summary>
public sealed class RawTable
{
    public List<string> Columns { get; } = [];
    public List<object?[]> Rows { get; } = [];
}

/// <summary>
/// Getting data in and out: CSV/text, Excel (.xlsx), JSON, XML, HTML, other DataHawk or SQLite databases, Microsoft Access
/// (.accdb/.mdb, through the Access Database Engine) and ODBC sources (SQL Server, MySQL, PostgreSQL…). Also linked
/// copies that refresh from their source, saved imports and exports, and mail merge.
/// </summary>
public static class ImportExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string ImportFilter = "Data files|*.csv;*.txt;*.tsv;*.xlsx;*.json;*.xml;*.dhdb;*.db;*.sqlite;*.accdb;*.mdb|CSV and text (*.csv;*.txt;*.tsv)|*.csv;*.txt;*.tsv|Excel workbooks (*.xlsx)|*.xlsx|JSON (*.json)|*.json|XML (*.xml)|*.xml|DataHawk and SQLite databases (*.dhdb;*.db;*.sqlite)|*.dhdb;*.db;*.sqlite|Access databases (*.accdb;*.mdb)|*.accdb;*.mdb";
    public const string ExportFilter = "Excel workbook (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|Text, tab separated (*.txt)|*.txt|JSON (*.json)|*.json|XML (*.xml)|*.xml|Web page (*.html)|*.html|DataHawk database (*.dhdb)|*.dhdb";

    public static string FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".csv" or ".txt" or ".tsv" => "CSV",
        ".xlsx" or ".xlsm" => "Excel",
        ".json" => "JSON",
        ".xml" => "XML",
        ".html" or ".htm" => "HTML",
        ".dhdb" or ".db" or ".sqlite" or ".sqlite3" or ".db3" => "DataHawk",
        ".accdb" or ".mdb" => "Access",
        _ => "CSV",
    };

    // ===== Reading files =====

    public static char GuessDelimiter(string path)
    {
        if (Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase)) return '\t';
        string first = File.ReadLines(path).FirstOrDefault() ?? "";
        var counts = new[] { ',', '\t', ';', '|' }.Select(c => (c, n: first.Count(x => x == c))).OrderByDescending(x => x.n).First();
        return counts.n > 0 ? counts.c : ',';
    }

    public static RawTable ReadCsv(string path, char? delimiter = null, bool header = true, int limit = int.MaxValue)
    {
        char d = delimiter ?? GuessDelimiter(path);
        var t = new RawTable();
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        bool first = true;
        foreach (var fields in CsvRecords(reader, d))
        {
            if (first)
            {
                first = false;
                if (header) { t.Columns.AddRange(UniqueNames(fields)); continue; }
                for (int i = 0; i < fields.Count; i++) t.Columns.Add("Field" + (i + 1));
            }
            while (t.Columns.Count < fields.Count) t.Columns.Add("Field" + (t.Columns.Count + 1));
            if (fields.Count == 1 && fields[0].Length == 0) continue;
            t.Rows.Add(fields.Select(f => (object?)f).ToArray());
            if (t.Rows.Count >= limit) break;
        }
        return t;
    }

    private static IEnumerable<List<string>> CsvRecords(TextReader r, char d)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        int ch;
        while ((ch = r.Read()) >= 0)
        {
            char c = (char)ch;
            any = true;
            if (quoted)
            {
                if (c == '"')
                {
                    if (r.Peek() == '"') { sb.Append('"'); r.Read(); }
                    else quoted = false;
                }
                else sb.Append(c);
                continue;
            }
            if (c == '"' && sb.Length == 0) { quoted = true; continue; }
            if (c == d) { fields.Add(sb.ToString()); sb.Clear(); continue; }
            if (c == '\r') continue;
            if (c == '\n')
            {
                fields.Add(sb.ToString());
                sb.Clear();
                yield return fields;
                fields = [];
                any = false;
                continue;
            }
            sb.Append(c);
        }
        if (any || sb.Length > 0 || fields.Count > 0)
        {
            fields.Add(sb.ToString());
            yield return fields;
        }
    }

    public static List<string> UniqueNames(IEnumerable<string> names)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        int i = 0;
        foreach (var raw in names)
        {
            i++;
            string n = CleanName(raw);
            if (n.Length == 0) n = "Field" + i;
            string u = n;
            for (int k = 1; !used.Add(u); k++) u = n + k;
            list.Add(u);
        }
        return list;
    }

    /// <summary>A column heading made into a field name DataHawk accepts.</summary>
    public static string CleanName(string raw)
    {
        var sb = new StringBuilder();
        foreach (char c in raw.Trim()) if (c is not ('.' or '!' or '`' or '[' or ']' or '\n' or '\r' or '\t')) sb.Append(c);
        string n = sb.ToString().Trim();
        if (n.StartsWith("_dh", StringComparison.OrdinalIgnoreCase) || n.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) n = "x" + n;
        return n.Length > 64 ? n[..64] : n;
    }

    public static List<string> ExcelSheets(string path)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        return doc.WorkbookPart?.Workbook.Sheets?.Elements<Sheet>().Select(s => s.Name?.Value ?? "").Where(n => n.Length > 0).ToList() ?? [];
    }

    public static RawTable ReadExcel(string path, string? sheetName = null, bool header = true, int limit = int.MaxValue)
    {
        var t = new RawTable();
        using var doc = SpreadsheetDocument.Open(path, false);
        var wb = doc.WorkbookPart ?? throw new DbUserException("That workbook has no sheets.");
        var sheet = wb.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault(s => sheetName == null || string.Equals(s.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase))
            ?? throw new DbUserException($"There's no sheet called {sheetName}.");
        var part = (WorksheetPart)wb.GetPartById(sheet.Id!.Value!);
        var strings = wb.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(s => s.InnerText).ToList() ?? [];
        var dateStyles = DateStyleIndexes(wb);
        bool first = true;
        foreach (var row in part.Worksheet.Descendants<Row>())
        {
            var cells = new List<object?>();
            foreach (var cell in row.Elements<Cell>())
            {
                int col = ColumnIndex(cell.CellReference?.Value ?? "");
                while (cells.Count < col) cells.Add(null);
                cells.Add(CellValue(cell, strings, dateStyles));
            }
            if (first)
            {
                first = false;
                if (header) { t.Columns.AddRange(UniqueNames(cells.Select(c => Convert.ToString(c, CultureInfo.CurrentCulture) ?? ""))); continue; }
            }
            if (cells.All(c => c == null || c is string s && s.Length == 0)) continue;
            while (t.Columns.Count < cells.Count) t.Columns.Add("Field" + (t.Columns.Count + 1));
            t.Rows.Add(cells.ToArray());
            if (t.Rows.Count >= limit) break;
        }
        return t;
    }

    private static int ColumnIndex(string reference)
    {
        int n = 0;
        foreach (char c in reference)
        {
            if (!char.IsLetter(c)) break;
            n = n * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        }
        return Math.Max(0, n - 1);
    }

    private static HashSet<uint> DateStyleIndexes(WorkbookPart wb)
    {
        var set = new HashSet<uint>();
        var styles = wb.WorkbookStylesPart?.Stylesheet;
        if (styles?.CellFormats == null) return set;
        var custom = styles.NumberingFormats?.Elements<NumberingFormat>().ToDictionary(n => n.NumberFormatId?.Value ?? 0, n => n.FormatCode?.Value ?? "") ?? [];
        uint i = 0;
        foreach (var cf in styles.CellFormats.Elements<CellFormat>())
        {
            uint id = cf.NumberFormatId?.Value ?? 0;
            bool date = id is >= 14 and <= 22 or >= 45 and <= 47 || custom.TryGetValue(id, out var code) && IsDateCode(code);
            if (date) set.Add(i);
            i++;
        }
        return set;
    }

    private static bool IsDateCode(string code)
    {
        string c = code.ToLowerInvariant();
        int bracket = c.IndexOf('[');
        if (bracket >= 0) c = c[..bracket];
        return (c.Contains('y') || c.Contains('d') || c.Contains("mm") && c.Contains("h")) && !c.Contains('0') && !c.Contains('#');
    }

    private static object? CellValue(Cell cell, List<string> strings, HashSet<uint> dateStyles)
    {
        string? raw = cell.CellValue?.Text;
        string type = cell.DataType?.InnerText ?? "";
        if (type == "inlineStr") return cell.InlineString?.InnerText;
        if (raw == null) return null;
        if (type == "s") return int.TryParse(raw, out int si) && si < strings.Count ? strings[si] : raw;
        if (type == "b") return raw == "1";
        if (type is "str" or "e") return raw;
        if (double.TryParse(raw, NumberStyles.Any, Inv, out var d))
        {
            if (cell.StyleIndex?.Value is uint s && dateStyles.Contains(s)) return DateTime.FromOADate(d);
            return d == Math.Floor(d) && Math.Abs(d) < 1e15 ? (object)(long)d : d;
        }
        return raw;
    }

    public static RawTable ReadJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            // { "Orders": [ ... ] } — the first array inside.
            foreach (var p in root.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Array) { root = p.Value; break; }
        }
        if (root.ValueKind != JsonValueKind.Array) throw new DbUserException("The JSON file needs a list of records: [ {…}, {…} ].");
        var t = new RawTable();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Dictionary<int, object?>>();
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<int, object?>();
            foreach (var p in item.EnumerateObject())
            {
                if (!index.TryGetValue(p.Name, out int i)) { i = index.Count; index[p.Name] = i; }
                row[i] = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.TryGetInt64(out var l) ? (object)l : p.Value.GetDouble(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => p.Value.GetRawText(),
                };
            }
            rows.Add(row);
        }
        t.Columns.AddRange(UniqueNames(index.OrderBy(kv => kv.Value).Select(kv => kv.Key)));
        foreach (var r in rows) t.Rows.Add(Enumerable.Range(0, t.Columns.Count).Select(i => r.TryGetValue(i, out var v) ? v : null).ToArray());
        return t;
    }

    public static RawTable ReadXml(string path)
    {
        var doc = XDocument.Load(path);
        var root = doc.Root ?? throw new DbUserException("The XML file is empty.");
        // Records are the most common repeated element.
        var records = root.Descendants().Where(e => e.HasElements || e.HasAttributes).GroupBy(e => e.Name).OrderByDescending(g => g.Count()).FirstOrDefault()?.ToList() ?? [];
        if (records.Count == 0) throw new DbUserException("No records were found in the XML file.");
        var t = new RawTable();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Dictionary<int, object?>>();
        foreach (var rec in records)
        {
            var row = new Dictionary<int, object?>();
            foreach (var a in rec.Attributes()) Put(a.Name.LocalName, a.Value);
            foreach (var el in rec.Elements().Where(e => !e.HasElements)) Put(el.Name.LocalName, el.Value);
            rows.Add(row);

            void Put(string name, string value)
            {
                if (!index.TryGetValue(name, out int i)) { i = index.Count; index[name] = i; }
                row[i] = value;
            }
        }
        t.Columns.AddRange(UniqueNames(index.OrderBy(kv => kv.Value).Select(kv => kv.Key)));
        foreach (var r in rows) t.Rows.Add(Enumerable.Range(0, t.Columns.Count).Select(i => r.TryGetValue(i, out var v) ? v : null).ToArray());
        return t;
    }

    public static RawTable Read(string path, string? sheetOrTable = null, bool header = true, char? delimiter = null, int limit = int.MaxValue) => FormatOf(path) switch
    {
        "CSV" => ReadCsv(path, delimiter, header, limit),
        "Excel" => ReadExcel(path, sheetOrTable, header, limit),
        "JSON" => ReadJson(path),
        "XML" => ReadXml(path),
        _ => throw new DbUserException($"DataHawk can't read {Path.GetExtension(path)} files that way."),
    };

    // ===== Importing =====

    /// <summary>Imports rows into a new table (field types worked out from the values) or appends them to one.</summary>
    public static ImportResult ImportRows(DhDatabase db, string table, RawTable raw, bool append, bool addKey = true)
    {
        var result = new ImportResult { Table = table };
        var existing = db.Table(table);
        if (!append || existing == null)
        {
            if (existing != null) throw new DbUserException($"There's already a table called {table}. Choose another name, or add the records to it.");
            var def = new TableDef { Name = table, Description = $"Imported {DateTime.Now:d}" };
            bool hasId = raw.Columns.Any(c => c.Equals("ID", StringComparison.OrdinalIgnoreCase));
            if (addKey && !hasId) def.Fields.Add(new FieldDef { Name = "ID", Type = FieldType.AutoNumber, PrimaryKey = true, Description = "Added by DataHawk when importing" });
            for (int c = 0; c < raw.Columns.Count; c++)
            {
                var f = Queries.InferField(raw.Columns[c], raw.Rows.Select(r => c < r.Length ? r[c] : null));
                if (hasId && f.Name.Equals("ID", StringComparison.OrdinalIgnoreCase) && f.Type == FieldType.Number && addKey)
                {
                    var ids = raw.Rows.Select(r => c < r.Length ? r[c] : null).Where(v => v != null).Select(v => Convert.ToString(v, Inv)).ToList();
                    if (ids.Count == raw.Rows.Count && ids.Distinct().Count() == ids.Count) f.PrimaryKey = true;
                }
                def.Fields.Add(f);
            }
            db.CreateTable(def);
            existing = db.Table(table)!;
            result.Created = true;
        }
        var map = new List<(int Source, FieldDef Field, Type Type)>();
        for (int c = 0; c < raw.Columns.Count; c++)
            if (existing.Field(raw.Columns[c]) is { } f && f.Type != FieldType.AutoNumber || existing.Field(raw.Columns[c]) is { Type: FieldType.AutoNumber } && !result.Created)
                map.Add((c, existing.Field(raw.Columns[c])!, db.ClrType(existing.Field(raw.Columns[c])!)));
        if (map.Count == 0) throw new DbUserException($"None of the columns match the fields in {table}.");
        string sql = $"INSERT INTO {existing.Q} ({string.Join(", ", map.Select(m => Sql.Q(m.Field.Name)))}) VALUES ({string.Join(", ", map.Select((_, i) => "@v" + i))})";
        using (var tx = db.Begin())
        {
            using var cmd = db.Command(sql);
            for (int i = 0; i < map.Count; i++) cmd.Parameters.AddWithValue("@v" + i, DBNull.Value);
            int line = 1;
            foreach (var row in raw.Rows)
            {
                line++;
                for (int i = 0; i < map.Count; i++)
                {
                    var (src, f, type) = map[i];
                    object? v = src < row.Length ? row[src] : null;
                    object? value = null;
                    if (v is not null and not DBNull)
                    {
                        if (v.GetType() == type) value = v;
                        else if (v is string s) { if (!Values.TryParse(type, s, out value)) { result.Errors.Add($"Row {line}, {f.Name}: \"{s}\""); value = null; } }
                        else value = Values.FromDb(type, v is DateTime dt ? dt.ToString(Values.DateStore, Inv) : v);
                        if (value is string text && f.MaxLength is int max && text.Length > max) { value = text[..max]; result.Errors.Add($"Row {line}, {f.Name}: cut to {max} characters"); }
                    }
                    if (value == null && f.Type == FieldType.YesNo) value = false;
                    cmd.Parameters["@v" + i].Value = Values.ToDb(value);
                }
                try { cmd.ExecuteNonQuery(); result.Rows++; }
                catch (Microsoft.Data.Sqlite.SqliteException ex) { result.Errors.Add($"Row {line}: {ex.Message.Replace("SQLite Error 19: ", "")}"); }
            }
            tx.Commit();
        }
        db.RefreshCounts();
        db.RaiseChanged();
        return result;
    }

    /// <summary>Imports a CSV, Excel, JSON or XML file (the first sheet of a workbook).</summary>
    public static ImportResult ImportFile(DhDatabase db, string path, string table, bool append = false, string? sheet = null, bool header = true, char? delimiter = null)
    {
        if (!File.Exists(path)) throw new DbUserException($"{path} isn't there.");
        if (table.Trim().Length == 0) table = CleanName(Path.GetFileNameWithoutExtension(path));
        if (!append && db.Table(table) != null) table = db.UniqueName(table, ObjectKind.Table);
        return ImportRows(db, table, Read(path, sheet, header, delimiter), append);
    }

    // ----- Other DataHawk and SQLite databases -----

    /// <summary>Copies tables (design and records) and saved objects from another DataHawk or SQLite database.</summary>
    public static List<string> ImportDataHawk(DhDatabase db, string path, string? password, IEnumerable<string> tables, IEnumerable<(ObjectKind Kind, string Name)> objects, bool withRelationships = true)
    {
        var done = new List<string>();
        using var other = DhDatabase.Open(path, password);
        var tableList = tables.ToList();
        foreach (var name in tableList)
        {
            var t = other.Table(name);
            if (t == null) continue;
            var copy = t.Clone();
            copy.Schema = "main";
            copy.LinkSource = "";
            copy.Name = db.UniqueName(t.Name, ObjectKind.Table);
            foreach (var f in copy.Fields.Where(f => f.Type == FieldType.Lookup && !tableList.Contains(f.LookupTable, StringComparer.OrdinalIgnoreCase) && db.Table(f.LookupTable) == null))
            {
                f.Type = FieldType.Number;
                f.LookupFrom = "";
            }
            db.CreateTable(copy);
            var fields = copy.Fields;
            var types = fields.Select(db.ClrType).ToList();
            using (var tx = db.Begin())
            {
                using var cmd = db.Command($"INSERT INTO {Sql.Q(copy.Name)} ({string.Join(", ", fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", fields.Select((_, i) => "@v" + i))})");
                for (int i = 0; i < fields.Count; i++) cmd.Parameters.AddWithValue("@v" + i, DBNull.Value);
                foreach (var r in other.Rows($"SELECT {string.Join(", ", t.Fields.Select(f => Sql.Q(f.Name)))} FROM {t.Q}"))
                {
                    for (int i = 0; i < fields.Count; i++) cmd.Parameters["@v" + i].Value = r[i] ?? DBNull.Value;
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            done.Add(copy.Name);
        }
        db.Load();
        if (withRelationships)
            foreach (var r in other.Relationships.Where(r => tableList.Contains(r.PrimaryTable, StringComparer.OrdinalIgnoreCase) && tableList.Contains(r.RelatedTable, StringComparer.OrdinalIgnoreCase)))
            {
                var copy = r.Clone();
                copy.Id = 0;
                try { db.AddRelationship(copy); } catch { /* skipped */ }
            }
        foreach (var (kind, name) in objects)
        {
            var o = other.Object(kind, name);
            if (o == null) continue;
            string newName = db.UniqueName(o.Name, kind);
            db.SaveObject(kind, newName, o.Definition, o.Description);
            done.Add(newName);
        }
        return done;
    }

    // ----- Microsoft Access -----

    public static string AccessConnection(string path, string? password, string provider = "Microsoft.ACE.OLEDB.12.0") =>
        $"Provider={provider};Data Source={path};Persist Security Info=False;" + (string.IsNullOrEmpty(password) ? "" : $"Jet OLEDB:Database Password={password};");

    public static System.Data.OleDb.OleDbConnection OpenAccess(string path, string? password)
    {
        Exception? last = null;
        foreach (var provider in new[] { "Microsoft.ACE.OLEDB.16.0", "Microsoft.ACE.OLEDB.12.0" })
        {
            try
            {
                var c = new System.Data.OleDb.OleDbConnection(AccessConnection(path, password, provider));
                c.Open();
                return c;
            }
            catch (InvalidOperationException ex) { last = ex; }
            catch (System.Data.OleDb.OleDbException ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)) { throw new WrongPasswordException("That Access database has a password."); }
        }
        throw new DbUserException("To open Access databases (.accdb and .mdb), Windows needs the free Microsoft Access Database Engine (64-bit). Install it from Microsoft's website, then try again." + (last != null ? $"\n\n({last.Message})" : ""));
    }

    public static List<string> AccessTables(string path, string? password)
    {
        using var c = OpenAccess(path, password);
        var schema = c.GetOleDbSchemaTable(System.Data.OleDb.OleDbSchemaGuid.Tables, [null, null, null, "TABLE"]);
        return schema?.Rows.Cast<DataRow>().Select(r => Convert.ToString(r["TABLE_NAME"], Inv) ?? "").Where(n => n.Length > 0 && !n.StartsWith("MSys", StringComparison.OrdinalIgnoreCase)).ToList() ?? [];
    }

    /// <summary>Imports tables, relationships and queries from an Access database.</summary>
    public static List<string> ImportAccess(DhDatabase db, string path, string? password, IEnumerable<string> tables, bool queries = true)
    {
        var done = new List<string>();
        using var c = OpenAccess(path, password);
        var tableList = tables.ToList();
        foreach (var name in tableList)
        {
            string local = db.UniqueName(CleanName(name), ObjectKind.Table);
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT * FROM [{name.Replace("]", "]]")}]";
            using var r = cmd.ExecuteReader(CommandBehavior.KeyInfo);
            var def = new TableDef { Name = local, Description = $"Imported from {Path.GetFileName(path)}" };
            var schema = r.GetSchemaTable();
            if (schema == null) continue;
            foreach (DataRow col in schema.Rows)
            {
                string colName = CleanName(Convert.ToString(col["ColumnName"], Inv) ?? "");
                var type = (Type)col["DataType"];
                bool auto = schema.Columns.Contains("IsAutoIncrement") && col["IsAutoIncrement"] is true;
                bool key = schema.Columns.Contains("IsKey") && col["IsKey"] is true;
                int size = col["ColumnSize"] is int s ? s : 255;
                var f = new FieldDef { Name = colName, PrimaryKey = key };
                if (auto) f.Type = FieldType.AutoNumber;
                else if (type == typeof(int) || type == typeof(short) || type == typeof(byte) || type == typeof(long)) { f.Type = FieldType.Number; f.Size = type == typeof(byte) ? "Byte" : type == typeof(short) ? "Integer" : "Long Integer"; }
                else if (type == typeof(double) || type == typeof(float)) { f.Type = FieldType.Number; f.Size = "Double"; }
                else if (type == typeof(decimal)) f.Type = FieldType.Currency;
                else if (type == typeof(DateTime)) f.Type = FieldType.DateTime;
                else if (type == typeof(bool)) f.Type = FieldType.YesNo;
                else if (type == typeof(string) && size <= 255) { f.Type = FieldType.ShortText; f.Size = size.ToString(Inv); }
                else f.Type = FieldType.LongText;
                def.Fields.Add(f);
            }
            if (def.Fields.Count(f => f.PrimaryKey) > 1 && def.Fields.Any(f => f.Type == FieldType.AutoNumber))
                foreach (var f in def.Fields.Where(f => f.Type != FieldType.AutoNumber)) f.PrimaryKey = false;
            if (def.Fields.FirstOrDefault(f => f.Type == FieldType.AutoNumber) is { } an) an.PrimaryKey = true;
            db.CreateTable(def);
            var types = def.Fields.Select(db.ClrType).ToList();
            using (var tx = db.Begin())
            {
                using var ins = db.Command($"INSERT INTO {Sql.Q(local)} ({string.Join(", ", def.Fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", def.Fields.Select((_, i) => "@v" + i))})");
                for (int i = 0; i < def.Fields.Count; i++) ins.Parameters.AddWithValue("@v" + i, DBNull.Value);
                while (r.Read())
                {
                    for (int i = 0; i < def.Fields.Count && i < r.FieldCount; i++)
                        ins.Parameters["@v" + i].Value = r.IsDBNull(i) ? DBNull.Value : Values.ToDb(r.GetValue(i) is byte[] ? null : r.GetValue(i));
                    ins.ExecuteNonQuery();
                }
                tx.Commit();
            }
            done.Add(local);
        }
        db.Load();
        // Relationships
        try
        {
            var fks = c.GetOleDbSchemaTable(System.Data.OleDb.OleDbSchemaGuid.Foreign_Keys, null);
            if (fks != null)
                foreach (DataRow fk in fks.Rows)
                {
                    string pt = Convert.ToString(fk["PK_TABLE_NAME"], Inv) ?? "", ft = Convert.ToString(fk["FK_TABLE_NAME"], Inv) ?? "";
                    if (!tableList.Contains(pt, StringComparer.OrdinalIgnoreCase) || !tableList.Contains(ft, StringComparer.OrdinalIgnoreCase)) continue;
                    var rel = new Relationship
                    {
                        PrimaryTable = CleanName(pt), PrimaryField = CleanName(Convert.ToString(fk["PK_COLUMN_NAME"], Inv) ?? ""),
                        RelatedTable = CleanName(ft), RelatedField = CleanName(Convert.ToString(fk["FK_COLUMN_NAME"], Inv) ?? ""),
                        EnforceIntegrity = true,
                        CascadeUpdate = string.Equals(Convert.ToString(fk["UPDATE_RULE"], Inv), "CASCADE", StringComparison.OrdinalIgnoreCase),
                        CascadeDelete = string.Equals(Convert.ToString(fk["DELETE_RULE"], Inv), "CASCADE", StringComparison.OrdinalIgnoreCase),
                    };
                    try { db.AddRelationship(rel); } catch { rel.EnforceIntegrity = false; rel.Id = 0; try { db.AddRelationship(rel); } catch { } }
                }
        }
        catch { /* the provider couldn't list them */ }
        // Saved queries
        if (queries)
        {
            foreach (var (guid, nameCol, sqlCol) in new[] { (System.Data.OleDb.OleDbSchemaGuid.Views, "TABLE_NAME", "VIEW_DEFINITION"), (System.Data.OleDb.OleDbSchemaGuid.Procedures, "PROCEDURE_NAME", "PROCEDURE_DEFINITION") })
            {
                try
                {
                    var views = c.GetOleDbSchemaTable(guid, null);
                    if (views == null) continue;
                    foreach (DataRow v in views.Rows)
                    {
                        string qn = Convert.ToString(v[nameCol], Inv) ?? "";
                        string qs = Convert.ToString(v[sqlCol], Inv) ?? "";
                        if (qn.Length == 0 || qs.Length == 0 || qn.StartsWith("~", StringComparison.Ordinal)) continue;
                        string name = db.UniqueName(CleanName(qn), ObjectKind.Query);
                        var def = new QueryDef { SqlMode = true, Sql = qs.Trim().TrimEnd(';'), Type = Queries.IsActionSql(qs) ? QueryType.Update : QueryType.Select };
                        db.SaveObject(ObjectKind.Query, name, Defs.Write(def), $"Imported from {Path.GetFileName(path)}");
                        done.Add(name);
                    }
                }
                catch { /* not available */ }
            }
        }
        return done;
    }

    // ----- ODBC -----

    public static List<string> OdbcTables(string connection)
    {
        using var c = new System.Data.Odbc.OdbcConnection(connection);
        c.Open();
        var schema = c.GetSchema("Tables");
        return schema.Rows.Cast<DataRow>().Where(r => !schema.Columns.Contains("TABLE_TYPE") || string.Equals(Convert.ToString(r["TABLE_TYPE"], Inv), "TABLE", StringComparison.OrdinalIgnoreCase))
            .Select(r => (schema.Columns.Contains("TABLE_SCHEM") && r["TABLE_SCHEM"] is string s && s.Length > 0 && s != "dbo" ? s + "." : "") + Convert.ToString(r["TABLE_NAME"], Inv)).ToList();
    }

    public static RawTable ReadOdbc(string connection, string table)
    {
        using var c = new System.Data.Odbc.OdbcConnection(connection);
        c.Open();
        using var cmd = c.CreateCommand();
        string quoted = string.Join(".", table.Split('.').Select(p => "\"" + p.Replace("\"", "\"\"") + "\""));
        cmd.CommandText = $"SELECT * FROM {quoted}";
        using var r = cmd.ExecuteReader();
        return FromReader(r);
    }

    private static RawTable FromReader(DbDataReader r)
    {
        var t = new RawTable();
        t.Columns.AddRange(UniqueNames(Enumerable.Range(0, r.FieldCount).Select(r.GetName)));
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i) switch { byte[] => null, Guid g => g.ToString(), int n => (long)n, short n => (long)n, float n => (double)n, var v => v };
            t.Rows.Add(row);
        }
        return t;
    }

    // ===== Linked copies =====

    /// <summary>Links a table from an ODBC source, CSV, Excel or Access file: copied in now and refreshed from the source.</summary>
    public static ImportResult LinkCopy(DhDatabase db, string kind, string source, string sourceTable, string localName, string? password = null)
    {
        var raw = ReadSource(kind, source, sourceTable, password);
        var result = ImportRows(db, localName, raw, append: false);
        db.Links.Add(new TableLink { Kind = kind, Source = source, SourceTable = sourceTable, LocalName = localName, LastRefreshed = DateTime.Now });
        db.SaveLinks();
        db.Load();
        return result;
    }

    private static RawTable ReadSource(string kind, string source, string sourceTable, string? password)
    {
        switch (kind)
        {
            case "ODBC": return ReadOdbc(source, sourceTable);
            case "Access":
            {
                using var c = OpenAccess(source, password);
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT * FROM [{sourceTable.Replace("]", "]]")}]";
                using var r = cmd.ExecuteReader();
                return FromReader(r);
            }
            case "Excel": return ReadExcel(source, sourceTable.Length > 0 ? sourceTable : null);
            default: return Read(source);
        }
    }

    /// <summary>Replaces a linked copy's records with what's in the source now.</summary>
    public static int Refresh(DhDatabase db, TableLink link, string? password = null)
    {
        if (link.Kind == "DataHawk") return 0;
        var t = db.Table(link.LocalName) ?? throw new DbUserException($"{link.LocalName} isn't in this database anymore.");
        var raw = ReadSource(link.Kind, link.Source, link.SourceTable, password);
        db.Exec($"DELETE FROM {t.Q}");
        var r = ImportRows(db, link.LocalName, raw, append: true);
        link.LastRefreshed = DateTime.Now;
        db.SaveLinks();
        return r.Rows;
    }

    public static void RefreshOnOpen(DhDatabase db)
    {
        foreach (var l in db.Links.Where(l => l.Kind != "DataHawk" && l.RefreshOnOpen).ToList())
            try { Refresh(db, l); } catch { /* the source isn't there right now; the copy stays */ }
    }

    // ===== Exporting =====

    /// <summary>The records of a table or query, ready to write out. Null when a parameter prompt was cancelled.</summary>
    public static DataTable? DataFor(DhDatabase db, string source, Queries.AskParameter? ask = null)
    {
        if (db.Table(source) == null && db.Object(ObjectKind.Query, source) == null) throw new DbUserException($"There's no table or query called {source}.");
        return Queries.SourceData(db, source, ask);
    }

    public static void Export(DhDatabase db, string source, string path, Queries.AskParameter? ask = null)
    {
        if (FormatOf(path) == "DataHawk") { ExportToDataHawk(db, source, path); return; }
        var data = DataFor(db, source, ask);
        if (data == null) return;
        ExportData(data, path, source, db.Table(source));
    }

    public static void ExportData(DataTable data, string path, string title, TableDef? def = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".xlsx": WriteExcel(data, path, title); break;
            case ".json": WriteJson(data, path); break;
            case ".xml": WriteXml(data, path, title); break;
            case ".html" or ".htm": File.WriteAllText(path, Html(data, title, def), Encoding.UTF8); break;
            case ".txt" or ".tsv": WriteCsv(data, path, '\t'); break;
            default: WriteCsv(data, path, ','); break;
        }
    }

    private static string CellText(object? v) => v switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", Inv) : d.ToString(Values.DateStore, Inv),
        bool b => b ? "Yes" : "No",
        double x => x.ToString("0.###############", Inv),
        decimal m => m.ToString(Inv),
        _ => Convert.ToString(v, Inv) ?? "",
    };

    public static void WriteCsv(DataTable data, string path, char delimiter)
    {
        var sb = new StringBuilder();
        string Q(string s) => s.IndexOfAny([delimiter, '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        sb.AppendLine(string.Join(delimiter, data.Columns.Cast<DataColumn>().Select(c => Q(c.ColumnName))));
        foreach (DataRow r in data.Rows) sb.AppendLine(string.Join(delimiter, r.ItemArray.Select(v => Q(CellText(v)))));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static void WriteJson(DataTable data, string path)
    {
        using var stream = File.Create(path);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartArray();
        foreach (DataRow r in data.Rows)
        {
            w.WriteStartObject();
            foreach (DataColumn c in data.Columns)
            {
                var v = r[c];
                switch (v)
                {
                    case DBNull or null: w.WriteNull(c.ColumnName); break;
                    case long l: w.WriteNumber(c.ColumnName, l); break;
                    case double d: w.WriteNumber(c.ColumnName, d); break;
                    case decimal m: w.WriteNumber(c.ColumnName, m); break;
                    case bool b: w.WriteBoolean(c.ColumnName, b); break;
                    case DateTime dt: w.WriteString(c.ColumnName, CellText(dt)); break;
                    default: w.WriteString(c.ColumnName, Convert.ToString(v, Inv)); break;
                }
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static void WriteXml(DataTable data, string path, string title)
    {
        string root = XmlName(title) + "List";
        string rec = XmlName(title);
        var doc = new XDocument(new XElement(root, data.Rows.Cast<DataRow>().Select(r =>
            new XElement(rec, data.Columns.Cast<DataColumn>().Where(c => r[c] is not DBNull).Select(c => new XElement(XmlName(c.ColumnName), CellText(r[c])))))));
        doc.Save(path);
    }

    private static string XmlName(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        string n = sb.ToString();
        return n.Length == 0 || char.IsDigit(n[0]) ? "_" + n : n;
    }

    public static string Html(DataTable data, string title, TableDef? def = null)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(title)).Append("</title><style>")
          .Append("body{font-family:'Segoe UI',system-ui,sans-serif;margin:32px;color:#132225}h1{font-size:22px;margin:0 0 4px}p{color:#566b6e;margin:0 0 18px}")
          .Append("table{border-collapse:collapse;font-size:13px}th{background:#0E7C86;color:#fff;text-align:left;padding:8px 12px}td{padding:7px 12px;border-bottom:1px solid #d9e5e5}tr:nth-child(even) td{background:#f2f6f6}td.n{text-align:right}")
          .Append("</style></head><body><h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1><p>")
          .Append(data.Rows.Count.ToString("#,##0", CultureInfo.CurrentCulture)).Append(" records · ").Append(DateTime.Now.ToString("MMMM d, yyyy, h:mm tt", CultureInfo.CurrentCulture)).Append("</p><table><tr>");
        foreach (DataColumn c in data.Columns) sb.Append("<th>").Append(WebUtility.HtmlEncode(c.Caption.Length > 0 ? c.Caption : c.ColumnName)).Append("</th>");
        sb.Append("</tr>");
        foreach (DataRow r in data.Rows)
        {
            sb.Append("<tr>");
            foreach (DataColumn c in data.Columns)
            {
                var f = def?.Field(c.ColumnName);
                string text = f != null ? Values.Show(f, r[c]) : Display(r[c]);
                bool num = r[c] is long or double or decimal or DateTime;
                sb.Append(num ? "<td class=\"n\">" : "<td>").Append(WebUtility.HtmlEncode(text)).Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</table></body></html>");
        return sb.ToString();
    }

    /// <summary>A value as text for people (no field to go by).</summary>
    public static string Display(object? v) => v switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("d", CultureInfo.CurrentCulture) : d.ToString("g", CultureInfo.CurrentCulture),
        bool b => b ? "Yes" : "No",
        double x => x.ToString("#,##0.##", CultureInfo.CurrentCulture),
        decimal m => m.ToString("#,##0.00", CultureInfo.CurrentCulture),
        long l => l.ToString(CultureInfo.CurrentCulture),
        _ => Convert.ToString(v, CultureInfo.CurrentCulture) ?? "",
    };

    public static void WriteExcel(DataTable data, string path, string sheetName)
    {
        if (File.Exists(path)) File.Delete(path);
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new Workbook();
        var styles = wb.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = new Stylesheet(
            new Fonts(new Font(), new Font(new Bold(), new Color { Rgb = "FFFFFFFF" })),
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FF0E7C86" }) { PatternType = PatternValues.Solid })),
            new Borders(new Border()),
            new CellFormats(
                new CellFormat(),
                new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true },
                new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true },
                new CellFormat { NumberFormatId = 22, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 4, ApplyNumberFormat = true }));
        var ws = wb.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        var columns = new Columns();
        for (int i = 0; i < data.Columns.Count; i++)
            columns.Append(new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = Math.Clamp(Math.Max(data.Columns[i].ColumnName.Length, data.Rows.Cast<DataRow>().Take(200).Select(r => Display(r[i]).Length).DefaultIfEmpty(0).Max()) + 3, 8, 60), CustomWidth = true });
        ws.Worksheet = new Worksheet(new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }), columns, sheetData);
        var header = new Row { RowIndex = 1 };
        foreach (DataColumn c in data.Columns) header.Append(new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(c.ColumnName)), StyleIndex = 2 });
        sheetData.Append(header);
        uint n = 2;
        foreach (DataRow r in data.Rows)
        {
            var row = new Row { RowIndex = n++ };
            foreach (var v in r.ItemArray)
            {
                var cell = new Cell();
                switch (v)
                {
                    case null or DBNull: break;
                    case long or int or double or float:
                        cell.DataType = CellValues.Number;
                        cell.CellValue = new CellValue(Convert.ToDouble(v, Inv).ToString("R", Inv));
                        break;
                    case decimal m:
                        cell.DataType = CellValues.Number;
                        cell.CellValue = new CellValue(m.ToString(Inv));
                        cell.StyleIndex = 4;
                        break;
                    case bool b:
                        cell.DataType = CellValues.Boolean;
                        cell.CellValue = new CellValue(b ? "1" : "0");
                        break;
                    case DateTime d:
                        cell.CellValue = new CellValue(d.ToOADate().ToString("R", Inv));
                        cell.StyleIndex = d.TimeOfDay == TimeSpan.Zero ? 1u : 3u;
                        break;
                    default:
                        cell.DataType = CellValues.InlineString;
                        cell.InlineString = new InlineString(new Text(Convert.ToString(v, CultureInfo.CurrentCulture) ?? "") { Space = SpaceProcessingModeValues.Preserve });
                        break;
                }
                row.Append(cell);
            }
            sheetData.Append(row);
        }
        var sheets = wb.Workbook.AppendChild(new Sheets());
        string name = new string(sheetName.Where(ch => ch is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray());
        sheets.Append(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = (name.Length > 31 ? name[..31] : name.Length == 0 ? "Sheet1" : name) });
        wb.Workbook.Save();
    }

    /// <summary>Copies a table (or a query's records, as a new table) into another DataHawk database, creating it if needed.</summary>
    public static void ExportToDataHawk(DhDatabase db, string source, string path)
    {
        using var target = File.Exists(path) ? DhDatabase.Open(path) : DhDatabase.Create(path);
        if (db.Table(source) is { } t)
        {
            var copy = t.Clone();
            copy.Schema = "main";
            copy.LinkSource = "";
            copy.Name = target.UniqueName(t.Name, ObjectKind.Table);
            foreach (var f in copy.Fields.Where(f => f.Type == FieldType.Lookup && target.Table(f.LookupTable) == null)) { f.Type = FieldType.Number; f.LookupFrom = ""; }
            target.CreateTable(copy);
            using var tx = target.Begin();
            using var cmd = target.Command($"INSERT INTO {Sql.Q(copy.Name)} ({string.Join(", ", copy.Fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", copy.Fields.Select((_, i) => "@v" + i))})");
            for (int i = 0; i < copy.Fields.Count; i++) cmd.Parameters.AddWithValue("@v" + i, DBNull.Value);
            foreach (var r in db.Rows($"SELECT {string.Join(", ", t.Fields.Select(f => Sql.Q(f.Name)))} FROM {t.Q}"))
            {
                for (int i = 0; i < copy.Fields.Count; i++) cmd.Parameters["@v" + i].Value = r[i] ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return;
        }
        var data = Queries.SourceData(db, source) ?? throw new DbUserException($"There's no table or query called {source}.");
        Queries.MakeTable(target, target.UniqueName(CleanName(source), ObjectKind.Table), data);
    }

    // ===== Saved imports and exports =====

    public static List<TransferSpec> Specs(DhDatabase db) => db.GetInfoJson<List<TransferSpec>>("transfers");

    public static void SaveSpec(DhDatabase db, TransferSpec spec)
    {
        var list = Specs(db);
        list.RemoveAll(s => string.Equals(s.Name, spec.Name, StringComparison.OrdinalIgnoreCase));
        list.Add(spec);
        db.SetInfoJson("transfers", list);
    }

    public static void DeleteSpec(DhDatabase db, string name)
    {
        var list = Specs(db);
        list.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        db.SetInfoJson("transfers", list);
    }

    public static string RunSpec(DhDatabase db, TransferSpec spec)
    {
        string message;
        if (spec.Direction == "Export")
        {
            Export(db, spec.Object, spec.Source);
            message = $"{spec.Object} exported to {Path.GetFileName(spec.Source)}.";
            spec.LastCount = db.Table(spec.Object)?.RowCount ?? 0;
        }
        else
        {
            var r = spec.Format switch
            {
                "ODBC" => ImportRows(db, spec.Target, ReadOdbc(spec.Source, spec.Object), spec.Append && db.Table(spec.Target) != null),
                "Excel" => ImportRows(db, spec.Append ? spec.Target : db.UniqueName(spec.Target, ObjectKind.Table), ReadExcel(spec.Source, spec.Object.Length > 0 ? spec.Object : null, spec.FirstRowHasNames), spec.Append && db.Table(spec.Target) != null),
                _ => ImportRows(db, spec.Append ? spec.Target : db.UniqueName(spec.Target, ObjectKind.Table), Read(spec.Source, null, spec.FirstRowHasNames, spec.Delimiter.Length > 0 ? spec.Delimiter[0] : null), spec.Append && db.Table(spec.Target) != null),
            };
            spec.LastCount = r.Rows;
            message = r.Summary;
        }
        spec.LastRun = DateTime.Now;
        SaveSpec(db, spec);
        return message;
    }

    // ===== Mail merge =====

    /// <summary>
    /// Mail merge: a Word document (.docx), web page or text file with «Field» or {Field} placeholders, filled in once for
    /// every record (a page each). Returns how many records were merged.
    /// </summary>
    public static int MailMerge(DhDatabase db, string source, string template, string output)
    {
        var data = DataFor(db, source) ?? throw new DbUserException("Cancelled.");
        var def = db.Table(source);
        string Fill(string text, DataRow r)
        {
            foreach (DataColumn c in data.Columns)
            {
                var f = def?.Field(c.ColumnName);
                string value = f != null ? Values.Show(f, r[c]) : Display(r[c]);
                text = text.Replace("«" + c.ColumnName + "»", value, StringComparison.OrdinalIgnoreCase).Replace("{" + c.ColumnName + "}", value, StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }
        string ext = Path.GetExtension(template).ToLowerInvariant();
        if (ext == ".docx")
        {
            File.Copy(template, output, overwrite: true);
            using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(output, true);
            var body = doc.MainDocumentPart?.Document.Body ?? throw new DbUserException("The Word document is empty.");
            var sect = body.Elements<DocumentFormat.OpenXml.Wordprocessing.SectionProperties>().LastOrDefault();
            var originals = body.ChildElements.Where(e => e is not DocumentFormat.OpenXml.Wordprocessing.SectionProperties).Select(e => e.CloneNode(true)).ToList();
            body.RemoveAllChildren();
            int n = 0;
            foreach (DataRow r in data.Rows)
            {
                if (n > 0)
                    body.Append(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Break { Type = DocumentFormat.OpenXml.Wordprocessing.BreakValues.Page })));
                foreach (var el in originals)
                {
                    var copy = el.CloneNode(true);
                    var paragraphs = copy.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().ToList();
                    if (copy is DocumentFormat.OpenXml.Wordprocessing.Paragraph para) paragraphs.Add(para);
                    foreach (var p in paragraphs)
                    {
                        var texts = p.Descendants<DocumentFormat.OpenXml.Wordprocessing.Text>().ToList();
                        if (texts.Count == 0) continue;
                        string all = string.Concat(texts.Select(t => t.Text));
                        if (!all.Contains('«') && !all.Contains('{')) continue;
                        string filled = Fill(all, r);
                        if (filled == all) continue;
                        texts[0].Text = filled;
                        texts[0].Space = SpaceProcessingModeValues.Preserve;
                        foreach (var t in texts.Skip(1)) t.Text = "";
                    }
                    body.Append(copy);
                }
                n++;
            }
            if (sect != null) body.Append(sect.CloneNode(true));
            doc.MainDocumentPart!.Document.Save();
            return n;
        }
        string tpl = File.ReadAllText(template);
        var parts = data.Rows.Cast<DataRow>().Select(r => Fill(tpl, r)).ToList();
        string joined = ext is ".html" or ".htm"
            ? string.Join("<div style=\"page-break-after:always\"></div>", parts)
            : string.Join("\f", parts);
        File.WriteAllText(output, joined, Encoding.UTF8);
        return parts.Count;
    }
}
