# Changelog

## 0.2.0 (2026-12-30)

DataHawk is now a working database app. Everything that was marked coming soon is built.

- **Databases**: create blank databases or from eight templates (Contacts, Orders, Events, Asset tracking, Fleet maintenance, Tasks & issues, Students, Recipes) with sample records, queries, forms, reports, macros and code. Databases are single `.dhdb` files (SQLite inside); DataHawk also opens `.db`/`.sqlite` files and converts Access `.accdb`/`.mdb` databases. Recent and pinned databases, drag a file onto the window to open it, and double-click `.dhdb` files in Explorer.
- **Tables**: Datasheet view with editing that saves as you leave a record, typed cells, drop-downs for lookups and value lists, check boxes, attachments, the record navigator, sorting, filter by selection, search, find and replace, totals, hiding and freezing fields. Design view with every field property: data types, field size, format, caption, default value, validation rule and text, required, indexed, value lists and lookups. Changing the design keeps your records.
- **Relationships**: drag a field onto another table to relate them; referential integrity, cascade update and cascade delete, enforced by the database.
- **Queries**: the query designer (tables, joins, criteria, or-criteria, sorting, show/hide, top values, unique values), SQL view with highlighting, totals, crosstab, parameter queries, make-table, append, update and delete queries, Access SQL (`#dates#`, `Like "A*"`, `IIf`, `Nz`, `Format`, `DateAdd`…), saved queries usable like tables, and a Query Wizard (simple, find duplicates, find unmatched, crosstab).
- **Forms**: columnar, tabular, datasheet and split forms; text boxes, drop-downs, check boxes, buttons that run macros or code, subforms linked to the record, conditional highlighting; Layout view to move, resize, add and set up controls; a Form Wizard.
- **Reports**: tabular, columnar, summary and mailing-label reports with grouping, sorting, group and grand totals, a bar chart, page setup, Print Preview with zoom, printing and Save as PDF; a Report Wizard.
- **Macros**: the macro builder (open objects, run SQL, messages, run code, export, import, conditions, comments), AutoExec when a database opens (with trust settings), and data macros that run when records are added, changed or deleted.
- **Modules**: HawkBasic, a VBA-style language (Sub, Function, Dim, If, For, Do, Select Case, On Error, MsgBox, InputBox, DLookup/DCount/DSum…, DoCmd, CurrentDb recordsets, Me!Field in forms), an editor with highlighting and an Immediate window.
- **External Data**: import from Excel, CSV/text, JSON, XML, other DataHawk/SQLite databases, Access and ODBC; link to other databases (live) or files (refreshing copies) with the Linked Table Manager; export to Excel, CSV, text, JSON, XML, HTML, PDF and DataHawk; saved imports and exports; mail merge into Word, HTML or text templates.
- **Database Tools**: Compact & Repair, back up, encrypt with a password (AES-256), split into front and back ends, Analyze Table, Analyze Performance, the Database Documenter, object dependencies and Run SQL.
- **Settings**: theme, datasheet text size, gridlines and shading, confirmations, AutoExec trust and trusted folders, default folder, reopen last database, compact on close and shared (multi-user) databases.

## 0.1.0 (2026-11-26)

First preview: the DataHawk shell in Bytehawk's Hawkline style.

- Hawkline sidebar: New database, search, Home, Tables, Relationships, Databases, Queries, Forms, Reports, Macros & code, Import & export, Database tools, a list of recent databases, light/dark mode and Settings.
- Tables: an Access-style workspace with the Navigation Pane (tables, queries, forms, reports, macros and modules, with search and collapsible groups), tables open as tabs, Datasheet view with a record navigator and search, sorting by any column, Design view with field properties, and a table details panel.
- Relationships: tables as boxes joined by one-to-many lines; drag them around, highlight a relationship, open a table and reset the layout.
- Databases: every database with filters, and templates for new databases.
- Home: recent databases, recently changed tables, queries, forms and reports, and templates.
- Four sample databases (a bookshop, a volunteer group, a home inventory and a fleet maintenance log). Creating databases, editing records, queries, forms, reports and macros are marked coming soon.
