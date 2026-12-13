using System.Diagnostics;
using RoNCT.Analysis;
using RoNCT.Core.Configuration;
using RoNCT.Core.Deployment;
using RoNCT.Core.Plan;
using RoNCT.Core.Reporting;
using RoNCT.Core.Selection;

namespace RoNCT.App.Services;

/// <summary>One observable moment inside a session, for the per-mod timeline UI.</summary>
/// <param name="OffsetSeconds">Seconds since the game launch of that session.</param>
/// <param name="Text">Pre-formatted line shown to the user.</param>
public sealed record SessionEvent(double OffsetSeconds, string Text);

/// <summary>Verdict plus timeline for one deployed test group.</summary>
public sealed class GroupOutcome
{
    public GroupOutcome(
        string label,
        IReadOnlyList<string> mods,
        SessionResult result,
        IReadOnlyList<SessionEvent>? events = null)
    {
        Label = label;
        Mods = mods;
        Result = result;
        Events = events ?? Array.Empty<SessionEvent>();
    }

    public string Label { get; }
    public IReadOnlyList<string> Mods { get; }
    public SessionResult Result { get; }
    public IReadOnlyList<SessionEvent> Events { get; }
}

/// <summary>Everything one complete run produced: outcomes per group, report paths, and the folders touched.</summary>
public sealed class TestRunResult
{
    public TestRunResult(
        IReadOnlyList<GroupOutcome> outcomes,
        string? jsonReport,
        string? csvReport,
        IReadOnlyList<DeployGroup>? groups = null,
        string? backupDir = null,
        string? quarantineDir = null)
    {
        Outcomes = outcomes;
        JsonReport = jsonReport;
        CsvReport = csvReport;
        Groups = groups ?? Array.Empty<DeployGroup>();
        BackupDir = backupDir;
        QuarantineDir = quarantineDir;
    }

    public IReadOnlyList<GroupOutcome> Outcomes { get; }
    public string? JsonReport { get; }
    public string? CsvReport { get; }
    public IReadOnlyList<DeployGroup> Groups { get; }
    public string? BackupDir { get; }
    public string? QuarantineDir { get; }
}

/// <summary>
/// Orchestrates one complete compatibility run.
///
/// <para>Order of operations, and why it matters:
/// resolve paths → close a running game → back up the mod folder →
/// (optionally) calibrate startup timing → build or reuse the group plan →
/// execute groups → apply disposition to proven-bad installed mods →
/// restore parked files → verify folder state → write reports.
/// The mod folder is only ever mutated between backup and restore; the
/// finally-block makes an abandoned run converge to the pre-run state and
/// warns loudly when it cannot.</para>
///
/// <para>Cancellation is cooperative: checks sit between groups and inside
/// the game session, so a stopped run may have finished a group but never
/// leaves a half-deployed one.</para>
///
/// <para>When a multi-mod group fails, the runner retests each member alone
/// to attribute the failure; the group result is then replaced by the
/// per-mod results in the outcome list. A shared dependency that is fine
/// on its own still shows Pass there — read the plan for who was tested
/// with whom.</para>
/// </summary>
public static class TestRunner
{
    /// <summary>
    /// Set while a test run mutates the game Mod folder. Backup and
    /// quarantine pages block their write actions so a manual snapshot or
    /// restore cannot overwrite the pre-test baseline mid-run.
    /// </summary>
    public static volatile bool IsBusy;

    private static readonly string KnownExe =
        @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Binaries\Win64\ReadyOrNotSteam-Win64-Shipping.exe";

    private static readonly string KnownRoot =
        @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not";

    /// <summary>
    /// Entry point. Throws when the game executable is unknown (nothing is
    /// mutated before path resolution succeeds). Sets <see cref="IsBusy"/>
    /// for the whole run.
    /// </summary>
    /// <param name="prebuiltPlan">
    /// Plan carried over from an analyse-only pass so the user tests exactly
    /// what they reviewed; null re-plans (and may re-analyse) from scratch.
    /// </param>
    public static async Task<TestRunResult> RunAsync(
        AppConfig config,
        IReadOnlyList<ModItem> mods,
        Action<string> emit,
        CancellationToken cancellationToken,
        DeployPlan? prebuiltPlan = null)
    {
        var exePath = ResolveExePath(config);
        var gameRoot = ResolveGameRoot(config);
        var gameModDir = ResolveGameModDir(config, gameRoot);

        AppLog.Log($"TestRunner: starting with {mods.Count} mod(s); autoCalibrate={config.AutoCalibrate}");
        IsBusy = true;
        try
        {
            return await RunCoreAsync(
                config, mods, emit, cancellationToken, prebuiltPlan, exePath, gameModDir);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static async Task<TestRunResult> RunCoreAsync(
        AppConfig config,
        IReadOnlyList<ModItem> mods,
        Action<string> emit,
        CancellationToken cancellationToken,
        DeployPlan? prebuiltPlan,
        string exePath,
        string gameModDir)
    {
        var logDir = Path.Combine(AppSettings.DataDirectory, "logs");
        var reportDir = string.IsNullOrEmpty(config.ReportDir)
            ? Path.Combine(AppSettings.DataDirectory, "reports")
            : config.ReportDir;
        var crashesDir = ResolveCrashesDir(config);
        var sessionBase = Path.Combine(
            AppSettings.DataDirectory,
            "sessions",
            $"run_{DateTime.Now:yyyyMMdd-HHmmss}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(sessionBase);
        var quarantineDir = string.IsNullOrEmpty(config.QuarantineDir)
            ? Path.Combine(AppSettings.DataDirectory, "quarantine")
            : config.QuarantineDir;

        Directory.CreateDirectory(logDir);

        if (config.CloseRunning)
        {
            var running = GameProcessService.FindGameProcessIds(exePath);
            if (running.Count > 0)
            {
                emit("Closing the running game before testing...");
                GameProcessService.GracefulClose(running, timeoutSeconds: 20);
            }
        }

        var before = BackupService.SnapshotModDir(gameModDir);
        string? backupDir = null;
        if (config.BackupEnabled)
        {
            var backupRoot = string.IsNullOrEmpty(config.BackupDir)
                ? Path.Combine(AppSettings.DataDirectory, "backup")
                : config.BackupDir;
            var (createdBackup, manifestPath) = BackupService.CreateBackup(
                gameModDir,
                backupRoot,
                backupEnabled: true,
                config.BackupMaxFileMb * 1024 * 1024,
                config.BackupMaxTotalMb * 1024 * 1024);
            backupDir = createdBackup;
            emit($"Backup created: {manifestPath}");
        }

        if (config.AutoCalibrate &&
            !CalibrationCache.IsCurrent(
                config, exePath, config.ExtraArgs, DateTime.UtcNow))
        {
            emit("Auto-calibrating startup timing (launches the game once)...");
            var cal = CalibrationService.Run(
                exePath,
                config.ExtraArgs,
                logDir,
                config.StartupTimeoutSeconds,
                120,
                emit,
                cancellationToken);
            config.StableSeconds = cal.SuggestedStable;
            CalibrationCache.Mark(
                config, exePath, config.ExtraArgs, DateTime.UtcNow);
            AppSettings.Save();
            emit(
                $"Calibration done: window={cal.WindowSeconds:0.0}s, " +
                $"menu={cal.MenuSeconds:0.0}s -> stable {cal.SuggestedStable:0}s");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            emit("Test cancelled by user.");
            AppLog.Log("TestRunner: cancelled after calibration");
            return new TestRunResult(
                Array.Empty<GroupOutcome>(), null, null);
        }

        var byName = new Dictionary<string, List<ModItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            if (!byName.TryGetValue(mod.FileName, out var list))
            {
                list = new List<ModItem>();
                byName[mod.FileName] = list;
            }
            list.Add(mod);
        }

        var plan = prebuiltPlan ?? await BuildPlanAsync(
            config, mods, emit, cancellationToken);
        if (prebuiltPlan is not null)
        {
            emit("Reusing the group plan from the dependency analysis...");
        }
        emit(
            $"Planned {plan.Groups.Count} test group(s) " +
            $"({plan.ConflictPairs.Count} conflict pair(s)).");
        foreach (var warning in plan.Warnings)
        {
            emit("Warning: " + warning);
        }
        if (cancellationToken.IsCancellationRequested)
        {
            emit("Test cancelled by user.");
            AppLog.Log("TestRunner: cancelled after planning");
            return new TestRunResult(
                Array.Empty<GroupOutcome>(), null, null, plan.Groups);
        }
        AppLog.Log(
            $"TestRunner: plan groups={plan.Groups.Count} " +
            $"conflicts={plan.ConflictPairs.Count} warnings={plan.Warnings.Count}");

        var outcomes = new List<GroupOutcome>();

        try
        {
            await ExecutePlanAsync(
                plan,
                byName,
                exePath,
                gameModDir,
                logDir,
                crashesDir,
                sessionBase,
                config,
                outcomes,
                emit,
                cancellationToken);
        }
        finally
        {
            // Snapshot the installed set only now: Steam or the user may
            // have changed the folder while groups were running, and the
            // disposition must act on the current state, not the old one.
            var installedNames = new ModFolderOperator(gameModDir, sessionBase).InstalledModNames();
            var disposed = ApplyInstalledDisposition(
                outcomes,
                config.Disposition,
                installedNames,
                gameModDir,
                quarantineDir,
                emit);
            var diffs = BackupService.VerifyDirState(gameModDir, before)
                .Where(diff => !disposed.Contains(Path.GetFileName(diff.Split(':')[1].Trim())))
                .ToArray();
            if (diffs.Length > 0)
            {
                emit("Warning: Mod directory state changed during the run:");
                foreach (var diff in diffs)
                {
                    emit("  - " + diff);
                }
                AppLog.Log("TestRunner: mod dir verification diffs: " + string.Join(" | ", diffs));
            }
            else
            {
                emit("Mod directory state verified; no unexpected changes.");
            }

            if (!TryDeleteSessionBase(sessionBase, emit))
            {
                emit(
                    "WARNING: parked mod files remain under " + sessionBase +
                    ". Move them back into the game Mod folder before launching the game.");
            }
        }

        var jsonReport = ReportWriter.WriteJson(
            reportDir,
            "mod_compat_report",
            new
            {
                created_at = DateTime.Now.ToString("s"),
                plan = plan.Groups.Select(group => new
                {
                    id = group.GroupId,
                    mods = group.Mods,
                    reason = group.Reason,
                    evidence = group.Evidence,
                }),
                groups = outcomes.Select(o => new
                {
                    label = o.Label,
                    mods = o.Mods,
                    verdict = o.Result.Verdict.ToString(),
                    reason = o.Result.Reason,
                    elapsed_seconds = o.Result.ElapsedSeconds,
                }),
            });

        var csvRows = new List<IReadOnlyList<string>>
        {
            new[] { "group", "mod", "verdict", "reason", "elapsed_seconds" },
        };
        foreach (var outcome in outcomes)
        {
            foreach (var modName in outcome.Mods)
            {
                csvRows.Add(new[]
                {
                    outcome.Label, modName, outcome.Result.Verdict.ToString(),
                    outcome.Result.Reason, outcome.Result.ElapsedSeconds.ToString("0.00"),
                });
            }
        }
        var csvReport = ReportWriter.WriteCsv(reportDir, "mod_compat_report", csvRows);
        AppLog.Log($"TestRunner: finished, reports at {jsonReport}");

        return new TestRunResult(outcomes, jsonReport, csvReport, plan.Groups, backupDir, quarantineDir);
    }

    /// <summary>
    /// Builds the group plan. With AnalyzeDeps off (or after a failure to
    /// scan), every mod lands in a single group — cheaper launches at the
    /// cost of attribution precision.
    /// </summary>
    private static async Task<DeployPlan> BuildPlanAsync(
        AppConfig config,
        IReadOnlyList<ModItem> mods,
        Action<string> emit,
        CancellationToken cancellationToken)
    {
        var names = mods.Select(mod => mod.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!config.AnalyzeDeps)
        {
            return DeploymentPlanner.Build(
                names,
                Array.Empty<IReadOnlyList<string>>(),
                Array.Empty<DependencyEdge>());
        }

        emit("Analyzing asset dependencies before grouping (no game launch)...");
        var graph = await DependencyScanner.ScanGraphAsync(
            mods,
            config.AssetLimit,
            cancellationToken);
        emit(
            $"Dependency analysis done: {graph.Paks} pak(s), {graph.ParsedAssets} asset(s), " +
            $"{graph.Edges.Count} cross-mod edge(s), {graph.Unresolved} unresolved reference(s).");
        return DeploymentPlanner.Build(
            names,
            graph.ConflictPairs,
            graph.Edges);
    }

    /// <summary>
    /// Runs each planned group once; on a multi-mod failure it falls back to
    /// per-mod runs for attribution (the failed group itself is not recorded,
    /// only the individual verdicts). Cancellation stops scheduling new
    /// groups and records the remainder as Skipped.
    /// </summary>
    private static async Task ExecutePlanAsync(
        DeployPlan plan,
        IReadOnlyDictionary<string, List<ModItem>> byName,
        string exePath,
        string gameModDir,
        string logDir,
        string? crashesDir,
        string sessionBase,
        AppConfig config,
        List<GroupOutcome> outcomes,
        Action<string> emit,
        CancellationToken cancellationToken)
    {
        var groupIndex = 0;
        foreach (var group in plan.Groups)
        {
            groupIndex++;
            var label = $"g{groupIndex}";
            var items = group.Mods
                .Where(name => byName.ContainsKey(name))
                .SelectMany(name => byName[name])
                .ToList();
            var missing = group.Mods.Where(name => !byName.ContainsKey(name)).ToArray();
            if (missing.Length > 0)
            {
                emit($"Group {label} skipped missing files: {string.Join(", ", missing)}");
            }
            if (items.Count == 0)
            {
                continue;
            }
            if (cancellationToken.IsCancellationRequested)
            {
                outcomes.Add(SkippedOutcome(
                    label,
                    items.Select(item => item.FileName).ToArray()));
                break;
            }

            emit(
                $"Testing group {groupIndex}/{plan.Groups.Count} " +
                $"({group.Reason}): {string.Join(", ", items.Select(item => item.FileName))}");
            var (result, events) = await RunConfigurationAsync(
                items,
                label,
                exePath,
                gameModDir,
                logDir,
                crashesDir,
                sessionBase,
                config,
                emit,
                cancellationToken);
            AppLog.Log($"Group {label} verdict={result.Verdict}: {result.Reason}");

            if (result.Verdict == TestVerdict.Fail && items.Count > 1)
            {
                emit(
                    $"Group {label} failed with {items.Count} mods; " +
                    "retesting each mod alone to attribute the failure.");
                var fallbackIndex = 0;
                foreach (var item in items)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        outcomes.Add(SkippedOutcome(label, new[] { item.FileName }));
                        break;
                    }
                    fallbackIndex++;
                    var singleLabel = $"{label}-f{fallbackIndex}";
                    var (single, singleEvents) = await RunConfigurationAsync(
                        new[] { item },
                        singleLabel,
                        exePath,
                        gameModDir,
                        logDir,
                        crashesDir,
                        sessionBase,
                        config,
                        emit,
                        cancellationToken);
                    emit(
                        $"  {item.FileName} -> {single.Verdict}" +
                        (string.IsNullOrEmpty(single.Reason) ? string.Empty : $": {single.Reason}"));
                    outcomes.Add(new GroupOutcome(singleLabel, new[] { item.FileName }, single, singleEvents));
                }
            }
            else
            {
                outcomes.Add(new GroupOutcome(
                    label,
                    items.Select(item => item.FileName).ToArray(),
                    result,
                    events));
            }
        }
    }

    /// <summary>
    /// One deployment cycle: park other installed mods (never delete), copy
    /// in the group's external paks, launch and observe via
    /// <see cref="GameSession"/>, then restore the parked files even on
    /// crash or cancel. Duplicate file names in one group are rejected
    /// before anything touches the mod folder.
    /// </summary>
    private static async Task<(SessionResult Result, IReadOnlyList<SessionEvent> Events)> RunConfigurationAsync(
        IReadOnlyList<ModItem> items,
        string label,
        string exePath,
        string gameModDir,
        string logDir,
        string? crashesDir,
        string sessionBase,
        AppConfig config,
        Action<string> emit,
        CancellationToken cancellationToken)
    {
        var safeLabel = SanitizeLabel(label);
        var clock = Stopwatch.StartNew();
        var events = new List<SessionEvent>();
        void Track(string text)
        {
            events.Add(new SessionEvent(clock.Elapsed.TotalSeconds, text));
            emit(text);
        }
        var groupDir = Path.Combine(sessionBase, safeLabel);
        var duplicateNames = items
            .GroupBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateNames.Length > 0)
        {
            return (new SessionResult(
                TestVerdict.Conflict,
                "Multiple selected files share the same name: " +
                string.Join(", ", duplicateNames),
                string.Empty,
                false,
                0,
                Array.Empty<string>()), events);
        }
        var unavailable = items
            .Where(item => IsInside(item.FilePath, gameModDir) && !File.Exists(item.FilePath))
            .Select(item => item.FileName)
            .ToArray();
        if (unavailable.Length > 0)
        {
            return (new SessionResult(
                TestVerdict.Error,
                "Selected installed mods no longer exist in the Mod folder: " +
                string.Join(", ", unavailable),
                string.Empty,
                false,
                0,
                Array.Empty<string>()), events);
        }
        Directory.CreateDirectory(groupDir);
        var folderOperator = new ModFolderOperator(gameModDir, groupDir);
        var installedNow = folderOperator.InstalledModNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keep = items
            .Select(item => item.FileName)
            .Where(installedNow.Contains)
            .ToArray();
        var deployItems = items
            .Where(item => !IsInside(item.FilePath, gameModDir))
            .Select(item => new DeploySource(item.FilePath, item.FileName))
            .ToList();

        try
        {
            var parked = folderOperator.ParkOthers(keep);
            if (parked.Count > 0)
            {
                Track($"  Parked {parked.Count} other installed mod(s) for this group.");
            }

            var session = new GameSession(
                exePath,
                gameModDir,
                logDir,
                crashesDir,
                config.StableSeconds,
                config.StartupTimeoutSeconds,
                config.MenuHoldSeconds,
                config.ExtraArgs,
                Track,
                cancellationToken);
            var result = await Task.Run(
                () => session.Run(deployItems, safeLabel),
                cancellationToken);

            return (result, events);
        }
        catch (Exception exc)
        {
            return (new SessionResult(
                TestVerdict.Error,
                $"Session failed: {exc.Message}",
                string.Empty,
                false,
                0,
                Array.Empty<string>()), events);
        }
        finally
        {
            try
            {
                folderOperator.RestoreAll();
            }
            catch (Exception exc)
            {
                Track($"  Could not restore parked mods after {label}: {exc.Message}");
                AppLog.Log($"TestRunner: restore failed for {label}: {exc}");
            }
            try
            {
                if (Directory.Exists(groupDir) &&
                    !Directory.EnumerateFileSystemEntries(groupDir).Any())
                {
                    Directory.Delete(groupDir);
                }
            }
            catch
            {
                // keep for manual inspection
            }
        }
    }

    /// <summary>
    /// Quarantines or deletes installed mods whose solo run proved them
    /// unusable. Only single-mod outcomes qualify (a shared group failure
    /// is ambiguous); returns the set of handled names so the folder-state
    /// verifier does not report the intended removal as drift.
    /// </summary>
    private static HashSet<string> ApplyInstalledDisposition(
        IReadOnlyList<GroupOutcome> outcomes,
        string disposition,
        IReadOnlyCollection<string> installedNames,
        string gameModDir,
        string quarantineDir,
        Action<string> emit)
    {
        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (disposition != "quarantine" && disposition != "delete")
        {
            return handled;
        }

        foreach (var outcome in outcomes)
        {
            if (outcome.Result.Verdict is not (TestVerdict.Fail or TestVerdict.Error))
            {
                continue;
            }
            foreach (var modName in outcome.Mods)
            {
                if (outcome.Mods.Count != 1 ||
                    !installedNames.Contains(modName) ||
                    !BackupService.SafeBasename(modName))
                {
                    continue;
                }
                var source = Path.Combine(gameModDir, modName);
                if (!File.Exists(source))
                {
                    continue;
                }
                try
                {
                    if (disposition == "delete")
                    {
                        File.Delete(source);
                        emit($"  Removed unusable installed mod: {modName}");
                    }
                    else
                    {
                        Directory.CreateDirectory(quarantineDir);
                        var targetName = UniqueDestination(quarantineDir, modName);
                        File.Move(source, Path.Combine(quarantineDir, targetName));
                        emit($"  Moved unusable installed mod to quarantine: {targetName}");
                    }
                    handled.Add(modName);
                }
                catch (Exception exc)
                {
                    emit($"  Could not apply disposition to {modName}: {exc.Message}");
                }
            }
        }
        return handled;
    }

    private static GroupOutcome SkippedOutcome(string label, IReadOnlyList<string> mods) =>
        new(
            label,
            mods,
            new SessionResult(
                TestVerdict.Skipped,
                "Cancelled",
                string.Empty,
                false,
                0,
                Array.Empty<string>()));

    private static bool TryDeleteSessionBase(string sessionBase, Action<string> emit)
    {
        if (!Directory.Exists(sessionBase))
        {
            return true;
        }
        var leftovers = Directory
            .EnumerateFiles(sessionBase, "*.pak", SearchOption.AllDirectories)
            .ToArray();
        if (leftovers.Length > 0)
        {
            emit($"  Leftover parked file(s): {string.Join(", ", leftovers.Select(Path.GetFileName))}");
            return false;
        }
        try
        {
            Directory.Delete(sessionBase, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string UniqueDestination(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return fileName;
        }
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var counter = 2; ; counter++)
        {
            var name = $"{stem}_{counter}{extension}";
            if (!File.Exists(Path.Combine(directory, name)))
            {
                return name;
            }
        }
    }

    private static string SanitizeLabel(string label) =>
        string.Concat(label.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string ResolveExePath(AppConfig config)
    {
        if (!string.IsNullOrEmpty(config.ExePath) && File.Exists(config.ExePath))
        {
            return config.ExePath;
        }
        if (File.Exists(KnownExe))
        {
            config.ExePath = KnownExe;
            AppSettings.Save();
            return KnownExe;
        }
        throw new InvalidOperationException("Game executable path is not set or does not exist.");
    }

    private static string ResolveGameRoot(AppConfig config)
    {
        if (!string.IsNullOrEmpty(config.GameRoot) && Directory.Exists(config.GameRoot))
        {
            return config.GameRoot;
        }
        if (Directory.Exists(KnownRoot))
        {
            config.GameRoot = KnownRoot;
            AppSettings.Save();
            return KnownRoot;
        }
        return string.Empty;
    }

    private static string ResolveGameModDir(AppConfig config, string gameRoot)
    {
        if (!string.IsNullOrEmpty(config.ModFolder) && Directory.Exists(config.ModFolder))
        {
            return config.ModFolder;
        }
        if (!string.IsNullOrEmpty(gameRoot))
        {
            var candidate = Path.Combine(gameRoot, "ReadyOrNot", "Content", "Paks");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        return KnownRoot + @"\ReadyOrNot\Content\Paks";
    }

    private static string? ResolveCrashesDir(AppConfig config)
    {
        if (string.IsNullOrEmpty(config.GameRoot))
        {
            return null;
        }
        var candidates = new[]
        {
            Path.Combine(config.GameRoot, "ReadyOrNot", "Saved", "CrashReports"),
            Path.Combine(config.GameRoot, "ReadyOrNot", "Binaries", "Win64", "CrashReports"),
        };
        return candidates.FirstOrDefault(Directory.Exists);
    }

    private static bool IsInside(string filePath, string folder)
    {
        var root = Path.GetFullPath(folder);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }
        return Path.GetFullPath(filePath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
