namespace EMMA.Domain;

/// <summary>
/// A change to the torrent backend login. A client never sees the stored secrets, so it cannot send them back: a
/// <see langword="null"/> password or token keeps the stored one and an empty one removes it.
/// </summary>
/// <param name="BaseUrl">The backend's web address; <see langword="null"/> disconnects the backend and forgets the login.</param>
/// <param name="Username">The user name; <see langword="null"/> or empty for none.</param>
/// <param name="Password">The password: <see langword="null"/> keeps the stored one, empty removes it.</param>
/// <param name="Token">The bearer token: <see langword="null"/> keeps the stored one, empty removes it.</param>
/// <param name="PathFrom">The folder prefix the backend reports for its files; <see langword="null"/> or empty when the paths are the same here.</param>
/// <param name="PathTo">What <paramref name="PathFrom"/> is on this machine.</param>
public sealed record TorrentCredentialsUpdate(Uri? BaseUrl, string? Username, string? Password, string? Token, string? PathFrom, string? PathTo);
