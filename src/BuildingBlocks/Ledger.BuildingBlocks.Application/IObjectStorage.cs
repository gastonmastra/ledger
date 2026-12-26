namespace Ledger.BuildingBlocks.Application;

/// <summary>
/// Stores files by key (e.g. "files/{id}.xlsx"). Writing to an existing key replaces it, so a
/// retried operation that uses a deterministic key leaves a single object.
/// </summary>
public interface IObjectStorage
{
    /// <param name="content">A seekable stream; it is read from its current position and not closed.</param>
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>The content (the caller disposes it), or null when there is nothing with that key.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);

    /// <summary>Deletes the object. Deleting a key that does not exist is not an error.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
