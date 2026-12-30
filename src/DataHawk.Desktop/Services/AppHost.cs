using DataHawk.Models;

namespace DataHawk.Services;

/// <summary>What macros and module code can ask the app to do. MainWindow implements it; the self-test uses a quiet one.</summary>
public interface IAppHost
{
    /// <summary>Shows a message. <paramref name="buttons"/> uses VBA's numbers (0 OK, 1 OK/Cancel, 3 Yes/No/Cancel, 4 Yes/No;
    /// +16 critical, +32 question, +48 warning, +64 information). Returns VBA's result (1 OK, 2 Cancel, 6 Yes, 7 No).</summary>
    int MessageBox(string text, int buttons, string title);
    string? InputBox(string prompt, string title, string defaultValue);
    void DebugPrint(string text);
    /// <summary>Opens a table, query, form or report. <paramref name="view"/> is "Normal", "Design", "Preview" or "Print".</summary>
    void OpenObject(ObjectKind kind, string name, string view = "Normal", string where = "");
    void CloseObject(ObjectKind? kind, string? name);
    void Requery();
    void Beep();
    void Quit();
    /// <summary>Exports a table or query to a file (CSV, Excel, JSON, XML or HTML by extension).</summary>
    void Export(string source, string path);
    /// <summary>Shows a short note at the bottom of the window.</summary>
    void Status(string text);
}

/// <summary>A host for automated runs: messages are written to <see cref="Log"/>, questions get the default answer.</summary>
public sealed class QuietHost : IAppHost
{
    public List<string> Log { get; } = [];
    public Func<string, string?>? Answers { get; set; }

    public int MessageBox(string text, int buttons, string title)
    {
        Log.Add("MsgBox: " + text);
        return (buttons & 7) switch { 4 or 3 => 6, _ => 1 };
    }

    public string? InputBox(string prompt, string title, string defaultValue)
    {
        Log.Add("InputBox: " + prompt);
        return Answers?.Invoke(prompt) ?? defaultValue;
    }

    public void DebugPrint(string text) => Log.Add("Debug: " + text);
    public void OpenObject(ObjectKind kind, string name, string view = "Normal", string where = "") => Log.Add($"Open {kind} {name} {view} {where}".TrimEnd());
    public void CloseObject(ObjectKind? kind, string? name) => Log.Add($"Close {kind} {name}".TrimEnd());
    public void Requery() => Log.Add("Requery");
    public void Beep() => Log.Add("Beep");
    public void Quit() => Log.Add("Quit");
    public void Export(string source, string path) => Log.Add($"Export {source} {path}");
    public void Status(string text) => Log.Add("Status: " + text);
}
