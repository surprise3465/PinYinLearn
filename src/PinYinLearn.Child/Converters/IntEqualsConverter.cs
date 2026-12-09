using System.Globalization;

namespace PinYinLearn.Child.Converters;

public sealed class IntEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int number && int.TryParse(parameter?.ToString(), out var expected))
        {
            return number == expected;
        }

        return false;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class BoolToColorConverter : IValueConverter
{
    public Color SelectedColor { get; set; } = Color.FromArgb("#0F766E");
    public Color NormalColor { get; set; } = Color.FromArgb("#FFFEFA");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? SelectedColor : NormalColor;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
