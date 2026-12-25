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
    [InlineData(CimipkgSigned, true, "CN=Fixture Signing, O=Example")]
    [InlineData(FlatKeys, true, "CN=Old Signing")]
    [InlineData(Unsigned, false, "")]
    public async Task InspectorReportsTheSigner(string yaml, bool signed, string signer)
    {
        using var folder = new TempFolder();
        var data = await new PackageInspectorService().InspectPackageAsync(Pkg(folder, yaml));

        Assert.Equal(signed, data.IsSigned);
        Assert.Equal(signer, data.SignedBy);
    }

    [Theory]
    [InlineData(CimipkgSigned, "Signed|CN=Fixture Signing, O=Example|2026-12-24T10:00:00.0000000Z|0123456789ABCDEF")]
    [InlineData(FlatKeys, "Signed|CN=Old Signing|2025-01-01|AA11")]
    [InlineData(Unsigned, "Unsigned")]
    public void CommandLineReportsTheSigner(string yaml, string expected)
    {
        using var folder = new TempFolder();
        // Calls the -g handler directly, without starting the application.
        var app = RuntimeHelpers.GetUninitializedObject(typeof(App));
        var show = typeof(App).GetMethod("ShowSignatureInfo", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            show.Invoke(app, new object[] { Pkg(folder, yaml), true });
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Equal(expected, output.ToString().Trim());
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
