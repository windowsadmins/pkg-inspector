# Product Codes and Registry GUIDs

Package Inspector shows you the ProductCode and UpgradeCode exactly as Windows
Installer stores them in the MSI `Property` table: braced, hyphenated, uppercase.

```text
{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}
```

That is **not** the form those GUIDs take everywhere in the registry. Half of the
Windows Installer registry surface stores them in a scrambled 32-character form
usually called the *packed*, *compressed* or *squished* GUID. If you paste the value
from Package Inspector into a search of `HKLM\SOFTWARE\Classes\Installer\Products`
you will find nothing, conclude the product is not installed, and be wrong.

**Package Inspector does not perform this transformation.** It has no packed-GUID
code at all — no encoder, no decoder, no registry lookup. Everything below is
reference material for doing it yourself, and the reason the wiki carries it is that
it is the most common way a correct ProductCode reading turns into a wrong detection
rule.

## Which form appears where

| Location | Form |
|---|---|
| MSI `Property` table (`ProductCode`, `UpgradeCode`) | Braced, hyphenated |
| What Package Inspector displays | Braced, hyphenated |
| `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\<key>` | Braced, hyphenated — the key name for an MSI-installed product is its ProductCode |
| `msiexec /x <argument>` | Braced, hyphenated |
| `Win32_Product.IdentifyingNumber` | Braced, hyphenated |
| `HKLM\SOFTWARE\Classes\Installer\Products\<key>` | **Packed** |
| `HKLM\SOFTWARE\Classes\Installer\UpgradeCodes\<key>` | **Packed** UpgradeCode, with packed ProductCodes as its values |
| `HKLM\SOFTWARE\Classes\Installer\Features\<key>` | **Packed** |
| `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\<SID>\Products\<key>` | **Packed** |
| `HKCR\Installer\Products\<key>` (per-user installs, under `HKCU`) | **Packed** |

The rule of thumb: anything under an `Installer\Products`, `Installer\Features` or
`Installer\UpgradeCodes` path is packed. Anything a human types at a command line is
not.

## The transformation

Take the GUID, strip braces and hyphens, uppercase it — 32 hex characters in five
groups of 8-4-4-4-12. Then:

| Group | Length | Operation |
|---|---|---|
| 1 | 8 | reverse the characters |
| 2 | 4 | reverse the characters |
| 3 | 4 | reverse the characters |
| 4 | 4 | swap each adjacent pair of characters |
| 5 | 12 | swap each adjacent pair of characters |

Concatenate the five results with no braces and no hyphens. The output is always 32
hex characters. The transformation is its own inverse in structure — reversing a
group and pair-swapping a group are both involutions — so the same five-step
procedure applied to a packed GUID gives back the original.

### Worked example

Starting from `{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}`:

| Group | Input | Operation | Output |
|---|---|---|---|
| 1 | `A1B2C3D4` | reverse | `4D3C2B1A` |
| 2 | `E5F6` | reverse | `6F5E` |
| 3 | `4789` | reverse | `9874` |
| 4 | `ABCD` | pair swap (`AB`→`BA`, `CD`→`DC`) | `BADC` |
| 5 | `EF0123456789` | pair swap | `FE1032547698` |

Packed result:

```text
4D3C2B1A6F5E9874BADCFE1032547698
```

That is the key name to look for under
`HKLM\SOFTWARE\Classes\Installer\Products`.

## Converting in PowerShell

Both directions use the same five-step procedure.

```powershell
function ConvertTo-PackedGuid {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Guid)

    $g = ($Guid -replace '[{}\-]', '').ToUpperInvariant()
    if ($g.Length -ne 32 -or $g -notmatch '^[0-9A-F]{32}$') {
        throw "Not a GUID: $Guid"
    }

    $reverse = { param([string]$s) -join $s.ToCharArray()[($s.Length - 1)..0] }
    $swap    = { param([string]$s) -join (0..(($s.Length / 2) - 1) | ForEach-Object {
                     $s.Substring(($_ * 2) + 1, 1) + $s.Substring($_ * 2, 1) }) }

    (& $reverse $g.Substring(0, 8)) +
    (& $reverse $g.Substring(8, 4)) +
    (& $reverse $g.Substring(12, 4)) +
    (& $swap    $g.Substring(16, 4)) +
    (& $swap    $g.Substring(20, 12))
}
```

Because the procedure is self-inverse, the unpack direction is the same body with a
different output shape:

```powershell
function ConvertFrom-PackedGuid {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Packed)

    $p = $Packed.ToUpperInvariant()
    if ($p.Length -ne 32 -or $p -notmatch '^[0-9A-F]{32}$') {
        throw "Not a packed GUID: $Packed"
    }

    $reverse = { param([string]$s) -join $s.ToCharArray()[($s.Length - 1)..0] }
    $swap    = { param([string]$s) -join (0..(($s.Length / 2) - 1) | ForEach-Object {
                     $s.Substring(($_ * 2) + 1, 1) + $s.Substring($_ * 2, 1) }) }

    '{{{0}-{1}-{2}-{3}-{4}}}' -f (& $reverse $p.Substring(0, 8)),
                                 (& $reverse $p.Substring(8, 4)),
                                 (& $reverse $p.Substring(12, 4)),
                                 (& $swap    $p.Substring(16, 4)),
                                 (& $swap    $p.Substring(20, 12))
}
```

Round-trip check:

```powershell
ConvertFrom-PackedGuid (ConvertTo-PackedGuid '{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}')
```

## Using it against a real machine

Read the ProductCode and UpgradeCode out of the package with Package Inspector, then
ask the machine what it knows.

Is this exact product version installed per-machine?

```powershell
Test-Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}"
```

Which versions of this product family are registered, via the UpgradeCode? The values
under the packed UpgradeCode key are the packed ProductCodes of every registered
family member:

```powershell
$packedUpgrade = ConvertTo-PackedGuid '{11112222-3333-4444-5555-666677778888}'
Get-ItemProperty "HKLM:\SOFTWARE\Classes\Installer\UpgradeCodes\$packedUpgrade" |
    Get-Member -MemberType NoteProperty |
    Where-Object Name -match '^[0-9A-F]{32}$' |
    ForEach-Object { ConvertFrom-PackedGuid $_.Name }
```

That query is the single most useful thing to do with an UpgradeCode read out of a
package: it tells you what is already installed from the same family before you ship
an upgrade over it.

## Why each identifier matters

| Identifier | What it means | What breaks if you get it wrong |
|---|---|---|
| **ProductCode** | Identifies one product *version* to the installer engine. Changes whenever the vendor changes it — commonly at every version, sometimes only at major versions, occasionally at every single build. | A detection rule pinned to a ProductCode reports "not installed" the moment the vendor bumps it, and the deployment reinstalls forever. A ProductCode that *does not* change between builds means `msiexec /i` on the new build is a reinstall, not an upgrade. |
| **UpgradeCode** | Identifies the product *family*, and is meant to be stable across versions. Major upgrades match on it. | A vendor who changes the UpgradeCode between versions has broken their own upgrade path: the new version installs alongside the old one instead of replacing it. A vendor who reuses one UpgradeCode across genuinely different products makes them mutually uninstalling. Both are worth catching before deployment, and both are visible by comparing two packages in Package Inspector. |
| **ProductVersion** | The version the engine compares. **Only the first three parts are compared**; the fourth is ignored for upgrade decisions. | Two builds that differ only in the fourth part are the same version as far as the engine is concerned, so a major upgrade between them will not trigger. |
| **Identifier** (`CIMIAN_PKG_IDENTIFIER`) | The stable name used by the packaging system, independent of MSI GUIDs. | Only present on cimipkg-built MSIs. |

The practical workflow that uses all of these is
[Recipes](Recipes#find-the-productcode-before-pinning-a-detection-rule).

## Verify before you rely on it

The conversion above is arithmetic on a string, and a transcription error produces a
plausible-looking 32-character result that matches nothing. Confirm against a machine
that genuinely has the product installed before you build a rule on it: convert, look
the key up, and check that the `ProductName` value under it is the product you
expect.

```powershell
$packed = ConvertTo-PackedGuid '{A1B2C3D4-E5F6-4789-ABCD-EF0123456789}'
Get-ItemProperty "HKLM:\SOFTWARE\Classes\Installer\Products\$packed" -Name ProductName
```
