using System.Runtime.InteropServices;
using System.Text;

namespace PkgInspector.Tests;

/// <summary>
/// Writes a small MSI database with the tables and encodings cimipkg uses.
/// </summary>
internal sealed class MsiFixture
{
    public Dictionary<string, string> Properties { get; } = new()
    {
        ["ProductName"] = "Fixture",
        ["ProductVersion"] = "26.12.2400",
        ["Manufacturer"] = "Fixture Developer",
    };

    public List<(string Action, int Type, string Source, string Target)> CustomActions { get; } = new();

    public Dictionary<string, string> Binaries { get; } = new();

    /// <summary>A script as cimipkg stores it: base64 of its UTF-8 bytes with a BOM.</summary>
    /// <summary>Extra rows for the search and directory tables, as SQL.</summary>
    public List<string> Statements { get; } = new();

    /// <summary>The folder name of an INSTALLDIR row in the Directory table.</summary>
    public string? InstallDirName { get; set; }

    /// <summary>The PowerShell lookup cimipkg authors beside its script actions.</summary>
    private void AddRuntimeSearch()
    {
        if (CustomActions.Any(c => c.Action == "SetCimianPsExe")) return;

        CustomActions.Add(("SetCimianPsExe", 51, "CIMIAN_PSEXE", @"[System64Folder]WindowsPowerShell\v1.0\powershell.exe"));
        CustomActions.Add(("SetCimianPsExePreview", 51, "CIMIAN_PSEXE", "[CIMIAN_PWSH7PREVIEW]"));
        CustomActions.Add(("SetCimianPsExe7", 51, "CIMIAN_PSEXE", "[CIMIAN_PWSH7]"));
        foreach (var (signature, property, folder) in new[]
        {
            ("CimianPwsh7", "CIMIAN_PWSH7", @"[ProgramFiles64Folder]PowerShell\7"),
            ("CimianPwsh7Preview", "CIMIAN_PWSH7PREVIEW", @"[ProgramFiles64Folder]PowerShell\7-preview"),
        })
        {
            Statements.Add($"INSERT INTO `Signature` (`Signature`, `FileName`) VALUES ('{signature}', 'pwsh.exe')");
            Statements.Add($"INSERT INTO `DrLocator` (`Signature_`, `Parent`, `Path`, `Depth`) VALUES ('{signature}', '', '{folder}', 0)");
            Statements.Add($"INSERT INTO `AppSearch` (`Property`, `Signature_`) VALUES ('{property}', '{signature}')");
        }
    }

    public void AddBinaryScript(string action, int type, string script, string product = "Fixture")
    {
        var phase = action == "CimianUninstall" ? "uninstall" : "install";
        CustomActions.Add((action, type, "CIMIAN_PSEXE",
            CimipkgBootstrap.BuildScriptActionCommandLine(action, phase, product, "26.12.2400")));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(script)).ToArray();
        Binaries[action] = Convert.ToBase64String(bytes);
        AddRuntimeSearch();
    }

    public void Save(string path)
    {
        Check(MsiOpenDatabaseW(path, (IntPtr)3, out var db));
        try
        {
            Run(db, "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR LOCALIZABLE PRIMARY KEY `Property`)");
            Run(db, "CREATE TABLE `CustomAction` (`Action` CHAR(72) NOT NULL, `Type` SHORT NOT NULL, `Source` CHAR(72), `Target` LONGCHAR, `ExtendedType` LONG PRIMARY KEY `Action`)");
            Run(db, "CREATE TABLE `Binary` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");

            Run(db, "CREATE TABLE `Signature` (`Signature` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL PRIMARY KEY `Signature`)");
            Run(db, "CREATE TABLE `DrLocator` (`Signature_` CHAR(72) NOT NULL, `Parent` CHAR(72), `Path` CHAR(255), `Depth` SHORT PRIMARY KEY `Signature_`, `Parent`, `Path`)");
            Run(db, "CREATE TABLE `AppSearch` (`Property` CHAR(72) NOT NULL, `Signature_` CHAR(72) NOT NULL PRIMARY KEY `Property`, `Signature_`)");
            foreach (var statement in Statements)
                Run(db, statement);

            if (InstallDirName != null)
            {
                Run(db, "CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL PRIMARY KEY `Directory`)");
                Run(db, "INSERT INTO `Directory` (`Directory`, `Directory_Parent`, `DefaultDir`) VALUES ('INSTALLDIR', 'TARGETDIR', ?)", InstallDirName);
            }

            foreach (var (name, value) in Properties)
                Run(db, "INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", name, value);

            foreach (var ca in CustomActions)
                Run(db, $"INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, {ca.Type}, ?, ?)", ca.Action, ca.Source, ca.Target);

            foreach (var (name, data) in Binaries)
            {
                var file = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(file, data, Encoding.ASCII);
                    var record = MsiCreateRecord(2);
                    Check(MsiRecordSetStringW(record, 1, name));
                    Check(MsiRecordSetStreamW(record, 2, file));
                    Check(MsiDatabaseOpenViewW(db, "INSERT INTO `Binary` (`Name`, `Data`) VALUES (?, ?)", out var view));
                    Check(MsiViewExecute(view, record));
                    MsiCloseHandle(view);
                    MsiCloseHandle(record);
                }
                finally
                {
                    File.Delete(file);
                }
            }

            Check(MsiDatabaseCommit(db));
        }
        finally
        {
            MsiCloseHandle(db);
        }
    }

    private static void Run(IntPtr db, string sql, params string[] values)
    {
        Check(MsiDatabaseOpenViewW(db, sql, out var view));
        var record = IntPtr.Zero;
        if (values.Length > 0)
        {
            record = MsiCreateRecord((uint)values.Length);
            for (var i = 0; i < values.Length; i++)
                Check(MsiRecordSetStringW(record, (uint)(i + 1), values[i]));
        }
        Check(MsiViewExecute(view, record));
        if (record != IntPtr.Zero) MsiCloseHandle(record);
        MsiCloseHandle(view);
    }

    private static void Check(uint result)
    {
        if (result != 0) throw new InvalidOperationException($"msi.dll error {result}");
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenDatabaseW(string path, IntPtr persist, out IntPtr database);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiDatabaseOpenViewW(IntPtr database, string query, out IntPtr view);
    [DllImport("msi.dll")]
    private static extern uint MsiViewExecute(IntPtr view, IntPtr record);
    [DllImport("msi.dll")]
    private static extern IntPtr MsiCreateRecord(uint fields);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordSetStringW(IntPtr record, uint field, string value);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordSetStreamW(IntPtr record, uint field, string path);
    [DllImport("msi.dll")]
    private static extern uint MsiDatabaseCommit(IntPtr database);
    [DllImport("msi.dll")]
    private static extern uint MsiCloseHandle(IntPtr handle);
}

/// <summary>A scratch folder removed after the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("pkginspector-test-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
