using EMMA.Domain;

namespace EMMA.Application.Ports;

/// <summary>
/// A torrent client the host drives, such as qBittorrent. When none is connected the host uses a stand-in that is not
/// connected and refuses everything with <see cref="ErrorCode.Unsupported"/>, so callers see the capability as off.
/// </summary>
public interface ITorrentBackendPort
{
    /// <summary>Tells whether a backend is configured.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns><see langword="true"/> when a backend is configured.</returns>
    Task<bool> IsConnectedAsync(CancellationToken cancellationToken);

    /// <summary>Adds a torrent, or finds it when it is already there.</summary>
    /// <param name="source">The file or magnet.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The torrent, or why it could not be added.</returns>
    Task<Outcome<TorrentInfo>> AddAsync(TorrentSource source, CancellationToken cancellationToken);

    /// <summary>Reads the current state of a torrent.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The torrent, or why it could not be read.</returns>
    Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken);

    /// <summary>Asks the backend to fetch one file first and in order, so its start can be played early.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="fileIndex">The file to play.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Nothing, or why the request failed.</returns>
    Task<Outcome<bool>> PrepareForStreamingAsync(string hash, int fileIndex, CancellationToken cancellationToken);

    /// <summary>Counts the bytes of a file that can be read without a gap from an offset.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="fileIndex">The file.</param>
    /// <param name="offset">Where the read would start.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The number of bytes downloaded from <paramref name="offset"/> on without a gap; 0 when the byte at the offset has not arrived.</returns>
    Task<Outcome<long>> ContiguousBytesAsync(string hash, int fileIndex, long offset, CancellationToken cancellationToken);

    /// <summary>Opens the file on this machine, shared so the backend can keep writing to it.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="fileIndex">The file.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A stream to read from, or why the file is not reachable.</returns>
    Task<Outcome<Stream>> OpenFileAsync(string hash, int fileIndex, CancellationToken cancellationToken);

    /// <summary>Removes a torrent from the backend, so it stops downloading and seeding.</summary>
    /// <param name="hash">The info hash.</param>
    /// <param name="deleteFiles">Whether the downloaded files are deleted too.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Nothing, or why the request failed. A torrent the backend does not have is not a failure.</returns>
    Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken);
}
