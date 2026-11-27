// The fixtures name the addresses of a backend.
#pragma warning disable S1075
using EMMA.Domain;
using EMMA.TestSupport;

using Microsoft.Data.Sqlite;

using Xunit;

namespace EMMA.Storage.Tests;

/// <summary>Tests for <see cref="SqliteTorrentCredentials"/>.</summary>
public sealed class SqliteTorrentCredentialsTests : StorageTestBase
{
    private static TorrentCredentials Login => new(new Uri("http://localhost:8080/"), "admin", "hunter2", "tok", "/downloads", "/mnt/dl");

    /// <summary>With nothing stored there is no login.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task NothingStoredReadsAsNull()
    {
        SqliteTorrentCredentials store = new(this.Options, new FakeSecretBox());

        Assert.Null(await store.GetAsync(Ct));
    }

    /// <summary>A login comes back as stored, and replacing it replaces every field.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ALoginRoundTripsAndIsReplacedWhole()
    {
        SqliteTorrentCredentials store = new(this.Options, new FakeSecretBox());
        await store.SetAsync(Login, Ct);
        Assert.Equal(Login, await store.GetAsync(Ct));

        TorrentCredentials replacement = new(new Uri("http://other:9090/"), null, null, "t2", null, null);
        await store.SetAsync(replacement, Ct);
        Assert.Equal(replacement, await store.GetAsync(Ct));

        await store.SetAsync(null, Ct);
        Assert.Null(await store.GetAsync(Ct));
    }

    /// <summary>The password and token are not in the database in the clear, and are not read with another key.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task SecretsAreEncryptedAtRest()
    {
        SqliteTorrentCredentials store = new(this.Options, new FakeSecretBox("old"));
        await store.SetAsync(Login, Ct);

        SqliteConnection connection = new($"Data Source={this.Options.DatabasePath};Pooling=False");
        await using (connection.ConfigureAwait(true))
        {
            await connection.OpenAsync(Ct).ConfigureAwait(true);
            SqliteCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(true))
            {
                command.CommandText = "SELECT group_concat(value) FROM torrent_credentials";
                string stored = (string)(await command.ExecuteScalarAsync(Ct).ConfigureAwait(true))!;
                Assert.DoesNotContain("hunter2", stored, StringComparison.Ordinal);
            }
        }

        TorrentCredentials? lost = await new SqliteTorrentCredentials(this.Options, new FakeSecretBox("new")).GetAsync(Ct);
        Assert.Equal(Login with { Password = null, Token = null }, lost);
    }
}
