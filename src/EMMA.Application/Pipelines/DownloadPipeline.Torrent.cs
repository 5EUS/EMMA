using System.Text;
using System.Text.Json;

using EMMA.Domain;

namespace EMMA.Application.Pipelines;

/// <content>Downloads of torrents: the backend fetches the files, this pipeline follows it.</content>
public sealed partial class DownloadPipeline
{
    private static byte[] RecordOf(string hash) =>
        Encoding.UTF8.GetBytes($"{{\"hash\":\"{JsonEncodedText.Encode(hash)}\"}}");

    private static string? HashOf(byte[] record)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(record);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("hash", out JsonElement hash)
                && hash.ValueKind == JsonValueKind.String
                    ? hash.GetString()
                    : null;
        }
        catch (JsonException)
        {
            // Not a torrent record: the bytes of an ordinary stored asset.
            return null;
        }
    }

    /// <summary>
    /// Stores a torrent leaf: adds it to the backend and follows it until it is complete. Bytes that stop arriving put
    /// the job in <see cref="DownloadState.Stalled"/> (and back to running when they resume) instead of failing it.
    /// What the leaf keeps is a record of the torrent's hash; the media stays in the backend's folder.
    /// </summary>
    private async Task<DownloadItem> DownloadTorrentAsync(DownloadJob job, DownloadItem item, Asset asset, CancellationToken cancellationToken)
    {
        DownloadState shown = DownloadState.Running;
        long before = job.BytesDownloaded;

        string file = FileNameOf(item.Node, item.Role);
        bool recorded = false;

        async Task ReportAsync(TorrentInfo info, bool stalled, CancellationToken token)
        {
            if (!recorded)
            {
                // Written as soon as the hash is known, so cancelling or deleting can tell the backend which torrent to drop.
                await this.WriteRecordAsync(file, info.Hash, token).ConfigureAwait(false);
                recorded = true;
            }

            long bytes = before + (long)(info.Progress * info.Files.Sum(file => file.Size));
            DownloadState next = stalled ? DownloadState.Stalled : DownloadState.Running;
            DownloadJob changed = job with { State = next, BytesDownloaded = bytes, UpdatedAt = time.GetUtcNow() };
            if (!await jobs.TryTransitionAsync(changed, shown, token).ConfigureAwait(false))
            {
                // Paused, cancelled or deleted meanwhile; the runner is being stopped.
                throw new OperationCanceledException(token);
            }

            shown = next;
        }

        Outcome<TorrentInfo> done = await torrents.DownloadAsync(item.Node.Plugin, asset, ReportAsync, cancellationToken).ConfigureAwait(false);

        // The job carries on (or fails) from the running state, which is what the rest of the executor expects; this
        // does nothing when it is running already.
        await jobs.TryTransitionAsync(job with { State = DownloadState.Running, UpdatedAt = time.GetUtcNow() }, DownloadState.Stalled, cancellationToken).ConfigureAwait(false);

        if (!done.IsSuccess)
        {
            return await this.FailedItemAsync(item, done.Error.Message, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await this.WriteRecordAsync(file, done.Value.Hash, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            return await this.FailedItemAsync(item, $"The file could not be written: {exception.Message}", cancellationToken).ConfigureAwait(false);
        }

        DownloadItem stored = Stored(item, file, PlaybackVocabulary.TorrentDownloadMime, done.Value.Files.Sum(candidate => candidate.Size));
        await jobs.UpdateItemAsync(stored, cancellationToken).ConfigureAwait(false);
        return stored;
    }

    private Task WriteRecordAsync(string file, string hash, CancellationToken cancellationToken) =>
        files.WriteAsync(file, RecordOf(hash), cancellationToken);

    /// <summary>Names the record files of a job's leaves that are not stored: torrents that were started but not finished.</summary>
    private async Task<IReadOnlyList<string>> PartialTorrentFilesAsync(Guid id, CancellationToken cancellationToken) =>
        [.. (await jobs.ListItemsAsync(id, cancellationToken).ConfigureAwait(false)).Where(item => !item.IsStored).Select(item => FileNameOf(item.Node, item.Role)).Distinct(StringComparer.Ordinal)];

    /// <summary>Removes from the backend, with their files, the torrents the named files record. Files of anything else are ignored, and a backend that cannot be reached does not stop the caller.</summary>
    private async Task ForgetTorrentsAsync(IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        foreach (string name in names)
        {
            byte[]? bytes = await files.ReadAsync(name, cancellationToken).ConfigureAwait(false);
            if (bytes is not null && HashOf(bytes) is { } hash)
            {
                _ = await torrents.RemoveAsync(hash, deleteFiles: true, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
