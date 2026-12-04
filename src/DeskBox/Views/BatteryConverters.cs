using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DeskBox.Services.Battery;

namespace DeskBox.Views;

public sealed class BatteryKindToGeometryConverter : IValueConverter
{
    public object Convert(
        object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is PeripheralDeviceKind kind
            ? kind switch
            {
                PeripheralDeviceKind.Mouse => "BatteryIconMouse",
                PeripheralDeviceKind.Keyboard => "BatteryIconKeyboard",
                PeripheralDeviceKind.Headset => "BatteryIconHeadset",
                PeripheralDeviceKind.Gamepad => "BatteryIconGamepad",
                _ => "BatteryIconUsb",
            }
            : "BatteryIconUsb";

        return Application.Current?.TryFindResource(key) as Geometry ?? Geometry.Empty;
    }

    public object ConvertBack(
        object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class BatteryLevelToGeometryConverter : IValueConverter
{
    public object Convert(
        object value, Type targetType, object parameter, CultureInfo culture)
    {
        var percent = value is int number ? number : 100;
        var key = percent <= 20
            ? "BatteryIconBatteryLow"
            : percent <= 60
                ? "BatteryIconBatteryMedium"
                : "BatteryIconBatteryFull";

        return Application.Current?.TryFindResource(key) as Geometry ?? Geometry.Empty;
    }

    public object ConvertBack(
        object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class BatteryPercentToWidthConverter : IValueConverter
{
    public object Convert(
        object value, Type targetType, object parameter, CultureInfo culture)
    {
        var percent = value is int number ? number : 0;
        var track = 80.0;
        if (parameter is not null)
        {
            var text = parameter.ToString();
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
            {
                track = p;
            }
        }

        return Math.Max(0, Math.Min(track, track * percent / 100.0));
    }

    public object ConvertBack(
        object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class BatteryUpdatedAgoConverter : IValueConverter
{
    public object Convert(
        object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DateTimeOffset updated)
        {
            return "—";
        }

        var elapsed = DateTimeOffset.Now - updated;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "刚刚";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"{Math.Max(1, (int)elapsed.TotalMinutes)} 分钟前";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return $"{Math.Max(1, (int)elapsed.TotalHours)} 小时前";
        }

        return updated.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public object ConvertBack(
        object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
