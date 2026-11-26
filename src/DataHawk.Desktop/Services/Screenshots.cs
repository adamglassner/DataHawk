using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DataHawk.Models;
using DataHawk.Views;

namespace DataHawk.Services;

/// <summary>
/// <c>DataHawk.exe --screenshots &lt;folder&gt;</c>: captures every page in light and dark mode as PNGs, then exits.
/// Used by CI to publish screenshots.
/// </summary>
public static class Screenshots
{
    public static string? OutputFolder { get; set; }
    public static bool IsRunning => OutputFolder != null;

    private const double Width = 1440, Height = 920, Scale = 1.25;
    private static int _failures;

    public static async Task<int> RunAsync(MainWindow window)
    {
        Directory.CreateDirectory(OutputFolder!);
        window.WindowState = WindowState.Normal;
        window.Left = 0; window.Top = 0;
        window.Width = Width; window.Height = Height;
        await SelfTest.Idle();

        int n = 1;
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            string m = mode.ToLowerInvariant();
            foreach (var module in ModuleCatalog.All)
            {
                window.GoTo(module.Key, force: true);
                await Capture(window, $"{n++:00}-{module.Key}-{m}");
            }

            var books = SampleDatabases.Bookshop;
            window.OpenTable(books.Table("Orders")!);
            if (window.CurrentPage is WorkspaceView w)
            {
                w.OpenTable(books.Table("Books")!);
                w.SortBy(5, false);
                w.SelectRecord(3);
                w.SetInfoPanel(true);
            }
            await Capture(window, $"{n++:00}-tables-books-sorted-details-{m}");

            if (window.CurrentPage is WorkspaceView w2)
            {
                w2.OpenTable(books.Table("Customers")!);
                w2.SetInfoPanel(false);
                w2.SetView(TableView.Design);
                w2.SelectField(3);
            }
            await Capture(window, $"{n++:00}-tables-customers-design-{m}");

            window.OpenTable(SampleDatabases.Fleet.Table("Service Records")!);
            if (window.CurrentPage is WorkspaceView w3) w3.SetSearch("inspection");
            await Capture(window, $"{n++:00}-tables-fleet-search-{m}");

            window.OpenRelationships(books);
            if (window.CurrentPage is RelationshipsView r) r.Select(books.Relationships[1]);
            await Capture(window, $"{n++:00}-relationships-bookshop-{m}");

            window.OpenRelationships(SampleDatabases.Volunteers);
            await Capture(window, $"{n++:00}-relationships-volunteers-{m}");
        }
        return _failures;
    }

    private static async Task Capture(Window window, string name)
    {
        try
        {
            await SelfTest.Idle();
            await Task.Delay(150);
            await SelfTest.Idle();
            var root = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * Scale), (int)(root.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(OutputFolder!, name + ".png"));
            png.Save(file);
        }
        catch (Exception ex)
        {
            _failures++;
            File.WriteAllText(Path.Combine(OutputFolder!, name + ".error.txt"), ex.ToString());
        }
    }
}
