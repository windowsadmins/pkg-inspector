# Usage — the GUI

The window is a single-window, four-tab reader. There is no menu bar, no toolbar
beyond two buttons, and no keyboard shortcuts are bound. Everything is on this page.

## Opening a package

| Method | Notes |
|---|---|
| Welcome screen → **Choose Package** | File dialog filtered to `Package Files (*.msi;*.nupkg)`. Switch the dialog to "All Files" to pick a legacy `.pkg`. |
| Drag and drop onto the window | Accepts `.msi`, `.nupkg` and `.pkg`. Only the **first** dropped file is opened; the rest are ignored. Anything with another extension is silently ignored — no error, nothing happens. |
| Command line | `pkginspector <path>`. See [CLI Reference](CLI-Reference). |
| Recent Packages list on the welcome screen | Single click opens. A path that no longer exists raises a "File Not Found" dialog and is removed from the list. |

While a package is loading the cursor becomes a wait cursor. A `.msi` opens in place;
a `.nupkg` or `.pkg` is fully extracted to `%TEMP%` first, so a large archive takes
proportionally longer.

If parsing fails you get a modal `Failed to load package: <message>` dialog and the
window stays where it was. Common causes are in
[Troubleshooting](Troubleshooting#failed-to-load-package).

## The header bar

| Control | Behaviour |
|---|---|
| `◀` button | Returns to the welcome screen and clears the loaded package. There is no forward button and no history. |
| Package name | The resolved metadata name, not the file name. |
| Signature badge | `Signed`, `Not verified` or `Unsigned`. Read [what this badge means](Signatures-And-Verification). |
| File name | The package file name, under the package name. |
| **Export...** | Exports the whole package — see [Export](#export). |

The badge, name and Export button are hidden while the welcome screen is showing.

## Tab 1 — Package Info

Two to four panels, top to bottom.

**Package Overview**

| Row | Source |
|---|---|
| Name | Metadata name, falling back to the file name |
| Version | Metadata version |
| Description | Metadata description |
| Author | Metadata author / `Manufacturer` / `.nuspec` authors |
| License | Metadata license |
| Homepage | Metadata homepage; an `http` or `https` URL is a link that opens in the default browser, anything else is plain text |
| Signature | `Signed`, `Not verified` or `Unsigned`, plus the signer or claimed signer |

**Installation Details**

| Row | Source |
|---|---|
| Install Location | `install_location` from `build-info.yaml`. **Blank for a third-party MSI** — it is not derived from the `Directory` table. |
| Restart Action | `restart_action` from `build-info.yaml`, defaulting to `None` |
| File Count | Number of entries in the file list |
| Script Count | Number of entries in the script list |

**MSI Identity** — shown only when at least one of its rows has a value, so it is
absent for `.nupkg` and `.pkg`:

| Row | Property |
|---|---|
| Identifier | `CIMIAN_PKG_IDENTIFIER`, or `product.identifier` from embedded YAML |
| Full Version | `CIMIAN_PKG_FULL_VERSION`, shown only when it differs from the displayed Version |
| Architecture | Derived from the Summary Information `Template` field |
| Product Code | `ProductCode` |
| Upgrade Code | `UpgradeCode` |
| Category | `category` from embedded YAML |

Rows with empty values collapse individually, so a third-party MSI typically shows
just Architecture, Product Code and Upgrade Code. What each field is for, and the
registry-encoding trap, are on
[Product Codes and Registry GUIDs](Product-Codes-And-Registry-GUIDs).

**Dependencies** — shown only when `build-info.yaml` declared a non-empty
`dependencies` list. NuGet `.nuspec` dependencies do not populate this.

There is no copy button on this tab. To get a ProductCode onto the clipboard, select
the text in the row.

## Tab 2 — All Files

A tree view with a `N files in payload` count above it. Folders auto-expand after
load — the expansion runs three times on a delay to work around WPF container
generation, so on a large package the tree may visibly finish expanding a beat after
it appears.

What the tree contains depends on the format:

| Format | Tree |
|---|---|
| `.msi` | A single root node `Files` with every `File` table row as a flat child. No directory structure, no target paths. |
| `.pkg` / `.nupkg` | Root node `payload` with the real directory structure beneath it, from the `payload/` directory only. |

Right-clicking a node selects it and offers:

| Menu item | Behaviour |
|---|---|
| **Export Item...** | Save dialog, then extracts that one file. **ZIP-based packages only** — fails on an MSI. |
| **Open With** ▸ | Extracts the file to a temp directory and opens it in the chosen application. The submenu is built at right-click time from Notepad, VS Code, PowerShell and PowerShell ISE, listing only those found on disk or on `PATH`. |
| **Copy Path** | Copies the node's path within the package to the clipboard. Files only; folders have no stored path. |

## Tab 3 — All Scripts

A list of scripts on the left, the selected script's content on the right in a
read-only text box. The first script is selected automatically when a package loads.
The header above the content shows the script name and its type label.

What appears here:

| Format | Contents |
|---|---|
| cimipkg `.msi` | PowerShell from the `Binary` table (or decoded from VBScript in older builds), named `preinstall.ps1` / `postinstall.ps1` / `uninstall.ps1`. Placeholder stubs are omitted. An action that is not [recognised](Formats#cimipkg-scripts) is listed as it is. |
| third-party `.msi` | `Target` text of VBScript and JScript custom actions only. DLL and EXE custom actions are **not listed**. |
| `.pkg` / `.nupkg` | `*.ps1` from the top level of `scripts/` and `tools/` |

The consequence for a third-party MSI is worth repeating: an empty Scripts tab does
**not** mean the package runs nothing. It means the package runs nothing this tool
can read. See [Formats](Formats#custom-actions-and-the-scripts-tab).

Right-click on the script list:

| Menu item | Behaviour |
|---|---|
| **Export Script...** | Save dialog defaulting to `.ps1`; writes the displayed content. Works for every format, including MSI, because the content is already in memory. |
| **Open With** ▸ | Writes the script to a temp file and opens it. Adds Windows Terminal to the application list for scripts. |
| **Copy Script Path** | Copies the script's path within the package. |

The content pane is a plain read-only text box. Despite AvalonEdit being referenced
by the project, the script view in the shipped XAML is a `TextBox` — treat "syntax
highlighting" as not present in the script pane.

## Tab 4 — Metadata

The raw metadata text, read-only.

| Format | What you see |
|---|---|
| cimipkg `.msi` | The original `build-info.yaml`, decoded from the `CIMIAN_PKG_BUILD_INFO` property |
| third-party `.msi` | A synthesised `# MSI Property Table` dump, `Key: Value`, sorted by key, **with every value 200 characters or longer omitted** |
| `.pkg` | `build-info.yaml` verbatim |
| `.nupkg` | The `.nuspec` XML verbatim, or `build-info.yaml` if the package has one |
| anything with neither | `No metadata file found` |

For a third-party MSI this tab is the fastest way to see the whole property set —
`ALLUSERS`, `MSIINSTALLPERUSER`, `ARPNOREMOVE`, `REBOOT`, `SecureCustomProperties`
and so on. What to look for is on
[Recipes](Recipes#check-whether-a-package-installs-per-user).

## Export

The **Export...** button in the header writes a folder named
`<PackageName>-<Version>` (with invalid filename characters stripped) inside the
folder you choose, then opens it in Explorer.

| Item | Written when |
|---|---|
| `package-report.txt` | Always |
| `build-info.yaml` | When raw metadata exists and is not the "No metadata file found" placeholder. For a third-party MSI this file therefore contains the property-table dump, not YAML. |
| `payload/` | When the package has files **and** the package is a ZIP. Entries are pulled from `payload/<relative path>` inside the archive. |
| `scripts/` | When the package has scripts. Contents are the in-memory script text, so decoded cimipkg PowerShell is written as `.ps1`. |

`package-report.txt` is a plain-text report containing the overview, installation
details, dependencies, the full file list with sizes, every script in full, and the
raw metadata. It is the artefact to attach to a change ticket. (The report writer
also has a Markdown branch, selected by a `.md` extension, but the Export button
always passes `.txt`.)

**Export of an MSI with a non-empty file list fails** with
`Failed to export package: ...` because the payload step reopens the source file as a
ZIP. Export the scripts individually from the Scripts tab instead — see
[Troubleshooting](Troubleshooting#export-fails-on-an-msi).

## Theme

The window follows the Windows app theme automatically. It reads
`HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` →
`AppsUseLightTheme` at startup and re-checks it every 2 seconds, switching the
palette and the immersive dark title bar when it changes. There is no manual theme
toggle. If the registry read fails, light theme is used.

## Recent packages

Every successfully loaded package is added to the top of the Recent Packages list on
the welcome screen, deduplicated case-insensitively, capped at 20 entries, and
persisted to `%APPDATA%\PkgInspector\recent.txt` — one absolute path per line. Entries
whose file has disappeared are dropped when you click them.

## A working inspection

The order that answers the real questions fastest for a package you are about to
deploy:

1. **Package Info** — confirm the name and version are what you expected, and note
   the signature badge.
2. **MSI Identity** — record the ProductCode and UpgradeCode. These are what your
   detection rule and your uninstall command will use.
3. **Metadata** — scan the property dump for `ALLUSERS`, `MSIINSTALLPERUSER`,
   `REBOOT`, `ARPSYSTEMCOMPONENT` and any `LIMITUI`/`SecureCustomProperties` entry.
   This tells you the scope and the reboot behaviour.
4. **All Scripts** — read every listed script. Remember that DLL and EXE custom
   actions are not listed, so a quiet tab is not a clean bill of health.
5. **All Files** — sanity-check the payload for the binaries you expect and for
   anything surprising.
6. **Export...** — capture `package-report.txt` for the change record.
