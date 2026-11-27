using EMMA.Domain;

namespace EMMA.Application.Ports;

/// <summary>Where the user's torrent backend login is kept. Secrets are encrypted at rest and never leave the host.</summary>
public interface ITorrentCredentialsPort
{
    /// <summary>Reads the stored login.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The login, or <see langword="null"/> when none is stored.</returns>
    Task<TorrentCredentials?> GetAsync(CancellationToken cancellationToken);

    /// <summary>Replaces the stored login.</summary>
    /// <param name="credentials">The new login, or <see langword="null"/> to remove it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the login is stored.</returns>
    Task SetAsync(TorrentCredentials? credentials, CancellationToken cancellationToken);
}
