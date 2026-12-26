# Package Inspector

Package Inspector (`pkginspector`) opens a Windows installer and shows you what is
inside it — metadata, payload file list, embedded install scripts, MSI identity
(ProductCode, UpgradeCode, identifier, architecture) and Authenticode signature —
**without installing it and without running anything the package contains**.

If you have used **Suspicious Package** on macOS, this is the same idea pointed at
Windows Installer packages: double-click a package, read it, decide whether it is
safe and correct to deploy, and close it again. See
[Coming From Suspicious Package](Coming-From-Suspicious-Package) for a
feature-by-feature map.

One executable serves both a WPF GUI and a small CLI. Which mode you get is decided
by the arguments you pass — see [Mode detection](CLI-Reference#mode-detection).

## What it can open

| Extension | How it is read | Page |
|---|---|---|
| `.msi` | Directly through `msi.dll` via built-in interop — no extraction, no `msiexec`, no WiX toolchain | [Formats](Formats#msi-windows-installer) |
| `.nupkg` | Opened as a ZIP; `.nuspec` metadata, `payload/` tree, `scripts/` and `tools/` PowerShell | [Formats](Formats#nupkg-nuget--chocolatey) |
| `.pkg` | Legacy cimipkg ZIP layout, same code path as `.nupkg`, kept for back-compatibility | [Formats](Formats#pkg-legacy-cimipkg-zip) |

Nothing else is supported. MSIX/APPX, EXE bundles (Inno Setup, NSIS, InstallShield,
WiX Burn), CAB and self-extracting archives are **not** parsed — the reasons and the
workarounds are in [Formats](Formats#formats-that-are-not-supported).

## Quick start

Download `pkginspector-x64.zip` (or `pkginspector-arm64.zip`) from the
[releases page](https://github.com/windowsadmins/pkg-inspector/releases), extract
`pkginspector.exe` somewhere on your `PATH`, then open a package:

```powershell
pkginspector .\SomeVendorApp.msi
```

The window opens on the **Package Info** tab with the MSI identity panel filled in.
Full install detail is on [Installation](Installation).

To jump straight to the embedded scripts of a package:

```powershell
pkginspector -s .\SomeVendorApp.msi
```

To see the whole flag set:

```powershell
pkginspector --help
```

## What it does not do

Stated up front, because these are the assumptions most likely to bite you:

- **It does not check certificate revocation.** **Signed** means Windows accepts an
  MSI's Authenticode signature; a ZIP package's signature is only a claim, shown as
  **Not verified**.
  See [Signatures and Verification](Signatures-And-Verification).
- **It computes no hashes.** There is no SHA-256 display, no hash comparison, no
  file-integrity check anywhere in the code.
- **It does not resolve MSI target paths.** The MSI `File` table is listed as a flat
  list of long file names. The `Directory` and `Component` tables are not walked, so
  the tool cannot tell you the absolute install path of an individual file.
- **It does not decompile custom-action DLLs or EXEs.** Only inline script custom
  actions are shown, and only their raw text.
- **It does not report install scope.** Per-user versus per-machine is not surfaced
  as a field; you read it off the property list yourself
  ([recipe](Recipes#check-whether-a-package-installs-per-user)).

## Pages

| Page | What is on it |
|---|---|
| [Installation](Installation) | Supported Windows versions, ZIP install, build-from-source, verification, uninstall |
| [Usage](Usage) | The GUI: every tab, every context menu, the inspection workflow, export |
| [CLI Reference](CLI-Reference) | Every flag, argument, output format and exit code |
| [Formats](Formats) | One section per format: what it is, what is extracted, caveats |
| [Recipes](Recipes) | Practical tasks — detection rules, wrapped MSIs, per-user checks, version diffs |
| [Product Codes and Registry GUIDs](Product-Codes-And-Registry-GUIDs) | Why the GUID in the package is not the GUID in the registry, and the exact mapping |
| [Signatures and Verification](Signatures-And-Verification) | What the signature badge does and does not prove |
| [Coming From Suspicious Package](Coming-From-Suspicious-Package) | Mapping from the macOS tools |
| [Configuration](Configuration) | Every file, environment variable and registry key the code reads |
| [Architecture](Architecture) | Components, inspection pipeline, where state lives |
| [Troubleshooting](Troubleshooting) | Symptom → cause → fix |
| [Development](Development) | Repo layout, build, CI, cutting a release |
| [FAQ](FAQ) | Questions a Windows admin arriving from macOS asks |

## License

MIT. See the [repository](https://github.com/windowsadmins/pkg-inspector).
