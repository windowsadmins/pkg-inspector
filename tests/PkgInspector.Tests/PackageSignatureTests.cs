using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using PkgInspector.Services;
using Xunit;

namespace PkgInspector.Tests;

public class PackageSignatureTests
{
    // The shape cimipkg serializes into build-info.yaml when it signs a .pkg.
    private const string CimipkgSigned =
        "product:\n  name: Fixture\n  version: 2026.12.24\n  identifier: com.example.fixture\n" +
        "signature:\n  algorithm: SHA256\n  certificate:\n    subject: CN=Fixture Signing, O=Example\n" +
        "    issuer: CN=Example CA\n    thumbprint: 0123456789ABCDEF\n" +
        "  signed_hash: aGFzaA==\n  timestamp: 2026-12-24T10:00:00.0000000Z\n  version: 1.0\n";

    private const string FlatKeys =
        "name: Fixture\nsigned_at: 2025-01-01\ncertificate_subject: CN=Old Signing\ncertificate_hash: AA11\n";

    private const string Unsigned = "product:\n  name: Fixture\n  version: 2026.12.24\n";

    [Theory]
    [InlineData(CimipkgSigned, "Not verified", "claimed signer: CN=Fixture Signing, O=Example")]
    [InlineData(FlatKeys, "Not verified", "claimed signer: CN=Old Signing")]
    [InlineData(Unsigned, "Unsigned", "")]
    public async Task InspectorNeverReportsAClaimAsSigned(string yaml, string status, string signer)
    {
        using var folder = new TempFolder();
        var data = await new PackageInspectorService().InspectPackageAsync(Pkg(folder, yaml));

        Assert.False(data.IsSigned);
        Assert.Equal(status, data.SignatureStatus);
        Assert.Equal(signer, data.SignerDisplay);
    }

    [Theory]
    [InlineData(CimipkgSigned, "Unverified|CN=Fixture Signing, O=Example|2026-12-24T10:00:00.0000000Z|0123456789ABCDEF")]
    [InlineData(FlatKeys, "Unverified|CN=Old Signing|2025-01-01|AA11")]
    [InlineData(Unsigned, "Unsigned")]
    public void CommandLineReportsTheSigner(string yaml, string expected)
    {
        Assert.Equal(expected, Show(yaml, quiet: true));
    }

    [Theory]
    [InlineData("", "https://example.com/license", "https://example.com")]
    [InlineData("license: Top\nhomepage: https://top.example.com\n", "Top", "https://top.example.com")]
    public async Task InspectorReadsLicenseAndHomepage(string topLevel, string license, string homepage)
    {
        using var folder = new TempFolder();
        var yaml = topLevel + Unsigned + "  license: https://example.com/license\n  url: https://example.com\n";

        var data = await new PackageInspectorService().InspectPackageAsync(Pkg(folder, yaml));

        Assert.Equal(license, data.Metadata!.License);
        Assert.Equal(homepage, data.Metadata.Homepage);
    }

    /// <summary>Calls the -g handler directly, without starting the application.</summary>
    private static string Show(string yaml, bool quiet)
    {
        using var folder = new TempFolder();
                var app = RuntimeHelpers.GetUninitializedObject(typeof(App));
        var show = typeof(App).GetMethod("ShowSignatureInfo", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            show.Invoke(app, new object[] { Pkg(folder, yaml), quiet });
        }
        finally
        {
            Console.SetOut(original);
        }

        return output.ToString().Trim();
    }

    // YAML double-quoted escapes, so the values really hold CR, LF, ESC and '|'.
    private const string Hostile =
        "signature:\n  certificate:\n    subject: \"CN=a|b\\r\\nSigned\\e[2J\\u202E\"\n" +
        "    thumbprint: \"1\\n2\"\n  timestamp: \"t|\\t\"\n";

    [Fact]
    public void QuietOutputEscapesPackageValues()
    {
        Assert.Equal(
            @"Unverified|CN=a\u007Cb\u000D\u000ASigned\u001B[2J\u202E|t\u007C\u0009|1\u000A2",
            Show(Hostile, quiet: true));
    }

    [Fact]
    public void FullOutputEscapesPackageValues()
    {
        var output = Show(Hostile, quiet: false);

        Assert.Contains("NOT VERIFIED", output);
        Assert.DoesNotContain('\u001B', output);
        Assert.Equal(4, output.Split('\n').Length);
    }

    [Fact]
    public async Task InspectorEscapesTheClaimedSigner()
    {
        using var folder = new TempFolder();
        var data = await new PackageInspectorService().InspectPackageAsync(Pkg(folder, Hostile));

        Assert.Equal(@"CN=a|b\u000D\u000ASigned\u001B[2J\u202E", data.ClaimedSigner);
    }

    private static string Pkg(TempFolder folder, string yaml)
    {
        var path = folder.File("fixture.pkg");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("build-info.yaml").Open());
        writer.Write(yaml);
        return path;
    }
}
