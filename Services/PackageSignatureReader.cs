using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace PkgInspector.Services;

/// <summary>The signer recorded in a signed .pkg's build-info.yaml.</summary>
public sealed record PackageSigner(string Subject, string Thumbprint, string Timestamp);

/// <summary>
/// Reads the nested <c>signature:</c> block cimipkg writes into build-info.yaml.
/// </summary>
public static class PackageSignatureReader
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>The signer, or null when the YAML has no such block.</summary>
    public static PackageSigner? Read(string yaml)
    {
        try
        {
            var signature = Deserializer.Deserialize<Document>(yaml)?.Signature;
            var subject = signature?.Certificate?.Subject;
            return string.IsNullOrEmpty(subject)
                ? null
                : new PackageSigner(subject, signature!.Certificate!.Thumbprint ?? "", signature.Timestamp ?? "");
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed class Document
    {
        public Block? Signature { get; set; }
    }

    private sealed class Block
    {
        public Certificate? Certificate { get; set; }
        public string? Timestamp { get; set; }
    }

    private sealed class Certificate
    {
        public string? Subject { get; set; }
        public string? Thumbprint { get; set; }
    }
}
