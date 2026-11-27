using EMMA.Application.Ports;
using EMMA.Domain;

namespace EMMA.Application.Torrents;

/// <summary>The backend used when none is configured. It is not connected and refuses everything, so the capability reads as off.</summary>
public sealed class NoTorrentBackend : ITorrentBackendPort
{
    private const string Message = "No torrent backend is connected.";

    /// <inheritdoc/>
    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <inheritdoc/>
    public Task<Outcome<TorrentInfo>> AddAsync(TorrentSource source, CancellationToken cancellationToken) => Refuse<TorrentInfo>();

    /// <inheritdoc/>
    public Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken) => Refuse<TorrentInfo>();

    /// <inheritdoc/>
    public Task<Outcome<bool>> PrepareForStreamingAsync(string hash, int fileIndex, CancellationToken cancellationToken) => Refuse<bool>();

    /// <inheritdoc/>
    public Task<Outcome<long>> ContiguousBytesAsync(string hash, int fileIndex, long offset, CancellationToken cancellationToken) => Refuse<long>();

    /// <inheritdoc/>
    public Task<Outcome<Stream>> OpenFileAsync(string hash, int fileIndex, CancellationToken cancellationToken) => Refuse<Stream>();

    /// <inheritdoc/>
    public Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken) => Refuse<bool>();

    private static Task<Outcome<T>> Refuse<T>() => Task.FromResult(Outcome.Failure<T>(ErrorCode.Unsupported, Message));
}
