using System.Diagnostics;
using Xunit;

namespace PkgInspector.Tests;

/// <summary>
/// Runs build.ps1 with dotnet and signtool replaced by stubs, so only its own
/// handling of parameters and .env is exercised.
/// </summary>
public class BuildScriptTests
{
    private const string Stubs = """
        function dotnet {
            $global:LASTEXITCODE = 0
            $i = [array]::IndexOf($args, '--output')
            if ($i -ge 0) {
                New-Item -ItemType Directory -Force $args[$i + 1] | Out-Null
                Set-Content (Join-Path $args[$i + 1] 'pkginspector.exe') 'stub'
            }
        }
        function Get-ChildItem {
            param($Path)
            if ("$Path" -like '*signtool.exe') { [pscustomobject]@{ Name = 'signtool.exe'; FullName = 'Invoke-FakeSignTool' } }
        }
        function Invoke-FakeSignTool { $global:LASTEXITCODE = 0; Add-Content signtool.log ($args -join ' ') }
        """;

    [Fact]
    public void EnvFileSuppliesThumbprintAndVersion()
    {
        var (output, signed) = Run("CERTIFICATE_THUMBPRINT=ABC123\nBUILD_VERSION=2026.12.24.0900\n", "");

        Assert.Contains("Version: 2026.12.24.0900", output);
        Assert.Contains("/sha1 ABC123 ", signed);
    }

    [Fact]
    public void ParametersWinOverEnvFile()
    {
        var (output, signed) = Run(
            "CERTIFICATE_THUMBPRINT=ABC123\nBUILD_VERSION=2026.12.24.0900\n",
            "-CertificateThumbprint DEF456 -Version 2026.01.02.0304");

        Assert.Contains("Version: 2026.01.02.0304", output);
        Assert.Contains("/sha1 DEF456 ", signed);
    }

    private static (string Output, string Signed) Run(string env, string arguments)
    {
        var script = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(script.FullName, "build.ps1")))
            script = script.Parent ?? throw new FileNotFoundException("build.ps1");

        using var folder = new TempFolder();
        File.Copy(Path.Combine(script.FullName, "build.ps1"), folder.File("build.ps1"));
        File.WriteAllText(folder.File(".env"), env);
        File.WriteAllText(folder.File("run.ps1"),
            $"{Stubs}\n& ./build.ps1 -Architecture x64 -SkipPkg {arguments}\n");

        var start = new ProcessStartInfo("pwsh", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File run.ps1")
        {
            WorkingDirectory = folder.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Remove("CERTIFICATE_THUMBPRINT");
        start.Environment.Remove("BUILD_VERSION");

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, output + error.Result);
        var log = folder.File("signtool.log");
        return (output, File.Exists(log) ? File.ReadAllText(log) : "");
    }
}
