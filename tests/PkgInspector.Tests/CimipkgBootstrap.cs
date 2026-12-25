namespace PkgInspector.Tests;

/// <summary>Copied verbatim from cimipkg's Services/MsiBuilder.cs.</summary>
internal static class CimipkgBootstrap
{
    private const string PsExeProperty = "CIMIAN_PSEXE";

    public static string BuildScriptActionCommandLine(string actionName, string phase, string productName, string msiVersion)
    {
        if (string.IsNullOrEmpty(actionName) || !actionName.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            throw new ArgumentException(
                $"actionName must only contain letters, digits or '_'; got '{actionName}'", nameof(actionName));
        }

        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

        // ProductName names a directory, so strip the characters NTFS rejects, and
        // braces, which are MSI Formatted syntax in the command line.
        var logDir = productName;
        foreach (var ch in new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '{', '}' })
        {
            logDir = logDir.Replace(ch, '_');
        }

        const string InstallDir = "\u0001INSTALLDIR\u0001";
        const string Database = "\u0001OriginalDatabase\u0001";
        const string PsExe = "\u0001CIMIAN_PSEXE\u0001";

        var sql = $"SELECT `Data` FROM `Binary` WHERE `Name`='{actionName}'";
        var steps = new[]
        {
            "$ErrorActionPreference='Stop'",
            $"$env:CIMIAN_INSTALLDIR=@'\n{InstallDir}\n'@",
            $"$env:CIMIAN_PHASE={Quote(phase)}",
            $"$env:CIMIAN_VERSION={Quote(msiVersion)}",
            "$i=New-Object -ComObject WindowsInstaller.Installer",
            $"$source=@'\n{Database}\n'@",
            "$d=$i.GetType().InvokeMember('OpenDatabase','InvokeMethod',$null,$i,@($source,0))",
            $"$v=$d.GetType().InvokeMember('OpenView','InvokeMethod',$null,$d,@({Quote(sql)}))",
            "$null=$v.GetType().InvokeMember('Execute','InvokeMethod',$null,$v,$null)",
            "$r=$v.GetType().InvokeMember('Fetch','InvokeMethod',$null,$v,$null)",
            "$n=$r.GetType().InvokeMember('DataSize','GetProperty',$null,$r,@(1))",
            "$b=$r.GetType().InvokeMember('ReadStream','InvokeMethod',$null,$r,@(1,$n,2))",
            $"$t=Join-Path $env:TEMP ('cimian-{actionName}-'+(Get-Random)+'.ps1')",
            "[IO.File]::WriteAllBytes($t,[Convert]::FromBase64String($b))",
            "$l=$t+'.log'",
            "$q=[char]34",
            $"$psExe=@'\n{PsExe}\n'@",
            "$p=Start-Process -FilePath $env:ComSpec -ArgumentList ('/c '+$q+$q+$psExe+$q+' -NoProfile -NonInteractive -ExecutionPolicy Bypass -File '+$q+$t+$q+' > '+$q+$l+$q+' 2>&1'+$q) -WindowStyle Hidden -Wait -PassThru",
            "$rc=$p.ExitCode",
            "$ErrorActionPreference='Continue'",
            $"$g=Join-Path $env:ProgramData {Quote(@"ManagedInstalls\logs\packages\" + logDir)}",
            "$null=New-Item -ItemType Directory -Force -Path $g",
            $"Copy-Item -LiteralPath $l -Destination (Join-Path $g {Quote(ScriptLogName(actionName) + ".log")}) -Force",
            "Remove-Item -LiteralPath $t,$l -Force",
            "exit $rc",
        };
        var bootstrap = string.Join(";", steps);

        // Escape for MSI Formatted text, then put the three real properties back.
        bootstrap = bootstrap.Replace("[", "\u0002").Replace("]", "\u0003")
            .Replace("\u0002", @"[\[]").Replace("\u0003", @"[\]]")
            .Replace(InstallDir, "[INSTALLDIR]")
            .Replace(Database, "[OriginalDatabase]")
            .Replace(PsExe, "[" + PsExeProperty + "]");

        return $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{bootstrap}\"";
    }

    internal static string ScriptLogName(string actionName)
    {
        const string prefix = "Cimian";
        var name = actionName.StartsWith(prefix, StringComparison.Ordinal)
            ? actionName[prefix.Length..]
            : actionName;
        return name.ToLowerInvariant();
    }
}
