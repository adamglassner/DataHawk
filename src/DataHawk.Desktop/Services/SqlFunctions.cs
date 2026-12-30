using System.Globalization;
using Microsoft.Data.Sqlite;
using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>
/// Access's built-in functions, added to SQLite so queries, criteria, validation rules and default values written the
/// Access way work: IIf, Nz, Year, Month, Day, DateAdd, DateDiff, DatePart, DateSerial, Left, Right, Mid, Len, UCase,
/// LCase, Format, CStr, CLng, CInt, CDbl, CCur, CDate, Val, Int, Fix, Date(), Now(), Time() and more.
/// </summary>
public static class SqlFunctions
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool IsNull(object? o) => o is null or DBNull;

    public static string? Str(object? o) => IsNull(o) ? null : o is double d ? d.ToString("0.###############", Inv) : Convert.ToString(o, Inv);

    public static double? Num(object? o)
    {
        if (IsNull(o)) return null;
        if (o is long l) return l;
        if (o is double d) return d;
        if (o is bool b) return b ? -1 : 0;
        if (o is decimal m) return (double)m;
        if (o is int i) return i;
        var s = Convert.ToString(o, Inv)?.Trim() ?? "";
        if (double.TryParse(s, NumberStyles.Any, Inv, out var x)) return x;
        if (double.TryParse(s, NumberStyles.Any, CultureInfo.CurrentCulture, out x)) return x;
        return null;
    }

    public static DateTime? Dt(object? o)
    {
        if (IsNull(o)) return null;
        if (o is DateTime dt) return dt;
        if (o is double d) return DateTime.FromOADate(d);
        if (o is long l) return DateTime.FromOADate(l);
        return Values.ParseDate(Convert.ToString(o, Inv) ?? "");
    }

    public static bool Truthy(object? o)
    {
        if (IsNull(o)) return false;
        if (o is bool b) return b;
        if (o is long l) return l != 0;
        if (o is double d) return d != 0;
        var s = Convert.ToString(o, Inv)?.Trim().ToLowerInvariant() ?? "";
        return s is "true" or "yes" or "-1" or "1" or "on";
    }

    public static string DateOut(DateTime d) => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", Inv) : d.ToString(Values.DateStore, Inv);

    public static void Register(SqliteConnection c, DhDatabase? db)
    {
        c.CreateFunction<object?, object?, object?, object?>("iif", (cond, a, b) => Truthy(cond) ? a : b);
        c.CreateFunction<object?, object?>("nz", v => IsNull(v) ? 0L : v, true);
        c.CreateFunction<object?, object?, object?>("nz", (v, alt) => IsNull(v) ? alt : v, true);

        c.CreateFunction<object?, object?>("dh_isnull", v => IsNull(v) ? 1L : 0L, true);
        c.CreateFunction<object?, object?>("year", d => Dt(d) is { } x ? x.Year : null, true);
        c.CreateFunction<object?, object?>("month", d => Dt(d) is { } x ? x.Month : null, true);
        c.CreateFunction<object?, object?>("day", d => Dt(d) is { } x ? x.Day : null, true);
        c.CreateFunction<object?, object?>("hour", d => Dt(d) is { } x ? x.Hour : null, true);
        c.CreateFunction<object?, object?>("minute", d => Dt(d) is { } x ? x.Minute : null, true);
        c.CreateFunction<object?, object?>("second", d => Dt(d) is { } x ? x.Second : null, true);
        c.CreateFunction<object?, object?>("weekday", d => Dt(d) is { } x ? (int)x.DayOfWeek + 1 : null, true);
        c.CreateFunction<object?, object?>("monthname", m => Num(m) is double n && n >= 1 && n <= 12 ? CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName((int)n) : null, true);
        c.CreateFunction<object?, object?>("weekdayname", m => Num(m) is double n && n >= 1 && n <= 7 ? CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)((int)n - 1)) : null, true);

        // Local date and time (SQLite's own date('now') is UTC).
        c.CreateFunction<object?>("date", () => DateTime.Today.ToString("yyyy-MM-dd", Inv));
        c.CreateFunction<object?>("now", () => DateTime.Now.ToString(Values.DateStore, Inv));
        c.CreateFunction<object?>("time", () => DateTime.Now.ToString("HH:mm:ss", Inv));
        c.CreateFunction<object?, object?, object?, object?>("dateserial", (y, m, d) =>
        {
            if (Num(y) is not double yy || Num(m) is not double mm || Num(d) is not double dd) return null;
            return DateOut(new DateTime((int)yy, 1, 1).AddMonths((int)mm - 1).AddDays((int)dd - 1));
        }, true);
        c.CreateFunction<object?, object?, object?, object?>("dateadd", (interval, n, d) =>
            Dt(d) is { } x && Num(n) is double k && Str(interval) is { } iv ? DateOut(DateAdd(iv, k, x)) : null, true);
        c.CreateFunction<object?, object?, object?, object?>("datediff", (interval, a, b) =>
            Dt(a) is { } x && Dt(b) is { } y && Str(interval) is { } iv ? DateDiff(iv, x, y) : null, true);
        c.CreateFunction<object?, object?, object?>("datepart", (interval, d) =>
            Dt(d) is { } x && Str(interval) is { } iv ? DatePart(iv, x) : null, true);
        c.CreateFunction<object?, object?>("cdate", v => Dt(v) is { } x ? DateOut(x) : null, true);
        c.CreateFunction<object?, object?>("datevalue", v => Dt(v) is { } x ? DateOut(x.Date) : null, true);
        c.CreateFunction<object?, object?>("isdate", v => Dt(v) != null ? 1L : 0L, true);
        c.CreateFunction<object?, object?>("isnumeric", v => Num(v) != null ? 1L : 0L, true);

        c.CreateFunction<object?, object?, object?>("left", (s, n) => Str(s) is { } x && Num(n) is double k ? x[..Math.Clamp((int)k, 0, x.Length)] : null, true);
        c.CreateFunction<object?, object?, object?>("right", (s, n) => Str(s) is { } x && Num(n) is double k ? x[^Math.Clamp((int)k, 0, x.Length)..] : null, true);
        c.CreateFunction<object?, object?, object?>("mid", (s, start) => Str(s) is { } x && Num(start) is double st ? Mid(x, (int)st, int.MaxValue) : null, true);
        c.CreateFunction<object?, object?, object?, object?>("mid", (s, start, len) => Str(s) is { } x && Num(start) is double st && Num(len) is double ln ? Mid(x, (int)st, (int)ln) : null, true);
        c.CreateFunction<object?, object?>("len", s => Str(s) is { } x ? (long)x.Length : null, true);
        c.CreateFunction<object?, object?>("ucase", s => Str(s)?.ToUpper(CultureInfo.CurrentCulture), true);
        c.CreateFunction<object?, object?>("lcase", s => Str(s)?.ToLower(CultureInfo.CurrentCulture), true);
        c.CreateFunction<object?, object?>("strreverse", s => Str(s) is { } x ? new string(x.Reverse().ToArray()) : null, true);
        c.CreateFunction<object?, object?>("space", n => Num(n) is double k ? new string(' ', Math.Clamp((int)k, 0, 10000)) : null, true);
        c.CreateFunction<object?, object?, object?, object?>("instrrev", (s, find, _) => Str(s) is { } x && Str(find) is { } f ? (long)(x.LastIndexOf(f, StringComparison.CurrentCultureIgnoreCase) + 1) : null, true);
        c.CreateFunction<object?, object?, object?>("strconv", (s, mode) => Str(s) is { } x && Num(mode) is double m ? m switch
        {
            1 => x.ToUpper(CultureInfo.CurrentCulture),
            2 => x.ToLower(CultureInfo.CurrentCulture),
            3 => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(x.ToLower(CultureInfo.CurrentCulture)),
            _ => x,
        } : null, true);

        c.CreateFunction<object?, object?, object?>("format", (v, f) => Format(v, Str(f) ?? ""), true);
        c.CreateFunction<object?, object?>("cstr", v => Str(v), true);
        c.CreateFunction<object?, object?>("clng", v => Num(v) is double d ? (long)Math.Round(d, MidpointRounding.ToEven) : null, true);
        c.CreateFunction<object?, object?>("cint", v => Num(v) is double d ? (long)Math.Round(d, MidpointRounding.ToEven) : null, true);
        c.CreateFunction<object?, object?>("cdbl", v => Num(v), true);
        c.CreateFunction<object?, object?>("ccur", v => Num(v) is double d ? Math.Round(d, 4) : null, true);
        c.CreateFunction<object?, object?>("cbool", v => Truthy(v) ? 1L : 0L, true);
        c.CreateFunction<object?, object?>("val", v => Val(Str(v)), true);
        c.CreateFunction<object?, object?>("int", v => Num(v) is double d ? Math.Floor(d) : null, true);
        c.CreateFunction<object?, object?>("fix", v => Num(v) is double d ? Math.Truncate(d) : null, true);
        c.CreateFunction<object?, object?>("sgn", v => Num(v) is double d ? (long)Math.Sign(d) : null, true);
        c.CreateFunction<object?, object?>("sqr", v => Num(v) is double d && d >= 0 ? Math.Sqrt(d) : null, true);
    }

    public static string Mid(string s, int start, int length)
    {
        int i = Math.Max(0, start - 1);
        if (i >= s.Length) return "";
        return s.Substring(i, Math.Min(length, s.Length - i));
    }

    public static double Val(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        var t = s.Trim().Replace(" ", "");
        int end = 0;
        bool dot = false;
        while (end < t.Length && (char.IsDigit(t[end]) || t[end] == '.' && !dot || (end == 0 && (t[end] == '-' || t[end] == '+'))))
        {
            if (t[end] == '.') dot = true;
            end++;
        }
        return double.TryParse(t[..end], NumberStyles.Any, Inv, out var d) ? d : 0;
    }

    public static DateTime DateAdd(string interval, double n, DateTime d)
    {
        int k = (int)n;
        return interval.ToLowerInvariant() switch
        {
            "yyyy" => d.AddYears(k),
            "q" => d.AddMonths(3 * k),
            "m" => d.AddMonths(k),
            "y" or "d" or "w" => d.AddDays(n),
            "ww" => d.AddDays(7 * n),
            "h" => d.AddHours(n),
            "n" => d.AddMinutes(n),
            "s" => d.AddSeconds(n),
            _ => d.AddDays(n),
        };
    }

    public static long DateDiff(string interval, DateTime a, DateTime b) => interval.ToLowerInvariant() switch
    {
        "yyyy" => b.Year - a.Year,
        "q" => (b.Year - a.Year) * 4 + (b.Month - 1) / 3 - (a.Month - 1) / 3,
        "m" => (b.Year - a.Year) * 12 + b.Month - a.Month,
        "ww" or "w" => (long)Math.Floor((b.Date - a.Date).TotalDays / 7),
        "h" => (long)Math.Floor((b - a).TotalHours),
        "n" => (long)Math.Floor((b - a).TotalMinutes),
        "s" => (long)Math.Floor((b - a).TotalSeconds),
        _ => (long)(b.Date - a.Date).TotalDays,
    };

    public static long DatePart(string interval, DateTime d) => interval.ToLowerInvariant() switch
    {
        "yyyy" => d.Year,
        "q" => (d.Month - 1) / 3 + 1,
        "m" => d.Month,
        "y" => d.DayOfYear,
        "d" => d.Day,
        "w" => (int)d.DayOfWeek + 1,
        "ww" => CultureInfo.CurrentCulture.Calendar.GetWeekOfYear(d, CalendarWeekRule.FirstDay, DayOfWeek.Sunday),
        "h" => d.Hour,
        "n" => d.Minute,
        "s" => d.Second,
        _ => d.Day,
    };

    /// <summary>Access's Format(): named formats ("Currency", "Short Date"…) or patterns ("0.00", "mmm yyyy").</summary>
    public static string? Format(object? v, string f)
    {
        if (IsNull(v)) return null;
        bool dateFormat = f is "Short Date" or "Medium Date" or "Long Date" or "General Date" or "Short Time" or "Medium Time" or "Long Time"
            || f.IndexOfAny(['y', 'd', 'h', 'n']) >= 0 && !f.Contains('#') && !f.Contains('0');
        if (dateFormat && Dt(v) is { } d) return Values.FormatDate(d, f);
        if (f.StartsWith('m') && Dt(v) is { } d2 && Num(v) == null) return Values.FormatDate(d2, f);
        if (Num(v) is double n && f.Length > 0) return Values.FormatNumber((decimal)n, f);
        return Str(v);
    }
}
