using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataHawk.Models;

/// <summary>Reading and writing object definitions (queries, forms, reports, macros) as JSON.</summary>
public static class Defs
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    public static T Read<T>(string? json) where T : new()
    {
        if (string.IsNullOrWhiteSpace(json)) return new T();
        try { return JsonSerializer.Deserialize<T>(json, Json) ?? new T(); }
        catch { return new T(); }
    }
}

// ===== Queries =====

public enum QueryType { Select, Totals, Crosstab, MakeTable, Append, Update, Delete }

public sealed class QueryDef
{
    public QueryType Type { get; set; } = QueryType.Select;
    /// <summary>True when the query was written in SQL view (then <see cref="Sql"/> is what runs).</summary>
    public bool SqlMode { get; set; }
    public string Sql { get; set; } = "";
    public List<QueryTable> Tables { get; set; } = [];
    public List<QueryJoin> Joins { get; set; } = [];
    public List<QueryColumn> Columns { get; set; } = [];
    /// <summary>Top values (0 = all).</summary>
    public int Top { get; set; }
    public bool Distinct { get; set; }
    /// <summary>Make-table and append queries: the table to write to.</summary>
    public string Target { get; set; } = "";
}

public sealed class QueryTable
{
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class QueryJoin
{
    public string Left { get; set; } = "";
    public string LeftField { get; set; } = "";
    public string Right { get; set; } = "";
    public string RightField { get; set; } = "";
    /// <summary>"Inner", "Left" (all records from Left) or "Right" (all records from Right).</summary>
    public string Kind { get; set; } = "Inner";
}

public sealed class QueryColumn
{
    /// <summary>A field name, "*", or an expression ("Total: [Price]*[Quantity]").</summary>
    public string Field { get; set; } = "";
    public string Table { get; set; } = "";
    /// <summary>"", "Ascending" or "Descending".</summary>
    public string Sort { get; set; } = "";
    public bool Show { get; set; } = true;
    public string Criteria { get; set; } = "";
    public string Or { get; set; } = "";
    /// <summary>Totals queries: "Group By", "Sum", "Avg", "Count", "Min", "Max", "First", "Last", "Expression", "Where".</summary>
    public string Total { get; set; } = "Group By";
    /// <summary>Update queries: the new value.</summary>
    public string UpdateTo { get; set; } = "";
    /// <summary>Crosstab queries: "Row Heading", "Column Heading", "Value" or "".</summary>
    public string Crosstab { get; set; } = "";
    /// <summary>Append queries: the field to append to.</summary>
    public string AppendTo { get; set; } = "";

    public QueryColumn Clone() => (QueryColumn)MemberwiseClone();
}

// ===== Forms =====

public sealed class FormDef
{
    public string RecordSource { get; set; } = "";
    /// <summary>"Columnar", "Tabular", "Datasheet" or "Split".</summary>
    public string Layout { get; set; } = "Columnar";
    public string Title { get; set; } = "";
    public List<FormControl> Controls { get; set; } = [];
    public double Width { get; set; } = 640;
    public double Height { get; set; } = 420;
    public bool AllowEdits { get; set; } = true;
    public bool AllowAdditions { get; set; } = true;
    public bool AllowDeletions { get; set; } = true;
    /// <summary>Macro (or "=Function()" in a module) run when the form opens.</summary>
    public string OnOpen { get; set; } = "";
    /// <summary>Accent color for the header ("" = the theme's).</summary>
    public string Color { get; set; } = "";
}

public sealed class FormControl
{
    /// <summary>"Label", "TextBox", "ComboBox", "CheckBox", "Button", "Subform" or "Line".</summary>
    public string Kind { get; set; } = "TextBox";
    public string Name { get; set; } = "";
    public string Field { get; set; } = "";
    public string Caption { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 200;
    public double H { get; set; } = 30;
    public double FontSize { get; set; } = 13;
    public bool Bold { get; set; }
    public bool Locked { get; set; }
    /// <summary>Buttons: a macro name, or "=Function()" to call a module function.</summary>
    public string OnClick { get; set; } = "";
    /// <summary>Subforms: the related table or query, and the fields that link it to this form's record.</summary>
    public string SubformSource { get; set; } = "";
    public string LinkMasterField { get; set; } = "";
    public string LinkChildField { get; set; } = "";
    /// <summary>Conditional formatting: a criteria like "&lt; 3" (on the control's own value) and the color to use.</summary>
    public string HighlightWhen { get; set; } = "";
    public string HighlightColor { get; set; } = "#C2410C";

    public FormControl Clone() => (FormControl)MemberwiseClone();
}

// ===== Reports =====

public sealed class ReportDef
{
    public string RecordSource { get; set; } = "";
    /// <summary>"Tabular", "Columnar", "Labels" or "Summary".</summary>
    public string Kind { get; set; } = "Tabular";
    public string Title { get; set; } = "";
    public List<ReportColumn> Columns { get; set; } = [];
    public List<string> GroupBy { get; set; } = [];
    public List<ReportSort> Sort { get; set; } = [];
    public bool Landscape { get; set; }
    public bool ShowDate { get; set; } = true;
    public bool ShowPageNumbers { get; set; } = true;
    public bool GroupTotals { get; set; } = true;
    public bool GrandTotals { get; set; } = true;
    public string Footer { get; set; } = "";
    public double FontSize { get; set; } = 10;
    /// <summary>Labels: how many across, how tall, and the text with {Field} placeholders.</summary>
    public int LabelColumns { get; set; } = 3;
    public double LabelHeight { get; set; } = 96;
    public string LabelTemplate { get; set; } = "";
    public ReportChart? Chart { get; set; }
    /// <summary>Accent color ("" = DataHawk teal).</summary>
    public string Color { get; set; } = "";
}

public sealed class ReportColumn
{
    public string Field { get; set; } = "";
    public string Caption { get; set; } = "";
    /// <summary>Relative width.</summary>
    public double Width { get; set; } = 1;
    /// <summary>"None", "Sum", "Average", "Count", "Min" or "Max".</summary>
    public string Total { get; set; } = "None";
}

public sealed class ReportSort
{
    public string Field { get; set; } = "";
    public bool Descending { get; set; }
}

public sealed class ReportChart
{
    public string Category { get; set; } = "";
    public string Value { get; set; } = "";
    /// <summary>"Sum", "Count", "Average", "Min" or "Max".</summary>
    public string Aggregate { get; set; } = "Sum";
    public string Title { get; set; } = "";
}

// ===== Macros =====

public sealed class MacroDef
{
    public List<MacroAction> Actions { get; set; } = [];
    /// <summary>Data macros: the table and event ("AfterInsert", "AfterUpdate" or "AfterDelete"). Empty for ordinary macros.</summary>
    public string DataTable { get; set; } = "";
    public string DataEvent { get; set; } = "";
    public bool IsDataMacro => DataTable.Length > 0 && DataEvent.Length > 0;
}

public sealed class MacroAction
{
    public string Action { get; set; } = "";
    public Dictionary<string, string> Args { get; set; } = [];
    /// <summary>Only run the action when this is true (an expression like "DCount('*','Orders') > 10").</summary>
    public string Condition { get; set; } = "";
    public string Comment { get; set; } = "";

    public string Arg(string name) => Args.TryGetValue(name, out var v) ? v : "";
    public MacroAction Clone() => new() { Action = Action, Args = new Dictionary<string, string>(Args), Condition = Condition, Comment = Comment };
}

// ===== Import, export and links =====

/// <summary>A saved import or export, so it can be run again.</summary>
public sealed class TransferSpec
{
    public string Name { get; set; } = "";
    /// <summary>"Import" or "Export".</summary>
    public string Direction { get; set; } = "Import";
    /// <summary>"CSV", "Excel", "JSON", "XML", "HTML", "Access", "ODBC" or "DataHawk".</summary>
    public string Format { get; set; } = "CSV";
    /// <summary>File path or ODBC connection string.</summary>
    public string Source { get; set; } = "";
    /// <summary>Source table or sheet (imports) / table or query (exports).</summary>
    public string Object { get; set; } = "";
    /// <summary>Imports: the table to create or append to.</summary>
    public string Target { get; set; } = "";
    public bool Append { get; set; }
    public bool FirstRowHasNames { get; set; } = true;
    public string Delimiter { get; set; } = ",";
    public DateTime LastRun { get; set; }
    public long LastCount { get; set; }
}

/// <summary>A linked table. DataHawk and SQLite databases are attached and stay live; other sources are copied in and
/// refreshed from the source when the database opens or on Refresh.</summary>
public sealed class TableLink
{
    /// <summary>"DataHawk" (live, attached), "ODBC", "CSV", "Excel" or "Access" (refreshed copies).</summary>
    public string Kind { get; set; } = "DataHawk";
    public string Source { get; set; } = "";
    public string SourceTable { get; set; } = "";
    public string LocalName { get; set; } = "";
    /// <summary>Attached databases: the schema alias.</summary>
    public string Alias { get; set; } = "";
    public bool RefreshOnOpen { get; set; } = true;
    public DateTime LastRefreshed { get; set; }
    /// <summary>True for the back-end of a split database.</summary>
    public bool IsBackEnd { get; set; }
}
