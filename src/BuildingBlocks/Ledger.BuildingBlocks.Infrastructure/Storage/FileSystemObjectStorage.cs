using Ledger.BuildingBlocks.Application;

namespace Ledger.BuildingBlocks.Infrastructure.Storage;

/// <summary>Objects as files under one folder. For development and tests.</summary>
public sealed class FileSystemObjectStorage : IObjectStorage
{
    private readonly string _root;

    public FileSystemObjectStorage(string? rootPath)
    {
        var root = string.IsNullOrWhiteSpace(rootPath)
            ? Path.Combine(Path.GetTempPath(), "ledger-object-storage")
            : rootPath;

        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written aside and moved into place: a reader never sees half a file.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        try
        {
            await using (var file = File.Create(temporary))
                await content.CopyToAsync(file, cancellationToken);

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return Task.FromResult<Stream?>(new FileStream(
                PathOf(key), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathOf(key);

        if (File.Exists(path))
            File.Delete(path);

        return Task.CompletedTask;
    }

    private string PathOf(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var path = Path.GetFullPath(Path.Combine(_root, key));

        if (!path.StartsWith(_root, StringComparison.Ordinal) || path.Length == _root.Length)
            throw new ArgumentException($"The key '{key}' is outside the storage folder.", nameof(key));

        return path;
    }
}
