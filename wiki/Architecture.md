# Architecture

Package Inspector is a single WPF assembly, `pkginspector`, with two entry paths and
two inspection services. There is no background process, no service, no IPC, and no
network code. `Process.Start` is used for the GUI relaunch, links, Explorer and
Open With.

## Components

| File | Role |
|---|---|
| `App.xaml.cs` | Entry point. Mode detection, CLI argument parsing, console attach, the two CLI actions, GUI relaunch |
| `MainWindow.xaml` / `.cs` | The four-tab window, theme handling, export, context menus |
| `WelcomeControl.xaml` / `.cs` | Welcome screen, file picker, drag/drop, recent-packages list and its persistence |
| `Services/MsiInspectorService.cs` | `.msi` inspection through the built-in `msi.dll` interop |
| `Services/Msi/MsiDatabase.cs` | Built-in read-only `msi.dll` interop: database, view, record and summary-information access |
| `Services/PackageInspectorService.cs` | `.nupkg` and legacy `.pkg` inspection: ZIP extract, YAML/`.nuspec` parse, file and script scan |
| `Services/CimipkgVbsDecoder.cs` | Pure string transform: chunked-base64 VBScript back to PowerShell |
| `Services/CimipkgScriptAction.cs`, `CimipkgRuntime.cs` | Recognise cimipkg's `Binary`-table script actions |
| `Services/Authenticode.cs` | `WinVerifyTrust` check of an MSI |
| `Services/PackageSignatureReader.cs` | Reads the signature a `build-info.yaml` claims |
| `Services/DisplayText.cs` | Escapes control characters and `\|` in package values |
| `Models/PackageData.cs` | `PackageData`, `FileInfo`, `ScriptInfo`, `FileTreeNode`, and the `PackageFormat` enum |
| `Models/BuildInfo.cs` | `build-info.yaml` schema and the nested `ProductInfo` block |
| `Converters/BoolToVisibilityConverter.cs` | Three value converters, including the signature badge brush |

### Dependencies

| Package | Version | Used for |
|---|---|---|
| `YamlDotNet` | 18.1.2 | `build-info.yaml` deserialisation |
| `Microsoft.Extensions.Logging` | 10.0.0 | Referenced |
| `Microsoft.Extensions.Logging.Console` | 10.0.0 | Referenced, for CLI-mode diagnostics |
| `AvalonEdit` | 6.3.0.90 | Referenced but **not used** — the script pane in the shipped XAML is a plain read-only `TextBox` |

MSI access needs no package: it goes through the built-in `msi.dll` interop. The
v2026.06.11.1346 release predates this and still uses the
`WixToolset.Dtf.WindowsInstaller` wrapper.

Target framework is `net10.0-windows` with both WPF and Windows Forms enabled
(Windows Forms only for `FolderBrowserDialog`). Nullable reference types and implicit
usings are on.

## Startup and mode selection

```mermaid
flowchart TD
    A[pkginspector.exe starts] --> B{Any arg starts with '-'<br/>or equals 'help'?}
    B -- no --> C[base.OnStartup: WPF window]
    C --> D{Argument 1 is an existing file?}
    D -- yes --> E[LoadPackage]
    D -- no --> F[Welcome screen]
    B -- yes --> G[AttachConsole PARENT<br/>else AllocConsole]
    G --> H[RunCliMode: parse args]
    H --> I{No path, or path missing?}
    I -- yes --> J[stderr + exit 1]
    I -- no --> K{Action}
    K -- "-g" --> L[ShowSignatureInfo: read ZIP build-info.yaml]
    K -- "-p" --> M[Fixed notice, exit 0]
    K -- otherwise --> N[Set PKGINSPECTOR_REVEAL_* env vars<br/>Process.Start a second copy with the path only]
    N --> C
```

The GUI relaunch in the `-f` / `-s` path is genuine process creation: the console
process starts a second `pkginspector.exe` with just the package path, so the child
takes the no-flags branch and runs as a normal WPF app. The reveal intent crosses
that boundary through inherited environment variables, which is why they exist at
all.

## Inspection pipeline

Dispatch is a single extension test in `MainWindow.LoadPackage`: `.msi` goes to
`MsiInspectorService`, everything else to `PackageInspectorService`. Both return a
fully-populated `PackageData` and the window binds to it.

```mermaid
flowchart LR
    subgraph MSI["MsiInspectorService — .msi"]
        M1[Open Database ReadOnly] --> M2[Property table]
        M2 --> M3[SummaryInfo.Template → Architecture]
        M3 --> M4[File table → flat file list]
        M4 --> M5[CustomAction table]
        M5 --> M6[Binary table script, or CimipkgVbsDecoder.TryDecode]
        M6 --> M7[Build one-level file tree]
        M7 --> M8[Certificate subject, then WinVerifyTrust]
    end
    subgraph ZIP["PackageInspectorService — .nupkg / .pkg"]
        Z1[Extract to %TEMP%] --> Z2[build-info.yaml, else root .nuspec]
        Z2 --> Z3[Scan payload/ recursively]
        Z3 --> Z4[Collect .ps1 from scripts/ and tools/]
        Z4 --> Z5[Build nested file tree]
        Z5 --> Z6[Signature keys from YAML text]
        Z6 --> Z7[Delete temp dir in finally]
    end
    MSI --> P[PackageData]
    ZIP --> P
    P --> UI[MainWindow: four tabs]
```

Nothing in either pipeline executes package content. The MSI path never invokes
`msiexec` and never runs a custom action; the ZIP path extracts files but never runs
one. The `CimipkgVbsDecoder` performs the same decode a cimipkg custom action would
do at install time, but as a string operation with no script host involved.

### The `PackageData` contract

Everything the UI shows is a property on one object:

| Field | Filled by |
|---|---|
| `FilePath`, `FileName`, `Format` | The dispatching service |
| `Metadata` (`BuildInfo`) | YAML, `.nuspec`, or synthesised from MSI properties |
| `RawMetadata` | Verbatim YAML / `.nuspec`, or the synthesised property dump |
| `Files` (`List<FileInfo>`) | MSI `File` table, or the `payload/` scan |
| `Scripts` (`List<ScriptInfo>`) | Script custom actions, or `scripts/` + `tools/` |
| `FileTree` (`List<FileTreeNode>`) | Built from `Files` — one level for MSI, nested for ZIP |
| `IsSigned`, `SignedBy` | A verified MSI Authenticode signature |
| `HasSignatureClaim`, `ClaimedSigner` | An MSI certificate that does not verify, or YAML signature keys |
| `ProductCode`, `UpgradeCode`, `Identifier`, `Architecture`, `FullVersion`, `IsCimipkgMsi` | MSI path only; empty for ZIP packages, and their UI rows collapse |

`IsCimipkgMsi` exists so future format-specific views can key off a known package
shape without breaking third-party MSI support.

## UI structure

The window is its own `DataContext` and implements `INotifyPropertyChanged` by hand;
`RefreshUI()` raises a change notification for every bound property after a load.
Panels and rows hide themselves through `Has*` boolean properties and the
`BoolToVisibilityConverter`, which is why a `.nupkg` shows no MSI Identity panel and a
third-party MSI shows no Identifier row.

Tab indexes matter because the CLI selects tabs by index:

| Index | Tab |
|---|---|
| 0 | Package Info |
| 1 | All Files |
| 2 | All Scripts |
| 3 | Metadata |

Theme is applied by swapping brush resources in the application resource dictionary
and calling `DwmSetWindowAttribute` with `DWMWA_USE_IMMERSIVE_DARK_MODE` for the
title bar. A `DispatcherTimer` re-reads the registry every 2 seconds.

## State on disk

| Path | Lifetime |
|---|---|
| `%APPDATA%\PkgInspector\recent.txt` | Persistent, capped at 20 lines |
| `%TEMP%\pkginspector_<guid>` (inspection) | Deleted when inspection finishes |
| `%TEMP%\pkginspector_<guid>` (Open With, single-file export) | Left behind deliberately |

No registry writes, no logs, no telemetry, no network.

## Known architectural seams

These are structural, not bugs to be worked around in usage:

- **Export and single-file extraction assume ZIP.** `ExportSingleFile` and the
  payload half of `ExportPackageToFolder` both call `ZipFile.OpenRead` on
  `PackageData.FilePath`, which is not a ZIP when the package is an MSI. Script
  export is unaffected because it writes in-memory content.
- **The MSI file tree is intentionally flat.** Resolving real paths needs a
  `Directory` table walk that is not implemented.
- **CLI signature reporting is ZIP-only.** An MSI's signature is verified in the GUI
  only.
- **`-f` navigation is a TODO.** The tab is selected; the file is not located.
- **AvalonEdit is a dependency with no consumer**, so the script pane has no syntax
  highlighting despite the reference.
