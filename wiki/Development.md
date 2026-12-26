# Development

## Prerequisites

| Requirement | Notes |
|---|---|
| .NET 10.0 SDK | `TargetFramework` is `net10.0-windows`; CI pins `10.0.x` |
| Windows 10 or 11 | WPF and Windows Forms are both enabled; this does not cross-compile from another OS |
| Windows SDK | Only for `signtool.exe` when signing locally |
| `cimipkg.exe` | On `PATH`, from [cimian-pkg](https://github.com/windowsadmins/cimian-pkg); only for the MSI |
| Visual Studio 2022 or VS Code | Optional |

The WiX toolset is **not** a prerequisite. MSI databases are read through a built-in
interop class over the `msi.dll` that ships with Windows.

## Repository layout

```text
pkg-inspector/
├── App.xaml / App.xaml.cs
├── MainWindow.xaml / MainWindow.xaml.cs
├── WelcomeControl.xaml / WelcomeControl.xaml.cs
├── Models/
│   ├── PackageData.cs
│   └── BuildInfo.cs
├── Services/
│   ├── Msi/
│   │   └── MsiDatabase.cs
│   ├── MsiInspectorService.cs
│   ├── PackageInspectorService.cs
│   ├── CimipkgVbsDecoder.cs
│   ├── CimipkgScriptAction.cs
│   ├── CimipkgRuntime.cs
│   ├── Authenticode.cs
│   ├── PackageSignatureReader.cs
│   └── DisplayText.cs
├── Converters/
│   └── BoolToVisibilityConverter.cs
├── Resources/
├── scripts/
│   ├── build-msi.ps1
│   ├── postinstall.ps1
│   └── uninstall.ps1
├── tests/PkgInspector.Tests/
├── .github/workflows/
│   ├── ci.yml
│   ├── publish-wiki.yml
│   └── release.yml
├── app.manifest
├── build.ps1
├── build-info.yaml
├── pkginspector.csproj
└── pkg-inspector.sln
```

What each file is responsible for is on [Architecture](Architecture#components).

The project file excludes a `cli\**` directory from compilation — a leftover from the
era when the CLI was a separate project. There is no separate CLI project today; CLI
mode lives in `App.xaml.cs`.

## Build and run

```powershell
dotnet restore pkginspector.csproj
```

```powershell
dotnet build pkginspector.csproj --configuration Release
```

Run the GUI from source:

```powershell
dotnet run
```

Run against a package:

```powershell
dotnet run -- .\VendorApp.msi
```

Run CLI mode from source — note the `--` separator, without which `dotnet run` claims
the flags:

```powershell
dotnet run -- --help
```

## Tests

`tests/PkgInspector.Tests` builds its own MSI and `.pkg` fixtures, and CI runs it:

```powershell
dotnet test tests/PkgInspector.Tests
```

Some behaviour is still worth exercising by hand if you change the inspection services:

| Case | What it proves |
|---|---|
| A third-party MSI with a `File` table and DLL custom actions | Property, file and architecture reads; that non-script actions are correctly skipped |
| A cimipkg-built MSI | `CIMIAN_PKG_BUILD_INFO` decoding, the `Binary` table scripts, placeholder filtering |
| An MSI with no `CustomAction` table | The `TableExists` guards |
| An MSI with a deliberately malformed `CIMIAN_PKG_BUILD_INFO` | The YAML-failure fallback to property-table metadata |
| A `.nupkg` with a root `.nuspec` and no `payload/` | `.nuspec` parsing and the empty-file-tree path |
| A legacy `.pkg` with `payload/` and `scripts/` | The full ZIP path including nested tree building |
| A signed and an unsigned MSI | Both signature branches |
| A file with a `.msi` extension that is not an MSI | The load-failure dialog |

## `build.ps1`

The local build script. It publishes in **folder mode**
(`PublishSingleFile=false`), unlike the release workflow, so its output directory
contains the runtime alongside the executable.

| Parameter | Type | Default | Effect |
|---|---|---|---|
| `-Configuration` | string | `Release` | Passed to `dotnet build` and `dotnet publish` |
| `-OutputPath` | string | `.\build` | Root of the output tree; binaries land in `<OutputPath>\<arch>` |
| `-Architecture` | `x64` / `arm64` / `both` / `auto` | `both` | `auto` picks from `PROCESSOR_ARCHITECTURE`, falling back to `win-x86` |
| `-CertificateThumbprint` | string | `CERTIFICATE_THUMBPRINT`, else auto-detected | Signs with this specific certificate |
| `-TimeStampServer` | string | `http://timestamp.digicert.com` | RFC 3161 timestamp URL |
| `-ListCerts` | switch | — | Lists usable code-signing certificates and exits |
| `-FindCertSubject` | string | — | Lists certificates whose subject contains this string, and exits |
| `-SkipMsi` | switch | — | Skips the MSI; `-SkipPkg` is an alias |
| `-Version` | string | `BUILD_VERSION`, else timestamp | Sets `AssemblyVersion`, `FileVersion` and `InformationalVersion` |

Build both architectures:

```powershell
.\build.ps1
```

Build one:

```powershell
.\build.ps1 -Architecture x64
```

Build without the MSI:

```powershell
.\build.ps1 -Architecture x64 -SkipMsi
```

The auto-generated version is a timestamp in the form `YYYY.MM.DD.HHMM`, which is
also how the welcome screen formats the assembly version for display.

### Code signing

Certificate selection order:

1. `-CertificateThumbprint` if given, else `CERTIFICATE_THUMBPRINT`.
2. Otherwise a certificate whose subject contains `$env:PREFERRED_CERT_SUBJECT`
   (settable from `.env`), newest expiry first.
3. Otherwise the best remaining candidate, preferring `Cert:\CurrentUser\My` over
   `Cert:\LocalMachine\My`, newest expiry first.

Candidates are certificates in either store that have the Code Signing EKU **or** a
private key, and have not expired.

`signtool.exe` is located by globbing the Windows Kits and Microsoft SDKs directories
and taking one match from the first location that has it. If it cannot be found, the
script warns and continues without signing. Signing itself is
`signtool sign /sha1 <thumbprint> /fd SHA256 /tr <server> /td SHA256`.

List what is available:

```powershell
.\build.ps1 -ListCerts
```

`.env` keys are documented on [Configuration](Configuration#build-time-configuration-env).

### MSI output

After publishing, `scripts\build-msi.ps1` packages each architecture with cimipkg into
`<OutputPath>\PkgInspector-<arch>-<version>.msi`.

## Continuous integration

`.github/workflows/ci.yml` runs on pull requests to `main` and on pushes to `main`.

| Setting | Value |
|---|---|
| Runner | `windows-latest` |
| Timeout | 30 minutes |
| Concurrency | `ci-<ref>`, cancel-in-progress |
| Permissions | `contents: read` |
| .NET | `10.0.x` |
| `TZ` | `America/Vancouver` |

Steps: checkout, setup .NET, restore the NuGet cache keyed on the project files,
`dotnet restore`, `dotnet build --configuration Release --no-restore`, and
`dotnet test tests/PkgInspector.Tests`.

## Cutting a release

`.github/workflows/release.yml` triggers on a pushed tag matching `v*`. A build job
with a read-only token produces the files, and a second job with `contents: write`
publishes them.

1. Derive the version by stripping the leading `v` from the tag name.
2. For each of `win-x64` and `win-arm64`, `dotnet publish` with
   `--self-contained true`, `PublishSingleFile=true`,
   `IncludeNativeLibrariesForSelfExtract=true`,
   `IncludeAllContentForSelfExtract=true`, `EnableCompressionInSingleFile=true`, and
   `Version` / `AssemblyVersion` / `FileVersion` / `InformationalVersion` all set to
   the derived version.
3. `Compress-Archive` **just `pkginspector.exe`** into
   `release/pkginspector-<arch>.zip`. Each ZIP therefore contains exactly one file.
   It then builds `PkgInspector-<arch>-<version>.msi` with a pinned, checksum-verified
   cimipkg.
4. Generate release notes: a build-info block naming the .NET SDK version, the runner
   OS and a link to the workflow run; the GitHub auto-generated notes with
   ` by @user in ` reduced to ` in ` and the "New Contributors" section stripped; and
   a signing-instructions block.
5. `gh release create <tag>` with both ZIPs and both MSIs attached.

To cut a release:

```powershell
git tag v2026.12.25.1700
git push origin v2026.12.25.1700
```

Two things about this pipeline matter operationally:

- **Nothing is signed.** The workflow has no certificate and says so in the release
  notes it writes. Consumers sign the binaries themselves.
- **The version comes from the tag**, not from the `<Version>` element in
  `pkginspector.csproj`. That element is only the fallback for local builds that do
  not pass a version.

## Conventions

- Nullable reference types are enabled; keep new code annotated.
- Implicit usings are on.
- Both inspection services are constructed once by `MainWindow` and reused. Both
  return a fully-populated `PackageData`; keep new extraction there rather than in
  the view.
- The UI hides empty values through `Has*` boolean properties bound to
  `BoolToVisibilityConverter`. A new optional field needs both the value property and
  its `Has*` companion, plus an `OnPropertyChanged` call in **both** `RefreshUI()` and
  `Home_Click()` — the latter is what clears the panel on return to the welcome
  screen.
- Inspection must never execute package content. The VBScript decoder is a string
  transform for exactly this reason; keep it that way.
- Failures in optional reads degrade to an empty value rather than aborting the
  inspection — the architecture read, the YAML deserialisation and the signature check
  all follow this pattern.
- Windows-only APIs are used throughout; `CA1416` is suppressed where the analyser
  objects rather than being worked around.

## Contributing

Fork, branch, commit, push, open a pull request against `main`. CI must be green. The
project originated in
[sbin-installer](https://github.com/windowsadmins/sbin-installer) and is MIT
licensed.

Changes worth documenting go in `CHANGELOG.md`, which follows Keep a Changelog with
an explicit **Known Limitations** section — the right place for the kind of gap this
wiki records under [Architecture](Architecture#known-architectural-seams).
