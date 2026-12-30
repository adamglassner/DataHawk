using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>Making forms: the one-click form and the form wizard's layouts (columnar, tabular, datasheet, split).</summary>
public static class Forms
{
    public static FormDef Def(DbObject o) => Defs.Read<FormDef>(o.Definition);

    public static string KindFor(FieldDef? f) => f?.Type switch
    {
        FieldType.YesNo => "CheckBox",
        FieldType.Lookup => "ComboBox",
        FieldType.ShortText when f.ValueList.Length > 0 => "ComboBox",
        _ => "TextBox",
    };

    /// <summary>A form for a table or query, laid out like Access's Form tool.</summary>
    public static FormDef AutoForm(DhDatabase db, string source, string layout = "Columnar", IEnumerable<string>? fields = null, string? title = null)
    {
        var t = db.Table(source);
        var names = (fields ?? Queries.FieldsOf(db, source)).ToList();
        var def = new FormDef { RecordSource = source, Layout = layout, Title = title ?? source };
        if (layout == "Datasheet") return def;
        if (layout == "Tabular")
        {
            double x = 0;
            foreach (var n in names)
            {
                var f = t?.Field(n);
                double w = f?.Type switch { FieldType.YesNo => 70, FieldType.AutoNumber or FieldType.Number or FieldType.Currency => 100, FieldType.DateTime => 120, FieldType.LongText => 240, _ => 160 };
                def.Controls.Add(new FormControl { Kind = KindFor(f), Name = n, Field = n, Caption = f?.DisplayName ?? n, X = x, Y = 0, W = w, H = 30, Locked = f?.Type == FieldType.AutoNumber });
                x += w + 8;
            }
            def.Width = Math.Max(480, x);
            def.Height = 40;
            return def;
        }
        // Columnar (and Split): labels on the left, controls on the right, two columns when there are many fields.
        int perColumn = names.Count > 9 ? (names.Count + 1) / 2 : names.Count;
        double y = 0, labelW = 140, controlW = 260, colGap = 40;
        for (int i = 0; i < names.Count; i++)
        {
            int col = i / Math.Max(1, perColumn);
            if (i % Math.Max(1, perColumn) == 0) y = 0;
            string n = names[i];
            var f = t?.Field(n);
            double x = col * (labelW + controlW + colGap);
            double h = f?.Type == FieldType.LongText ? 76 : 32;
            def.Controls.Add(new FormControl { Kind = "Label", Name = "lbl" + n, Caption = f?.DisplayName ?? n, X = x, Y = y + 6, W = labelW - 10, H = 22 });
            def.Controls.Add(new FormControl
            {
                Kind = KindFor(f), Name = n, Field = n, X = x + labelW, Y = y, W = f?.Type == FieldType.YesNo ? 30 : controlW, H = f?.Type == FieldType.YesNo ? 30 : h,
                Locked = f?.Type is FieldType.AutoNumber or FieldType.Attachment,
            });
            y += h + 10;
        }
        int columns = names.Count == 0 ? 1 : (names.Count - 1) / Math.Max(1, perColumn) + 1;
        def.Width = columns * (labelW + controlW) + (columns - 1) * colGap;
        def.Height = Math.Max(120, def.Controls.Where(c => c.Kind != "Label").Select(c => c.Y + c.H).DefaultIfEmpty(0).Max() + 10);
        return def;
    }

    /// <summary>Adds a subform showing the related records of another table under the main controls.</summary>
    public static void AddSubform(FormDef def, string source, string masterField, string childField, string caption)
    {
        double y = def.Height + 16;
        def.Controls.Add(new FormControl { Kind = "Label", Name = "lbl" + source, Caption = caption, X = 0, Y = y, W = 300, H = 24, Bold = true });
        def.Controls.Add(new FormControl { Kind = "Subform", Name = "sub" + source, SubformSource = source, LinkMasterField = masterField, LinkChildField = childField, X = 0, Y = y + 28, W = Math.Max(560, def.Width), H = 220 });
        def.Height = y + 28 + 220 + 10;
    }

    public static void AddButton(FormDef def, string caption, string onClick)
    {
        double x = def.Controls.Where(c => c.Kind == "Button").Select(c => c.X + c.W + 10).DefaultIfEmpty(0).Max();
        double y = def.Height + 12;
        foreach (var b in def.Controls.Where(c => c.Kind == "Button")) y = Math.Min(y, b.Y);
        def.Controls.Add(new FormControl { Kind = "Button", Name = "btn" + caption.Replace(" ", ""), Caption = caption, OnClick = onClick, X = x, Y = y, W = Math.Max(140, caption.Length * 8 + 40), H = 34 });
        def.Height = Math.Max(def.Height, y + 34 + 10);
    }
}
