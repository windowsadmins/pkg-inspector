# Adds the install folder to the machine PATH so `pkginspector` runs from any shell.
$installDir = 'C:\Program Files\PkgInspector'
$entries = @([Environment]::GetEnvironmentVariable('PATH', 'Machine') -split ';' | Where-Object { $_ })
if (-not ($entries | Where-Object { $_.TrimEnd('\') -ieq $installDir })) {
    [Environment]::SetEnvironmentVariable('PATH', (($entries + $installDir) -join ';'), 'Machine')
}
