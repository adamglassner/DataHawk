using System.Globalization;
using System.Text;
using DataHawk.Models;

namespace DataHawk.Services.Scripting;

/// <summary>An error in module code, with the line it's on.</summary>
public sealed class BasicException(string message, int line = 0) : Exception(message)
{
    public int Line { get; set; } = line;
    public string Procedure { get; set; } = "";
    public override string ToString() => Line > 0 ? $"Line {Line}: {Message}" : Message;
}

internal enum TK { Num, Str, Date, Id, Op, NL, EOF }

internal sealed record Tok(TK Kind, string Text, object? Value, int Line)
{
    public bool Is(string s) => (Kind == TK.Id || Kind == TK.Op) && string.Equals(Text, s, StringComparison.OrdinalIgnoreCase);
}

internal static class Lexer
{
    public static List<Tok> Lex(string code)
    {
        var list = new List<Tok>();
        int i = 0, line = 1, n = code.Length;
        while (i < n)
        {
            char c = code[i];
            if (c == '\r') { i++; continue; }
            if (c == '\n') { list.Add(new Tok(TK.NL, "\n", null, line)); line++; i++; continue; }
            if (c is ' ' or '\t') { i++; continue; }
            if (c == '_' && (i + 1 >= n || code[i + 1] is '\r' or '\n' or ' ' or '\t') && (i == 0 || code[i - 1] is ' ' or '\t'))
            {
                // Line continuation: " _" at the end of a line.
                int j = i + 1;
                while (j < n && code[j] is ' ' or '\t') j++;
                if (j >= n || code[j] is '\r' or '\n')
                {
                    while (j < n && code[j] != '\n') j++;
                    i = j + 1;
                    line++;
                    continue;
                }
            }
            if (c == '\'') { while (i < n && code[i] != '\n') i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder();
                int j = i + 1;
                while (j < n)
                {
                    if (code[j] == '"')
                    {
                        if (j + 1 < n && code[j + 1] == '"') { sb.Append('"'); j += 2; continue; }
                        break;
                    }
                    if (code[j] == '\n') throw new BasicException("Text is missing its closing quote.", line);
                    sb.Append(code[j++]);
                }
                list.Add(new Tok(TK.Str, sb.ToString(), sb.ToString(), line));
                i = j + 1;
                continue;
            }
            if (c == '#')
            {
                int j = code.IndexOf('#', i + 1);
                if (j > i && j - i < 30 && code[(i + 1)..j].IndexOf('\n') < 0 && Values.ParseDate(code[(i + 1)..j]) is { } d)
                {
                    list.Add(new Tok(TK.Date, code[i..(j + 1)], d, line));
                    i = j + 1;
                    continue;
                }
            }
            if (char.IsDigit(c) || c == '.' && i + 1 < n && char.IsDigit(code[i + 1]))
            {
                int j = i;
                while (j < n && (char.IsDigit(code[j]) || code[j] == '.')) j++;
                if (j < n && code[j] is 'e' or 'E' && j + 1 < n && (char.IsDigit(code[j + 1]) || code[j + 1] is '+' or '-'))
                {
                    j += 2;
                    while (j < n && char.IsDigit(code[j])) j++;
                }
                string num = code[i..j];
                if (j < n && code[j] is '#' or '!' or '@' or '%' or '&' && (j + 1 >= n || !char.IsLetterOrDigit(code[j + 1]))) j++; // type suffix
                list.Add(new Tok(TK.Num, num, double.Parse(num, CultureInfo.InvariantCulture), line));
                i = j;
                continue;
            }
            if (c == '&' && i + 1 < n && code[i + 1] is 'H' or 'h')
            {
                int j = i + 2;
                while (j < n && Uri.IsHexDigit(code[j])) j++;
                list.Add(new Tok(TK.Num, code[i..j], (double)Convert.ToInt64(code[(i + 2)..j], 16), line));
                i = j;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int j = i;
                while (j < n && (char.IsLetterOrDigit(code[j]) || code[j] == '_')) j++;
                string word = code[i..j];
                if (j < n && code[j] == '$') j++;
                if (string.Equals(word, "Rem", StringComparison.OrdinalIgnoreCase)) { while (j < n && code[j] != '\n') j++; i = j; continue; }
                list.Add(new Tok(TK.Id, word, null, line));
                i = j;
                continue;
            }
            if (c == '[')
            {
                // [Field Name] in Me![Field Name] or rs![Field Name].
                int j = code.IndexOf(']', i + 1);
                if (j > i) { list.Add(new Tok(TK.Id, code[(i + 1)..j], "bracket", line)); i = j + 1; continue; }
            }
            if (i + 1 < n)
            {
                string two = code.Substring(i, 2);
                if (two is "<>" or "<=" or ">=" or "=<" or "=>")
                {
                    list.Add(new Tok(TK.Op, two switch { "=<" => "<=", "=>" => ">=", _ => two }, null, line));
                    i += 2;
                    continue;
                }
            }
            if ("+-*/\\^&=<>(),.!;".IndexOf(c) >= 0) { list.Add(new Tok(TK.Op, c.ToString(), null, line)); i++; continue; }
            if (c == ':') { list.Add(new Tok(TK.NL, ":", null, line)); i++; continue; }
            throw new BasicException($"Unexpected character '{c}'.", line);
        }
        list.Add(new Tok(TK.NL, "\n", null, line));
        list.Add(new Tok(TK.EOF, "", null, line));
        return list;
    }
}

// ===== Syntax tree =====

internal abstract class Expr { public int Line; }
internal sealed class Lit(object? v) : Expr { public readonly object? Value = v; }
internal sealed class VarRef(string n) : Expr { public readonly string Name = n; }
internal sealed class MemberRef(Expr o, string n) : Expr { public readonly Expr Obj = o; public readonly string Name = n; }
internal sealed class BangRef(Expr o, string n) : Expr { public readonly Expr Obj = o; public readonly string Name = n; }
internal sealed class CallExpr(Expr t, List<Expr?> a) : Expr { public readonly Expr Target = t; public readonly List<Expr?> Args = a; }
internal sealed class Unary(string op, Expr e) : Expr { public readonly string Op = op; public readonly Expr E = e; }
internal sealed class Binary(string op, Expr a, Expr b) : Expr { public readonly string Op = op; public readonly Expr A = a; public readonly Expr B = b; }

internal abstract class Stmt { public int Line; }
internal sealed class DimStmt : Stmt { public List<(string Name, Expr? Size, Expr? Init)> Vars = []; public bool IsConst; }
internal sealed class AssignStmt(Expr target, Expr value) : Stmt { public readonly Expr Target = target; public readonly Expr Value = value; }
internal sealed class CallStmt(Expr target, List<Expr?> args) : Stmt { public readonly Expr Target = target; public readonly List<Expr?> Args = args; }
internal sealed class PrintStmt(List<Expr> items) : Stmt { public readonly List<Expr> Items = items; }
internal sealed class IfStmt : Stmt { public List<(Expr Cond, List<Stmt> Body)> Branches = []; public List<Stmt>? Else; }
internal sealed class ForStmt : Stmt { public string Var = ""; public Expr From = null!, To = null!; public Expr? Step; public List<Stmt> Body = []; }
internal sealed class ForEachStmt : Stmt { public string Var = ""; public Expr Source = null!; public List<Stmt> Body = []; }
internal sealed class DoStmt : Stmt { public Expr? PreCond, PostCond; public bool PreUntil, PostUntil; public List<Stmt> Body = []; }
internal sealed class SelectStmt : Stmt { public Expr Subject = null!; public List<(List<CaseTest> Tests, List<Stmt> Body)> Cases = []; public List<Stmt>? Else; }
internal sealed class CaseTest { public string Op = "="; public Expr A = null!; public Expr? B; }
internal sealed class ExitStmt(string what) : Stmt { public readonly string What = what; }
internal sealed class OnErrorStmt(string mode, string label) : Stmt { public readonly string Mode = mode; public readonly string Label = label; }
internal sealed class LabelStmt(string name) : Stmt { public readonly string Name = name; }
internal sealed class GoToStmt(string label) : Stmt { public readonly string Label = label; }
internal sealed class NoOpStmt : Stmt { }

internal sealed class Proc
{
    public string Name = "";
    public bool IsFunction;
    public string Module = "";
    public List<(string Name, bool Optional, Expr? Default, bool ByVal)> Params = [];
    public List<Stmt> Body = [];
    public int Line;
}

internal sealed class ModuleAst
{
    public string Name = "";
    public List<Proc> Procs = [];
    public List<Stmt> Declarations = [];
}

// ===== Parser =====

internal sealed class Parser(List<Tok> tokens, string module)
{
    private int _p;
    private Tok Peek => tokens[_p];
    private Tok PeekAt(int k) => tokens[Math.Min(_p + k, tokens.Count - 1)];
    private Tok Next() => tokens[_p++];
    private bool Kw(string k) => Peek.Kind == TK.Id && string.Equals(Peek.Text, k, StringComparison.OrdinalIgnoreCase);
    private bool Kw2(string a, string b) => Kw(a) && PeekAt(1).Kind == TK.Id && string.Equals(PeekAt(1).Text, b, StringComparison.OrdinalIgnoreCase);
    private bool Op(string o) => Peek.Kind == TK.Op && Peek.Text == o;
    private bool AtEnd => Peek.Kind == TK.NL || Peek.Kind == TK.EOF;
    private BasicException Error(string msg) => new(msg, Peek.Line);

    private bool AcceptKw(string k) { if (!Kw(k)) return false; _p++; return true; }
    private void ExpectKw(string k) { if (!AcceptKw(k)) throw Error($"Expected {k}."); }
    private bool AcceptOp(string o) { if (!Op(o)) return false; _p++; return true; }
    private void ExpectOp(string o) { if (!AcceptOp(o)) throw Error($"Expected {o}."); }
    private void SkipNL() { while (Peek.Kind == TK.NL) _p++; }
    private void EndOfStatement() { if (!AtEnd) throw Error($"Expected the end of the statement, found '{Peek.Text}'."); }

    private string Ident()
    {
        if (Peek.Kind != TK.Id) throw Error("Expected a name.");
        return Next().Text;
    }

    private void SkipType()
    {
        if (!AcceptKw("As")) return;
        AcceptKw("New");
        Ident();
        while (AcceptOp(".")) Ident();
        if (AcceptOp("*")) Next();
    }

    public ModuleAst ParseModule()
    {
        var m = new ModuleAst { Name = module };
        while (true)
        {
            SkipNL();
            if (Peek.Kind == TK.EOF) break;
            while (Kw("Public") || Kw("Private") || Kw("Friend") || Kw("Static") || Kw("Global")) _p++;
            if (Kw("Sub") || Kw("Function")) { m.Procs.Add(ParseProc()); continue; }
            if (Kw("Option") || Kw("Attribute") || Kw("DefInt") || Kw("DefStr")) { while (!AtEnd) _p++; continue; }
            if (Kw("Dim") || Kw("Const")) { m.Declarations.Add(ParseStatement()); continue; }
            if (Peek.Kind == TK.Id && !Kw("Sub") && !Kw("Function")) { m.Declarations.Add(ParseDimList(new DimStmt { Line = Peek.Line })); continue; }
            throw Error("Expected Sub or Function.");
        }
        return m;
    }

    private Proc ParseProc()
    {
        var proc = new Proc { IsFunction = Next().Is("Function"), Line = Peek.Line, Module = module };
        proc.Name = Ident();
        if (AcceptOp("("))
        {
            while (!Op(")"))
            {
                bool optional = AcceptKw("Optional");
                bool byVal = AcceptKw("ByVal");
                AcceptKw("ByRef");
                AcceptKw("ParamArray");
                string name = Ident();
                if (AcceptOp("(")) ExpectOp(")");
                SkipType();
                Expr? def = null;
                if (AcceptOp("=")) def = ParseExpr();
                proc.Params.Add((name, optional || def != null, def, byVal));
                if (!AcceptOp(",")) break;
            }
            ExpectOp(")");
        }
        SkipType();
        EndOfStatement();
        string end = proc.IsFunction ? "Function" : "Sub";
        proc.Body = ParseBlock(() => Kw2("End", end));
        if (!Kw2("End", end)) throw Error($"{proc.Name} is missing End {end}.");
        _p += 2;
        return proc;
    }

    private List<Stmt> ParseBlock(Func<bool> stop)
    {
        var list = new List<Stmt>();
        while (true)
        {
            SkipNL();
            if (Peek.Kind == TK.EOF || stop()) break;
            list.Add(ParseStatement());
        }
        return list;
    }

    private Stmt ParseStatement()
    {
        int line = Peek.Line;
        var s = ParseStatementInner();
        s.Line = line;
        return s;
    }

    private Stmt ParseStatementInner()
    {
        // Label "Name:"
        if (Peek.Kind == TK.Id && PeekAt(1).Kind == TK.NL && PeekAt(1).Text == ":" && !IsStatementWord(Peek.Text))
        {
            var l = new LabelStmt(Next().Text);
            _p++;
            return l;
        }
        if (Kw("Dim") || Kw("ReDim") || Kw("Static") || Kw("Private") || Kw("Public"))
        {
            _p++;
            AcceptKw("Preserve");
            return ParseDimList(new DimStmt());
        }
        if (AcceptKw("Const"))
        {
            var d = new DimStmt { IsConst = true };
            do
            {
                string name = Ident();
                SkipType();
                ExpectOp("=");
                d.Vars.Add((name, null, ParseExpr()));
            } while (AcceptOp(","));
            return d;
        }
        if (Kw("If")) return ParseIf();
        if (Kw("For")) return ParseFor();
        if (Kw("Do")) return ParseDo();
        if (AcceptKw("While"))
        {
            var d = new DoStmt { PreCond = ParseExpr() };
            d.Body = ParseBlock(() => Kw("Wend"));
            ExpectKw("Wend");
            return d;
        }
        if (Kw2("Select", "Case")) return ParseSelect();
        if (AcceptKw("Exit"))
        {
            string what = Ident();
            return new ExitStmt(what.ToLowerInvariant());
        }
        if (AcceptKw("On"))
        {
            ExpectKw("Error");
            if (AcceptKw("Resume")) { ExpectKw("Next"); return new OnErrorStmt("next", ""); }
            ExpectKw("GoTo");
            if (Peek.Kind == TK.Num) { _p++; return new OnErrorStmt("off", ""); }
            return new OnErrorStmt("goto", Ident());
        }
        if (AcceptKw("GoTo")) return new GoToStmt(Ident());
        if (AcceptKw("Resume")) { while (!AtEnd) _p++; return new NoOpStmt(); }
        if (AcceptKw("Call"))
        {
            var target = ParsePostfix();
            return target is CallExpr c ? new CallStmt(c.Target, c.Args) : new CallStmt(target, []);
        }
        if (AcceptKw("Set") || AcceptKw("Let")) { }
        if (Kw("Beep") && PeekAt(1).Kind == TK.NL) { _p++; return new CallStmt(new VarRef("Beep"), []); }

        var expr = ParsePostfix();
        if (AcceptOp("=")) return new AssignStmt(expr, ParseExpr());
        if (expr is MemberRef { Obj: VarRef { Name: var dbg }, Name: var pr } && dbg.Equals("Debug", StringComparison.OrdinalIgnoreCase) && pr.Equals("Print", StringComparison.OrdinalIgnoreCase))
        {
            var items = new List<Expr>();
            while (!AtEnd)
            {
                if (AcceptOp(";") || AcceptOp(",")) continue;
                items.Add(ParseExpr());
            }
            return new PrintStmt(items);
        }
        if (AtEnd) return expr is CallExpr call ? new CallStmt(call.Target, call.Args) : new CallStmt(expr, []);
        // Call without parentheses: Name arg1, arg2 (an argument can be left out: , ,)
        var args = new List<Expr?>();
        if (expr is CallExpr first && Op(",") is false && !AtEnd)
        {
            // "MsgBox (x) & y" style: the parenthesized part was the start of the first argument.
            var rest = ContinueExpr(first.Args.Count == 1 ? first.Args[0]! : first);
            args.Add(rest);
            expr = first.Target;
        }
        else if (expr is CallExpr withParens && Op(","))
        {
            args.Add(withParens.Args.Count == 1 ? withParens.Args[0] : withParens);
            expr = withParens.Target;
        }
        else args.Add(Op(",") ? null : ParseExpr());
        while (AcceptOp(",")) args.Add(Op(",") || AtEnd ? null : ParseExpr());
        return new CallStmt(expr, args);
    }

    private static bool IsStatementWord(string w) => w.ToLowerInvariant() is "else" or "end" or "loop" or "next" or "wend" or "beep";

    private DimStmt ParseDimList(DimStmt d)
    {
        do
        {
            string name = Ident();
            Expr? size = null;
            if (AcceptOp("("))
            {
                if (!Op(")"))
                {
                    size = ParseExpr();
                    if (AcceptKw("To")) size = ParseExpr();
                    while (AcceptOp(",")) ParseExpr();
                }
                else size = new Lit(-1.0);
                ExpectOp(")");
            }
            SkipType();
            Expr? init = null;
            if (AcceptOp("=")) init = ParseExpr();
            d.Vars.Add((name, size, init));
        } while (AcceptOp(","));
        return d;
    }

    private Stmt ParseIf()
    {
        ExpectKw("If");
        var s = new IfStmt();
        var cond = ParseExpr();
        ExpectKw("Then");
        if (!AtEnd || Peek.Kind == TK.NL && Peek.Text == ":")
        {
            // Single-line If
            if (Peek.Kind == TK.NL && Peek.Text == ":") _p++;
            var body = new List<Stmt>();
            while (!AtEnd && !Kw("Else")) { body.Add(ParseStatement()); if (Peek.Kind == TK.NL && Peek.Text == ":") _p++; }
            s.Branches.Add((cond, body));
            if (AcceptKw("Else"))
            {
                s.Else = [];
                while (!AtEnd) { s.Else.Add(ParseStatement()); if (Peek.Kind == TK.NL && Peek.Text == ":") _p++; }
            }
            return s;
        }
        var block = ParseBlock(() => Kw("ElseIf") || Kw("Else") || Kw2("End", "If") || Kw("EndIf"));
        s.Branches.Add((cond, block));
        while (true)
        {
            if (AcceptKw("ElseIf"))
            {
                var c = ParseExpr();
                ExpectKw("Then");
                s.Branches.Add((c, ParseBlock(() => Kw("ElseIf") || Kw("Else") || Kw2("End", "If") || Kw("EndIf"))));
                continue;
            }
            if (AcceptKw("Else"))
            {
                if (Kw("If")) { _p++; var c = ParseExpr(); ExpectKw("Then"); s.Branches.Add((c, ParseBlock(() => Kw("ElseIf") || Kw("Else") || Kw2("End", "If")))); continue; }
                s.Else = ParseBlock(() => Kw2("End", "If") || Kw("EndIf"));
                continue;
            }
            break;
        }
        if (AcceptKw("EndIf")) return s;
        if (!Kw2("End", "If")) throw Error("If is missing End If.");
        _p += 2;
        return s;
    }

    private Stmt ParseFor()
    {
        ExpectKw("For");
        if (AcceptKw("Each"))
        {
            var fe = new ForEachStmt { Var = Ident() };
            ExpectKw("In");
            fe.Source = ParseExpr();
            fe.Body = ParseBlock(() => Kw("Next"));
            ExpectKw("Next");
            if (Peek.Kind == TK.Id) _p++;
            return fe;
        }
        var f = new ForStmt { Var = Ident() };
        ExpectOp("=");
        f.From = ParseExpr();
        ExpectKw("To");
        f.To = ParseExpr();
        if (AcceptKw("Step")) f.Step = ParseExpr();
        f.Body = ParseBlock(() => Kw("Next"));
        ExpectKw("Next");
        if (Peek.Kind == TK.Id) _p++;
        return f;
    }

    private Stmt ParseDo()
    {
        ExpectKw("Do");
        var d = new DoStmt();
        if (AcceptKw("While")) d.PreCond = ParseExpr();
        else if (AcceptKw("Until")) { d.PreCond = ParseExpr(); d.PreUntil = true; }
        d.Body = ParseBlock(() => Kw("Loop"));
        ExpectKw("Loop");
        if (AcceptKw("While")) d.PostCond = ParseExpr();
        else if (AcceptKw("Until")) { d.PostCond = ParseExpr(); d.PostUntil = true; }
        return d;
    }

    private Stmt ParseSelect()
    {
        _p += 2;
        var s = new SelectStmt { Subject = ParseExpr() };
        SkipNL();
        while (AcceptKw("Case"))
        {
            if (AcceptKw("Else")) { s.Else = ParseBlock(() => Kw("Case") || Kw2("End", "Select")); continue; }
            var tests = new List<CaseTest>();
            do
            {
                var t = new CaseTest();
                if (AcceptKw("Is"))
                {
                    t.Op = Next().Text;
                    t.A = ParseExpr();
                }
                else
                {
                    t.A = ParseExpr();
                    if (AcceptKw("To")) { t.Op = "to"; t.B = ParseExpr(); }
                }
                tests.Add(t);
            } while (AcceptOp(","));
            s.Cases.Add((tests, ParseBlock(() => Kw("Case") || Kw2("End", "Select"))));
        }
        if (!Kw2("End", "Select")) throw Error("Select Case is missing End Select.");
        _p += 2;
        return s;
    }

    // ----- Expressions -----

    public Expr ParseExpr() => ParseImp();

    private Expr ContinueExpr(Expr left)
    {
        // Re-enter the operator ladder with an already-parsed left side (for "MsgBox (a) & b").
        _pending = left;
        return ParseExpr();
    }

    private Expr? _pending;

    private Expr Bin(Func<Expr> next, params string[] ops)
    {
        var left = next();
        while (true)
        {
            string? op = null;
            foreach (var o in ops)
                if (Peek.Kind == TK.Op && Peek.Text == o || Peek.Kind == TK.Id && string.Equals(Peek.Text, o, StringComparison.OrdinalIgnoreCase)) { op = o.ToLowerInvariant(); break; }
            if (op == null) return left;
            int line = Next().Line;
            left = new Binary(op, left, next()) { Line = line };
        }
    }

    private Expr ParseImp() => Bin(ParseEqv, "Imp");
    private Expr ParseEqv() => Bin(ParseXor, "Eqv");
    private Expr ParseXor() => Bin(ParseOr, "Xor");
    private Expr ParseOr() => Bin(ParseAnd, "Or", "OrElse");
    private Expr ParseAnd() => Bin(ParseNot, "And", "AndAlso");

    private Expr ParseNot()
    {
        if (AcceptKw("Not")) return new Unary("not", ParseNot()) { Line = Peek.Line };
        return ParseCompare();
    }

    private Expr ParseCompare() => Bin(ParseConcat, "=", "<>", "<", ">", "<=", ">=", "Like", "Is");
    private Expr ParseConcat() => Bin(ParseAdd, "&");
    private Expr ParseAdd() => Bin(ParseMod, "+", "-");
    private Expr ParseMod() => Bin(ParseIntDiv, "Mod");
    private Expr ParseIntDiv() => Bin(ParseMul, "\\");
    private Expr ParseMul() => Bin(ParseUnary, "*", "/");

    private Expr ParseUnary()
    {
        if (AcceptOp("-")) return new Unary("-", ParseUnary()) { Line = Peek.Line };
        if (AcceptOp("+")) return ParseUnary();
        return ParsePow();
    }

    private Expr ParsePow()
    {
        var left = ParsePostfix();
        while (AcceptOp("^")) left = new Binary("^", left, ParseUnaryPow()) { Line = Peek.Line };
        return left;
    }

    private Expr ParseUnaryPow()
    {
        if (AcceptOp("-")) return new Unary("-", ParseUnaryPow());
        return ParsePostfix();
    }

    private Expr ParsePostfix()
    {
        if (_pending != null) { var e = _pending; _pending = null; return Postfix(e); }
        return Postfix(ParsePrimary());
    }

    private Expr Postfix(Expr e)
    {
        while (true)
        {
            if (Op(".") && PeekAt(1).Kind == TK.Id) { _p++; e = new MemberRef(e, Next().Text) { Line = Peek.Line }; continue; }
            if (Op("!") && PeekAt(1).Kind == TK.Id) { _p++; e = new BangRef(e, Next().Text) { Line = Peek.Line }; continue; }
            if (Op("("))
            {
                _p++;
                var args = new List<Expr?>();
                while (!Op(")"))
                {
                    if (Op(",")) { args.Add(null); _p++; continue; }
                    args.Add(ParseExpr());
                    if (!AcceptOp(",")) break;
                    if (Op(")")) args.Add(null);
                }
                ExpectOp(")");
                e = new CallExpr(e, args) { Line = Peek.Line };
                continue;
            }
            return e;
        }
    }

    private Expr ParsePrimary()
    {
        var t = Peek;
        switch (t.Kind)
        {
            case TK.Num: _p++; return new Lit(t.Value) { Line = t.Line };
            case TK.Str: _p++; return new Lit(t.Value) { Line = t.Line };
            case TK.Date: _p++; return new Lit(t.Value) { Line = t.Line };
            case TK.Op when t.Text == "(":
                _p++;
                var inner = ParseExpr();
                ExpectOp(")");
                return inner;
            case TK.Id:
                _p++;
                switch (t.Text.ToLowerInvariant())
                {
                    case "true": return new Lit(true) { Line = t.Line };
                    case "false": return new Lit(false) { Line = t.Line };
                    case "null": return new Lit(DBNull.Value) { Line = t.Line };
                    case "nothing" or "empty": return new Lit(null) { Line = t.Line };
                    case "new": return new VarRef(Ident()) { Line = t.Line };
                }
                return new VarRef(t.Text) { Line = t.Line };
        }
        throw Error(t.Kind == TK.NL || t.Kind == TK.EOF ? "Expected a value." : $"Didn't expect '{t.Text}' here.");
    }
}
