using System.Globalization;
using DataHawk.Models;

namespace DataHawk.Services.Scripting;

public sealed partial class BasicRuntime
{
    private delegate object? Builtin(BasicRuntime rt, List<object?> a);

    private static object? A(List<object?> a, int i) => i < a.Count ? a[i] : null;
    private static bool Has(List<object?> a, int i) => i < a.Count && a[i] != null;
    private static string S(List<object?> a, int i) => Str(A(a, i));
    private static double N(List<object?> a, int i) => Num(A(a, i));
    private static DateTime D(List<object?> a, int i) => ToDate(U(A(a, i))) ?? throw new BasicException($"\"{S(a, i)}\" isn't a date.");

    private static readonly Dictionary<string, Builtin> Builtins = new(StringComparer.OrdinalIgnoreCase)
    {
        // ----- Talking to the person -----
        ["MsgBox"] = (rt, a) => (double)rt.Host.MessageBox(S(a, 0), Has(a, 1) ? (int)N(a, 1) : 0, Has(a, 2) ? S(a, 2) : "DataHawk"),
        ["InputBox"] = (rt, a) => rt.Host.InputBox(S(a, 0), Has(a, 1) ? S(a, 1) : "DataHawk", Has(a, 2) ? S(a, 2) : "") ?? "",
        ["Beep"] = (rt, a) => { rt.Host.Beep(); return null; },

        // ----- Text -----
        ["Len"] = (rt, a) => A(a, 0) is DBNull ? DBNull.Value : (double)S(a, 0).Length,
        ["Left"] = (rt, a) => { var s = S(a, 0); return s[..Math.Clamp((int)N(a, 1), 0, s.Length)]; },
        ["Right"] = (rt, a) => { var s = S(a, 0); return s[^Math.Clamp((int)N(a, 1), 0, s.Length)..]; },
        ["Mid"] = (rt, a) => SqlFunctions.Mid(S(a, 0), (int)N(a, 1), Has(a, 2) ? (int)N(a, 2) : int.MaxValue),
        ["UCase"] = (rt, a) => S(a, 0).ToUpper(Cul),
        ["LCase"] = (rt, a) => S(a, 0).ToLower(Cul),
        ["Trim"] = (rt, a) => S(a, 0).Trim(),
        ["LTrim"] = (rt, a) => S(a, 0).TrimStart(),
        ["RTrim"] = (rt, a) => S(a, 0).TrimEnd(),
        ["Space"] = (rt, a) => new string(' ', Math.Max(0, (int)N(a, 0))),
        ["String"] = (rt, a) => new string(S(a, 1).FirstOrDefault(' '), Math.Max(0, (int)N(a, 0))),
        ["StrReverse"] = (rt, a) => new string(S(a, 0).Reverse().ToArray()),
        ["InStr"] = (rt, a) =>
        {
            // InStr([start,] text, find)
            if (a.Count >= 3 && IsNumeric(A(a, 0)) && A(a, 0) is not string)
            {
                int start = Math.Max(1, (int)N(a, 0));
                string t = S(a, 1);
                return start > t.Length ? 0.0 : (double)(t.IndexOf(S(a, 2), start - 1, StringComparison.CurrentCultureIgnoreCase) + 1);
            }
            return (double)(S(a, 0).IndexOf(S(a, 1), StringComparison.CurrentCultureIgnoreCase) + 1);
        },
        ["InStrRev"] = (rt, a) => (double)(S(a, 0).LastIndexOf(S(a, 1), StringComparison.CurrentCultureIgnoreCase) + 1),
        ["Replace"] = (rt, a) => S(a, 0).Replace(S(a, 1), S(a, 2), StringComparison.CurrentCultureIgnoreCase),
        ["Split"] = (rt, a) =>
        {
            var parts = S(a, 0).Split(Has(a, 1) ? S(a, 1) : " ");
            var arr = new BasicArray(parts.Length);
            for (int i = 0; i < parts.Length; i++) arr.Items[i] = parts[i];
            return arr;
        },
        ["Join"] = (rt, a) => A(a, 0) is BasicArray arr ? string.Join(Has(a, 1) ? S(a, 1) : " ", arr.Items.Select(Str)) : S(a, 0),
        ["Chr"] = (rt, a) => ((char)(int)N(a, 0)).ToString(),
        ["Asc"] = (rt, a) => S(a, 0).Length > 0 ? (double)S(a, 0)[0] : throw new BasicException("Asc needs some text."),
        ["StrComp"] = (rt, a) => (double)Math.Sign(string.Compare(S(a, 0), S(a, 1), Has(a, 2) && N(a, 2) == 0 ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase)),
        ["StrConv"] = (rt, a) => N(a, 1) switch
        {
            1 => S(a, 0).ToUpper(Cul),
            2 => S(a, 0).ToLower(Cul),
            3 => Cul.TextInfo.ToTitleCase(S(a, 0).ToLower(Cul)),
            _ => S(a, 0),
        },
        ["Format"] = (rt, a) => A(a, 0) is DBNull or null ? "" : Has(a, 1) ? SqlFunctions.Format(U(A(a, 0)) is DateTime dt ? dt.ToString(Values.DateStore, Inv) : U(A(a, 0)), S(a, 1)) ?? "" : Str(A(a, 0)),
        ["FormatNumber"] = (rt, a) => Num(A(a, 0)).ToString("N" + (Has(a, 1) ? (int)N(a, 1) : 2), Cul),
        ["FormatCurrency"] = (rt, a) => Num(A(a, 0)).ToString("C" + (Has(a, 1) ? (int)N(a, 1) : 2), Cul),
        ["FormatPercent"] = (rt, a) => (Num(A(a, 0)) * 100).ToString("0." + new string('0', Has(a, 1) ? (int)N(a, 1) : 2), Cul) + "%",
        ["FormatDateTime"] = (rt, a) => (int)(Has(a, 1) ? N(a, 1) : 0) switch
        {
            1 => D(a, 0).ToString("D", Cul),
            2 => D(a, 0).ToString("d", Cul),
            3 => D(a, 0).ToString("h:mm:ss tt", Cul),
            4 => D(a, 0).ToString("HH:mm", Cul),
            _ => Str(D(a, 0)),
        },

        // ----- Conversion and testing -----
        ["CStr"] = (rt, a) => S(a, 0),
        ["Str"] = (rt, a) => (N(a, 0) >= 0 ? " " : "") + Str(N(a, 0)),
        ["CInt"] = (rt, a) => Math.Round(N(a, 0), MidpointRounding.ToEven),
        ["CLng"] = (rt, a) => Math.Round(N(a, 0), MidpointRounding.ToEven),
        ["CDbl"] = (rt, a) => N(a, 0),
        ["CSng"] = (rt, a) => N(a, 0),
        ["CCur"] = (rt, a) => Math.Round(N(a, 0), 4),
        ["CDec"] = (rt, a) => N(a, 0),
        ["CByte"] = (rt, a) => Math.Clamp(Math.Round(N(a, 0)), 0, 255),
        ["CBool"] = (rt, a) => Bool(A(a, 0)),
        ["CDate"] = (rt, a) => D(a, 0),
        ["CVar"] = (rt, a) => A(a, 0),
        ["Val"] = (rt, a) => SqlFunctions.Val(S(a, 0)),
        ["IsNull"] = (rt, a) => U(A(a, 0)) is DBNull,
        ["IsEmpty"] = (rt, a) => A(a, 0) == null,
        ["IsMissing"] = (rt, a) => A(a, 0) is MissingArg or null,
        ["IsNumeric"] = (rt, a) => U(A(a, 0)) is not DBNull and not null && IsNumeric(A(a, 0)) && !(A(a, 0) is string s && s.Trim().Length == 0),
        ["IsDate"] = (rt, a) => ToDate(U(A(a, 0))) != null && U(A(a, 0)) is not double,
        ["IsArray"] = (rt, a) => A(a, 0) is BasicArray,
        ["IsObject"] = (rt, a) => A(a, 0) is BasicObject,
        ["TypeName"] = (rt, a) => U(A(a, 0)) switch
        {
            null => "Empty",
            DBNull => "Null",
            string => "String",
            double d => d == Math.Floor(d) ? "Long" : "Double",
            bool => "Boolean",
            DateTime => "Date",
            BasicArray => "Variant()",
            BasicObject o => o.TypeName,
            var v => v.GetType().Name,
        },
        ["VarType"] = (rt, a) => U(A(a, 0)) switch { null => 0.0, DBNull => 1.0, double => 5.0, string => 8.0, bool => 11.0, DateTime => 7.0, _ => 9.0 },
        ["Nz"] = (rt, a) => U(A(a, 0)) is DBNull or null ? (Has(a, 1) ? A(a, 1) : 0.0) : A(a, 0),
        ["IIf"] = (rt, a) => Bool(A(a, 0)) ? A(a, 1) : A(a, 2),
        ["Choose"] = (rt, a) => { int i = (int)N(a, 0); return i >= 1 && i < a.Count ? a[i] : DBNull.Value; },
        ["Switch"] = (rt, a) =>
        {
            for (int i = 0; i + 1 < a.Count; i += 2) if (Bool(a[i])) return a[i + 1];
            return DBNull.Value;
        },

        // ----- Numbers -----
        ["Abs"] = (rt, a) => Math.Abs(N(a, 0)),
        ["Int"] = (rt, a) => Math.Floor(N(a, 0)),
        ["Fix"] = (rt, a) => Math.Truncate(N(a, 0)),
        ["Round"] = (rt, a) => Math.Round(N(a, 0), Has(a, 1) ? (int)N(a, 1) : 0, MidpointRounding.ToEven),
        ["Sqr"] = (rt, a) => N(a, 0) < 0 ? throw new BasicException("Sqr needs a number that isn't negative.") : Math.Sqrt(N(a, 0)),
        ["Sgn"] = (rt, a) => (double)Math.Sign(N(a, 0)),
        ["Exp"] = (rt, a) => Math.Exp(N(a, 0)),
        ["Log"] = (rt, a) => Math.Log(N(a, 0)),
        ["Sin"] = (rt, a) => Math.Sin(N(a, 0)),
        ["Cos"] = (rt, a) => Math.Cos(N(a, 0)),
        ["Tan"] = (rt, a) => Math.Tan(N(a, 0)),
        ["Atn"] = (rt, a) => Math.Atan(N(a, 0)),
        ["Rnd"] = (rt, a) => Random.Shared.NextDouble(),
        ["Randomize"] = (rt, a) => null,
        ["Hex"] = (rt, a) => ((long)N(a, 0)).ToString("X", Inv),
        ["Oct"] = (rt, a) => Convert.ToString((long)N(a, 0), 8),
        ["Max"] = (rt, a) => a.Count == 0 ? null : a.Select(Num).Max(),
        ["Min"] = (rt, a) => a.Count == 0 ? null : a.Select(Num).Min(),

        // ----- Dates -----
        ["Now"] = (rt, a) => DateTime.Now,
        ["Date"] = (rt, a) => DateTime.Today,
        ["Time"] = (rt, a) => DateTime.Now,
        ["Timer"] = (rt, a) => DateTime.Now.TimeOfDay.TotalSeconds,
        ["Year"] = (rt, a) => (double)D(a, 0).Year,
        ["Month"] = (rt, a) => (double)D(a, 0).Month,
        ["Day"] = (rt, a) => (double)D(a, 0).Day,
        ["Hour"] = (rt, a) => (double)D(a, 0).Hour,
        ["Minute"] = (rt, a) => (double)D(a, 0).Minute,
        ["Second"] = (rt, a) => (double)D(a, 0).Second,
        ["Weekday"] = (rt, a) => (double)((int)D(a, 0).DayOfWeek + 1),
        ["MonthName"] = (rt, a) => Has(a, 1) && Bool(A(a, 1)) ? Cul.DateTimeFormat.GetAbbreviatedMonthName((int)N(a, 0)) : Cul.DateTimeFormat.GetMonthName((int)N(a, 0)),
        ["WeekdayName"] = (rt, a) => Cul.DateTimeFormat.GetDayName((DayOfWeek)(((int)N(a, 0) - 1 + 7) % 7)),
        ["DateSerial"] = (rt, a) => new DateTime((int)N(a, 0), 1, 1).AddMonths((int)N(a, 1) - 1).AddDays((int)N(a, 2) - 1),
        ["TimeSerial"] = (rt, a) => DateTime.Today.Add(new TimeSpan((int)N(a, 0), (int)N(a, 1), (int)N(a, 2))),
        ["DateValue"] = (rt, a) => D(a, 0).Date,
        ["TimeValue"] = (rt, a) => DateTime.Today.Add(D(a, 0).TimeOfDay),
        ["DateAdd"] = (rt, a) => SqlFunctions.DateAdd(S(a, 0), N(a, 1), D(a, 2)),
        ["DateDiff"] = (rt, a) => (double)SqlFunctions.DateDiff(S(a, 0), D(a, 1), D(a, 2)),
        ["DatePart"] = (rt, a) => (double)SqlFunctions.DatePart(S(a, 0), D(a, 1)),

        // ----- Arrays and collections -----
        ["Array"] = (rt, a) =>
        {
            var arr = new BasicArray(a.Count);
            for (int i = 0; i < a.Count; i++) arr.Items[i] = a[i];
            return arr;
        },
        ["UBound"] = (rt, a) => A(a, 0) is BasicArray arr ? (double)(arr.Items.Count - 1) : throw new BasicException("UBound needs an array."),
        ["LBound"] = (rt, a) => A(a, 0) is BasicArray ? 0.0 : throw new BasicException("LBound needs an array."),
        ["Collection"] = (rt, a) => new CollectionObject(),

        // ----- Database -----
        ["DLookup"] = (rt, a) => rt.Domain("", S(a, 0), S(a, 1), S(a, 2)),
        ["DCount"] = (rt, a) => rt.Domain("Count", S(a, 0), S(a, 1), S(a, 2)) ?? 0.0,
        ["DSum"] = (rt, a) => rt.Domain("Sum", S(a, 0), S(a, 1), S(a, 2)),
        ["DAvg"] = (rt, a) => rt.Domain("Avg", S(a, 0), S(a, 1), S(a, 2)),
        ["DMin"] = (rt, a) => rt.Domain("Min", S(a, 0), S(a, 1), S(a, 2)),
        ["DMax"] = (rt, a) => rt.Domain("Max", S(a, 0), S(a, 1), S(a, 2)),
        ["DFirst"] = (rt, a) => rt.Domain("", S(a, 0), S(a, 1), S(a, 2)),
        ["DLast"] = (rt, a) => rt.Domain("Last", S(a, 0), S(a, 1), S(a, 2)),
        ["CurrentUser"] = (rt, a) => Environment.UserName,
        ["Environ"] = (rt, a) => Environment.GetEnvironmentVariable(S(a, 0)) ?? "",
        ["Eval"] = (rt, a) => rt.Evaluate(S(a, 0)),
        ["CurrentProject"] = (rt, a) => rt.Db.FilePath,
    };

    /// <summary>DLookup, DCount, DSum… : one value from a table or query.</summary>
    private object? Domain(string aggregate, string expr, string domain, string criteria)
    {
        string d = domain.Trim();
        if (!d.StartsWith('[')) d = Sql.Q(d);
        string e = expr.Trim().Length == 0 ? "*" : expr.Trim();
        string select = aggregate switch
        {
            "" => e,
            "Last" => e,
            "Count" => $"Count({e})",
            _ => $"{aggregate}({e})",
        };
        string sql = $"SELECT {select} FROM {d}" + (criteria.Trim().Length > 0 ? $" WHERE {criteria}" : "") + (aggregate == "Last" ? " ORDER BY rowid DESC" : "") + " LIMIT 1";
        var prepared = Queries.Prepare(sql, Db, p => Host.InputBox(p, "Enter Parameter Value", "")) ?? throw new BasicException("Cancelled.");
        var data = Db.Query(prepared.Sql, prepared.Parameters, 1);
        if (data.Rows.Count == 0) return DBNull.Value;
        var v = data.Rows[0][0];
        if (v is DBNull) return DBNull.Value;
        if (v is string s && Values.ParseDate(s) is { } dt && s.Length >= 8 && s[4] == '-') return dt;
        return FromData(v);
    }
}
