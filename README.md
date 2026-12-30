<p align="center"><img src="assets/datahawk-256.png" width="128" alt="DataHawk icon"></p>

# DataHawk

A free desktop database app for Windows from **Bytehawk Studio**, part of the Hawk suite. It does the job of Microsoft Access: tables, queries, forms, reports, relationships and macros in one file. It uses Bytehawk's Hawkline look (the same left sidebar as Guardrail EHS, WillowWallet, NoteHawk, PlanHawk and PaperHawk).

Databases are single **`.dhdb`** files (SQLite inside, encrypted with SQLCipher when they have a password), so they're yours to copy, back up and open with other tools.

## What it does

- **Databases:** blank, or from templates (Contacts, Orders, Events, Asset tracking, Fleet maintenance, Tasks & issues, Students, Recipes) with sample records. Opens `.dhdb`, `.db` and `.sqlite` files and converts Access `.accdb`/`.mdb` databases.
- **Workspace:** the Navigation Pane (every object, search, right-click to open, design, rename, copy, delete, export, describe, see dependencies) and tabs for everything open.
- **Tables:** Datasheet view (edit in place, saved when you leave the record; lookups, value lists, check boxes, attachments; sort, filter by selection, search, find and replace, totals, freeze and hide fields) and Design view (data types and every field property: size, format, caption, default, validation rule and text, required, indexed, lookups).
- **Relationships:** drag a field onto another table to relate them, with referential integrity, cascade update and cascade delete.
- **Queries:** the designer (joins, criteria, sorting, totals, top values), SQL view, crosstab, parameter queries, make-table, append, update and delete queries, Access-style SQL and functions, and wizards (simple, find duplicates, find unmatched, crosstab).
- **Forms:** one-record, multiple-item, datasheet and split forms with drop-downs, check boxes, buttons, subforms and conditional highlighting; Layout view; a Form Wizard.
- **Reports:** tabular, columnar, summary and label reports with groups, totals, a chart and page numbers; Print Preview, print and PDF; a Report Wizard.
- **Macros:** the macro builder, AutoExec, and data macros that run when records change.
- **Modules:** HawkBasic, a VBA-style language with `DoCmd`, `CurrentDb` recordsets, `DLookup`/`DCount`/`DSum`, `MsgBox` and `Me!Field`; an editor with highlighting and the Immediate window.
- **External Data:** import Excel, CSV, JSON, XML, DataHawk/SQLite, Access and ODBC; link tables; export to Excel, CSV, JSON, XML, HTML, PDF or another database; saved imports/exports; mail merge.
- **Database Tools:** Compact & Repair, back up, encrypt, split database, Analyze Table, Analyze Performance, Database Documenter, Run SQL.
- Light and dark mode.

Importing Access files needs the free Microsoft Access Database Engine; ODBC needs the database's ODBC driver.

## Run it

- **Installer:** `DataHawk-<version>-Setup.exe` from Releases (or through the Bytehawk Studio Launcher).
- **From source:** install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then double-click `run.bat`.
- **Build the exe, zip and installer:** `.\build.ps1` (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Project layout

| Path | What |
|---|---|
| `src/DataHawk.Desktop` | WPF (.NET 8) app |
| `Models/Schema.cs`, `Models/Definitions.cs` | fields, tables, relationships, and saved queries, forms, reports and macros |
| `Models/Templates.cs` | the template databases |
| `Services/Db.cs`, `Services/TableData.cs` | `.dhdb` files, table design changes, records and validation |
| `Services/Queries.cs`, `Services/AccessSql.cs`, `Services/SqlFunctions.cs` | queries and Access SQL |
| `Services/Basic*.cs` | the HawkBasic language |
| `Services/Macros.cs`, `Services/Reports.cs`, `Services/ImportExport.cs`, `Services/Tools.cs` | macros, reports and PDF, import/export, database tools |
| `Views/Editors` | the table, query, form, report, macro and module editors |
| `Views/*View.cs` | pages: Home, Workspace, Relationships, External Data, Database Tools, Settings… |
| `Services/SelfTest.cs` | the CI self-test (`DataHawk.exe --self-test out.txt`) |
| `tools/make_icon_font.py` | builds the icon font from Fluent UI System Icons (MIT) |
| `installer/DataHawk.iss` | Inno Setup installer (with the `.dhdb` file type) |

Releasing: bump `<Version>` in the .csproj and push to `main`; CI builds, self-tests, test-installs and publishes the GitHub Release.

© 2026 Bytehawk Studio. MIT License.
