using EMMA.Application.Ports;
using EMMA.Domain;

using Microsoft.Data.Sqlite;

namespace EMMA.Storage;

/// <summary>
/// The login for the torrent backend. The password and token are encrypted by an <see cref="ISecretBox"/> before they
/// reach the database, with the field name as context. A secret the box can no longer open reads as not set.
/// </summary>
/// <param name="options">Where the database lives.</param>
/// <param name="secrets">Encrypts and decrypts secrets.</param>
public sealed class SqliteTorrentCredentials(StorageOptions options, ISecretBox secrets) : ITorrentCredentialsPort
{
    private const string Url = "base_url";
    private const string User = "username";
    private const string Password = "password";
    private const string Token = "token";
    private const string From = "path_from";
    private const string To = "path_to";

    private const string SelectAll = @"SELECT field, value, secret FROM torrent_credentials;";
    private const string DeleteAll = @"DELETE FROM torrent_credentials;";
    private const string Insert = @"INSERT INTO torrent_credentials (field, value, secret) VALUES ($field, $value, $secret);";

    private readonly SqliteDatabase database = new(options);

    /// <inheritdoc/>
    public async Task<TorrentCredentials?> GetAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Row> rows = await this.database.QueryAsync(
            SelectAll,
            bind: null,
            reader => new Row(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 1),
            cancellationToken).ConfigureAwait(false);

        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        foreach (Row row in rows)
        {
            string? value = row.Secret
                ? await secrets.UnprotectAsync(row.Value, Context(row.Field), cancellationToken).ConfigureAwait(false)
                : row.Value;
            if (value is not null)
            {
                fields[row.Field] = value;
            }
        }

        if (!fields.TryGetValue(Url, out string? url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? baseUrl))
        {
            return null;
        }

        return new TorrentCredentials(
            baseUrl,
            fields.GetValueOrDefault(User),
            fields.GetValueOrDefault(Password),
            fields.GetValueOrDefault(Token),
            fields.GetValueOrDefault(From),
            fields.GetValueOrDefault(To));
    }

    /// <inheritdoc/>
    public async Task SetAsync(TorrentCredentials? credentials, CancellationToken cancellationToken)
    {
        List<Row> writes = [];
        if (credentials is not null)
        {
            // The address is kept with a trailing slash so that relative API paths resolve under it.
            string address = credentials.BaseUrl.AbsoluteUri.TrimEnd('/') + "/";
            Add(writes, Url, address, secret: false);
            Add(writes, User, credentials.Username, secret: false);
            Add(writes, From, credentials.PathFrom, secret: false);
            Add(writes, To, credentials.PathTo, secret: false);
            Add(writes, Password, credentials.Password is null ? null : await secrets.ProtectAsync(credentials.Password, Context(Password), cancellationToken).ConfigureAwait(false), secret: true);
            Add(writes, Token, credentials.Token is null ? null : await secrets.ProtectAsync(credentials.Token, Context(Token), cancellationToken).ConfigureAwait(false), secret: true);
        }

        SqliteConnection connection = await this.database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await SqliteDatabase.ExecuteAsync(connection, DeleteAll, bind: null, cancellationToken).ConfigureAwait(false);
                foreach (Row write in writes)
                {
                    await SqliteDatabase.ExecuteAsync(
                        connection,
                        Insert,
                        parameters =>
                        {
                            parameters.Bind("$field", write.Field);
                            parameters.Bind("$value", write.Value);
                            parameters.Bind("$secret", write.Secret ? 1 : 0);
                        },
                        cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void Add(List<Row> rows, string field, string? value, bool secret)
    {
        if (!string.IsNullOrEmpty(value))
        {
            rows.Add(new Row(field, value, secret));
        }
    }

    private static string Context(string field) => "torrent\n" + field;

    private sealed record Row(string Field, string Value, bool Secret);
}
