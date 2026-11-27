namespace EMMA.Native.Requests;

/// <summary>Changes the torrent backend login; see <c>SetTorrentCredentialsRequest</c> for what each field means.</summary>
/// <param name="BaseUrl">The backend's web address; absent disconnects.</param>
/// <param name="Username">The user name.</param>
/// <param name="Password">The password: absent keeps the stored one, empty removes it.</param>
/// <param name="Token">The bearer token: absent keeps the stored one, empty removes it.</param>
/// <param name="PathFrom">The folder prefix the backend reports for its files.</param>
/// <param name="PathTo">What <paramref name="PathFrom"/> is on this machine.</param>
internal sealed record TorrentCredentialsCall(
    Uri? BaseUrl,
    string? Username,
    string? Password,
    string? Token,
    string? PathFrom,
    string? PathTo);
