namespace DataHawk.Models;

/// <summary>Every section of DataHawk, in sidebar order.</summary>
public static class ModuleCatalog
{
    public static readonly ModuleInfo Home = new() { Key = "home", Title = "Home", Glyph = Ic.Home, NeedsDatabase = false, Tagline = "The open database at a glance, recent databases and templates." };
    public static readonly ModuleInfo Workspace = new() { Key = "workspace", Title = "Workspace", Glyph = Ic.Table, Tagline = "The Navigation Pane and the tables, queries, forms and reports you have open." };
    public static readonly ModuleInfo Relationships = new() { Key = "relationships", Title = "Relationships", Glyph = Ic.Relationships, Tagline = "How the tables are linked, with referential integrity and cascades." };
    public static readonly ModuleInfo Queries = new() { Key = "queries", Title = "Queries", Glyph = Ic.Query, Kind = ObjectKind.Query, Tagline = "Ask questions of your data: filter, join, total, crosstab and change records." };
    public static readonly ModuleInfo Forms = new() { Key = "forms", Title = "Forms", Glyph = Ic.Form, Kind = ObjectKind.Form, Tagline = "Screens for entering and browsing records." };
    public static readonly ModuleInfo Reports = new() { Key = "reports", Title = "Reports", Glyph = Ic.Report, Kind = ObjectKind.Report, Tagline = "Printable, grouped and totalled views of your data, as PDF or paper." };
    public static readonly ModuleInfo Macros = new() { Key = "macros", Title = "Macros", Glyph = Ic.Macro, Kind = ObjectKind.Macro, Tagline = "Automate steps without code, and data macros that run when records change." };
    public static readonly ModuleInfo Modules = new() { Key = "modules", Title = "Modules", Glyph = Ic.Code, Kind = ObjectKind.Module, Tagline = "HawkBasic code: functions for queries and forms, and Subs to automate anything." };
    public static readonly ModuleInfo External = new() { Key = "external", Title = "External Data", Glyph = Ic.Import, Tagline = "Import, export, link to other databases and mail merge." };
    public static readonly ModuleInfo DbTools = new() { Key = "tools", Title = "Database Tools", Glyph = Ic.Wrench, Tagline = "Compact and repair, encrypt, back up, split, analyze and document." };
    public static readonly ModuleInfo Databases = new() { Key = "databases", Title = "Databases", Glyph = Ic.FolderOpen, NeedsDatabase = false, Tagline = "Every database you've opened, and templates to start a new one." };
    public static readonly ModuleInfo Settings = new() { Key = "settings", Title = "Settings", Glyph = Ic.Settings, NeedsDatabase = false, Tagline = "Theme, datasheets, trust and file options." };

    public static readonly IReadOnlyList<ModuleInfo> Sidebar = [Home, Workspace, Relationships, Queries, Forms, Reports, Macros, Modules, External, DbTools, Databases];

    public static ModuleInfo? Find(string key) =>
        key == Settings.Key ? Settings : key is "tables" ? Workspace : Sidebar.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

    public static ModuleInfo? For(ObjectKind kind) => kind switch
    {
        ObjectKind.Query => Queries,
        ObjectKind.Form => Forms,
        ObjectKind.Report => Reports,
        ObjectKind.Macro => Macros,
        ObjectKind.Module => Modules,
        _ => Workspace,
    };
}
