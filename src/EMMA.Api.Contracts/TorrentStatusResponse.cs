namespace EMMA.Api.Contracts;

/// <summary>Whether the host can use torrents. Clients hide the torrent actions when it cannot.</summary>
/// <param name="Connected">Whether a torrent backend is connected.</param>
public sealed record TorrentStatusResponse(bool Connected);
