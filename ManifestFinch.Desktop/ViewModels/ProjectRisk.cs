using System.Collections.Generic;
using ManifestFinch.Core.Models;

namespace ManifestFinch.Desktop.ViewModels;

public enum ProjectStatus
{
    Clean,
    Unknown,
    Updates,
    Vulnerable
}

public readonly record struct ProjectRisk(ProjectStatus Status, VulnerabilitySeverity HighestSeverity, int VulnerablePackages)
{
    internal int SeverityRank => Rank(HighestSeverity);

    public string StatusText => Status switch
    {
        ProjectStatus.Vulnerable when HighestSeverity == VulnerabilitySeverity.Unknown =>
            $"Vulnerable · {VulnerablePackages} affected · Severity unknown",
        ProjectStatus.Vulnerable => $"{HighestSeverity} · {VulnerablePackages} affected",
        ProjectStatus.Updates => "Updates available",
        ProjectStatus.Clean => "Clean",
        _ => "Checks incomplete or no dependencies"
    };

    internal static ProjectRisk FromPackages(IEnumerable<PackageRef> packages, bool hasScanIssue)
    {
        var highest = VulnerabilitySeverity.None;
        var vulnerable = 0;
        var hasPackages = false;
        var hasUpdates = false;
        var hasUnknown = hasScanIssue;

        foreach (var package in packages)
        {
            hasPackages = true;
            if (WorkspaceRiskSummary.IsVulnerablePackage(package))
            {
                vulnerable++;
                if (Rank(package.VulnerabilitySeverity) > Rank(highest))
                    highest = package.VulnerabilitySeverity;
            }

            hasUpdates |= WorkspaceRiskSummary.IsOutdatedPackage(package);
            hasUnknown |= WorkspaceRiskSummary.IsUnknownPackage(package);
        }

        var status = vulnerable > 0 ? ProjectStatus.Vulnerable
            : hasUpdates ? ProjectStatus.Updates
            : hasUnknown || !hasPackages ? ProjectStatus.Unknown
            : ProjectStatus.Clean;

        return new ProjectRisk(status, highest, vulnerable);
    }

    private static int Rank(VulnerabilitySeverity severity) => severity switch
    {
        VulnerabilitySeverity.Critical => 5,
        VulnerabilitySeverity.High => 4,
        VulnerabilitySeverity.Medium => 3,
        VulnerabilitySeverity.Low => 2,
        VulnerabilitySeverity.Unknown => 1,
        _ => 0
    };
}
