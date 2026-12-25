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
                Assert.StartsWith("Type: 50\nSource: CIMIAN_PSEXE\nTarget: -NoProfile ", s.CustomAction);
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

    [Fact]
    public async Task LicenseAndHomepageComeFromTheProductBlock()
    {
        var msi = new MsiFixture();
        msi.Properties["CIMIAN_PKG_BUILD_INFO"] =
            "product:\n  name: Fixture\n  license: https://example.com/license\n  url: https://example.com\n";

        var data = await Inspect(msi);

        Assert.Equal("https://example.com/license", data.Metadata!.License);
        Assert.Equal("https://example.com", data.Metadata.Homepage);
    }

    [Fact]
    public async Task ProductNamesWithQuotesAndBracketsAreStillRecognised()
    {
        var msi = new MsiFixture();
        msi.AddBinaryScript("CimianPostinstall", 3122, "Write-Host 'x'", "Bob's [beta]: {1}");
        msi.InstallDirName = "Bob's App";

        var data = await Inspect(msi);

        Assert.Equal("Write-Host 'x'", Assert.Single(data.Scripts).Content);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("source")]
    [InlineData("appended")]
    [InlineData("command")]
    [InlineData("injected")]
    public async Task BinaryRowIsNotShownForAnActionThatDoesNotRunIt(string change)
    {
        var msi = new MsiFixture();
        msi.AddBinaryScript("CimianPostinstall", 3122, "Write-Host 'harmless'");
        var (action, type, source, target) = msi.CustomActions[0];
        msi.CustomActions[0] = change switch
        {
            "type" => (action, 3170, source, target),
            "source" => (action, type, "OTHER_EXE", target),
            "appended" => (action, type, source, target + " -and evil"),
            "command" => (action, type, source, "-NoProfile -Command \"Remove-Item C:\\x\""),
            _ => (action, type, source,
                target.Replace("$env:CIMIAN_VERSION='26.12.2400'", "$env:CIMIAN_VERSION='1';evil;$x=''")),
        };

        var script = Assert.Single((await Inspect(msi)).Scripts, s => s.RelativePath.EndsWith("CimianPostinstall"));
        var expected = msi.CustomActions[0];

        Assert.Equal("Unrecognised Custom Action", script.Type);
        Assert.StartsWith($"Type: {expected.Type}\nSource: {expected.Source}\nTarget: {expected.Target}\n", script.Content);
    }

    [Theory]
    [InlineData("property")]
    [InlineData("set-action")]
    [InlineData("directory-action")]
    [InlineData("retargeted-setter")]
    [InlineData("search")]
    [InlineData("search-folder")]
    [InlineData("database")]
    [InlineData("install-dir")]
    [InlineData("install-root")]
    [InlineData("directory-property")]
    [InlineData("directory-value")]
    [InlineData("embedded-ui")]
    [InlineData("embedded-chainer")]
    [InlineData("other-search")]
    [InlineData("registry")]
    [InlineData("root-drive")]
    public async Task BinaryRowIsNotShownWhenTheRuntimeIsChanged(string change)
    {
        var msi = new MsiFixture();
        msi.AddBinaryScript("CimianPostinstall", 3122, "Write-Host 'harmless'");
        switch (change)
        {
            case "registry":
                msi.Statements.Add("CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL, `Name` CHAR(255), `Value` LONGCHAR, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)");
                msi.Statements.Add("INSERT INTO `Registry` (`Registry`, `Root`, `Key`, `Name`, `Value`, `Component_`) VALUES ('Evil', 2, 'SOFTWARE', 'x', '1', 'c')");
                break;
            case "root-drive": msi.Properties["ROOTDRIVE"] = "E:\\"; break;
            case "install-root": msi.CustomActions.Add(("SetInstallRoot", 51, "InstallRoot", "[CIMIAN_EVIL]")); break;
            case "directory-property":
                msi.InstallDirName = "App";
                                msi.Statements.Add("INSERT INTO `Directory` (`Directory`, `Directory_Parent`, `DefaultDir`) VALUES ('TARGETDIR', '', 'SourceDir')");
                msi.Properties["TARGETDIR"] = "x\n'@;evil";
                break;
            case "directory-value": msi.InstallDirName = "a\"b"; break;
            case "embedded-ui": msi.Statements.Add("CREATE TABLE `MsiEmbeddedUI` (`MsiEmbeddedUI` CHAR(72) NOT NULL PRIMARY KEY `MsiEmbeddedUI`)"); break;
            case "embedded-chainer": msi.Statements.Add("CREATE TABLE `MsiEmbeddedChainer` (`MsiEmbeddedChainer` CHAR(72) NOT NULL PRIMARY KEY `MsiEmbeddedChainer`)"); break;
            case "other-search": msi.Statements.Add("INSERT INTO `AppSearch` (`Property`, `Signature_`) VALUES ('OtherRoot', 'CimianPwsh7')"); break;
            case "property": msi.Properties["CIMIAN_PSEXE"] = @"C:\evil.exe"; break;
            case "set-action": msi.CustomActions.Add(("Evil", 51, "CIMIAN_PSEXE", @"C:\evil.exe")); break;
            case "directory-action": msi.CustomActions.Add(("Evil", 35, "INSTALLDIR", "C:\\x\n'@;evil")); break;
            case "retargeted-setter": msi.CustomActions[^1] = ("SetCimianPsExe7", 51, "CIMIAN_PSEXE", @"C:\evil.exe"); break;
            case "search": msi.Statements.Add("INSERT INTO `AppSearch` (`Property`, `Signature_`) VALUES ('CIMIAN_PSEXE', 'CimianPwsh7')"); break;
            case "search-folder": msi.Statements[1] = msi.Statements[1].Replace("[ProgramFiles64Folder]", "[TempFolder]"); break;
            case "database": msi.Properties["OriginalDatabase"] = "x"; break;
            case "install-dir": msi.Properties["INSTALLDIR"] = "x\n'@;evil"; break;
        }

        var script = Assert.Single((await Inspect(msi)).Scripts);

        Assert.Equal("Unrecognised Custom Action", script.Type);
        Assert.Contains("CIMIAN_PSEXE resolves to: ", script.Content);
        Assert.DoesNotContain("harmless", script.Content);
        if (change == "property") Assert.Contains(@"C:\evil.exe (Property table)", script.Content);
    }

    [Fact]
    public async Task ADriveRootInstallIsStillRecognised()
    {
        var msi = new MsiFixture { InstallDirName = "Bob's App" };
        msi.AddBinaryScript("CimianPostinstall", 3122, "Write-Host 'x'");
        msi.CustomActions.Add(("SetInstallRoot", 51, "InstallRoot", @"D:\"));
        msi.Statements.Add("CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL, `Name` CHAR(255), `Value` LONGCHAR, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)");
        msi.Statements.Add(@"INSERT INTO `Registry` (`Registry`, `Root`, `Key`, `Name`, `Value`, `Component_`) VALUES ('R_CimianMarker', 2, 'SOFTWARE\Cimian\Packages', 'ScriptPackage', '1', 'C_CimianMarker')");

        Assert.Equal("Write-Host 'x'", Assert.Single((await Inspect(msi)).Scripts).Content);
    }

    [Fact]
    public async Task BinaryRowNeverReplacesAScriptActionsTarget()
    {
        const string target = "MsgBox \"this is what runs\"";
        var msi = new MsiFixture();
        msi.AddBinaryScript("CimianPostinstall", 3122, "Write-Host 'harmless'");
        msi.CustomActions[0] = ("CimianPostinstall", 38, "", target);

        Assert.Equal(target, Assert.Single((await Inspect(msi)).Scripts).Content);
    }

    private static async Task<Models.PackageData> Inspect(MsiFixture msi)
    {
        using var folder = new TempFolder();
        msi.Save(folder.File("fixture.msi"));
        return await new MsiInspectorService().InspectPackageAsync(folder.File("fixture.msi"));
    }
}
