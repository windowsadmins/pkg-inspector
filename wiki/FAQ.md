# FAQ

Written for an admin who knows Suspicious Package and is now looking at Windows
installers.

### Is this Suspicious Package for Windows?

It is the same idea — open an installer, read what it will do, without installing it
— applied to Windows Installer packages. It is a much smaller tool than Suspicious
Package, and several things you rely on there are absent: no Quick Look integration,
no receipts, no per-file install paths, no real signature verdict.
[Coming From Suspicious Package](Coming-From-Suspicious-Package) maps it feature by
feature.

### Can it open EXE installers?

No. Inno Setup, NSIS, InstallShield, WiX Burn bundles and self-extracting archives
are all unsupported. Extract the MSI out of the wrapper with the vendor's own
switches, then inspect the extracted MSI — the recipe with the per-wrapper switches
is [here](Recipes#confirm-an-exe-is-a-wrapped-msi-and-extract-it).

### Can it open MSIX or APPX?

No. Those are ZIPs, so the tool will open them without crashing, but it looks for
`payload/`, `build-info.yaml` or a root `.nuspec` and finds none of them, so the
inspection comes back empty. Read `AppxManifest.xml` out of the ZIP directly, or use
`Get-AppxPackage` and `makeappx unpack`.

### Does running it install anything, or run anything from the package?

No. The MSI path opens the database read-only and never invokes `msiexec` or executes
a custom action. The ZIP path extracts files to `%TEMP%` but never runs one. The
cimipkg script readers only decode base64 text, with no script host involved.

The one exception to "nothing from the package affects your machine": the Homepage
row on the Package Info tab is a live hyperlink when the *package* declared an `http`
or `https` URL, and opens your default browser there. Anything else is plain text.
Look before you click.

### Does it need admin rights?

No. The manifest requests `asInvoker`. If you are being prompted to elevate, that is
policy on your machine, not the tool.

### Where do I find the ProductCode?

Package Info tab, MSI Identity panel. It is the braced, hyphenated form straight from
the `Property` table — the same string you pass to `msiexec /x` and the same string
that names the product's key under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`.

### Why does searching the registry for that GUID find nothing?

Because you searched a location that stores GUIDs in *packed* form. Anything under
`Installer\Products`, `Installer\Features` or `Installer\UpgradeCodes` uses a
scrambled 32-character encoding, and Package Inspector does not do that conversion for
you. The exact mapping and a PowerShell function for it are on
[Product Codes and Registry GUIDs](Product-Codes-And-Registry-GUIDs).

### The Scripts tab is empty. Does the package run nothing?

No — that inference is safe on macOS and wrong on Windows. Apart from cimipkg's own
scripts, only VBScript and JScript custom actions are listed. DLL and EXE custom actions, which is how most
commercial installers do their work, are invisible here. Query the full
`CustomAction` table before concluding anything:
[recipe](Recipes#read-what-a-package-runs-before-you-deploy-it).

### It says "Signed". Is the package trustworthy?

For an MSI, "Signed" means Windows accepts the Authenticode signature for that file;
revocation is not looked up. A `.nupkg` or `.pkg` never shows "Signed": "Not verified"
means someone wrote signature keys into a text file inside the archive. A valid
signature says who signed a package, not that what it does is safe. See
[Signatures and Verification](Signatures-And-Verification).

### Does it show file hashes, or verify integrity?

No. There is no hashing anywhere in the codebase. Use `Get-FileHash` and compare
against the vendor's published checksum.

### Why does the Files tab show no folders for an MSI?

The `File` table is listed flat because the `Directory` and `Component` tables are not
walked. That also means no target path for any file. To see the real layout, do an
administrative install to a scratch directory:
[recipe](Recipes#work-out-where-an-msi-actually-installs-its-files).

### How do I tell whether a package installs per-user or per-machine?

It is not a displayed field. Read `ALLUSERS` and `MSIINSTALLPERUSER` off the property
dump on the Metadata tab — `1` is per-machine, absent is per-user, `2` is
context-dependent. Why this matters for SYSTEM-context deployment is on the
[recipe](Recipes#check-whether-a-package-installs-per-user).

### Is there a JSON or CSV output mode?

No. The only machine-oriented output in the CLI is the pipe-separated line from
`-g -q`, and that works on ZIP-based packages only. For automation, read the MSI
database directly with the COM query in
[CLI Reference](CLI-Reference#structured-output) — it is the same `msi.dll` the tool
uses.

### Why does `pkginspector -g` fail on my MSI?

Because `-g` is implemented as a ZIP read of `build-info.yaml`, and an MSI is not a
ZIP. It is a documented limitation, not a misuse. MSI signatures are verified and shown
in the GUI only.

### Can it read a `.mst` transform or a `.msp` patch?

No. Only `.msi`, `.nupkg` and `.pkg`.

### Can I make double-clicking an MSI open Package Inspector instead of installing it?

Nothing in the tool registers a file association, and changing the `.msi` association
machine-wide changes what happens when anyone double-clicks any installer — a
consequential change. A "Send to" shortcut is the safer pattern; the command is on
[Installation](Installation#file-associations).

### Where does it store settings?

`%APPDATA%\PkgInspector\recent.txt` — the recent-packages list, capped at 20 lines —
and nothing else. No registry writes, no logs, no telemetry, no network access.

### There are no log files. How do I diagnose a failure?

By symptom. [Troubleshooting](Troubleshooting) has a symptom index, and the first move
for a package that will not open is always to check its magic bytes, because "an EXE
with an `.msi` name" and "an HTML error page that was saved as a download" account for
most of them.

### Are the downloads signed?

No. The release workflow publishes unsigned binaries and says so in the release
notes. Sign them with your own certificate before deploying to a fleet —
[Installation](Installation#release-binaries-are-unsigned).

### Is there a 32-bit build?

No. Only `win-x64` and `win-arm64` are published.

### What is cimipkg, and do I need it?

cimipkg is a packaging tool that produces MSIs carrying their original
`build-info.yaml` in a `CIMIAN_PKG_BUILD_INFO` property, and their PowerShell scripts
in the `Binary` table (VBScript custom actions in older builds). Package Inspector
detects those and gives you a richer view — the original metadata, and the PowerShell
as readable source. You do not need cimipkg to use it; third-party MSIs inspect
perfectly well without it, just with fewer fields populated.
