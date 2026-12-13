using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using RoNCT.App.Services;
using RoNCT.Core.Selection;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace RoNCT.App;

/// <summary>
/// Provides application-specific behaviour to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// Initialises the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
            AppLog.Error("UnhandledException: " + args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("AppDomain unhandled: " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            AppLog.Error("Unobserved task exception: " + args.Exception);
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Contains("--selfcal", StringComparer.OrdinalIgnoreCase))
        {
            RunSelfCalibration();
            Environment.Exit(0);
            return;
        }
        if (cmdArgs.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            RunSelfTest();
            Environment.Exit(0);
            return;
        }

        Localizer.SetLanguage(AppSettings.Current.Language);
        AppLog.Log("GUI starting");
        _window = new MainWindow();
        _window.Activate();
    }

    /// <summary>
    /// Headless end-to-end run (--selftest): no window is created, results
    /// land in logs/selftest.txt. Runs on a cloned config so scratch timing
    /// values never reach the user's config.json.
    /// </summary>
    private static void RunSelfTest()
    {
        var logDir = Path.Combine(AppSettings.DataDirectory, "logs");
        Directory.CreateDirectory(logDir);
        var outPath = Path.Combine(logDir, "selftest.txt");
        var knownExe =
            @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Binaries\Win64\ReadyOrNotSteam-Win64-Shipping.exe";
        try
        {
            var exe = !string.IsNullOrEmpty(AppSettings.Current.ExePath)
                ? AppSettings.Current.ExePath
                : (File.Exists(knownExe) ? knownExe : string.Empty);
            if (string.IsNullOrEmpty(exe))
            {
                throw new InvalidOperationException("Game exe not found.");
            }

            var mods = PakSource.FromFiles(AppSettings.Current.SelectedPakFiles);
            if (mods.Count == 0)
            {
                var gamePaks =
                    @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks";
                mods = PakSource.FromGamePaksFolder(gamePaks).Take(3).ToArray();
            }

            // Work on a detached copy: the self-test must never persist its
            // scratch timing settings into the user's config.json.
            var config = AppSettings.Current.Clone();
            config.AutoCalibrate = false;
            config.StableSeconds = 25;
            var result = Task.Run(() =>
                TestRunner.RunAsync(
                    config, mods, AppLog.Log, default)).GetAwaiter().GetResult();

            var lines = string.Join(
                "\n",
                result.Outcomes.Select(outcome =>
                    $"{outcome.Label}: {outcome.Result.Verdict} | {outcome.Result.Reason}"));
            File.WriteAllText(
                outPath,
                lines + "\nCSV=" + result.CsvReport + "\nJSON=" + result.JsonReport);
            AppLog.Log("selftest done");
        }
        catch (Exception exc)
        {
            File.WriteAllText(outPath, "ERROR: " + exc);
            AppLog.Log("selftest error: " + exc);
        }
    }

    /// <summary>Headless calibration (--selfcal); writes logs/selfcal.txt.</summary>
    private static void RunSelfCalibration()
    {
        var knownExe =
            @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Binaries\Win64\ReadyOrNotSteam-Win64-Shipping.exe";
        var exe = !string.IsNullOrEmpty(AppSettings.Current.ExePath)
            ? AppSettings.Current.ExePath
            : (File.Exists(knownExe) ? knownExe : string.Empty);
        var logDir = Path.Combine(AppSettings.DataDirectory, "logs");
        Directory.CreateDirectory(logDir);
        var outPath = Path.Combine(logDir, "selfcal.txt");

        try
        {
            var cal = CalibrationService.Run(
                exe,
                AppSettings.Current.ExtraArgs,
                logDir,
                180,
                120,
                AppLog.Log);
            File.WriteAllText(
                outPath,
                $"window={cal.WindowSeconds:0.0} menu={cal.MenuSeconds:0.0} stable={cal.SuggestedStable:0}");
            AppLog.Log($"selfcal done: window={cal.WindowSeconds:0.0} menu={cal.MenuSeconds:0.0} stable={cal.SuggestedStable:0}");
        }
        catch (Exception exc)
        {
            File.WriteAllText(outPath, "ERROR: " + exc.Message);
            AppLog.Log("selfcal error: " + exc);
        }
    }
}
