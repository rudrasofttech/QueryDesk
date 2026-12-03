using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace QueryDesk.Core.Storage;

public readonly record struct LoadResult<T>(T Value, string? Error)
{
    public bool IsSuccess => Error is null;
}

/// <summary>
/// Loads and saves one JSON document.
/// - Uses source-generated metadata (no reflection at startup).
/// - Writes atomically (temp file + rename) so a crash never leaves a half-written file.
/// - A file that fails to parse is copied to "*.invalid.bak" and reported, never silently replaced:
///   losing someone's saved connections because of a stray comma would be unacceptable.
/// </summary>
public sealed class JsonFileStore<T> where T : class, new()
{
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public JsonFileStore(string filePath, JsonTypeInfo<T> typeInfo)
    {
        FilePath = filePath;
        _typeInfo = typeInfo;
    }

    public string FilePath { get; }

    public bool Exists => File.Exists(FilePath);

    public async Task<LoadResult<T>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return new LoadResult<T>(new T(), null);
        }

        try
        {
            await using var stream = new FileStream(
                FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 4096, useAsync: true);

            if (stream.Length == 0)
            {
                return new LoadResult<T>(new T(), null);
            }

            var value = await JsonSerializer.DeserializeAsync(stream, _typeInfo, cancellationToken).ConfigureAwait(false);
            return new LoadResult<T>(value ?? new T(), null);
        }
        catch (JsonException ex)
        {
            TryBackupInvalidFile();
            var where = ex.LineNumber is { } line ? $" (line {line + 1})" : "";
            return new LoadResult<T>(new T(), $"{Path.GetFileName(FilePath)} is not valid JSON{where}: {ex.Message}");
        }
        catch (IOException ex)
        {
            return new LoadResult<T>(new T(), $"Could not read {Path.GetFileName(FilePath)}: {ex.Message}");
        }
    }

    public async Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tempPath = FilePath + ".tmp";

            await using (var stream = new FileStream(
                tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, value, _typeInfo, cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private void TryBackupInvalidFile()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".invalid.bak", overwrite: true);
        }
        catch (IOException)
        {
            // Best effort only; the original file is left untouched either way.
        }
    }
}
