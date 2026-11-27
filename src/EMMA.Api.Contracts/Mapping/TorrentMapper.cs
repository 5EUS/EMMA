using EMMA.Api.Contracts;
using EMMA.Domain;

namespace EMMA.Api.Mapping;

/// <summary>Maps the torrent backend login to and from its wire form.</summary>
public static class TorrentMapper
{
    /// <summary>Maps a request to a change.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The change.</returns>
    public static TorrentCredentialsUpdate ToUpdate(SetTorrentCredentialsRequest request) =>
        new(request.BaseUrl, request.Username, request.Password, request.Token, request.PathFrom, request.PathTo);

    /// <summary>Maps a stored login without its secrets.</summary>
    /// <param name="credentials">The login, or <see langword="null"/> when none is stored.</param>
    /// <returns>The wire form.</returns>
    public static TorrentCredentialsResponse ToDto(TorrentCredentials? credentials) => credentials is null
        ? new TorrentCredentialsResponse(false, null, null, false, false, null, null)
        : new TorrentCredentialsResponse(
            true,
            credentials.BaseUrl,
            credentials.Username,
            credentials.Password is not null,
            credentials.Token is not null,
            credentials.PathFrom,
            credentials.PathTo);
}
