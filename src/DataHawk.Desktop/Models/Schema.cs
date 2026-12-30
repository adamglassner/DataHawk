using System.Globalization;
using System.Text.Json.Serialization;

namespace DataHawk.Models;

/// <summary>The data types a field can have, the same set Microsoft Access offers.</summary>
public enum FieldType { AutoNumber, ShortText, LongText, Number, Currency, DateTime, YesNo, Hyperlink, Attachment, Lookup }

/// <summary>One column of a table, with the properties Access shows in Design view. Saved as JSON in _dh_fields.</summary>
public sealed class FieldDef
{
    public string Name { get; set; } = "";
    public FieldType Type { get; set; } = FieldType.ShortText;
    public bool PrimaryKey { get; set; }
    public bool Required { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Characters for Short Text; "Long Integer", "Integer", "Byte", "Double", "Single" or "Decimal" for numbers.</summary>
    public string Size { get; set; } = "";
    /// <summary>"Currency", "Percent", "Standard", "Fixed", "#,##0", "Short Date", "Long Date", "Medium Date", "General Date", "Short Time"…</summary>
    public string Format { get; set; } = "";
    public string Caption { get; set; } = "";
    /// <summary>A value ("0", "Yes", "Michigan") or an expression ("=Date()", "=Now()").</summary>
    public string DefaultValue { get; set; } = "";
    /// <summary>Like Access: "&gt;=0", "Between 1 And 10", "Like 'A*'", "&lt;=Date()", "&gt;=[OrderDate]".</summary>
    public string ValidationRule { get; set; } = "";
    public string ValidationText { get; set; } = "";
    /// <summary>For Lookup fields: "Table.Field" the value comes from.</summary>
    public string LookupFrom { get; set; } = "";
    /// <summary>For Lookup fields: the field of the other table to show (empty = its first text field).</summary>
    public string LookupDisplay { get; set; } = "";
    /// <summary>For Short Text: a list of values to pick from ("Pickup;Ground;Priority").</summary>
    public string ValueList { get; set; } = "";
    public bool Indexed { get; set; }
    public bool Unique { get; set; }
    /// <summary>Datasheet column width (0 = automatic).</summary>
    public double Width { get; set; }

    /// <summary>Name the field had when the design was opened (to carry data across renames).</summary>
    [JsonIgnore] public string? OriginalName { get; set; }

    public FieldDef Clone()
    {
        var f = (FieldDef)MemberwiseClone();
        return f;
    }

    public string DisplayName => Caption.Length > 0 ? Caption : Name;

    /// <summary>Numbers that are stored as whole numbers.</summary>
    public bool IsWholeNumber => Type switch
    {
        FieldType.AutoNumber => true,
        FieldType.Number => Size is "" or "Long Integer" or "Integer" or "Byte",
        FieldType.Attachment => true,
        _ => false,
    };

    public bool IsNumeric => Type is FieldType.AutoNumber or FieldType.Number or FieldType.Currency;
    public bool IsText => Type is FieldType.ShortText or FieldType.LongText or FieldType.Hyperlink;
    public bool RightAligned => IsNumeric || Type == FieldType.DateTime;

    public int? MaxLength => Type == FieldType.ShortText ? (int.TryParse(Size, out int n) && n > 0 ? n : 255) : null;

    /// <summary>The SQLite column type written in CREATE TABLE.</summary>
    public string SqlType => Type switch
    {
        FieldType.AutoNumber => "INTEGER",
        FieldType.Number => IsWholeNumber ? "INTEGER" : "REAL",
        FieldType.Currency => "NUMERIC",
        FieldType.DateTime => "DATETIME",
        FieldType.YesNo => "BOOLEAN",
        FieldType.Attachment => "INTEGER",
        FieldType.Lookup => "",           // takes the type of the field it points at (set when the table is written)
        _ => "TEXT",
    };

    public string TypeText => TypeName(Type);

    public static string TypeName(FieldType t) => t switch
    {
        FieldType.AutoNumber => "AutoNumber",
        FieldType.ShortText => "Short Text",
        FieldType.LongText => "Long Text",
        FieldType.Number => "Number",
        FieldType.Currency => "Currency",
        FieldType.DateTime => "Date/Time",
        FieldType.YesNo => "Yes/No",
        FieldType.Hyperlink => "Hyperlink",
        FieldType.Attachment => "Attachment",
        _ => "Lookup",
    };

    public static FieldType? TypeFromName(string text)
    {
        foreach (var t in Enum.GetValues<FieldType>())
            if (string.Equals(TypeName(t), text, StringComparison.OrdinalIgnoreCase) || string.Equals(t.ToString(), text, StringComparison.OrdinalIgnoreCase)) return t;
        return null;
    }

    public string Glyph => GlyphFor(Type);

    public static string GlyphFor(FieldType t) => t switch
    {
        FieldType.AutoNumber => Ic.Number,
        FieldType.ShortText => Ic.TextShort,
        FieldType.LongText => Ic.TextLong,
        FieldType.Number => Ic.Number,
        FieldType.Currency => Ic.Money,
        FieldType.DateTime => Ic.Calendar,
        FieldType.YesNo => Ic.Checked,
        FieldType.Hyperlink => Ic.Link,
        FieldType.Attachment => Ic.Attach,
        _ => Ic.DbLink,
    };

    public string SizeText => Size.Length > 0 ? Size : Type switch
    {
        FieldType.AutoNumber or FieldType.Number => "Long Integer",
        FieldType.ShortText => "255",
        _ => "",
    };

    public string FormatText => Format.Length > 0 ? Format : Type switch
    {
        FieldType.Currency => "Currency",
        FieldType.DateTime => "Short Date",
        FieldType.YesNo => "Yes/No",
        _ => "",
    };

    public string IndexedText => PrimaryKey || Unique ? "Yes (No Duplicates)" : Indexed ? "Yes (Duplicates OK)" : "No";

    /// <summary>"Table" part of LookupFrom.</summary>
    public string LookupTable => LookupFrom.Contains('.') ? LookupFrom[..LookupFrom.LastIndexOf('.')] : LookupFrom;
    /// <summary>"Field" part of LookupFrom.</summary>
    public string LookupField => LookupFrom.Contains('.') ? LookupFrom[(LookupFrom.LastIndexOf('.') + 1)..] : "";

    public static readonly string[] NumberSizes = ["Long Integer", "Integer", "Byte", "Double", "Single", "Decimal"];
    public static readonly string[] NumberFormats = ["", "General Number", "Standard", "Fixed", "Percent", "#,##0", "0.00"];
    public static readonly string[] DateFormats = ["Short Date", "Medium Date", "Long Date", "General Date", "Short Time", "Medium Time", "Long Time"];
}

/// <summary>A table: its fields (and, once loaded, how many records it has).</summary>
public sealed class TableDef
{
    public string Name { get; set; } = "";
    /// <summary>"main" for the database's own tables; the alias of an attached database for linked or split tables.</summary>
    public string Schema { get; set; } = "main";
    public string Description { get; set; } = "";
    public List<FieldDef> Fields { get; set; } = [];
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
    /// <summary>Where a linked table comes from (shown in the Navigation Pane).</summary>
    public string LinkSource { get; set; } = "";
    public long RowCount { get; set; }

    public bool IsLinked => LinkSource.Length > 0;
    public string Q => Sql.Q(Schema, Name);
    public int KeyIndex => Fields.FindIndex(f => f.PrimaryKey);
    public FieldDef? Key => Fields.FirstOrDefault(f => f.PrimaryKey);
    public List<FieldDef> Keys => Fields.Where(f => f.PrimaryKey).ToList();
    public FieldDef? Field(string name) => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    public int IndexOf(string name) => Fields.FindIndex(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    public string RecordCountText => RowCount == 1 ? "1 record" : $"{RowCount:#,##0} records";

    /// <summary>The field to show for this table's records in lookups (first text field, else the key).</summary>
    public FieldDef? DisplayField => Fields.FirstOrDefault(f => f.Type == FieldType.ShortText) ?? Key ?? Fields.FirstOrDefault();

    public TableDef Clone()
    {
        var t = (TableDef)MemberwiseClone();
        t.Fields = Fields.Select(f => f.Clone()).ToList();
        return t;
    }
}

/// <summary>A one-to-many relationship: one record in the primary table, many in the related table.</summary>
public sealed class Relationship
{
    public long Id { get; set; }
    public string PrimaryTable { get; set; } = "";
    public string PrimaryField { get; set; } = "";
    public string RelatedTable { get; set; } = "";
    public string RelatedField { get; set; } = "";
    public bool EnforceIntegrity { get; set; } = true;
    public bool CascadeUpdate { get; set; }
    public bool CascadeDelete { get; set; }

    public string Text => $"{PrimaryTable}.{PrimaryField} → {RelatedTable}.{RelatedField}";
    public Relationship Clone() => (Relationship)MemberwiseClone();

    public bool Involves(string table) => string.Equals(PrimaryTable, table, StringComparison.OrdinalIgnoreCase) || string.Equals(RelatedTable, table, StringComparison.OrdinalIgnoreCase);
}

public enum ObjectKind { Table, Query, Form, Report, Macro, Module }

/// <summary>A saved query, form, report, macro or module. <see cref="Definition"/> is JSON (code text for modules).</summary>
public sealed class DbObject
{
    public ObjectKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Definition { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;

    public string Glyph => Glyphs.For(Kind);
}

public static class Glyphs
{
    public static string For(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => Ic.Table,
        ObjectKind.Query => Ic.Query,
        ObjectKind.Form => Ic.Form,
        ObjectKind.Report => Ic.Report,
        ObjectKind.Macro => Ic.Macro,
        _ => Ic.Code,
    };

    public static string Plural(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "Tables",
        ObjectKind.Query => "Queries",
        ObjectKind.Form => "Forms",
        ObjectKind.Report => "Reports",
        ObjectKind.Macro => "Macros",
        _ => "Modules",
    };

    public static string Singular(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "table",
        ObjectKind.Query => "query",
        ObjectKind.Form => "form",
        ObjectKind.Report => "report",
        ObjectKind.Macro => "macro",
        _ => "module",
    };
}

/// <summary>SQL quoting helpers.</summary>
public static class Sql
{
    /// <summary>[name], with ] doubled.</summary>
    public static string Q(string name) => "[" + name.Replace("]", "]]") + "]";
    public static string Q(string schema, string name) => schema is "" or "main" ? Q(name) : Q(schema) + "." + Q(name);
    public static string Str(string s) => "'" + s.Replace("'", "''") + "'";
}

/// <summary>Turns stored values into the text people see and back, like Access does with its formats.</summary>
public static class Values
{
    public static CultureInfo Culture => CultureInfo.CurrentCulture;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string DateStore = "yyyy-MM-dd HH:mm:ss";

    /// <summary>The .NET type a field's values have in memory.</summary>
    public static Type ClrType(FieldDef f, FieldDef? lookupTarget = null) => f.Type switch
    {
        FieldType.AutoNumber => typeof(long),
        FieldType.Number => f.IsWholeNumber ? typeof(long) : typeof(double),
        FieldType.Currency => typeof(decimal),
        FieldType.DateTime => typeof(DateTime),
        FieldType.YesNo => typeof(bool),
        FieldType.Attachment => typeof(long),
        FieldType.Lookup => lookupTarget == null || lookupTarget.IsWholeNumber ? typeof(long) : ClrType(lookupTarget),
        _ => typeof(string),
    };

    /// <summary>Converts a value read from SQLite (long, double, string, byte[] or DBNull) to the field's type. Values that
    /// can't be converted come back as null.</summary>
    public static object? FromDb(Type type, object? raw)
    {
        if (raw == null || raw is DBNull) return null;
        try
        {
            if (type == typeof(string)) return raw is byte[] b ? $"(binary, {b.Length:#,##0} bytes)" : Convert.ToString(raw, Inv);
            if (type == typeof(long))
            {
                if (raw is long l) return l;
                if (raw is double d) return (long)Math.Round(d);
                if (raw is string s) return long.TryParse(s, NumberStyles.Any, Inv, out var x) ? x : double.TryParse(s, NumberStyles.Any, Inv, out var y) ? (long)Math.Round(y) : null;
                return Convert.ToInt64(raw, Inv);
            }
            if (type == typeof(double))
            {
                if (raw is string s) return double.TryParse(s, NumberStyles.Any, Inv, out var x) ? x : null;
                return Convert.ToDouble(raw, Inv);
            }
            if (type == typeof(decimal))
            {
                if (raw is string s) return decimal.TryParse(s, NumberStyles.Any, Inv, out var x) ? x : null;
                if (raw is double d) return Math.Round((decimal)d, 4);
                return Convert.ToDecimal(raw, Inv);
            }
            if (type == typeof(bool))
            {
                if (raw is long l) return l != 0;
                if (raw is double d) return d != 0;
                if (raw is string s) return s.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "-1" or "on" or "y";
                return Convert.ToBoolean(raw, Inv);
            }
            if (type == typeof(DateTime))
            {
                if (raw is string s) return ParseDate(s);
                if (raw is double d) return DateTime.FromOADate(d);
                if (raw is long l) return l > 100000 ? DateTimeOffset.FromUnixTimeSeconds(l).LocalDateTime : DateTime.FromOADate(l);
            }
        }
        catch { /* falls through to null */ }
        return null;
    }

    public static DateTime? ParseDate(string s)
    {
        s = s.Trim().Trim('#');
        string[] formats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ"];
        if (DateTime.TryParseExact(s, formats, Inv, DateTimeStyles.AllowWhiteSpaces, out var d)) return d;
        if (DateTime.TryParse(s, Culture, DateTimeStyles.AllowWhiteSpaces, out d)) return d;
        if (DateTime.TryParse(s, Inv, DateTimeStyles.AllowWhiteSpaces, out d)) return d;
        return null;
    }

    /// <summary>What to bind as a SQLite parameter for a value in memory.</summary>
    public static object ToDb(object? v) => v switch
    {
        null or DBNull => DBNull.Value,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", Inv) : d.ToString(DateStore, Inv),
        bool b => b ? 1L : 0L,
        decimal m => (double)m,
        int i => (long)i,
        float f => (double)f,
        _ => v,
    };

    /// <summary>Text typed by a person (or read from a file) turned into the field's type. Returns false when it doesn't fit.</summary>
    public static bool TryParse(Type type, string text, out object? value)
    {
        value = null;
        text = text.Trim();
        if (text.Length == 0) return true;
        if (type == typeof(string)) { value = text; return true; }
        if (type == typeof(long))
        {
            if (long.TryParse(text, NumberStyles.Any, Culture, out var l)) { value = l; return true; }
            if (double.TryParse(text, NumberStyles.Any, Culture, out var d) && Math.Abs(d) < 9e18) { value = (long)Math.Round(d); return true; }
            return false;
        }
        if (type == typeof(double))
        {
            bool pct = text.EndsWith('%');
            if (double.TryParse(text.TrimEnd('%'), NumberStyles.Any, Culture, out var d)) { value = pct ? d / 100 : d; return true; }
            if (double.TryParse(text.TrimEnd('%'), NumberStyles.Any, Inv, out d)) { value = pct ? d / 100 : d; return true; }
            return false;
        }
        if (type == typeof(decimal))
        {
            if (decimal.TryParse(text, NumberStyles.Any, Culture, out var m)) { value = m; return true; }
            if (decimal.TryParse(text, NumberStyles.Any, Inv, out m)) { value = m; return true; }
            return false;
        }
        if (type == typeof(bool))
        {
            switch (text.ToLowerInvariant())
            {
                case "yes" or "true" or "1" or "-1" or "on" or "y" or "x": value = true; return true;
                case "no" or "false" or "0" or "off" or "n": value = false; return true;
                default: return false;
            }
        }
        if (type == typeof(DateTime))
        {
            var d = ParseDate(text);
            if (d == null)
            {
                switch (text.ToLowerInvariant())
                {
                    case "today" or "date()": d = DateTime.Today; break;
                    case "now" or "now()": d = DateTime.Now; break;
                }
            }
            value = d;
            return d != null;
        }
        value = text;
        return true;
    }

    /// <summary>A value shown the way its field's format says.</summary>
    public static string Show(FieldDef f, object? v)
    {
        if (v == null || v is DBNull) return "";
        switch (f.Type)
        {
            case FieldType.YesNo:
                bool b = v is bool x ? x : Convert.ToInt64(v, Inv) != 0;
                return f.Format switch { "True/False" => b ? "True" : "False", "On/Off" => b ? "On" : "Off", _ => b ? "Yes" : "No" };
            case FieldType.Currency:
                return FormatNumber(Convert.ToDecimal(v, Inv), f.Format.Length > 0 ? f.Format : "Currency");
            case FieldType.Number:
            case FieldType.AutoNumber:
                return f.Format.Length > 0 ? FormatNumber(Convert.ToDecimal(v, Inv), f.Format) : Convert.ToString(v, Culture) ?? "";
            case FieldType.DateTime:
                return v is DateTime d ? FormatDate(d, f.Format.Length > 0 ? f.Format : (d.TimeOfDay == TimeSpan.Zero ? "Short Date" : "General Date")) : Convert.ToString(v, Culture) ?? "";
            case FieldType.Attachment:
                return $"({Convert.ToInt64(v, Inv)})";
            default:
                return Convert.ToString(v, Culture) ?? "";
        }
    }

    public static string FormatNumber(decimal n, string format) => format switch
    {
        "Currency" => n.ToString("C2", Culture),
        "Euro" => n.ToString("#,##0.00", Culture) + " €",
        "Percent" => (n * 100).ToString("0.##", Culture) + "%",
        "Standard" => n.ToString("N2", Culture),
        "Fixed" => n.ToString("F2", Culture),
        "General Number" or "" => n.ToString("0.############", Culture),
        "Scientific" => ((double)n).ToString("0.00E+00", Culture),
        _ => SafeFormat(n, format),
    };

    private static string SafeFormat(decimal n, string format)
    {
        try { return n.ToString(format, Culture); } catch { return n.ToString(Culture); }
    }

    public static string FormatDate(DateTime d, string format) => format switch
    {
        "Short Date" => d.ToString("d", Culture),
        "Medium Date" => d.ToString("dd-MMM-yy", Culture),
        "Long Date" => d.ToString("D", Culture),
        "General Date" => d.TimeOfDay == TimeSpan.Zero ? d.ToString("d", Culture) : d.ToString("g", Culture),
        "Short Time" => d.ToString("h:mm tt", Culture),
        "Medium Time" => d.ToString("h:mm tt", Culture),
        "Long Time" => d.ToString("h:mm:ss tt", Culture),
        _ => AccessDateFormat(d, format),
    };

    /// <summary>Access-style custom date formats ("mm/dd/yyyy", "mmm yyyy", "dddd") turned into .NET ones.</summary>
    public static string AccessDateFormat(DateTime d, string format)
    {
        try
        {
            string f = format.Replace("nn", "mm_").Replace("mmmm", "MMMM").Replace("mmm", "MMM").Replace("mm", "MM").Replace("MM_", "mm").Replace("mm_", "mm")
                .Replace("AM/PM", "tt").Replace("am/pm", "tt").Replace("hh", "HH");
            if (f.Contains("tt")) f = f.Replace("HH", "hh");
            return d.ToString(f, Culture);
        }
        catch { return d.ToString(Culture); }
    }

    /// <summary>Compares two values for sorting. Empty values sort first, like Access.</summary>
    public static int Compare(object? a, object? b)
    {
        bool an = a == null || a is DBNull, bn = b == null || b is DBNull;
        if (an && bn) return 0;
        if (an) return -1;
        if (bn) return 1;
        return (a, b) switch
        {
            (string x, string y) => string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase),
            (DateTime x, DateTime y) => x.CompareTo(y),
            (bool x, bool y) => x.CompareTo(y),
            _ when IsNumber(a!) && IsNumber(b!) => Convert.ToDecimal(a, Inv).CompareTo(Convert.ToDecimal(b, Inv)),
            _ => string.Compare(Convert.ToString(a, Inv), Convert.ToString(b, Inv), StringComparison.CurrentCultureIgnoreCase),
        };
    }

    public static bool IsNumber(object o) => o is int or long or double or decimal or float or short or byte;

    /// <summary>A default value written in Design view, worked out for a new record.</summary>
    public static object? DefaultFor(FieldDef f, Type type)
    {
        string d = f.DefaultValue.Trim();
        if (f.Type == FieldType.YesNo && d.Length == 0) return false;
        if (d.Length == 0) return null;
        switch (d.ToLowerInvariant())
        {
            case "=date()" or "date()": return DateTime.Today;
            case "=now()" or "now()": return DateTime.Now;
            case "=time()" or "time()": return DateTime.Now;
        }
        if (d.StartsWith('=')) d = d[1..].Trim();
        d = d.Trim('"', '\'');
        return TryParse(type, d, out var v) ? v : null;
    }

    /// <summary>The DEFAULT clause SQLite uses for rows added outside DataHawk's screens (SQL, imports).</summary>
    public static string? SqlDefault(FieldDef f)
    {
        string d = f.DefaultValue.Trim();
        if (f.Type == FieldType.YesNo) return d.Length == 0 ? "0" : (TryParse(typeof(bool), d.Trim('='), out var yb) && yb is true ? "1" : "0");
        if (d.Length == 0) return null;
        switch (d.ToLowerInvariant())
        {
            case "=date()" or "date()": return "(date('now','localtime'))";
            case "=now()" or "now()" or "=time()" or "time()": return "(datetime('now','localtime'))";
        }
        if (d.StartsWith('=')) d = d[1..].Trim();
        d = d.Trim('"', '\'');
        var type = ClrType(f);
        if (!TryParse(type, d, out var v) || v == null) return null;
        var db = ToDb(v);
        return db is string s ? Sql.Str(s) : Convert.ToString(db, Inv);
    }
}

/// <summary>Short, friendly dates in 12-hour time.</summary>
public static class When
{
    public static string Ago(DateTime d)
    {
        var span = DateTime.Now - d;
        if (span.TotalMinutes < 1) return "Just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (d.Date == DateTime.Today) return "Today, " + d.ToString("h:mm tt");
        if (d.Date == DateTime.Today.AddDays(-1)) return "Yesterday, " + d.ToString("h:mm tt");
        if (span.TotalDays < 7) return d.ToString("dddd, h:mm tt");
        return d.Year == DateTime.Today.Year ? d.ToString("MMM d") : d.ToString("MMM d, yyyy");
    }

    public static string Full(DateTime d) => d.ToString("MMMM d, yyyy, h:mm tt");
}
