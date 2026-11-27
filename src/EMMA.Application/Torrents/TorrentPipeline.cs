using EMMA.Application.Ports;
using EMMA.Application.Streaming;
using EMMA.Domain;

namespace EMMA.Application.Torrents;

/// <summary>
/// Hands torrents a plugin resolved to the connected backend and serves their files while they download. With no
/// backend connected every call fails with <see cref="ErrorCode.Unsupported"/>, which is how clients learn the
/// capability is off.
/// </summary>
/// <param name="backend">The torrent client.</param>
/// <param name="credentials">Where the backend login is kept.</param>
/// <param name="fetcher">Fetches a <c>.torrent</c> a plugin points to.</param>
/// <param name="policies">What each plugin may reach.</param>
/// <param name="options">Limits.</param>
/// <param name="time">The time source.</param>
public sealed class TorrentPipeline(
    ITorrentBackendPort backend,
    ITorrentCredentialsPort credentials,
    IAssetFetcherPort fetcher,
    ICapabilityPolicyProvider policies,
    TorrentOptions options,
    TimeProvider time)
{
    private const int MaxMagnetLength = 8192;
    private const int MaxFieldLength = 1024;

    /// <summary>Tells whether an asset is a torrent: the role says so, or the file is a <c>.torrent</c>.</summary>
    /// <param name="role">The role the asset was resolved in.</param>
    /// <param name="asset">The asset.</param>
    /// <returns><see langword="true"/> for a torrent.</returns>
    public static bool IsTorrent(AssetRole role, Asset asset) =>
        string.Equals(role.Value, PlaybackVocabulary.TorrentRole, StringComparison.Ordinal)
        || string.Equals(asset.Mime, PlaybackVocabulary.TorrentMime, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells whether a backend is connected.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns><see langword="true"/> when torrents can be used.</returns>
    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken) => backend.IsConnectedAsync(cancellationToken);

    /// <summary>Reads the stored backend login.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The login, or <see langword="null"/> when none is stored. Callers must not pass its secrets on.</returns>
    public Task<TorrentCredentials?> GetCredentialsAsync(CancellationToken cancellationToken) => credentials.GetAsync(cancellationToken);

    /// <summary>Replaces the stored backend login; the backend is reconnected on the next call.</summary>
    /// <param name="login">The new login, or <see langword="null"/> to disconnect.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the login is stored.</returns>
    public Task SetCredentialsAsync(TorrentCredentials? login, CancellationToken cancellationToken) => credentials.SetAsync(login, cancellationToken);

    /// <summary>Changes the backend login; the backend is reconnected on the next call.</summary>
    /// <param name="update">The change.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The login now stored (<see langword="null"/> after a disconnect), or why the change was refused.</returns>
    public async Task<Outcome<TorrentCredentials?>> UpdateCredentialsAsync(TorrentCredentialsUpdate update, CancellationToken cancellationToken)
    {
        if (update.BaseUrl is null)
        {
            await credentials.SetAsync(null, cancellationToken).ConfigureAwait(false);
            return Outcome.Success<TorrentCredentials?>(null);
        }

        string? problem = Problem(update);
        if (problem is not null)
        {
            return Outcome.Failure<TorrentCredentials?>(ErrorCode.InvalidArgument, problem);
        }

        TorrentCredentials? current = await credentials.GetAsync(cancellationToken).ConfigureAwait(false);
        TorrentCredentials merged = new(
            update.BaseUrl,
            Clean(update.Username),
            update.Password is null ? current?.Password : Clean(update.Password),
            update.Token is null ? current?.Token : Clean(update.Token),
            Clean(update.PathFrom),
            Clean(update.PathTo));
        await credentials.SetAsync(merged, cancellationToken).ConfigureAwait(false);
        return Outcome.Success<TorrentCredentials?>(merged);
    }

    /// <summary>Adds a torrent a plugin resolved.</summary>
    /// <param name="plugin">The plugin that resolved it.</param>
    /// <param name="asset">An asset of the torrent role: a <c>.torrent</c> or a magnet prop.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The torrent, or why it could not be added.</returns>
    public async Task<Outcome<TorrentInfo>> AddAsync(PluginId plugin, Asset asset, CancellationToken cancellationToken)
    {
        if (!await backend.IsConnectedAsync(cancellationToken).ConfigureAwait(false))
        {
            return Outcome.Failure<TorrentInfo>(ErrorCode.Unsupported, "No torrent backend is connected.");
        }

        Outcome<TorrentSource> source = await this.SourceOfAsync(plugin, asset, cancellationToken).ConfigureAwait(false);
        return source.IsSuccess
            ? await backend.AddAsync(source.Value, cancellationToken).ConfigureAwait(false)
            : Outcome.Failure<TorrentInfo>(source.Error);
    }

    /// <summary>Removes a torrent from the backend.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="deleteFiles">Whether its downloaded files go too.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Nothing, or why the backend refused.</returns>
    public Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken) => backend.RemoveAsync(hash, deleteFiles, cancellationToken);

    /// <summary>Reads a torrent's state.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The torrent, or why it could not be read.</returns>
    public Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken) => backend.GetAsync(hash, cancellationToken);

    /// <summary>
    /// Adds a torrent and picks the file to play: waits for a magnet's file list, takes the largest file, and asks the
    /// backend to fetch it first and in order.
    /// </summary>
    /// <param name="plugin">The plugin that resolved the torrent.</param>
    /// <param name="asset">An asset of the torrent role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>How to read the file while it downloads.</returns>
    public async Task<Outcome<TorrentDelivery>> PrepareStreamAsync(PluginId plugin, Asset asset, CancellationToken cancellationToken)
    {
        Outcome<TorrentInfo> added = await this.AddAsync(plugin, asset, cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            return Outcome.Failure<TorrentDelivery>(added.Error);
        }

        TorrentInfo info = added.Value;
        DateTimeOffset giveUp = time.GetUtcNow() + options.MetadataWait;
        while (!info.MetadataReady)
        {
            if (time.GetUtcNow() >= giveUp)
            {
                return Outcome.Failure<TorrentDelivery>(ErrorCode.Unavailable, "The torrent's file list has not arrived yet.");
            }

            await Task.Delay(options.PollInterval, time, cancellationToken).ConfigureAwait(false);
            Outcome<TorrentInfo> polled = await backend.GetAsync(info.Hash, cancellationToken).ConfigureAwait(false);
            if (!polled.IsSuccess)
            {
                return Outcome.Failure<TorrentDelivery>(polled.Error);
            }

            info = polled.Value;
        }

        // Known gap: the largest file is a guess at "the video"; a plugin should be able to name the file.
        TorrentFileInfo? file = info.Files.OrderByDescending(candidate => candidate.Size).FirstOrDefault();
        if (file is null)
        {
            return Outcome.Failure<TorrentDelivery>(ErrorCode.NotFound, "The torrent has no files.");
        }

        Outcome<bool> prepared = await backend.PrepareForStreamingAsync(info.Hash, file.Index, cancellationToken).ConfigureAwait(false);
        return prepared.IsSuccess
            ? Outcome.Success(new TorrentDelivery(info.Hash, file.Index, file.Size))
            : Outcome.Failure<TorrentDelivery>(prepared.Error);
    }

    /// <summary>
    /// Adds a torrent and follows it until every file is downloaded, telling the caller each time the backend is asked.
    /// A torrent whose bytes stop arriving for <see cref="TorrentOptions.StallAfter"/> is reported as stalled, and is
    /// waited for however long that lasts: it may get peers again. Only the caller's token or a backend problem ends it.
    /// </summary>
    /// <param name="plugin">The plugin that resolved the torrent.</param>
    /// <param name="asset">An asset of the torrent role.</param>
    /// <param name="report">Called with the torrent as the backend last reported it and whether it is stalled; cancelled with the download.</param>
    /// <param name="cancellationToken">Cancels the wait; the torrent stays in the backend.</param>
    /// <returns>The finished torrent, or why it cannot be finished.</returns>
    public async Task<Outcome<TorrentInfo>> DownloadAsync(PluginId plugin, Asset asset, Func<TorrentInfo, bool, CancellationToken, Task> report, CancellationToken cancellationToken)
    {
        Outcome<TorrentInfo> added = await this.AddAsync(plugin, asset, cancellationToken).ConfigureAwait(false);
        TorrentInfo? info = added.IsSuccess ? added.Value : null;
        double best = -1;
        DateTimeOffset moved = time.GetUtcNow();
        while (info is not null)
        {
            if (info.Problem is not null)
            {
                return Outcome.Failure<TorrentInfo>(ErrorCode.Unavailable, info.Problem);
            }

            DateTimeOffset now = time.GetUtcNow();
            if (info.Progress > best)
            {
                best = info.Progress;
                moved = now;
            }

            await report(info, now - moved >= options.StallAfter, cancellationToken).ConfigureAwait(false);
            if (info.MetadataReady && info.Progress >= 1)
            {
                return Outcome.Success(info);
            }

            await Task.Delay(options.PollInterval, time, cancellationToken).ConfigureAwait(false);
            Outcome<TorrentInfo> polled = await backend.GetAsync(info.Hash, cancellationToken).ConfigureAwait(false);
            if (!polled.IsSuccess)
            {
                return polled;
            }

            info = polled.Value;
        }

        return added;
    }

    /// <summary>Opens a torrent file for reading while it downloads.</summary>
    /// <param name="delivery">The file.</param>
    /// <param name="range">The part wanted, or <see langword="null"/> for all of it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A stream that waits for bytes that have not arrived, with the offset it starts at and its length.</returns>
    internal async Task<Outcome<(Stream Body, long Start, long Length)>> OpenReadAsync(TorrentDelivery delivery, ByteRange? range, CancellationToken cancellationToken)
    {
        long start = range?.Start ?? 0;
        long end = Math.Min(delivery.Size, range?.Length is { } wanted ? start + wanted : delivery.Size);
        if (start >= delivery.Size)
        {
            return Outcome.Success((Stream.Null, start, 0L));
        }

        Outcome<Stream> file = await this.OpenWhenPresentAsync(delivery, cancellationToken).ConfigureAwait(false);
        if (!file.IsSuccess)
        {
            return Outcome.Failure<(Stream, long, long)>(file.Error);
        }

        // The caller owns the stream the outcome carries and disposes it with the response.
#pragma warning disable CA2000, IDISP001
        GrowingFileStream body = new(file.Value, this.Available(delivery), start, end, options.PollInterval, options.ReadPatience, time);
#pragma warning restore CA2000, IDISP001
        return Outcome.Success<(Stream, long, long)>((body, start, end - start));
    }

    private static string? Clean(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string? Problem(TorrentCredentialsUpdate update)
    {
        if (update.BaseUrl is not { IsAbsoluteUri: true } url || (!string.Equals(url.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) && !string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)))
        {
            return "The torrent backend address must be an http or https URL.";
        }

        if (Array.Exists([update.Username, update.Password, update.PathFrom, update.PathTo], value => value?.Length > MaxFieldLength) || update.Token?.Length > MaxFieldLength)
        {
            return "A torrent backend setting is too long.";
        }

        return string.IsNullOrEmpty(update.PathFrom) != string.IsNullOrEmpty(update.PathTo)
            ? "The folder mapping needs both the backend's folder and this machine's folder."
            : null;
    }

    /// <summary>
    /// Opens the file, waiting while the backend has not created it yet: it does so when the first pieces arrive, so a
    /// player that asks right after the torrent was added would otherwise be told the file does not exist.
    /// </summary>
    private async Task<Outcome<Stream>> OpenWhenPresentAsync(TorrentDelivery delivery, CancellationToken cancellationToken)
    {
        DateTimeOffset giveUp = time.GetUtcNow() + options.OpenWait;
        while (true)
        {
            Outcome<Stream> file = await backend.OpenFileAsync(delivery.Hash, delivery.FileIndex, cancellationToken).ConfigureAwait(false);
            if (file.IsSuccess || file.Error.Code != ErrorCode.NotFound || time.GetUtcNow() >= giveUp)
            {
                return file;
            }

            await Task.Delay(options.PollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private Func<long, CancellationToken, Task<long>> Available(TorrentDelivery delivery) => async (offset, cancellationToken) =>
    {
        Outcome<long> ready = await backend.ContiguousBytesAsync(delivery.Hash, delivery.FileIndex, offset, cancellationToken).ConfigureAwait(false);
        return ready.IsSuccess ? ready.Value : throw new IOException(ready.Error.Message);
    };

    private async Task<Outcome<TorrentSource>> SourceOfAsync(PluginId plugin, Asset asset, CancellationToken cancellationToken)
    {
        if (asset.Props.FirstOrDefault(prop => string.Equals(prop.Key, PlaybackVocabulary.TorrentMagnet, StringComparison.Ordinal)) is { } magnet)
        {
            string link = magnet.Value.Text;
            return link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) && link.Length <= MaxMagnetLength
                ? Outcome.Success(TorrentSource.FromMagnet(link))
                : Outcome.Failure<TorrentSource>(ErrorCode.InvalidArgument, "The plugin returned an invalid magnet link.");
        }

        switch (asset.Delivery)
        {
            case InlineDelivery inline:
                return Outcome.Success(TorrentSource.FromFile(inline.Payload));
            case RemoteDelivery remote:
                Outcome<AssetPayload> fetched = await fetcher
                    .FetchAsync(remote, policies.GetPolicy(plugin), ContractLimits.MaxInlineAssetBytes, cancellationToken)
                    .ConfigureAwait(false);
                return fetched.IsSuccess
                    ? Outcome.Success(TorrentSource.FromFile(fetched.Value.Payload))
                    : Outcome.Failure<TorrentSource>(fetched.Error);
            default:
                return Outcome.Failure<TorrentSource>(ErrorCode.InvalidArgument, "A torrent asset must carry a file, a link or a magnet.");
        }
    }
}
