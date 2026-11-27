namespace EMMA.Api.Contracts;

/// <summary>The torrent backend login as the host holds it. Secrets are never sent; only whether they are set.</summary>
/// <param name="Configured">Whether a backend address is stored.</param>
/// <param name="BaseUrl">The backend's web address.</param>
/// <param name="Username">The user name.</param>
/// <param name="PasswordSet">Whether a password is stored.</param>
/// <param name="TokenSet">Whether a bearer token is stored.</param>
/// <param name="PathFrom">The folder prefix the backend reports for its files.</param>
/// <param name="PathTo">What <paramref name="PathFrom"/> is on the host's machine.</param>
public sealed record TorrentCredentialsResponse(
    bool Configured,
    Uri? BaseUrl,
    string? Username,
    bool PasswordSet,
    bool TokenSet,
    string? PathFrom,
    string? PathTo);
