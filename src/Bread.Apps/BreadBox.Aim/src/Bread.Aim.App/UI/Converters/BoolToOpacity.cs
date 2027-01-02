using System.Globalization;
using System.Windows.Data;
using System.Windows;
using System.Windows.Media;
using Bread.Aim.Types;
using Bread.Aim.Config;

namespace Bread.Aim.UI.Converters;

public class BoolToOpacity : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b)
        {
            return b ? 1 : 0.35;
        }
        return 1;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}