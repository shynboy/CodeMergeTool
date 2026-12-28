using System.IO;
using System.Text;

namespace CodeMergeTool.Services;

public static class FileInspector
{
    private const int SampleSize = 8 * 1024;
    private const long MaxExactCountBytes = 16 * 1024 * 1024;

    private static readonly string[] SecretExtensions = [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore"];
    private static readonly string[] SecretNames = ["secrets.json", "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", ".npmrc", ".netrc", ".pgpass"];
    private static readonly string[] EnvTemplates = [".env.example", ".env.sample", ".env.template"];

    public static bool IsSensitive(string fileName)
    {
        if (EnvTemplates.Contains(fileName, StringComparer.OrdinalIgnoreCase)) return false;
        return fileName.Equals(".env", StringComparison.OrdinalIgnoreCase)
               || fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
               || SecretNames.Contains(fileName, StringComparer.OrdinalIgnoreCase)
               || SecretExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Detects binary content and counts characters the way the export decodes them.
    /// Very large text files report their byte length instead, so that a scan stays quick.
    /// </summary>
    public static (bool IsBinary, long Characters) Inspect(string path, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var sample = new byte[SampleSize];
        var read = stream.ReadAtLeast(sample, SampleSize, throwOnEndOfStream: false);
        if (LooksBinary(sample.AsSpan(0, read))) return (true, 0);
        if (stream.Length > MaxExactCountBytes) return (false, stream.Length);

        stream.Position = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[16 * 1024];
        long characters = 0;
        int count;
        while ((count = reader.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            characters += count;
        }
        return (false, characters);
    }

    private static bool LooksBinary(ReadOnlySpan<byte> sample)
    {
        // UTF-16 and UTF-32 text contains zero bytes but is announced by a byte order mark.
        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || sample.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])
            || sample.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF])) return false;
        return sample.Contains((byte)0);
    }
}
