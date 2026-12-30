using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DataHawk.Models;
using DataHawk.Views;

namespace DataHawk.Services;

/// <summary>
/// <c>DataHawk.exe --screenshots &lt;folder&gt;</c>: builds the sample bookshop and captures every page and kind of object in light and dark mode as PNGs, then exits.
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

        string folder = Path.Combine(Path.GetTempPath(), "DataHawkShots-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        Views.HawkDialog.AutoAnswer = _ => null;
        string path = Path.Combine(folder, "Maple Street Books.dhdb");
        Templates.Create(Templates.Find("Orders")!, path).Dispose();

        int n = 1;
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            string m = mode.ToLowerInvariant();
            if (window.Db == null) { window.GoTo("home", force: true); await Capture(window, $"{n++:00}-welcome-{m}"); }
            if (window.Db == null) window.OpenDatabase(path);
            foreach (var module in ModuleCatalog.Sidebar.Append(ModuleCatalog.Settings))
            {
                window.CloseAllTabs(ask: false);
                window.GoTo(module.Key, force: true);
                await Capture(window, $"{n++:00}-{module.Key}-{m}");
            }
            async Task Shot(string name, Action open)
            {
                try { window.CloseAllTabs(ask: false); open(); } catch (Exception ex) { _failures++; File.WriteAllText(Path.Combine(OutputFolder!, name + ".error.txt"), ex.ToString()); return; }
                await Capture(window, $"{n++:00}-{name}-{m}");
            }
            await Shot("table-books-datasheet", () => { window.OpenObject(ObjectKind.Table, "Books"); if (window.ActiveTab is Views.Editors.TableEditor t) { t.SortBy("Price", System.ComponentModel.ListSortDirection.Descending); t.SetTotals(true); } });
            await Shot("table-orders-design", () => { window.OpenObject(ObjectKind.Table, "Orders", "Design"); if (window.ActiveTab is Views.Editors.TableEditor t) t.Select(3); });
            await Shot("query-top-customers-design", () => window.OpenObject(ObjectKind.Query, "Top Customers", "Design"));
            await Shot("query-orders-by-month-sql", () => window.OpenObject(ObjectKind.Query, "Orders by Month", "SQL"));
            await Shot("query-crosstab", () => window.OpenObject(ObjectKind.Query, "Copies Sold by Genre"));
            await Shot("form-customer-details", () => window.OpenObject(ObjectKind.Form, "Customer Details"));
            await Shot("form-customer-details-layout", () => window.OpenObject(ObjectKind.Form, "Customer Details", "Layout"));
            await Shot("form-book-catalog-split", () => window.OpenObject(ObjectKind.Form, "Book Catalog"));
            await Shot("report-monthly-sales", () => window.OpenObject(ObjectKind.Report, "Monthly Sales"));
            await Shot("report-inventory-design", () => window.OpenObject(ObjectKind.Report, "Inventory List", "Design"));
            await Shot("macro-update-stock", () => window.OpenObject(ObjectKind.Macro, "Update Stock"));
            await Shot("module-pricing-rules", () => window.OpenObject(ObjectKind.Module, "PricingRules"));
        }
        window.CloseAllTabs(ask: false);
        window.CloseDatabase();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); } catch { }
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
