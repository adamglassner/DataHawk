namespace DataHawk.Services;

/// <summary>Shows a short message at the bottom of the window.</summary>
public static class Toaster
{
    public static List<string> Shown { get; } = [];

    public static void Show(string message)
    {
        Shown.Add(message);
        if (Shown.Count > 50) Shown.RemoveAt(0);
        MainWindow.Instance?.ShowToast(message);
    }
}
