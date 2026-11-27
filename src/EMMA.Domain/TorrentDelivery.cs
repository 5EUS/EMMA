namespace EMMA.Domain;

/// <summary>One file of a torrent the backend is downloading, readable while it is still arriving.</summary>
/// <param name="Hash">The torrent's info hash.</param>
/// <param name="FileIndex">The file's position in the torrent.</param>
/// <param name="Size">The file's final size in bytes.</param>
public sealed record TorrentDelivery(string Hash, int FileIndex, long Size) : AssetDelivery;
