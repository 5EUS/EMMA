using EMMA.Application.Ports;
using EMMA.Domain;

namespace EMMA.TestSupport;

/// <summary>A torrent backend that holds one torrent whose single file has downloaded up to <see cref="Downloaded"/> bytes.</summary>
public sealed class FakeTorrentBackend : ITorrentBackendPort
{
    private readonly List<TorrentSource> added = [];
    private readonly List<int> prepared = [];
    private readonly List<(string Hash, bool DeleteFiles)> removed = [];
    private ReadOnlyMemory<byte> content;
    private byte[] disk = [];
    private long downloaded;

    /// <summary>Gets or sets a value indicating whether the backend counts as connected.</summary>
    public bool Connected { get; set; } = true;

    /// <summary>Gets or sets the whole file as it will be once downloaded.</summary>
    public ReadOnlyMemory<byte> Content
    {
        get => this.content;
        set
        {
            this.content = value;
            this.disk = new byte[value.Length];
            this.Downloaded = this.downloaded;
        }
    }

    /// <summary>Gets or sets how many bytes from the start of the file have arrived. The rest of the file reads as zeros, as in a pre-allocated file.</summary>
    public long Downloaded
    {
        get => this.downloaded;
        set
        {
            // Like a file the client is writing: what arrives shows up in streams that are already open.
            this.downloaded = value;
            int arrived = (int)Math.Min(value, this.content.Length);
            this.content.Span[..arrived].CopyTo(this.disk);
        }
    }

    /// <summary>Gets or sets a value indicating whether the file list is known yet.</summary>
    public bool MetadataReady { get; set; } = true;

    /// <summary>Gets or sets how many times opening the file still fails as not found, as it does until the first pieces arrive.</summary>
    public int MissingOpens { get; set; }

    /// <summary>Gets the sources that were added.</summary>
    public IReadOnlyList<TorrentSource> Added => this.added;

    /// <summary>Gets the files that were prepared for streaming.</summary>
    public IReadOnlyList<int> Prepared => this.prepared;

    /// <summary>Gets the hashes that were removed, with whether their files went too.</summary>
    public IReadOnlyList<(string Hash, bool DeleteFiles)> Removed => this.removed;

    /// <inheritdoc/>
    public Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken)
    {
        this.removed.Add((hash, deleteFiles));
        return Task.FromResult(Outcome.Success(true));
    }

    /// <inheritdoc/>
    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken) => Task.FromResult(this.Connected);

    /// <inheritdoc/>
    public Task<Outcome<TorrentInfo>> AddAsync(TorrentSource source, CancellationToken cancellationToken)
    {
        this.added.Add(source);
        return this.GetAsync("abc123", cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken)
    {
        double progress = this.Content.Length == 0 ? 0 : (double)this.Downloaded / this.Content.Length;
        IReadOnlyList<TorrentFileInfo> files = this.MetadataReady
            ? [new TorrentFileInfo(0, "small.txt", 3, 1), new TorrentFileInfo(1, "video.mkv", this.Content.Length, progress)]
            : [];
        return Task.FromResult(Outcome.Success(new TorrentInfo(hash, "Show", this.MetadataReady, progress, files)));
    }

    /// <inheritdoc/>
    public Task<Outcome<bool>> PrepareForStreamingAsync(string hash, int fileIndex, CancellationToken cancellationToken)
    {
        this.prepared.Add(fileIndex);
        return Task.FromResult(Outcome.Success(true));
    }

    /// <inheritdoc/>
    public Task<Outcome<long>> ContiguousBytesAsync(string hash, int fileIndex, long offset, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome.Success(Math.Max(0, Math.Min(this.Downloaded, this.Content.Length) - offset)));

    /// <inheritdoc/>
    public Task<Outcome<Stream>> OpenFileAsync(string hash, int fileIndex, CancellationToken cancellationToken)
    {
        if (this.MissingOpens > 0)
        {
            this.MissingOpens--;
            return Task.FromResult(Outcome.Failure<Stream>(ErrorCode.NotFound, "The torrent file is not on this machine yet."));
        }

        // Bytes that have not arrived are zeros, so a reader that does not wait for them is caught.
        // The caller owns the stream.
#pragma warning disable CA2000, IDISP004
        return Task.FromResult(Outcome.Success<Stream>(new MemoryStream(this.disk, writable: false)));
#pragma warning restore CA2000, IDISP004
    }
}
