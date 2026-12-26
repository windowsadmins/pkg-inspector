# Troubleshooting

There are no log files. The tool writes nothing to disk except the recent-packages
list, has no verbosity switch, and swallows most non-fatal errors silently by design.
Diagnosis is therefore by symptom, which is what this page is.

## Symptom index

| Symptom | Section |
|---|---|
| `Failed to load package: ...` dialog | [below](#failed-to-load-package) |
| `Failed to export package: ...` on an MSI | [below](#export-fails-on-an-msi) |
| Dragging a file does nothing at all | [below](#drag-and-drop-does-nothing) |
| `Error: No package path specified` | [below](#error-no-package-path-specified) |
| `-g` returns an error on an MSI | [below](#-g-fails-on-an-msi) |
| Scripts tab is empty on a vendor MSI | [below](#scripts-tab-is-empty) |
| Files tab is empty on a `.nupkg` | [below](#files-tab-is-empty-on-a-nupkg) |
| No install path shown for an MSI | [below](#install-location-is-blank) |
| A signed package does not show as Signed | [below](#a-signed-package-does-not-show-as-signed) |
| Metadata tab looks incomplete | [below](#metadata-tab-is-missing-properties) |
| Console window flashes and vanishes | [below](#console-window-flashes-and-vanishes) |
| No CLI output when run from a script | [below](#no-cli-output-in-a-script-or-scheduled-task) |
| Recent packages list is empty every time | [below](#recent-packages-list-does-not-persist) |
| `%TEMP%` filling up | [below](#temp-directories-accumulate) |
| Window opens on the wrong tab every time | [below](#window-always-opens-on-the-scripts-tab) |
| Won't start / blocked by policy | [below](#the-executable-will-not-start) |

---

## Failed to load package

A modal dialog with the underlying exception message. The message text is the useful
part.

| Message contains | Cause | Fix |
|---|---|---|
| `Central Directory corrupt`, `End of Central Directory record could not be found`, `not a valid archive` | The file is not a ZIP. Most often: an EXE installer, or an MSI that reached the ZIP path because its extension is not exactly `.msi` | Rename to `.msi` if it is one; otherwise extract it first — [recipe](Recipes#confirm-an-exe-is-a-wrapped-msi-and-extract-it) |
| `The system cannot open the device or file specified`, `not a valid installation package` | The `.msi` is not a valid MSI database — truncated download, HTML error page saved as `.msi`, or a `.msp` patch renamed | Re-download and compare size; check the magic bytes below |
| `Access to the path ... is denied` | The file is locked or the temp directory is not writable | Copy the package locally first |
| `MSI file not found`, `Package file not found` | The path no longer exists — common from a stale Recent Packages entry | Re-open by path |
| `There is not enough space on the disk` | ZIP extraction to `%TEMP%` needs room for the full expanded package | Free space, or set `TEMP` to a larger volume |

Confirm what the file actually is before anything else:

```powershell
Format-Hex .\suspect.msi -Count 8
```

| First bytes | Format |
|---|---|
| `D0 CF 11 E0 A1 B1 1A E1` | COM structured storage — a real MSI |
| `50 4B 03 04` | ZIP — `.nupkg`, `.pkg`, MSIX, or a renamed archive |
| `4D 5A` | PE executable — an EXE installer, not inspectable here |
| `3C 21 44 4F` (`<!DO`) | An HTML page — your download failed and saved the error page |

---

## Export fails on an MSI

`Failed to export package: ...` appears whenever you export an MSI whose file list is
not empty.

**Cause.** The payload step of the export reopens the source file with
`ZipFile.OpenRead`. An MSI is COM structured storage, not a ZIP, so the open throws
and the whole export aborts — after `package-report.txt` and the metadata file have
already been written into the target folder.

**Consequence.** Check the export folder: the report may in fact be there even though
you saw a failure dialog. What is missing is `payload/` and, because the exception
aborted the method, `scripts/`.

**Workarounds.**

Export each script individually from the Scripts tab context menu — that path writes
in-memory content and works fine for MSIs.

Get the payload with an administrative install instead:

```powershell
msiexec /a .\VendorApp.msi /qb TARGETDIR=C:\extract\VendorApp
```

The same root cause makes **Export Item...** and **Open With** on the Files tab fail
for an MSI. Copy the file name from **Copy Path** and pull it out of the
administrative-install layout instead.

---

## Drag and drop does nothing

No error, no dialog, nothing happens.

**Cause.** The drop handler accepts only `.msi`, `.nupkg` and `.pkg`, compared
case-insensitively on the extension. Anything else is discarded with no feedback.
Only the **first** file of a multi-file drop is considered.

**Fix.** Check the extension. If the file genuinely is an MSI with the wrong
extension, rename it. If it is an EXE or an MSIX, it is not supported — see
[Formats](Formats#formats-that-are-not-supported).

---

## Error: No package path specified

Almost always the `-f` ordering trap:

```powershell
pkginspector -f MyPackage.msi
```

`-f` consumed `MyPackage.msi` as its reveal-file value, leaving no positional
argument. Either drop `-f`, or supply both values:

```powershell
pkginspector -f "app/app.exe" MyPackage.msi
```

The other cause is flags only, with no path at all. Exit code is `1` and the help
text is printed after the error.

---

## `-g` fails on an MSI

```text
Error reading package: End of Central Directory record could not be found.
```

Exit code `1`. This is expected, not a bug in your invocation: `-g` is implemented as
a ZIP read of `build-info.yaml`, so it supports `.nupkg` and `.pkg` only. MSI
signatures are verified and shown in the GUI only.

For a real answer on an MSI:

```powershell
Get-AuthenticodeSignature .\VendorApp.msi | Format-List Status, SignerCertificate, TimeStamperCertificate
```

See [Signatures and Verification](Signatures-And-Verification).

---

## Scripts tab is empty

For a **third-party MSI** this is the expected outcome most of the time, and it does
not mean the package is inert.

Only custom actions whose type has low three bits of `5` (JScript) or `6` (VBScript),
with a `Target` longer than 10 characters, are listed. DLL custom actions, EXE custom
actions, property setters and directory setters are all invisible. Commercial
installers overwhelmingly use DLL and EXE actions.

Enumerate the full table yourself with the query in
[Recipes](Recipes#read-what-a-package-runs-before-you-deploy-it).

For a **cimipkg MSI**, an empty tab means the phases had no author-written script:
cimipkg emits a `# No preinstall scripts` style placeholder for empty phases and the
inspector filters those out of the list. A cimipkg action or package that is not [recognised](Formats#cimipkg-scripts) is listed as **Unrecognised Custom Action** instead of a script.

For a **`.nupkg`**, only `.ps1` files at the top level of `scripts/` and `tools/` are
collected. A Chocolatey package with its logic in a nested directory, or in a `.cmd`,
shows nothing.

---

## Files tab is empty on a `.nupkg`

The ZIP path scans the `payload/` directory and nothing else. Standard NuGet and
Chocolatey packages keep their content in `lib/`, `tools/` and `content/`, so they
have no `payload/` and the tab is empty by construction.

List the archive contents directly:

```powershell
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::OpenRead((Resolve-Path .\VendorApp.nupkg)).Entries |
    Select-Object FullName, Length
```

---

## Install Location is blank

The **Install Location** row is populated from `install_location` in
`build-info.yaml`. A third-party MSI has no such metadata, and the tool does not
derive an install path from the `Directory` table.

Look for `INSTALLDIR`, `INSTALLLOCATION`, `APPDIR` or `TARGETDIR` in the Metadata
tab's property dump, or resolve the real layout with `msiexec /a` —
[recipe](Recipes#work-out-where-an-msi-actually-installs-its-files).

---

## A signed package does not show as Signed

| Package | Why |
|---|---|
| `.nupkg` signed for nuget.org | The `.signature.p7s` entry is never read. Verify with `nuget verify -Signatures` |
| `.pkg` / `.nupkg` showing **Not verified** | Expected: a ZIP package's signature cannot be verified |
| `.pkg` / `.nupkg` showing **Unsigned** | `build-info.yaml` has no `signature:` block and no flat signature keys |
| `.msi` showing **Not verified** | `WinVerifyTrust` rejected it on this machine, for example an untrusted or expired certificate or a changed file. Confirm with `Get-AuthenticodeSignature` |
| `.msi` showing **Unsigned** | No certificate could be read from the file |

An MSI showing **Signed** can still have a revoked certificate, because revocation is
not looked up. Confirm with
`Get-AuthenticodeSignature` before making a trust decision.

---

## Metadata tab is missing properties

For a third-party MSI the Metadata tab is a synthesised property dump, and **every
property whose value is 200 characters or longer is omitted**. Embedded manifests,
license text and long condition strings therefore disappear from that view.

The identity and overview fields are read from the complete property set, so nothing
displayed elsewhere is affected. To see everything, query the table directly —
[CLI Reference](CLI-Reference#structured-output).

---

## Console window flashes and vanishes

You launched a CLI-mode invocation by double-click or from a non-console host. With
no parent console to attach to, the process calls `AllocConsole()`, writes its output
into the new window, and exits — taking the window with it.

Run it from an already-open PowerShell or cmd session, where `AttachConsole` finds a
parent, or capture the output:

```powershell
& pkginspector -g -q .\VendorApp.nupkg | Tee-Object -FilePath .\sig.txt
```

---

## No CLI output in a script or scheduled task

The binary is built as `WinExe`, and reaches the console through
`AttachConsole(ATTACH_PARENT_PROCESS)`. In a session with no console — a scheduled
task, a service, some CI agents — there is nothing to attach to and the allocated
console is not connected to your redirected pipe, so captured stdout can come back
empty.

Redirect through a shell that owns a console:

```powershell
cmd /c "pkginspector -g -q VendorApp.nupkg > out.txt 2>&1"
```

Given the CLI's very small output surface, the more robust answer for automation is
to skip it and read the package directly — see
[CLI Reference](CLI-Reference#structured-output).

---

## Recent packages list does not persist

The list is `%APPDATA%\PkgInspector\recent.txt`, and every read and write failure is
swallowed silently.

| Check | Command |
|---|---|
| Does the file exist? | `Test-Path "$env:APPDATA\PkgInspector\recent.txt"` |
| Is the directory writable? | `New-Item -ItemType File "$env:APPDATA\PkgInspector\writetest" -Force` |
| Is `%APPDATA%` redirected to an unavailable share? | `$env:APPDATA` |

A roaming-profile redirection to an offline file server is the usual cause on a
managed desktop. Nothing else in the tool depends on this path.

---

## Temp directories accumulate

`%TEMP%\pkginspector_<guid>` directories are created for three purposes. The
inspection one is deleted in a `finally` block; the ones created for **Open With** and
for **single-file export** are deliberately left behind, because an external editor
still has the file open.

Clean them up when they bother you:

```powershell
Get-ChildItem $env:TEMP -Directory -Filter 'pkginspector_*' |
    Where-Object LastWriteTime -lt (Get-Date).AddDays(-1) |
    Remove-Item -Recurse -Force
```

Note that these directories contain extracted package payload, which for an untrusted
package means untrusted files sitting in your temp directory.

---

## Window always opens on the Scripts tab

`PKGINSPECTOR_REVEAL_SCRIPTS` is still set in your shell — probably from an earlier
`pkginspector -s`, or from setting it by hand.

```powershell
Remove-Item Env:\PKGINSPECTOR_REVEAL_SCRIPTS, Env:\PKGINSPECTOR_REVEAL_FILE -ErrorAction SilentlyContinue
```

---

## The executable will not start

Release binaries are **unsigned**, which matters on a locked-down machine.

| Check | Command |
|---|---|
| Mark of the web from the download | `Get-Item .\pkginspector.exe -Stream Zone.Identifier` → `Unblock-File .\pkginspector.exe` |
| Architecture mismatch | An ARM64 build will not run on x64. Match the ZIP to the machine |
| WDAC or AppLocker block | Look for Event ID 8028/8029 in `Microsoft-Windows-CodeIntegrity/Operational`, and 8004 in `Microsoft-Windows-AppLocker/EXE and DLL` |
| SmartScreen | The unsigned-binary prompt. Sign it with your own certificate — [Installation](Installation#release-binaries-are-unsigned) |

The application requests `asInvoker` and never elevates, so an elevation prompt or an
access-denied on startup points at policy, not at the tool.

## When you are stuck

Reduce to the smallest reproducible case: which file, which format, which invocation.
Then confirm the file's magic bytes, confirm `msiexec` can at least open it
(`msiexec /i <path> /qn /l*vx C:\t.log` on a disposable machine), and check whether
the same question can be answered with the COM query in
[CLI Reference](CLI-Reference#structured-output). Report bugs at
[the issue tracker](https://github.com/windowsadmins/pkg-inspector/issues) with the
package format, the exact message, and whether the same file opens in another MSI
tool.
