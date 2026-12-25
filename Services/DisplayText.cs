using System.Globalization;
using System.Text;

namespace PkgInspector.Services;

/// <summary>Makes text taken from a package safe to show.</summary>
public static class DisplayText
{
    /// <summary>
    /// Writes control, formatting (including bidirectional overrides) and line
    /// separator characters as \uXXXX, so a value cannot add lines, drive the
    /// terminal or reorder the text around it.
    /// </summary>
    public static string Escape(string? value)
    {
        var result = new StringBuilder();
        foreach (var c in value ?? string.Empty)
        {
            var hidden = char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            if (hidden) result.Append($"\\u{(int)c:X4}");
            else result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>One field of the '|'-separated quiet output; contains no '|'.</summary>
    public static string Field(string? value) => Escape(value).Replace("|", "\\u007C");
}
