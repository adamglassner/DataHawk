using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>
/// Lets people write SQL the Access way: "double-quoted" text, #dates#, &amp; to join text, * and ? wildcards in Like,
/// True/False/Yes/No, Mod, DISTINCTROW, SELECT TOP n, IsNull() and [Parameter prompts]. Turns it into SQLite SQL.
/// </summary>
public static partial class AccessSql
{
    public sealed record Translated(string Sql, List<string> Parameters);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"\bAS\s+\[([^\]]+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex AliasBracket();

    [GeneratedRegex(@"\bAS\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.IgnoreCase)]
    private static partial Regex AliasWord();

    [GeneratedRegex(@"^\s*SELECT\s+(DISTINCT\s+|DISTINCTROW\s+)?TOP\s+(\d+)(\s+PERCENT)?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Top();

    /// <summary>Translates Access SQL. When <paramref name="known"/> is given, [names] that aren't tables, queries,
    /// fields or aliases become parameters (@p0, @p1…) to ask for, in order of appearance.</summary>
    public static Translated Translate(string sql, ISet<string>? known = null)
    {
        sql = sql.Trim().TrimEnd(';').Trim();
        string? limit = null;
        var top = Top().Match(sql);
        if (top.Success)
        {
            limit = top.Groups[2].Value;
            sql = "SELECT " + (top.Groups[1].Success ? "DISTINCT " : "") + sql[top.Length..];
        }
        HashSet<string>? names = null;
        if (known != null)
        {
            names = new HashSet<string>(known, StringComparer.OrdinalIgnoreCase);
            foreach (Match m in AliasBracket().Matches(sql)) names.Add(m.Groups[1].Value);
            foreach (Match m in AliasWord().Matches(sql)) names.Add(m.Groups[1].Value);
        }

        var sb = new StringBuilder(sql.Length + 16);
        var parameters = new List<string>();
        string lastWord = "";
        int i = 0;
        while (i < sql.Length)
        {
            char c = sql[i];
            if (c == '\'' || c == '"')
            {
                int j = i + 1;
                var text = new StringBuilder();
                while (j < sql.Length)
                {
                    if (sql[j] == c)
                    {
                        if (j + 1 < sql.Length && sql[j + 1] == c) { text.Append(c); j += 2; continue; }
                        break;
                    }
                    text.Append(sql[j]);
                    j++;
                }
                string s = text.ToString();
                if (lastWord.Equals("LIKE", StringComparison.OrdinalIgnoreCase)) s = LikePattern(s);
                sb.Append(Sql.Str(s));
                i = Math.Min(j + 1, sql.Length);
                lastWord = "'";
                continue;
            }
            if (c == '#')
            {
                int j = sql.IndexOf('#', i + 1);
                if (j > i && j - i < 40 && Values.ParseDate(sql[(i + 1)..j]) is { } d)
                {
                    sb.Append(Sql.Str(SqlFunctions.DateOut(d)));
                    i = j + 1;
                    lastWord = "'";
                    continue;
                }
            }
            if (c == '[')
            {
                int j = sql.IndexOf(']', i + 1);
                while (j > 0 && j + 1 < sql.Length && sql[j + 1] == ']') j = sql.IndexOf(']', j + 2);
                if (j < 0) { sb.Append(sql[i..]); break; }
                string name = sql[(i + 1)..j].Replace("]]", "]");
                bool qualified = (i > 0 && sql[i - 1] == '.') || (j + 1 < sql.Length && sql[j + 1] == '.');
                if (names != null && !qualified && !names.Contains(name))
                {
                    int index = parameters.FindIndex(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) { parameters.Add(name); index = parameters.Count - 1; }
                    sb.Append("@p").Append(index.ToString(Inv));
                }
                else sb.Append(Sql.Q(name));
                i = j + 1;
                lastWord = name;
                continue;
            }
            if (c == '&') { sb.Append(" || "); i++; lastWord = "&"; continue; }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                int j = sql.IndexOf('\n', i);
                if (j < 0) break;
                i = j;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int j = i;
                while (j < sql.Length && (char.IsLetterOrDigit(sql[j]) || sql[j] == '_')) j++;
                string word = sql[i..j];
                bool call = j < sql.Length && sql[j] == '(' || j + 1 < sql.Length && sql[j] == ' ' && sql[j + 1] == '(';
                switch (word.ToUpperInvariant())
                {
                    case "TRUE" or "YES" when !call && !PrevIsDot(sql, i): sb.Append('1'); break;
                    case "FALSE" or "NO" when !call && !PrevIsDot(sql, i): sb.Append('0'); break;
                    case "MOD": sb.Append('%'); break;
                    case "DISTINCTROW": sb.Append("DISTINCT"); break;
                    case "ISNULL" when call: sb.Append("dh_isnull"); break;
                    default: sb.Append(word); break;
                }
                lastWord = word;
                i = j;
                continue;
            }
            if (!char.IsWhiteSpace(c)) lastWord = c.ToString();
            sb.Append(c);
            i++;
        }
        string result = sb.ToString();
        if (limit != null) result += " LIMIT " + limit;
        return new Translated(result, parameters);
    }

    /// <summary>"SELECT TOP 10 …" as "SELECT … LIMIT 10".</summary>
    public static string TopToLimit(string sql)
    {
        sql = sql.Trim().TrimEnd(';').Trim();
        var top = Top().Match(sql);
        if (!top.Success) return sql;
        return "SELECT " + (top.Groups[1].Success ? "DISTINCT " : "") + sql[top.Length..] + " LIMIT " + top.Groups[2].Value;
    }

    private static bool PrevIsDot(string s, int i) => i > 0 && s[i - 1] == '.';

    /// <summary>Access wildcards (* ? #) to SQL ones (% _).</summary>
    public static string LikePattern(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[' && i + 2 < s.Length && s[i + 2] == ']') { sb.Append(s[i + 1] == '*' ? "*" : s[i + 1] == '?' ? "?" : s[i + 1].ToString()); i += 2; continue; }
            sb.Append(c switch { '*' => '%', '?' => '_', '#' => '_', _ => c });
        }
        return sb.ToString();
    }

    /// <summary>A value someone typed for a parameter, turned into a number or an ISO date when it looks like one.</summary>
    public static object? ParameterValue(string? text)
    {
        if (text == null) return null;
        string t = text.Trim();
        if (t.Length == 0) return null;
        if (long.TryParse(t, NumberStyles.Integer, CultureInfo.CurrentCulture, out var l)) return l;
        if (double.TryParse(t, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var d)) return d;
        if ((t.Contains('/') || t.Contains('-') && t.Length >= 8) && Values.ParseDate(t) is { } date) return SqlFunctions.DateOut(date);
        return text;
    }

    /// <summary>A criteria cell from the query designer (or a validation rule) as a SQL condition on <paramref name="target"/>.
    /// "&gt;5", "Between 1 And 10", "Like 'A*'", "Is Null", "In ('a','b')" and plain values ("Michigan" means = 'Michigan').</summary>
    public static string Criteria(string target, string criteria)
    {
        string c = criteria.Trim();
        if (c.Length == 0) return "";
        string upper = c.ToUpperInvariant();
        string[] starts = ["=", "<", ">", "LIKE ", "NOT ", "BETWEEN ", "IN ", "IN(", "IS "];
        if (starts.Any(s => upper.StartsWith(s, StringComparison.Ordinal))) return $"{target} {c}";
        // A plain value: text gets quotes.
        if (c.StartsWith('"') || c.StartsWith('\'') || c.StartsWith('#') || c.StartsWith('[') || double.TryParse(c, NumberStyles.Any, CultureInfo.CurrentCulture, out _)
            || upper is "TRUE" or "FALSE" or "YES" or "NO" || c.Contains('(') || c.Contains(" & "))
            return $"{target} = {c}";
        return $"{target} = \"{c.Replace("\"", "\"\"")}\"";
    }
}
