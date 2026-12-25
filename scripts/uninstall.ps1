# Removes the machine PATH entry that postinstall.ps1 added.
$installDir = 'C:\Program Files\PkgInspector'
$entries = @([Environment]::GetEnvironmentVariable('PATH', 'Machine') -split ';' | Where-Object { $_ })
$kept = @($entries | Where-Object { $_.TrimEnd('\') -ine $installDir })
if ($kept.Count -ne $entries.Count) {
    [Environment]::SetEnvironmentVariable('PATH', ($kept -join ';'), 'Machine')
}
