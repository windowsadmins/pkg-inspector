using PkgInspector.Services.Msi;

namespace PkgInspector.Services;

/// <summary>
/// Checks that nothing in an MSI changes what a cimipkg script action runs.
/// The action's command line only names properties, so matching it is not
/// enough: CIMIAN_PSEXE has to be the PowerShell that cimipkg's own actions
/// pick, and nothing else may set it or the paths the command line expands.
/// </summary>
/// <remarks>
/// Mirrors MsiBuilder.WriteScriptRuntimeSearch in cimipkg, whose MSIs hold no
/// custom actions beyond these, the three scripts and SetInstallRoot.
/// </remarks>
public static class CimipkgRuntime
{
    private const string PsExe = "CIMIAN_PSEXE";

    private static readonly Dictionary<string, string> Setters = new(StringComparer.Ordinal)
    {
        ["SetCimianPsExe"] = @"[System64Folder]WindowsPowerShell\v1.0\powershell.exe",
        ["SetCimianPsExePreview"] = "[CIMIAN_PWSH7PREVIEW]",
        ["SetCimianPsExe7"] = "[CIMIAN_PWSH7]",
    };

    private static readonly (string Property, string Signature, string Path)[] Searches =
    {
        ("CIMIAN_PWSH7", "CimianPwsh7", @"[ProgramFiles64Folder]PowerShell\7"),
        ("CIMIAN_PWSH7PREVIEW", "CimianPwsh7Preview", @"[ProgramFiles64Folder]PowerShell\7-preview"),
    };

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        PsExe, "CIMIAN_PWSH7", "CIMIAN_PWSH7PREVIEW", "OriginalDatabase", "INSTALLDIR",
        "System64Folder", "ProgramFiles64Folder",
    };

    private sealed record Action(string Name, int Type, string Source, string Target);

    /// <summary>True when the runtime the script actions use is the one cimipkg authors.</summary>
    public static bool IsUntouched(MsiDatabase db, IReadOnlyDictionary<string, string> properties)
    {
        if (Protected.Any(properties.ContainsKey)) return false;

        // Dialog controls can set properties too, and cimipkg writes none.
        if (db.TableExists("Control") || db.TableExists("ControlEvent")) return false;

        var actions = Actions(db);
        foreach (var action in actions)
        {
            var expected = CimipkgScriptAction.IsCimipkgName(action.Name)
                ? CimipkgScriptAction.Matches(action.Name, action.Type, action.Source, action.Target)
                : Setters.TryGetValue(action.Name, out var value)
                    ? action.Type == 51 && action.Source == PsExe && action.Target == value
                    : action.Name == "SetInstallRoot" && action.Type == 51
                        && !Protected.Contains(action.Source) && IsPlain(action.Target);
            if (!expected) return false;
        }
        if (!Setters.Keys.All(name => actions.Any(a => a.Name == name))) return false;

        return SearchesAreCimipkgs(db) && DirectoriesArePlain(db);
    }

    /// <summary>What the MSI puts in <paramref name="property"/>, for showing a rejected action.</summary>
    public static string Describe(MsiDatabase db, IReadOnlyDictionary<string, string> properties, string property)
    {
        var values = new List<string>();
        if (properties.TryGetValue(property, out var fixedValue))
            values.Add($"{fixedValue} (Property table)");
        values.AddRange(Actions(db)
            .Where(a => a.Source == property)
            .Select(a => $"{a.Target} ({a.Name}, type {a.Type})"));
        values.AddRange(Rows(db, "AppSearch", "SELECT `Property`, `Signature_` FROM `AppSearch`", 2)
            .Where(r => r[0] == property)
            .Select(r => $"found by search {r[1]} (AppSearch)"));
        return values.Count == 0 ? "not set in this MSI" : string.Join("; ", values);
    }

    // A newline could end the here-string a path is expanded into, and a double
    // quote the -Command argument. An apostrophe in a folder name is harmless.
    private static bool IsPlain(string value) => value.IndexOfAny(new[] { '"', '\r', '\n' }) < 0;

    private static List<Action> Actions(MsiDatabase db)
    {
        var actions = new List<Action>();
        if (!db.TableExists("CustomAction")) return actions;

        using var view = db.OpenView("SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction`");
        for (var record = view.Fetch(); record != null; record = view.Fetch())
        {
            using (record)
            {
                actions.Add(new Action(record.GetString(1), record.GetInteger(2), record.GetString(3), record.GetString(4)));
            }
        }
        return actions;
    }

    private static List<string[]> Rows(MsiDatabase db, string table, string sql, int columns)
    {
        var rows = new List<string[]>();
        if (!db.TableExists(table)) return rows;

        using var view = db.OpenView(sql);
        for (var record = view.Fetch(); record != null; record = view.Fetch())
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns).Select(record.GetString).ToArray());
            }
        }
        return rows;
    }

    private static bool SearchesAreCimipkgs(MsiDatabase db)
    {
        var appSearch = Rows(db, "AppSearch", "SELECT `Property`, `Signature_` FROM `AppSearch`", 2);
        var signatures = Rows(db, "Signature", "SELECT `Signature`, `FileName` FROM `Signature`", 2);
        var folders = Rows(db, "DrLocator", "SELECT `Signature_`, `Parent`, `Path` FROM `DrLocator`", 3);

        // These locators take precedence over a folder search.
        var others = new[] { "RegLocator", "IniLocator", "CompLocator" }
            .SelectMany(t => Rows(db, t, $"SELECT `Signature_` FROM `{t}`", 1))
            .Select(r => r[0])
            .ToHashSet();

        foreach (var row in appSearch.Where(r => Protected.Contains(r[0])))
        {
            if (!Searches.Any(s => s.Property == row[0] && s.Signature == row[1])) return false;
        }

        return Searches.All(s => !others.Contains(s.Signature)
            && signatures.Where(r => r[0] == s.Signature).All(r => r[1] == "pwsh.exe")
            && folders.Where(r => r[0] == s.Signature).All(r => r[1] == "" && r[2] == s.Path));
    }

    private static bool DirectoriesArePlain(MsiDatabase db) =>
        Rows(db, "Directory", "SELECT `DefaultDir` FROM `Directory`", 1).All(r => IsPlain(r[0]));
}
