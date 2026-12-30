using System.IO;
using Microsoft.Win32;

namespace DataHawk.Services;

/// <summary>Open and save file pickers that start in the right folder. The self-test can answer them.</summary>
public static class FileActions
{
    /// <summary>When set (self-test), pickers return this instead of showing a window.</summary>
    public static Func<string, string?>? AutoPath { get; set; }

    private static string StartFolder()
    {
        string f = App.Settings.DefaultFolder;
        return f.Length > 0 && Directory.Exists(f) ? f : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    public static string? PickFile(string filter, string title = "Open")
    {
        if (AutoPath != null) return AutoPath(title);
        var d = new OpenFileDialog { Filter = filter, Title = title, InitialDirectory = StartFolder() };
        return d.ShowDialog(App.Current.MainWindow) == true ? d.FileName : null;
    }

    public static string[] PickFiles(string filter, bool multiple = true, string title = "Open")
    {
        if (AutoPath != null) return AutoPath(title) is { } p ? [p] : [];
        var d = new OpenFileDialog { Filter = filter, Title = title, Multiselect = multiple, InitialDirectory = StartFolder() };
        return d.ShowDialog(App.Current.MainWindow) == true ? d.FileNames : [];
    }

    public static string? PickSavePath(string fileName, string filter, string title = "Save")
    {
        if (AutoPath != null) return AutoPath(title);
        var d = new SaveFileDialog { Filter = filter, Title = title, FileName = fileName, InitialDirectory = StartFolder(), AddExtension = true, OverwritePrompt = true };
        return d.ShowDialog(App.Current.MainWindow) == true ? d.FileName : null;
    }

    public static string? PickFolder(string title = "Choose a folder")
    {
        if (AutoPath != null) return AutoPath(title);
        var d = new OpenFolderDialog { Title = title, InitialDirectory = StartFolder() };
        return d.ShowDialog(App.Current.MainWindow) == true ? d.FolderName : null;
    }

    public static void Reveal(string path)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    public static void Open(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    public static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim().Length == 0 ? "Untitled" : name.Trim();
    }
}
