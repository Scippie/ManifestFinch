using System;
using System.Collections.Generic;
using System.Linq;
using ManifestFinch.Core.Models;

namespace ManifestFinch.Desktop.ViewModels;

internal static class ProjectTechnology
{
    internal static string FromProjects(IEnumerable<ProjectInfo> projects) =>
        string.Join(" · ", projects.GroupBy(project => project.Ecosystem)
            .OrderBy(group => group.Key)
            .SelectMany(group => Describe(group.Key, group)));

    private static IEnumerable<string> Describe(Ecosystem ecosystem, IEnumerable<ProjectInfo> projects)
    {
        if (ecosystem == Ecosystem.Npm)
            return projects.Select(project => project.Packages.Any(package => package.PackageName == "vue") ? "Vue" : "npm")
                .Distinct(StringComparer.Ordinal)
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase);

        if (ecosystem == Ecosystem.DotNet)
        {
            var labels = projects.SelectMany(project => project.TargetFrameworks)
                .Select(DescribeTargetFramework)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (labels.Length > 0)
                return labels;
        }

        return [EcosystemLabel(ecosystem)];
    }

    private static string? DescribeTargetFramework(string framework)
    {
        var platformSeparator = framework.IndexOf('-');
        var target = platformSeparator < 0 ? framework : framework[..platformSeparator];
        if (target.StartsWith("net", StringComparison.OrdinalIgnoreCase) &&
            Version.TryParse(target.AsSpan(3), out var version) && version.Major >= 5 && version.Build < 0)
            return version.Minor == 0 ? $".NET {version.Major}" : $".NET {version.Major}.{version.Minor}";

        return null;
    }

    internal static string EcosystemLabel(Ecosystem ecosystem) => ecosystem switch
    {
        Ecosystem.DotNet => ".NET",
        Ecosystem.Npm => "npm",
        Ecosystem.Python => "Python",
        Ecosystem.Java => "Java",
        Ecosystem.Php => "PHP",
        Ecosystem.Go => "Go",
        Ecosystem.Rust => "Rust",
        Ecosystem.GitHubActions => "GitHub Actions",
        _ => ecosystem.ToString()
    };
}
