namespace PkgInspector.Services;

/// <summary>
/// Decides which text from a package may become a link. Only absolute http and https
/// URLs do; file, UNC, relative and other schemes stay plain text.
/// </summary>
public static class WebLink
{
    public static bool IsWeb(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public static Uri? Parse(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && IsWeb(uri) ? uri : null;
}
