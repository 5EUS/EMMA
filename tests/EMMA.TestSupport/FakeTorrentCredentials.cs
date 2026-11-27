using EMMA.Application.Ports;
using EMMA.Domain;

namespace EMMA.TestSupport;

/// <summary>Keeps the torrent backend login in memory.</summary>
public sealed class FakeTorrentCredentials : ITorrentCredentialsPort
{
    private TorrentCredentials? stored;

    /// <inheritdoc/>
    public Task<TorrentCredentials?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(this.stored);

    /// <inheritdoc/>
    public Task SetAsync(TorrentCredentials? credentials, CancellationToken cancellationToken)
    {
        this.stored = credentials;
        return Task.CompletedTask;
    }
}
