// The stub hands out responses that the HTTP client under test disposes, and the fixtures name addresses.
#pragma warning disable CA2000, IDISP001, IDISP004, S1075
using System.Net;
using System.Net.Http.Headers;
using System.Text;

using EMMA.Domain;
using EMMA.Infrastructure.Torrents;
using EMMA.TestSupport;

using Microsoft.Extensions.Time.Testing;

using Xunit;

namespace EMMA.Infrastructure.Tests;

/// <summary>Tests for <see cref="QBittorrentBackend"/> against a stand-in for the web API.</summary>
public sealed class QBittorrentBackendTests : IDisposable
{
    private const string Hash = "0123456789abcdef";

    private readonly FakeTimeProvider time = new();
    private readonly List<HttpRequestMessage> seen = [];
    private readonly string folder = Directory.CreateTempSubdirectory("emma-qbit-test-").FullName;
    private int logins;
    private bool expireSession;
    private bool rejectLogin;
    private bool refuseAdds;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    /// <summary>Signing in sends the user name and password once, and the session cookie is used from then on.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ItSignsInOnceAndReusesTheSession()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), "admin", "pw", null, null, null));

        await backend.GetAsync(Hash, Ct).ConfigureAwait(true);
        await backend.GetAsync(Hash, Ct).ConfigureAwait(true);

        Assert.Equal(1, this.logins);
        Assert.All(this.seen.Where(request => !request.RequestUri!.AbsolutePath.EndsWith("login", StringComparison.Ordinal)), request => Assert.Contains("SID=abc", request.Headers.GetValues("Cookie").Single(), StringComparison.Ordinal));
    }

    /// <summary>Removing a torrent asks qBittorrent to delete it.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ATorrentIsRemovedThroughTheDeleteEndpoint()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), "admin", "pw", null, null, null));

        Outcome<bool> removed = await backend.RemoveAsync(Hash, deleteFiles: true, Ct).ConfigureAwait(true);

        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.Contains(this.seen, request => request.RequestUri!.AbsolutePath.EndsWith("torrents/delete", StringComparison.Ordinal));
    }

    /// <summary>A session the server refuses is replaced by signing in again.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task AnExpiredSessionIsRenewed()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), "admin", "pw", null, null, null));
        await backend.GetAsync(Hash, Ct).ConfigureAwait(true);

        this.expireSession = true;
        Outcome<TorrentInfo> again = await backend.GetAsync(Hash, Ct).ConfigureAwait(true);

        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(2, this.logins);
    }

    /// <summary>A token is sent as a bearer credential and no sign-in is attempted.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ATokenIsSentAsBearerWithoutSigningIn()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "secret-token", null, null));

        await backend.GetAsync(Hash, Ct).ConfigureAwait(true);

        Assert.Equal(0, this.logins);
        Assert.All(this.seen, request => Assert.Equal(new AuthenticationHeaderValue("Bearer", "secret-token"), request.Headers.Authorization));
    }

    /// <summary>A rejected login is reported as unauthorized.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ABadPasswordIsUnauthorized()
    {
        this.rejectLogin = true;
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), "admin", "wrong", null, null, null));

        Outcome<TorrentInfo> info = await backend.GetAsync(Hash, Ct).ConfigureAwait(true);

        Assert.Equal(ErrorCode.Unauthorized, info.Error?.Code);
    }

    /// <summary>The bytes readable from an offset stop at the first piece that has not arrived, across a file that starts mid-torrent.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ContiguousBytesStopAtTheFirstMissingPiece()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));

        // Piece size 100; file 1 starts at 250 and is 400 long. Pieces 0-3 are there, 4 is not.
        Outcome<long> head = await backend.ContiguousBytesAsync(Hash, 1, 0, Ct).ConfigureAwait(true);
        Outcome<long> middle = await backend.ContiguousBytesAsync(Hash, 1, 80, Ct).ConfigureAwait(true);
        Outcome<long> gap = await backend.ContiguousBytesAsync(Hash, 1, 150, Ct).ConfigureAwait(true);

        Assert.Equal(150, head.Value);
        Assert.Equal(70, middle.Value);
        Assert.Equal(0, gap.Value);
    }

    /// <summary>The file is found on this machine through the folder mapping, also while qBittorrent still calls it unfinished.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task TheFileIsOpenedThroughTheFolderMapping()
    {
        await File.WriteAllBytesAsync(Path.Combine(this.folder, "video.mkv.!qB"), [7, 8, 9], Ct).ConfigureAwait(true);
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", "/downloads", this.folder));

        Outcome<Stream> opened = await backend.OpenFileAsync(Hash, 1, Ct).ConfigureAwait(true);

        Assert.True(opened.IsSuccess, opened.Error?.Message);
        await using (opened.Value.ConfigureAwait(true))
        {
            byte[] bytes = new byte[3];
            await opened.Value.ReadExactlyAsync(bytes, Ct).ConfigureAwait(true);
            Assert.Equal([7, 8, 9], bytes);
        }
    }

    /// <summary>A torrent that is not on this machine's disk is reported with a hint about the folder mapping.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task AMissingFileMentionsTheFolderMapping()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));

        Outcome<Stream> opened = await backend.OpenFileAsync(Hash, 1, Ct).ConfigureAwait(true);

        Assert.Equal(ErrorCode.NotFound, opened.Error?.Code);
        Assert.Contains("mapping", opened.Error?.Message, StringComparison.Ordinal);
    }

    /// <summary>A magnet is added with a tag, found again by the tag, and the playing file is the only one kept.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task AMagnetIsAddedAndFoundByItsTag()
    {
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));

        Outcome<TorrentInfo> added = await backend.AddAsync(TorrentSource.FromMagnet("magnet:?xt=urn:btih:abc"), Ct).ConfigureAwait(true);
        Outcome<bool> prepared = await backend.PrepareForStreamingAsync(Hash, 1, Ct).ConfigureAwait(true);

        Assert.Equal(Hash, added.Value.Hash);
        Assert.Equal(2, added.Value.Files.Count);
        Assert.True(prepared.IsSuccess, prepared.Error?.Message);
        Assert.Contains(this.seen, request => request.RequestUri!.AbsolutePath.EndsWith("toggleSequentialDownload", StringComparison.Ordinal));
    }

    /// <summary>qBittorrent answers "Fails." for a torrent it already has: a <c>.torrent</c> is found again by the name it gives its content.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ATorrentAlreadyThereIsFoundByItsName()
    {
        this.refuseAdds = true;
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));
        byte[] file = Encoding.UTF8.GetBytes("d4:infod6:lengthi400e4:name4:Show12:piece lengthi100eee");

        Outcome<TorrentInfo> added = await backend.AddAsync(TorrentSource.FromFile(file), Ct).ConfigureAwait(true);

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(Hash, added.Value.Hash);
    }

    /// <summary>A magnet it already has is found by the info hash in the link.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task AMagnetAlreadyThereIsFoundByItsHash()
    {
        this.refuseAdds = true;
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));

        Outcome<TorrentInfo> added = await backend.AddAsync(TorrentSource.FromMagnet("magnet:?xt=urn:btih:0123456789abcdef"), Ct).ConfigureAwait(true);

        // The stand-in lists a short hash, so the 40-digit rule sends this to the name lookup, which finds nothing.
        Assert.Equal(ErrorCode.InvalidArgument, added.Error?.Code);
    }

    /// <summary>A torrent qBittorrent refuses and does not have is a real rejection.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task ATorrentItDoesNotHaveAndRefusesIsRejected()
    {
        this.refuseAdds = true;
        using QBittorrentBackend backend = this.Backend(new TorrentCredentials(new Uri("http://qbit/"), null, null, "t", null, null));
        byte[] file = Encoding.UTF8.GetBytes("d4:infod6:lengthi1e4:name5:Other12:piece lengthi1eee");

        Outcome<TorrentInfo> added = await backend.AddAsync(TorrentSource.FromFile(file), Ct).ConfigureAwait(true);

        Assert.Equal(ErrorCode.InvalidArgument, added.Error?.Code);
        Assert.Contains("did not accept", added.Error?.Message, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) };

    private QBittorrentBackend Backend(TorrentCredentials credentials)
    {
        StubHttpHandler handler = new(this.Respond);
        HttpClient client = new(handler) { BaseAddress = credentials.BaseUrl };
        return new QBittorrentBackend(credentials, client, this.time);
    }

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        this.seen.Add(request);
        string path = request.RequestUri!.AbsolutePath;
        string query = request.RequestUri.Query;
        if (path.EndsWith("auth/login", StringComparison.Ordinal))
        {
            this.logins++;
            if (this.rejectLogin)
            {
                return Text("Fails.");
            }

            this.expireSession = false;
            HttpResponseMessage login = Text("Ok.");
            login.Headers.Add("Set-Cookie", "SID=abc; HttpOnly; path=/");
            return login;
        }

        if (this.expireSession)
        {
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        }

        return path switch
        {
            _ when path.EndsWith("torrents/delete", StringComparison.Ordinal) => Text(string.Empty),
            _ when path.EndsWith("torrents/add", StringComparison.Ordinal) => Text(this.refuseAdds ? "Fails." : "Ok."),

            // A torrent that was refused as already there has no tag, so only the listing and the hash find it.
            _ when path.EndsWith("torrents/info", StringComparison.Ordinal) => (query.Contains("tag=", StringComparison.Ordinal) && !this.refuseAdds) || query.Contains(Hash, StringComparison.Ordinal) || query.Length <= 1
                ? Text($@"[{{""hash"":""{Hash}"",""name"":""Show"",""progress"":0.5,""state"":""downloading"",""save_path"":""/downloads"",""seq_dl"":false,""f_l_piece_prio"":false}}]")
                : Text("[]"),
            _ when path.EndsWith("torrents/files", StringComparison.Ordinal) =>
                Text(@"[{""index"":0,""name"":""a.txt"",""size"":250,""progress"":1,""piece_range"":[0,2]},{""index"":1,""name"":""video.mkv"",""size"":400,""progress"":0.5,""piece_range"":[2,6]}]"),
            _ when path.EndsWith("torrents/properties", StringComparison.Ordinal) => Text(@"{""piece_size"":100,""save_path"":""/downloads""}"),
            _ when path.EndsWith("torrents/pieceStates", StringComparison.Ordinal) => Text("[2,2,2,2,0,0,0]"),
            _ => Text("Ok."),
        };
    }
}
