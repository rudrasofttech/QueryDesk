using System.Text.RegularExpressions;

namespace QueryDesk.Core.Storage;

/// <summary>
/// Scratch .sql file lifecycle:
/// naming, path classification, empty cleanup, retention cleanup.
/// </summary>
public sealed class ScratchFiles
{
    private static readonly Regex QueryName = new(@"^Query\s+(?<n>\d+)\.sql$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly string _defaultScratchDirectory;
    private readonly Func<string?>? _scratchFolderOverride;

    public ScratchFiles(AppPaths paths, Func<string?>? scratchFolderOverride = null)
    {
        _defaultScratchDirectory = Path.GetFullPath(paths.ScratchDirectory);
        _scratchFolderOverride = scratchFolderOverride;
    }

    public string ScratchDirectory => ResolveScratchDirectory();

    public string ContextDirectory => Path.Combine(ResolveScratchDirectory(), ".querydesk");

    public async Task<string> CreateNextFreeAsync(CancellationToken cancellationToken = default)
    {
        var scratchDirectory = ResolveScratchDirectory();
        Directory.CreateDirectory(scratchDirectory);

        var used = new HashSet<int>();
        foreach (var file in Directory.EnumerateFiles(scratchDirectory, "Query *.sql", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var match = QueryName.Match(name);
            if (match.Success && int.TryParse(match.Groups["n"].Value, out var n) && n > 0)
            {
                used.Add(n);
            }
        }

        var next = 1;
        while (used.Contains(next))
        {
            next++;
        }

        var path = Path.Combine(scratchDirectory, $"Query {next}.sql");
        await using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.ReadWrite,
            bufferSize: 1,
            useAsync: true);
        await stream.FlushAsync(cancellationToken);

        return path;
    }

    public bool IsScratch(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var scratchDirectory = ResolveScratchDirectory();
        var full = Path.GetFullPath(path);
        if (string.Equals(full, scratchDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return full.StartsWith(EnsureTrailingSeparator(scratchDirectory), StringComparison.OrdinalIgnoreCase);
    }

    public async Task DeleteIfEmptyOrWhitespaceAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var text = await File.ReadAllTextAsync(path, cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best effort.
            }
            catch (UnauthorizedAccessException)
            {
                // Best effort.
            }
        }
    }

    public Task CleanupAsync(IEnumerable<string?> openPaths, int retentionDays, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                try
                {
                    if (retentionDays <= 0)
                    {
                        return;
                    }

                    var scratchDirectory = ResolveScratchDirectory();
                    if (!Directory.Exists(scratchDirectory))
                    {
                        return;
                    }

                    var open = new HashSet<string>(
                        openPaths
                            .Where(p => !string.IsNullOrWhiteSpace(p))
                            .Select(p => Path.GetFullPath(p!)),
                        StringComparer.OrdinalIgnoreCase);

                    var cutoffUtc = DateTime.UtcNow.AddDays(-retentionDays);

                    foreach (var file in Directory.EnumerateFiles(scratchDirectory, "*.sql", SearchOption.TopDirectoryOnly))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var full = Path.GetFullPath(file);
                        if (open.Contains(full))
                        {
                            continue;
                        }

                        DateTime lastWriteUtc;
                        try
                        {
                            lastWriteUtc = File.GetLastWriteTimeUtc(full);
                        }
                        catch (IOException)
                        {
                            continue;
                        }

                        if (lastWriteUtc > cutoffUtc)
                        {
                            continue;
                        }

                        try
                        {
                            File.Delete(full);
                        }
                        catch (IOException)
                        {
                            // Never throw from cleanup.
                        }
                        catch (UnauthorizedAccessException)
                        {
                            // Never throw from cleanup.
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                    // Never throw from cleanup.
                }
            },
            cancellationToken);

    private string ResolveScratchDirectory()
    {
        var overridePath = _scratchFolderOverride?.Invoke();
        return string.IsNullOrWhiteSpace(overridePath)
            ? _defaultScratchDirectory
            : Path.GetFullPath(overridePath);
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
}