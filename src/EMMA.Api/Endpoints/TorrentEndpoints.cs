using EMMA.Api.Contracts;
using EMMA.Api.Http;
using EMMA.Api.Mapping;
using EMMA.Application.Torrents;
using EMMA.Domain;

namespace EMMA.Api.Endpoints;

/// <summary>The torrent backend: whether it is connected, and its login. The login is the host's, so secrets only go in.</summary>
internal static class TorrentEndpoints
{
    /// <summary>Maps the endpoints.</summary>
    /// <param name="routes">The route builder, already under <c>/v1</c>.</param>
    public static void Map(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/torrents/status", StatusAsync);
        routes.MapGet("/torrents/credentials", GetAsync);
        routes.MapPut("/torrents/credentials", SetAsync);
    }

    private static async Task<IResult> StatusAsync(TorrentPipeline torrents, CancellationToken cancellationToken) => ApiResults.Ok(
        new TorrentStatusResponse(await torrents.IsConnectedAsync(cancellationToken).ConfigureAwait(false)),
        ApiJsonContext.Default.TorrentStatusResponse);

    private static async Task<IResult> GetAsync(TorrentPipeline torrents, CancellationToken cancellationToken) => ApiResults.Ok(
        TorrentMapper.ToDto(await torrents.GetCredentialsAsync(cancellationToken).ConfigureAwait(false)),
        ApiJsonContext.Default.TorrentCredentialsResponse);

    private static async Task<IResult> SetAsync(HttpContext context, TorrentPipeline torrents, CancellationToken cancellationToken)
    {
        Outcome<SetTorrentCredentialsRequest> body = await RequestReader.BodyAsync(context.Request, ApiJsonContext.Default.SetTorrentCredentialsRequest, cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return ApiResults.Failure(body.Error);
        }

        Outcome<TorrentCredentials?> stored = await torrents.UpdateCredentialsAsync(TorrentMapper.ToUpdate(body.Value), cancellationToken).ConfigureAwait(false);
        return stored.IsSuccess
            ? ApiResults.Ok(TorrentMapper.ToDto(stored.Value), ApiJsonContext.Default.TorrentCredentialsResponse)
            : ApiResults.Failure(stored.Error);
    }
}
