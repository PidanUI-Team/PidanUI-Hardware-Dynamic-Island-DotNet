using System.Globalization;
using System.Windows.Data;

namespace DynamicIsland.Views.Converters;

/// <summary>把 bool 取反，用于「检查中禁用按钮」这类反向绑定；非 bool 值原样返回。</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool flag ? !flag : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool flag ? !flag : value;
}
