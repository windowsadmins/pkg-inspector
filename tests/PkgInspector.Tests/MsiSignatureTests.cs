using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PkgInspector.Services;
using Xunit;

namespace PkgInspector.Tests;

public class MsiSignatureTests
{
    [Fact]
    public async Task SignatureFromAnUntrustedCertificateIsNotReportedAsSigned()
    {
        using var folder = new TempFolder();
        new MsiFixture().Save(folder.File("fixture.msi"));
        Sign(folder, "fixture.msi");

        var data = await new MsiInspectorService().InspectPackageAsync(folder.File("fixture.msi"));

        Assert.False(data.IsSigned);
        Assert.Equal("Not verified", data.SignatureStatus);
        Assert.Equal(@"claimed signer: CN=Fixture\u202E Signing", data.SignerDisplay);
    }

    [Fact]
    public void ATrustedSignatureVerifies()
    {
        // pwsh.exe carries an embedded Microsoft signature.
        var pwsh = Environment.GetEnvironmentVariable("PATH")!.Split(';')
            .Select(p => Path.Combine(p, "pwsh.exe")).First(File.Exists);

        Assert.True(Authenticode.IsTrusted(pwsh));
    }

    private static void Sign(TempFolder folder, string file)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Fixture\u202E Signing", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.3") }, false));
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(folder.File("cert.pfx"), cert.Export(X509ContentType.Pfx, "fixture"));
        File.WriteAllText(folder.File("sign.ps1"),
            "$c = [Security.Cryptography.X509Certificates.X509Certificate2]::new(\"$PWD/cert.pfx\", 'fixture', 'MachineKeySet')\n" +
            $"$s = Set-AuthenticodeSignature -FilePath \"$PWD/{file}\" -Certificate $c -HashAlgorithm SHA256\n" +
            "Write-Output \"$($s.Status) $($s.StatusMessage) signer=$($s.SignerCertificate.Subject)\"\n");

        using var process = Process.Start(new ProcessStartInfo("pwsh", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File sign.ps1")
        {
            WorkingDirectory = folder.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(output.Contains("signer=CN="), output + error.Result);
        Assert.Equal(0, process.ExitCode);
    }
}
