<p align="center"><img src="assets/datahawk-256.png" width="128" alt="DataHawk icon"></p>

# DataHawk

A free desktop database app for Windows from **Bytehawk Studio**, part of the Hawk suite. It does the job of Microsoft Access: tables, queries, forms, reports, relationships and macros in one file. It uses Bytehawk's Hawkline look (the same left sidebar as Guardrail EHS, WillowWallet, NoteHawk, PlanHawk and PaperHawk).

> **Preview (0.1.0):** this is the shell. Four sample databases open in the Tables workspace and the Relationships diagram. Creating and opening your own databases, editing records, queries, forms, reports and macros are marked **coming soon**.

## What works in the preview

- **Tables:** laid out like Access. The Navigation Pane on the left lists every table, query, form, report, macro and module (grouped by type, with search and collapsible groups; hide it with F11). Open tables as tabs. Datasheet view shows the records with key and type-aware columns (check boxes, currency, dates, links, attachments), a record selector and the new-record row.
- **Record navigator:** first, previous, next and last record (also Up/Down, Page Up/Page Down, Ctrl+Home/Ctrl+End), "Record 3 of 16", a Filtered/No Filter indicator and **Search this table**, which filters as you type.
- **Sorting:** click a column heading to sort A to Z, again for Z to A, or use the toolbar's sort buttons. Remove sort puts the records back in their original order.
- **Design view:** every field with its data type and description, and the field properties (size, format, default value, validation rule, required, indexed, lookup row source) for the selected field.
- **Table details:** record and field counts, the primary key, the table's relationships, which queries, forms and reports use it, and every value of the current record.
- **Relationships:** each table as a box with its fields, joined by one-to-many lines (1 to ∞). Drag tables around, click a line or a card to highlight it, double-click a title to open the table, and reset the layout.
- **Databases:** every sample database with filters (opened this week, starred, shared), plus templates for new databases.
- **Home:** recent databases with a preview of their data, recently changed tables, queries, forms and reports, and templates.
- Light and dark mode.

## Sample databases

| Database | Tables | Relationships |
|---|---|---|
| Maple Street Books | Customers, Books, Suppliers, Orders, Order Details | 4 |
| Riverside Volunteers | Volunteers, Events, Shifts | 2 |
| Home Inventory | Rooms, Items, Warranties | 2 |
| Fleet Maintenance | Vehicles, Drivers, Service Records | 2 |

The people, companies and numbers are made up.

## Planned

- Create, open and save databases, including Microsoft Access `.accdb` and `.mdb` files
- Add, edit and delete records; design tables; set primary keys and indexes
- Create and edit relationships with referential integrity
- Queries: visual designer, SQL view, totals, joins, parameters, crosstab and action queries
- Forms and reports with layout and design views, subforms, grouping, charts and print preview
- Macros and VBA-compatible modules
- Import and export: Excel and GridHawk, CSV, XML, JSON, ODBC databases (SQL Server, MySQL, PostgreSQL, SQLite)
- Compact & repair, documenter, split database, encryption

## Run it

- **Installer:** `DataHawk-<version>-Setup.exe` from Releases (or through the Bytehawk Studio Launcher).
- **From source:** install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then double-click `run.bat`.
- **Build the exe, zip and installer:** `.\build.ps1` (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Project layout

| Path | What |
|---|---|
| `src/DataHawk.Desktop` | WPF (.NET 8) app |
| `src/DataHawk.Desktop/Models/Database.cs` | databases, tables, fields, relationships and how values are shown |
| `src/DataHawk.Desktop/Models/SampleDatabases.cs` | the four sample databases |
| `src/DataHawk.Desktop/Models/ModuleCatalog.cs` | every sidebar section and its planned features |
| `src/DataHawk.Desktop/Views/WorkspaceView.cs` | the Tables workspace (Navigation Pane, tabs, Datasheet and Design view) |
| `src/DataHawk.Desktop/Views/RelationshipsView.cs` | the Relationships diagram |
| `tools/make_icon.py` | draws the app icon |
| `tools/make_icon_font.py` | builds the icon font from Fluent UI System Icons (MIT) |
| `installer/DataHawk.iss` | Inno Setup installer |

Releasing: bump `<Version>` in the .csproj and push to `main`; CI builds, self-tests, test-installs and publishes the GitHub Release.

© 2026 Bytehawk Studio. MIT License.
