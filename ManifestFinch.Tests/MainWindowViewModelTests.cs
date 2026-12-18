using ManifestFinch.Core;
using ManifestFinch.Core.Ecosystems;
using ManifestFinch.Core.Models;
using ManifestFinch.Desktop.Converters;
using ManifestFinch.Desktop.ViewModels;
using Xunit;

namespace ManifestFinch.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _rootPath = CreateTempDirectory();
    private readonly string _settingsPath;

    public MainWindowViewModelTests()
    {
        _settingsPath = Path.Combine(_rootPath, "settings", "settings.json");
    }

    [Fact]
    public async Task RemoveSelectedProject_KeepsSavedRootWhenGroupStillHasProjects()
    {
        var handler = new FakeHandler(
            new ProjectInfo
            {
                Name = "ProjectA",
                Path = Path.Combine(_rootPath, "ProjectA", "ProjectA.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages = { CreatePackage("Package.A") }
            },
            new ProjectInfo
            {
                Name = "ProjectB",
                Path = Path.Combine(_rootPath, "ProjectB", "ProjectB.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages = { CreatePackage("Package.B") }
            });

        var viewModel = CreateViewModel(handler);
        await viewModel.ScanFolderAsync(
            _rootPath,
            append: true,
            TestContext.Current.CancellationToken);

        viewModel.SelectedProject = viewModel.Projects.Single(p => p.Name == "ProjectA");
        await viewModel.RemoveSelectedProjectAsync();

        Assert.DoesNotContain(viewModel.Projects, p => p.Name == "ProjectA");
        Assert.Contains(viewModel.Projects, p => p.Name == "ProjectB");
        Assert.Single(viewModel.ProjectGroups);
        Assert.Equal(1, viewModel.RiskSummary.TotalProjects);
        Assert.Single(viewModel.UpdateRecommendations);
        Assert.Equal("Package.B", viewModel.UpdateRecommendations.Single().PackageName);

        var settingsJson = await File.ReadAllTextAsync(
            _settingsPath,
            TestContext.Current.CancellationToken);
        Assert.Contains(_rootPath.Replace("\\", "\\\\"), settingsJson);
    }

    [Fact]
    public async Task RemovalUsesCurrentTreeNodeAndRestoresExclusionsAfterRestart()
    {
        var handler = new FakeHandler(new ProjectInfo
        {
            Name = "Api", Path = Path.Combine(_rootPath, "Api.csproj"), Packages = { CreatePackage("Example.Api") }
        });
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        await vm.ScanFolderAsync(_rootPath, append: true, TestContext.Current.CancellationToken);
        vm.SelectedTreeItem = Assert.Single(vm.Projects);
        await vm.RemoveSelectedProjectAsync();
        vm = CreateViewModel(handler);
        await vm.RescanSavedRootsAsync(TestContext.Current.CancellationToken);
        Assert.Empty(vm.Projects);
        vm.SelectedTreeItem = Assert.Single(vm.ProjectGroups);
        Assert.True(vm.CanRestoreSubprojects);
        await vm.RestoreSubprojectsAsync();
        Assert.Single(vm.Projects);

        var second = Directory.CreateDirectory(Path.Combine(_rootPath, "second")).FullName;
        await vm.ScanFolderAsync(second, append: true, TestContext.Current.CancellationToken);
        vm.SelectedTreeItem = vm.ProjectGroups[0].Projects[0];
        vm.SelectedTreeItem = vm.ProjectGroups.Single(g => g.RootPath == second);
        Assert.Null(vm.SelectedProject);
        Assert.Equal("Remove repository from watchlist", vm.RemoveLabel);
        await vm.RemoveSelectedProjectAsync();
        Assert.Equal(_rootPath, Assert.Single(vm.ProjectGroups).RootPath);
        Assert.Single(vm.Projects);
    }

    [Fact]
    public void MigrateLegacySettings_CopiesOnceAndPreservesLegacyFile()
    {
        var legacy = Path.Combine(_rootPath, "old-settings.json");
        File.WriteAllText(legacy, """{"DarkMode":false,"RecentRoots":["workspace"]}""");

        MainWindowViewModel.MigrateLegacySettings(_settingsPath, legacy);
        Assert.Equal(File.ReadAllText(legacy), File.ReadAllText(_settingsPath));

        File.WriteAllText(_settingsPath, """{"DarkMode":true}""");
        MainWindowViewModel.MigrateLegacySettings(_settingsPath, legacy);
        Assert.Equal("""{"DarkMode":true}""", File.ReadAllText(_settingsPath));
        Assert.Contains("workspace", File.ReadAllText(legacy));
    }

    [Fact]
    public async Task ReorderRoots_PersistsAcrossRestartAndOpeningAnExistingRoot()
    {
        var ct = TestContext.Current.CancellationToken;
        var second = Directory.CreateDirectory(Path.Combine(_rootPath, "second")).FullName;
        var handler = new FakeHandler(new ProjectInfo { Name = "Api", Path = Path.Combine(_rootPath, "Api.csproj") });
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        vm.SortProjectsByVulnerability = false;
        await vm.ScanFolderAsync(_rootPath, append: true, ct);
        await vm.ScanFolderAsync(second, append: true, ct);

        Assert.True(vm.ReorderProject(vm.ProjectGroups[1], vm.ProjectGroups[0], after: false));
        Assert.Equal(new[] { second, _rootPath }, vm.ProjectGroups.Select(group => group.RootPath));

        vm = CreateViewModel(handler);
        Assert.False(vm.SortProjectsByVulnerability);
        await vm.RescanSavedRootsAsync(ct);
        Assert.Equal(new[] { second, _rootPath }, vm.ProjectGroups.Select(group => group.RootPath));
        await vm.ScanFolderAsync(second, append: true, ct);
        Assert.Equal(new[] { second, _rootPath }, vm.ProjectGroups.Select(group => group.RootPath));
    }

    [Fact]
    public async Task ReorderSubprojects_PersistsAfterRescanAndKeepsSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new FakeHandler(
            new ProjectInfo { Name = "Api", Path = Path.Combine(_rootPath, "Api.csproj"), Packages = { CreatePackage("Example.Api") } },
            new ProjectInfo { Name = "Worker", Path = Path.Combine(_rootPath, "Worker.csproj"), Packages = { CreatePackage("Example.Worker") } });
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        vm.SortProjectsByVulnerability = false;
        await vm.ScanFolderAsync(_rootPath, append: true, ct);
        var group = Assert.Single(vm.ProjectGroups);
        var api = group.Projects[0];
        vm.SelectedTreeItem = api;

        Assert.False(vm.ReorderProject(api, group, after: true));
        Assert.True(vm.MoveSelectedProject(1));
        Assert.Same(api, vm.SelectedTreeItem);
        Assert.Equal(new[] { "Worker", "Api" }, group.Projects.Select(project => project.Name));

        await vm.RescanSavedRootsInBackgroundAsync(manual: true, ct);
        Assert.Equal(new[] { "Worker", "Api" }, vm.Projects.Select(project => project.Name));

        vm = CreateViewModel(handler);
        await vm.RescanSavedRootsAsync(ct);
        Assert.Equal(new[] { "Worker", "Api" }, vm.Projects.Select(project => project.Name));
    }

    [Fact]
    public async Task EmptySubprojectsCannotBeSelectedButScanErrorsRemainInspectable()
    {
        var empty = new ProjectInfo { Name = "Empty", Path = Path.Combine(_rootPath, "Empty.csproj") };
        var unreadable = new ProjectInfo
        {
            Name = "Unreadable", Path = Path.Combine(_rootPath, "Unreadable.csproj"), ScanIssue = "Invalid project XML."
        };
        var vm = CreateViewModel(new FakeHandler(empty, unreadable));
        vm.OfflineMode = true;
        await vm.ScanFolderAsync(_rootPath, append: true, TestContext.Current.CancellationToken);

        Assert.False(empty.HasInspectionDetails);
        Assert.Same(unreadable, vm.SelectedTreeItem);
        vm.SelectedTreeItem = empty;
        Assert.Same(unreadable, vm.SelectedTreeItem);
        Assert.Equal(unreadable.ScanIssue, vm.ScanCoverageMessage);
    }

    [Fact]
    public async Task SubprojectSortingKeepsEmptyRowsLastAndRepositoriesStartCollapsed()
    {
        var ct = TestContext.Current.CancellationToken;
        var low = CreatePackage("Example.Low");
        low.VulnerabilitySeverity = VulnerabilitySeverity.Low;
        low.VulnerabilityCount = 1;
        var high = CreatePackage("Example.High");
        high.VulnerabilitySeverity = VulnerabilitySeverity.High;
        high.VulnerabilityCount = 1;
        var handler = new FakeHandler(
            new ProjectInfo { Name = "Empty", Path = Path.Combine(_rootPath, "Empty.csproj") },
            new ProjectInfo { Name = "Low", Path = Path.Combine(_rootPath, "Low.csproj"), Packages = { low } },
            new ProjectInfo { Name = "High", Path = Path.Combine(_rootPath, "High.csproj"), Packages = { high } });
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        await vm.ScanFolderAsync(_rootPath, append: true, ct);
        var root = Assert.Single(vm.ProjectGroups);
        Assert.Equal(new[] { "High", "Low", "Empty" }, root.Projects.Select(project => project.Name));

        vm.SortProjectsByVulnerability = false;
        Assert.Equal(new[] { "Low", "High", "Empty" }, root.Projects.Select(project => project.Name));
        vm.SortProjectsByVulnerability = true;

        vm = CreateViewModel(handler);
        await vm.RescanSavedRootsAsync(ct);
        root = Assert.Single(vm.ProjectGroups);
        Assert.False(root.IsExpanded);
        Assert.Same(root, vm.SelectedTreeItem);
        Assert.Equal(new[] { "High", "Low", "Empty" }, root.Projects.Select(project => project.Name));

        root.IsExpanded = true;
        low.VulnerabilitySeverity = VulnerabilitySeverity.Critical;
        await vm.RescanSavedRootsInBackgroundAsync(manual: true, ct);
        root = Assert.Single(vm.ProjectGroups);
        Assert.True(root.IsExpanded);
        Assert.Equal(new[] { "Low", "High", "Empty" }, root.Projects.Select(project => project.Name));
    }

    [Fact]
    public async Task RiskSortingPrioritizesSeverityAndReordersAfterRescan()
    {
        var ct = TestContext.Current.CancellationToken;
        var second = Directory.CreateDirectory(Path.Combine(_rootPath, "second")).FullName;
        var high = CreatePackage("Example.One");
        high.VulnerabilitySeverity = VulnerabilitySeverity.High;
        high.VulnerabilityCount = 1;
        var critical = CreatePackage("Example.Two");
        critical.VulnerabilitySeverity = VulnerabilitySeverity.Critical;
        critical.VulnerabilityCount = 1;
        var handler = new FakeHandler(root =>
        [
            new ProjectInfo
            {
                Name = "Api", Path = Path.Combine(root, "Api.csproj"), Packages = { root == second ? critical : high }
            },
            new ProjectInfo { Name = "Empty", Path = Path.Combine(root, "Empty.csproj") }
        ]);
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        await vm.ScanFolderAsync(_rootPath, append: true, ct);
        await vm.ScanFolderAsync(second, append: true, ct);
        Assert.Equal(new[] { second, _rootPath }, vm.ProjectGroups.Select(group => group.RootPath));
        Assert.Equal(VulnerabilitySeverity.Critical, vm.ProjectGroups[0].Risk.HighestSeverity);
        Assert.Equal(ProjectStatus.Vulnerable, vm.ProjectGroups[0].Risk.Status);

        vm.SortProjectsByVulnerability = false;
        Assert.Equal(new[] { _rootPath, second }, vm.ProjectGroups.Select(group => group.RootPath));
        vm.SortProjectsByVulnerability = true;
        Assert.Equal(second, vm.ProjectGroups[0].RootPath);
        vm.SelectedTreeItem = vm.ProjectGroups[0];

        critical.VulnerabilitySeverity = VulnerabilitySeverity.Low;
        await vm.RescanSavedRootsInBackgroundAsync(manual: true, ct);
        Assert.Equal(new[] { _rootPath, second }, vm.ProjectGroups.Select(group => group.RootPath));
        Assert.Equal(VulnerabilitySeverity.High, vm.ProjectGroups[0].Risk.HighestSeverity);
        Assert.Same(vm.ProjectGroups[1], vm.SelectedTreeItem);
    }

    [Fact]
    public async Task RepositorySearchMatchesNamesAndTechnologiesWithoutChangingSavedOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var api = Directory.CreateDirectory(Path.Combine(_rootPath, "api-project")).FullName;
        var portal = Directory.CreateDirectory(Path.Combine(_rootPath, "portal-project")).FullName;
        var handler = new FakeHandler(root => root == api
            ? [new ProjectInfo { Name = "Api", Path = Path.Combine(root, "Api.csproj"), TargetFrameworks = ["net10.0"] }]
            : [new ProjectInfo
            {
                Name = "Frontend", Path = Path.Combine(root, "package.json"), Ecosystem = Ecosystem.Npm,
                Packages = { new PackageRef { Ecosystem = Ecosystem.Npm, PackageName = "vue" } }
            }]);
        var vm = CreateViewModel(handler);
        vm.OfflineMode = true;
        await vm.ScanFolderAsync(api, append: true, ct);
        await vm.ScanFolderAsync(portal, append: true, ct);
        var savedOrder = vm.ProjectGroups.ToArray();
        vm.SelectedTreeItem = Assert.Single(savedOrder, group => group.RootPath == portal);

        vm.RepositorySearch = " .net 10 ";
        Assert.Equal(api, Assert.Single(vm.VisibleProjectGroups).RootPath);
        Assert.Null(vm.SelectedTreeItem);
        vm.RepositorySearch = "VUE";
        Assert.Equal(portal, Assert.Single(vm.VisibleProjectGroups).RootPath);
        vm.RepositorySearch = "api";
        Assert.Equal(api, Assert.Single(vm.VisibleProjectGroups).RootPath);
        vm.RepositorySearch = "project";
        Assert.Equal(savedOrder, vm.VisibleProjectGroups.ToArray());
        vm.RepositorySearch = "missing";
        Assert.Empty(vm.VisibleProjectGroups);
        Assert.True(vm.HasNoRepositoryMatches);
        vm.RepositorySearch = string.Empty;
        Assert.Equal(savedOrder, vm.VisibleProjectGroups.ToArray());
        Assert.Equal(savedOrder, vm.ProjectGroups.ToArray());
        Assert.False(vm.HasNoRepositoryMatches);
    }

    [Fact]
    public void RepositoryTechnologyListsEveryDetectedTypeOnce()
    {
        var label = ProjectTechnology.FromProjects(
        [
            new ProjectInfo { Ecosystem = Ecosystem.Rust },
            new ProjectInfo { Ecosystem = Ecosystem.DotNet, TargetFrameworks = ["net10.0-windows"] },
            new ProjectInfo { Ecosystem = Ecosystem.Npm },
            new ProjectInfo { Ecosystem = Ecosystem.DotNet, TargetFrameworks = ["net10.0"] }
        ]);

        Assert.Equal(".NET 10 · npm · Rust", label);
    }

    [Fact]
    public void RiskSummary_CountsProjectsPackagesAndSeverityByPriority()
    {
        var projects = new[]
        {
            new ProjectInfo
            {
                Name = "CleanProject",
                Path = Path.Combine(_rootPath, "CleanProject", "CleanProject.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages =
                {
                    new PackageRef
                    {
                        Ecosystem = Ecosystem.DotNet,
                        PackageName = "Package.Clean",
                        DeclaredVersion = "1.0.0",
                        UpdateType = VersionUpdateType.None,
                        VulnerabilitySeverity = VulnerabilitySeverity.None
                    }
                }
            },
            new ProjectInfo
            {
                Name = "OutdatedProject",
                Path = Path.Combine(_rootPath, "OutdatedProject", "OutdatedProject.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages =
                {
                    new PackageRef
                    {
                        Ecosystem = Ecosystem.DotNet,
                        PackageName = "Package.Outdated",
                        DeclaredVersion = "1.0.0",
                        LatestVersion = "2.0.0",
                        UpdateType = VersionUpdateType.Major,
                        VulnerabilitySeverity = VulnerabilitySeverity.None
                    }
                }
            },
            new ProjectInfo
            {
                Name = "VulnerableProject",
                Path = Path.Combine(_rootPath, "VulnerableProject", "VulnerableProject.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages =
                {
                    new PackageRef
                    {
                        Ecosystem = Ecosystem.DotNet,
                        PackageName = "Package.Vulnerable",
                        DeclaredVersion = "1.0.0",
                        UpdateType = VersionUpdateType.None,
                        VulnerabilitySeverity = VulnerabilitySeverity.Critical,
                        VulnerabilityCount = 1
                    }
                }
            },
            new ProjectInfo
            {
                Name = "UnknownProject",
                Path = Path.Combine(_rootPath, "UnknownProject", "UnknownProject.csproj"),
                Ecosystem = Ecosystem.DotNet,
                Packages =
                {
                    new PackageRef
                    {
                        Ecosystem = Ecosystem.DotNet,
                        PackageName = "Package.Unknown",
                        DeclaredVersion = "1.0.0",
                        UpdateType = VersionUpdateType.Unknown,
                        VulnerabilitySeverity = VulnerabilitySeverity.NotChecked
                    }
                }
            }
        };

        var summary = WorkspaceRiskSummary.FromProjects(projects);

        Assert.Equal(4, summary.TotalProjects);
        Assert.Equal(1, summary.CleanProjects);
        Assert.Equal(1, summary.OutdatedProjects);
        Assert.Equal(1, summary.VulnerableProjects);
        Assert.Equal(1, summary.UnknownProjects);
        Assert.Equal(4, summary.TotalPackages);
        Assert.Equal(1, summary.OutdatedPackages);
        Assert.Equal(1, summary.VulnerablePackages);
        Assert.Equal(1, summary.CriticalSeverityPackages);
        Assert.Equal(0, summary.HighSeverityPackages);
    }

    [Fact]
    public void UpdateRecommendations_OrderActionableItemsByPriority()
    {
        var project = new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "package.json"),
            Ecosystem = Ecosystem.Npm,
            Packages =
            {
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "major-only",
                    DeclaredVersion = "1.0.0",
                    LatestVersion = "2.0.0",
                    UpdateType = VersionUpdateType.Major,
                    VulnerabilitySeverity = VulnerabilitySeverity.None
                },
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "critical-vuln",
                    DeclaredVersion = "1.0.0",
                    LatestVersion = "1.0.1",
                    UpdateType = VersionUpdateType.Patch,
                    VulnerabilitySeverity = VulnerabilitySeverity.Critical,
                    VulnerabilityCount = 1
                },
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "medium-vuln",
                    DeclaredVersion = "1.0.0",
                    UpdateType = VersionUpdateType.None,
                    VulnerabilitySeverity = VulnerabilitySeverity.Medium,
                    VulnerabilityCount = 1
                },
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "unknown-check",
                    DeclaredVersion = "1.0.0",
                    UpdateType = VersionUpdateType.Unknown,
                    VulnerabilitySeverity = VulnerabilitySeverity.NotChecked
                }
            }
        };

        var recommendations = UpdateRecommendation.FromProjects(new[] { project });

        Assert.Equal(
            new[] { "critical-vuln", "medium-vuln", "major-only", "unknown-check" },
            recommendations.Select(recommendation => recommendation.PackageName));
        Assert.Equal("Urgent", recommendations[0].PriorityLabel);
        Assert.Contains("update is available", recommendations[0].Reason);
        Assert.Equal("Review", recommendations[recommendations.Count - 1].PriorityLabel);
    }

    [Fact]
    public void UpdateRecommendations_LimitToTopFive()
    {
        var project = new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "package.json"),
            Ecosystem = Ecosystem.Npm
        };

        for (var i = 0; i < 8; i++)
        {
            project.Packages.Add(new PackageRef
            {
                Ecosystem = Ecosystem.Npm,
                PackageName = $"package-{i}",
                DeclaredVersion = "1.0.0",
                LatestVersion = "1.0.1",
                UpdateType = VersionUpdateType.Patch,
                VulnerabilitySeverity = VulnerabilitySeverity.None
            });
        }

        var recommendations = UpdateRecommendation.FromProjects(new[] { project });

        Assert.Equal(5, recommendations.Count);
    }

    [Fact]
    public async Task SuppressSelectedPackageUpdate_PersistsRuleAndRemovesAdvisorItem()
    {
        var handler = new FakeHandler(new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "ProjectA.csproj"),
            Ecosystem = Ecosystem.DotNet,
            Packages =
            {
                new PackageRef
                {
                    Ecosystem = Ecosystem.DotNet,
                    PackageName = "Package.A",
                    DeclaredVersion = "1.0.0",
                    LatestVersion = "2.0.0",
                    UpdateType = VersionUpdateType.Major,
                    VulnerabilitySeverity = VulnerabilitySeverity.None
                }
            }
        });
        var viewModel = CreateViewModel(handler);
        viewModel.OfflineMode = true;
        await viewModel.ScanFolderAsync(
            _rootPath,
            append: true,
            TestContext.Current.CancellationToken);
        viewModel.SelectedPackage = viewModel.SelectedProject!.Packages.Single();

        Assert.Single(viewModel.UpdateRecommendations);

        viewModel.SuppressSelectedPackageUpdate();

        Assert.Empty(viewModel.UpdateRecommendations);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.True(viewModel.SelectedPackageDetail.IsUpdateSuppressed);
        Assert.Equal("Update accepted", viewModel.SelectedPackageDetail.SuppressionStatus);

        var settingsJson = await File.ReadAllTextAsync(
            _settingsPath,
            TestContext.Current.CancellationToken);
        Assert.Contains("\"PackageName\": \"Package.A\"", settingsJson);
        Assert.Contains("\"Reason\": \"Accepted package update\"", settingsJson);

        viewModel.ClearSelectedPackageUpdateSuppression();

        Assert.Single(viewModel.UpdateRecommendations);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.False(viewModel.SelectedPackageDetail.IsUpdateSuppressed);
    }

    [Fact]
    public async Task SuppressSelectedPackageAdvisories_PersistsRulesAndRemovesAdvisorItem()
    {
        var handler = new FakeHandler(new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "package.json"),
            Ecosystem = Ecosystem.Npm,
            Packages =
            {
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "vite",
                    DeclaredVersion = "5.0.0",
                    UpdateType = VersionUpdateType.None,
                    VulnerabilitySeverity = VulnerabilitySeverity.High,
                    VulnerabilityCount = 1,
                    VulnerabilityIds = "GHSA-test"
                }
            }
        });
        var viewModel = CreateViewModel(handler);
        viewModel.OfflineMode = true;
        await viewModel.ScanFolderAsync(
            _rootPath,
            append: true,
            TestContext.Current.CancellationToken);
        viewModel.SelectedPackage = viewModel.SelectedProject!.Packages.Single();

        Assert.Single(viewModel.UpdateRecommendations);

        viewModel.SuppressSelectedPackageAdvisories();

        Assert.Empty(viewModel.UpdateRecommendations);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.True(viewModel.SelectedPackageDetail.HasSuppressedAdvisories);
        Assert.Equal("Accepted", viewModel.SelectedPackageDetail.Advisories.Single().Status);

        var settingsJson = await File.ReadAllTextAsync(
            _settingsPath,
            TestContext.Current.CancellationToken);
        Assert.Contains("\"PackageName\": \"vite\"", settingsJson);
        Assert.Contains("\"AdvisoryId\": \"GHSA-test\"", settingsJson);

        viewModel.ClearSelectedPackageAdvisorySuppressions();

        Assert.Single(viewModel.UpdateRecommendations);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.False(viewModel.SelectedPackageDetail.HasSuppressedAdvisories);
    }

    [Fact]
    public async Task OfflineMode_SkipsLatestVersionEnrichment()
    {
        var handler = new FakeHandler(new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "ProjectA.csproj"),
            Ecosystem = Ecosystem.DotNet,
            Packages = { CreatePackage("Package.A") }
        });

        var viewModel = CreateViewModel(handler);
        viewModel.OfflineMode = true;

        await viewModel.ScanFolderAsync(
            _rootPath,
            append: true,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, handler.ScanCalls);
        Assert.Equal(0, handler.EnrichCalls);
        Assert.Null(Assert.Single(viewModel.Projects).Packages.Single().LatestVersion);
    }

    [Fact]
    public async Task RegistrySourceSettings_ArePersisted()
    {
        var viewModel = CreateViewModel(new FakeHandler());

        viewModel.NuGetSourceUrl = "https://nuget.example.test/v3/index.json";
        viewModel.NpmRegistryBaseUrl = "https://npm.example.test/";
        viewModel.GoProxyBaseUrl = "https://go.example.test/";
        viewModel.PythonPackageIndexBaseUrl = "https://python.example.test/pypi/";
        viewModel.PackagistMetadataBaseUrl = "https://packagist.example.test/p2/";
        viewModel.MavenSearchBaseUrl = "https://maven.example.test/solrsearch/select";
        viewModel.CratesApiBaseUrl = "https://crates.example.test/api/v1/";
        viewModel.GitHubApiBaseUrl = "https://github.example.test/api/v3/";

        var settingsJson = await File.ReadAllTextAsync(
            _settingsPath,
            TestContext.Current.CancellationToken);

        Assert.Contains(
            "\"NuGetSourceUrl\": \"https://nuget.example.test/v3/index.json\"",
            settingsJson);
        Assert.Contains(
            "\"NpmRegistryBaseUrl\": \"https://npm.example.test/\"",
            settingsJson);
        Assert.Contains(
            "\"GoProxyBaseUrl\": \"https://go.example.test/\"",
            settingsJson);
        Assert.Contains(
            "\"PythonPackageIndexBaseUrl\": \"https://python.example.test/pypi/\"",
            settingsJson);
        Assert.Contains(
            "\"PackagistMetadataBaseUrl\": \"https://packagist.example.test/p2/\"",
            settingsJson);
        Assert.Contains(
            "\"MavenSearchBaseUrl\": \"https://maven.example.test/solrsearch/select\"",
            settingsJson);
        Assert.Contains(
            "\"CratesApiBaseUrl\": \"https://crates.example.test/api/v1/\"",
            settingsJson);
        Assert.Contains(
            "\"GitHubApiBaseUrl\": \"https://github.example.test/api/v3/\"",
            settingsJson);
    }

    [Fact]
    public async Task NotificationSetting_IsPersisted()
    {
        var viewModel = CreateViewModel(new FakeHandler());

        viewModel.EnableNotifications = false;

        var settingsJson = await File.ReadAllTextAsync(
            _settingsPath,
            TestContext.Current.CancellationToken);

        Assert.Contains("\"EnableNotifications\": false", settingsJson);
        Assert.DoesNotContain("EnableNativeNotifications", settingsJson);
    }

    [Fact]
    public void SelectedPackage_ExposesVulnerabilityAdvisoryIds()
    {
        var viewModel = CreateViewModel(new FakeHandler());

        viewModel.SelectedPackage = new PackageRef
        {
            Ecosystem = Ecosystem.Npm,
            PackageName = "lodash",
            DeclaredVersion = "4.17.20",
            VulnerabilityIds = "GHSA-35jh-r3h4-6jhm, CVE-2021-23337"
        };

        Assert.True(viewModel.HasSelectedVulnerabilityAdvisories);
        Assert.Equal(
            "GHSA-35jh-r3h4-6jhm, CVE-2021-23337",
            viewModel.SelectedVulnerabilityAdvisories);
        Assert.True(viewModel.HasSelectedPackageDetail);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.Equal(2, viewModel.SelectedPackageDetail.Advisories.Count);
        Assert.Equal("GHSA-35jh-r3h4-6jhm", viewModel.SelectedPackageDetail.Advisories[0].Id);
    }

    [Fact]
    public void SelectedPackage_ExposesRichVulnerabilityAdvisoryDetails()
    {
        var viewModel = CreateViewModel(new FakeHandler());
        viewModel.SelectedProject = new ProjectInfo { Name = "portal", Packages = { CreatePackage("vite") } };

        viewModel.SelectedPackage = new PackageRef
        {
            Ecosystem = Ecosystem.Npm,
            PackageName = "vite",
            DeclaredVersion = "5.0.0",
            InstalledVersion = "5.0.1",
            VulnerabilityAdvisories =
            {
                new VulnerabilityAdvisory
                {
                    Id = "GHSA-test",
                    Severity = VulnerabilitySeverity.Medium,
                    AffectedPackageName = "transitive-package",
                    AffectedVersion = "1.2.3",
                    Relationship = "vite > transitive-package",
                    Summary = "Example advisory.",
                    FixedVersion = "1.2.4",
                    Url = "https://osv.dev/vulnerability/GHSA-test"
                }
            }
        };

        Assert.True(viewModel.HasSelectedVulnerabilityAdvisories);
        Assert.Contains("Affected: transitive-package@1.2.3", viewModel.SelectedVulnerabilityAdvisories);
        Assert.Contains("Via: vite > transitive-package", viewModel.SelectedVulnerabilityAdvisories);
        Assert.Contains("Link: https://osv.dev/vulnerability/GHSA-test", viewModel.SelectedVulnerabilityAdvisories);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        var advisory = Assert.Single(viewModel.SelectedPackageDetail.Advisories);
        Assert.Equal("GHSA-test", advisory.Id);
        Assert.Equal("Medium", advisory.Severity);
        Assert.Equal("transitive-package", advisory.AffectedPackage);
        Assert.Equal("1.2.3", advisory.AffectedVersion);
        Assert.Equal("vite > transitive-package", advisory.Relationship);
        Assert.Equal("https://osv.dev/vulnerability/GHSA-test", advisory.Url);
        Assert.True(advisory.CanOpenUrl);
        var summary = viewModel.SelectedPackageDetail.AdvisorySummary;
        Assert.Contains("Project: portal", summary);
        Assert.Contains("Package: vite", summary);
        Assert.Contains("Installed version: 5.0.1", summary);
        Assert.Contains("GHSA-test [Medium]", summary);
        Assert.Contains("Fixed version: 1.2.4", summary);
        Assert.Contains(advisory.Url, summary);
    }

    [Fact]
    public void SelectedPackageDetail_ExposesCorePackageDetailsWithoutAdvisories()
    {
        var viewModel = CreateViewModel(new FakeHandler());

        viewModel.SelectedPackage = new PackageRef
        {
            Ecosystem = Ecosystem.DotNet,
            PackageName = "Newtonsoft.Json",
            DeclaredVersion = "13.0.1",
            InstalledVersion = "13.0.1",
            LatestVersion = "13.0.3",
            UpdateType = VersionUpdateType.Patch,
            VulnerabilitySeverity = VulnerabilitySeverity.None,
            RelatedSecurityPackages =
            {
                new RelatedSecurityPackage
                {
                    Ecosystem = Ecosystem.DotNet,
                    PackageName = "Transitive.Package",
                    Version = "1.2.3",
                    Relationship = "Newtonsoft.Json > Transitive.Package"
                }
            }
        };

        Assert.True(viewModel.HasSelectedPackageDetail);
        Assert.NotNull(viewModel.SelectedPackageDetail);
        Assert.Equal("Newtonsoft.Json", viewModel.SelectedPackageDetail.PackageName);
        Assert.Equal(Ecosystem.DotNet, viewModel.SelectedPackageDetail.Ecosystem);
        Assert.Equal("13.0.1", viewModel.SelectedPackageDetail.DeclaredVersion);
        Assert.Equal("13.0.1", viewModel.SelectedPackageDetail.InstalledVersion);
        Assert.Equal("13.0.3", viewModel.SelectedPackageDetail.LatestVersion);
        Assert.Equal(VersionUpdateType.Patch, viewModel.SelectedPackageDetail.UpdateType);
        Assert.Equal("None", viewModel.SelectedPackageDetail.VulnerabilityStatus);
        Assert.Equal(1, viewModel.SelectedPackageDetail.RelatedSecurityPackageCount);
        Assert.False(viewModel.SelectedPackageDetail.HasAdvisories);
    }

    [Fact]
    public void SelectedPackageDetail_ClearsWhenSelectionClears()
    {
        var viewModel = CreateViewModel(new FakeHandler());

        viewModel.SelectedPackage = new PackageRef
        {
            Ecosystem = Ecosystem.Npm,
            PackageName = "vite",
            DeclaredVersion = "5.0.0"
        };

        Assert.True(viewModel.HasSelectedPackageDetail);

        viewModel.SelectedPackage = null;

        Assert.False(viewModel.HasSelectedPackageDetail);
        Assert.Null(viewModel.SelectedPackageDetail);
    }

    [Fact]
    public void ProjectStatusBrush_PrioritizesVulnerableProjectsOverUpToDateState()
    {
        var converter = new ProjectStatusToBrushConverter();
        var project = new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "package.json"),
            Ecosystem = Ecosystem.Npm,
            Packages =
            {
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "vite",
                    DeclaredVersion = "5.0.0",
                    LatestVersion = "5.0.0",
                    UpdateType = VersionUpdateType.None,
                    VulnerabilitySeverity = VulnerabilitySeverity.Medium,
                    VulnerabilityCount = 1
                }
            }
        };

        var brush = converter.Convert(
            project,
            typeof(object),
            parameter: null,
            culture: System.Globalization.CultureInfo.InvariantCulture);

        Assert.Same(converter.VulnerableBrush, brush);
    }

    [Fact]
    public void ProjectStatusBrush_ShowsUnknownWhenChecksAreUnresolved()
    {
        var converter = new ProjectStatusToBrushConverter();
        var project = new ProjectInfo
        {
            Name = "ProjectA",
            Path = Path.Combine(_rootPath, "ProjectA", "package.json"),
            Ecosystem = Ecosystem.Npm,
            Packages =
            {
                new PackageRef
                {
                    Ecosystem = Ecosystem.Npm,
                    PackageName = "vite",
                    DeclaredVersion = "5.0.0",
                    UpdateType = VersionUpdateType.Unknown,
                    VulnerabilitySeverity = VulnerabilitySeverity.NotChecked
                }
            }
        };

        var brush = converter.Convert(
            project,
            typeof(object),
            parameter: null,
            culture: System.Globalization.CultureInfo.InvariantCulture);

        Assert.Same(converter.UnknownBrush, brush);
    }

    [Fact]
    public void VulnerabilitySeverityIcon_UsesCompactSeverityMarkers()
    {
        var converter = new VulnerabilitySeverityToIconConverter();

        Assert.Equal(
            "OK",
            converter.Convert(
                VulnerabilitySeverity.None,
                typeof(string),
                parameter: null,
                culture: System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(
            "!!!",
            converter.Convert(
                VulnerabilitySeverity.Critical,
                typeof(string),
                parameter: null,
                culture: System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
            Directory.Delete(_rootPath, recursive: true);
    }

    private MainWindowViewModel CreateViewModel(FakeHandler handler)
    {
        return new MainWindowViewModel(
            _settingsPath,
            new InspectionService(new[] { handler }),
            setAutostart: _ => { });
    }

    private static PackageRef CreatePackage(string name)
    {
        return new PackageRef
        {
            Ecosystem = Ecosystem.DotNet,
            PackageName = name,
            DeclaredVersion = "1.0.0"
        };
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "ManifestFinch.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FakeHandler : IEcosystemHandler
    {
        private readonly Func<string, IReadOnlyList<ProjectInfo>> _scan;

        public FakeHandler(params ProjectInfo[] projects) : this(_ => projects)
        {
        }

        public FakeHandler(Func<string, IReadOnlyList<ProjectInfo>> scan)
        {
            _scan = scan;
        }

        public Ecosystem Ecosystem => Ecosystem.DotNet;
        public int ScanCalls { get; private set; }
        public int EnrichCalls { get; private set; }

        public bool CanHandleDirectory(string rootPath) => true;

        public Task<IReadOnlyList<ProjectInfo>> ScanProjectsAsync(
            string rootPath,
            CancellationToken ct = default)
        {
            ScanCalls++;
            return Task.FromResult(_scan(rootPath));
        }

        public Task EnrichWithLatestVersionsAsync(
            IReadOnlyList<ProjectInfo> projects,
            CancellationToken ct = default)
        {
            EnrichCalls++;
            foreach (var project in projects)
            {
                foreach (var package in project.Packages)
                    package.LatestVersion = "2.0.0";
            }

            return Task.CompletedTask;
        }
    }
}
