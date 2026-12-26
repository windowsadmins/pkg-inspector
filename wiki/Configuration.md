# Configuration

Package Inspector has no configuration file, no settings dialog and no policy
surface. It reads exactly four things from its environment, and it writes exactly
one. Everything else on this page is *package-side* configuration — the schema of the
metadata it reads out of a package.

## Runtime inputs

### Environment variables

| Variable | Values | Read by | Effect |
|---|---|---|---|
| `PKGINSPECTOR_REVEAL_SCRIPTS` | any non-empty string | `MainWindow.HandleCommandLineArgs` at window load | Selects the **All Scripts** tab (index 2) after the package loads |
| `PKGINSPECTOR_REVEAL_FILE` | a path string | same | Selects the **All Files** tab (index 1). The path value itself is **not** used — navigating to the named file is a documented TODO in the source |
| `PATH` | — | `PopulateOpenWithMenu` | Searched for `notepad.exe`, `powershell.exe` and `wt.exe` when building the "Open With" submenu |

`PKGINSPECTOR_REVEAL_SCRIPTS` is checked before `PKGINSPECTOR_REVEAL_FILE`, so if
both are set the Scripts tab wins.

Normally these are set for you by the CLI: `pkginspector -s <pkg>` sets
`PKGINSPECTOR_REVEAL_SCRIPTS` and launches a second process which inherits it. Set
them yourself only if you are launching the GUI some other way — and clear them
afterwards, or every launch from that shell lands on the same tab.

```powershell
$env:PKGINSPECTOR_REVEAL_SCRIPTS = 'true'
pkginspector .\VendorApp.msi
```

```powershell
Remove-Item Env:\PKGINSPECTOR_REVEAL_SCRIPTS
```

### Registry

One key is read, for theme only. Nothing is ever written to the registry.

| Key | Value | Type | Effect |
|---|---|---|---|
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` | `AppsUseLightTheme` | `REG_DWORD` | `0` selects the dark palette and the immersive dark title bar; anything else, or a failed read, selects light |

It is read at startup and polled every 2 seconds thereafter, so changing the Windows
app theme retints the window without restarting it. There is no override.

### Command-line arguments

See [CLI Reference](CLI-Reference). The first non-flag argument is the package path;
in GUI mode the window reads `Environment.GetCommandLineArgs()[1]` directly, so a
single path argument is all it looks at.

## State written

### Recent packages list

| Path | Format | Cap |
|---|---|---|
| `%APPDATA%\PkgInspector\recent.txt` | One absolute package path per line, most recent first | 20 entries |

Written after every successful package load. Deduplicated case-insensitively — a
re-opened package moves to the top rather than appearing twice. Entries whose file no
longer exists are filtered out at load time and removed permanently when clicked.
Read and write failures are swallowed silently, so a read-only or missing `%APPDATA%`
simply means no recent list.

Delete the file to clear it:

```powershell
Remove-Item "$env:APPDATA\PkgInspector\recent.txt" -ErrorAction SilentlyContinue
```

To seed the list for a kiosk or a shared inspection workstation, write the file
directly — one absolute path per line, most recent first:

```powershell
New-Item -ItemType Directory -Path "$env:APPDATA\PkgInspector" -Force | Out-Null
Set-Content -Path "$env:APPDATA\PkgInspector\recent.txt" -Value @(
    '\\fileserver\share\packages\VendorApp-2026.2.msi'
    '\\fileserver\share\packages\VendorApp-2026.1.msi'
)
```

### Temporary directories

| Path | Created for | Cleaned up |
|---|---|---|
| `%TEMP%\pkginspector_<guid>` | Extracting a `.nupkg` / `.pkg` for inspection | Yes — deleted in a `finally` block when inspection completes |
| `%TEMP%\pkginspector_<guid>` | "Open With" on a file or script | **No** — left for the external editor to read |
| `%TEMP%\pkginspector_<guid>` | Single-file export staging | **No** |

Nothing else is written anywhere. No logs, no crash dumps, no telemetry, no network
access of any kind. The only outbound action the tool ever takes is
`Process.Start` on the Homepage hyperlink, which opens your default browser at the
`http` or `https` URL the *package* declared — the one place where package content influences what
happens on your machine, and a reason to look at that URL before clicking it.

## Package-side configuration: `build-info.yaml`

`build-info.yaml` is the packaging tool's manifest. Package Inspector reads it from
three places:

| Format | Location |
|---|---|
| `.msi` (cimipkg-built) | The `CIMIAN_PKG_BUILD_INFO` property in the MSI `Property` table, base64-encoded (plain YAML in older builds) |
| `.pkg` | The `build-info.yaml` entry at the archive root |
| `.nupkg` | The `build-info.yaml` entry at the archive root, if present; otherwise the root `.nuspec` is used instead |

Parsing uses YamlDotNet with an underscored naming convention and
`IgnoreUnmatchedProperties`, so unknown keys are ignored rather than causing a
failure, and a malformed document degrades to the fallback metadata path instead of
failing the inspection.

### `build-info.yaml` schema

Top-level keys the model defines:

| Key | Type | Default | Surfaced as |
|---|---|---|---|
| `name` | string | empty | Overview Name |
| `version` | string | empty | Overview Version |
| `description` | string | empty | Overview Description |
| `author` | string | empty | Overview Author |
| `license` | string | empty | Overview License |
| `homepage` | string | empty | Overview Homepage, a link when it is an `http` or `https` URL |
| `dependencies` | list of strings | empty | Dependencies panel — the panel is hidden when empty |
| `target` | string | `/` | Overview Target (report only) |
| `install_location` | string | empty | Installation Details → Install Location |
| `restart_action` | string | `None` | Installation Details → Restart Action |
| `product` | mapping | none | See the product block below |
| `install_arguments` | string | none | Parsed, not displayed |
| `valid_exit_codes` | string | none | Parsed, not displayed |
| `uninstall_arguments` | string | none | Parsed, not displayed |
| `software_detection` | string | none | Parsed, not displayed |
| `postinstall_action` | string | none | Parsed, not displayed |
| `signing_certificate` | string | none | Parsed, not displayed |
| `signing_thumbprint` | string | none | Parsed, not displayed |
| `minimum_os_version` | string | none | Parsed, not displayed |
| `category` | string | none | MSI Identity → Category |
| `icon` | string | none | Parsed, not displayed |
| `blocking_applications` | list of strings | none | Parsed, not displayed |
| `upgrade_code` | string | none | Parsed, not displayed — the displayed Upgrade Code comes from the MSI `Property` table |
| `msi_properties` | map of string to string | none | Parsed, not displayed |

"Parsed, not displayed" means the field is deserialised into the model but no view
binds it. It is still visible verbatim on the **Metadata** tab, which shows the raw
document.

### The `product` block

| Key | Surfaced as |
|---|---|
| `identifier` | MSI Identity → Identifier, when `CIMIAN_PKG_IDENTIFIER` is absent |
| `version` | Overview Version, when the top-level `version` is empty |
| `name` | Overview Name, when the top-level `name` is empty |
| `developer` | Overview Author, when the top-level `author` is empty |
| `description` | Overview Description, when the top-level `description` is empty |
| `installer_type` | Parsed, not displayed |
| `url` | Overview Homepage, when the top-level `homepage` is empty |
| `copyright` | Parsed, not displayed |
| `license` | Overview License, when the top-level `license` is empty |
| `tags` | Parsed, not displayed |

The nested block is merged **up** into the top-level fields only where the top-level
value is empty, so a document that sets both keeps the top-level one.

### Signature keys

These are read for ZIP-based packages. They drive the signature badge and the `-g`
output, and none of them is verified against anything:

| Key | Effect |
|---|---|
| `signature.certificate.subject` | Claimed signer |
| `signature.certificate.thumbprint` | Printed by `-g` as "certificate hash" |
| `signature.timestamp` | Printed by `-g` as "signed at" |
| `certificate_subject` | Older flat form of the claimed signer |
| `signed_at`, `certificate_hash` | Older flat forms; on their own they mark the package **Not verified** in the GUI only |

See [Signatures and Verification](Signatures-And-Verification).

### Worked example

A complete `build-info.yaml` exercising the fields that actually reach the UI:

```yaml
product:
  identifier: com.example.tools.SampleApp
  name: Sample App
  version: 2026.04.11.0930
  developer: Example Publisher
  description: Sample application used to demonstrate package metadata.
  url: https://example.com/sampleapp
  copyright: Copyright (c) 2026 Example Publisher
  license: MIT
  tags:
    - tools
    - sample
name: Sample App
version: 2026.04.11.0930
description: Sample application used to demonstrate package metadata.
author: Example Publisher
license: MIT
homepage: https://example.com/sampleapp
category: Utilities
install_location: 'C:\Program Files\SampleApp'
restart_action: None
minimum_os_version: '10.0.19041'
dependencies:
  - Microsoft.VCRedist.2015plus
blocking_applications:
  - sampleapp.exe
valid_exit_codes: '0,3010'
install_arguments: /quiet /norestart
uninstall_arguments: /quiet
upgrade_code: '{11112222-3333-4444-5555-666677778888}'
msi_properties:
  ALLUSERS: '1'
  REBOOT: ReallySuppress
signing_certificate: Example Publisher Code Signing
```

Loading a package carrying that document shows Name, Version, Description, Author,
License and Homepage in the overview; `C:\Program Files\SampleApp` and `None` in
Installation Details; (MSI only) `Utilities` in MSI Identity; `Microsoft.VCRedist.2015plus` in
Dependencies; and the whole document verbatim on the Metadata tab.

## Build-time configuration: `.env`

`build.ps1` loads a `.env` file from the repository root if one exists, setting each
`NAME=value` line as a process environment variable. This affects **building** the
tool, never running it.

| Variable | Used for |
|---|---|
| `CERTIFICATE_THUMBPRINT` | Signs with this certificate when `-CertificateThumbprint` is not given |
| `BUILD_VERSION` | Version to build when `-Version` is not given |
| `PREFERRED_CERT_SUBJECT` | Certificate auto-selection prefers a certificate whose subject contains this string |
| `PACKAGE_ID_PREFIX` | Prefix of the MSI's package identifier; `com.github.windowsadmins` when unset |

`.env` is git-ignored. The `-CertificateThumbprint` and `-Version` parameters of
`build.ps1` win over it. Details on [Development](Development#code-signing).
