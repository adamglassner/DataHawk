using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataHawk.Models;

namespace DataHawk.Services.Scripting;

/// <summary>Objects module code can use: DoCmd, CurrentDb, recordsets, Err, Me…</summary>
public abstract class BasicObject
{
    public virtual string TypeName => GetType().Name;
    public virtual object? Get(string name, BasicRuntime rt) => Invoke(name, [], rt);
    public virtual void Set(string name, object? value, BasicRuntime rt) => throw new BasicException($"{TypeName} doesn't have a {name} you can change.");
    public virtual object? Invoke(string name, List<object?> args, BasicRuntime rt) => throw new BasicException($"{TypeName} doesn't have {name}.");
    public virtual object? Index(List<object?> args, BasicRuntime rt) => throw new BasicException($"{TypeName} can't be used like that.");
    public virtual void SetIndex(List<object?> args, object? value, BasicRuntime rt) => throw new BasicException($"{TypeName} can't be changed like that.");
}

internal sealed class ExitSignal(string what) : Exception { public readonly string What = what; }
internal sealed class GoToSignal(string label) : Exception { public readonly string Label = label; }

public sealed class BasicArray(int length)
{
    public readonly List<object?> Items = Enumerable.Repeat<object?>(null, Math.Max(0, length)).ToList();
    public void Resize(int length)
    {
        while (Items.Count < length) Items.Add(null);
        if (Items.Count > length) Items.RemoveRange(length, Items.Count - length);
    }
}

internal sealed class Frame
{
    public readonly Dictionary<string, object?> Vars = new(StringComparer.OrdinalIgnoreCase);
    public Proc? Proc;
    public object? Result;
    public bool ResumeNext;
    public string? ErrorLabel;
}

/// <summary>
/// HawkBasic: runs Access-style VBA module code. Sub and Function, Dim, Const, If/ElseIf/Else, Select Case, For/Next,
/// For Each, Do/Loop, While/Wend, On Error Resume Next / GoTo, arrays, the usual VBA functions (MsgBox, InputBox,
/// Left, Mid, Format, DateAdd, IIf, Nz…), domain functions (DLookup, DCount, DSum…), DoCmd, CurrentDb.Execute,
/// recordsets (OpenRecordset, MoveNext, rs!Field, AddNew, Edit, Update) and Debug.Print.
/// </summary>
public sealed partial class BasicRuntime
{
    public DhDatabase Db { get; }
    public IAppHost Host { get; }
    /// <summary>The form the code runs for (Me), when it runs from a form.</summary>
    public BasicObject? Me { get; set; }
    public List<BasicException> Problems { get; } = [];
    public bool Warnings { get; set; } = true;
    public ErrObject Err { get; } = new();

    private readonly Dictionary<string, Proc> _procs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Frame _globals = new();
    private readonly Dictionary<string, object?> _constants = new(StringComparer.OrdinalIgnoreCase);
    private int _depth;
    private long _steps;
    public long MaxSteps { get; set; } = 20_000_000;

    private static readonly CultureInfo Cul = CultureInfo.CurrentCulture;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public BasicRuntime(DhDatabase db, IAppHost host, bool loadModules = true)
    {
        Db = db;
        Host = host;
        foreach (var (k, v) in Constants) _constants[k] = v;
        _globals.Vars["DoCmd"] = new DoCmdObject();
        _globals.Vars["CurrentDb"] = new CurrentDbObject();
        _globals.Vars["Debug"] = new DebugObject();
        _globals.Vars["Err"] = Err;
        _globals.Vars["Application"] = new ApplicationObject();
        if (loadModules) LoadModules();
    }

    private static readonly (string, object?)[] Constants =
    [
        ("vbCrLf", "\r\n"), ("vbNewLine", "\r\n"), ("vbCr", "\r"), ("vbLf", "\n"), ("vbTab", "\t"), ("vbNullString", ""),
        ("vbOKOnly", 0.0), ("vbOKCancel", 1.0), ("vbAbortRetryIgnore", 2.0), ("vbYesNoCancel", 3.0), ("vbYesNo", 4.0), ("vbRetryCancel", 5.0),
        ("vbCritical", 16.0), ("vbQuestion", 32.0), ("vbExclamation", 48.0), ("vbInformation", 64.0),
        ("vbOK", 1.0), ("vbCancel", 2.0), ("vbAbort", 3.0), ("vbRetry", 4.0), ("vbIgnore", 5.0), ("vbYes", 6.0), ("vbNo", 7.0),
        ("vbSunday", 1.0), ("vbMonday", 2.0), ("vbTuesday", 3.0), ("vbWednesday", 4.0), ("vbThursday", 5.0), ("vbFriday", 6.0), ("vbSaturday", 7.0),
        ("acNormal", 0.0), ("acViewNormal", 0.0), ("acDesign", 1.0), ("acViewDesign", 1.0), ("acPreview", 2.0), ("acViewPreview", 2.0), ("acFormDS", 3.0),
        ("acTable", 0.0), ("acQuery", 1.0), ("acForm", 2.0), ("acReport", 3.0), ("acMacro", 4.0), ("acModule", 5.0),
        ("acExportDelim", 2.0), ("acImportDelim", 0.0), ("acFormatXLSX", "Excel"), ("acFormatPDF", "PDF"), ("acFormatTXT", "Text"), ("acFormatHTML", "HTML"),
        ("dbOpenDynaset", 2.0), ("dbOpenSnapshot", 4.0), ("dbOpenTable", 1.0), ("dbFailOnError", 128.0),
        ("acNext", 1.0), ("acPrevious", 2.0), ("acFirst", 3.0), ("acLast", 4.0), ("acNewRec", 5.0),
    ];

    // ===== Loading =====

    internal static ModuleAst Parse(string code, string module) => new Parser(Lexer.Lex(code), module).ParseModule();

    /// <summary>Checks code for mistakes. Returns the first one, or null.</summary>
    public static BasicException? Check(string code)
    {
        try { Parse(code, "Check"); return null; }
        catch (BasicException e) { return e; }
    }

    public void LoadModules()
    {
        _procs.Clear();
        Problems.Clear();
        foreach (var m in Db.ObjectsOf(ObjectKind.Module))
        {
            try
            {
                var ast = Parse(m.Definition, m.Name);
                foreach (var p in ast.Procs) _procs[p.Name] = p;
                foreach (var d in ast.Declarations) Exec(d, _globals);
            }
            catch (BasicException e)
            {
                e.Procedure = m.Name;
                Problems.Add(e);
            }
        }
    }

    public bool HasProcedure(string name) => _procs.ContainsKey(name.Trim().TrimEnd(')').TrimEnd('(').Trim());
    public IEnumerable<string> Procedures => _procs.Keys;
    public IEnumerable<(string Name, string Module, bool IsFunction)> ProcedureList => _procs.Values.Select(p => (p.Name, p.Module, p.IsFunction));

    /// <summary>Calls a Sub or Function by name.</summary>
    public object? Call(string name, params object?[] args)
    {
        if (!_procs.TryGetValue(name, out var p)) throw new BasicException($"There's no Sub or Function called {name}.");
        _steps = 0;
        return Invoke(p, args.ToList(), null, null);
    }

    /// <summary>Runs "=Function()" or "Function(args)" written in a form or macro.</summary>
    public object? CallExpression(string text)
    {
        string t = text.Trim().TrimStart('=');
        _steps = 0;
        return Evaluate(t);
    }

    public object? Evaluate(string expression)
    {
        var toks = Lexer.Lex(expression);
        var parser = new Parser(toks, "Immediate");
        var e = parser.ParseExpr();
        _steps = 0;
        return Eval(e, new Frame());
    }

    /// <summary>Runs statements (the Immediate window). "? x" prints x.</summary>
    public void Execute(string statements)
    {
        string code = statements.Trim();
        if (code.StartsWith('?')) code = "Debug.Print " + code[1..];
        var ast = Parse("Sub __Immediate()\n" + code + "\nEnd Sub", "Immediate");
        _steps = 0;
        var f = new Frame { Proc = ast.Procs[0] };
        RunBody(ast.Procs[0].Body, f);
    }

    // ===== Running =====

    private object? Invoke(Proc p, List<object?> args, List<Expr?>? argExprs, Frame? caller)
    {
        if (++_depth > 200) { _depth = 0; throw new BasicException($"{p.Name} calls itself too many times.", p.Line); }
        try
        {
            var f = new Frame { Proc = p };
            for (int i = 0; i < p.Params.Count; i++)
            {
                var (name, optional, def, _) = p.Params[i];
                if (i < args.Count && args[i] is not MissingArg) f.Vars[name] = args[i];
                else if (optional) f.Vars[name] = def != null ? Eval(def, _globals) : null;
                else throw new BasicException($"{p.Name} needs a value for {name}.", p.Line);
            }
            if (args.Count > p.Params.Count) throw new BasicException($"{p.Name} was given too many values.", p.Line);
            RunBody(p.Body, f);
            // ByRef: plain variables passed in get the new values back.
            if (argExprs != null && caller != null)
                for (int i = 0; i < Math.Min(argExprs.Count, p.Params.Count); i++)
                    if (!p.Params[i].ByVal && argExprs[i] is VarRef v && caller.Vars.ContainsKey(v.Name))
                        caller.Vars[v.Name] = f.Vars[p.Params[i].Name];
            return p.IsFunction ? f.Result : null;
        }
        finally { _depth--; }
    }

    private void RunBody(List<Stmt> body, Frame f)
    {
        int i = 0;
        while (i < body.Count)
        {
            try
            {
                ExecGuarded(body[i], f);
                i++;
            }
            catch (GoToSignal g)
            {
                int k = body.FindIndex(s => s is LabelStmt l && string.Equals(l.Name, g.Label, StringComparison.OrdinalIgnoreCase));
                if (k < 0) throw new BasicException($"There's no label called {g.Label}.", body[Math.Min(i, body.Count - 1)].Line);
                i = k + 1;
            }
            catch (ExitSignal e) when (e.What is "sub" or "function" or "property")
            {
                break;
            }
        }
    }

    private void ExecBlock(List<Stmt> body, Frame f)
    {
        foreach (var s in body) ExecGuarded(s, f);
    }

    private void ExecGuarded(Stmt s, Frame f)
    {
        try { Exec(s, f); }
        catch (ExitSignal) { throw; }
        catch (GoToSignal) { throw; }
        catch (Exception ex) when (f.ResumeNext || f.ErrorLabel != null)
        {
            Err.Set(ex);
            if (f.ResumeNext) return;
            string label = f.ErrorLabel!;
            f.ErrorLabel = null;
            throw new GoToSignal(label);
        }
        catch (BasicException ex)
        {
            if (ex.Line == 0) ex.Line = s.Line;
            if (ex.Procedure.Length == 0 && f.Proc != null) ex.Procedure = f.Proc.Name;
            throw;
        }
        catch (DbUserException ex) { throw new BasicException(ex.Message, s.Line) { Procedure = f.Proc?.Name ?? "" }; }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { throw new BasicException(ex.Message.Replace("SQLite Error 1: ", ""), s.Line) { Procedure = f.Proc?.Name ?? "" }; }
        catch (InvalidCastException ex) { throw new BasicException("Type mismatch: " + ex.Message, s.Line) { Procedure = f.Proc?.Name ?? "" }; }
        catch (FormatException ex) { throw new BasicException("Type mismatch: " + ex.Message, s.Line) { Procedure = f.Proc?.Name ?? "" }; }
        catch (OverflowException) { throw new BasicException("Overflow.", s.Line) { Procedure = f.Proc?.Name ?? "" }; }
        catch (DivideByZeroException) { throw new BasicException("Division by zero.", s.Line) { Procedure = f.Proc?.Name ?? "" }; }
    }

    private void Exec(Stmt s, Frame f)
    {
        if (++_steps > MaxSteps) throw new BasicException("The code ran for too long (an endless loop?) and was stopped.", s.Line);
        switch (s)
        {
            case DimStmt d:
                foreach (var (name, size, init) in d.Vars)
                {
                    if (size != null)
                    {
                        int n = (int)Num(Eval(size, f)) + 1;
                        if (f.Vars.TryGetValue(name, out var existing) && existing is BasicArray arr) arr.Resize(Math.Max(0, n));
                        else f.Vars[name] = new BasicArray(Math.Max(0, n));
                    }
                    else if (d.IsConst || init != null) f.Vars[name] = init != null ? Eval(init, f) : null;
                    else if (!f.Vars.ContainsKey(name)) f.Vars[name] = null;
                }
                break;
            case AssignStmt a:
                Assign(a.Target, Eval(a.Value, f), f);
                break;
            case CallStmt c:
                CallTarget(c.Target, c.Args, f, wantResult: false);
                break;
            case PrintStmt p:
                Host.DebugPrint(string.Join(" ", p.Items.Select(e => Str(Eval(e, f)))));
                break;
            case IfStmt i:
            {
                bool done = false;
                foreach (var (cond, body) in i.Branches)
                {
                    if (!Bool(Eval(cond, f))) continue;
                    ExecBlock(body, f);
                    done = true;
                    break;
                }
                if (!done && i.Else != null) ExecBlock(i.Else, f);
                break;
            }
            case ForStmt fo:
            {
                double from = Num(Eval(fo.From, f)), to = Num(Eval(fo.To, f)), step = fo.Step != null ? Num(Eval(fo.Step, f)) : 1;
                if (step == 0) throw new BasicException("For ... Step can't be 0.", s.Line);
                Assign(new VarRef(fo.Var), from, f);
                while (true)
                {
                    double v = Num(Lookup(fo.Var, f));
                    if (step > 0 ? v > to : v < to) break;
                    try { ExecBlock(fo.Body, f); }
                    catch (ExitSignal e) when (e.What == "for") { break; }
                    Assign(new VarRef(fo.Var), Num(Lookup(fo.Var, f)) + step, f);
                }
                break;
            }
            case ForEachStmt fe:
            {
                var source = Eval(fe.Source, f);
                IEnumerable<object?> items = source switch
                {
                    BasicArray arr => arr.Items.ToList(),
                    CollectionObject col => col.Items.ToList(),
                    string str => str.Select(ch => (object?)ch.ToString()).ToList(),
                    _ => throw new BasicException("For Each needs an array or a collection.", s.Line),
                };
                foreach (var item in items)
                {
                    Assign(new VarRef(fe.Var), item, f);
                    try { ExecBlock(fe.Body, f); }
                    catch (ExitSignal e) when (e.What == "for") { break; }
                }
                break;
            }
            case DoStmt d:
                while (true)
                {
                    if (d.PreCond != null && Bool(Eval(d.PreCond, f)) == d.PreUntil) break;
                    try { ExecBlock(d.Body, f); }
                    catch (ExitSignal e) when (e.What == "do") { break; }
                    if (d.PostCond != null && Bool(Eval(d.PostCond, f)) == d.PostUntil) break;
                    if (++_steps > MaxSteps) throw new BasicException("The code ran for too long (an endless loop?) and was stopped.", s.Line);
                }
                break;
            case SelectStmt sel:
            {
                var subject = Eval(sel.Subject, f);
                bool matched = false;
                foreach (var (tests, body) in sel.Cases)
                {
                    if (!tests.Any(t => CaseMatches(subject, t, f))) continue;
                    ExecBlock(body, f);
                    matched = true;
                    break;
                }
                if (!matched && sel.Else != null) ExecBlock(sel.Else, f);
                break;
            }
            case ExitStmt x:
                throw new ExitSignal(x.What);
            case OnErrorStmt oe:
                f.ResumeNext = oe.Mode == "next";
                f.ErrorLabel = oe.Mode == "goto" ? oe.Label : null;
                if (oe.Mode == "off") Err.Clear();
                break;
            case GoToStmt g:
                throw new GoToSignal(g.Label);
            case LabelStmt or NoOpStmt:
                break;
        }
    }

    private bool CaseMatches(object? subject, CaseTest t, Frame f)
    {
        var a = Eval(t.A, f);
        if (t.Op == "to") return Compare(subject, a) >= 0 && Compare(subject, Eval(t.B!, f)) <= 0;
        int c = Compare(subject, a);
        return t.Op switch
        {
            "<" => c < 0,
            ">" => c > 0,
            "<=" => c <= 0,
            ">=" => c >= 0,
            "<>" => c != 0,
            _ => c == 0,
        };
    }

    // ===== Names =====

    private object? Lookup(string name, Frame f)
    {
        if (f.Proc is { IsFunction: true } p && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return f.Result;
        if (f.Vars.TryGetValue(name, out var v)) return v;
        if (_globals.Vars.TryGetValue(name, out v)) return v;
        if (_constants.TryGetValue(name, out v)) return v;
        if (string.Equals(name, "Me", StringComparison.OrdinalIgnoreCase)) return Me ?? throw new BasicException("Me only works in code that runs from a form.");
        if (_procs.TryGetValue(name, out var proc)) return Invoke(proc, [], null, null);
        if (Builtins.TryGetValue(name, out var fn)) return fn(this, []);
        return null; // undeclared variables start Empty, like VBA without Option Explicit
    }

    private void Assign(Expr target, object? value, Frame f)
    {
        switch (target)
        {
            case VarRef v:
                if (f.Proc is { IsFunction: true } p && string.Equals(p.Name, v.Name, StringComparison.OrdinalIgnoreCase))
                {
                    f.Result = value;
                    return;
                }
                if (_constants.ContainsKey(v.Name)) throw new BasicException($"{v.Name} is a constant and can't be changed.");
                if (f.Vars.ContainsKey(v.Name) || !_globals.Vars.ContainsKey(v.Name)) f.Vars[v.Name] = value;
                else _globals.Vars[v.Name] = value;
                return;
            case CallExpr c when c.Target is VarRef arrName && Lookup(arrName.Name, f) is BasicArray arr:
            {
                int i = (int)Num(Eval(c.Args.FirstOrDefault() ?? throw new BasicException("Which item?"), f));
                if (i < 0 || i >= arr.Items.Count) throw new BasicException($"{arrName.Name}({i}) is outside the array (0 to {arr.Items.Count - 1}).");
                arr.Items[i] = value;
                return;
            }
            case CallExpr c:
            {
                var obj = Eval(c.Target, f) as BasicObject ?? throw new BasicException("That can't be changed.");
                obj.SetIndex(c.Args.Select(a => a == null ? null : Eval(a, f)).ToList(), value, this);
                return;
            }
            case MemberRef m:
            {
                var obj = Eval(m.Obj, f) as BasicObject ?? throw new BasicException($"{m.Name} can't be changed here.");
                obj.Set(m.Name, value, this);
                return;
            }
            case BangRef b:
            {
                var obj = Eval(b.Obj, f) as BasicObject ?? throw new BasicException($"!{b.Name} needs a recordset or a form.");
                obj.SetIndex([b.Name], value, this);
                return;
            }
        }
        throw new BasicException("You can't assign a value to that.");
    }

    private object? CallTarget(Expr target, List<Expr?> argExprs, Frame f, bool wantResult)
    {
        List<object?> Args() => argExprs.Select(a => a == null ? MissingArg.Value : Eval(a, f)).ToList();
        switch (target)
        {
            case VarRef v:
            {
                if (f.Vars.TryGetValue(v.Name, out var local) || _globals.Vars.TryGetValue(v.Name, out local))
                {
                    if (local is BasicArray arr)
                    {
                        int i = (int)Num(Args().FirstOrDefault());
                        if (i < 0 || i >= arr.Items.Count) throw new BasicException($"{v.Name}({i}) is outside the array (0 to {arr.Items.Count - 1}).");
                        return arr.Items[i];
                    }
                    if (local is BasicObject bo) return argExprs.Count == 0 ? bo : bo.Index(Args(), this);
                }
                if (_procs.TryGetValue(v.Name, out var p)) return Invoke(p, Args(), argExprs, f);
                if (Builtins.TryGetValue(v.Name, out var fn)) return fn(this, Args().Select(a => a is MissingArg ? null : a).ToList());
                if (string.Equals(v.Name, "Me", StringComparison.OrdinalIgnoreCase) && Me != null) return Me.Index(Args(), this);
                throw new BasicException($"There's no Sub or Function called {v.Name}.");
            }
            case MemberRef m:
            {
                var obj = Eval(m.Obj, f);
                if (obj is BasicObject bo) return argExprs.Count == 0 && wantResult ? bo.Get(m.Name, this) : bo.Invoke(m.Name, Args().Select(a => a is MissingArg ? null : a).ToList(), this);
                throw new BasicException($"{Describe(m.Obj)} isn't an object, so it has no {m.Name}.");
            }
            default:
            {
                var obj = Eval(target, f);
                if (obj is BasicObject bo) return bo.Index(Args(), this);
                if (argExprs.Count == 0) return obj;
                throw new BasicException("That isn't something you can call.");
            }
        }
    }

    private static string Describe(Expr e) => e switch { VarRef v => v.Name, MemberRef m => Describe(m.Obj) + "." + m.Name, _ => "That" };

    internal object? Eval(Expr e, Frame f)
    {
        switch (e)
        {
            case Lit l: return l.Value;
            case VarRef v: return Lookup(v.Name, f);
            case MemberRef m:
            {
                var obj = Eval(m.Obj, f);
                if (obj is BasicObject bo) return bo.Get(m.Name, this);
                throw new BasicException($"{Describe(m.Obj)} isn't an object, so it has no {m.Name}.", e.Line);
            }
            case BangRef b:
            {
                var obj = Eval(b.Obj, f);
                if (obj is BasicObject bo) return bo.Index([b.Name], this);
                throw new BasicException($"!{b.Name} needs a recordset or a form.", e.Line);
            }
            case CallExpr c: return CallTarget(c.Target, c.Args, f, wantResult: true);
            case Unary u:
            {
                var v = Eval(u.E, f);
                if (v is DBNull) return DBNull.Value;
                if (u.Op == "-") return -Num(v);
                return v is bool bb ? !bb : v is double or long or int ? (object)(double)~(long)Num(v) : !Bool(v);
            }
            case Binary b:
            {
                if (b.Op is "and" or "andalso")
                {
                    var l = Eval(b.A, f);
                    if (b.Op == "andalso" && !Bool(l)) return false;
                    var r = Eval(b.B, f);
                    return Logic(l, r, (x, y) => x && y, (x, y) => x & y);
                }
                if (b.Op is "or" or "orelse")
                {
                    var l = Eval(b.A, f);
                    if (b.Op == "orelse" && Bool(l)) return true;
                    var r = Eval(b.B, f);
                    return Logic(l, r, (x, y) => x || y, (x, y) => x | y);
                }
                var a = Eval(b.A, f);
                var c2 = Eval(b.B, f);
                return Operate(b.Op, a, c2);
            }
        }
        throw new BasicException("Unknown expression.", e.Line);
    }

    private static object? Logic(object? a, object? b, Func<bool, bool, bool> logical, Func<long, long, long> bitwise)
    {
        if (a is DBNull || b is DBNull) return DBNull.Value;
        if (a is bool || b is bool || a is null || b is null || a is string || b is string) return logical(Bool(a), Bool(b));
        return (double)bitwise((long)Num(a), (long)Num(b));
    }

    public static object? Operate(string op, object? a, object? b)
    {
        a = U(a);
        b = U(b);
        switch (op)
        {
            case "&": return Str(a) + Str(b);
            case "is": return ReferenceEquals(a, b) || a == null && b == null;
            case "xor": return Bool(a) ^ Bool(b);
            case "eqv": return Bool(a) == Bool(b);
            case "imp": return !Bool(a) || Bool(b);
        }
        if (a is DBNull || b is DBNull) return DBNull.Value;
        switch (op)
        {
            case "+":
                if (a is string sa && b is string sb) return sa + sb;
                if (a is DateTime da && IsNumeric(b)) return da.AddDays(Num(b));
                if (b is DateTime db2 && IsNumeric(a)) return db2.AddDays(Num(a));
                if ((a is string && !IsNumeric(a)) || (b is string && !IsNumeric(b))) return Str(a) + Str(b);
                return Num(a) + Num(b);
            case "-":
                if (a is DateTime d1 && b is DateTime d2) return (d1 - d2).TotalDays;
                if (a is DateTime d3) return d3.AddDays(-Num(b));
                return Num(a) - Num(b);
            case "*": return Num(a) * Num(b);
            case "/":
            {
                double div = Num(b);
                if (div == 0) throw new DivideByZeroException();
                return Num(a) / div;
            }
            case "\\":
            {
                long div = (long)Math.Round(Num(b));
                if (div == 0) throw new DivideByZeroException();
                return (double)((long)Math.Round(Num(a)) / div);
            }
            case "mod":
            {
                long div = (long)Math.Round(Num(b));
                if (div == 0) throw new DivideByZeroException();
                return (double)((long)Math.Round(Num(a)) % div);
            }
            case "^": return Math.Pow(Num(a), Num(b));
            case "=": return Compare(a, b) == 0;
            case "<>": return Compare(a, b) != 0;
            case "<": return Compare(a, b) < 0;
            case ">": return Compare(a, b) > 0;
            case "<=": return Compare(a, b) <= 0;
            case ">=": return Compare(a, b) >= 0;
            case "like": return Like(Str(a), Str(b));
        }
        throw new BasicException($"Unknown operator {op}.");
    }

    public static bool Like(string text, string pattern)
    {
        var sb = new StringBuilder("^");
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            switch (c)
            {
                case '*': sb.Append(".*"); break;
                case '?': sb.Append('.'); break;
                case '#': sb.Append("[0-9]"); break;
                case '[':
                    int j = pattern.IndexOf(']', i + 1);
                    if (j < 0) { sb.Append(@"\["); break; }
                    string set = pattern[(i + 1)..j];
                    sb.Append('[').Append(set.StartsWith('!') ? "^" + Regex.Escape(set[1..]) : Regex.Escape(set)).Append(']');
                    i = j;
                    break;
                default: sb.Append(Regex.Escape(c.ToString())); break;
            }
        }
        sb.Append('$');
        return Regex.IsMatch(text, sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.Singleline);
    }

    // ===== Values =====

    /// <summary>A Field object stands for its value (VBA's default property).</summary>
    public static object? U(object? v) => v is FieldObject f ? f.Current : v;

    public static bool IsNumeric(object? v) => U(v) switch
    {
        null => true,
        double or long or int or decimal or bool or float or short => true,
        string s => double.TryParse(s, NumberStyles.Any, Cul, out _) || double.TryParse(s, NumberStyles.Any, Inv, out _),
        _ => false,
    };

    public static double Num(object? v)
    {
        v = U(v);
        switch (v)
        {
            case null: return 0;
            case DBNull: throw new BasicException("Invalid use of Null.");
            case double d: return d;
            case long l: return l;
            case int i: return i;
            case decimal m: return (double)m;
            case float fl: return fl;
            case bool b: return b ? -1 : 0;
            case DateTime dt: return dt.ToOADate();
            case string s:
                if (s.Trim().Length == 0) return 0;
                if (double.TryParse(s, NumberStyles.Any, Cul, out var x)) return x;
                if (double.TryParse(s, NumberStyles.Any, Inv, out x)) return x;
                throw new BasicException($"Type mismatch: \"{s}\" isn't a number.");
        }
        try { return Convert.ToDouble(v, Inv); }
        catch { throw new BasicException("Type mismatch: that isn't a number."); }
    }

    public static string Str(object? v) => U(v) switch
    {
        null or DBNull or MissingArg => "",
        bool b => b ? "True" : "False",
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? d.ToString("0", Cul) : d.ToString("G15", Cul),
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("d", Cul) : dt.ToString("g", Cul),
        decimal m => m.ToString(Cul),
        long l => l.ToString(Cul),
        BasicObject o => o.TypeName,
        _ => Convert.ToString(v, Cul) ?? "",
    };

    public static bool Bool(object? v) => U(v) switch
    {
        null or DBNull => false,
        bool b => b,
        string s => s.Trim().ToLowerInvariant() switch { "true" or "yes" => true, "false" or "no" or "" => false, _ => Num(s) != 0 },
        BasicObject => true,
        _ => Num(v) != 0,
    };

    public static int Compare(object? a, object? b)
    {
        a = U(a);
        b = U(b);
        if (a is string sa && b is string sb) return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        if (a is DateTime || b is DateTime)
        {
            var da = ToDate(a);
            var db = ToDate(b);
            if (da != null && db != null) return da.Value.CompareTo(db.Value);
        }
        if (IsNumeric(a) && IsNumeric(b)) return Num(a).CompareTo(Num(b));
        return string.Compare(Str(a), Str(b), StringComparison.CurrentCultureIgnoreCase);
    }

    public static DateTime? ToDate(object? v) => v switch
    {
        DateTime d => d,
        double d => DateTime.FromOADate(d),
        long l => DateTime.FromOADate(l),
        string s => Values.ParseDate(s),
        _ => null,
    };

    /// <summary>A value from SQLite or a DataTable as the runtime keeps it (numbers become double).</summary>
    public static object? FromData(object? v) => v switch
    {
        null => null,
        DBNull => DBNull.Value,
        long l => (double)l,
        int i => (double)i,
        decimal m => (double)m,
        _ => v,
    };
}

/// <summary>An argument that was left out (DoCmd.OpenForm "X", , , "...").</summary>
public sealed class MissingArg
{
    public static readonly MissingArg Value = new();
    private MissingArg() { }
}

public sealed class ErrObject : BasicObject
{
    public double Number { get; private set; }
    public string Description { get; private set; } = "";
    public override string TypeName => "Err";

    public void Set(Exception ex)
    {
        Number = ex is BasicException ? 1000 : ex is DivideByZeroException ? 11 : 5;
        Description = ex.Message;
    }

    public void Clear() { Number = 0; Description = ""; }

    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "number" => Number,
        "description" => Description,
        "source" => "DataHawk",
        _ => base.Get(name, rt),
    };

    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        switch (name.ToLowerInvariant())
        {
            case "clear": Clear(); return null;
            case "raise":
                Number = args.Count > 0 ? BasicRuntime.Num(args[0]) : 1000;
                Description = args.Count > 2 && args[2] != null ? BasicRuntime.Str(args[2]) : $"Error {Number}";
                throw new BasicException(Description);
            case "number" or "description": return Get(name, rt);
        }
        return base.Invoke(name, args, rt);
    }
}

public sealed class CollectionObject : BasicObject
{
    public readonly List<object?> Items = [];
    public override string TypeName => "Collection";
    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() == "count" ? (double)Items.Count : base.Get(name, rt);
    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        switch (name.ToLowerInvariant())
        {
            case "add": Items.Add(args.FirstOrDefault()); return null;
            case "remove": Items.RemoveAt((int)BasicRuntime.Num(args.FirstOrDefault()) - 1); return null;
            case "count": return (double)Items.Count;
            case "item": return Index(args, rt);
        }
        return base.Invoke(name, args, rt);
    }
    public override object? Index(List<object?> args, BasicRuntime rt) => Items[(int)BasicRuntime.Num(args.FirstOrDefault()) - 1];
}

internal sealed class DebugObject : BasicObject
{
    public override string TypeName => "Debug";
    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        if (name.Equals("Print", StringComparison.OrdinalIgnoreCase)) { rt.Host.DebugPrint(string.Join(" ", args.Select(BasicRuntime.Str))); return null; }
        if (name.Equals("Assert", StringComparison.OrdinalIgnoreCase)) { if (!BasicRuntime.Bool(args.FirstOrDefault())) throw new BasicException("Debug.Assert failed."); return null; }
        return base.Invoke(name, args, rt);
    }
}

internal sealed class ApplicationObject : BasicObject
{
    public override string TypeName => "Application";
    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "name" => "DataHawk",
        "version" => App.VersionText,
        "currentproject" or "currentdb" => rt.Db.FilePath,
        _ => base.Get(name, rt),
    };
    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        if (name.Equals("Quit", StringComparison.OrdinalIgnoreCase)) { rt.Host.Quit(); return null; }
        if (name.Equals("Run", StringComparison.OrdinalIgnoreCase)) return rt.Call(BasicRuntime.Str(args.FirstOrDefault()), args.Skip(1).ToArray());
        return Get(name, rt);
    }
}

internal sealed class DoCmdObject : BasicObject
{
    public override string TypeName => "DoCmd";

    private static string View(object? v, string normal = "Normal") => v is null or MissingArg ? normal : BasicRuntime.Num(v) switch
    {
        1 => "Design",
        2 => "Preview",
        3 => "Datasheet",
        _ => normal,
    };

    private static string A(List<object?> args, int i) => i < args.Count ? BasicRuntime.Str(args[i]) : "";

    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        var db = rt.Db;
        switch (name.ToLowerInvariant())
        {
            case "openform": rt.Host.OpenObject(ObjectKind.Form, A(args, 0), View(args.ElementAtOrDefault(1)), A(args, 3)); return null;
            case "openreport": rt.Host.OpenObject(ObjectKind.Report, A(args, 0), View(args.ElementAtOrDefault(1), "Preview"), A(args, 3)); return null;
            case "opentable": rt.Host.OpenObject(ObjectKind.Table, A(args, 0), View(args.ElementAtOrDefault(1))); return null;
            case "openquery": rt.Host.OpenObject(ObjectKind.Query, A(args, 0), View(args.ElementAtOrDefault(1))); return null;
            case "openmodule": rt.Host.OpenObject(ObjectKind.Module, A(args, 0)); return null;
            case "close":
            {
                ObjectKind? kind = null;
                if (args.Count > 0 && args[0] is double k)
                    kind = (int)k switch { 0 => ObjectKind.Table, 1 => ObjectKind.Query, 2 => ObjectKind.Form, 3 => ObjectKind.Report, 4 => ObjectKind.Macro, _ => ObjectKind.Module };
                rt.Host.CloseObject(kind, args.Count > 1 ? A(args, 1) : null);
                return null;
            }
            case "runsql":
            {
                string sql = A(args, 0);
                var r = Queries.RunSql(db, sql, p => rt.Host.InputBox(p, "Enter Parameter Value", ""),
                    rt.Warnings ? msg => rt.Host.MessageBox(msg, 4 + 48, "DataHawk") == 6 : null);
                return (double)r.Affected;
            }
            case "openrecordset": return new RecordsetObject(db, A(args, 0));
            case "runmacro": Macros.Run(db, A(args, 0), rt.Host, rt); return null;
            case "runcode": return rt.CallExpression(A(args, 0));
            case "beep": rt.Host.Beep(); return null;
            case "requery" or "showallrecords" or "refresh": rt.Host.Requery(); return null;
            case "quit": rt.Host.Quit(); return null;
            case "setwarnings": rt.Warnings = args.Count == 0 || BasicRuntime.Bool(args[0]); return null;
            case "transfertext" or "transferspreadsheet":
            {
                // DoCmd.TransferText acExportDelim, , "Table", "C:\file.csv", True
                string table = A(args, 2), file = A(args, 3);
                double mode = args.Count > 0 && args[0] is double m ? m : 0;
                if (name.Equals("transferspreadsheet", StringComparison.OrdinalIgnoreCase) ? mode == 1 : mode is 2 or 3 or 4)
                    rt.Host.Export(table, file);
                else
                    ImportExport.ImportFile(db, file, table, append: db.Table(table) != null);
                return null;
            }
            case "outputto":
                rt.Host.Export(A(args, 1), A(args, 3));
                return null;
            case "gotorecord" or "maximize" or "minimize" or "restore" or "echo" or "hourglass" or "repaint" or "save" or "setfocus" or "gotocontrol":
                return null;
        }
        return base.Invoke(name, args, rt);
    }
}

internal sealed class CurrentDbObject : BasicObject
{
    public override string TypeName => "Database";
    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "name" => rt.Db.FilePath,
        "recordsaffected" => LastAffected,
        _ => Invoke(name, [], rt),
    };

    public double LastAffected { get; private set; }

    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        switch (name.ToLowerInvariant())
        {
            case "execute":
            {
                var r = Queries.RunSql(rt.Db, BasicRuntime.Str(args.FirstOrDefault()), p => rt.Host.InputBox(p, "Enter Parameter Value", ""));
                LastAffected = r.Affected;
                return null;
            }
            case "openrecordset": return new RecordsetObject(rt.Db, BasicRuntime.Str(args.FirstOrDefault()));
            case "name": return rt.Db.FilePath;
        }
        return base.Invoke(name, args, rt);
    }

    public override object? Index(List<object?> args, BasicRuntime rt) => this;
}

/// <summary>A recordset: the records of a table (which can be changed) or of a query or SQL (read-only).</summary>
public sealed class RecordsetObject : BasicObject
{
    private readonly DhDatabase _db;
    private readonly TableDef? _table;
    private readonly List<string> _names = [];
    private readonly List<object?[]> _rows = [];
    private readonly List<long> _rowIds = [];
    private int _pos;
    private string _mode = "";
    private Dictionary<string, object?>? _buffer;
    public override string TypeName => "Recordset";

    public RecordsetObject(DhDatabase db, string source)
    {
        _db = db;
        _table = db.Table(source.Trim().Trim('[', ']'));
        if (_table != null)
        {
            _names.AddRange(_table.Fields.Select(f => f.Name));
            string cols = string.Join(", ", _table.Fields.Select(f => Sql.Q(f.Name)));
            foreach (var r in db.Rows($"SELECT rowid, {cols} FROM {_table.Q}"))
            {
                _rowIds.Add(Convert.ToInt64(r[0], CultureInfo.InvariantCulture));
                _rows.Add(r.Skip(1).ToArray());
            }
            return;
        }
        DataTable data;
        if (db.Object(ObjectKind.Query, source.Trim().Trim('[', ']')) is not null) data = Queries.Run(db, source.Trim().Trim('[', ']')).Data;
        else
        {
            var prepared = Queries.Prepare(source, db, _ => "") ?? throw new BasicException("The SQL couldn't be run.");
            data = db.Query(prepared.Sql, prepared.Parameters);
        }
        foreach (DataColumn c in data.Columns) _names.Add(c.ColumnName);
        foreach (DataRow r in data.Rows) _rows.Add(r.ItemArray.Select(v => v is DBNull ? null : v).ToArray());
    }

    private int Col(string name)
    {
        int i = _names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new BasicException($"The recordset has no field called {name}.");
        return i;
    }

    private void NeedRecord()
    {
        if (_pos < 0 || _pos >= _rows.Count) throw new BasicException("There's no current record (EOF or BOF).");
    }

    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "eof" => _pos >= _rows.Count,
        "bof" => _pos < 0 || _rows.Count == 0,
        "recordcount" => (double)_rows.Count,
        "absoluteposition" => (double)_pos,
        "fields" => new FieldsObject(this),
        "nomatch" => NoMatch,
        _ => Invoke(name, [], rt),
    };

    public bool NoMatch { get; private set; }

    public override object? Invoke(string name, List<object?> args, BasicRuntime rt)
    {
        switch (name.ToLowerInvariant())
        {
            case "movenext": _pos = Math.Min(_pos + 1, _rows.Count); return null;
            case "moveprevious": _pos = Math.Max(_pos - 1, -1); return null;
            case "movefirst": _pos = 0; return null;
            case "movelast": _pos = Math.Max(0, _rows.Count - 1); return null;
            case "move": _pos = Math.Clamp(_pos + (int)BasicRuntime.Num(args.FirstOrDefault()), -1, _rows.Count); return null;
            case "close": return null;
            case "fields": return args.Count == 0 ? new FieldsObject(this) : Value(args[0]);
            case "findfirst" or "findnext":
            {
                string crit = BasicRuntime.Str(args.FirstOrDefault());
                int start = name.Equals("findfirst", StringComparison.OrdinalIgnoreCase) ? 0 : _pos + 1;
                NoMatch = true;
                for (int i = start; i < _rows.Count; i++)
                {
                    if (!RowMatches(i, crit, rt)) continue;
                    _pos = i;
                    NoMatch = false;
                    break;
                }
                return null;
            }
            case "addnew":
                RequireTable();
                _mode = "add";
                _buffer = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                return null;
            case "edit":
                RequireTable();
                NeedRecord();
                _mode = "edit";
                _buffer = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                return null;
            case "cancelupdate": _mode = ""; _buffer = null; return null;
            case "update": Update(); return null;
            case "delete":
            {
                RequireTable();
                NeedRecord();
                _db.Exec($"DELETE FROM {_table!.Q} WHERE rowid=@r", ("r", _rowIds[_pos]));
                _rows.RemoveAt(_pos);
                _rowIds.RemoveAt(_pos);
                return null;
            }
        }
        return base.Invoke(name, args, rt);
    }

    private bool RowMatches(int i, string crit, BasicRuntime rt)
    {
        // Evaluate the criteria with the row's fields: "[City] = 'Salem'".
        string expr = Regex.Replace(crit, @"\[([^\]]+)\]", m =>
        {
            int c = _names.FindIndex(n => string.Equals(n, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
            if (c < 0) return m.Value;
            var v = _rows[i][c];
            return v == null ? "Null" : v is string s ? "\"" + s.Replace("\"", "\"\"") + "\"" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "Null";
        }).Replace("'", "\"");
        try { return BasicRuntime.Bool(rt.Evaluate(expr)); }
        catch { return false; }
    }

    private void RequireTable()
    {
        if (_table == null) throw new BasicException("This recordset comes from a query, so it can't be changed. Open the table instead.");
    }

    private void Update()
    {
        if (_mode.Length == 0 || _buffer == null) throw new BasicException("Update needs AddNew or Edit first.");
        var t = _table!;
        var names = _buffer.Keys.ToList();
        if (_mode == "add")
        {
            string sql = names.Count == 0 ? $"INSERT INTO {t.Q} DEFAULT VALUES" : $"INSERT INTO {t.Q} ({string.Join(", ", names.Select(Sql.Q))}) VALUES ({string.Join(", ", names.Select((_, i) => "@v" + i))})";
            using (var cmd = _db.Command(sql))
            {
                for (int i = 0; i < names.Count; i++) cmd.Parameters.AddWithValue("@v" + i, ToDb(names[i], _buffer[names[i]]));
                cmd.ExecuteNonQuery();
            }
            long rid = Convert.ToInt64(_db.Scalar("SELECT last_insert_rowid()") ?? 0L, CultureInfo.InvariantCulture);
            _rowIds.Add(rid);
            _rows.Add(ReadRow(rid));
        }
        else
        {
            using (var cmd = _db.Command($"UPDATE {t.Q} SET {string.Join(", ", names.Select((n, i) => $"{Sql.Q(n)} = @v{i}"))} WHERE rowid=@r"))
            {
                for (int i = 0; i < names.Count; i++) cmd.Parameters.AddWithValue("@v" + i, ToDb(names[i], _buffer[names[i]]));
                cmd.Parameters.AddWithValue("@r", _rowIds[_pos]);
                cmd.ExecuteNonQuery();
            }
            _rows[_pos] = ReadRow(_rowIds[_pos]);
        }
        _mode = "";
        _buffer = null;
    }

    private object ToDb(string field, object? v)
    {
        var f = _table!.Field(field) ?? throw new BasicException($"The table has no field called {field}.");
        if (v is null or DBNull or MissingArg) return DBNull.Value;
        var type = _db.ClrType(f);
        if (v is string s && type != typeof(string)) return Values.TryParse(type, s, out var parsed) ? Values.ToDb(parsed) : throw new BasicException($"\"{s}\" doesn't fit {field} ({f.TypeText}).");
        if (type == typeof(bool)) return BasicRuntime.Bool(v) ? 1L : 0L;
        if (type == typeof(long) && v is double d) return (long)Math.Round(d);
        return Values.ToDb(v);
    }

    private object?[] ReadRow(long rid)
    {
        string cols = string.Join(", ", _table!.Fields.Select(f => Sql.Q(f.Name)));
        return _db.Rows($"SELECT {cols} FROM {_table.Q} WHERE rowid=@r", ("r", rid)).FirstOrDefault() ?? new object?[_names.Count];
    }

    internal object? Value(object? key)
    {
        int c = key is double d ? (int)d : Col(BasicRuntime.Str(key));
        if (_buffer != null && _buffer.TryGetValue(_names[c], out var pending)) return BasicRuntime.FromData(pending);
        NeedRecord();
        var v = _rows[_pos][c];
        var f = _table?.Field(_names[c]);
        if (f != null && v != null)
        {
            var typed = Values.FromDb(_db.ClrType(f), v);
            if (typed is DateTime or bool or string) return typed;
        }
        return v == null ? DBNull.Value : BasicRuntime.FromData(v);
    }

    internal void SetValue(object? key, object? value)
    {
        if (_buffer == null) throw new BasicException("Use AddNew or Edit before changing a field.");
        int c = key is double d ? (int)d : Col(BasicRuntime.Str(key));
        _buffer[_names[c]] = value;
    }

    internal string NameAt(int i) => _names[i];
    internal int FieldCount => _names.Count;

    public override object? Index(List<object?> args, BasicRuntime rt) => Value(args.FirstOrDefault());
    public override void SetIndex(List<object?> args, object? value, BasicRuntime rt) => SetValue(args.FirstOrDefault(), value);
}

internal sealed class FieldsObject(RecordsetObject rs) : BasicObject
{
    public override string TypeName => "Fields";
    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() == "count" ? (double)rs.FieldCount : base.Get(name, rt);
    public override object? Index(List<object?> args, BasicRuntime rt) => new FieldObject(rs, args.FirstOrDefault());
    public override object? Invoke(string name, List<object?> args, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "count" => (double)rs.FieldCount,
        "item" => Index(args, rt),
        _ => base.Invoke(name, args, rt),
    };
}

public sealed class FieldObject(RecordsetObject rs, object? key) : BasicObject
{
    public override string TypeName => "Field";
    public object? Current => rs.Value(key);
    public override object? Get(string name, BasicRuntime rt) => name.ToLowerInvariant() switch
    {
        "value" => rs.Value(key),
        "name" => key is double d ? rs.NameAt((int)d) : BasicRuntime.Str(key),
        _ => base.Get(name, rt),
    };
    public override void Set(string name, object? value, BasicRuntime rt)
    {
        if (name.Equals("Value", StringComparison.OrdinalIgnoreCase)) rs.SetValue(key, value);
        else base.Set(name, value, rt);
    }
}
