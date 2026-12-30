using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views.Editors;

/// <summary>Formats query results that have no field definitions (dates without midnight times, money, numbers).</summary>
public sealed class ResultConverter : IValueConverter
{
    public static readonly ResultConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("d", culture) : d.ToString("g", culture),
        decimal m => m.ToString("C", culture),
        double x => Math.Abs(x - Math.Round(x)) < 1e-9 && Math.Abs(x) < 1e15 ? x.ToString("#,##0", culture) : x.ToString("#,##0.####", culture),
        bool b => b ? "Yes" : "No",
        byte[] bytes => $"({bytes.Length:#,##0} bytes)",
        _ => (System.Convert.ToString(value, culture) ?? "").Replace('\n', ' ').Replace("\r", ""),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A read-only grid for query results, lookups and previews.</summary>
public static class ResultGrid
{
    public static DataGrid Make(DataTable data, DhDatabase? db = null, double fontSize = 0)
    {
        var view = data.DefaultView;
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserSortColumns = true,
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            SelectionMode = DataGridSelectionMode.Extended,
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader,
            ItemsSource = view,
            FontSize = fontSize > 0 ? fontSize : App.Settings.DatasheetFontSize,
            GridLinesVisibility = App.Settings.Gridlines ? DataGridGridLinesVisibility.All : DataGridGridLinesVisibility.None,
        };
        foreach (DataColumn c in data.Columns)
        {
            if (c.ColumnName == TableData.RowId) continue;
            var show = new FrameworkElementFactory(typeof(TextBlock));
            show.SetBinding(TextBlock.TextProperty, new Binding { Path = TableEditor.PathFor(view, c.ColumnName), Converter = ResultConverter.Instance, Mode = BindingMode.OneWay });
            show.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            bool number = c.DataType == typeof(long) || c.DataType == typeof(double) || c.DataType == typeof(decimal) || c.DataType == typeof(int);
            if (number) show.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            int longest = data.Rows.Cast<DataRow>().Take(200).Select(r => (ResultConverter.Instance.Convert(r[c], typeof(string), null, CultureInfo.CurrentCulture) as string ?? "").Length).DefaultIfEmpty(0).Max();
            double width = Math.Clamp(Math.Max(c.ColumnName.Length, longest) * 7.6 + 28, 70, 360);
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = c.ColumnName,
                CellTemplate = new DataTemplate { VisualTree = show },
                SortMemberPath = c.ColumnName,
                Width = new DataGridLength(width),
            });
        }
        return grid;
    }

    /// <summary>A grid with a count line, or a friendly empty message.</summary>
    public static FrameworkElement WithStatus(DataTable data, string? empty = null)
    {
        var dock = new DockPanel();
        var bar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 7, 14, 7) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        bar.Child = Ui.Text($"{data.Rows.Count:#,##0} record{(data.Rows.Count == 1 ? "" : "s")}", muted: true, size: 12.5);
        DockPanel.SetDock(bar, Dock.Bottom);
        dock.Children.Add(bar);
        if (data.Rows.Count == 0 && empty != null)
            dock.Children.Add(Ui.Text(empty, muted: true).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }));
        else dock.Children.Add(Make(data));
        return dock;
    }
}
