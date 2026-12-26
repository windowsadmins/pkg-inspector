# Formats

Package Inspector recognises three container formats. The dispatch is a file
extension test in `MainWindow.LoadPackage`: `.msi` goes to `MsiInspectorService`,
**everything else** goes to `PackageInspectorService`, which treats the file as a ZIP.

| Extension | Service | Container | Status |
|---|---|---|---|
| `.msi` | `MsiInspectorService` | COM structured storage, read through `msi.dll` | Primary |
| `.nupkg` | `PackageInspectorService` | ZIP | Secondary |
| `.pkg` | `PackageInspectorService` | ZIP (legacy cimipkg layout) | Deprecated, still readable |

There is no content sniffing. A file named `.msi` that is not an MSI throws; a file
with any other extension is opened as a ZIP and fails if it is not one.

---

## MSI (Windows Installer)

### What the format is

An MSI is not an archive — it is a relational database in a COM structured-storage
file. Tables hold the product identity, the properties the installer engine
evaluates, the component and file inventory, the install sequences, and the custom
actions. The payload itself is either inside embedded CAB streams or beside the MSI
as external CABs.

Package Inspector opens the database read-only through a small built-in `msi.dll`
interop class (`Services/Msi/MsiDatabase.cs`,
`MsiDatabase.OpenReadOnly(path)`). No extraction happens, `msiexec`
is never invoked, and the WiX toolset does not need to be installed. Nothing in the
package is executed.

### What is read from the MSI

| Source | Query / API | Used for |
|---|---|---|
| `Property` table | `` SELECT `Property`, `Value` FROM `Property` `` | All metadata and identity fields below |
| Summary Information stream | `MsiDatabase.GetSummaryTemplate()` | Architecture |
| `File` table | `` SELECT `File`, `FileName`, `FileSize`, `Component_` FROM `File` `` | Payload file list and sizes |
| `CustomAction` table | `` SELECT `Action`, `Type`, `Target`, `Source` FROM `CustomAction` `` | The Scripts tab |
| `Binary` table | `` SELECT `Data` FROM `Binary` WHERE `Name` = ? `` | Scripts of current cimipkg packages |
| The file on disk | `X509Certificate2.CreateFromSignedFile`, `WinVerifyTrust` | Authenticode signer and verification |

Every table read is guarded by a `db.TableExists(...)` check, so an MSI with no
`File` table or no `CustomAction` table inspects cleanly with those views empty.

### Identity fields

These are the fields the **MSI Identity** panel binds, and the ones a deployment
engineer actually needs. All come from the `Property` table except architecture.

| Field | Property | Why it matters |
|---|---|---|
| Product Code | `ProductCode` | The GUID that identifies *this exact product version* to the installer engine. It is the uninstall key, the `msiexec /x` argument, and the thing a detection rule pins. It changes on most vendor version bumps. |
| Upgrade Code | `UpgradeCode` | The GUID that stays stable across versions of the same product family. Major-upgrade logic and family-wide detection key off this. A missing or reused `UpgradeCode` is a real deployment hazard. |
| Identifier | `CIMIAN_PKG_IDENTIFIER` | Present only on cimipkg-built MSIs. Falls back to `product.identifier` from the embedded YAML on older builds. |
| Full Version | `CIMIAN_PKG_FULL_VERSION` | Present only on cimipkg-built MSIs. Shown only when it differs from the displayed version — see [the version note](#the-two-version-fields). |
| Architecture | Summary Info `Template` | `x64`, `arm64` or `x86`. Determines which machines the package can even be offered to. |
| Category | `category` in the embedded YAML | cimipkg packages only. |

The panel hides any row whose value is empty, so a third-party MSI with no cimipkg
properties still shows ProductCode, UpgradeCode and Architecture and nothing else.

Architecture is derived from the Summary Information `Template` field, whose format
is `Platform;LanguageID` (`x64;1033`, `Intel;1033`, `Arm64;1033`). The mapping is a
substring test, case-insensitive:

| `Template` contains | Reported as |
|---|---|
| `x64` | `x64` |
| `Arm64` | `arm64` |
| `Intel` | `x86` |
| none of the above | blank, row hidden |

The `LanguageID` half of `Template` is not surfaced anywhere, so a multi-language or
language-transform MSI shows no language information.

### The two version fields

The version shown in **Package Overview** is `ProductVersion` for a third-party MSI.
Windows Installer only compares the first three parts of `ProductVersion`, and the
fourth part is ignored for version-comparison purposes — a real trap when a vendor
encodes their build number there. For a cimipkg MSI, the overview version comes from
the embedded `build-info.yaml` (`product.version`), and `CIMIAN_PKG_FULL_VERSION`
carries the untruncated original. The **Full Version** row appears only when those
two strings differ, so seeing it means the MSI's 3-part version is a lossy rendering
of the real one.

### Metadata for a cimipkg MSI versus a third-party MSI

The two paths diverge in `LoadMsiMetadata`:

**cimipkg MSI** — detected by the presence of a non-empty `CIMIAN_PKG_BUILD_INFO`
property. That property holds the original `build-info.yaml`, base64-encoded (older
builds hold it as plain YAML). The decoded document becomes
the **Metadata** tab content and is deserialised through the same YAML path the
`.nupkg` inspector uses, so the structured fields match. If the YAML is malformed
the deserialisation failure is swallowed and the inspector falls back to Property
table values, then backfills any field the YAML left blank:

| Overview field | Fallback property |
|---|---|
| Name | `ProductName`, else the file name without extension |
| Version | `CIMIAN_PKG_FULL_VERSION`, else `ProductVersion`, else `Unknown` |
| Author | `Manufacturer`, else `Unknown` |
| Description | `ARPCOMMENTS`, else `Cimian MSI package` |

**Third-party MSI** — the **Metadata** tab shows a synthesised dump of the Property
table instead: a `# MSI Property Table` header line followed by `Key: Value` lines
sorted by key. **Any property whose value is 200 characters or longer is omitted
from that dump.** This is a display filter, not a parse failure: long properties
such as embedded manifests or license text are simply not shown. The identity fields
and the overview fields are read from the full property set and are unaffected.

The full `build-info.yaml` schema that a cimipkg MSI can carry is on
[Configuration](Configuration#build-infoyaml-schema).

### The file list, and what it does not tell you

The `File` table is read into a flat list. Each MSI `FileName` is stored as
`ShortName|LongName`; the inspector splits on `|` and keeps the long name. A
`FileName` with no `|` (short name only) is used as-is.

The resulting tree is **one level deep**: a single root node named `Files` with every
file as a direct child, sorted by name. This is a genuine limitation and worth
stating plainly:

- The `Directory` table is not walked, so there is **no target path** for any file.
  You see `app.exe` and `1.2 MB`, not `C:\Program Files\Vendor\App\app.exe`.
- The `Component` table is not read, so you cannot see which component a file belongs
  to, its keypath, its condition, or its install scope.
- `FileSize` is the value declared in the table, not a measurement of the CAB stream.
- Duplicate long names from different directories appear as separate sibling nodes
  with no way to tell them apart.

If you need the resolved install paths, that requires a `Directory` table walk which
this tool does not perform. See
[Recipes](Recipes#work-out-where-an-msi-actually-installs-its-files).

### Custom actions and the Scripts tab

Every row of `CustomAction` is examined. Apart from the
[cimipkg script actions](#cimipkg-scripts), a row is shown only if **both** of these
hold:

- The low three bits of the `Type` value are `5` (JScript) or `6` (VBScript) —
  `(actionType & 0x07)`. This deliberately catches the whole family of script action
  types regardless of the source and scheduling bits above them: inline script,
  script from a property, and the various synchronous/asynchronous and
  ignore-return-code variants all reduce to the same low bits.
- The `Target` column is longer than 10 characters.

Everything else is skipped. That means **you will not see**: DLL custom actions
(types 1 and 17), EXE custom actions (types 2, 18, 34, 50), property and directory
set actions (types 35 and 51), or nested-install actions. A package whose dangerous
behaviour lives in a compiled custom-action DLL will show an empty or misleadingly
short Scripts tab. Treat the Scripts tab as "the scripts that are readable", never
as "everything this package runs".

For the actions that do qualify, the `Target` column text is displayed. Action naming:

| Action name contains | Shown as |
|---|---|
| `Preinstall` | Pre-Install Action |
| `Postinstall` | Post-Install Action |
| `Uninstall` | Uninstall Action |
| anything else | Custom Action |

with the relative path rendered as `CustomAction/<ActionName>`.

### cimipkg scripts

Current cimipkg keeps each PowerShell script, base64-encoded, in a `Binary` table row
named after the EXE custom action that runs it (`CimianPreinstall`,
`CimianPostinstall`, `CimianUninstall`). The inspector shows that row as the script
only when the action's type, source and command line are exactly what cimipkg writes,
and the MSI holds only the tables, custom actions and searches cimipkg writes, with
plain folder values. The script is shown with the action's real Type, Source and
Target above it.

An action with one of those names that does not pass is listed as **Unrecognised
Custom Action**, with its Type, Source, Target and what the source resolves to. A
package whose `msi_properties` sets one of the script runtime properties is listed
this way, and so is output from a cimipkg that writes a table or action the inspector
does not know.

Recognition is best-effort for well-formed packages, not a defence against a
deliberately crafted MSI: sequence numbers, conditions, the `Upgrade` and payload
tables and embedded streams are not checked, and neither are transforms or properties
passed to `msiexec`. To read the raw tables, use an MSI table editor such as Orca.

Older cimipkg builds emit each script as an inline VBScript custom action carrying it
as chunked base64. `CimipkgVbsDecoder.TryDecode` reverses that offline:

1. Match every `b64 = b64 & "<chunk>"` line with a whitespace-tolerant regex over the
   base64 alphabet.
2. Concatenate the chunks and base64-decode.
3. Strip a leading UTF-8 BOM if present.

Anything that fails returns `null` and the raw `Target` is shown instead. The decoded
script is shown, not the whole VBScript, so other code in the same action is not
shown. Nothing is executed at any point.

Recognised and decoded scripts are named to match the `.pkg` layout:

| Custom action | Script name | Type label | Path shown |
|---|---|---|---|
| `CimianPreinstall` | `preinstall.ps1` | Pre-Install Script | `scripts/preinstall.ps1` |
| `CimianPostinstall` | `postinstall.ps1` | Post-Install Script | `scripts/postinstall.ps1` |
| `CimianUninstall` | `uninstall.ps1` | Uninstall Script | `scripts/uninstall.ps1` |
| anything else | `<ActionName>.ps1` | PowerShell Script | `scripts/<ActionName>.ps1` |

Decoded scripts that turn out to be cimipkg's own placeholder stub are dropped from
the list entirely. The stub shape matched is a single line beginning `# No ` and
ending ` scripts` with no newline in it — for example `# No preinstall scripts`. The
custom action still exists in the MSI sequence tables; it just has nothing worth
reading, so an empty Scripts tab on a cimipkg MSI means "no author-written scripts",
not "no custom actions".
### MSI caveats summary

- No target-path resolution, no `Directory`/`Component` data.
- Only script custom actions and cimipkg's own scripts are visible; other DLL and EXE
  actions are invisible.
- Property values of 200+ characters are omitted from the Metadata tab dump.
- The signature check does not look up certificate revocation. See
  [Signatures and Verification](Signatures-And-Verification).
- **Export and "Open With" on payload files do not work for an MSI.** Both paths
  reopen the source file as a ZIP, which an MSI is not. See
  [Troubleshooting](Troubleshooting#export-fails-on-an-msi).
- `pkginspector -g` does not work on an MSI either, for the same reason
  ([CLI Reference](CLI-Reference#-g----show-signature)).
- Transforms (`.mst`), patches (`.msp`) and external CABs are not read.
- The Summary Information stream is read for `Template` only; author, subject, word
  count, schema version and package code are not surfaced.

---

## nupkg (NuGet / Chocolatey)

### What the format is

A `.nupkg` is a ZIP with a `.nuspec` XML manifest at the root. Chocolatey packages
are `.nupkg` files whose install logic lives in `tools\chocolateyInstall.ps1`.

### How it is read

The whole archive is extracted to `%TEMP%\pkginspector_<guid>`, inspected from disk,
and the temp directory is deleted in a `finally` block. Extraction is the reason a
very large `.nupkg` takes a moment to open and briefly doubles its size on disk.

### Metadata

`build-info.yaml` at the archive root takes precedence if present. Otherwise the
first `*.nuspec` in the **root of the archive only** (`TopDirectoryOnly`) is parsed
with `XDocument`, honouring the document's default namespace:

| `.nuspec` element | Overview field |
|---|---|
| `metadata/id` | Name |
| `metadata/version` | Version |
| `metadata/description` | Description |
| `metadata/authors` | Author |
| `metadata/license`, else `metadata/licenseUrl` | License |
| `metadata/projectUrl` | Homepage |

`Target` is set to `/` and `Restart Action` to `None` for every `.nuspec` package —
those are hard-coded defaults, not values read from the package. If no
`build-info.yaml` and no root `.nuspec` are found, the Metadata tab reads
`No metadata file found` and the overview falls back to the file name.

Not read from the `.nuspec`: `dependencies`, `tags`, `owners`, `copyright`,
`releaseNotes`, `repository`, framework assemblies, or the `files` manifest. The
Dependencies panel is driven by the `dependencies` list in `build-info.yaml` only,
so it is always empty for a plain NuGet package.

### Files

Only the `payload/` directory is scanned, recursively. **A `.nupkg` with no
`payload/` directory shows an empty Files tab** — which is every standard NuGet and
Chocolatey package, since their content lives in `lib/`, `tools/` and `content/`.
The Files tab is really a cimipkg-layout feature that `.nupkg` inherits.

Directories are recorded as tree nodes, sizes come from the extracted files on disk,
and unreadable subdirectories are skipped silently.

### Scripts

`*.ps1` files are collected from two directories, **top level only**, in this order:

| Directory | Purpose |
|---|---|
| `scripts/` | cimipkg layout |
| `tools/` | Chocolatey compatibility |

Script type labels are assigned from the file name, case-insensitively:

| File name | Label |
|---|---|
| `preinstall.ps1` | Pre-Install Script |
| `postinstall.ps1` | Post-Install Script |
| `chocolateybeforeinstall.ps1` | Chocolatey Pre-Install Script |
| `chocolateyinstall.ps1` | Chocolatey Install Script |
| `chocolateyuninstall.ps1` | Chocolatey Uninstall Script |
| anything else `.ps1` | PowerShell Script |

Only `.ps1` is collected. `.cmd`, `.bat`, `.vbs`, `.psm1` and `.exe` helpers in those
directories are not shown, and nothing in a nested subdirectory is shown.

### Signature

For ZIP-based packages the signature is read from the YAML metadata text, not from
the archive, and cannot be verified:

| In `build-info.yaml` | Effect |
|---|---|
| `signature:` block with `certificate.subject` | **Not verified**, claimed signer shown |
| `certificate_subject:` | **Not verified**, claimed signer shown |
| `signed_at:` or `certificate_hash:` | **Not verified** |

A real NuGet signature (`.signature.p7s` inside the package) is **not** read,
verified or even noticed. A properly signed package from nuget.org will display as
**Unsigned** here. Verify those with `nuget verify -Signatures` instead.

### nupkg caveats summary

- Full extraction to `%TEMP%` on every open.
- Files tab is empty unless the package uses a `payload/` directory.
- `.nuspec` dependencies, tags and framework data are not read.
- NuGet cryptographic signatures are ignored entirely.
- Scripts are `.ps1` only, top level of `scripts/` and `tools/` only.

---

## pkg (legacy cimipkg ZIP)

### What the format is

A stop-gap ZIP layout used while cimipkg was being taught to emit real MSIs. It is
deprecated: new packages should be MSIs. Package Inspector keeps reading it so
existing archives stay openable.

```text
package.pkg
├── payload/
├── scripts/
│   ├── preinstall.ps1
│   └── postinstall.ps1
└── build-info.yaml
```

### How it is read

Identical to `.nupkg` — same service, same extraction, same file and script scan.
The only practical difference is that a `.pkg` actually has the `payload/` and
`scripts/` directories that path was written for, and carries `build-info.yaml`
rather than a `.nuspec`.

### Deprecation surface

`.pkg` is no longer advertised, but every entry point still opens it:

| Entry point | Accepts `.pkg`? |
|---|---|
| Welcome screen file dialog filter | No — the filter is `*.msi;*.nupkg`. Switch to "All Files" to pick one. |
| Drag and drop onto the window | Yes, explicitly allowed for back-compatibility |
| Drag and drop onto the welcome screen | Yes, same |
| Command-line path | Yes |
| Recent Packages list | Yes |
| `pkginspector -g` | Yes — this is the one format the CLI signature flag was written for |

---

## Formats that are not supported

None of these are parsed. There is no partial support, no "best effort" read, and no
plan documented in the repository for adding them.

| Format | What happens if you try | What to use instead |
|---|---|---|
| MSIX / APPX / MSIXBUNDLE | Opened as a ZIP (they are ZIPs), so it will not crash — but no `payload/`, no `build-info.yaml` and no `.nuspec`, so you get an empty inspection | `Get-AppxPackage`, `makeappx unpack`, or read `AppxManifest.xml` from the ZIP directly |
| EXE bundle — Inno Setup | Not a ZIP, not an MSI: the ZIP open throws and the GUI shows "Failed to load package" | `innounp`, or `setup.exe /?` for the switch list |
| EXE bundle — NSIS | Same | 7-Zip can list and extract most NSIS installers |
| EXE bundle — InstallShield | Same | `setup.exe /a` administrative extract, or `/s /extract_all` |
| EXE bundle — WiX Burn | Same | `dark.exe` from the WiX toolset, or `setup.exe /layout <dir>` — see [the recipe](Recipes#confirm-an-exe-is-a-wrapped-msi-and-extract-it) |
| Self-extracting ZIP EXE | May open as a ZIP if the archive is at the end and the ZIP reader tolerates the stub, but nothing useful is extracted | 7-Zip |
| `.cab` | Not handled | `expand.exe`, 7-Zip |
| `.msp` (patch), `.mst` (transform) | Not handled | `msiexec /p` with logging; WiX `torch`/`dark` |
| `.appinstaller`, `.msixbundle` manifests | Not handled | Read the XML directly |

The practical consequence for an EXE installer is on
[Recipes](Recipes#confirm-an-exe-is-a-wrapped-msi-and-extract-it): extract the MSI
out of the wrapper with the vendor's own switches first, then inspect the extracted
MSI with Package Inspector.
