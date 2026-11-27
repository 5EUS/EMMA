using EMMA.Application.Ports;
using EMMA.Application.Torrents;
using EMMA.Domain;

namespace EMMA.Infrastructure.Torrents;

/// <summary>
/// The torrent backend the host uses: whichever the stored login describes, or none. It also stores the login, so
/// changing it takes effect on the next call without a restart. With no login every call is refused as unsupported.
/// </summary>
/// <param name="store">Where the login is kept.</param>
/// <param name="create">Builds a backend for a login.</param>
public sealed class TorrentBackendSelector(ITorrentCredentialsPort store, Func<TorrentCredentials, ITorrentBackendPort> create)
    : ITorrentBackendPort, ITorrentCredentialsPort, IDisposable
{
    private readonly NoTorrentBackend none = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private ITorrentBackendPort? current;
    private bool loaded;

    /// <inheritdoc/>
    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken) =>
        await this.CurrentAsync(cancellationToken).ConfigureAwait(false) is { } backend && await backend.IsConnectedAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<TorrentInfo>> AddAsync(TorrentSource source, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).AddAsync(source, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).GetAsync(hash, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<bool>> PrepareForStreamingAsync(string hash, int fileIndex, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).PrepareForStreamingAsync(hash, fileIndex, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).RemoveAsync(hash, deleteFiles, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<long>> ContiguousBytesAsync(string hash, int fileIndex, long offset, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).ContiguousBytesAsync(hash, fileIndex, offset, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<Outcome<Stream>> OpenFileAsync(string hash, int fileIndex, CancellationToken cancellationToken) =>
        await (await this.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? this.none).OpenFileAsync(hash, fileIndex, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public Task<TorrentCredentials?> GetAsync(CancellationToken cancellationToken) => store.GetAsync(cancellationToken);

    /// <inheritdoc/>
    public async Task SetAsync(TorrentCredentials? credentials, CancellationToken cancellationToken)
    {
        await store.SetAsync(credentials, cancellationToken).ConfigureAwait(false);
        await this.gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (this.current as IDisposable)?.Dispose();
            this.current = null;
            this.loaded = false;
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        (this.current as IDisposable)?.Dispose();
        this.gate.Dispose();
    }

    private async Task<ITorrentBackendPort?> CurrentAsync(CancellationToken cancellationToken)
    {
        await this.gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!this.loaded)
            {
                TorrentCredentials? credentials = await store.GetAsync(cancellationToken).ConfigureAwait(false);
                this.current = credentials is null ? null : create(credentials);
                this.loaded = true;
            }

            return this.current;
        }
        finally
        {
            this.gate.Release();
        }
    }
}
