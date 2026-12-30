using System.IO;
using System.Text.Json;

namespace DataHawk.Services;

public static class AppTheme
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";
}

/// <summary>Per-user preferences saved to %AppData%\DataHawk\settings.json.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = AppTheme.System;

    // Window position and size, restored on the next start.
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    // Datasheets
    public double DatasheetFontSize { get; set; } = 13;
    public bool Gridlines { get; set; } = true;
    public bool AlternateRows { get; set; } = true;
    public double NavPaneWidth { get; set; } = 260;
    /// <summary>The database that was open when DataHawk closed (reopened next time).</summary>
    public string LastDatabase { get; set; } = "";

    // Files
    /// <summary>Where new databases are saved (empty = Documents\DataHawk).</summary>
    public string DefaultFolder { get; set; } = "";
    public bool ReopenLastDatabase { get; set; } = true;
    public bool CompactOnClose { get; set; }
    /// <summary>Several people (or computers) use the same database file: SQLite's write-ahead log and waiting for locks.</summary>
    public bool SharedDatabases { get; set; }

    // Confirm
    public bool ConfirmDeletes { get; set; } = true;
    public bool ConfirmActionQueries { get; set; } = true;

    // Macros and code
    /// <summary>"Ask", "Always" or "Never": whether AutoExec macros run when a database opens.</summary>
    public string RunAutoExec { get; set; } = "Ask";
    /// <summary>Folders whose databases are trusted (AutoExec runs without asking).</summary>
    public List<string> TrustedFolders { get; set; } = [];

    /// <summary>Databases opened recently, newest first.</summary>
    public List<RecentFile> RecentFiles { get; set; } = [];

    public RecentFile? FindRecent(string? path) => path == null ? null : RecentFiles.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));

    public void Remember(string path)
    {
        var r = FindRecent(path) ?? new RecentFile { Path = path };
        RecentFiles.Remove(r);
        r.Opened = DateTime.Now;
        RecentFiles.Insert(0, r);
        while (RecentFiles.Count > 25) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        Save();
    }

    public string NewDatabaseFolder
    {
        get
        {
            if (DefaultFolder.Length > 0 && Directory.Exists(DefaultFolder)) return DefaultFolder;
            string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DataHawk");
            try { Directory.CreateDirectory(docs); } catch { }
            return docs;
        }
    }

    public bool IsTrusted(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return false; }
        return TrustedFolders.Any(f =>
        {
            try { return full.StartsWith(Path.GetFullPath(f).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        });
    }

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DataHawk");
    private static string FilePath => Path.Combine(Root, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // Corrupt or unreadable settings fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return; // automated runs never touch real settings
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Settings are a convenience; never crash over them.
        }
    }
}

public sealed class RecentFile
{
    public string Path { get; set; } = "";
    public DateTime Opened { get; set; }
    public bool Pinned { get; set; }
    public bool Exists => File.Exists(Path);
    public string Title => System.IO.Path.GetFileNameWithoutExtension(Path);
}
