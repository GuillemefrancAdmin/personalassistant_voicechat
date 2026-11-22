using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Uppercases text (the web UI used CSS <c>text-transform: uppercase</c>).</summary>
public sealed class UpperCase : IValueConverter
{
    public static readonly UpperCase Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value as string)?.ToUpper(CultureInfo.CurrentCulture) ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Visible when every bound boolean is true.</summary>
public sealed class AllTrueToVisibility : IMultiValueConverter
{
    public static readonly AllTrueToVisibility Instance = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.All(v => v is true) ? Visibility.Visible : Visibility.Collapsed;
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => [];
}

/// <summary>Collapsed when the bound boolean is true.</summary>
public sealed class FalseToVisibility : IValueConverter
{
    public static readonly FalseToVisibility Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Visible when the bound number is zero.</summary>
public sealed class ZeroToVisibility : IValueConverter
{
    public static readonly ZeroToVisibility Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n == 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The opposite of the bound boolean.</summary>
public sealed class InvertBool : IValueConverter
{
    public static readonly InvertBool Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Visible when the bound number is greater than zero.</summary>
public sealed class PositiveToVisibility : IValueConverter
{
    public static readonly PositiveToVisibility Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A width in pixels to and from a grid column width (the conversation list's divider).</summary>
public sealed class PixelGridLength : IValueConverter
{
    public static readonly PixelGridLength Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new GridLength(value is double d ? d : 260);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is GridLength { IsAbsolute: true } g ? g.Value : Binding.DoNothing;
}

/// <summary>True when any bound boolean is true.</summary>
public sealed class AnyTrue : IMultiValueConverter
{
    public static readonly AnyTrue Instance = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.Any(v => v is true);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => [];
}
