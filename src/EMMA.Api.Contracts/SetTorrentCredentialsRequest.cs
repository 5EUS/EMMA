namespace EMMA.Api.Contracts;

/// <summary>Changes the torrent backend login.</summary>
/// <param name="BaseUrl">The backend's web address; absent disconnects the backend and forgets the login.</param>
/// <param name="Username">The user name; absent or empty for none.</param>
/// <param name="Password">The password: absent keeps the stored one, an empty text removes it.</param>
/// <param name="Token">The bearer token: absent keeps the stored one, an empty text removes it.</param>
/// <param name="PathFrom">The folder prefix the backend reports for its files, when the host sees the disk under another path.</param>
/// <param name="PathTo">What <paramref name="PathFrom"/> is on the host's machine.</param>
public sealed record SetTorrentCredentialsRequest(
    Uri? BaseUrl,
    string? Username,
    string? Password,
    string? Token,
    string? PathFrom,
    string? PathTo);
