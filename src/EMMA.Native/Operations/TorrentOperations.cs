using EMMA.Api.Contracts;
using EMMA.Api.Mapping;
using EMMA.Domain;
using EMMA.Native.Requests;

namespace EMMA.Native.Operations;

/// <summary>The torrent backend: whether it is connected, and its login.</summary>
internal static class TorrentOperations
{
    /// <summary>Tells whether torrents can be used.</summary>
    /// <param name="context">The call.</param>
    /// <returns>The response.</returns>
    public static async Task<NativeResponse> StatusAsync(OperationContext context) => Envelope.Ok(
        new TorrentStatusResponse(await context.Runtime.Torrents.IsConnectedAsync(context.CancellationToken).ConfigureAwait(false)),
        ApiJsonContext.Default.TorrentStatusResponse);

    /// <summary>Reads the login, without its secrets.</summary>
    /// <param name="context">The call.</param>
    /// <returns>The response.</returns>
    public static async Task<NativeResponse> CredentialsGetAsync(OperationContext context) => Envelope.Ok(
        TorrentMapper.ToDto(await context.Runtime.Torrents.GetCredentialsAsync(context.CancellationToken).ConfigureAwait(false)),
        ApiJsonContext.Default.TorrentCredentialsResponse);

    /// <summary>Changes the login.</summary>
    /// <param name="context">The call.</param>
    /// <returns>The response.</returns>
    public static async Task<NativeResponse> CredentialsSetAsync(OperationContext context)
    {
        Outcome<TorrentCredentialsCall> call = context.Read(NativeJsonContext.Default.TorrentCredentialsCall);
        if (!call.IsSuccess)
        {
            return Envelope.Failure(call.Error);
        }

        TorrentCredentialsUpdate update = TorrentMapper.ToUpdate(new SetTorrentCredentialsRequest(
            call.Value.BaseUrl,
            call.Value.Username,
            call.Value.Password,
            call.Value.Token,
            call.Value.PathFrom,
            call.Value.PathTo));
        Outcome<TorrentCredentials?> stored = await context.Runtime.Torrents.UpdateCredentialsAsync(update, context.CancellationToken).ConfigureAwait(false);
        return stored.IsSuccess
            ? Envelope.Ok(TorrentMapper.ToDto(stored.Value), ApiJsonContext.Default.TorrentCredentialsResponse)
            : Envelope.Failure(stored.Error);
    }
}
