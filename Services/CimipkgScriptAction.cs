using System.Text.RegularExpressions;

namespace PkgInspector.Services;

/// <summary>
/// Recognises the custom actions that run a cimipkg script out of the Binary
/// table. Only an action that matches exactly is known to run that row, so
/// anything else must not be shown as if it did.
/// </summary>
/// <remarks>Mirrors MsiBuilder.BuildScriptActionCommandLine in cimipkg.</remarks>
public static class CimipkgScriptAction
{
    // Stands for the two build-time values, the version and the log folder.
    private const string Value = "\u0004";

    // The inside of a single-quoted PowerShell string in MSI Formatted text:
    // no quote of either kind, no property reference, only escaped brackets.
    private const string ValuePattern = @"(?:[^'\u2018-\u201B""\[\]{}\r\n]|''|\[\\\[\]|\[\\\]\])*";

    private static readonly Dictionary<string, Regex> Targets = new(StringComparer.Ordinal)
    {
        ["CimianPreinstall"] = Target("CimianPreinstall", "install", "preinstall"),
        ["CimianPostinstall"] = Target("CimianPostinstall", "install", "postinstall"),
        ["CimianUninstall"] = Target("CimianUninstall", "uninstall", "uninstall"),
    };

    public static bool IsCimipkgName(string action) => Targets.ContainsKey(action);

    public static bool Matches(string action, int type, string source, string target)
    {
        var expectedType = action switch
        {
            "CimianPreinstall" => 50,
            "CimianPostinstall" => 3122,
            "CimianUninstall" => 3186,
            _ => -1,
        };
        return type == expectedType && source == "CIMIAN_PSEXE" && Targets[action].IsMatch(target);
    }

    private static Regex Target(string action, string phase, string log)
    {
        const string InstallDir = "\u0001";
        const string Database = "\u0002";
        const string PsExe = "\u0003";

        var steps = new[]
        {
            "$ErrorActionPreference='Stop'",
            $"$env:CIMIAN_INSTALLDIR=@'\n{InstallDir}\n'@",
            $"$env:CIMIAN_PHASE='{phase}'",
            $"$env:CIMIAN_VERSION='{Value}'",
            "$i=New-Object -ComObject WindowsInstaller.Installer",
            $"$source=@'\n{Database}\n'@",
            "$d=$i.GetType().InvokeMember('OpenDatabase','InvokeMethod',$null,$i,@($source,0))",
            $"$v=$d.GetType().InvokeMember('OpenView','InvokeMethod',$null,$d,@('SELECT `Data` FROM `Binary` WHERE `Name`=''{action}'''))",
            "$null=$v.GetType().InvokeMember('Execute','InvokeMethod',$null,$v,$null)",
            "$r=$v.GetType().InvokeMember('Fetch','InvokeMethod',$null,$v,$null)",
            "$n=$r.GetType().InvokeMember('DataSize','GetProperty',$null,$r,@(1))",
            "$b=$r.GetType().InvokeMember('ReadStream','InvokeMethod',$null,$r,@(1,$n,2))",
            $"$t=Join-Path $env:TEMP ('cimian-{action}-'+(Get-Random)+'.ps1')",
            "[IO.File]::WriteAllBytes($t,[Convert]::FromBase64String($b))",
            "$l=$t+'.log'",
            "$q=[char]34",
            $"$psExe=@'\n{PsExe}\n'@",
            "$p=Start-Process -FilePath $env:ComSpec -ArgumentList ('/c '+$q+$q+$psExe+$q+' -NoProfile -NonInteractive -ExecutionPolicy Bypass -File '+$q+$t+$q+' > '+$q+$l+$q+' 2>&1'+$q) -WindowStyle Hidden -Wait -PassThru",
            "$rc=$p.ExitCode",
            "$ErrorActionPreference='Continue'",
            $@"$g=Join-Path $env:ProgramData 'ManagedInstalls\logs\packages\{Value}'",
            "$null=New-Item -ItemType Directory -Force -Path $g",
            $"Copy-Item -LiteralPath $l -Destination (Join-Path $g '{log}.log') -Force",
            "Remove-Item -LiteralPath $t,$l -Force",
            "exit $rc",
        };

        var bootstrap = Regex.Replace(string.Join(";", steps), @"[\[\]]", m => $@"[\{m.Value}]")
            .Replace(InstallDir, "[INSTALLDIR]")
            .Replace(Database, "[OriginalDatabase]")
            .Replace(PsExe, "[CIMIAN_PSEXE]");
        var command = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{bootstrap}\"";

        return new Regex(
            @"\A" + string.Join(ValuePattern, command.Split(Value).Select(Regex.Escape)) + @"\z",
            RegexOptions.CultureInvariant);
    }
}
