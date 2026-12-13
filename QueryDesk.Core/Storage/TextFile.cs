using System.Security.Cryptography;
using System.Text;

namespace QueryDesk.Core.Storage;

/// <summary>
/// Shared text-file helpers for WPF and future non-UI hosts.
/// - Reads text with BOM-aware encoding detection.
/// - Writes atomically (temp file + move).
/// - Hashes normalized decoded text (encoding/BOM/CRLF differences ignored).
/// </summary>
public static class TextFile
{
    public readonly record struct ReadResult(string Text, Encoding Encoding);

    public static async Task<ReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 4096,
            useAsync: true);

        var encoding = await DetectEncodingAsync(stream, cancellationToken);
        stream.Position = 0;

        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        var text = await ReadAllTextAsync(reader, cancellationToken);
        var effective = NormalizeEncodingForWrite(reader.CurrentEncoding, encoding);

        return new ReadResult(text, effective);
    }

    public static async Task WriteAtomicAsync(string path, string text, Encoding encoding, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = Path.Combine(
            Path.GetDirectoryName(path)!,
            $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            await using (var writer = new StreamWriter(stream, encoding))
            {
                await writer.WriteAsync(text.AsMemory(), cancellationToken);
                await writer.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
                // Best effort only.
            }
        }
    }

    public static string HashText(string text)
    {
        var normalized = NormalizeLineEndings(text);
        var bytes = Encoding.UTF8.GetBytes(normalized);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    public static async Task<string?> TryHashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var read = await ReadAsync(path, cancellationToken);
        return HashText(read.Text);
    }

    private static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

    private static async Task<string> ReadAllTextAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (count == 0)
            {
                break;
            }

            builder.Append(buffer, 0, count);
        }

        return builder.ToString();
    }

    private static async Task<Encoding> DetectEncodingAsync(Stream stream, CancellationToken cancellationToken)
    {
        var probe = new byte[4];
        var read = await stream.ReadAsync(probe.AsMemory(0, probe.Length), cancellationToken);
        stream.Position = 0;

        if (read >= 3 && probe[0] == 0xEF && probe[1] == 0xBB && probe[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        }

        if (read >= 2 && probe[0] == 0xFF && probe[1] == 0xFE)
        {
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        }

        if (read >= 2 && probe[0] == 0xFE && probe[1] == 0xFF)
        {
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static Encoding NormalizeEncodingForWrite(Encoding detectedByReader, Encoding bomDetected)
    {
        if (detectedByReader is UTF8Encoding)
        {
            return bomDetected is UTF8Encoding utf8 ? utf8 : new UTF8Encoding(false);
        }

        if (detectedByReader is UnicodeEncoding u16)
        {
            return new UnicodeEncoding(bigEndian: u16.CodePage == 1201, byteOrderMark: true);
        }

        return detectedByReader;
    }
}