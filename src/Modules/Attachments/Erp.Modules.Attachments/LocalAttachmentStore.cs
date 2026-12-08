using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Erp.Modules.Attachments.Contracts;
using Microsoft.Extensions.Configuration;

namespace Erp.Modules.Attachments;

/// <summary>
/// Keeps attachment bytes on a local volume (the demo and ./erp verify; setting <c>Erp:Attachments:Root</c>,
/// by default a folder beside the application). One folder per tenant, one file per attachment, the file
/// named by a random identifier the store makes: <c>{root}/{tenant}/{id}</c>. A path is built only from a
/// tenant identifier the session supplied and an identifier the store itself made (parsed back from the
/// stored key as exactly 32 hex digits), so no client name, extension or path reaches the file system.
/// A key made for one tenant opens nothing for another (docs/decisions/p11-attachments-storage.md).
/// </summary>
internal sealed partial class LocalAttachmentStore : IAttachmentStore, IAttachmentPurge
{
    private const int Buffer = 81920;
    private readonly string _root;

    public LocalAttachmentStore(IConfiguration configuration)
        : this(AttachmentsRoot(configuration))
    {
    }

    /// <summary>A store on <paramref name="root"/> (the attachments' root, or the exports' own root).</summary>
    internal LocalAttachmentStore(string root)
    {
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    /// <summary>The attachments' root: setting <c>Erp:Attachments:Root</c>, by default a folder beside the application.</summary>
    internal static string AttachmentsRoot(IConfiguration configuration)
    {
        var configured = configuration["Erp:Attachments:Root"];
        return string.IsNullOrWhiteSpace(configured) ? Path.Combine(AppContext.BaseDirectory, "attachments-data") : configured;
    }

    /// <summary>The full exports' root (p14): setting <c>Erp:Exports:Root</c>, by default a sibling of the attachments' root
    /// (its name with "-exports" after it), never inside it.</summary>
    internal static string ExportsRoot(IConfiguration configuration)
    {
        var configured = configuration["Erp:Exports:Root"];
        return string.IsNullOrWhiteSpace(configured) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(AttachmentsRoot(configuration))) + "-exports" : configured;
    }

    public async Task<StoredBlob> SaveAsync(Guid tenantId, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        var folder = FolderOf(tenantId);
        var id = Guid.NewGuid().ToString("N");
        var final = Path.Combine(folder, id);
        var partial = final + ".part";
        Directory.CreateDirectory(folder);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var head = new byte[(int)Math.Min(FileTypes.SampleBytes, maxBytes + 1)];
            var headLength = 0;
            long total = 0;
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, Buffer, FileOptions.Asynchronous))
            {
                var buffer = new byte[Buffer];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        throw new BlobTooLargeException(maxBytes);
                    }
                    if (headLength < head.Length)
                    {
                        var take = Math.Min(read, head.Length - headLength);
                        Array.Copy(buffer, 0, head, headLength, take);
                        headLength += take;
                    }
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                await file.FlushAsync(cancellationToken);
            }
            File.Move(partial, final);
            return new StoredBlob($"{tenantId:N}/{id}", total, Convert.ToHexStringLower(hash.GetHashAndReset()), head[..headLength]);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    public Task<Stream?> OpenAsync(Guid tenantId, string key, CancellationToken cancellationToken)
    {
        var path = PathOf(tenantId, key);
        Stream? stream = path is not null && File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Buffer, FileOptions.Asynchronous | FileOptions.SequentialScan)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(Guid tenantId, string key, CancellationToken cancellationToken)
    {
        if (PathOf(tenantId, key) is { } path)
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    public Task<(int Files, long Bytes)> DeleteWorkspaceAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        // The folder is built from the workspace's id alone (32 hex digits), never from a name.
        var folder = FolderOf(tenantId);
        if (!Directory.Exists(folder))
        {
            return Task.FromResult((0, 0L));
        }
        var files = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytes += new FileInfo(file).Length;
            File.Delete(file);
            files++;
        }
        Directory.Delete(folder, recursive: false);
        return Task.FromResult((files, bytes));
    }

    private string FolderOf(Guid tenantId) => Path.Combine(_root, tenantId.ToString("N"));

    /// <summary>The file of a key made for this tenant, or null for any other key.</summary>
    private string? PathOf(Guid tenantId, string key)
    {
        var match = KeyPattern().Match(key);
        return match.Success && match.Groups[1].Value == tenantId.ToString("N") ? Path.Combine(FolderOf(tenantId), match.Groups[2].Value) : null;
    }

    [GeneratedRegex("^([0-9a-f]{32})/([0-9a-f]{32})\\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

/// <summary>
/// The full exports' zips (p14, <see cref="IExportFileStore"/>): the same local store, on its own root
/// (<see cref="LocalAttachmentStore.ExportsRoot"/>), so no export zip sits in an attachment folder, where every file belongs to a row of
/// attachments.files.
/// </summary>
internal sealed class LocalExportFileStore(IConfiguration configuration) : IExportFileStore
{
    private readonly LocalAttachmentStore _files = new(LocalAttachmentStore.ExportsRoot(configuration));

    public Task<StoredBlob> SaveAsync(Guid tenantId, Stream content, long maxBytes, CancellationToken cancellationToken) =>
        _files.SaveAsync(tenantId, content, maxBytes, cancellationToken);

    public Task<Stream?> OpenAsync(Guid tenantId, string key, CancellationToken cancellationToken) => _files.OpenAsync(tenantId, key, cancellationToken);

    public Task DeleteAsync(Guid tenantId, string key, CancellationToken cancellationToken) => _files.DeleteAsync(tenantId, key, cancellationToken);

    /// <summary>Removes the workspace's export folder and the zips in it (p17: deleting a closed workspace after its retention period).</summary>
    internal Task<(int Files, long Bytes)> DeleteWorkspaceAsync(Guid tenantId, CancellationToken cancellationToken) => _files.DeleteWorkspaceAsync(tenantId, cancellationToken);
}

/// <summary>Deletes every stored file of one workspace (p17): its attachments and, when the export store is the local one, its export
/// zips (p14).</summary>
internal sealed class WorkspaceFilesPurge(IAttachmentPurge attachments, LocalExportFileStore? exports) : IAttachmentPurge
{
    public async Task<(int Files, long Bytes)> DeleteWorkspaceAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var (files, bytes) = await attachments.DeleteWorkspaceAsync(tenantId, cancellationToken);
        if (exports is not null)
        {
            var (exportFiles, exportBytes) = await exports.DeleteWorkspaceAsync(tenantId, cancellationToken);
            files += exportFiles;
            bytes += exportBytes;
        }
        return (files, bytes);
    }
}
