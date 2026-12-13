# Changelog

All notable changes are documented here.

## [1.0.4] - 2026-12-13

Logic-audit remediation release; no new user-facing features.

### Fixed

- Conflicting mods (overwriting the same asset with different content) are
  split into separate test groups instead of being tested together whenever a
  shared dependency merged them; splits are annotated in group evidence and
  plan warnings
- Dependency extraction now works on real cooked assets: imports are read from
  UE5 package-import entries (mount-qualified paths) instead of bare object
  names, and plugin content paths are normalised symmetrically with reference
  paths. Verified read-only against a local install: zero usable references
  before, thousands of edges after
- The asset-analysis limit behaves identically for "Analyze dependencies" and
  one-click tests (0 or negative now always means unlimited)
- Incremental log reading never splits a UTF-16 character across reads and
  carries a text overlap so fatal/menu markers straddling a read boundary are
  no longer missed; the two duplicated log-scanning implementations were merged
  into one tested Core component
- Game monitoring and shutdown target only the process tree the test launched;
  a separately started game instance is no longer clicked or closed
- The headless self-test runs on a cloned configuration and cannot leak its
  scratch timing values into config.json
- Test page: dependency analysis can be cancelled and cannot run concurrently
  with itself or a test; changing the mod selection invalidates a stale
  analysis plan; retesting one mod keeps the other mods' results
- Backup create/restore/delete are blocked while a test run is active so the
  pre-test baseline cannot be overwritten mid-run
- Launch arguments keep quoted values containing spaces intact; report files
  no longer collide within the same second; duplicate mod names in nested
  folders dedup to the newest copy; unreadable conflict content reports
  Unknown instead of Duplicate; disposition uses a freshly read installed-mod
  set; verification flags same-size file rewrites via mtime
- CUE4Parse integration tests skip with an explicit reason instead of silently
  passing when no game installation exists

### Removed

- Dead code: bare-name conflict planner path, unused clicks counter,
  unsubscribed Localizer.LanguageChanged event

## [1.0.3] - 2026-12-13

### Fixed

- Game-log and calibration log monitoring now uses incremental FileStream
  reads instead of re-reading the entire file every 250 ms; encoding
  (UTF-8 / UTF-16LE) is detected once and remembered across chunks
- ProviderMap now matches asset references with the `/ReadyOrNot` mount
  prefix, not only `/Game`, so cross-mod dependencies using engine-internal
  paths are detected

### Removed

- Dead code: DependencyAnalyzer, TestPlanner, ConflictScanner classes
  (superseded by StaticConflictAnalyzer, DeploymentPlanner, and
  DependencyScanner respectively)
- Unused config field `Workers` and its Advanced-page input box
- Orphaned methods `IsSteamRunning`, `SetAlwaysOnTop`, and their
  associated `using` statements
- Six localisation keys referenced by no call-site in either language

## [1.0.2] - 2026-12-12

### Added

- The test page is now a queue: each mod shows a status dot (queued, running,
  pass, fail, skipped), and selecting one shows its verdict plus a
  timestamped timeline of what the test observed, with "retest this one" and
  "open report folder" actions

### Changed

- The solution builds with a plain `dotnet build RoNCT.sln`; `Any CPU` now maps
  to the app's x64 platform instead of x86
- CI caches NuGet packages, checks formatting, and uses current action versions
- Dependencies updated: Windows App SDK 2.7.2, CUE4Parse 1.2.2.202612,
  System.Drawing.Common 11.0.1, Microsoft.Bcl.Memory 11.0.1, and test tooling
- Source files normalised to LF line endings and UTF-8 without BOM

### Fixed

- The mod-folder containment check no longer treats sibling folders (for
  example `Paks2`) as inside the mod folder
- The English UI no longer joins group evidence with a full-width semicolon
- The built-in help no longer claims repak/dotnet/UAssetCLI ship with the
  release package

### Removed

- The Nexus Mods integration: identification page, API client, requirement
  checks, the `NexusApiKey` setting and its localisation strings. Nexus
  forbids personal API keys inside third-party apps, so shipping it put users'
  accounts at risk
- Dead Advanced settings (repak/dotnet/UAssetCLI paths, engine version, test
  source, warm-up launch) and the unreachable repak/UAssetCLI fallback code
- Unused configuration fields (`UpdateManifestUrl`, `ExcludeFiles`) and unused
  localisation strings

### Security

- The main branch is protected: changes need a pull request with a passing
  build, and force pushes or deleting the branch are blocked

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
