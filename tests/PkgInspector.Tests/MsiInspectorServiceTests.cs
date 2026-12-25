using System.Text;
using PkgInspector.Services;
using Xunit;

namespace PkgInspector.Tests;

public class MsiInspectorServiceTests
{
    private const string BuildInfoYaml =
        "product:\n  name: Fixture\n  version: 2026.12.24\n  developer: Fixture Developer\n" +
        "  identifier: com.example.fixture\ninstall_location: C:\\Program Files\\Fixture\ncategory: Utilities\n";

    [Fact]
    public async Task ScriptsStoredInBinaryTableAreShown()
    {
        var long_ = "Write-Host 'post é'\r\n" + new string('#', 5000);
        var msi = new MsiFixture();
        msi.Properties["CIMIAN_PKG_SCRIPT_FORMAT"] = "2";
        msi.AddBinaryScript("CimianPreinstall", 50, "Write-Host 'pre'");
        msi.AddBinaryScript("CimianPostinstall", 3122, long_);
        msi.AddBinaryScript("CimianUninstall", 3186, "# No uninstall scripts");

        var data = await Inspect(msi);

        Assert.Collection(data.Scripts.OrderByDescending(s => s.Name),
            s =>
            {
                Assert.Equal("preinstall.ps1", s.Name);
                Assert.Equal("Pre-Install Script", s.Type);
                Assert.Equal("Write-Host 'pre'", s.Content);
                Assert.Equal("scripts/preinstall.ps1", s.RelativePath);
            },
            s =>
            {
                Assert.Equal("postinstall.ps1", s.Name);
                Assert.Equal(long_, s.Content);
            });
    }

    [Fact]
    public async Task ScriptsInOlderVbScriptActionsAreStillShown()
    {
        var chunk = Convert.ToBase64String(Encoding.UTF8.GetBytes("Write-Host 'old'"));
        var msi = new MsiFixture();
        msi.CustomActions.Add(("CimianPostinstall", 3110, "", $"b64 = \"\"\r\nb64 = b64 & \"{chunk}\"\r\n"));

        var data = await Inspect(msi);

        Assert.Equal("Write-Host 'old'", Assert.Single(data.Scripts).Content);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildInfoIsReadWhetherBase64OrPlain(bool encoded)
    {
        var msi = new MsiFixture();
        msi.Properties["CIMIAN_PKG_BUILD_INFO"] =
            encoded ? Convert.ToBase64String(Encoding.UTF8.GetBytes(BuildInfoYaml)) : BuildInfoYaml;

        var data = await Inspect(msi);

        Assert.Equal(BuildInfoYaml, data.RawMetadata);
        Assert.Equal("2026.12.24", data.Metadata!.Version);
        Assert.Equal(@"C:\Program Files\Fixture", data.Metadata.InstallLocation);
        Assert.Equal("Utilities", data.Metadata.Category);
        Assert.Equal("com.example.fixture", data.Identifier);
        Assert.True(data.IsCimipkgMsi);
    }

    private static async Task<Models.PackageData> Inspect(MsiFixture msi)
    {
        using var folder = new TempFolder();
        msi.Save(folder.File("fixture.msi"));
        return await new MsiInspectorService().InspectPackageAsync(folder.File("fixture.msi"));
    }
}
