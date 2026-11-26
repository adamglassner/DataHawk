using System.Globalization;

namespace DataHawk.Models;

/// <summary>The data types a field can have, the same set Microsoft Access offers.</summary>
public enum FieldType { AutoNumber, ShortText, LongText, Number, Currency, DateTime, YesNo, Hyperlink, Attachment, Lookup }

/// <summary>One column of a table, with the properties Access shows in Design view.</summary>
public sealed class Field
{
    public required string Name { get; init; }
    public required FieldType Type { get; init; }
    public bool PrimaryKey { get; init; }
    public bool Required { get; init; }
    public string Description { get; init; } = "";
    /// <summary>Characters for Short Text, "Long Integer"/"Double" for numbers.</summary>
    public string Size { get; init; } = "";
    public string Format { get; init; } = "";
    public string DefaultValue { get; init; } = "";
    public string ValidationRule { get; init; } = "";
    public string Caption { get; init; } = "";
    /// <summary>For Lookup fields: "Table.Field" the value comes from.</summary>
    public string LookupFrom { get; init; } = "";
    /// <summary>Column width in the datasheet.</summary>
    public double Width { get; init; } = 130;

    public string Indexed => PrimaryKey ? "Yes (No Duplicates)" : Type == FieldType.Lookup || Name.EndsWith("ID", StringComparison.Ordinal) ? "Yes (Duplicates OK)" : "No";
    public bool IsNumeric => Type is FieldType.AutoNumber or FieldType.Number or FieldType.Currency || (Type == FieldType.Lookup && LookupIsNumber);
    public bool LookupIsNumber { get; init; } = true;

    public string TypeText => Type switch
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

    public string Glyph => Type switch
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
        FieldType.AutoNumber or FieldType.Lookup => "Long Integer",
        FieldType.ShortText => "255",
        FieldType.Number => "Long Integer",
        _ => "",
    };

    public string FormatText => Format.Length > 0 ? Format : Type switch
    {
        FieldType.Currency => "Currency",
        FieldType.DateTime => "Short Date",
        FieldType.YesNo => "Yes/No",
        _ => "",
    };
}

/// <summary>A table: its fields and its records. Values are int, decimal, double, string, DateTime, bool or null.</summary>
public sealed class DbTable
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public required Field[] Fields { get; init; }
    public required object?[][] Rows { get; init; }
    public DateTime Modified { get; init; }
    public Database Database { get; internal set; } = null!;

    public int RecordCount => Rows.Length;
    public int KeyIndex => Array.FindIndex(Fields, f => f.PrimaryKey);
    public Field? Key => KeyIndex >= 0 ? Fields[KeyIndex] : null;
    public int IndexOf(string field) => Array.FindIndex(Fields, f => f.Name == field);
    public string RecordCountText => RecordCount == 1 ? "1 record" : $"{RecordCount} records";
}

public enum ObjectKind { Table, Query, Form, Report, Macro, Module }

/// <summary>A query, form, report, macro or module. Only listed in the preview; opening them is coming soon.</summary>
public sealed record DbObject(ObjectKind Kind, string Name, string Description, string Source = "");

/// <summary>A one-to-many relationship: one record in the primary table, many in the related table.</summary>
public sealed record Relationship(string PrimaryTable, string PrimaryField, string RelatedTable, string RelatedField,
    bool EnforceIntegrity = true, bool CascadeUpdate = true, bool CascadeDelete = false);

public sealed class Database
{
    public required string FileName { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Color { get; init; }
    public string Folder { get; init; } = "Documents";
    public required double SizeKb { get; init; }
    public required DateTime Created { get; init; }
    public required DateTime Modified { get; init; }
    public DateTime LastOpened { get; init; }
    public bool Starred { get; init; }
    public bool Shared { get; init; }
    public string Template { get; init; } = "";
    public required DbTable[] Tables { get; init; }
    public DbObject[] Objects { get; init; } = [];
    public Relationship[] Relationships { get; init; } = [];
    /// <summary>Where each table sits in the relationships diagram (top-left corner).</summary>
    public Dictionary<string, (double X, double Y)> Diagram { get; init; } = [];
    /// <summary>The table that opens first.</summary>
    public string StartTable { get; init; } = "";

    public IEnumerable<DbObject> ObjectsOf(ObjectKind kind) => Objects.Where(o => o.Kind == kind);
    public int RecordCount => Tables.Sum(t => t.RecordCount);
    public DbTable? Table(string name) => Tables.FirstOrDefault(t => t.Name == name);
    public DbTable First => Table(StartTable) ?? Tables[0];
    public string SizeText => SizeKb >= 1024 ? $"{SizeKb / 1024:0.0} MB" : $"{SizeKb:0} KB";
    public string TablesText => Tables.Length == 1 ? "1 table" : $"{Tables.Length} tables";

    internal Database Link()
    {
        foreach (var t in Tables) t.Database = this;
        return this;
    }
}

/// <summary>Turns stored values into the text a datasheet shows, like Access does with its default formats.</summary>
public static class Values
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static string Show(Field f, object? v)
    {
        if (v == null) return "";
        return f.Type switch
        {
            FieldType.Currency => Convert.ToDecimal(v, Us).ToString("$#,##0.00", Us),
            FieldType.DateTime when v is DateTime d => f.Format == "General Date" ? d.ToString("M/d/yyyy h:mm tt", Us) : d.ToString("M/d/yyyy", Us),
            FieldType.YesNo => v is true ? "Yes" : "No",
            FieldType.Attachment => v is int n && n > 0 ? $"({n})" : "(0)",
            FieldType.Number when f.Format == "Percent" => Convert.ToDouble(v, Us).ToString("0%", Us),
            FieldType.Number when f.Format.StartsWith('#') => Convert.ToDecimal(v, Us).ToString(f.Format, Us),
            FieldType.Number when v is double x => x.ToString("0.##", Us),
            _ => Convert.ToString(v, Us) ?? "",
        };
    }

    /// <summary>Compares two values of the same field for sorting. Empty values sort first, like Access.</summary>
    public static int Compare(object? a, object? b)
    {
        if (a == null && b == null) return 0;
        if (a == null) return -1;
        if (b == null) return 1;
        return (a, b) switch
        {
            (string x, string y) => string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase),
            (DateTime x, DateTime y) => x.CompareTo(y),
            (bool x, bool y) => x.CompareTo(y),
            _ when IsNumber(a) && IsNumber(b) => Convert.ToDecimal(a, Us).CompareTo(Convert.ToDecimal(b, Us)),
            _ => string.Compare(Convert.ToString(a, Us), Convert.ToString(b, Us), StringComparison.CurrentCultureIgnoreCase),
        };
    }

    private static bool IsNumber(object o) => o is int or long or double or decimal or float;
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
