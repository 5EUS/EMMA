using EMMA.Api.Contracts;
using EMMA.Api.Mapping;
using EMMA.Domain;

namespace EMMA.Cli.Commands;

/// <summary>The torrent backend login: the same values the app's settings screen edits, kept in the same data directory.</summary>
internal static class TorrentCommands
{
    private const string Password = "password";
    private const string Token = "token";

    /// <summary>Shows where the backend is and whether secrets are set; never the secrets.</summary>
    /// <param name="context">The command.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> StatusAsync(CommandContext context) =>
        PluginCommands.WithRuntimeAsync(
            context,
            async runtime =>
            {
                TorrentCredentials? stored = await runtime.Torrents.GetCredentialsAsync(context.CancellationToken).ConfigureAwait(false);
                TorrentCredentialsResponse response = TorrentMapper.ToDto(stored);
                if (context.Arguments.Json)
                {
                    await PluginCommands.PrintAsync(context, response, CliJsonContext.Default.TorrentCredentialsResponse).ConfigureAwait(false);
                    return CommandContext.Success;
                }

                await context.SayAsync(Describe(response)).ConfigureAwait(false);
                return CommandContext.Success;
            });

    /// <summary>Points the host at a backend, keeping the stored secrets.</summary>
    /// <param name="context">The command.</param>
    /// <param name="address">The backend's web address.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> SetAsync(CommandContext context, string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? url))
        {
            return context.MisuseAsync("The torrent backend address is not a valid URL.");
        }

        return ApplyAsync(
            context,
            new TorrentCredentialsUpdate(url, context.Arguments.Option("user"), Password: null, Token: null, context.Arguments.Option("path-from"), context.Arguments.Option("path-to")));
    }

    /// <summary>Stores the password or token, read from the first line of standard input.</summary>
    /// <param name="context">The command.</param>
    /// <param name="field">Which secret: <c>password</c> or <c>token</c>.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> SetSecretAsync(CommandContext context, string field)
    {
        if (field is not (Password or Token))
        {
            return await context.MisuseAsync("The secret is 'password' or 'token'.").ConfigureAwait(false);
        }

        string? line = await context.Input.ReadLineAsync(context.CancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(line))
        {
            return await context.MisuseAsync("Give the secret as the first line of standard input.").ConfigureAwait(false);
        }

        return await PluginCommands.WithRuntimeAsync(
            context,
            async runtime =>
            {
                TorrentCredentials? stored = await runtime.Torrents.GetCredentialsAsync(context.CancellationToken).ConfigureAwait(false);
                if (stored is null)
                {
                    return await context.FailAsync("Set the backend first: emma torrent set <url>").ConfigureAwait(false);
                }

                TorrentCredentialsUpdate update = new(
                    stored.BaseUrl,
                    stored.Username,
                    string.Equals(field, Password, StringComparison.Ordinal) ? line : null,
                    string.Equals(field, Token, StringComparison.Ordinal) ? line : null,
                    stored.PathFrom,
                    stored.PathTo);
                return await ApplyAsync(context, runtime, update).ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    /// <summary>Forgets the backend and its login.</summary>
    /// <param name="context">The command.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> DisconnectAsync(CommandContext context) => ApplyAsync(context, new TorrentCredentialsUpdate(null, null, null, null, null, null));

    private static string Describe(TorrentCredentialsResponse response)
    {
        if (!response.Configured)
        {
            return "No torrent backend is configured.";
        }

        string password = response.PasswordSet ? "set" : "not set";
        string token = response.TokenSet ? "set" : "not set";
        return $"{response.BaseUrl} user={response.Username ?? "-"} password={password} token={token}";
    }

    private static Task<int> ApplyAsync(CommandContext context, TorrentCredentialsUpdate update) =>
        PluginCommands.WithRuntimeAsync(context, runtime => ApplyAsync(context, runtime, update));

    private static async Task<int> ApplyAsync(CommandContext context, EMMA.Runtime.EmmaRuntime runtime, TorrentCredentialsUpdate update)
    {
        Outcome<TorrentCredentials?> stored = await runtime.Torrents.UpdateCredentialsAsync(update, context.CancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return await context.FailAsync(stored.Error).ConfigureAwait(false);
        }

        await context.SayAsync(stored.Value is null ? "Torrent backend disconnected." : $"Torrent backend set to {stored.Value.BaseUrl}.").ConfigureAwait(false);
        return CommandContext.Success;
    }
}
