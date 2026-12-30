using System.Globalization;
using System.Windows;
using System.Windows.Data;
using DataHawk.Models;

namespace DataHawk.Views.Editors;

/// <summary>Shows a value the way its field's format says ("$12.50", "3/4/2026"). New records show "(New)" in AutoNumber fields.</summary>
public sealed class ShowConverter(FieldDef field, Func<object?, string?>? lookup = null) : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null or DBNull) return field.Type == FieldType.AutoNumber ? "(New)" : "";
        if (lookup != null) return lookup(value) ?? Values.Show(field, value);
        return Values.Show(field, value).Replace('\n', ' ').Replace("\r", "");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A value as editable text and back. Text that doesn't fit the field's type is refused (the cell turns red).</summary>
public sealed class EditConverter(FieldDef field, Type type) : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("d", culture) : d.ToString("g", culture),
        decimal m => m.ToString("0.####", culture),
        double x => field.Format == "Percent" ? (x * 100).ToString("0.####", culture) + "%" : x.ToString("0.##########", culture),
        bool b => b ? "Yes" : "No",
        _ => System.Convert.ToString(value, culture) ?? "",
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string text = value as string ?? "";
        if (text.Trim().Length == 0) return DBNull.Value;
        if (type == typeof(decimal)) text = text.Replace(culture.NumberFormat.CurrencySymbol, "").Trim();
        if (Values.TryParse(type, text, out var v)) return v ?? (object)DBNull.Value;
        return DependencyProperty.UnsetValue;
    }
}

/// <summary>DBNull for the lookup combo box (it doesn't like DBNull).</summary>
public sealed class NullConverter : IValueConverter
{
    public static readonly NullConverter Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is DBNull ? null : value;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value ?? DBNull.Value;
}

/// <summary>DBNull and booleans for check boxes.</summary>
public sealed class BoolConverter : IValueConverter
{
    public static readonly BoolConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true;
}
