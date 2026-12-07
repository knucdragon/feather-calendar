using System.Globalization;
using System.Windows.Data;

namespace FeatherCalendar.App.Ui;

/// <summary>높이의 절반을 모서리 둥글기로 (알약 모양 단추). XAML 모양 사전에서 쓰려고 public</summary>
public sealed class HalfHeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double h && h > 0 && !double.IsInfinity(h) ? new CornerRadius(h / 2) : new CornerRadius(12);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
