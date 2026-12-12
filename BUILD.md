# Building a release

## Prerequisites

- Windows 10/11
- .NET SDK 10 or newer
- Ready or Not installed (needed for runtime tests only)

## Build

```powershell
dotnet build RoNCT.sln -c Release -p:Platform=x64
```

`Platform=x64` is required: the solution maps `Any CPU` to the app's `x86`
platform, while the app project infers a `win-x64` runtime identifier from the
host machine, and the two cannot be combined. Without it the build fails with
`NETSDK1032`.

## Run tests

```powershell
dotnet test RoNCT.sln -c Release -p:Platform=x64
```

## Publish a portable release

```powershell
dotnet publish src/RoNCT.App/RoNCT.App.csproj `
  -c Release `
  -p:Platform=x64 `
  -p:RuntimeIdentifier=win-x64 `
  -p:PublishDir=artifacts/release
```

The output is self-contained and does not require a separate .NET runtime.

## Release ZIP layout

```text
RoNCT.App.exe
Assets\
... (self-contained runtime and WinUI files)
```

The release ZIP contains the published output plus `README.md`, `LICENSE`, and
`THIRD_PARTY_NOTICES.txt`. No source tree, user configuration, backups, logs,
or reports are included. The ZIP is assembled by hand; the repository has no
packaging script.

Runtime folders (`logs`, `reports`, `backup`, `quarantine`, `cache`,
`sessions`) and `config.json` are created next to the executable on first use.
