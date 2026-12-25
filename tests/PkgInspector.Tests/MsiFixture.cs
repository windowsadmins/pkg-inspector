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
    public void AddBinaryScript(string action, int type, string script, string product = "Fixture")
    {
        var phase = action == "CimianUninstall" ? "uninstall" : "install";
        CustomActions.Add((action, type, "CIMIAN_PSEXE",
            CimipkgBootstrap.BuildScriptActionCommandLine(action, phase, product, "26.12.2400")));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(script)).ToArray();
        Binaries[action] = Convert.ToBase64String(bytes);
    }

    public void Save(string path)
    {
        Check(MsiOpenDatabaseW(path, (IntPtr)3, out var db));
        try
        {
            Run(db, "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR LOCALIZABLE PRIMARY KEY `Property`)");
            Run(db, "CREATE TABLE `CustomAction` (`Action` CHAR(72) NOT NULL, `Type` SHORT NOT NULL, `Source` CHAR(72), `Target` LONGCHAR, `ExtendedType` LONG PRIMARY KEY `Action`)");
            Run(db, "CREATE TABLE `Binary` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");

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
