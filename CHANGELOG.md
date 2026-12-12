# Changelog

All notable changes are documented here.

## [Unreleased]

### Changed

- The solution builds with a plain `dotnet build RoNCT.sln`; `Any CPU` now maps
  to the app's x64 platform instead of x86
- CI caches NuGet packages, checks formatting, and uses current action versions
- Source files normalized to LF line endings and UTF-8 without BOM
- `System.Drawing.Common` and `Microsoft.Bcl.Memory` updated to 10.0.16

### Fixed

- The mod-folder containment check no longer treats sibling folders (for
  example `Paks2`) as inside the mod folder
- The English UI no longer joins group evidence with a full-width semicolon
- The built-in help no longer claims repak/dotnet/UAssetCLI ship with the
  release package

### Removed

- The Nexus Mods integration: identification page, API client, requirement
  checks, the `NexusApiKey` setting and its localization strings. Nexus
  forbids personal API keys inside third-party apps, so shipping it put users'
  accounts at risk
- Dead Advanced settings (repak/dotnet/UAssetCLI paths, engine version, test
  source, warm-up launch) and the unreachable repak/UAssetCLI fallback code
- Unused configuration fields (`UpdateManifestUrl`, `ExcludeFiles`) and the
  unused `Analysis.ToolMissing` localization string

## [1.0.1] - 2026-10-10

### Fixed

- Window, taskbar, and title-bar icon now render correctly; the 1.0.0 build
  shipped an invalid icon and Windows showed a blank placeholder
- Help and About pages no longer lose their text in the light theme
- The oversized stray logo on the About page is gone
- The license name in About is now a working link to the license file

### Changed

- App logo replaced with the community meme sticker (title bar and About)
- Theme logo assets are now included in the release output
- The executable now carries a file version so builds can be told apart

## [1.0.0] - 2026-09-08

### Added

- C# / WinUI 3 rewrite with instant bilingual UI and system theme support
- One-click compatibility testing with safe per-group isolation
- In-process dependency analysis with conflict/group planning
- Cancellable test runs that keep the UI responsive
- Backup, rollback, quarantine with confirmation dialogs
- Nexus Mods identification, candidate chooser, requirement checks
- Startup calibration with cached results
- OCR-based main-menu detection with a stable fallback
- Debug diagnostics copied for bug reports
- Title-bar Help and About pages

### Changed

- Replaced the Python/Qt client with a self-contained C# application
- Analysis now runs in-process and no longer needs repak/UAssetCLI helpers
- Runtime data (logs, reports, backups) stays next to the executable

### Security

- `config.json`, logs, backups, quarantine, and reports are excluded from the
  repository
- Quarantine deletion requires explicit confirmation

### Fixed

- UI no longer freezes while calibration or tests are running
- Quarantine cannot be emptied by a single accidental click
- Settings persist correctly across restarts
