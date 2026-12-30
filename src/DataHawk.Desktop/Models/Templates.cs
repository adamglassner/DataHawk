using System.IO;
using DataHawk.Services;

namespace DataHawk.Models;

/// <summary>A starting point for a new database: its tables, relationships, queries, forms, reports, macros and
/// modules, with sample records when wanted.</summary>
public sealed class Template
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Glyph { get; init; }
    public string Color { get; init; } = "#0E7C86";
    public string SampleName { get; init; } = "";
    internal Action<DhDatabase, bool>? Build { get; init; }
}

public static class Templates
{
    // ===== Small builders =====

    private static FieldDef Id(string name, string d = "Unique number for each record") => new() { Name = name, Type = FieldType.AutoNumber, PrimaryKey = true, Description = d, Width = 90 };
    private static FieldDef Text(string name, string d = "", int size = 255, double width = 0, bool required = false, string values = "") =>
        new() { Name = name, Type = FieldType.ShortText, Description = d, Size = size.ToString(), Width = width, Required = required, ValueList = values };
    private static FieldDef Long(string name, string d = "", double width = 0) => new() { Name = name, Type = FieldType.LongText, Description = d, Width = width };
    private static FieldDef Num(string name, string d = "", string size = "Long Integer", string def = "", string rule = "", string format = "", double width = 0) =>
        new() { Name = name, Type = FieldType.Number, Description = d, Size = size, DefaultValue = def, ValidationRule = rule, Format = format, Width = width };
    private static FieldDef Money(string name, string d = "", string rule = ">=0") => new() { Name = name, Type = FieldType.Currency, Description = d, ValidationRule = rule, ValidationText = rule == ">=0" ? $"{name} can't be negative." : "" };
    private static FieldDef Date(string name, string d = "", string def = "", bool required = false, string format = "", string rule = "", string ruleText = "") =>
        new() { Name = name, Type = FieldType.DateTime, Description = d, DefaultValue = def, Required = required, Format = format, ValidationRule = rule, ValidationText = ruleText };
    private static FieldDef YesNo(string name, string d = "", string def = "No") => new() { Name = name, Type = FieldType.YesNo, Description = d, DefaultValue = def };
    private static FieldDef Link(string name, string d = "") => new() { Name = name, Type = FieldType.Hyperlink, Description = d };
    private static FieldDef Files(string name, string d = "") => new() { Name = name, Type = FieldType.Attachment, Description = d };
    private static FieldDef Look(string name, string from, string d = "") => new() { Name = name, Type = FieldType.Lookup, LookupFrom = from, Description = d, Required = true, Indexed = true };

    private static void Table(DhDatabase db, string name, string description, params FieldDef[] fields) =>
        db.CreateTable(new TableDef { Name = name, Description = description, Fields = fields.ToList() });

    private static void Rows(DhDatabase db, string table, object?[][] rows)
    {
        var t = db.Table(table)!;
        using var tx = db.Begin();
        using var cmd = db.Command($"INSERT INTO {t.Q} ({string.Join(", ", t.Fields.Select(f => Sql.Q(f.Name)))}) VALUES ({string.Join(", ", t.Fields.Select((_, i) => "@v" + i))})");
        for (int i = 0; i < t.Fields.Count; i++) cmd.Parameters.AddWithValue("@v" + i, DBNull.Value);
        foreach (var r in rows)
        {
            for (int i = 0; i < t.Fields.Count; i++)
            {
                object? v = i < r.Length ? r[i] : null;
                if (v == null && t.Fields[i].Type == FieldType.YesNo) v = false;
                if (v == null && t.Fields[i].Type == FieldType.Attachment) v = 0L;
                cmd.Parameters["@v" + i].Value = Values.ToDb(v);
            }
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void Rel(DhDatabase db, string one, string oneField, string many, string manyField, bool cascadeDelete = false) =>
        db.AddRelationship(new Relationship { PrimaryTable = one, PrimaryField = oneField, RelatedTable = many, RelatedField = manyField, EnforceIntegrity = true, CascadeUpdate = true, CascadeDelete = cascadeDelete });

    private static QueryColumn C(string table, string field, string sort = "", string criteria = "", bool show = true, string total = "Group By", string update = "", string crosstab = "") =>
        new() { Table = table, Field = field, Sort = sort, Criteria = criteria, Show = show, Total = total, UpdateTo = update, Crosstab = crosstab };

    private static QueryDef Designer(QueryType type, string[] tables, (string L, string LF, string R, string RF)[] joins, params QueryColumn[] columns) => new()
    {
        Type = type,
        Tables = tables.Select((t, i) => new QueryTable { Name = t, X = 20 + i * 210, Y = 16 + i % 2 * 24 }).ToList(),
        Joins = joins.Select(j => new QueryJoin { Left = j.L, LeftField = j.LF, Right = j.R, RightField = j.RF }).ToList(),
        Columns = columns.ToList(),
    };

    private static void Query(DhDatabase db, string name, string description, QueryDef q) => db.SaveObject(ObjectKind.Query, name, Defs.Write(q), description);
    private static void SqlQuery(DhDatabase db, string name, string description, string sql, QueryType type = QueryType.Select) =>
        db.SaveObject(ObjectKind.Query, name, Defs.Write(new QueryDef { SqlMode = true, Sql = sql, Type = type }), description);
    private static void Form(DhDatabase db, string name, string description, FormDef f) => db.SaveObject(ObjectKind.Form, name, Defs.Write(f), description);
    private static void Report(DhDatabase db, string name, string description, ReportDef r) => db.SaveObject(ObjectKind.Report, name, Defs.Write(r), description);
    private static void Macro(DhDatabase db, string name, string description, MacroDef m) => db.SaveObject(ObjectKind.Macro, name, Defs.Write(m), description);
    private static void Module(DhDatabase db, string name, string description, string code) => db.SaveObject(ObjectKind.Module, name, code.Replace("\r\n", "\n").Trim() + "\n", description);

    private static MacroAction Act(string action, params (string Key, string Value)[] args) => new() { Action = action, Args = args.ToDictionary(a => a.Key, a => a.Value) };

    private static ReportColumn RC(string field, double width = 1, string total = "None", string caption = "") => new() { Field = field, Width = width, Total = total, Caption = caption };

    // ===== The templates =====

    public static readonly Template[] All =
    [
        new() { Name = "Blank database", Description = "Start from nothing and add your own tables.", Glyph = Ic.Database },
        new() { Name = "Contacts", Description = "People, companies, phone numbers, birthdays and notes, with a phone list and mailing labels.", Glyph = Ic.ContactCard, Color = "#2563EB", SampleName = "Contacts", Build = Contacts },
        new() { Name = "Orders", Description = "Customers, products, suppliers, orders and invoices (the Maple Street Books bookshop).", Glyph = Ic.Money, Color = "#D97706", SampleName = "Maple Street Books", Build = Bookshop },
        new() { Name = "Events", Description = "Volunteers, events and who's working each shift (Riverside Volunteers).", Glyph = Ic.Calendar, Color = "#2F7D4A", SampleName = "Riverside Volunteers", Build = Volunteers },
        new() { Name = "Asset tracking", Description = "Things you own, room by room, with prices and warranties (Home Inventory).", Glyph = Ic.Tag, Color = "#0891B2", SampleName = "Home Inventory", Build = HomeInventory },
        new() { Name = "Fleet maintenance", Description = "Vehicles, drivers and every service and inspection.", Glyph = Ic.Wrench, Color = "#7C3AED", SampleName = "Fleet Maintenance", Build = Fleet },
        new() { Name = "Tasks & issues", Description = "Tasks or issues with who's on them, status, priority and due dates.", Glyph = Ic.Tasks, Color = "#C2410C", SampleName = "Tasks", Build = Tasks },
        new() { Name = "Students", Description = "Students, classes, enrollments and grades.", Glyph = Ic.Graduation, Color = "#4F46E5", SampleName = "Students", Build = Students },
        new() { Name = "Recipes", Description = "Recipes with ingredients, steps, times and favorites.", Glyph = Ic.Pizza, Color = "#DB2777", SampleName = "Recipes", Build = Recipes },
    ];

    public static Template? Find(string name) => All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Creates a database from a template.</summary>
    public static DhDatabase Create(Template t, string path, bool sampleData = true, string? password = null)
    {
        var db = DhDatabase.Create(path, password);
        try
        {
            t.Build?.Invoke(db, sampleData);
            db.SetInfo("template", t.Name);
            db.Load();
            Macros.InstallDataMacros(db);
            return db;
        }
        catch
        {
            db.Dispose();
            try { File.Delete(path); } catch { }
            throw;
        }
    }

    // ----- Orders (Maple Street Books) -----

    private static void Bookshop(DhDatabase db, bool data)
    {
        Table(db, "Suppliers", "Distributors and publishers the shop orders from.",
            Id("SupplierID", "Unique number for each supplier"), Text("Company", "", 80, 200, true), Text("Contact", "Who to ask for", 60, 130), Text("Phone", "", 20, 130), Text("Email", "", 120, 210), Link("Website"));
        Table(db, "Customers", "Everyone who has bought from the shop or joined the reading club.",
            Id("CustomerID", "Unique number for each customer"), Text("FirstName", "Customer's first name", 50, 110, true), Text("LastName", "Customer's last name", 50, 110, true),
            Link("Email", "Email for receipts and the newsletter"), Text("Phone", "Best number to reach them", 20, 130), Text("City", "", 60, 110), Text("State", "Two-letter state code", 2, 64),
            Date("JoinedOn", "First purchase or sign-up", "=Date()"), YesNo("Member", "In the reading club (10% off)"), Long("Notes", "Preferences and reminders", 240));
        Table(db, "Books", "Every title the shop stocks, with price and stock on hand.",
            Id("BookID", "Unique number for each title"), Text("Title", "Title as printed on the cover", 120, 220, true), Text("Author", "", 80, 140), Text("ISBN", "13-digit ISBN", 17, 150),
            Text("Genre", "Shelf section", 40, 110, values: "Children;Cooking;Fiction;History;Home & Garden;Mystery;Nature;Poetry;Science;Science Fiction;Travel"),
            Money("Price", "Cover price"), Num("InStock", "Copies on the shelf", def: "0", rule: ">=0"), Look("SupplierID", "Suppliers.SupplierID", "Who we order it from"), Files("Cover", "Picture of the cover"));
        Table(db, "Orders", "One record per sale, in the shop or online.",
            Id("OrderID", "Order number"), Look("CustomerID", "Customers.CustomerID", "Who placed the order"), Date("OrderDate", "", "=Date()", required: true),
            Date("ShippedDate", "Empty until it ships", rule: ">=[OrderDate]", ruleText: "An order can't ship before it was placed."), Text("ShipMethod", "Pickup, Ground or Priority", 20, 110, values: "Pickup;Ground;Priority"), YesNo("Paid"));
        Table(db, "Order Details", "The books on each order.",
            Id("DetailID", "Line number"), Look("OrderID", "Orders.OrderID", "Which order"), Look("BookID", "Books.BookID", "Which book"),
            Num("Quantity", "", def: "1", rule: ">0"), Money("UnitPrice", "Price when sold"), Num("Discount", "0.1 = 10% off", "Double", "0", "Between 0 And 1", "Percent"));
        Rel(db, "Suppliers", "SupplierID", "Books", "SupplierID");
        Rel(db, "Customers", "CustomerID", "Orders", "CustomerID");
        Rel(db, "Orders", "OrderID", "Order Details", "OrderID", cascadeDelete: true);
        Rel(db, "Books", "BookID", "Order Details", "BookID");
        if (data)
        {
            Rows(db, "Suppliers", SampleRows.Suppliers);
            Rows(db, "Customers", SampleRows.Customers);
            Rows(db, "Books", SampleRows.Books.Select(r => r.Select((v, i) => i == 8 ? 0 : v).ToArray()).ToArray());
            Rows(db, "Orders", SampleRows.Orders);
            Rows(db, "Order Details", SampleRows.OrderDetails);
        }
        db.Load();

        SqlQuery(db, "Orders by Month", "Orders and sales totals for each month",
            "SELECT Format([Orders].[OrderDate], \"yyyy-mm\") AS [Month], Count(DISTINCT [Orders].[OrderID]) AS [Orders], Sum([UnitPrice]*[Quantity]*(1-[Discount])) AS [Sales] " +
            "FROM [Orders] INNER JOIN [Order Details] ON [Orders].[OrderID] = [Order Details].[OrderID] GROUP BY Format([Orders].[OrderDate], \"yyyy-mm\") ORDER BY 1");
        Query(db, "Top Customers", "Customers ranked by what they've spent", Designer(QueryType.Totals,
            ["Customers", "Orders", "Order Details"], [("Customers", "CustomerID", "Orders", "CustomerID"), ("Orders", "OrderID", "Order Details", "OrderID")],
            C("Customers", "FirstName"), C("Customers", "LastName"), C("Customers", "Member"),
            C("", "Spent: [UnitPrice]*[Quantity]*(1-[Discount])", sort: "Descending", total: "Sum")));
        Query(db, "Low Stock Books", "Books with fewer than 3 copies on the shelf", Designer(QueryType.Select,
            ["Books", "Suppliers"], [("Suppliers", "SupplierID", "Books", "SupplierID")],
            C("Books", "Title"), C("Books", "Author"), C("Books", "InStock", sort: "Ascending", criteria: "<3"), C("Suppliers", "Company"), C("Suppliers", "Phone")));
        Query(db, "Unpaid Orders", "Orders that haven't been paid yet", Designer(QueryType.Select,
            ["Orders", "Customers"], [("Customers", "CustomerID", "Orders", "CustomerID")],
            C("Orders", "OrderID"), C("Orders", "OrderDate", sort: "Ascending"), C("Customers", "FirstName"), C("Customers", "LastName"), C("Customers", "Phone"), C("Orders", "Paid", criteria: "No", show: false)));
        SqlQuery(db, "Books by Author", "Asks for an author and lists their books",
            "SELECT [Title], [Author], [Genre], [Price], [InStock] FROM [Books] WHERE [Author] Like \"*\" & [Which author?] & \"*\" ORDER BY [Title]");
        Query(db, "Copies Sold by Genre", "A crosstab: copies sold of each genre, month by month", Designer(QueryType.Crosstab,
            ["Books", "Order Details", "Orders"], [("Books", "BookID", "Order Details", "BookID"), ("Orders", "OrderID", "Order Details", "OrderID")],
            C("Books", "Genre", crosstab: "Row Heading"), C("", "Month: Format([OrderDate],\"yyyy-mm\")", crosstab: "Column Heading"), C("Order Details", "Quantity", total: "Sum", crosstab: "Value")));
        Query(db, "Mark Paid Orders Shipped", "An update query: paid orders that haven't shipped get today's date", Designer(QueryType.Update,
            ["Orders"], [], C("Orders", "ShippedDate", criteria: "Is Null", update: "Date()"), C("Orders", "Paid", criteria: "Yes")));

        var customer = Forms.AutoForm(db, "Customers", title: "Customer Details");
        Forms.AddSubform(customer, "Orders", "CustomerID", "CustomerID", "Orders");
        Forms.AddButton(customer, "Low stock report", "=RestockReport()");
        Form(db, "Customer Details", "One customer at a time, with their orders below", customer);
        var order = Forms.AutoForm(db, "Orders", title: "Order Entry");
        Forms.AddSubform(order, "Order Details", "OrderID", "OrderID", "Books on this order");
        Form(db, "Order Entry", "Ring up a new order", order);
        Form(db, "Book Catalog", "Browse and edit titles, with the whole list below", Forms.AutoForm(db, "Books", "Split", title: "Book Catalog"));

        Report(db, "Monthly Sales", "Sales by month with a chart", new ReportDef
        {
            RecordSource = "Orders by Month", Title = "Monthly Sales", Columns = [RC("Month"), RC("Orders", 1, "Sum"), RC("Sales", 1, "Sum")],
            Chart = new ReportChart { Category = "Month", Value = "Sales", Aggregate = "Sum", Title = "Sales by month" }, Sort = [new() { Field = "Month" }],
        });
        Report(db, "Inventory List", "Every title, grouped by genre, with stock", new ReportDef
        {
            RecordSource = "Books", Title = "Inventory List", GroupBy = ["Genre"], Sort = [new() { Field = "Title" }],
            Columns = [RC("Title", 2.4), RC("Author", 1.5), RC("Price", 0.9, "Average"), RC("InStock", 0.8, "Sum", "In stock")],
        });
        Report(db, "Customer Labels", "Mailing labels for every customer", new ReportDef
        {
            RecordSource = "Customers", Kind = "Labels", Title = "Customer Labels", LabelColumns = 3, LabelHeight = 96, LabelTemplate = "{FirstName} {LastName}\n{City}, {State}\n{Email}",
            Sort = [new() { Field = "LastName" }], ShowDate = false,
        });

        Macro(db, "Check Stock", "Opens the low stock list and says what to do", new MacroDef
        {
            Actions =
            [
                Act("OpenQuery", ("Query name", "Low Stock Books")),
                Act("MessageBox", ("Message", "These books are running low. Call the supplier listed next to each one."), ("Title", "Check stock"), ("Type", "Information")),
            ],
        });
        Macro(db, "Update Stock", "Data macro: selling a book takes it off the shelf count", new MacroDef
        {
            DataTable = "Order Details", DataEvent = "AfterInsert",
            Actions = [Act("RunDataSQL", ("SQL statement", "UPDATE [Books] SET [InStock] = [InStock] - [New].[Quantity] WHERE [BookID] = [New].[BookID]"))],
        });
        Module(db, "PricingRules", "Member discounts and stock reports", """
            Option Compare Database

            ' Price for a reading club member (10% off).
            Public Function MemberPrice(price, isMember)
                If isMember Then
                    MemberPrice = Round(price * 0.9, 2)
                Else
                    MemberPrice = price
                End If
            End Function

            ' What an order adds up to.
            Public Function OrderTotal(orderID)
                OrderTotal = Nz(DSum("[UnitPrice]*[Quantity]*(1-[Discount])", "[Order Details]", "[OrderID] = " & orderID), 0)
            End Function

            ' Lists the books that are running low.
            Public Sub RestockReport()
                Dim rs, msg
                Set rs = CurrentDb.OpenRecordset("Low Stock Books")
                msg = ""
                Do While Not rs.EOF
                    msg = msg & rs!Title & " (" & rs!InStock & " left)" & vbCrLf
                    rs.MoveNext
                Loop
                rs.Close
                If msg = "" Then msg = "Everything is in stock."
                MsgBox msg, vbInformation, "Low stock"
            End Sub
            """);
    }

    // ----- Events (Riverside Volunteers) -----

    private static void Volunteers(DhDatabase db, bool data)
    {
        Table(db, "Volunteers", "Everyone on the volunteer list.",
            Id("VolunteerID", "Unique number for each volunteer"), Text("FirstName", "", 50, 110, true), Text("LastName", "", 50, 110, true), Text("Email", "", 120, 210), Text("Phone", "", 20, 130),
            Text("Skills", "What they're good at", 120, 200), Date("StartDate", "First shift"), YesNo("Active", "Still volunteering", "Yes"), Num("Hours", "Hours worked this season", "Double"));
        Table(db, "Events", "Community events that need volunteers.",
            Id("EventID", "Unique number for each event"), Text("EventName", "", 80, 190, true), Date("EventDate", "", required: true), Text("Location", "", 120, 220),
            Num("VolunteersNeeded", "How many people we need", rule: ">0"), Text("Coordinator", "Staff member in charge", 60, 130));
        Table(db, "Shifts", "Who is working which event, and when.",
            Id("ShiftID", "Unique number for each shift"), Look("EventID", "Events.EventID", "Which event"), Look("VolunteerID", "Volunteers.VolunteerID", "Who"),
            Date("StartTime", "", format: "General Date"), Num("Hours", "Length of the shift", "Double", rule: ">0"),
            Text("Role", "", 40, 110, values: "Cleanup;Driver;Greeter;Kitchen;Setup;Sign-in desk;Sorting"), YesNo("CheckedIn", "Showed up and signed in"));
        Rel(db, "Events", "EventID", "Shifts", "EventID", cascadeDelete: true);
        Rel(db, "Volunteers", "VolunteerID", "Shifts", "VolunteerID");
        if (data)
        {
            Rows(db, "Volunteers", SampleRows.Volunteers);
            Rows(db, "Events", SampleRows.Events);
            Rows(db, "Shifts", SampleRows.Shifts);
        }
        db.Load();
        Query(db, "Upcoming Shifts", "Shifts from today on, with names and events", Designer(QueryType.Select,
            ["Shifts", "Events", "Volunteers"], [("Events", "EventID", "Shifts", "EventID"), ("Volunteers", "VolunteerID", "Shifts", "VolunteerID")],
            C("Events", "EventName"), C("Events", "EventDate", sort: "Ascending", criteria: ">=Date()"), C("Shifts", "StartTime", sort: "Ascending"), C("Volunteers", "FirstName"), C("Volunteers", "LastName"), C("Shifts", "Role"), C("Volunteers", "Phone")));
        Query(db, "Hours by Volunteer", "Total hours per volunteer this season", Designer(QueryType.Totals,
            ["Volunteers", "Shifts"], [("Volunteers", "VolunteerID", "Shifts", "VolunteerID")],
            C("Volunteers", "FirstName"), C("Volunteers", "LastName"), C("Shifts", "Hours", sort: "Descending", total: "Sum"), C("Shifts", "ShiftID", total: "Count")));
        SqlQuery(db, "Events Short on Help", "Events with fewer volunteers signed up than needed",
            "SELECT [EventName], [EventDate], [VolunteersNeeded], Count([ShiftID]) AS [SignedUp], [VolunteersNeeded] - Count([ShiftID]) AS [StillNeeded] FROM [Events] LEFT JOIN [Shifts] ON [Events].[EventID] = [Shifts].[EventID] " +
            "GROUP BY [Events].[EventID] HAVING Count([ShiftID]) < [VolunteersNeeded] ORDER BY [EventDate]");
        Form(db, "Volunteer Sign-up", "Add or update a volunteer", Forms.AutoForm(db, "Volunteers", title: "Volunteer Sign-up"));
        var roster = Forms.AutoForm(db, "Events", title: "Event Roster");
        Forms.AddSubform(roster, "Shifts", "EventID", "EventID", "Shifts");
        Form(db, "Event Roster", "An event with everyone working it", roster);
        Report(db, "Sign-in Sheet", "Printable sheets for the check-in desk, one event after another", new ReportDef
        {
            RecordSource = "Upcoming Shifts", Title = "Sign-in Sheet", GroupBy = ["EventName"], Sort = [new() { Field = "StartTime" }],
            Columns = [RC("FirstName"), RC("LastName"), RC("Role"), RC("StartTime", 1.3, caption: "Starts"), RC("Phone")],
        });
        Report(db, "Volunteer Hours", "Hours per volunteer, for thank-you letters", new ReportDef
        {
            RecordSource = "Hours by Volunteer", Title = "Volunteer Hours", Columns = [RC("FirstName"), RC("LastName"), RC("SumOfHours", 1, "Sum", "Hours"), RC("CountOfShiftID", 1, "Sum", "Shifts")],
            Chart = new ReportChart { Category = "LastName", Value = "SumOfHours", Aggregate = "Sum", Title = "Hours by volunteer" },
        });
        Macro(db, "Send Reminders", "Shows who's working the next events", new MacroDef
        {
            Actions =
            [
                Act("OpenQuery", ("Query name", "Upcoming Shifts")),
                Act("MessageBox", ("Message", "Call or text everyone on this list the day before their shift."), ("Title", "Reminders")),
            ],
        });
    }

    // ----- Asset tracking (Home Inventory) -----

    private static void HomeInventory(DhDatabase db, bool data)
    {
        Table(db, "Rooms", "Rooms in the house.", Id("RoomID", "Unique number for each room"), Text("RoomName", "", 40, 150, true), Text("Floor", "Main, Upstairs or Lower", 20, 100, values: "Main;Upstairs;Lower"));
        Table(db, "Items", "Things worth recording for insurance.",
            Id("ItemID", "Unique number for each item"), Text("ItemName", "", 80, 160, true), Look("RoomID", "Rooms.RoomID", "Where it is"),
            Text("Category", "", 40, 110, values: "Appliances;Electronics;Furniture;Sports;Tools;Valuables"), Text("Brand", "", 40, 100), Date("PurchaseDate"), Money("Price", "What we paid"),
            Text("SerialNumber", "For electronics, appliances and tools", 40, 130), Files("Photos", "Photos and receipts"), YesNo("Insured", "Listed on the insurance rider"));
        Table(db, "Warranties", "Warranties and protection plans.",
            Id("WarrantyID", "Unique number for each warranty"), Look("ItemID", "Items.ItemID", "Which item"), Text("Provider", "", 60, 150), Date("Expires"), Text("Phone", "Claims line", 20, 130), Files("Documents", "Warranty papers"));
        Rel(db, "Rooms", "RoomID", "Items", "RoomID");
        Rel(db, "Items", "ItemID", "Warranties", "ItemID", cascadeDelete: true);
        if (data)
        {
            Rows(db, "Rooms", SampleRows.Rooms);
            Rows(db, "Items", SampleRows.Items.Select(r => r.Select((v, i) => i == 8 ? 0 : v).ToArray()).ToArray());
            Rows(db, "Warranties", SampleRows.Warranties.Select(r => r.Select((v, i) => i == 5 ? 0 : v).ToArray()).ToArray());
        }
        db.Load();
        Query(db, "Value by Room", "Total value of the items in each room", Designer(QueryType.Totals,
            ["Rooms", "Items"], [("Rooms", "RoomID", "Items", "RoomID")],
            C("Rooms", "RoomName"), C("Items", "ItemID", total: "Count"), C("Items", "Price", sort: "Descending", total: "Sum")));
        SqlQuery(db, "Expiring Warranties", "Warranties that run out in the next 6 months",
            "SELECT [ItemName], [Provider], [Expires], [Warranties].[Phone] FROM [Warranties] INNER JOIN [Items] ON [Warranties].[ItemID] = [Items].[ItemID] WHERE [Expires] Between Date() And DateAdd(\"m\", 6, Date()) ORDER BY [Expires]");
        Query(db, "Insured Items", "Everything on the insurance rider", Designer(QueryType.Select,
            ["Items", "Rooms"], [("Rooms", "RoomID", "Items", "RoomID")],
            C("Rooms", "RoomName"), C("Items", "ItemName", sort: "Ascending"), C("Items", "Category"), C("Items", "Brand"), C("Items", "PurchaseDate"), C("Items", "Price"), C("Items", "Insured", criteria: "Yes", show: false)));
        Form(db, "Add Item", "Add something, with photos", Forms.AutoForm(db, "Items", title: "Add Item"));
        Report(db, "Insurance Summary", "Every insured item with its value, room by room", new ReportDef
        {
            RecordSource = "Insured Items", Title = "Insurance Summary", GroupBy = ["RoomName"], Sort = [new() { Field = "ItemName" }],
            Columns = [RC("ItemName", 2), RC("Category"), RC("Brand"), RC("PurchaseDate", 1, caption: "Bought"), RC("Price", 1, "Sum")],
        });
        Report(db, "Room by Room", "The value of each room", new ReportDef
        {
            RecordSource = "Value by Room", Title = "Room by Room", Columns = [RC("RoomName", 2, caption: "Room"), RC("CountOfItemID", 1, "Sum", "Items"), RC("SumOfPrice", 1, "Sum", "Value")],
            Chart = new ReportChart { Category = "RoomName", Value = "SumOfPrice", Aggregate = "Sum", Title = "Value by room" },
        });
    }

    // ----- Fleet maintenance -----

    private static void Fleet(DhDatabase db, bool data)
    {
        Table(db, "Vehicles", "Every vehicle in the fleet.",
            Id("VehicleID", "Unique number for each vehicle"), Text("Unit", "Unit number painted on the door", 10, 72, true), Num("Year", "Model year", "Integer", rule: "Between 1980 And 2100"),
            Text("Make", "", 30, 110), Text("Model", "", 40, 140), Text("VIN", "17-character vehicle ID", 17, 190), Text("Plate", "", 12, 100), Num("Mileage", "Odometer at last service", format: "#,##0"), YesNo("InService", "On the road", "Yes"));
        Table(db, "Drivers", "Employees allowed to drive company vehicles.",
            Id("DriverID", "Unique number for each driver"), Text("FirstName", "", 50, 110, true), Text("LastName", "", 50, 110, true),
            Text("LicenseClass", "", 20, 120, values: "Class A CDL;Class B CDL;Class C;Class D"), Date("LicenseExpires"), Text("Phone", "", 20, 130), YesNo("Active", "", "Yes"));
        Table(db, "Service Records", "Every service, inspection and repair.",
            Id("ServiceID", "Unique number for each service"), Look("VehicleID", "Vehicles.VehicleID", "Which vehicle"), Look("DriverID", "Drivers.DriverID", "Who brought it in"),
            Date("ServiceDate", "", "=Date()", required: true), Text("ServiceType", "", 60, 170), Num("Odometer", "Miles at service", format: "#,##0"), Money("Cost", "Parts and labor"), Text("Shop", "", 60, 160), Long("Notes", "", 240));
        Rel(db, "Vehicles", "VehicleID", "Service Records", "VehicleID");
        Rel(db, "Drivers", "DriverID", "Service Records", "DriverID");
        if (data)
        {
            Rows(db, "Vehicles", SampleRows.Vehicles);
            Rows(db, "Drivers", SampleRows.Drivers);
            Rows(db, "Service Records", SampleRows.ServiceRecords);
        }
        db.Load();
        SqlQuery(db, "Due for Service", "Vehicles whose last service was more than 6 months ago",
            "SELECT [Unit], [Make], [Model], Max([ServiceDate]) AS [LastService], DateDiff(\"d\", Max([ServiceDate]), Date()) AS [DaysSince] FROM [Vehicles] LEFT JOIN [Service Records] ON [Vehicles].[VehicleID] = [Service Records].[VehicleID] " +
            "WHERE [InService] = True GROUP BY [Vehicles].[VehicleID] HAVING Max([ServiceDate]) Is Null Or Max([ServiceDate]) < DateAdd(\"m\", -6, Date()) ORDER BY [LastService]");
        Query(db, "Cost by Vehicle", "What each vehicle has cost", Designer(QueryType.Totals,
            ["Vehicles", "Service Records"], [("Vehicles", "VehicleID", "Service Records", "VehicleID")],
            C("Vehicles", "Unit"), C("Vehicles", "Make"), C("Vehicles", "Model"), C("Service Records", "ServiceID", total: "Count"), C("Service Records", "Cost", sort: "Descending", total: "Sum")));
        Query(db, "Licenses Expiring", "Driver licenses that expire in the next 90 days", Designer(QueryType.Select,
            ["Drivers"], [], C("Drivers", "FirstName"), C("Drivers", "LastName"), C("Drivers", "LicenseClass"), C("Drivers", "LicenseExpires", sort: "Ascending", criteria: "<=DateAdd(\"d\", 90, Date())"), C("Drivers", "Phone")));
        var card = Forms.AutoForm(db, "Vehicles", title: "Vehicle Card");
        Forms.AddSubform(card, "Service Records", "VehicleID", "VehicleID", "Service history");
        Form(db, "Vehicle Card", "One vehicle with its full service history", card);
        Form(db, "Log a Service", "Record a service, repair or inspection", Forms.AutoForm(db, "Service Records", title: "Log a Service"));
        Report(db, "Maintenance History", "Every service for each vehicle, for resale or audits", new ReportDef
        {
            RecordSource = "Service Records", Title = "Maintenance History", GroupBy = ["VehicleID"], Sort = [new() { Field = "ServiceDate" }],
            Columns = [RC("ServiceDate", 1, caption: "Date"), RC("ServiceType", 1.6), RC("Odometer"), RC("Shop", 1.4), RC("Cost", 1, "Sum")],
        });
        Report(db, "Annual Fleet Cost", "Costs by vehicle with a chart", new ReportDef
        {
            RecordSource = "Cost by Vehicle", Title = "Annual Fleet Cost", Columns = [RC("Unit"), RC("Make"), RC("Model", 1.4), RC("CountOfServiceID", 1, "Sum", "Services"), RC("SumOfCost", 1, "Sum", "Cost")],
            Chart = new ReportChart { Category = "Unit", Value = "SumOfCost", Aggregate = "Sum", Title = "Cost by vehicle" },
        });
        Macro(db, "Weekly Due List", "Opens the list of vehicles due for service", new MacroDef
        {
            Actions = [Act("OpenQuery", ("Query name", "Due for Service")), Act("OpenQuery", ("Query name", "Licenses Expiring"))],
        });
    }

    // ----- Contacts -----

    private static void Contacts(DhDatabase db, bool data)
    {
        Table(db, "Contacts", "People and companies.",
            Id("ContactID"), Text("FirstName", "", 50, 110), Text("LastName", "", 50, 120, true), Text("Company", "", 80, 160), Link("Email"), Text("Phone", "", 20, 130), Text("Mobile", "", 20, 130),
            Text("Address", "", 120, 200), Text("City", "", 60, 110), Text("State", "", 2, 60), Text("Zip", "", 10, 80), Date("Birthday", format: "Medium Date"), YesNo("Favorite"), Long("Notes", "", 220));
        if (data)
            Rows(db, "Contacts",
            [
                [1, "Hannah", "Price", "Old Mill Books", "hannah@oldmill.example", "(518) 555-0127", "(518) 555-0198", "14 Mill Road", "Saratoga Springs", "NY", "12866", new DateTime(1988, 1, 14), true, "Met at the book fair."],
                [2, "Tomás", "Rivera", "Pine Ridge Publishing", "sales@pineridge.example", "(802) 555-0178", null, "200 Main Street", "Burlington", "VT", "05401", new DateTime(1979, 6, 2), false, null],
                [3, "Grace", "Lin", "Northwind Paper Co.", "grace@northwindpaper.example", "(603) 555-0116", "(603) 555-0177", "8 Harbor Way", "Portsmouth", "NH", "03801", new DateTime(1991, 12, 19), true, "Prefers email."],
                [4, "Arjun", "Mehta", "Bluebird Press", "hello@bluebirdpress.example", "(978) 555-0193", null, "77 Elm Street", "Salem", "MA", "01970", new DateTime(1985, 1, 30), false, null],
                [5, "Ellen", "Marsh", "Harbor Light Distributors", "orders@harborlight.example", "(207) 555-0142", "(207) 555-0101", "3 Commercial Street", "Portland", "ME", "04101", new DateTime(1993, 7, 8), false, "Calls on Tuesdays."],
                [6, "Sam", "Okafor", "", "sam.okafor@example.com", "", "(401) 555-0144", "52 Hope Street", "Providence", "RI", "02906", new DateTime(1990, 12, 3), true, null],
            ]);
        db.Load();
        Query(db, "Favorites", "Starred contacts", Designer(QueryType.Select, ["Contacts"], [],
            C("Contacts", "FirstName"), C("Contacts", "LastName", sort: "Ascending"), C("Contacts", "Company"), C("Contacts", "Phone"), C("Contacts", "Mobile"), C("Contacts", "Favorite", criteria: "Yes", show: false)));
        SqlQuery(db, "Birthdays This Month", "Who has a birthday this month",
            "SELECT [FirstName], [LastName], [Birthday], Day([Birthday]) AS [Day] FROM [Contacts] WHERE Month([Birthday]) = Month(Date()) ORDER BY Day([Birthday])");
        Form(db, "Contact Details", "One contact at a time", Forms.AutoForm(db, "Contacts", title: "Contact Details"));
        Form(db, "Contact List", "All contacts as a list", Forms.AutoForm(db, "Contacts", "Tabular", ["FirstName", "LastName", "Company", "Phone", "Email"], "Contact List"));
        Report(db, "Phone List", "Names and numbers, A to Z", new ReportDef
        {
            RecordSource = "Contacts", Title = "Phone List", Sort = [new() { Field = "LastName" }, new() { Field = "FirstName" }],
            Columns = [RC("LastName"), RC("FirstName"), RC("Company", 1.4), RC("Phone"), RC("Mobile")],
        });
        Report(db, "Mailing Labels", "Address labels, three across", new ReportDef
        {
            RecordSource = "Contacts", Kind = "Labels", Title = "Mailing Labels", LabelTemplate = "{FirstName} {LastName}\n{Company}\n{Address}\n{City}, {State} {Zip}", Sort = [new() { Field = "LastName" }], ShowDate = false,
        });
    }

    // ----- Tasks & issues -----

    private static void Tasks(DhDatabase db, bool data)
    {
        Table(db, "People", "Who tasks can be assigned to.", Id("PersonID"), Text("Name", "", 80, 150, true), Text("Email", "", 120, 200), YesNo("Active", "", "Yes"));
        var assigned = Look("AssignedTo", "People.PersonID", "Who's on it");
        assigned.Required = false;
        Table(db, "Tasks", "Tasks and issues.",
            Id("TaskID"), Text("Title", "", 150, 260, true), Text("Status", "", 20, 110, values: "Not started;In progress;Waiting;Done"),
            Text("Priority", "", 10, 90, values: "High;Normal;Low"), assigned, Date("Opened", "", "=Date()"), Date("DueDate"), YesNo("Done"), Long("Notes", "", 220));
        Rel(db, "People", "PersonID", "Tasks", "AssignedTo");
        if (data)
        {
            Rows(db, "People", [[1, "Avery Cole", "avery@example.com", true], [2, "Jordan Patel", "jordan@example.com", true], [3, "Riley Kim", "riley@example.com", true]]);
            var today = DateTime.Today;
            Rows(db, "Tasks",
            [
                [1, "Order new printer toner", "Done", "Normal", 1, today.AddDays(-20), today.AddDays(-14), true, null],
                [2, "Fix the front door lock", "In progress", "High", 2, today.AddDays(-6), today.AddDays(1), false, "Locksmith comes Thursday."],
                [3, "Plan the spring open house", "Not started", "Normal", 3, today.AddDays(-2), today.AddDays(30), false, null],
                [4, "Renew the website domain", "Waiting", "High", 1, today.AddDays(-9), today.AddDays(-1), false, "Waiting on the invoice."],
                [5, "Back up the office laptops", "Not started", "Low", 2, today.AddDays(-1), today.AddDays(7), false, null],
            ]);
        }
        db.Load();
        Query(db, "Open Tasks", "Everything that isn't done", Designer(QueryType.Select, ["Tasks", "People"], [("People", "PersonID", "Tasks", "AssignedTo")],
            C("Tasks", "Title"), C("Tasks", "Status"), C("Tasks", "Priority"), C("People", "Name"), C("Tasks", "DueDate", sort: "Ascending"), C("Tasks", "Done", criteria: "No", show: false)));
        Query(db, "Overdue", "Open tasks past their due date", Designer(QueryType.Select, ["Tasks"], [],
            C("Tasks", "Title"), C("Tasks", "DueDate", sort: "Ascending", criteria: "<Date()"), C("Tasks", "Status"), C("Tasks", "Done", criteria: "No", show: false)));
        Form(db, "Task Details", "One task at a time", Forms.AutoForm(db, "Tasks", title: "Task Details"));
        Report(db, "Tasks by Status", "Tasks grouped by where they stand", new ReportDef
        {
            RecordSource = "Tasks", Title = "Tasks by Status", GroupBy = ["Status"], Sort = [new() { Field = "DueDate" }],
            Columns = [RC("Title", 2.5), RC("Priority"), RC("DueDate", 1, caption: "Due"), RC("TaskID", 0.7, "Count", "#")],
        });
    }

    // ----- Students -----

    private static void Students(DhDatabase db, bool data)
    {
        Table(db, "Students", "Students.", Id("StudentID"), Text("FirstName", "", 50, 110, true), Text("LastName", "", 50, 110, true), Num("GradeLevel", "", "Integer", rule: "Between 1 And 12"), Text("Guardian", "", 80, 150), Text("Phone", "", 20, 130));
        Table(db, "Classes", "Classes and who teaches them.", Id("ClassID"), Text("ClassName", "", 80, 170, true), Text("Teacher", "", 60, 130), Text("Room", "", 10, 70), Text("Period", "", 10, 70));
        Table(db, "Enrollments", "Which students take which classes, and their grades.",
            Id("EnrollmentID"), Look("StudentID", "Students.StudentID"), Look("ClassID", "Classes.ClassID"), Num("Score", "0 to 100", "Double", rule: "Between 0 And 100"), Text("Grade", "", 2, 60, values: "A;B;C;D;F"));
        Rel(db, "Students", "StudentID", "Enrollments", "StudentID", cascadeDelete: true);
        Rel(db, "Classes", "ClassID", "Enrollments", "ClassID", cascadeDelete: true);
        if (data)
        {
            Rows(db, "Students", [[1, "Mia", "Hughes", 7, "Laura Hughes", "(616) 555-0110"], [2, "Noah", "Diaz", 7, "Carlos Diaz", "(616) 555-0134"], [3, "Lily", "Shaw", 8, "Dana Shaw", "(616) 555-0181"], [4, "Ethan", "Young", 8, "Pat Young", "(616) 555-0152"]]);
            Rows(db, "Classes", [[1, "Math", "Mr. Turner", "104", "1"], [2, "Science", "Ms. Reyes", "210", "2"], [3, "English", "Mrs. Vance", "118", "3"]]);
            Rows(db, "Enrollments", [[1, 1, 1, 92.0, "A"], [2, 1, 2, 85.0, "B"], [3, 2, 1, 78.0, "C"], [4, 2, 3, 88.0, "B"], [5, 3, 2, 95.0, "A"], [6, 3, 3, 91.0, "A"], [7, 4, 1, 83.0, "B"], [8, 4, 2, 72.0, "C"]]);
        }
        db.Load();
        Query(db, "Class Averages", "Average score in each class", Designer(QueryType.Totals, ["Classes", "Enrollments"], [("Classes", "ClassID", "Enrollments", "ClassID")],
            C("Classes", "ClassName"), C("Classes", "Teacher"), C("Enrollments", "Score", sort: "Descending", total: "Avg"), C("Enrollments", "EnrollmentID", total: "Count")));
        var student = Forms.AutoForm(db, "Students", title: "Student");
        Forms.AddSubform(student, "Enrollments", "StudentID", "StudentID", "Classes and grades");
        Form(db, "Student", "A student with their classes", student);
        Report(db, "Report Cards", "Each student's classes and grades", new ReportDef
        {
            RecordSource = "Enrollments", Title = "Report Cards", GroupBy = ["StudentID"], Columns = [RC("ClassID", 1.6, caption: "Class"), RC("Score", 1, "Average"), RC("Grade")],
        });
    }

    // ----- Recipes -----

    private static void Recipes(DhDatabase db, bool data)
    {
        Table(db, "Recipes", "Recipes to cook again.",
            Id("RecipeID"), Text("RecipeName", "", 100, 200, true), Text("Category", "", 30, 110, values: "Breakfast;Dessert;Dinner;Lunch;Side;Snack"), Num("PrepMinutes", "", rule: ">=0"),
            Num("CookMinutes", "", rule: ">=0"), Num("Servings", "", rule: ">0"), Long("Ingredients", "One per line", 240), Long("Steps", "", 240), YesNo("Favorite"), Files("Photos"));
        if (data)
            Rows(db, "Recipes",
            [
                [1, "Overnight Oats", "Breakfast", 5, 0, 2, "1 cup rolled oats\n1 cup milk\n1/2 cup yogurt\n1 tbsp honey\nBerries", "Stir everything together.\nCover and chill overnight.\nTop with berries.", true, 0],
                [2, "Tomato Soup", "Lunch", 10, 30, 4, "2 tbsp butter\n1 onion\n2 cans tomatoes\n2 cups stock\n1/2 cup cream", "Soften the onion in butter.\nAdd tomatoes and stock; simmer 20 minutes.\nBlend, then stir in the cream.", false, 0],
                [3, "Sheet Pan Chicken", "Dinner", 15, 35, 4, "4 chicken thighs\n1 lb potatoes\n2 lemons\nOlive oil\nSalt and pepper", "Heat the oven to 425°F.\nToss everything with oil, lemon, salt and pepper.\nRoast 35 minutes.", true, 0],
                [4, "Chocolate Chip Cookies", "Dessert", 15, 12, 24, "1 cup butter\n1 cup brown sugar\n2 eggs\n2 1/4 cups flour\n1 tsp baking soda\n2 cups chocolate chips", "Cream butter and sugar.\nBeat in eggs, then flour and soda.\nFold in chips. Bake at 375°F for 10–12 minutes.", true, 0],
            ]);
        db.Load();
        SqlQuery(db, "Quick Recipes", "Ready in 30 minutes or less", "SELECT [RecipeName], [Category], [PrepMinutes] + [CookMinutes] AS [TotalMinutes] FROM [Recipes] WHERE [PrepMinutes] + [CookMinutes] <= 30 ORDER BY 3");
        Form(db, "Recipe Card", "One recipe at a time", Forms.AutoForm(db, "Recipes", title: "Recipe Card"));
        Report(db, "Cookbook", "Every recipe, one after another", new ReportDef
        {
            RecordSource = "Recipes", Kind = "Columnar", Title = "Cookbook", Sort = [new() { Field = "Category" }, new() { Field = "RecipeName" }],
            Columns = [RC("RecipeName", caption: "Recipe"), RC("Category"), RC("Servings"), RC("Ingredients"), RC("Steps")],
        });
    }
}
