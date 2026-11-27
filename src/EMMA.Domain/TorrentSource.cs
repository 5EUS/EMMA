namespace EMMA.Domain;

/// <summary>What a plugin hands the host to start a torrent: the bytes of a <c>.torrent</c> file, or a magnet link.</summary>
public sealed record TorrentSource
{
    private TorrentSource(ReadOnlyMemory<byte> file, string? magnet)
    {
        this.File = file;
        this.Magnet = magnet;
    }

    /// <summary>Gets the bytes of the <c>.torrent</c> file; empty for a magnet.</summary>
    public ReadOnlyMemory<byte> File { get; }

    /// <summary>Gets the magnet link; <see langword="null"/> for a file.</summary>
    public string? Magnet { get; }

    /// <summary>Creates a source from a <c>.torrent</c> file.</summary>
    /// <param name="file">The file's bytes.</param>
    /// <returns>The source.</returns>
    public static TorrentSource FromFile(ReadOnlyMemory<byte> file) => new(file, null);

    /// <summary>Creates a source from a magnet link.</summary>
    /// <param name="magnet">The link, starting with <c>magnet:</c>.</param>
    /// <returns>The source.</returns>
    public static TorrentSource FromMagnet(string magnet) => new(ReadOnlyMemory<byte>.Empty, magnet);
}
