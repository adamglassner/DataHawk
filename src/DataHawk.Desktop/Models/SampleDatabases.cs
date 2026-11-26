// Sample databases shown in the DataHawk preview. Made-up people, companies and numbers.
namespace DataHawk.Models;

public static class SampleDatabases
{
    private static object?[] R(params object?[] values) => values;
    private static DateTime D(int y, int m, int d) => new(y, m, d);
    private static DateTime T(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0);
    private static Field Id(string name, string description) => new() { Name = name, Type = FieldType.AutoNumber, PrimaryKey = true, Required = true, Description = description, Width = 96 };
    private static Field Text(string name, string description, int size = 255, double width = 140, bool required = false) =>
        new() { Name = name, Type = FieldType.ShortText, Description = description, Size = size.ToString(), Width = width, Required = required };
    private static Field Look(string name, string from, string description, double width = 104) =>
        new() { Name = name, Type = FieldType.Lookup, LookupFrom = from, Description = description, Width = width, Required = true };

    public static readonly Database Bookshop = new Database
    {
        FileName = "Maple Street Books.accdb",
        Title = "Maple Street Books",
        Description = "Customers, books, suppliers and orders for a small independent bookshop.",
        Color = "#D97706",
        Folder = "Documents\\Bookshop",
        SizeKb = 1840,
        Created = D(2023, 1, 9),
        Modified = DateTime.Today.AddHours(9).AddMinutes(12),
        LastOpened = DateTime.Today.AddHours(9).AddMinutes(12),
        Starred = true,
        Shared = true,
        Template = "Orders",
        StartTable = "Customers",
        Tables =
        [
            new DbTable
            {
                Name = "Customers", Description = "Everyone who has bought from the shop or joined the reading club.", Modified = DateTime.Today.AddHours(9),
                Fields =
                [
                    Id("CustomerID", "Unique number for each customer"),
                    Text("FirstName", "Customer's first name", 50, 110, true),
                    Text("LastName", "Customer's last name", 50, 110, true),
                    new() { Name = "Email", Type = FieldType.Hyperlink, Description = "Email for receipts and the newsletter", Width = 230 },
                    Text("Phone", "Best number to reach them", 20, 130),
                    Text("City", "", 60, 110),
                    Text("State", "Two-letter state code", 2, 64),
                    new() { Name = "JoinedOn", Type = FieldType.DateTime, Description = "First purchase or sign-up", DefaultValue = "=Date()", Width = 104 },
                    new() { Name = "Member", Type = FieldType.YesNo, Description = "In the reading club (10% off)", DefaultValue = "No", Width = 84 },
                    new() { Name = "Notes", Type = FieldType.LongText, Description = "Preferences and reminders", Width = 240 },
                ],
                Rows =
                [
            R(1, "Uma", "Ellis", "uma.ellis@example.com", "(603) 555-5012", "Portland", "ME", D(2024, 4, 2), true, null),
            R(2, "Diego", "Brooks", "diego.brooks@example.com", "(207) 555-7912", "Hartford", "CT", D(2023, 3, 7), true, "Ask about signed editions."),
            R(3, "Grace", "Iverson", "grace.iverson@example.com", "(207) 555-4257", "Albany", "NY", D(2026, 8, 23), false, "Ask about signed editions."),
            R(4, "Nora", "Iverson", "nora.iverson@example.com", "(603) 555-1106", "Salem", "MA", D(2023, 11, 23), false, "Ask about signed editions."),
            R(5, "Kenji", "Jensen", "kenji.jensen@example.com", "(401) 555-6514", "Burlington", "VT", D(2023, 7, 29), true, null),
            R(6, "Diego", "Morgan", "diego.morgan@example.com", "(518) 555-5333", "Providence", "RI", D(2023, 3, 30), false, "Prefers mystery and thrillers."),
            R(7, "Rosa", "Ellis", "rosa.ellis@example.com", "(518) 555-5803", "Salem", "MA", D(2026, 7, 11), false, null),
            R(8, "Leo", "Morgan", "leo.morgan@example.com", "(860) 555-2139", "Albany", "NY", D(2023, 4, 4), false, null),
            R(9, "Zoe", "Kim", "zoe.kim@example.com", "(802) 555-2654", "Portland", "ME", D(2025, 2, 17), true, "Gift wrap every order."),
            R(10, "Uma", "Morgan", "uma.morgan@example.com", "(603) 555-4432", "Burlington", "VT", D(2026, 10, 4), true, "Prefers mystery and thrillers."),
            R(11, "Victor", "Young", "victor.young@example.com", "(860) 555-3803", "Portland", "ME", D(2025, 12, 29), false, "Ask about signed editions."),
            R(12, "Farah", "Patel", "farah.patel@example.com", "(860) 555-4598", "Salem", "MA", D(2024, 10, 26), false, "Prefers mystery and thrillers."),
            R(13, "Zoe", "Carter", "zoe.carter@example.com", "(207) 555-6168", "Burlington", "VT", D(2025, 4, 1), true, "Gift wrap every order."),
            R(14, "Grace", "Vance", "grace.vance@example.com", "(802) 555-9179", "Hartford", "CT", D(2025, 3, 21), false, "Prefers mystery and thrillers."),
                ],
            },
            new DbTable
            {
                Name = "Books", Description = "Every title the shop stocks, with price and stock on hand.", Modified = DateTime.Today.AddDays(-1).AddHours(16),
                Fields =
                [
                    Id("BookID", "Unique number for each title"),
                    Text("Title", "Title as printed on the cover", 120, 220, true),
                    Text("Author", "", 80, 140),
                    Text("ISBN", "13-digit ISBN", 17, 150),
                    Text("Genre", "Shelf section", 40, 110),
                    new() { Name = "Price", Type = FieldType.Currency, Description = "Cover price", ValidationRule = ">=0", Width = 90 },
                    new() { Name = "InStock", Type = FieldType.Number, Description = "Copies on the shelf", DefaultValue = "0", ValidationRule = ">=0", Width = 84 },
                    Look("SupplierID", "Suppliers.SupplierID", "Who we order it from"),
                    new() { Name = "Cover", Type = FieldType.Attachment, Description = "Picture of the cover", Width = 80 },
                ],
                Rows =
                [
            R(1, "The Lantern Keeper", "Mara Ellison", "978-1-94259-569-2", "Mystery", 17.99m, 6, 2, 1),
            R(2, "Salt and Cedar", "J. R. Holloway", "978-1-83579-651-4", "Fiction", 16.50m, 1, 4, 1),
            R(3, "A Field Guide to Small Birds", "Dana Whitcomb", "978-1-57447-324-2", "Nature", 24.00m, 4, 4, 0),
            R(4, "Winter at Gull Harbor", "Rosalind Achebe", "978-1-16175-981-1", "Fiction", 15.99m, 3, 2, 1),
            R(5, "The Quiet Algorithm", "Ines Navarro", "978-1-88172-165-6", "Science", 28.00m, 11, 5, 1),
            R(6, "Bread Every Day", "Theo Lindqvist", "978-1-79352-357-8", "Cooking", 32.50m, 0, 1, 1),
            R(7, "Night Ferry", "Mara Ellison", "978-1-94012-448-1", "Mystery", 14.99m, 6, 4, 1),
            R(8, "Mapping the Coast", "Peter Okonjo", "978-1-69470-103-4", "History", 29.95m, 4, 2, 0),
            R(9, "Little Fox Finds Home", "Ana Ruiz", "978-1-91959-405-8", "Children", 9.99m, 1, 2, 1),
            R(10, "Stone Walls of New England", "Hal Brennan", "978-1-59009-880-2", "History", 22.00m, 4, 5, 0),
            R(11, "The Garden Year", "Wren Castillo", "978-1-88504-431-7", "Home & Garden", 26.00m, 0, 1, 1),
            R(12, "Code of the Tides", "Samir Haddad", "978-1-50306-345-0", "Science Fiction", 18.99m, 5, 5, 0),
            R(13, "Kitchen Table Poems", "Lucia Ferrante", "978-1-21226-849-7", "Poetry", 13.50m, 2, 5, 1),
            R(14, "Paddling the North", "Erik Dahl", "978-1-26828-775-7", "Travel", 21.00m, 4, 2, 1),
            R(15, "The Clockmaker's Daughter", "Mara Ellison", "978-1-79163-993-9", "Mystery", 19.99m, 11, 2, 1),
            R(16, "Starlight Sums", "Ana Ruiz", "978-1-50857-508-5", "Children", 11.99m, 14, 5, 1),
                ],
            },
            new DbTable
            {
                Name = "Suppliers", Description = "Distributors and publishers the shop orders from.", Modified = D(2026, 9, 2),
                Fields =
                [
                    Id("SupplierID", "Unique number for each supplier"),
                    Text("Company", "", 80, 200, true),
                    Text("Contact", "Who to ask for", 60, 130),
                    Text("Phone", "", 20, 130),
                    Text("Email", "", 120, 210),
                    new() { Name = "Website", Type = FieldType.Hyperlink, Description = "", Width = 180 },
                ],
                Rows =
                [
            R(1, "Harbor Light Distributors", "Ellen Marsh", "(207) 555-0142", "orders@harborlight.example", "harborlight.example"),
            R(2, "Pine Ridge Publishing", "Tomás Rivera", "(802) 555-0178", "sales@pineridge.example", "pineridge.example"),
            R(3, "Northwind Paper Co.", "Grace Lin", "(603) 555-0116", "grace@northwindpaper.example", "northwindpaper.example"),
            R(4, "Bluebird Press", "Arjun Mehta", "(978) 555-0193", "hello@bluebirdpress.example", "bluebirdpress.example"),
            R(5, "Old Mill Books", "Hannah Price", "(518) 555-0127", "hannah@oldmill.example", "oldmill.example"),
                ],
            },
            new DbTable
            {
                Name = "Orders", Description = "One record per sale, in the shop or online.", Modified = DateTime.Today.AddHours(8).AddMinutes(40),
                Fields =
                [
                    Id("OrderID", "Order number"),
                    Look("CustomerID", "Customers.CustomerID", "Who placed the order", 110),
                    new() { Name = "OrderDate", Type = FieldType.DateTime, Description = "", DefaultValue = "=Date()", Required = true, Width = 104 },
                    new() { Name = "ShippedDate", Type = FieldType.DateTime, Description = "Empty until it ships", ValidationRule = ">=[OrderDate]", Width = 110 },
                    Text("ShipMethod", "Pickup, Ground or Priority", 20, 110),
                    new() { Name = "Paid", Type = FieldType.YesNo, Description = "", Width = 70 },
                ],
                Rows =
                [
            R(1, 4, D(2026, 7, 31), D(2026, 8, 2), "Pickup", true),
            R(2, 9, D(2026, 9, 23), D(2026, 9, 24), "Ground", true),
            R(3, 13, D(2026, 9, 1), D(2026, 9, 5), "Priority", true),
            R(4, 14, D(2026, 10, 14), D(2026, 10, 18), "Pickup", true),
            R(5, 4, D(2026, 7, 28), D(2026, 7, 30), "Ground", true),
            R(6, 14, D(2026, 10, 27), D(2026, 10, 29), "Pickup", true),
            R(7, 4, D(2026, 11, 2), D(2026, 11, 6), "Priority", true),
            R(8, 12, D(2026, 9, 12), D(2026, 9, 16), "Priority", true),
            R(9, 10, D(2026, 7, 15), D(2026, 7, 16), "Priority", true),
            R(10, 10, D(2026, 10, 12), D(2026, 10, 13), "Ground", true),
            R(11, 5, D(2026, 11, 11), D(2026, 11, 14), "Ground", true),
            R(12, 1, D(2026, 9, 19), D(2026, 9, 20), "Priority", true),
            R(13, 5, D(2026, 9, 1), D(2026, 9, 4), "Ground", true),
            R(14, 2, D(2026, 9, 6), D(2026, 9, 7), "Ground", true),
            R(15, 14, D(2026, 7, 24), D(2026, 7, 28), "Ground", true),
            R(16, 2, D(2026, 10, 18), D(2026, 10, 19), "Pickup", false),
            R(17, 3, D(2026, 11, 19), null, "Priority", true),
            R(18, 13, D(2026, 7, 27), D(2026, 7, 30), "Priority", false),
            R(19, 12, D(2026, 7, 7), D(2026, 7, 9), "Ground", true),
            R(20, 4, D(2026, 10, 29), D(2026, 10, 31), "Priority", true),
                ],
            },
            new DbTable
            {
                Name = "Order Details", Description = "The books on each order.", Modified = DateTime.Today.AddHours(8).AddMinutes(41),
                Fields =
                [
                    Id("DetailID", "Line number"),
                    Look("OrderID", "Orders.OrderID", "Which order"),
                    Look("BookID", "Books.BookID", "Which book"),
                    new() { Name = "Quantity", Type = FieldType.Number, Description = "", DefaultValue = "1", ValidationRule = ">0", Required = true, Width = 88 },
                    new() { Name = "UnitPrice", Type = FieldType.Currency, Description = "Price when sold", Width = 96 },
                    new() { Name = "Discount", Type = FieldType.Number, Size = "Double", Format = "Percent", Description = "0.1 = 10% off", DefaultValue = "0", Width = 90 },
                ],
                Rows =
                [
            R(1, 1, 8, 1, 29.95m, 0.0),
            R(2, 1, 10, 1, 22.00m, 0.0),
            R(3, 1, 4, 1, 15.99m, 0.0),
            R(4, 2, 7, 1, 14.99m, 0.15),
            R(5, 2, 9, 3, 9.99m, 0.1),
            R(6, 3, 14, 1, 21.00m, 0.1),
            R(7, 4, 2, 2, 16.50m, 0.0),
            R(8, 5, 14, 1, 21.00m, 0.0),
            R(9, 6, 4, 3, 15.99m, 0.0),
            R(10, 6, 1, 1, 17.99m, 0.0),
            R(11, 6, 11, 1, 26.00m, 0.1),
            R(12, 7, 13, 1, 13.50m, 0.1),
            R(13, 8, 7, 3, 14.99m, 0.15),
            R(14, 8, 1, 1, 17.99m, 0.0),
            R(15, 9, 6, 1, 32.50m, 0.0),
            R(16, 9, 1, 1, 17.99m, 0.15),
            R(17, 9, 9, 1, 9.99m, 0.0),
            R(18, 10, 3, 2, 24.00m, 0.15),
            R(19, 11, 8, 2, 29.95m, 0.0),
            R(20, 11, 5, 1, 28.00m, 0.1),
            R(21, 12, 4, 1, 15.99m, 0.15),
            R(22, 12, 2, 1, 16.50m, 0.0),
            R(23, 12, 9, 1, 9.99m, 0.0),
            R(24, 13, 10, 3, 22.00m, 0.0),
            R(25, 13, 16, 3, 11.99m, 0.0),
            R(26, 13, 13, 1, 13.50m, 0.0),
            R(27, 14, 7, 1, 14.99m, 0.0),
            R(28, 14, 12, 3, 18.99m, 0.1),
            R(29, 14, 6, 1, 32.50m, 0.0),
            R(30, 15, 5, 1, 28.00m, 0.0),
            R(31, 15, 11, 2, 26.00m, 0.15),
            R(32, 16, 2, 1, 16.50m, 0.15),
            R(33, 17, 12, 1, 18.99m, 0.0),
            R(34, 17, 15, 1, 19.99m, 0.0),
            R(35, 18, 6, 1, 32.50m, 0.1),
            R(36, 19, 8, 1, 29.95m, 0.0),
            R(37, 19, 5, 2, 28.00m, 0.0),
            R(38, 20, 8, 1, 29.95m, 0.0),
                ],
            },
        ],
        Objects =
        [
            new(ObjectKind.Query, "Orders by Month", "Sales totals grouped by month", "Orders"),
            new(ObjectKind.Query, "Top Customers", "Customers ranked by what they've spent", "Customers"),
            new(ObjectKind.Query, "Low Stock Books", "Books with fewer than 3 copies on the shelf", "Books"),
            new(ObjectKind.Query, "Unpaid Orders", "Orders that haven't been paid yet", "Orders"),
            new(ObjectKind.Form, "Customer Details", "One customer at a time, with their orders below", "Customers"),
            new(ObjectKind.Form, "Order Entry", "Ring up a new order", "Orders"),
            new(ObjectKind.Form, "Book Catalog", "Browse and edit titles with their covers", "Books"),
            new(ObjectKind.Report, "Monthly Sales", "Sales by month and genre with a chart", "Orders by Month"),
            new(ObjectKind.Report, "Invoice", "Printable invoice for one order", "Orders"),
            new(ObjectKind.Report, "Inventory List", "Every title with stock and value", "Books"),
            new(ObjectKind.Macro, "AutoExec", "Opens the Order Entry form on start"),
            new(ObjectKind.Macro, "Print Invoice", "Prints the invoice for the current order"),
            new(ObjectKind.Module, "PricingRules", "Member discounts and sale prices"),
        ],
        Relationships =
        [
            new("Customers", "CustomerID", "Orders", "CustomerID"),
            new("Orders", "OrderID", "Order Details", "OrderID", CascadeDelete: true),
            new("Books", "BookID", "Order Details", "BookID"),
            new("Suppliers", "SupplierID", "Books", "SupplierID"),
        ],
        Diagram = new()
        {
            ["Customers"] = (40, 40),
            ["Orders"] = (320, 70),
            ["Order Details"] = (600, 40),
            ["Books"] = (880, 70),
            ["Suppliers"] = (1160, 40),
        },
    }.Link();

    public static readonly Database Volunteers = new Database
    {
        FileName = "Riverside Volunteers.accdb",
        Title = "Riverside Volunteers",
        Description = "Volunteers, community events and who's signed up for each shift.",
        Color = "#2F7D4A",
        Folder = "Documents\\Volunteering",
        SizeKb = 920,
        Created = D(2021, 3, 2),
        Modified = DateTime.Today.AddDays(-1).AddHours(19).AddMinutes(5),
        LastOpened = DateTime.Today.AddDays(-1).AddHours(19).AddMinutes(5),
        Shared = true,
        Template = "Events",
        StartTable = "Shifts",
        Tables =
        [
            new DbTable
            {
                Name = "Volunteers", Description = "Everyone on the volunteer list.", Modified = DateTime.Today.AddDays(-1).AddHours(18),
                Fields =
                [
                    Id("VolunteerID", "Unique number for each volunteer"),
                    Text("FirstName", "", 50, 110, true),
                    Text("LastName", "", 50, 110, true),
                    Text("Email", "", 120, 210),
                    Text("Phone", "", 20, 130),
                    Text("Skills", "What they're good at", 120, 200),
                    new() { Name = "StartDate", Type = FieldType.DateTime, Description = "First shift", Width = 100 },
                    new() { Name = "Active", Type = FieldType.YesNo, Description = "Still volunteering", DefaultValue = "Yes", Width = 72 },
                    new() { Name = "Hours", Type = FieldType.Number, Size = "Double", Description = "Hours worked this season (from Shifts)", Width = 80 },
                ],
                Rows =
                [
            R(1, "Marcus", "Lopez", "marcus36@example.org", "(401) 555-2137", "Carpentry, Event setup", D(2024, 10, 4), true, 5.5),
            R(2, "Victor", "Turner", "victor43@example.org", "(207) 555-2889", "Carpentry, Cooking", D(2024, 6, 2), false, 0.0),
            R(3, "Isla", "Carter", "isla14@example.org", "(518) 555-8119", "Event setup, Gardening", D(2023, 8, 11), true, 0.0),
            R(4, "Quinn", "Ellis", "quinn50@example.org", "(518) 555-4114", "Carpentry, First aid", D(2025, 2, 19), true, 8.0),
            R(5, "Quinn", "Turner", "quinn88@example.org", "(860) 555-4228", "Event setup, Tutoring", D(2021, 7, 22), false, 6.5),
            R(6, "Kenji", "Walsh", "kenji41@example.org", "(860) 555-3041", "Carpentry, Social media", D(2022, 11, 24), true, 4.0),
            R(7, "Kenji", "Nguyen", "kenji90@example.org", "(603) 555-3085", "Spanish, Tutoring", D(2024, 11, 21), false, 5.0),
            R(8, "Victor", "Diaz", "victor23@example.org", "(518) 555-5930", "Tutoring, Social media", D(2025, 11, 2), true, 8.0),
            R(9, "Jamal", "Hughes", "jamal56@example.org", "(401) 555-6279", "Photography, Gardening", D(2023, 8, 23), true, 0.0),
            R(10, "Quinn", "Reyes", "quinn95@example.org", "(802) 555-2389", "Carpentry, Social media", D(2024, 11, 19), true, 3.0),
            R(11, "Kenji", "Delgado", "kenji97@example.org", "(802) 555-6085", "Spanish, Gardening", D(2021, 12, 27), true, 0.0),
            R(12, "Henry", "Reyes", "henry79@example.org", "(401) 555-2193", "Photography, Tutoring", D(2026, 2, 17), true, 0.0),
            R(13, "Grace", "Cole", "grace90@example.org", "(978) 555-9099", "Tutoring, Spanish", D(2021, 12, 28), true, 3.0),
            R(14, "Ava", "Ellis", "ava55@example.org", "(802) 555-3881", "Social media, Photography", D(2021, 6, 11), true, 0.0),
            R(15, "Leo", "Ellis", "leo59@example.org", "(802) 555-8612", "Social media, Gardening", D(2024, 7, 2), true, 8.0),
            R(16, "Zoe", "Patel", "zoe79@example.org", "(401) 555-9270", "Tutoring, Social media", D(2023, 8, 31), false, 4.0),
                ],
            },
            new DbTable
            {
                Name = "Events", Description = "Community events that need volunteers.", Modified = D(2026, 11, 2),
                Fields =
                [
                    Id("EventID", "Unique number for each event"),
                    Text("EventName", "", 80, 190, true),
                    new() { Name = "EventDate", Type = FieldType.DateTime, Description = "", Required = true, Width = 100 },
                    Text("Location", "", 120, 220),
                    new() { Name = "VolunteersNeeded", Type = FieldType.Number, Description = "How many people we need", Width = 130 },
                    Text("Coordinator", "Staff member in charge", 60, 130),
                ],
                Rows =
                [
            R(1, "River Cleanup Day", D(2026, 9, 12), "Riverside Park, North Bank", 20, "Nora Okafor"),
            R(2, "Fall Food Drive", D(2026, 10, 3), "Community Center", 12, "Henry Walsh"),
            R(3, "Harvest Festival", D(2026, 10, 17), "Town Green", 25, "Priya Shaw"),
            R(4, "Coat Collection", D(2026, 11, 7), "First Street Library", 8, "Henry Walsh"),
            R(5, "Senior Center Visit", D(2026, 11, 14), "Maple Grove Senior Center", 6, "Grace Turner"),
            R(6, "Thanksgiving Meal Prep", D(2026, 11, 25), "Community Center Kitchen", 15, "Priya Shaw"),
            R(7, "Holiday Toy Wrap", D(2026, 12, 12), "Town Hall", 18, "Nora Okafor"),
            R(8, "Winter Shelter Night", D(2026, 12, 19), "St. Anne's Hall", 10, "Grace Turner"),
                ],
            },
            new DbTable
            {
                Name = "Shifts", Description = "Who is working which event, and when.", Modified = DateTime.Today.AddDays(-1).AddHours(19),
                Fields =
                [
                    Id("ShiftID", "Unique number for each shift"),
                    Look("EventID", "Events.EventID", "Which event", 90),
                    Look("VolunteerID", "Volunteers.VolunteerID", "Who", 104),
                    new() { Name = "StartTime", Type = FieldType.DateTime, Format = "General Date", Description = "", Width = 160 },
                    new() { Name = "Hours", Type = FieldType.Number, Size = "Double", Description = "Length of the shift", Width = 72 },
                    Text("Role", "", 40, 110),
                    new() { Name = "CheckedIn", Type = FieldType.YesNo, Description = "Showed up and signed in", Width = 90 },
                ],
                Rows =
                [
            R(1, 1, 15, T(2026, 9, 12, 15, 30), 3.0, "Sign-in desk", true),
            R(2, 1, 5, T(2026, 9, 12, 8, 30), 4.0, "Setup", true),
            R(3, 1, 13, T(2026, 9, 12, 15, 0), 3.0, "Setup", true),
            R(4, 1, 4, T(2026, 9, 12, 9, 0), 4.0, "Greeter", true),
            R(5, 2, 15, T(2026, 10, 3, 13, 30), 2.5, "Sorting", true),
            R(6, 2, 7, T(2026, 10, 3, 15, 30), 2.0, "Driver", true),
            R(7, 2, 1, T(2026, 10, 3, 10, 30), 3.0, "Sorting", true),
            R(8, 3, 8, T(2026, 10, 17, 13, 0), 4.0, "Driver", true),
            R(9, 3, 16, T(2026, 10, 17, 9, 30), 4.0, "Setup", false),
            R(10, 3, 4, T(2026, 10, 17, 13, 0), 2.0, "Greeter", true),
            R(11, 3, 5, T(2026, 10, 17, 13, 0), 2.5, "Greeter", true),
            R(12, 4, 7, T(2026, 11, 7, 13, 30), 3.0, "Sorting", false),
            R(13, 4, 8, T(2026, 11, 7, 10, 0), 4.0, "Driver", true),
            R(14, 4, 6, T(2026, 11, 7, 10, 0), 2.0, "Sign-in desk", true),
            R(15, 5, 1, T(2026, 11, 14, 8, 0), 2.5, "Setup", true),
            R(16, 5, 4, T(2026, 11, 14, 15, 0), 2.0, "Driver", true),
            R(17, 6, 6, T(2026, 11, 25, 9, 30), 2.0, "Greeter", true),
            R(18, 6, 10, T(2026, 11, 25, 15, 30), 3.0, "Driver", false),
            R(19, 6, 15, T(2026, 11, 25, 8, 0), 2.5, "Greeter", true),
            R(20, 7, 4, T(2026, 12, 12, 10, 30), 2.0, "Sign-in desk", false),
            R(21, 7, 13, T(2026, 12, 12, 8, 30), 3.0, "Greeter", false),
            R(22, 7, 10, T(2026, 12, 12, 13, 0), 4.0, "Driver", false),
            R(23, 8, 15, T(2026, 12, 19, 9, 30), 4.0, "Cleanup", false),
            R(24, 8, 12, T(2026, 12, 19, 13, 30), 4.0, "Sorting", false),
            R(25, 8, 3, T(2026, 12, 19, 10, 0), 3.0, "Sorting", false),
                ],
            },
        ],
        Objects =
        [
            new(ObjectKind.Query, "Upcoming Shifts", "Shifts from today on, with names and events", "Shifts"),
            new(ObjectKind.Query, "Hours by Volunteer", "Total hours per volunteer this season", "Shifts"),
            new(ObjectKind.Query, "Events Short on Help", "Events with fewer volunteers than needed", "Events"),
            new(ObjectKind.Form, "Volunteer Sign-up", "Add a new volunteer", "Volunteers"),
            new(ObjectKind.Form, "Event Roster", "An event with everyone working it", "Events"),
            new(ObjectKind.Report, "Sign-in Sheet", "Printable sheet for the check-in desk", "Upcoming Shifts"),
            new(ObjectKind.Report, "Volunteer Hours", "Hours per volunteer for thank-you letters", "Hours by Volunteer"),
            new(ObjectKind.Macro, "Send Reminders", "Emails everyone working tomorrow"),
        ],
        Relationships =
        [
            new("Events", "EventID", "Shifts", "EventID", CascadeDelete: true),
            new("Volunteers", "VolunteerID", "Shifts", "VolunteerID"),
        ],
        Diagram = new()
        {
            ["Volunteers"] = (40, 40),
            ["Shifts"] = (340, 90),
            ["Events"] = (640, 40),
        },
    }.Link();

    public static readonly Database HomeInventory = new Database
    {
        FileName = "Home Inventory.accdb",
        Title = "Home Inventory",
        Description = "Everything in the house, room by room, with prices and warranties for insurance.",
        Color = "#2563EB",
        Folder = "Documents\\Home",
        SizeKb = 3260,
        Created = D(2019, 6, 14),
        Modified = DateTime.Today.AddDays(-4).AddHours(20).AddMinutes(30),
        LastOpened = DateTime.Today.AddDays(-4).AddHours(20).AddMinutes(30),
        Starred = true,
        Template = "Asset tracking",
        StartTable = "Items",
        Tables =
        [
            new DbTable
            {
                Name = "Rooms", Description = "Rooms in the house.", Modified = D(2025, 2, 3),
                Fields =
                [
                    Id("RoomID", "Unique number for each room"),
                    Text("RoomName", "", 40, 150, true),
                    Text("Floor", "Main, Upstairs or Lower", 20, 100),
                ],
                Rows =
                [
            R(1, "Living Room", "Main"),
            R(2, "Kitchen", "Main"),
            R(3, "Office", "Upstairs"),
            R(4, "Primary Bedroom", "Upstairs"),
            R(5, "Garage", "Main"),
            R(6, "Basement", "Lower"),
            R(7, "Kids' Room", "Upstairs"),
                ],
            },
            new DbTable
            {
                Name = "Items", Description = "Things worth recording for insurance.", Modified = DateTime.Today.AddDays(-4).AddHours(20),
                Fields =
                [
                    Id("ItemID", "Unique number for each item"),
                    Text("ItemName", "", 80, 160, true),
                    Look("RoomID", "Rooms.RoomID", "Where it is", 84),
                    Text("Category", "", 40, 110),
                    Text("Brand", "", 40, 100),
                    new() { Name = "PurchaseDate", Type = FieldType.DateTime, Description = "", Width = 110 },
                    new() { Name = "Price", Type = FieldType.Currency, Description = "What we paid", Width = 96 },
                    Text("SerialNumber", "For electronics, appliances and tools", 40, 130),
                    new() { Name = "Photos", Type = FieldType.Attachment, Description = "Photos and receipts", Width = 80 },
                    new() { Name = "Insured", Type = FieldType.YesNo, Description = "Listed on the insurance rider", Width = 76 },
                ],
                Rows =
                [
            R(1, "65\" TV", 1, "Electronics", "Sonara", D(2019, 12, 21), 1099.00m, "JRH886931", 0, true),
            R(2, "Sectional sofa", 1, "Furniture", "Halden", D(2025, 5, 23), 2150.00m, null, 3, true),
            R(3, "Record player", 1, "Electronics", "Audiotek", D(2026, 6, 29), 329.00m, "NLA618317", 2, false),
            R(4, "Refrigerator", 2, "Appliances", "Frostline", D(2021, 1, 14), 1899.00m, "SGM936587", 2, true),
            R(5, "Stand mixer", 2, "Appliances", "BakeWell", D(2022, 10, 26), 429.99m, "JWZ389688", 3, true),
            R(6, "Espresso machine", 2, "Appliances", "Crema", D(2019, 2, 11), 649.00m, "TGC353080", 0, true),
            R(7, "Laptop", 3, "Electronics", "Northbook", D(2024, 6, 24), 1349.00m, "UHZ599219", 0, true),
            R(8, "Standing desk", 3, "Furniture", "Liftwork", D(2024, 1, 10), 599.00m, null, 1, true),
            R(9, "Laser printer", 3, "Electronics", "Inkwise", D(2020, 1, 17), 249.99m, "KHN825391", 1, false),
            R(10, "Queen bed frame", 4, "Furniture", "Halden", D(2022, 6, 8), 899.00m, null, 3, true),
            R(11, "Jewelry box", 4, "Valuables", null, D(2023, 2, 20), 180.00m, null, 0, false),
            R(12, "Lawn mower", 5, "Tools", "GreenCut", D(2025, 3, 17), 459.00m, "TMP882169", 3, true),
            R(13, "Table saw", 5, "Tools", "Ironbench", D(2022, 9, 16), 699.00m, "MZR384076", 2, true),
            R(14, "Road bike", 5, "Sports", "Velo", D(2021, 10, 26), 1249.00m, "HDG430876", 1, true),
            R(15, "Washer", 6, "Appliances", "Frostline", D(2025, 1, 3), 849.00m, "ZFG326895", 0, true),
            R(16, "Dryer", 6, "Appliances", "Frostline", D(2022, 2, 6), 799.00m, "VTW396745", 1, true),
            R(17, "Dehumidifier", 6, "Appliances", "DryAir", D(2021, 3, 6), 279.00m, "KHM288158", 2, false),
            R(18, "Bunk bed", 7, "Furniture", "Halden", D(2019, 2, 27), 649.00m, null, 3, true),
            R(19, "Game console", 7, "Electronics", "Pixel", D(2020, 6, 2), 499.99m, "JBB680238", 2, true),
                ],
            },
            new DbTable
            {
                Name = "Warranties", Description = "Warranties and protection plans.", Modified = D(2026, 8, 11),
                Fields =
                [
                    Id("WarrantyID", "Unique number for each warranty"),
                    Look("ItemID", "Items.ItemID", "Which item", 80),
                    Text("Provider", "", 60, 150),
                    new() { Name = "Expires", Type = FieldType.DateTime, Description = "", Width = 100 },
                    Text("Phone", "Claims line", 20, 130),
                    new() { Name = "Documents", Type = FieldType.Attachment, Description = "Warranty papers", Width = 96 },
                ],
                Rows =
                [
            R(1, 3, "Retailer plan", D(2027, 6, 29), "(800) 555-1200", 2),
            R(2, 4, "Retailer plan", D(2026, 1, 13), "(800) 555-6582", 1),
            R(3, 6, "Retailer plan", D(2020, 2, 11), "(800) 555-2070", 1),
            R(4, 7, "Manufacturer", D(2026, 6, 24), "(800) 555-3444", 2),
            R(5, 14, "Manufacturer", D(2023, 10, 26), "(800) 555-2940", 2),
            R(6, 19, "Retailer plan", D(2025, 6, 1), "(800) 555-8253", 1),
                ],
            },
        ],
        Objects =
        [
            new(ObjectKind.Query, "Value by Room", "Total value of the items in each room", "Items"),
            new(ObjectKind.Query, "Expiring Warranties", "Warranties that run out in the next 6 months", "Warranties"),
            new(ObjectKind.Form, "Add Item", "Add something with photos", "Items"),
            new(ObjectKind.Report, "Insurance Summary", "Every insured item with value and photos", "Items"),
            new(ObjectKind.Report, "Room by Room", "The whole house, one room per page", "Value by Room"),
        ],
        Relationships =
        [
            new("Rooms", "RoomID", "Items", "RoomID"),
            new("Items", "ItemID", "Warranties", "ItemID", CascadeDelete: true),
        ],
        Diagram = new()
        {
            ["Rooms"] = (40, 60),
            ["Items"] = (320, 40),
            ["Warranties"] = (620, 80),
        },
    }.Link();

    public static readonly Database Fleet = new Database
    {
        FileName = "Fleet Maintenance.accdb",
        Title = "Fleet Maintenance",
        Description = "Company vehicles, drivers and every service, inspection and repair.",
        Color = "#7C3AED",
        Folder = "Documents\\Work",
        SizeKb = 2410,
        Created = D(2024, 2, 20),
        Modified = DateTime.Today.AddDays(-9).AddHours(14).AddMinutes(2),
        LastOpened = DateTime.Today.AddDays(-9).AddHours(14).AddMinutes(2),
        Template = "Asset tracking",
        StartTable = "Service Records",
        Tables =
        [
            new DbTable
            {
                Name = "Vehicles", Description = "Every vehicle in the fleet.", Modified = DateTime.Today.AddDays(-9).AddHours(13),
                Fields =
                [
                    Id("VehicleID", "Unique number for each vehicle"),
                    Text("Unit", "Unit number painted on the door", 10, 72, true),
                    new() { Name = "Year", Type = FieldType.Number, Size = "Integer", Description = "Model year", Width = 66 },
                    Text("Make", "", 30, 110),
                    Text("Model", "", 40, 140),
                    Text("VIN", "17-character vehicle ID", 17, 190),
                    Text("Plate", "", 12, 100),
                    new() { Name = "Mileage", Type = FieldType.Number, Format = "#,##0", Description = "Odometer at last service", Width = 90 },
                    new() { Name = "InService", Type = FieldType.YesNo, Description = "On the road (not parked for repair)", DefaultValue = "Yes", Width = 88 },
                ],
                Rows =
                [
            R(1, "T-101", 2021, "Ford", "F-250", "4WDGPPTFLSMELA357", "NH 1534D", 87524, true),
            R(2, "T-102", 2021, "Ford", "F-250", "V6ERTN4HRKUKEDLWV", "NH 3037H", 91715, true),
            R(3, "T-103", 2023, "Chevrolet", "Silverado 2500", "2U985FC4XTBFRBUCM", "NH 9502H", 84917, true),
            R(4, "V-201", 2020, "Ram", "ProMaster 2500", "M48F7Z3YXGLY38V2C", "NH 2442F", 78164, true),
            R(5, "V-202", 2022, "Ford", "Transit 250", "XH29A63DN085DPUJV", "NH 8941B", 19567, true),
            R(6, "V-203", 2024, "Ford", "Transit 350", "SLWA3FRH6HK8V9U37", "NH 4993H", 49917, true),
            R(7, "B-301", 2019, "Freightliner", "M2 106 Box", "1N9JEU3Y9UAVW8K57", "NH 6446J", 110883, false),
            R(8, "C-401", 2022, "Toyota", "Camry", "6XNS1R3CX711K8CJ9", "VT 6439B", 127423, true),
            R(9, "C-402", 2023, "Toyota", "RAV4 Hybrid", "G6AK3KE7TY2FY1X8C", "VT 2121D", 87334, true),
                ],
            },
            new DbTable
            {
                Name = "Drivers", Description = "Employees allowed to drive company vehicles.", Modified = D(2026, 10, 14),
                Fields =
                [
                    Id("DriverID", "Unique number for each driver"),
                    Text("FirstName", "", 50, 110, true),
                    Text("LastName", "", 50, 110, true),
                    Text("LicenseClass", "", 20, 120),
                    new() { Name = "LicenseExpires", Type = FieldType.DateTime, Description = "", Width = 120 },
                    Text("Phone", "", 20, 130),
                    new() { Name = "Active", Type = FieldType.YesNo, Description = "", DefaultValue = "Yes", Width = 72 },
                ],
                Rows =
                [
            R(1, "Henry", "Diaz", "Class A CDL", D(2029, 5, 7), "(207) 555-2646", true),
            R(2, "Owen", "Garcia", "Class D", D(2027, 1, 29), "(207) 555-6314", true),
            R(3, "Caleb", "Carter", "Class D", D(2028, 12, 4), "(603) 555-8056", true),
            R(4, "Emma", "Iverson", "Class C", D(2029, 3, 23), "(518) 555-3950", true),
            R(5, "Farah", "Garcia", "Class A CDL", D(2030, 5, 2), "(401) 555-7267", true),
            R(6, "Tess", "Brooks", "Class B CDL", D(2029, 9, 15), "(518) 555-3344", false),
            R(7, "Henry", "Patel", "Class D", D(2029, 6, 29), "(603) 555-1153", true),
            R(8, "Caleb", "Patel", "Class D", D(2029, 12, 24), "(802) 555-2210", true),
                ],
            },
            new DbTable
            {
                Name = "Service Records", Description = "Every service, inspection and repair.", Modified = DateTime.Today.AddDays(-9).AddHours(14),
                Fields =
                [
                    Id("ServiceID", "Unique number for each service"),
                    Look("VehicleID", "Vehicles.VehicleID", "Which vehicle", 90),
                    Look("DriverID", "Drivers.DriverID", "Who brought it in", 84),
                    new() { Name = "ServiceDate", Type = FieldType.DateTime, Description = "", Required = true, Width = 104 },
                    Text("ServiceType", "", 60, 170),
                    new() { Name = "Odometer", Type = FieldType.Number, Description = "Miles at service", Width = 90 },
                    new() { Name = "Cost", Type = FieldType.Currency, Description = "Parts and labor", Width = 90 },
                    Text("Shop", "", 60, 160),
                    new() { Name = "Notes", Type = FieldType.LongText, Description = "", Width = 240 },
                ],
                Rows =
                [
            R(1, 7, 2, D(2026, 2, 6), "Coolant flush", 103081, 163.99m, "Coastal Tire & Auto", "Next service due in 5,000 miles."),
            R(2, 7, 6, D(2026, 2, 20), "Coolant flush", 104419, 139.00m, "Coastal Tire & Auto", "Next service due in 5,000 miles."),
            R(3, 4, 8, D(2026, 2, 20), "Tire rotation", 74689, 40.00m, "Main St. Garage", null),
            R(4, 5, 2, D(2026, 2, 23), "DOT annual inspection", 15721, 145.00m, "Fleet Pro Service", "Customer reported pulling to the left."),
            R(5, 9, 3, D(2026, 3, 2), "Transmission service", 86912, 289.00m, "Main St. Garage", "Replaced wiper blades too."),
            R(6, 8, 6, D(2026, 3, 4), "Transmission service", 119750, 289.00m, "Fleet Pro Service", null),
            R(7, 4, 6, D(2026, 3, 21), "State inspection", 78118, 47.50m, "Fleet Pro Service", null),
            R(8, 4, 1, D(2026, 4, 4), "Battery", 73817, 219.00m, "Fleet Pro Service", null),
            R(9, 7, 2, D(2026, 5, 6), "DOT annual inspection", 104635, 145.00m, "Coastal Tire & Auto", "Next service due in 5,000 miles."),
            R(10, 2, 6, D(2026, 5, 19), "DOT annual inspection", 85473, 162.50m, "Main St. Garage", null),
            R(11, 6, 2, D(2026, 6, 5), "Brake pads", 44565, 409.99m, "Fleet Pro Service", null),
            R(12, 7, 1, D(2026, 7, 13), "Transmission service", 107324, 313.99m, "In-house shop", null),
            R(13, 5, 1, D(2026, 7, 26), "Transmission service", 15070, 289.00m, "Main St. Garage", "Next service due in 5,000 miles."),
            R(14, 2, 5, D(2026, 8, 2), "DOT annual inspection", 89804, 150.00m, "Main St. Garage", null),
            R(15, 8, 5, D(2026, 8, 10), "Battery", 123326, 243.99m, "Coastal Tire & Auto", null),
            R(16, 3, 6, D(2026, 10, 3), "Coolant flush", 76696, 151.50m, "Fleet Pro Service", "Replaced wiper blades too."),
            R(17, 6, 6, D(2026, 10, 10), "Tire rotation", 44041, 45.00m, "In-house shop", "Replaced wiper blades too."),
            R(18, 6, 3, D(2026, 10, 21), "State inspection", 46555, 35.00m, "Fleet Pro Service", "Next service due in 5,000 miles."),
            R(19, 8, 7, D(2026, 11, 1), "Battery", 124892, 243.99m, "Main St. Garage", "Customer reported pulling to the left."),
            R(20, 8, 4, D(2026, 11, 11), "Transmission service", 121651, 289.00m, "Fleet Pro Service", "Next service due in 5,000 miles."),
            R(21, 4, 1, D(2026, 11, 18), "DOT annual inspection", 72790, 145.00m, "Fleet Pro Service", null),
            R(22, 5, 2, D(2026, 11, 22), "Brake pads", 18922, 397.50m, "In-house shop", null),
                ],
            },
        ],
        Objects =
        [
            new(ObjectKind.Query, "Due for Service", "Vehicles past 5,000 miles or 6 months since their last service", "Service Records"),
            new(ObjectKind.Query, "Cost by Vehicle", "What each vehicle has cost this year", "Service Records"),
            new(ObjectKind.Query, "Licenses Expiring", "Driver licenses that expire in the next 90 days", "Drivers"),
            new(ObjectKind.Form, "Log a Service", "Record a service, repair or inspection", "Service Records"),
            new(ObjectKind.Form, "Vehicle Card", "One vehicle with its full service history", "Vehicles"),
            new(ObjectKind.Report, "Maintenance History", "Every service for one vehicle, for resale or audits", "Service Records"),
            new(ObjectKind.Report, "Annual Fleet Cost", "Costs by vehicle and type with a chart", "Cost by Vehicle"),
            new(ObjectKind.Macro, "Weekly Due List", "Prints Due for Service every Monday"),
        ],
        Relationships =
        [
            new("Vehicles", "VehicleID", "Service Records", "VehicleID"),
            new("Drivers", "DriverID", "Service Records", "DriverID", CascadeUpdate: false),
        ],
        Diagram = new()
        {
            ["Vehicles"] = (40, 40),
            ["Service Records"] = (340, 70),
            ["Drivers"] = (640, 40),
        },
    }.Link();

    public static readonly Database[] All = [Bookshop, Volunteers, HomeInventory, Fleet];

    /// <summary>Most recently opened first.</summary>
    public static IEnumerable<Database> Recent => All.OrderByDescending(d => d.LastOpened);
}
