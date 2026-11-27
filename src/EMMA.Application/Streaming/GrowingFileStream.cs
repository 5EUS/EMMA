namespace EMMA.Application.Streaming;

/// <summary>
/// Reads a file that is still being written by a torrent client. A read waits until the bytes at the position have
/// arrived (the client reports how many are there without a gap), so a hole in a pre-allocated file is never served as
/// zeros. A read that would wait too long fails, and the player retries or seeks elsewhere.
/// </summary>
internal sealed class GrowingFileStream : ForwardReadStream
{
    private readonly Stream file;
    private readonly Func<long, CancellationToken, Task<long>> available;
    private readonly long end;
    private readonly TimeSpan pollInterval;
    private readonly TimeSpan patience;
    private readonly TimeProvider time;
    private long position;

    /// <summary>Initializes a new instance of the <see cref="GrowingFileStream"/> class.</summary>
    /// <param name="file">The file, opened shared and seekable; the stream owns it.</param>
    /// <param name="available">Counts the bytes readable without a gap from an offset (0 when the byte there has not arrived).</param>
    /// <param name="start">Where the stream begins.</param>
    /// <param name="end">Where it stops (exclusive).</param>
    /// <param name="pollInterval">How often to ask again while waiting.</param>
    /// <param name="patience">How long one read may wait for bytes.</param>
    /// <param name="time">The time source.</param>
    public GrowingFileStream(Stream file, Func<long, CancellationToken, Task<long>> available, long start, long end, TimeSpan pollInterval, TimeSpan patience, TimeProvider time)
    {
        this.file = file;
        this.available = available;
        this.position = start;
        this.end = end;
        this.pollInterval = pollInterval;
        this.patience = patience;
        this.time = time;
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        long remaining = this.end - this.position;
        if (remaining <= 0 || buffer.IsEmpty)
        {
            return 0;
        }

        long ready = await this.WaitForBytesAsync(cancellationToken).ConfigureAwait(false);
        int wanted = (int)Math.Min(Math.Min(buffer.Length, remaining), ready);
        this.file.Position = this.position;
        int read = await this.file.ReadAsync(buffer[..wanted], cancellationToken).ConfigureAwait(false);
        this.position += read;
        return read;
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
#pragma warning disable IDISP007
        await this.file.DisposeAsync().ConfigureAwait(false);
#pragma warning restore IDISP007
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // The stream was handed the file to own.
#pragma warning disable IDISP007
            this.file.Dispose();
#pragma warning restore IDISP007
        }

        base.Dispose(disposing);
    }

    private async Task<long> WaitForBytesAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset giveUp = this.time.GetUtcNow() + this.patience;
        while (true)
        {
            long ready = await this.available(this.position, cancellationToken).ConfigureAwait(false);
            if (ready > 0)
            {
                return ready;
            }

            if (this.time.GetUtcNow() >= giveUp)
            {
                throw new IOException("The torrent has not downloaded that part yet.");
            }

            await Task.Delay(this.pollInterval, this.time, cancellationToken).ConfigureAwait(false);
        }
    }
}
