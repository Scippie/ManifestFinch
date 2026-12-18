using System.Collections.ObjectModel;
using ManifestFinch.Core.Models;
using System;
using System.ComponentModel;
using System.Linq;

namespace ManifestFinch.Desktop.ViewModels;

public sealed class ProjectGroup : INotifyPropertyChanged
{
    private bool _isExpanded;

    public string Name { get; }
    public string RootPath { get; }
    public DateTimeOffset ScannedAtUtc { get; internal set; }
    public string[] DiscoveryIssues { get; internal set; } = [];
    internal string[] DetectedProjectOrder { get; set; } = [];

    public ObservableCollection<ProjectInfo> Projects { get; } = new();
    public ProjectRisk Risk { get; private set; } = new(ProjectStatus.Unknown, VulnerabilitySeverity.None, 0);
    public string TechnologyLabel { get; private set; } = string.Empty;
    public bool HasTechnologyLabel => TechnologyLabel.Length > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
                return;

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ProjectGroup(string name, string rootPath)
    {
        Name = name;
        RootPath = rootPath;
    }

    internal void RefreshRisk()
    {
        var risk = ProjectRisk.FromPackages(Projects.SelectMany(project => project.Packages),
            DiscoveryIssues.Length > 0 || Projects.Any(project => project.HasScanIssue));
        if (risk != Risk)
        {
            Risk = risk;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Risk)));
        }
    }

    internal void RefreshTechnology()
    {
        var technology = ProjectTechnology.FromProjects(Projects);
        if (technology != TechnologyLabel)
        {
            TechnologyLabel = technology;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TechnologyLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTechnologyLabel)));
        }
    }
}

