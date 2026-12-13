using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RoNCT.App.Services;
using RoNCT.Core.Plan;
using RoNCT.Core.Selection;

namespace RoNCT.App.Pages;

/// <summary>Life-cycle of one mod inside the test queue.</summary>
public enum QueueStatus
{
    Queued,
    Running,
    Pass,
    Fail,
    Skipped,
}

/// <summary>
/// The product page: pick mods, analyse dependencies, run the one-click
/// test, and read per-mod verdicts.
///
/// <para>State lives here, not in the runner. A single run/analysis state
/// machine (<see cref="_runActive"/> plus <see cref="_runCts"/>) guards
/// every mutating action; analysis results carry the selection signature
/// they were computed from and self-invalidate when the selection changes.
/// Outcomes are keyed by mod file name (the identity the runner and reports
/// use), so two selected files sharing a name also share a row status — a
/// deliberate mirror of the game's mount collision.</para>
/// </summary>
public sealed partial class TestPage : Page, ILocalizablePage
{
    private static readonly string[] KnownModFolders =
    {
        @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"C:\Program Files\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"D:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"E:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"F:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
    };

    private MainWindow? _window;
    private IReadOnlyList<ModItem>? _analysisItems;
    private DeployPlan? _analysisPlan;
    private string? _analysisSignature;
    private CancellationTokenSource? _runCts;
    private bool _runActive;
    private HashSet<string>? _runningNames;
    private readonly Dictionary<string, GroupOutcome> _outcomesByMod =
        new(StringComparer.OrdinalIgnoreCase);
    private string? _lastReportDir;

    public TestPage()
    {
        InitializeComponent();
        ApplyLanguage();
        ReloadSelection();
    }

    public ObservableCollection<QueueRow> QueueRows { get; } = new();
    public ObservableCollection<TimelineRow> TimelineRows { get; } = new();
    public ObservableCollection<EdgeRow> EdgeRows { get; } = new();
    public ObservableCollection<UnresolvedRow> UnresolvedRows { get; } = new();
    public ObservableCollection<ErrorRow> ErrorRows { get; } = new();
    public ObservableCollection<GroupRow> GroupRows { get; } = new();

    public void AttachWindow(MainWindow window) =>
        _window = window;

    public void ApplyLanguage()
    {
        PageTitle.Text = Localizer.T("Nav.Test");
        PageBodyText.Text = Localizer.T("Page.Test.Body");
        BtnPickFolder.Content = Localizer.T("Source.PickFolder");
        BtnPickFiles.Content = Localizer.T("Source.PickFiles");
        BtnAutoDetect.Content = Localizer.T("Source.AutoDetect");
        BtnClear.Content = Localizer.T("Source.Clear");
        QueueTitle.Text = Localizer.T("Queue.Title");
        QueueEmptyText.Text = Localizer.T("Queue.Empty");
        DetailEmpty.Text = Localizer.T("Detail.Empty");
        TimelineTitle.Text = Localizer.T("Detail.Timeline");
        TimelineEmpty.Text = Localizer.T("Detail.NoTimeline");
        BtnRetest.Content = Localizer.T("Detail.Retest");
        BtnOpenReport.Content = Localizer.T("Detail.OpenReport");
        BtnTest.Content = Localizer.T("Action.Run");
        BtnAnalyze.Content = Localizer.T("Action.Analyze");
        BtnCancel.Content = Localizer.T("Action.Stop");
        AnalysisSectionText.Text = Localizer.T("Analysis.Section");
        BtnRunGroups.Content = Localizer.T("Analysis.RunGroups");
        BtnHideAnalysis.Content = Localizer.T("Analysis.Hide");
        EdgesPivotItem.Header = Localizer.T("Analysis.Edges");
        UnresolvedPivotItem.Header = Localizer.T("Analysis.Unresolved");
        ErrorsPivotItem.Header = Localizer.T("Analysis.Errors");
        GroupsPivotItem.Header = Localizer.T("Analysis.Groups");
        EdgeColFromHeader.Text = Localizer.T("Analysis.ColFrom");
        EdgeColToHeader.Text = Localizer.T("Analysis.ColTo");
        EdgeColAssetHeader.Text = Localizer.T("Analysis.ColAsset");
        EdgeColConfidenceHeader.Text = Localizer.T("Analysis.ColConfidence");
        UnresolvedColModHeader.Text = Localizer.T("Analysis.ColMod");
        UnresolvedColAssetHeader.Text = Localizer.T("Analysis.ColAsset");
        UnresolvedColRefHeader.Text = Localizer.T("Analysis.ColRef");
        ErrorColModHeader.Text = Localizer.T("Analysis.ColMod");
        ErrorColAssetHeader.Text = Localizer.T("Analysis.ColAsset");
        ErrorColErrorHeader.Text = Localizer.T("Analysis.ColError");
        GroupColIdHeader.Text = Localizer.T("Analysis.ColGroup");
        GroupColReasonHeader.Text = Localizer.T("Analysis.ColReason");
        GroupColFilesHeader.Text = Localizer.T("Analysis.ColFiles");
        GroupColEvidenceHeader.Text = Localizer.T("Analysis.ColEvidence");
        RefreshGroupRows();
        RefreshQueueRows(preserveSelection: true);
        UpdateSelectionStatus();
        ShowDetail(SelectedRow());
    }

    private async void BtnPickFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        var folder = await WindowsPicker.PickFolderAsync(
            _window, ResolvePickerStartDirectory());
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        AppSettings.Current.ModFolder = folder;
        AppSettings.Current.SelectedPakFiles.Clear();
        AppSettings.Save();
        AppLog.UserAction("pick_mod_folder: " + folder);
        ReloadSelection();
    }

    private async void BtnPickFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        var files = await WindowsPicker.PickPakFilesAsync(
            _window, ResolvePickerStartDirectory());
        if (files.Count == 0)
        {
            return;
        }

        AppSettings.Current.ModFolder = string.Empty;
        AppSettings.Current.SelectedPakFiles = files.ToList();
        AppSettings.Save();
        AppLog.UserAction($"pick_mod_files: {files.Count}");
        ReloadSelection();
    }

    private void BtnAutoDetect_Click(object sender, RoutedEventArgs e)
    {
        var gameRoot = AppSettings.Current.GameRoot;
        var paksRoot = !string.IsNullOrEmpty(gameRoot)
            ? Path.Combine(gameRoot, "ReadyOrNot", "Content", "Paks")
            : KnownModFolders.FirstOrDefault(Directory.Exists);

        if (string.IsNullOrEmpty(paksRoot) || !Directory.Exists(paksRoot))
        {
            LogText.Text = Localizer.T("Source.DetectFailed");
            return;
        }

        var mods = PakSource.FromGamePaksFolder(paksRoot);
        if (mods.Count == 0)
        {
            LogText.Text = Localizer.T("Source.DetectFailed");
            return;
        }

        AppSettings.Current.ModFolder = string.Empty;
        AppSettings.Current.SelectedPakFiles = mods.Select(mod => mod.FilePath).ToList();
        AppSettings.Save();
        AppLog.UserAction($"auto_detect_mods: {mods.Count}");
        ReloadSelection();
        LogText.Text = string.Format(Localizer.T("Source.DetectCount"), mods.Count);
    }

    private void RemoveRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            var currentPaths = SelectionItems().Select(item => item.FilePath).ToList();
            currentPaths.Remove(path);
            AppSettings.Current.ModFolder = string.Empty;
            AppSettings.Current.SelectedPakFiles = currentPaths;
            AppSettings.Save();
            ReloadSelection();
        }
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.ModFolder = string.Empty;
        AppSettings.Current.SelectedPakFiles.Clear();
        AppSettings.Save();
        AppLog.UserAction("clear_mod_selection");
        ReloadSelection();
        LogText.Text = string.Empty;
    }

    private async void BtnTest_Click(object sender, RoutedEventArgs e)
    {
        if (_runActive)
        {
            return;
        }
        var items = SelectionItems();
        if (items.Count == 0)
        {
            LogText.Text = Localizer.T("Analysis.None");
            return;
        }

        await RunTestAsync(items, prebuiltPlan: null);
    }

    private async void BtnRetest_Click(object sender, RoutedEventArgs e)
    {
        if (_runActive)
        {
            return;
        }
        var row = SelectedRow();
        if (row is null)
        {
            return;
        }
        var item = SelectionItems().FirstOrDefault(
            mod => string.Equals(mod.FilePath, row.FilePath, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return;
        }

        await RunTestAsync(new[] { item }, prebuiltPlan: null);
    }

    private async void BtnOpenReport_Click(object sender, RoutedEventArgs e)
    {
        var dir = _lastReportDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return;
        }

        await Windows.System.Launcher.LaunchFolderPathAsync(dir);
    }

    private async Task RunTestAsync(
        IReadOnlyList<ModItem> items,
        DeployPlan? prebuiltPlan)
    {
        if (_runActive)
        {
            return;
        }

        AppLog.UserAction(prebuiltPlan is null
            ? "v2_test_qt"
            : "v2_test_qt_from_analysis");
        _runActive = true;
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        var queue = _window?.DispatcherQueue;
        var testedNames = new HashSet<string>(
            items.Select(item => item.FileName), StringComparer.OrdinalIgnoreCase);
        _runningNames = testedNames;
        SetRunningUi(true);
        RefreshQueueRows(preserveSelection: true);
        try
        {
            var token = cts.Token;
            var result = await Task.Run(async () =>
                await TestRunner.RunAsync(
                    AppSettings.Current,
                    items,
                    line => queue?.TryEnqueue(() => LogText.Text = line),
                    token,
                    prebuiltPlan));

            if (token.IsCancellationRequested)
            {
                LogText.Text = Localizer.T("Action.Cancelled");
                return;
            }

            // Only the mods tested in this run replace their previous
            // outcome; results of earlier runs stay visible.
            foreach (var name in testedNames)
            {
                _outcomesByMod.Remove(name);
            }
            foreach (var outcome in result.Outcomes)
            {
                foreach (var mod in outcome.Mods)
                {
                    _outcomesByMod[mod] = outcome;
                }
            }
            _lastReportDir = result.CsvReport is null
                ? null
                : Path.GetDirectoryName(result.CsvReport);

            var total = result.Outcomes.Sum(outcome => outcome.Mods.Count);
            var ok = result.Outcomes
                .Where(o => o.Result.Verdict == TestVerdict.Ok)
                .Sum(o => o.Mods.Count);
            var fail = result.Outcomes
                .Where(o => o.Result.Verdict is TestVerdict.Fail or TestVerdict.Error)
                .Sum(o => o.Mods.Count);
            var skipped = result.Outcomes
                .Where(o => o.Result.Verdict == TestVerdict.Skipped)
                .Sum(o => o.Mods.Count);
            LogText.Text = string.Format(Localizer.T("Test.DoneSummary"),
                total, ok, fail, skipped);

            RefreshQueueRows(preserveSelection: false);
            var firstFail = QueueRows.FirstOrDefault(
                row => row.Status is QueueStatus.Fail or QueueStatus.Skipped)
                ?? QueueRows.FirstOrDefault();
            if (firstFail is not null)
            {
                QueueList.SelectedItem = firstFail;
            }
            ShowDetail(firstFail);
        }
        catch (OperationCanceledException)
        {
            LogText.Text = Localizer.T("Action.Cancelled");
        }
        catch (Exception exc)
        {
            LogText.Text = exc.Message;
        }
        finally
        {
            _runCts = null;
            _runActive = false;
            _runningNames = null;
            SetRunningUi(false);
            RefreshQueueRows(preserveSelection: true);
        }
    }

    private async void BtnAnalyze_Click(object sender, RoutedEventArgs e)
    {
        if (_runActive)
        {
            return;
        }
        var items = SelectionItems();
        if (items.Count == 0)
        {
            LogText.Text = Localizer.T("Analysis.None");
            return;
        }

        AppLog.UserAction("dependency_analysis_only");
        _runActive = true;
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        _runningNames = items
            .Select(item => item.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        SetRunningUi(true);
        RefreshQueueRows(preserveSelection: true);
        try
        {
            var token = cts.Token;
            var (graph, plan) = await Task.Run(async () =>
            {
                var scan = await DependencyScanner.ScanGraphAsync(
                    items,
                    AppSettings.Current.AssetLimit,
                    token);
                var names = items
                    .Select(item => item.FileName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var deployPlan = DeploymentPlanner.Build(
                    names, scan.ConflictPairs, scan.Edges);
                return (scan, deployPlan);
            });

            _analysisItems = items;
            _analysisPlan = plan;
            _analysisSignature = SelectionSignature(items);
            PopulateAnalysis(graph);
            LogText.Text = string.Format(
                Localizer.T("Analysis.RunSummary"),
                graph.Paks,
                graph.ParsedAssets,
                graph.Edges.Count,
                graph.Unresolved,
                graph.ConflictCount);
        }
        catch (OperationCanceledException)
        {
            LogText.Text = Localizer.T("Action.Cancelled");
        }
        catch (Exception exc)
        {
            LogText.Text = exc.Message;
        }
        finally
        {
            _runCts = null;
            _runActive = false;
            _runningNames = null;
            SetRunningUi(false);
            RefreshQueueRows(preserveSelection: true);
        }
    }

    private void PopulateAnalysis(DependencyScanGraph graph)
    {
        EdgeRows.Clear();
        foreach (var edge in graph.EdgeDetails)
        {
            EdgeRows.Add(new EdgeRow(edge.FromMod, edge.ToMod, edge.AssetPath, edge.Confidence));
        }

        UnresolvedRows.Clear();
        foreach (var item in graph.UnresolvedReferences)
        {
            UnresolvedRows.Add(new UnresolvedRow(item.Mod, item.Asset, item.Reference));
        }

        ErrorRows.Clear();
        foreach (var item in graph.ParseErrors)
        {
            ErrorRows.Add(new ErrorRow(item.Mod, item.Asset, item.Error));
        }

        RefreshGroupRows();

        AnalysisSummaryText.Text = string.Format(
            Localizer.T("Analysis.DetailSummary"),
            graph.Paks,
            graph.ParsedAssets,
            graph.EdgeDetails.Count,
            graph.UnresolvedReferences.Count,
            graph.ParseErrors.Count,
            graph.ConflictCount,
            GroupRows.Count);
        AnalysisPanel.Visibility = Visibility.Visible;
    }

    private void RefreshGroupRows()
    {
        GroupRows.Clear();
        if (_analysisPlan is null)
        {
            return;
        }

        foreach (var group in _analysisPlan.Groups)
        {
            GroupRows.Add(new GroupRow(
                group.GroupId,
                LocalizeGroupReason(group.Reason),
                string.Join(", ", group.Mods),
                string.Join("; ", group.Evidence)));
        }
    }

    private static string LocalizeGroupReason(string reason) =>
        Localizer.T(reason switch
        {
            "isolated" => "Analysis.Reason.Isolated",
            "conflict" => "Analysis.Reason.Conflict",
            "dependency" => "Analysis.Reason.Dependency",
            "strong_dependency" => "Analysis.Reason.StrongDependency",
            "user_group" => "Analysis.Reason.UserGroup",
            _ => "Analysis.Reason.Unknown",
        });

    private async void BtnRunGroups_Click(object sender, RoutedEventArgs e)
    {
        if (_runActive)
        {
            return;
        }
        if (_analysisItems is null || _analysisItems.Count == 0 || _analysisPlan is null)
        {
            return;
        }

        await RunTestAsync(_analysisItems, _analysisPlan);
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_runCts is null)
        {
            return;
        }

        AppLog.UserAction("cancel_test");
        _runCts.Cancel();
        BtnCancel.IsEnabled = false;
        LogText.Text = Localizer.T("Action.Cancelling");
    }

    private void BtnHideAnalysis_Click(object sender, RoutedEventArgs e)
    {
        AnalysisPanel.Visibility = Visibility.Collapsed;
    }

    private void QueueList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ShowDetail(SelectedRow());

    private QueueRow? SelectedRow() =>
        QueueList.SelectedItem as QueueRow;

    private void ShowDetail(QueueRow? row)
    {
        if (row is null)
        {
            DetailPanel.Visibility = Visibility.Collapsed;
            DetailEmpty.Visibility = Visibility.Visible;
            return;
        }

        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        DetailName.Text = row.FileName;

        TimelineRows.Clear();
        if (_outcomesByMod.TryGetValue(row.FileName, out var outcome))
        {
            DetailVerdict.Text = VerdictText(outcome.Result.Verdict)
                + (string.IsNullOrEmpty(outcome.Result.Reason)
                    ? string.Empty
                    : "  " + outcome.Result.Reason);
            foreach (var ev in outcome.Events)
            {
                TimelineRows.Add(new TimelineRow(FormatOffset(ev.OffsetSeconds), ev.Text));
            }
            TimelineEmpty.Visibility = TimelineRows.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            DetailVerdict.Text = row.StatusText;
            TimelineEmpty.Visibility = Visibility.Visible;
        }
    }

    private static string VerdictText(TestVerdict verdict) =>
        Localizer.T(verdict switch
        {
            TestVerdict.Ok => "Verdict.Ok",
            TestVerdict.Fail => "Verdict.Fail",
            TestVerdict.Error => "Verdict.Error",
            TestVerdict.Conflict => "Verdict.Conflict",
            _ => "Verdict.Skipped",
        });

    private static string FormatOffset(double seconds)
    {
        var whole = (int)Math.Round(seconds);
        return $"{whole / 60}:{whole % 60:00}";
    }

    private void SetRunningUi(bool running)
    {
        BtnTest.IsEnabled = !running;
        BtnAnalyze.IsEnabled = !running;
        BtnRunGroups.IsEnabled = !running && _analysisPlan is not null;
        BtnRetest.IsEnabled = !running;
        BtnCancel.Visibility = running
            ? Visibility.Visible
            : Visibility.Collapsed;
        BtnCancel.IsEnabled = true;
        Progress.Visibility = running
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ReloadSelection()
    {
        InvalidateAnalysisIfSelectionChanged();
        RefreshQueueRows(preserveSelection: false);
        UpdateSelectionStatus();
        ShowDetail(SelectedRow());
    }

    /// <summary>
    /// Analysis rows, the plan, and the run-groups action describe the
    /// selection at analysis time. Once the selection changes they are
    /// stale; keeping them would let a run test mods the user no longer
    /// sees in the queue.
    /// </summary>
    private void InvalidateAnalysisIfSelectionChanged()
    {
        if (_analysisPlan is null)
        {
            return;
        }
        if (string.Equals(
                SelectionSignature(SelectionItems()),
                _analysisSignature,
                StringComparison.Ordinal))
        {
            return;
        }
        _analysisItems = null;
        _analysisPlan = null;
        _analysisSignature = null;
        AnalysisPanel.Visibility = Visibility.Collapsed;
        RefreshGroupRows();
    }

    private static string SelectionSignature(IReadOnlyList<ModItem> items) =>
        string.Join("|", items
            .Select(item => item.FilePath)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));

    private void RefreshQueueRows(bool preserveSelection)
    {
        var selectedPath = SelectedRow()?.FilePath;
        QueueRows.Clear();
        foreach (var item in SelectionItems())
        {
            var status = QueueStatus.Queued;
            if (_runningNames is not null && _runningNames.Contains(item.FileName))
            {
                status = QueueStatus.Running;
            }
            else if (_outcomesByMod.TryGetValue(item.FileName, out var outcome))
            {
                status = StatusFor(outcome.Result.Verdict);
            }
            QueueRows.Add(new QueueRow(item.FilePath, item.FileName, FormatSize(item.SizeBytes), status));
        }

        QueueEmptyText.Visibility = QueueRows.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (preserveSelection && selectedPath is not null)
        {
            QueueList.SelectedItem = QueueRows.FirstOrDefault(
                row => string.Equals(row.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static QueueStatus StatusFor(TestVerdict verdict) =>
        verdict switch
        {
            TestVerdict.Ok => QueueStatus.Pass,
            TestVerdict.Fail or TestVerdict.Error or TestVerdict.Conflict => QueueStatus.Fail,
            TestVerdict.Skipped => QueueStatus.Skipped,
            _ => QueueStatus.Queued,
        };

    private IReadOnlyList<ModItem> SelectionItems()
    {
        var folder = AppSettings.Current.ModFolder;
        return !string.IsNullOrEmpty(folder)
            ? PakSource.FromFolder(folder)
            : PakSource.FromFiles(AppSettings.Current.SelectedPakFiles);
    }

    private void UpdateSelectionStatus()
    {
        SelectionStatusText.Text = QueueRows.Count == 0
            ? Localizer.T("Source.None")
            : string.Format(Localizer.T("Source.Count"), QueueRows.Count);
    }

    /// <summary>
    /// Opens the picker where the user is already working: the configured mod
    /// folder first, then the folder of an already selected .pak, then the
    /// detected Ready or Not mods directory. Falls back to the shell default
    /// only when none of those locations exist.
    /// </summary>
    private string? ResolvePickerStartDirectory() =>
        WindowsPicker.ResolveStartDirectory(
            AppSettings.Current.ModFolder,
            AppSettings.Current.SelectedPakFiles,
            AppSettings.Current.GameRoot,
            KnownModFolders);

    private static string FormatSize(long bytes)
    {
        const double mb = 1024 * 1024;
        return bytes >= mb
            ? $"{bytes / mb:0.0} MB"
            : $"{bytes / 1024:0} KB";
    }
}

/// <summary>One row of the queue list; Status/brush refresh via row rebuild in RefreshQueueRows.</summary>
public sealed class QueueRow
{
    public QueueRow(string filePath, string fileName, string fileSize, QueueStatus status)
    {
        FilePath = filePath;
        FileName = fileName;
        FileSize = fileSize;
        Status = status;
    }

    public string FilePath { get; }
    public string FileName { get; }
    public string FileSize { get; }

    public QueueStatus Status { get; set; }

    public string StatusText =>
        Localizer.T(Status switch
        {
            QueueStatus.Running => "Queue.Status.Running",
            QueueStatus.Pass => "Queue.Status.Pass",
            QueueStatus.Fail => "Queue.Status.Fail",
            QueueStatus.Skipped => "Queue.Status.Skipped",
            _ => "Queue.Status.Queued",
        });

    public Brush StatusBrush =>
        Application.Current.Resources[Status switch
        {
            QueueStatus.Pass => "SystemFillColorSuccessBrush",
            QueueStatus.Fail => "SystemFillColorCriticalBrush",
            QueueStatus.Running => "SystemFillColorAttentionBrush",
            _ => "SystemFillColorNeutralBrush",
        }] as Brush ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
}

/// <summary>One timestamped line of a session timeline.
/// </summary>
public sealed class TimelineRow
{
    public TimelineRow(string offset, string text)
    {
        Offset = offset;
        Text = text;
    }

    public string Offset { get; }
    public string Text { get; }
}

/// <summary>One cross-mod dependency edge row in the analysis table.
/// </summary>
public sealed class EdgeRow
{
    public EdgeRow(string source, string target, string asset, string confidence)
    {
        Source = source;
        Target = target;
        Asset = asset;
        Confidence = confidence;
    }

    public string Source { get; }
    public string Target { get; }
    public string Asset { get; }
    public string Confidence { get; }
}

/// <summary>A mod-referenced path nothing in the selection provides.
/// </summary>
public sealed class UnresolvedRow
{
    public UnresolvedRow(string mod, string asset, string reference)
    {
        Mod = mod;
        Asset = asset;
        Reference = reference;
    }

    public string Mod { get; }
    public string Asset { get; }
    public string Reference { get; }
}

/// <summary>An asset whose imports failed to parse, with the exception message.
/// </summary>
public sealed class ErrorRow
{
    public ErrorRow(string mod, string asset, string error)
    {
        Mod = mod;
        Asset = asset;
        Error = error;
    }

    public string Mod { get; }
    public string Asset { get; }
    public string Error { get; }
}

/// <summary>One planned test group with its reason and evidence.
/// </summary>
public sealed class GroupRow
{
    public GroupRow(string groupId, string reason, string mods, string evidence)
    {
        GroupId = groupId;
        Reason = reason;
        Mods = mods;
        Evidence = evidence;
    }

    public string GroupId { get; }
    public string Reason { get; }
    public string Mods { get; }
    public string Evidence { get; }
}
