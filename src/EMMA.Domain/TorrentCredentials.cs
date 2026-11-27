namespace EMMA.Domain;

/// <summary>How to reach and sign in to the torrent backend. The secrets are only ever read by the host.</summary>
/// <param name="BaseUrl">The backend's web address.</param>
/// <param name="Username">The user name for password sign-in; <see langword="null"/> when not set.</param>
/// <param name="Password">The password; <see langword="null"/> when not set.</param>
/// <param name="Token">A bearer token, used instead of the password when set; <see langword="null"/> when not set.</param>
/// <param name="PathFrom">The folder prefix the backend reports for its files; <see langword="null"/> when the paths are the same on this machine.</param>
/// <param name="PathTo">What <paramref name="PathFrom"/> is on this machine.</param>
public sealed record TorrentCredentials(Uri BaseUrl, string? Username, string? Password, string? Token, string? PathFrom, string? PathTo);
