using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using ManifestFinch.Core.Models;
using ManifestFinch.Desktop.ViewModels;

namespace ManifestFinch.Desktop.Converters;

public sealed class ProjectStatusToBrushConverter : IValueConverter
{
    // You can tweak these for dark mode
    public IBrush OkBrush { get; set; } = new SolidColorBrush(Color.Parse("#22C55E"));   // green
    public IBrush OutdatedBrush { get; set; } = new SolidColorBrush(Color.Parse("#F97316")); // orange
    public IBrush VulnerableBrush { get; set; } = new SolidColorBrush(Color.Parse("#EF4444")); // red
    public IBrush UnknownBrush { get; set; } = new SolidColorBrush(Color.Parse("#9CA3AF"));  // gray

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value switch
        {
            ProjectRisk risk => risk.Status,
            ProjectInfo project => ProjectRisk.FromPackages(project.Packages, project.HasScanIssue).Status,
            _ => ProjectStatus.Unknown
        };
        return status switch
        {
            ProjectStatus.Clean => OkBrush,
            ProjectStatus.Updates => OutdatedBrush,
            ProjectStatus.Vulnerable => VulnerableBrush,
            _ => UnknownBrush
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ProjectNodeIsInspectableConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not ProjectInfo { HasInspectionDetails: false };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

