namespace EMMA.Domain;

/// <summary>One file inside a torrent.</summary>
/// <param name="Index">The file's position in the torrent.</param>
/// <param name="Path">The path inside the torrent.</param>
/// <param name="Size">The final size in bytes.</param>
/// <param name="Progress">How much of it is downloaded, from 0 to 1.</param>
public sealed record TorrentFileInfo(int Index, string Path, long Size, double Progress);
