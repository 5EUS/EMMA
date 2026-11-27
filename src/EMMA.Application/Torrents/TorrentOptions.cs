namespace EMMA.Application.Torrents;

/// <summary>Limits for working with the torrent backend.</summary>
/// <param name="MetadataWait">How long to wait for a magnet's file list.</param>
/// <param name="PollInterval">How often to ask the backend while waiting.</param>
/// <param name="ReadPatience">How long one read of a file that is still downloading may wait for its bytes. Long on purpose: a stall of seconds or minutes should show as buffering in the player, not as an error.</param>
/// <param name="StallAfter">How long a torrent may go without new bytes before a download of it counts as stalled.</param>
/// <param name="OpenWait">How long to wait for the backend to create the file on disk: it does so when the first pieces arrive, not when the torrent is added.</param>
public sealed record TorrentOptions(TimeSpan MetadataWait, TimeSpan PollInterval, TimeSpan ReadPatience, TimeSpan StallAfter, TimeSpan OpenWait)
{
    /// <summary>Gets the defaults.</summary>
    public static TorrentOptions Default { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45));
}
