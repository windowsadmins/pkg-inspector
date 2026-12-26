# Recipes

Practical tasks, each ending in a decision you can act on. Where Package Inspector
cannot do the whole job on its own, the recipe says so and gives the companion
command.

- [Find the ProductCode before pinning a detection rule](#find-the-productcode-before-pinning-a-detection-rule)
- [Confirm an EXE is a wrapped MSI and extract it](#confirm-an-exe-is-a-wrapped-msi-and-extract-it)
- [Check whether a package installs per-user](#check-whether-a-package-installs-per-user)
- [Compare two versions of a vendor installer](#compare-two-versions-of-a-vendor-installer)
- [Read what a package runs before you deploy it](#read-what-a-package-runs-before-you-deploy-it)
- [Work out where an MSI actually installs its files](#work-out-where-an-msi-actually-installs-its-files)
- [Find the unsigned package in a download folder](#find-the-unsigned-package-in-a-download-folder)
- [Decide whether a new build is an upgrade or a reinstall](#decide-whether-a-new-build-is-an-upgrade-or-a-reinstall)
- [Get an inspection artefact onto a change ticket](#get-an-inspection-artefact-onto-a-change-ticket)
- [Recover the PowerShell out of a cimipkg MSI](#recover-the-powershell-out-of-a-cimipkg-msi)
- [Triage a package that will not open](#triage-a-package-that-will-not-open)

---

## Find the ProductCode before pinning a detection rule

**Goal:** a detection rule that reports "installed" when the product is installed and
"not installed" when it is not — including after the next vendor update.

Open the package and read the MSI Identity panel:

```powershell
pkginspector .\VendorApp-2026.1.msi
```

Record **ProductCode**, **UpgradeCode** and **Version**. Then choose the rule shape
deliberately:

| Rule keyed on | Detects | Breaks when |
|---|---|---|
| ProductCode | This exact version | The vendor bumps the ProductCode — a fresh "not installed" and an install loop |
| UpgradeCode | Any version of the family | Never, if the vendor is disciplined — but it cannot tell versions apart |
| File version of the keypath binary | The version actually on disk | The vendor ships a binary whose FileVersion does not track the product version |
| Uninstall registry key + `DisplayVersion` | Version with a floor comparison | Per-user installs live under `HKCU`, so an `HKLM`-only rule misses them |

The uninstall key for an MSI-installed product **is** its ProductCode, braced and
hyphenated exactly as shown:

```powershell
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}' |
    Select-Object DisplayName, DisplayVersion, InstallDate
```

If your rule instead searches `HKLM\SOFTWARE\Classes\Installer\Products`, the key
name there is the **packed** GUID, not this one — convert it first with the function
on [Product Codes and Registry GUIDs](Product-Codes-And-Registry-GUIDs#converting-in-powershell).
Pasting the braced form into a packed-GUID location is the classic way a correct
reading becomes a broken rule.

Verify the rule against a machine that genuinely has the product before shipping it.

---

## Confirm an EXE is a wrapped MSI and extract it

**Goal:** vendor ships `Setup.exe`; you want the MSI inside so you can inspect and
deploy it properly.

Package Inspector cannot open an EXE — see
[Formats](Formats#formats-that-are-not-supported). The job is: identify the wrapper,
make it lay out its payload, then inspect the extracted MSI.

Identify the wrapper family first:

```powershell
Get-ChildItem .\Setup.exe | Select-Object -ExpandProperty VersionInfo | Format-List *
```

`FileDescription`, `ProductName` and `CompanyName` usually name the wrapper. Failing
that, look for its signature strings:

```powershell
Select-String -Path .\Setup.exe -Pattern 'Inno Setup', 'Nullsoft', 'InstallShield', 'WixBundle' -Encoding ascii -AllMatches |
    Select-Object -ExpandProperty Pattern -Unique
```

Then use the wrapper's own extraction switch:

| Wrapper | Extract with |
|---|---|
| WiX Burn bundle | `Setup.exe /layout C:\extract` |
| InstallShield | `Setup.exe /a` (administrative install) or `Setup.exe /s /extract_all:C:\extract` |
| Inno Setup | `innounp -x Setup.exe` (third-party tool; Inno has no built-in extract switch) |
| NSIS | 7-Zip: `7z x Setup.exe -oC:\extract` |
| Self-extracting ZIP/CAB | 7-Zip, or `expand.exe` for a CAB |
| Unknown MSI wrapper | Run it, and while the dialog is open grab the staged MSI from `%TEMP%` or `%WINDIR%\Installer` |

A universally applicable trick when the switch is unknown: many wrappers stage the
real MSI into `%TEMP%` during the first dialog. Start the installer, do not click
Next, and look:

```powershell
Get-ChildItem $env:TEMP -Recurse -Filter *.msi -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 5 FullName, Length, LastWriteTime
```

Copy the MSI out, cancel the installer, and inspect the copy:

```powershell
pkginspector C:\extract\VendorApp.msi
```

Now you have the ProductCode, the UpgradeCode and the property list, and you can
decide whether to deploy the MSI directly or keep the wrapper for its bootstrapping
behaviour. If the bundle installs prerequisites, deploying the inner MSI alone will
skip them — check the bundle's layout directory for the other MSIs it carries.

---

## Check whether a package installs per-user

**Goal:** know whether this package lands in `HKLM`/`Program Files` for all users, or
in `HKCU`/`%LOCALAPPDATA%` for whoever runs it. This determines whether it can deploy
as SYSTEM at all.

Open the package and go to the **Metadata** tab. For a third-party MSI that tab is
the property-table dump. Look for these:

| Property | Value | Means |
|---|---|---|
| `ALLUSERS` | `1` | Per-machine install |
| `ALLUSERS` | `2` | Per-machine if elevated, per-user otherwise — context-dependent, the ambiguous case |
| `ALLUSERS` | empty or absent | Per-user install |
| `MSIINSTALLPERUSER` | `1` | Per-user, in combination with `ALLUSERS=2` |
| `Privileged` | referenced in conditions | The package cares about elevation |
| `ARPSYSTEMCOMPONENT` | `1` | Hidden from Programs and Features regardless of scope |
| `InstallScope` in the Summary Info `Word Count` | — | Not surfaced by this tool |

If the Metadata tab is showing a truncated view, remember that **property values 200
characters or longer are omitted from that dump** — an unusual place for `ALLUSERS`
to hide, but worth knowing before you conclude a property is absent.

For a decisive answer, query the property directly rather than reading the dump:

```powershell
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @('.\VendorApp.msi', 0))
$query = 'SELECT `Value` FROM `Property` WHERE `Property` = ''ALLUSERS'''
$view = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($query))
$view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null)
$rec = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)
if ($rec) { $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 1) } else { '(not set)' }
```

The deployment consequence: a per-user MSI installed by a management agent running as
SYSTEM installs into the SYSTEM profile, where no user will ever see it, while your
detection rule looking at `HKLM` may or may not find it. That is the failure mode
this check exists to prevent. A per-user package needs a user-context delivery
mechanism, not a machine-context one.

Cross-check the payload too: a package whose file list is full of paths destined for
`AppData` is per-user regardless of what `ALLUSERS` says.

---

## Compare two versions of a vendor installer

**Goal:** understand what changed between `VendorApp-2026.1.msi` and
`VendorApp-2026.2.msi` before you push the new one.

Open each one and export a report:

```powershell
pkginspector .\VendorApp-2026.1.msi
```

Use **Export...** and save to a folder; repeat for the second package. Then diff the
two reports:

```powershell
Compare-Object (Get-Content .\VendorApp-2026.1\package-report.txt) (Get-Content .\VendorApp-2026.2\package-report.txt)
```

The report contains the overview, the full file list with sizes, every readable
script in full, and the raw metadata, so a single diff covers all of it.

What to look for, in priority order:

| Change | Why it matters |
|---|---|
| UpgradeCode differs | The new version will install **alongside** the old one, not over it. This is a vendor bug and changes your whole deployment plan. |
| ProductCode identical, version bumped | `msiexec /i` is a reinstall, not an upgrade — and a ProductCode-based detection rule cannot tell the versions apart. |
| ProductCode differs, UpgradeCode same | Normal. A major upgrade will work. |
| First three parts of `ProductVersion` unchanged | The engine sees no version change; a major upgrade will not trigger even though the file is new. |
| Architecture changed | An x86→x64 move usually means a different install directory and a side-by-side install, not an upgrade. |
| New or changed custom actions | Something new runs at install time. Read it. |
| Files disappeared | Check that nothing you depend on (a CLI helper, a plugin host) was dropped. |

Remember the export limitation: **exporting a payload from an MSI fails**, so the
report for an MSI contains the file *list* but the export folder will have no
`payload/` directory. That is fine for a diff — the list is what you are comparing.

For a quick identity-only comparison without opening the GUI twice, read both
Property tables in one go with the COM query from
[CLI Reference](CLI-Reference#structured-output) and compare `ProductCode`,
`UpgradeCode` and `ProductVersion`.

---

## Read what a package runs before you deploy it

**Goal:** the "what will this actually do to my machines" question — the reason
Suspicious Package exists.

```powershell
pkginspector -s .\VendorApp.msi
```

That opens directly on the **All Scripts** tab. Read every entry.

Then read this paragraph, because it is the most important caveat on the whole wiki:
for a third-party MSI the Scripts tab shows **only VBScript and JScript custom actions**. Custom
actions implemented as a DLL or an EXE — which is how most commercial installers do
their real work — are not listed. An empty Scripts tab means nothing was found that
this tool can read.

To see the complete custom-action inventory, including the ones the GUI hides, query
the `CustomAction` table yourself:

```powershell
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @('.\VendorApp.msi', 0))
$query = 'SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction`'
$view = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($query))
$view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null)
while ($rec = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)) {
    [pscustomobject]@{
        Action = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 1)
        Type   = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 2)
        Source = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 3)
        Target = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 4)
    }
}
```

Reading the `Type` column: the low three bits give the action kind — `1` DLL in the
binary table, `2` EXE in the binary table, `5` JScript, `6` VBScript, `3` fileset,
`7` directory-relative EXE. Higher bits carry scheduling, deferral, impersonation and
return-code handling. A **deferred, no-impersonate** custom action runs as SYSTEM
during the install transaction; those are the ones to scrutinise hardest.

The last resort, when the custom actions are opaque, is a verbose log from a test
install on a disposable machine:

```powershell
msiexec /i .\VendorApp.msi /qn /l*vx C:\install.log
```

Then search the log for `Doing action:` and `Executing op:` to see the real sequence.

---

## Work out where an MSI actually installs its files

**Goal:** the absolute paths, which Package Inspector's flat file list does not give
you.

The Files tab lists file names and sizes from the `File` table with no directory
context, because the `Directory` and `Component` tables are not walked. To resolve
real paths, do an administrative install, which lays the payload out on disk in its
final directory structure without installing anything:

```powershell
msiexec /a .\VendorApp.msi /qb TARGETDIR=C:\extract\VendorApp
```

Then look at what landed:

```powershell
Get-ChildItem C:\extract\VendorApp -Recurse -File | Select-Object FullName, Length
```

An administrative install runs the package's `AdminExecuteSequence`, which is short
and normally harmless, but it is still executing part of the installer — use a
disposable machine if the package is untrusted.

The install root for the package as configured is often visible without any of that:
check `INSTALLDIR`, `INSTALLLOCATION`, `APPDIR`, `TARGETDIR` and `ProgramFilesFolder`
in the Metadata tab's property dump. For a cimipkg MSI, the **Install Location** row
on the Package Info tab has it directly, from `install_location` in the embedded
`build-info.yaml`.

---

## Find the unsigned package in a download folder

**Goal:** spot the odd one out in a batch of vendor downloads.

For MSIs, run the verifier directly, which covers a whole folder at once:

```powershell
Get-ChildItem *.msi | ForEach-Object {
    $s = Get-AuthenticodeSignature $_.FullName
    [pscustomobject]@{ Name = $_.Name; Status = $s.Status; Signer = $s.SignerCertificate.Subject }
} | Sort-Object Status
```

For ZIP-based packages, `-g -q` reads the packaging system's own signing claim:

```powershell
Get-ChildItem *.nupkg | Where-Object { (& pkginspector -g -q $_.FullName) -notlike 'Unverified|*' }
```

That second command lists the packages that do not even claim a signer. Be clear about
which question each answers: the first is cryptographic, the second is a label the
build system wrote. See
[Signatures and Verification](Signatures-And-Verification).

---

## Decide whether a new build is an upgrade or a reinstall

**Goal:** you have a new build from a vendor and need to know what `msiexec /i` will
do to a machine that already has the previous one.

Read three values from each package in the MSI Identity panel and apply this table:

| UpgradeCode | ProductCode | First 3 parts of ProductVersion | Result of installing the new one |
|---|---|---|---|
| same | different | increased | Major upgrade — old version removed, new one installed. The normal case. |
| same | different | unchanged | The `Upgrade` table's version range usually will not match, so you may get a **side-by-side install** of two products with the same name. |
| same | same | increased | Minor upgrade at best; plain `/i` is treated as a reinstall and may not update files. Needs `REINSTALL=ALL REINSTALLMODE=vomus`. |
| same | same | unchanged | Pure reinstall. Nothing changes. If the binary genuinely differs, your detection rule cannot see it. |
| different | different | any | Two unrelated products as far as the engine is concerned. Both installed, both in Programs and Features. |

The fourth part of `ProductVersion` never participates in that comparison — a vendor
who only bumps the fourth part has, from the engine's point of view, shipped the same
version.

---

## Get an inspection artefact onto a change ticket

**Goal:** evidence that the package was reviewed, in a form a reviewer can read.

Open the package, click **Export...**, choose a folder. You get
`<Name>-<Version>\package-report.txt` containing the overview, installation details,
dependencies, the full file list with sizes, every readable script in full, and the
raw metadata.

Attach that file. It is plain text, it diffs cleanly against the report for the
previous version, and it captures the script content as it was at review time.

For an MSI, expect the export to fail with `Failed to export package` when the file
list is non-empty ([why](Troubleshooting#export-fails-on-an-msi)). The dialog
reports a failure, but `package-report.txt` is already in the export folder. Export
scripts individually from the Scripts tab.

---

## Recover the PowerShell out of a cimipkg MSI

**Goal:** you need the actual `postinstall.ps1` from a built MSI — to review it, to
diff it against source, or to reuse it.

```powershell
pkginspector -s .\SomeApp.msi
```

If the MSI was built by cimipkg, the Scripts tab shows the PowerShell itself: read
from the `Binary` table, or decoded from the VBScript wrapper of an older build.
Right-click the script → **Export Script...** → save as `.ps1`. The exported file is
the content from memory, so script export works even though payload export does not.

An entry typed **Unrecognised Custom Action** means the action or the package differs
from what cimipkg writes, so its script is not shown. If the tab is empty, the package
is not a cimipkg build or no phase has an author-written script. See
[Formats](Formats#cimipkg-scripts).

---

## Triage a package that will not open

Work down this list:

| Check | Command |
|---|---|
| Is it actually the format its extension claims? | `Get-Content .\file.msi -Encoding Byte -TotalCount 8` — an MSI begins `D0 CF 11 E0 A1 B1 1A E1`; a ZIP begins `50 4B 03 04` |
| Is it truncated? | Compare `Length` against the vendor's published size |
| Is it an EXE with a renamed extension? | An EXE begins `4D 5A` (`MZ`) |
| Is it blocked by mark-of-the-web? | `Get-Item .\file.msi -Stream Zone.Identifier` |
| Does the MSI open at all? | `msiexec /i .\file.msi /qn /l*vx C:\t.log` on a disposable machine, then read the log's first error |

Full symptom table on [Troubleshooting](Troubleshooting).
