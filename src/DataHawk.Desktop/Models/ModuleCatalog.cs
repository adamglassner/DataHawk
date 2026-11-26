namespace DataHawk.Models;

/// <summary>
/// Every section of DataHawk. Home, Tables, Relationships and Databases have their own preview pages; everything else
/// uses the generic ComingSoonView built from this data. Add a module here and it appears in the sidebar automatically.
/// </summary>
public static class ModuleCatalog
{
    public static readonly ModuleInfo Home = new()
    {
        Key = "home", Title = "Home", Glyph = Ic.Home, IsComingSoon = false,
        Tagline = "Recent databases, tables you were working in and templates.",
    };

    public static readonly ModuleInfo Tables = new()
    {
        Key = "tables", Title = "Tables", Glyph = Ic.Table, IsComingSoon = false,
        Tagline = "Open tables in Datasheet or Design view, with the Navigation Pane.",
    };

    public static readonly ModuleInfo Relationships = new()
    {
        Key = "relationships", Title = "Relationships", Glyph = Ic.Relationships, IsComingSoon = false,
        Tagline = "See how the tables in a database are linked.",
    };

    public static readonly ModuleInfo Databases = new()
    {
        Key = "databases", Title = "Databases", Glyph = Ic.FolderOpen, IsComingSoon = false,
        Tagline = "Every database you've opened, plus templates to start a new one.",
    };

    public static readonly IReadOnlyList<ModuleInfo> Sidebar =
    [
        Home,
        Tables,
        Relationships,
        Databases,
        new()
        {
            Key = "queries", Title = "Queries", Glyph = Ic.Query,
            Tagline = "Ask questions of your data: filter, join, total and update records.",
            Description = "Build queries in a visual designer by adding tables and dragging fields into a grid, or write SQL. Pick the records you want with criteria, sort them, total them by group, join several tables together, and save the query to use in forms and reports. Action queries add, change or delete many records at once.",
            PrimaryAction = "New query",
            Kpis = ["Saved queries", "Select", "Totals", "Action queries"],
            Columns = ["Query", "Type", "Based on", "Modified"],
            Features =
            [
                "Visual query designer with a field grid",
                "SQL view with syntax highlighting",
                "Criteria, sorting and top values",
                "Joins across several tables",
                "Totals: sum, average, count, min and max",
                "Parameter queries that ask for a value",
                "Crosstab queries",
                "Make-table, append, update and delete queries",
                "Calculated fields and expressions",
                "Query wizard for common questions",
            ],
        },
        new()
        {
            Key = "forms", Title = "Forms", Glyph = Ic.Form,
            Tagline = "Friendly screens for entering and browsing records.",
            Description = "Make a form from any table or query in one click, then arrange text boxes, drop-downs, check boxes, buttons and pictures in Layout or Design view. Show related records in a subform (an order with its lines), and use navigation forms to build a simple app on top of your database.",
            PrimaryAction = "New form",
            Kpis = ["Forms", "Subforms", "Navigation forms"],
            Columns = ["Form", "Record source", "View", "Modified"],
            Features =
            [
                "One-click forms from a table or query",
                "Form wizard",
                "Layout view and Design view",
                "Text boxes, combo boxes, check boxes and buttons",
                "Subforms for related records",
                "Split forms (form and datasheet together)",
                "Navigation forms with tabs",
                "Conditional formatting",
                "Themes that match the Hawk suite",
                "Open a form when the database starts",
            ],
        },
        new()
        {
            Key = "reports", Title = "Reports", Glyph = Ic.Report,
            Tagline = "Printable, grouped summaries of your data.",
            Description = "Turn a table or query into a report with headers, groups, subtotals and grand totals. Lay it out in Design view, add charts, logos and page numbers, preview it before printing, and save it as a PDF (opens in PaperHawk) or send it by email.",
            PrimaryAction = "New report",
            Kpis = ["Reports", "Printed this month", "Saved as PDF"],
            Columns = ["Report", "Record source", "Grouped by", "Modified"],
            Features =
            [
                "One-click reports and a report wizard",
                "Grouping, sorting and totals",
                "Headers and footers for pages and groups",
                "Charts",
                "Labels and envelopes",
                "Print preview",
                "Save as PDF, Excel or GridHawk",
                "Email a report",
            ],
        },
        new()
        {
            Key = "macros", Title = "Macros & code", Glyph = Ic.Macro,
            Tagline = "Automate tasks with macros and VBA-style code.",
            Description = "Put together macros from a list of actions (open a form, run a query, send an email) without writing code, and run them from buttons or events. For more control, write modules in a VBA-compatible language with an editor, debugger and immediate window.",
            PrimaryAction = "New macro",
            Kpis = ["Macros", "Modules", "Data macros"],
            Columns = ["Name", "Type", "Runs when", "Modified"],
            Features =
            [
                "Macro builder with drag-and-drop actions",
                "AutoExec macro on start",
                "Data macros (before change, after insert…)",
                "Event macros on forms and reports",
                "VBA-compatible modules",
                "Code editor with IntelliSense",
                "Debugger and immediate window",
            ],
        },
        new()
        {
            Key = "external", Title = "Import & export", Glyph = Ic.Import,
            Tagline = "Bring data in from other files and databases, and send it out.",
            Description = "Import or link to Excel and GridHawk workbooks, CSV and text files, XML, other DataHawk or Access databases, SQL Server, MySQL, PostgreSQL and SQLite through ODBC. Export tables and queries back to any of them, merge with WriteHawk, and save import steps to run again.",
            PrimaryAction = "Import data",
            Kpis = ["Linked tables", "Saved imports", "Saved exports"],
            Columns = ["Source", "Type", "Last run", "Records"],
            Features =
            [
                "Open Microsoft Access .accdb and .mdb files",
                "Excel (.xlsx) and GridHawk",
                "CSV and text files",
                "XML and JSON",
                "SQL Server, MySQL, PostgreSQL and SQLite (ODBC)",
                "Linked tables that stay up to date",
                "Saved imports and exports",
                "Mail merge with WriteHawk",
            ],
        },
        new()
        {
            Key = "tools", Title = "Database tools", Glyph = Ic.Wrench,
            Tagline = "Compact, repair, document, split and protect a database.",
            Description = "Keep databases healthy and fast: compact and repair them, check table design with the analyzer, print a full description with the documenter, split a database into data and front-end files for sharing, and protect it with a password and encryption.",
            PrimaryAction = "Compact & repair",
            Kpis = ["File size", "Last compacted", "Encrypted"],
            Columns = ["Tool", "Last run", "Result"],
            Features =
            [
                "Compact & repair",
                "Database documenter",
                "Table and performance analyzer",
                "Split database (back end and front end)",
                "Encrypt with a password",
                "Object dependencies",
                "Back up a database",
                "Linked table manager",
            ],
        },
    ];

    public static readonly ModuleInfo Settings = new()
    {
        Key = "settings", Title = "Settings", Glyph = Ic.Settings,
        Tagline = "Appearance, datasheet defaults, file locations and more.",
        Description = "Choose light or dark mode, the datasheet font and gridlines, the default folder for new databases, whether to compact on close, record locking for shared databases, and make DataHawk the default app for .accdb files in Windows.",
        PrimaryAction = "Save",
        Columns = ["Setting", "Value"],
        Features =
        [
            "Light, dark or match Windows",
            "Datasheet font, gridlines and row colors",
            "Default database folder",
            "Compact on close",
            "Record locking for shared databases",
            "Make DataHawk the default app for .accdb",
            "Trusted locations for macros",
            "Keyboard shortcuts",
        ],
    };

    public static IEnumerable<ModuleInfo> All => Sidebar.Append(Settings);

    public static ModuleInfo? Find(string key) => All.FirstOrDefault(m => m.Key == key);

    /// <summary>The section where objects of a kind will be built.</summary>
    public static string KeyFor(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "tables",
        ObjectKind.Query => "queries",
        ObjectKind.Form => "forms",
        ObjectKind.Report => "reports",
        _ => "macros",
    };
}
