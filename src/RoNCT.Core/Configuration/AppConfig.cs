namespace RoNCT.Core.Configuration;

public sealed class AppConfig
{
    public string Language { get; set; } = "en";
    public string ThemeMode { get; set; } = "system";

    // Selection
    public string ModFolder { get; set; } = string.Empty;
    public List<string> SelectedPakFiles { get; set; } = new();

    // Game
    public string GameRoot { get; set; } = string.Empty;
    public string ExePath { get; set; } = string.Empty;
    public string ExtraArgs { get; set; } = "-windowed -nosplash";
    public bool CloseRunning { get; set; } = true;
    public double StableSeconds { get; set; } = 35;
    public double StartupTimeoutSeconds { get; set; } = 120;
    public double MenuHoldSeconds { get; set; } = 6;
    public bool AutoCalibrate { get; set; } = true;
    public string Disposition { get; set; } = "quarantine";

    // Directories and backup
    public string ReportDir { get; set; } = string.Empty;
    public string QuarantineDir { get; set; } = string.Empty;
    public string BackupDir { get; set; } = string.Empty;
    public bool BackupEnabled { get; set; } = true;
    public long BackupMaxFileMb { get; set; } = 1500;
    public long BackupMaxTotalMb { get; set; } = 10000;

    // Analysis
    public int AssetLimit { get; set; } = 100;
    public bool AnalyzeDeps { get; set; } = true;

    // Calibration cache: remember which exe/args were last calibrated so the
    // app does not launch a full timing run before every test.
    public string CalibrationExePath { get; set; } = string.Empty;
    public string CalibrationExtraArgs { get; set; } = string.Empty;
    public DateTime CalibrationUtc { get; set; }

    /// <summary>
    /// Detached copy. Used by the headless self-test so its scratch values
    /// (disabled calibration, short stable window) can never leak into the
    /// user's saved configuration when a deeper code path calls Save().
    /// </summary>
    public AppConfig Clone() => new()
    {
        Language = Language,
        ThemeMode = ThemeMode,
        ModFolder = ModFolder,
        SelectedPakFiles = new List<string>(SelectedPakFiles),
        GameRoot = GameRoot,
        ExePath = ExePath,
        ExtraArgs = ExtraArgs,
        CloseRunning = CloseRunning,
        StableSeconds = StableSeconds,
        StartupTimeoutSeconds = StartupTimeoutSeconds,
        MenuHoldSeconds = MenuHoldSeconds,
        AutoCalibrate = AutoCalibrate,
        Disposition = Disposition,
        ReportDir = ReportDir,
        QuarantineDir = QuarantineDir,
        BackupDir = BackupDir,
        BackupEnabled = BackupEnabled,
        BackupMaxFileMb = BackupMaxFileMb,
        BackupMaxTotalMb = BackupMaxTotalMb,
        AssetLimit = AssetLimit,
        AnalyzeDeps = AnalyzeDeps,
        CalibrationExePath = CalibrationExePath,
        CalibrationExtraArgs = CalibrationExtraArgs,
        CalibrationUtc = CalibrationUtc,
    };
}
