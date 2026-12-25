# Packages a published Package Inspector as an MSI with cimipkg, from build-info.yaml.
param(
    [Parameter(Mandatory)][string]$PayloadDir,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Arch,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$OutputDir,
    [string]$Cimipkg = 'cimipkg.exe',
    [string]$Thumbprint
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$prefix = if ($env:PACKAGE_ID_PREFIX) { $env:PACKAGE_ID_PREFIX } else { 'com.github.windowsadmins' }
$staging = Join-Path ([IO.Path]::GetTempPath()) "pkginspector-msi-$([Guid]::NewGuid().ToString('N'))"
try {
    New-Item -ItemType Directory -Path "$staging/payload", "$staging/scripts", $OutputDir -Force | Out-Null
    Copy-Item (Join-Path $PayloadDir '*') "$staging/payload/" -Recurse -Exclude '*.pdb'
    Copy-Item (Join-Path $PSScriptRoot 'postinstall.ps1'), (Join-Path $PSScriptRoot 'uninstall.ps1') "$staging/scripts/"
    (Get-Content (Join-Path $repo 'build-info.yaml') -Raw) `
        -replace '\$\{TIMESTAMP\}', $Version `
        -replace '\$\{PACKAGE_ID_PREFIX\}', $prefix `
        -replace '\$\{ARCH\}', $Arch `
        -replace '(?m)^signing_certificate:.*\r?\n', '' `
        -replace '(?m)^(\s+)identifier:', "`$1architecture: $Arch`n`$1identifier:" |
        Set-Content "$staging/build-info.yaml" -Encoding UTF8

    $options = @('--verbose', '--skip-import')
    if ($Thumbprint) { $options += @('--sign-thumbprint', $Thumbprint) }
    & $Cimipkg @options $staging
    if ($LASTEXITCODE -ne 0) { throw "cimipkg MSI build failed for $Arch" }

    $msi = Get-ChildItem "$staging/build/*.msi" | Select-Object -First 1
    if (-not $msi) { throw "cimipkg produced no MSI for $Arch" }
    Move-Item $msi.FullName (Join-Path $OutputDir "PkgInspector-$Arch-$Version.msi") -Force
} finally {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
}
