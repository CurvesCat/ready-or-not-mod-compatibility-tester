using RoNCT.Core.Configuration;
using RoNCT.Core.Detection;

namespace RoNCT.App.Services;

/// <summary>Timings measured by one calibration launch; null fields mean "never observed".</summary>
public sealed class CalibrationResult
{
    public CalibrationResult(double? windowSeconds, double? menuSeconds, double suggestedStable)
    {
        WindowSeconds = windowSeconds;
        MenuSeconds = menuSeconds;
        SuggestedStable = suggestedStable;
    }

    public double? WindowSeconds { get; }
    public double? MenuSeconds { get; }
    public double SuggestedStable { get; }
}

/// <summary>
/// Measures how long this machine needs for the game to reach its main
/// menu, so test runs wait a fitted interval instead of a guessed constant.
/// Detection mirrors the test loop (log markers, CPU idle, OCR) and the
/// result is cached per exe+args by <see cref="RoNCT.Core.Configuration.CalibrationCache"/>.
/// </summary>
public static class CalibrationService
{
    private static readonly string[] MenuMarkers =
    {
        "loading 'l_mainmenu", "loaded 'l_mainmenu", "l_mainmenu", "mainmenu",
        "main menu", "loading 'mainmenu", "loaded 'mainmenu",
    };

    /// <summary>
    /// Launches the game once and observes it. Throws when no window ever
    /// appears; always closes the game before returning.
    /// </summary>
    public static CalibrationResult Run(
        string exePath,
        string extraArgs,
        string logDir,
        double startupTimeoutSeconds = 180,
        double maxSeconds = 120,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        log ??= _ => { };
        Directory.CreateDirectory(logDir);
        var logPath = Path.Combine(logDir, $"calib_{Guid.NewGuid():N}.log");
        using var process = GameProcessService.LaunchGame(exePath, logPath, extraArgs);
        if (process is null)
        {
            throw new InvalidOperationException("Failed to launch the game for calibration.");
        }

        log($"Calibration: launched game (PID {process.Id}).");
        var start = DateTime.UtcNow;
        double? windowAt = null;
        double? menuAt = null;
        var lastClick = DateTime.UtcNow;
        var tailer = new LogTailer();
        var idleMonitor = new CpuIdleMonitor();
        var lastCpuSampleAt = DateTime.UtcNow;
        var lastOcrAt = DateTime.UtcNow;
        nint mainHwnd = 0;
        double? lastCpuTotalMs = GameProcessService.SampleTotalCpuMs(process);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                var elapsed = (now - start).TotalSeconds;
                var pids = GameProcessService.FindGameProcessIds(exePath);
                var windows = GameProcessService.FindGameMainWindows(pids);

                if (windows.Count > 0 && windowAt is null)
                {
                    windowAt = elapsed;
                    mainHwnd = windows[0].Hwnd;
                    GameMenuOcrDetector.WarmUp(mainHwnd);
                    log($"Calibration: main window appeared at {windowAt:0.0}s.");
                }
                if (windows.Count > 0 && windowAt is not null &&
                    (now - lastClick).TotalSeconds >= 1)
                {
                    GameProcessService.ClickWindow(windows[0].Hwnd);
                    lastClick = now;
                }

                if ((now - lastCpuSampleAt).TotalSeconds >= 1)
                {
                    if (windows.Count > 0)
                    {
                        var total = GameProcessService.SampleTotalCpuMs(process);
                        if (total is not null && lastCpuTotalMs is not null)
                        {
                            var wallMs = Math.Max(
                                1, (now - lastCpuSampleAt).TotalMilliseconds);
                            var percent = Math.Max(
                                0, (total.Value - lastCpuTotalMs.Value) / wallMs * 100);
                            idleMonitor.Sample(percent, now);
                        }
                        lastCpuTotalMs = total ?? lastCpuTotalMs;
                    }
                    lastCpuSampleAt = now;
                }

                var menuFound = tailer.Scan(logPath, Array.Empty<string>(), MenuMarkers).Menu;
                if (menuFound && menuAt is null)
                {
                    menuAt = elapsed;
                    log($"Calibration: main-menu marker at {menuAt:0.0}s.");
                }
                if (idleMonitor.MenuConfirmed && menuAt is null)
                {
                    menuAt = elapsed;
                    log($"Calibration: main-menu idle detected at {menuAt:0.0}s.");
                }
                if (windowAt is not null && menuAt is null &&
                    mainHwnd != 0 && (now - lastOcrAt).TotalSeconds >= 1.5)
                {
                    lastOcrAt = now;
                    var ocr = GameMenuOcrDetector.ScanBlocking(mainHwnd);
                    if (ocr.MenuLikely)
                    {
                        menuAt = elapsed;
                        log(
                            $"Calibration: main-menu screen text detected at " +
                            $"{menuAt:0.0}s" +
                            (ocr.Lines.Count > 0
                                ? ": " + string.Join(" / ", ocr.Lines.Take(3))
                                : string.Empty));
                    }
                }

                if (process.HasExited)
                {
                    if (windowAt is null && elapsed >= startupTimeoutSeconds)
                    {
                        throw new InvalidOperationException("Calibration timeout: no game window appeared.");
                    }
                    break;
                }

                if (menuAt is not null && elapsed - menuAt.Value >= 2)
                {
                    break;
                }
                if (CalibrationTiming.WindowGraceReached(windowAt, elapsed))
                {
                    log(
                        $"Calibration: main window stable for " +
                        $"{CalibrationTiming.WindowGraceSeconds:0}s, finishing.");
                    break;
                }
                if (windowAt is null && elapsed >= startupTimeoutSeconds)
                {
                    throw new InvalidOperationException("Calibration timeout: no game window appeared.");
                }
                if (elapsed >= maxSeconds)
                {
                    log("Calibration: hit max seconds; using conservative value.");
                    break;
                }

                Thread.Sleep(300);
            }
        }
        finally
        {
            var pids = GameProcessService.FindGameProcessIds(exePath);
            if (pids.Count > 0)
            {
                GameProcessService.GracefulClose(pids, 6);
            }
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // already gone
            }
        }

        var suggested = CalibrationTiming.SuggestedStable(windowAt, menuAt);
        return new CalibrationResult(windowAt, menuAt, suggested);
    }
}
