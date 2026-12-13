using System.Text;
using QueryDesk.Core.Storage;

namespace QueryDesk.Tests;

public class TextFileTests
{
    [Fact]
    public async Task Atomic_write_leaves_no_temp_file_behind()
    {
        using var dir = new TempDirectory();
        var path = dir.File("script.sql");

        await TextFile.WriteAtomicAsync(path, "select 1;", new UTF8Encoding(false));

        Assert.True(File.Exists(path));
        var leftovers = Directory.EnumerateFiles(dir.Path, "*.tmp", SearchOption.TopDirectoryOnly).ToList();
        Assert.Empty(leftovers);
    }

    [Fact]
    public async Task Encoding_is_preserved_utf8_without_bom()
    {
        using var dir = new TempDirectory();
        var path = dir.File("a.sql");
        await File.WriteAllTextAsync(path, "select 1;", new UTF8Encoding(false));

        var read = await TextFile.ReadAsync(path);
        await TextFile.WriteAtomicAsync(path, read.Text + "\nselect 2;", read.Encoding);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public async Task Encoding_is_preserved_utf8_with_bom()
    {
        using var dir = new TempDirectory();
        var path = dir.File("b.sql");
        await File.WriteAllTextAsync(path, "select 1;", new UTF8Encoding(true));

        var read = await TextFile.ReadAsync(path);
        await TextFile.WriteAtomicAsync(path, read.Text + "\nselect 2;", read.Encoding);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public async Task Encoding_is_preserved_utf16()
    {
        using var dir = new TempDirectory();
        var path = dir.File("c.sql");
        await File.WriteAllTextAsync(path, "select 1;", Encoding.Unicode);

        var read = await TextFile.ReadAsync(path);
        await TextFile.WriteAtomicAsync(path, read.Text + "\nselect 2;", read.Encoding);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE);
    }

    [Fact]
    public void Hash_ignores_bom_and_line_endings()
    {
        var a = "select 1;\r\nselect 2;\r\n";
        var b = "select 1;\nselect 2;\n";

        var hashA = TextFile.HashText(a);
        var hashB = TextFile.HashText(b);

        Assert.Equal(hashA, hashB);
    }
}

public class ScratchFilesTests
{
    [Fact]
    public async Task Next_free_name_skips_existing_files()
    {
        using var dir = new TempDirectory();
        var scratch = Path.Combine(dir.Path, "scratch");
        Directory.CreateDirectory(scratch);
        await File.WriteAllTextAsync(Path.Combine(scratch, "Query 1.sql"), "");
        await File.WriteAllTextAsync(Path.Combine(scratch, "Query 2.sql"), "");
        await File.WriteAllTextAsync(Path.Combine(scratch, "Query 4.sql"), "");

        var files = new ScratchFiles(new AppPaths(dir.Path, dir.Path, scratch));
        var path = await files.CreateNextFreeAsync();

        Assert.Equal(Path.Combine(scratch, "Query 3.sql"), path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void IsScratch_handles_case_and_relative_paths()
    {
        using var dir = new TempDirectory();
        var scratch = Path.Combine(dir.Path, "Scratch");
        Directory.CreateDirectory(scratch);

        var files = new ScratchFiles(new AppPaths(dir.Path, dir.Path, scratch));
        var nested = Path.Combine(scratch, "Folder", "Query 1.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);

        var relative = Path.GetRelativePath(Environment.CurrentDirectory, nested);

        Assert.True(files.IsScratch(nested.ToUpperInvariant()));
        Assert.True(files.IsScratch(relative));
        Assert.False(files.IsScratch(Path.Combine(dir.Path, "other", "x.sql")));
    }

    [Fact]
    public async Task Delete_if_empty_or_whitespace()
    {
        using var dir = new TempDirectory();
        var scratch = Path.Combine(dir.Path, "scratch");
        Directory.CreateDirectory(scratch);
        var files = new ScratchFiles(new AppPaths(dir.Path, dir.Path, scratch));

        var empty = Path.Combine(scratch, "Query 1.sql");
        await File.WriteAllTextAsync(empty, "   \r\n\t");
        await files.DeleteIfEmptyOrWhitespaceAsync(empty);
        Assert.False(File.Exists(empty));

        var nonEmpty = Path.Combine(scratch, "Query 2.sql");
        await File.WriteAllTextAsync(nonEmpty, "select 1;");
        await files.DeleteIfEmptyOrWhitespaceAsync(nonEmpty);
        Assert.True(File.Exists(nonEmpty));
    }

    [Fact]
    public async Task Cleanup_respects_retention_skips_open_and_skips_context_folder()
    {
        using var dir = new TempDirectory();
        var scratch = Path.Combine(dir.Path, "scratch");
        var context = Path.Combine(scratch, ".querydesk");
        Directory.CreateDirectory(scratch);
        Directory.CreateDirectory(context);

        var oldClosed = Path.Combine(scratch, "Query 1.sql");
        var oldOpen = Path.Combine(scratch, "Query 2.sql");
        var fresh = Path.Combine(scratch, "Query 3.sql");
        var contextFile = Path.Combine(context, "tabs.md");

        await File.WriteAllTextAsync(oldClosed, "select 1;");
        await File.WriteAllTextAsync(oldOpen, "select 2;");
        await File.WriteAllTextAsync(fresh, "select 3;");
        await File.WriteAllTextAsync(contextFile, "context");

        File.SetLastWriteTimeUtc(oldClosed, DateTime.UtcNow.AddDays(-40));
        File.SetLastWriteTimeUtc(oldOpen, DateTime.UtcNow.AddDays(-40));
        File.SetLastWriteTimeUtc(fresh, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(contextFile, DateTime.UtcNow.AddDays(-40));

        var files = new ScratchFiles(new AppPaths(dir.Path, dir.Path, scratch));
        await files.CleanupAsync([oldOpen], retentionDays: 30);

        Assert.False(File.Exists(oldClosed));
        Assert.True(File.Exists(oldOpen));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(contextFile));
    }
}