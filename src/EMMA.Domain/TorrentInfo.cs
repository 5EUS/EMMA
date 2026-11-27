namespace EMMA.Domain;

/// <summary>A torrent the backend knows about.</summary>
/// <param name="Hash">The info hash, lower-case hex.</param>
/// <param name="Name">The torrent's name.</param>
/// <param name="MetadataReady">Whether the file list is known. A magnet has none until the backend has fetched it.</param>
/// <param name="Progress">How much of the whole is downloaded, from 0 to 1.</param>
/// <param name="Files">The files; empty until <paramref name="MetadataReady"/>.</param>
public sealed record TorrentInfo(string Hash, string Name, bool MetadataReady, double Progress, IReadOnlyList<TorrentFileInfo> Files);
