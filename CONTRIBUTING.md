# Contributing to RoNCT

Thanks for your interest in improving RoNCT. Bug reports, feature requests,
documentation fixes, and code contributions are all welcome.

Questions or maintainer contact:
[ronct.dev@icloud.com](mailto:ronct.dev@icloud.com).

## Before you start

- Check the [README](README.md) and [CHANGELOG](CHANGELOG.md) first.
- Search existing issues to avoid duplicates.
- For behavior changes or larger UI redesigns, open an issue to discuss the
  approach before writing code.

## Bug reports and feature requests

When reporting a bug, include:

1. Windows version and RoNCT version.
2. Steps to reproduce.
3. Expected vs. actual behavior.
4. Relevant parts of `debug.log` (never paste your Nexus API key).

## Development setup

```powershell
git clone https://github.com/CurvesCat/ready-or-not-mod-compatibility-tester.git
cd ready-or-not-mod-compatibility-tester
dotnet build RoNCT.sln -c Release -p:Platform=x64
dotnet test RoNCT.sln -c Release -p:Platform=x64
```

See [BUILD.md](BUILD.md) for the publish command and why `Platform=x64` is
required.

## Code style

- C# on .NET 10 with nullable reference types and implicit usings enabled.
- Keep the UI strings localized through
  `src/RoNCT.App/Assets/Localization/en.json` and `zh.json`; add the same key to
  both files when introducing UI text (a test enforces matching key sets).
- Do not log or print API keys or other secrets.
- Keep generated files inside the software directory (cache, reports, backups,
  quarantine, logs).
- Name commits with conventional prefixes: `feat:`, `fix:`, `docs:`,
  `refactor:`, `chore:`.

## Pull requests

1. Fork the repository and create a feature branch.
2. Make focused commits.
3. Run the build and the tests locally, and try the app once.
4. Open a pull request describing what changed and why.

By submitting a pull request, you agree that your contribution may be used
under the repository's [license](LICENSE).
