using System.Text;
using System.Text.Json;

using EMMA.Domain;

namespace EMMA.Application.Pipelines;

/// <content>Downloads of torrents: the backend fetches the files, this pipeline follows it.</content>
public sealed partial class DownloadPipeline
{
    private static byte[] RecordOf(string hash) =>
        Encoding.UTF8.GetBytes($"{{\"hash\":\"{JsonEncodedText.Encode(hash)}\"}}");

    /// <summary>
    /// Stores a torrent leaf: adds it to the backend and follows it until it is complete. Bytes that stop arriving put
    /// the job in <see cref="DownloadState.Stalled"/> (and back to running when they resume) instead of failing it.
    /// What the leaf keeps is a record of the torrent's hash; the media stays in the backend's folder.
    /// </summary>
    private async Task<DownloadItem> DownloadTorrentAsync(DownloadJob job, DownloadItem item, Asset asset, CancellationToken cancellationToken)
    {
        DownloadState shown = DownloadState.Running;
        long before = job.BytesDownloaded;

        async Task ReportAsync(TorrentInfo info, bool stalled, CancellationToken token)
        {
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

        string file = FileNameOf(item.Node, item.Role);
        byte[] record = RecordOf(done.Value.Hash);
        try
        {
            await files.WriteAsync(file, record, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            return await this.FailedItemAsync(item, $"The file could not be written: {exception.Message}", cancellationToken).ConfigureAwait(false);
        }

        // Known gap: deleting the download removes this record but leaves the torrent and its files in the backend.
        DownloadItem stored = Stored(item, file, PlaybackVocabulary.TorrentDownloadMime, done.Value.Files.Sum(candidate => candidate.Size));
        await jobs.UpdateItemAsync(stored, cancellationToken).ConfigureAwait(false);
        return stored;
    }
}
