using System;
using System.Globalization;
using Avalonia.Data.Converters;
using ManifestFinch.Core.Models;
using ManifestFinch.Desktop.ViewModels;

namespace ManifestFinch.Desktop.Converters;

public sealed class EcosystemToLabelConverter : IValueConverter
{
    public static readonly EcosystemToLabelConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is Ecosystem ecosystem ? ProjectTechnology.EcosystemLabel(ecosystem) : string.Empty;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
