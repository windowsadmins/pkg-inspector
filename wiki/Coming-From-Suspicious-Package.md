# Coming From Suspicious Package

Package Inspector is the same idea as **Suspicious Package** (and, for the payload
browsing part, **Pacifist**) pointed at Windows Installer packages: open an
installer, see what it contains and what it will run, decide, close. This page maps
what you are used to onto what is actually here — including the places where the
answer is "not implemented" or "the format does not work that way".

Set expectations first: Suspicious Package is a mature, focused product. Package
Inspector is a much smaller tool. The reading workflow transfers; several of the
deeper features do not.

## Feature map

| Suspicious Package | Package Inspector | Notes |
|---|---|---|
| Package Info tab | **Package Info** tab | Name, version, description, author, license, homepage, signature, install location, file and script counts |
| All Files tab | **All Files** tab | Real directory tree for `.pkg`/`.nupkg`; a flat, path-less list for `.msi` |
| All Scripts tab | **All Scripts** tab | Script custom actions and cimipkg scripts for `.msi`; `scripts/` and `tools/` PowerShell for ZIP packages |
| Quick Look preview of a payload file | Not implemented | "Open With" extracts to `%TEMP%` and hands the file to Notepad, VS Code, PowerShell or PowerShell ISE |
| Component packages list | `-p` flag, which prints a fixed "not applicable" notice | Windows Installer has no equivalent of a flat-package component; the flag exists for CLI parity only |
| Receipts / "is this installed?" | Not implemented | Nothing consults the local machine. Use the registry queries on [Product Codes and Registry GUIDs](Product-Codes-And-Registry-GUIDs#using-it-against-a-real-machine) |
| Install-location prediction per file | Not implemented | The MSI `Directory` table is not walked; use `msiexec /a` ([recipe](Recipes#work-out-where-an-msi-actually-installs-its-files)) |
| Signature validity, with a real verdict | MSI only, without revocation checking | ZIP packages show a claimed signer as **Not verified**. See [Signatures and Verification](Signatures-And-Verification) |
| Notarization / Gatekeeper status | No equivalent exists on Windows | The closest concepts are SmartScreen reputation and WDAC/AppLocker policy, neither of which this tool consults |
| `spkg` command-line tool | `pkginspector` CLI | Much smaller: two output-producing flags, no structured output. [CLI Reference](CLI-Reference) |
| Quick Look plugin in Finder | Not implemented | No shell extension, no preview handler, no file association |
| Distribution / installer-choice scripts | Partially: MSI custom actions | The MSI equivalent of installer conditions is the `Condition`, `LaunchCondition` and sequence tables, which are not read |
| Payload extraction to a folder | **Export...** | Works for ZIP-based packages; [fails for MSI payloads](Troubleshooting#export-fails-on-an-msi) |
| Per-file SHA checksums | Not implemented | No hashing anywhere in the codebase |

## Concept map

Some things do not translate as a feature but as a different idea entirely.

| macOS concept | Windows equivalent | Where you see it |
|---|---|---|
| Package identifier (`com.vendor.app`) | **ProductCode** GUID for the version, **UpgradeCode** GUID for the family | MSI Identity panel. cimipkg MSIs also carry a reverse-DNS-style `Identifier`, which is the closest literal analogue |
| `pkgutil --pkg-info` | Query the `Property` table, or read the Uninstall registry key | [CLI Reference](CLI-Reference#structured-output) |
| `preinstall` / `postinstall` scripts | Custom actions, sequenced into `InstallExecuteSequence` | All Scripts tab, with the caveat below |
| Bill of materials (BOM) | The MSI `File`, `Component` and `Directory` tables | Only `File` is read |
| Flat package (`xar`) | MSI (COM structured storage), or a ZIP for `.nupkg` | [Formats](Formats) |
| Distribution bundle with multiple component packages | A WiX Burn bundle carrying several MSIs | Not readable — extract with `/layout` first ([recipe](Recipes#confirm-an-exe-is-a-wrapped-msi-and-extract-it)) |
| Notarized, signed, and Gatekeeper-approved | Authenticode-signed, timestamped, and permitted by local code-integrity policy | Only the Authenticode signature is checked |
| `/Library` vs `~/Library` install | Per-machine (`ALLUSERS=1`) vs per-user | [Recipe](Recipes#check-whether-a-package-installs-per-user) — this is **not** shown as a field, you read it off the property dump |
| Requires restart flag | `REBOOT`, `ScheduleReboot`, `ForceReboot` properties and actions | Property dump on the Metadata tab. The Restart Action row is populated from packaging metadata only |

## The one habit that must change

On macOS, Suspicious Package's All Scripts tab is close to complete: the scripts a
flat package runs are shell scripts, and they are all there to read. **That
assumption does not hold on Windows.**

An MSI's install-time logic lives in custom actions, and most commercial installers
implement theirs as compiled DLLs or bundled EXEs. Package Inspector lists only
VBScript and JScript custom actions. A serious commercial MSI can show a
completely empty Scripts tab while running a great deal of code.

So the macOS reflex — "scripts tab is empty, this package is inert" — will mislead
you. On Windows the equivalent confidence needs the full `CustomAction` table, which
means the query in
[Recipes](Recipes#read-what-a-package-runs-before-you-deploy-it), or a verbose
`msiexec` log from a disposable machine.

## What Windows gives you that macOS does not

The trade runs both ways. Windows Installer is a database, and that database answers
questions a flat package cannot:

- **UpgradeCode** makes the product family explicit, so you can ask a machine "what
  members of this family are installed" before shipping anything.
- The **property table** is the package's whole configuration surface, visible in one
  place, and it is what you override at the command line with `PROPERTY=value`.
- **Transforms** (`.mst`) let you change a vendor package without repackaging it — a
  capability with no macOS analogue. (Package Inspector does not read them.)
- An **administrative install** (`msiexec /a`) lays out the full payload in its final
  directory structure without installing, which is a cleaner extraction than anything
  on the macOS side.

## Workflow translation

The Suspicious Package habit, rewritten for this tool:

| You used to | Now do |
|---|---|
| Quick Look the `.pkg` in Finder | `pkginspector <path>`, or drag the file onto the window |
| Glance at the signature line | Glance at the badge; for revocation or timestamp detail run `Get-AuthenticodeSignature` |
| Read the identifier and version | Read ProductCode, UpgradeCode and Version from the MSI Identity panel |
| Skim the scripts | Skim the Scripts tab, then query the full `CustomAction` table |
| Check where files land | `msiexec /a` to a scratch directory |
| Check whether it is already installed | Look up the ProductCode under the Uninstall key, or the packed UpgradeCode under `Installer\UpgradeCodes` |
| Save a copy of a payload file | Right-click → Export Item (ZIP packages only) |
