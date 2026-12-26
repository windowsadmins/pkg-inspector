# CLI Reference

`pkginspector.exe` is a single binary that runs as either a WPF application or a
console tool. Argument parsing lives in `App.xaml.cs` (`OnStartup` and
`RunCliMode`); everything on this page is that code.

The CLI is deliberately small. It is not a package-dumping tool: two flags produce
console output, the rest hand off to the GUI. If you want machine-readable package
data, read [Structured output](#structured-output) before designing around it.

## Synopsis

```text
pkginspector [options] [package-file]
```

## Mode detection

The binary chooses its mode from the argument list, before any WPF window is
created:

| Arguments | Mode |
|---|---|
| None | GUI, welcome screen |
| A single path, no flags | GUI, package loaded |
| Any argument beginning with `-` or `--` | CLI |
| The bare word `help` (case-insensitive) | CLI |

The flag test is a prefix test on `-`, not a known-flag lookup. Any argument
starting with a hyphen puts the process into CLI mode, including one that is not a
recognised flag — an unrecognised flag is then silently ignored by the parse loop.

When CLI mode is entered the process attaches to the parent console with
`AttachConsole(ATTACH_PARENT_PROCESS)`, and allocates a new console with
`AllocConsole()` if there is no parent console to attach to. That is why launching
`pkginspector -g ...` by double-click flashes a console window: it allocated one.

## Options

| Short | Long | Argument | Effect |
|---|---|---|---|
| `-f` | `--reveal-file` | `<path>` | Launch the GUI with the package loaded and switch to the **All Files** tab. Navigation to `<path>` inside the package is **not implemented** — the tab selection is all that happens. |
| `-s` | `--reveal-scripts` | — | Launch the GUI with the package loaded and switch to the **All Scripts** tab. |
| `-g` | `--show-signature` | — | Print signature metadata to the console. ZIP-based packages only — see [`-g` in detail](#-g----show-signature). |
| `-p` | `--show-component-packages` | — | Print the fixed "no component packages" notice. See [`-p` in detail](#-p----show-component-packages). |
| `-q` | `--quiet` | — | Minimal, pipe-friendly output. Modifies `-g` and `-p`; has no effect on the GUI-launching flags. |
| `-h` | `--help` | — | Print usage and exit 0. `help` as a bare word does the same. |

There is no `--version`, no `--json`, no `--output`, no `--recursive` and no
subcommand. Do not infer any flag that is not in this table.

### Positional argument

Any argument that does not begin with `-` and is not consumed as the value of `-f`
is taken as the package path. If more than one such argument is given, **the last
one wins** — earlier ones are silently overwritten. The path is resolved to an
absolute path with `Path.GetFullPath` before use.

### Flag ordering trap

`-f` consumes the *next* argument as its value, whatever that argument is. So this
is wrong and produces "No package path specified":

```powershell
pkginspector -f MyPackage.msi
```

`MyPackage.msi` became the reveal-file value and no package path was left. Put the
package path after the `-f` value:

```powershell
pkginspector -f "Program Files/VendorApp/app.exe" MyPackage.msi
```

### Action precedence

When several action flags are given, exactly one action runs, in this order:

1. `-g` / `--show-signature`
2. `-p` / `--show-component-packages`
3. Launch the GUI (with `-f` / `-s` applied)

So `pkginspector -g -s pkg.nupkg` prints signature information and never opens a
window.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Action completed. Also returned for `--help`, for `-p` on any input, and for `-g` when the package contains no `build-info.yaml`. |
| `1` | No package path was given; or the path does not exist; or the archive could not be read (for example `-g` against an MSI); or any unhandled exception during the action. |

There are no other exit codes. In particular there is **no distinct exit code for
"unsigned"** — `-g` on an unsigned package exits `0` and says so on stdout. Any
script that branches on signing status must parse the output, not the exit code.

GUI-launching invocations return `0` as soon as the child process has been started.
That return says nothing about whether the package loaded successfully; a package
that fails to parse raises a modal error dialog in the child process long after the
parent has exited.

Errors are written to **stderr**; all normal output goes to stdout.

## `-g` / `--show-signature`

This flag opens the package **as a ZIP archive**, looks for a top-level
`build-info.yaml` entry, and reads the signature it claims. Nothing is verified.

| Key in `build-info.yaml` | Reported as |
|---|---|
| `signature.certificate.subject`, or the older flat `certificate_subject` | Claimed signer — without it the package is reported as not signed |
| `signature.timestamp`, or `signed_at` | Signing timestamp |
| `signature.certificate.thumbprint`, or `certificate_hash` | Certificate hash |

Because the implementation is a ZIP read, `-g` works on `.nupkg` and legacy `.pkg`
and **fails on `.msi`** — an MSI is a COM structured-storage file, not a ZIP, so the
archive open throws and the command exits `1` with an error on stderr. MSI
Authenticode signatures are visible in the GUI only. This is the single largest gap
in the CLI; see [Signatures and Verification](Signatures-And-Verification).

### Output, normal mode

An archive that claims a signature:

```text
Signature information for "VendorApp.nupkg"
   summary                 : NOT VERIFIED - package claims to be signed by "CN=Example Publisher, O=Example Org, C=CA"
   signed at               : 2026-04-11T10:22:31Z
   certificate hash        : 1423F241DFF85AD2C8F31DBD70FB597DAC85BA4B
```

The `signed at` and `certificate hash` lines are printed only when those keys are
present. An archive with no claimed signer:

```text
Package "VendorApp.nupkg" is not signed
```

An archive with no `build-info.yaml` at all — note this is not an error, and the
message is printed regardless of `-q`:

```text
No signature information found (no build-info.yaml)
```

### Output, quiet mode

With `-q`, one line, pipe-separated, no header. With a claimed signer:

```text
Unverified|CN=Example Publisher, O=Example Org, C=CA|2026-04-11T10:22:31Z|1423F241DFF85AD2C8F31DBD70FB597DAC85BA4B
```

Fields are, in order: literal `Unverified`, certificate subject, timestamp,
certificate hash. The last two are emitted as empty strings when absent, so the
line always has four fields and three separators. A `|` inside a value is written as
`\u007C` and control characters as `\uXXXX`. **The subject itself commonly
contains commas**, so split on `|`, never on `,`.

Unsigned, quiet:

```text
Unsigned
```

### Parsing it in PowerShell

```powershell
$result = & pkginspector -g -q .\VendorApp.nupkg
if ($result -like 'Unverified|*') {
    $parts = $result -split '\|'
    [pscustomobject]@{
        Subject         = $parts[1]
        SignedAt        = $parts[2]
        CertificateHash = $parts[3]
    }
}
```

## `-p` / `--show-component-packages`

Included for command-line parity with Suspicious Package's component-package
listing. It performs no inspection at all: it prints a fixed notice and returns `0`
for any input, including an MSI, and prints nothing under `-q`.

```text
Package "VendorApp.nupkg" does not contain component packages
(Component packages are not applicable to .pkg format)
```

Windows Installer has no concept equivalent to a macOS flat-package component
package, so there is nothing for this flag to enumerate. It is not a stub for MSI
`Component` table listing and does not read the `Component` table.

## `-f` and `-s` — launching the GUI

These flags do not inspect anything in the console process. They set two environment
variables and start a **second copy** of the executable with only the package path
as its argument, then return `0` immediately.

| Environment variable | Set when | Read by |
|---|---|---|
| `PKGINSPECTOR_REVEAL_FILE` | `-f <path>` was given | `MainWindow.HandleCommandLineArgs` — selects tab index 1 (All Files) |
| `PKGINSPECTOR_REVEAL_SCRIPTS` | `-s` was given | `MainWindow.HandleCommandLineArgs` — selects tab index 2 (All Scripts) |

`PKGINSPECTOR_REVEAL_SCRIPTS` is checked first, so `-f ... -s` lands on the Scripts
tab and the file value is ignored.

Because the variables are set in the launching process and inherited by the child,
setting them yourself before a plain GUI launch has the same effect:

```powershell
$env:PKGINSPECTOR_REVEAL_SCRIPTS = 'true'
pkginspector .\VendorApp.msi
```

Remember to clear them afterwards in a long-lived shell, or every subsequent launch
from that shell opens on the Scripts tab.

## Structured output

There is none. No JSON, no CSV, no XML. The only machine-oriented output in the
whole CLI is the `-g -q` pipe-separated line described above, and it covers
ZIP-based packages only.

If you need MSI facts in a script — ProductCode, UpgradeCode, properties, file
lists — do not shell out to `pkginspector`. Read the MSI database directly; the same
`msi.dll` the tool uses is scriptable from PowerShell through COM, and the queries
are the ones listed in [Formats](Formats#what-is-read-from-the-msi):

```powershell
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @('.\VendorApp.msi', 0))
$query = 'SELECT `Property`, `Value` FROM `Property`'
$view = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($query))
$view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null)
while ($rec = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)) {
    '{0} = {1}' -f $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 1),
                    $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, 2)
}
```

Use Package Inspector for the human read of a package, and that query for the
automated one. [Recipes](Recipes) pairs them for each common task.

## Full help text

The exact text printed by `--help`:

```text
pkginspector - Package Inspector

Usage: pkginspector [options] [package-file]

Without arguments or flags: Opens GUI
With package file only:     Opens GUI with package loaded
With flags:                 Runs in CLI mode

Options:
  -f, --reveal-file <path>      Open package and navigate to specified file
  -s, --reveal-scripts          Open package and show Scripts tab
  -g, --show-signature          Show package signature information (CLI)
  -p, --show-component-packages List component packages (CLI)
  -q, --quiet                   Minimal output for scripting
  -h, --help                    Show this help message

Examples:
  pkginspector                               # Open GUI
  pkginspector MyPackage.pkg                 # Open package in GUI
  pkginspector -s MyPackage.pkg              # Open and show scripts
  pkginspector -f /Apps MyPackage.pkg        # Open and navigate to folder
  pkginspector -g MyPackage.pkg              # Show signature info (CLI)
  pkginspector -p MyPackage.pkg              # List component packages (CLI)
```

The examples in that help text still use `.pkg`, which is the deprecated format.
`.msi` is the primary format — see [Formats](Formats).

## Examples

Open a vendor MSI in the GUI:

```powershell
pkginspector .\VendorApp-2026.1.msi
```

Open it directly on the scripts view, to read custom actions before deploying:

```powershell
pkginspector -s .\VendorApp-2026.1.msi
```

Check the signature block of every NuGet package in a directory:

```powershell
Get-ChildItem *.nupkg | ForEach-Object { "$($_.Name): $(& pkginspector -g -q $_.FullName)" }
```

Collect the ones that claim no signer:

```powershell
Get-ChildItem *.nupkg | Where-Object { (& pkginspector -g -q $_.FullName) -notlike 'Unverified|*' }
```
