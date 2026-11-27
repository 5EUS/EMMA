using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using EMMA.Application.Ports;
using EMMA.Domain;

namespace EMMA.Infrastructure.Torrents;

/// <summary>
/// Drives qBittorrent through its web API. Signs in with a user name and password (keeping the session cookie and
/// signing in again when it is refused) or with a bearer token. The web API does not serve file bytes, so files are read
/// from disk, through the folder mapping when qBittorrent sees the disk under another path.
/// </summary>
public sealed class QBittorrentBackend : ITorrentBackendPort, IDisposable
{
    private const string Pieces = "pieceStates";
    private const int PieceDownloaded = 2;
    private const int TagAttempts = 20;

    private readonly TorrentCredentials credentials;
    private readonly HttpClient client;
    private readonly TimeProvider time;
    private readonly SemaphoreSlim signIn = new(1, 1);
    private readonly ConcurrentDictionary<string, Layout> layouts = new(StringComparer.Ordinal);
    private string? session;

    /// <summary>Initializes a new instance of the <see cref="QBittorrentBackend"/> class.</summary>
    /// <param name="credentials">Where qBittorrent is and how to sign in.</param>
    /// <param name="client">The client to use; the backend owns it.</param>
    /// <param name="time">The time source.</param>
    public QBittorrentBackend(TorrentCredentials credentials, HttpClient client, TimeProvider time)
    {
        this.credentials = credentials;
        this.client = client;
        this.time = time;
    }

    /// <inheritdoc/>
    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    /// <inheritdoc/>
    public async Task<Outcome<TorrentInfo>> AddAsync(TorrentSource source, CancellationToken cancellationToken)
    {
        // The web API does not say which torrent was added, and the info hash is a SHA-1 the host must not compute, so
        // the torrent is tagged and found again by its tag.
        string tag = "emma-" + Guid.NewGuid().ToString("N");

        // The form owns its parts and disposes them with itself; the analyzer cannot see that.
#pragma warning disable CA2000
        using MultipartFormDataContent form = new()
        {
            { new StringContent(tag), "tags" },
            { new StringContent("true"), "sequentialDownload" },
            { new StringContent("true"), "firstLastPiecePrio" },
        };
        if (source.Magnet is { } magnet)
        {
            form.Add(new StringContent(magnet), "urls");
        }
        else
        {
            ByteArrayContent file = new(source.File.ToArray());
            file.Headers.ContentType = new MediaTypeHeaderValue("application/x-bittorrent");
            form.Add(file, "torrents", "emma.torrent");
        }
#pragma warning restore CA2000

        Outcome<string> added = await this.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, "api/v2/torrents/add") { Content = form }, cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            return Outcome.Failure<TorrentInfo>(added.Error);
        }

        if (added.Value.StartsWith("Fails", StringComparison.OrdinalIgnoreCase))
        {
            // qBittorrent answers this both for a torrent it cannot read and for one it already has, so look for it.
            return await this.ExistingAsync(source, cancellationToken).ConfigureAwait(false);
        }

        for (int attempt = 0; attempt < TagAttempts; attempt++)
        {
            Outcome<QBitTorrent[]> found = await this.InfoAsync("tag=" + tag, cancellationToken).ConfigureAwait(false);
            if (!found.IsSuccess)
            {
                return Outcome.Failure<TorrentInfo>(found.Error);
            }

            if (found.Value.Length > 0)
            {
                // A torrent that was already there keeps its old tags, so the tag may have missed it; the tag is only for new ones.
                return await this.GetAsync(found.Value[0].Hash, cancellationToken).ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), this.time, cancellationToken).ConfigureAwait(false);
        }

        return Outcome.Failure<TorrentInfo>(ErrorCode.Unavailable, "qBittorrent did not list the torrent that was added.");
    }

    /// <inheritdoc/>
    public async Task<Outcome<TorrentInfo>> GetAsync(string hash, CancellationToken cancellationToken)
    {
        Outcome<QBitTorrent[]> info = await this.InfoAsync("hashes=" + Uri.EscapeDataString(hash), cancellationToken).ConfigureAwait(false);
        if (!info.IsSuccess)
        {
            return Outcome.Failure<TorrentInfo>(info.Error);
        }

        if (info.Value.Length == 0)
        {
            return Outcome.Failure<TorrentInfo>(ErrorCode.NotFound, "qBittorrent has no such torrent.");
        }

        QBitTorrent torrent = info.Value[0];
        Outcome<QBitFile[]> files = await this.FilesAsync(hash, cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess || files.Value.Length == 0)
        {
            // A magnet has no file list until qBittorrent has fetched it; that is not a failure.
            return Outcome.Success(new TorrentInfo(torrent.Hash, torrent.Name, MetadataReady: false, torrent.Progress, [], ProblemOf(torrent)));
        }

        return Outcome.Success(new TorrentInfo(
            torrent.Hash,
            torrent.Name,
            MetadataReady: true,
            torrent.Progress,
            [.. files.Value.Select(file => new TorrentFileInfo(file.Index, file.Name, file.Size, file.Progress))],
            ProblemOf(torrent)));
    }

    /// <inheritdoc/>
    public async Task<Outcome<bool>> PrepareForStreamingAsync(string hash, int fileIndex, CancellationToken cancellationToken)
    {
        Outcome<QBitTorrent[]> info = await this.InfoAsync("hashes=" + Uri.EscapeDataString(hash), cancellationToken).ConfigureAwait(false);
        if (!info.IsSuccess)
        {
            return Outcome.Failure<bool>(info.Error);
        }

        if (info.Value.Length == 0)
        {
            return Outcome.Failure<bool>(ErrorCode.NotFound, "qBittorrent has no such torrent.");
        }

        Outcome<QBitFile[]> files = await this.FilesAsync(hash, cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess)
        {
            return Outcome.Failure<bool>(files.Error);
        }

        // Only the file being played is wanted: the rest is skipped so the bandwidth goes to it.
        foreach (int index in files.Value.Select(file => file.Index))
        {
            Outcome<string> priority = await this.PostAsync(
                "api/v2/torrents/filePrio",
                [("hash", hash), ("id", index.ToString(CultureInfo.InvariantCulture)), ("priority", index == fileIndex ? "1" : "0")],
                cancellationToken).ConfigureAwait(false);
            if (!priority.IsSuccess)
            {
                return Outcome.Failure<bool>(priority.Error);
            }
        }

        // These two only toggle, so they are flipped only when the torrent is not already that way.
        QBitTorrent torrent = info.Value[0];
        foreach ((bool on, string endpoint) in new[] { (torrent.SequentialDownload, "toggleSequentialDownload"), (torrent.FirstLastPiecePriority, "toggleFirstLastPiecePrio") })
        {
            if (on)
            {
                continue;
            }

            Outcome<string> toggled = await this.PostAsync("api/v2/torrents/" + endpoint, [("hashes", hash)], cancellationToken).ConfigureAwait(false);
            if (!toggled.IsSuccess)
            {
                return Outcome.Failure<bool>(toggled.Error);
            }
        }

        // Make sure a paused or stopped torrent runs. The endpoint is named differently across versions (resume / start).
        Outcome<string> resumed = await this.PostAsync("api/v2/torrents/resume", [("hashes", hash)], cancellationToken).ConfigureAwait(false);
        if (!resumed.IsSuccess && resumed.Error.Code == ErrorCode.NotFound)
        {
            resumed = await this.PostAsync("api/v2/torrents/start", [("hashes", hash)], cancellationToken).ConfigureAwait(false);
        }

        return resumed.IsSuccess ? Outcome.Success(true) : Outcome.Failure<bool>(resumed.Error);
    }

    /// <inheritdoc/>
    public async Task<Outcome<long>> ContiguousBytesAsync(string hash, int fileIndex, long offset, CancellationToken cancellationToken)
    {
        Outcome<Layout> layout = await this.LayoutAsync(hash, fileIndex, cancellationToken).ConfigureAwait(false);
        if (!layout.IsSuccess)
        {
            return Outcome.Failure<long>(layout.Error);
        }

        Layout where = layout.Value;
        if (offset >= where.Size)
        {
            return Outcome.Success(0L);
        }

        Outcome<string> states = await this.GetTextAsync($"api/v2/torrents/{Pieces}?hash={Uri.EscapeDataString(hash)}", cancellationToken).ConfigureAwait(false);
        if (!states.IsSuccess)
        {
            return Outcome.Failure<long>(states.Error);
        }

        int[]? have = JsonSerializer.Deserialize(states.Value, QBittorrentJson.Default.Int32Array);
        if (have is null)
        {
            return Outcome.Failure<long>(ErrorCode.Internal, "qBittorrent sent piece states that could not be read.");
        }

        long absolute = where.Start + offset;
        long fileEnd = where.Start + where.Size;
        long piece = absolute / where.PieceSize;
        long reach = absolute;
        while (piece < have.Length && have[piece] == PieceDownloaded && reach < fileEnd)
        {
            reach = Math.Min((piece + 1) * where.PieceSize, fileEnd);
            piece++;
        }

        return Outcome.Success(reach - absolute);
    }

    /// <inheritdoc/>
    public async Task<Outcome<bool>> RemoveAsync(string hash, bool deleteFiles, CancellationToken cancellationToken)
    {
        // qBittorrent answers success for a hash it does not know, so there is no not-found case to tolerate.
        Outcome<string> removed = await this.PostAsync(
            "api/v2/torrents/delete",
            [("hashes", hash), ("deleteFiles", deleteFiles ? "true" : "false")],
            cancellationToken).ConfigureAwait(false);
        return removed.IsSuccess ? Outcome.Success(true) : Outcome.Failure<bool>(removed.Error);
    }

    /// <inheritdoc/>
    public async Task<Outcome<Stream>> OpenFileAsync(string hash, int fileIndex, CancellationToken cancellationToken)
    {
        Outcome<Layout> layout = await this.LayoutAsync(hash, fileIndex, cancellationToken).ConfigureAwait(false);
        if (!layout.IsSuccess)
        {
            return Outcome.Failure<Stream>(layout.Error);
        }

        string path = this.Local(layout.Value.RemotePath);

        // qBittorrent can be set to append ".!qB" to files that are not finished.
        foreach (string candidate in new[] { path, path + ".!qB" })
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            try
            {
                // The caller owns the stream the outcome carries.
#pragma warning disable CA2000, IDISP004
                return Outcome.Success<Stream>(new FileStream(
                    candidate,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 1,
                    useAsync: true));
#pragma warning restore CA2000, IDISP004
            }
            catch (IOException exception)
            {
                return Outcome.Failure<Stream>(ErrorCode.Unavailable, "The torrent file could not be opened: " + exception.Message);
            }
            catch (UnauthorizedAccessException exception)
            {
                return Outcome.Failure<Stream>(ErrorCode.Unauthorized, "The torrent file may not be read: " + exception.Message);
            }
        }

        return Outcome.Failure<Stream>(ErrorCode.NotFound, "The torrent file is not on this machine. Check the folder mapping for the torrent backend.");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // The backend owns the client it was given.
#pragma warning disable IDISP007
        this.client.Dispose();
#pragma warning restore IDISP007
        this.signIn.Dispose();
    }

    /// <summary>The info hash of a magnet link when it is written as 40 hex digits, lower-cased.</summary>
    private static string? ProblemOf(QBitTorrent torrent) => torrent.State switch
    {
        "error" => "qBittorrent reports an error for the torrent.",
        "missingFiles" => "qBittorrent cannot find the torrent's files.",
        _ => null,
    };

    private static string? MagnetHash(string magnet)
    {
        const string Marker = "xt=urn:btih:";
        int start = magnet.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        string rest = magnet[(start + Marker.Length)..];
        string hash = rest.Split('&')[0];
        return hash.Length == 40 && hash.All(char.IsAsciiHexDigit) ? Convert.ToHexStringLower(Convert.FromHexString(hash)) : null;
    }

    /// <summary>The <c>dn</c> (display name) of a magnet link.</summary>
    private static string? MagnetName(string magnet)
    {
        string? pair = Array.Find(magnet.Split(['?', '&'], StringSplitOptions.None), part => part.StartsWith("dn=", StringComparison.OrdinalIgnoreCase));
        return pair is null ? null : Uri.UnescapeDataString(pair[3..].Replace('+', ' '));
    }

    private static Uri Relative(string path) => new(path, UriKind.Relative);

    private static ErrorCode Classify(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound => ErrorCode.NotFound,
        HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => ErrorCode.Unauthorized,
        HttpStatusCode.Conflict => ErrorCode.Unavailable,
        HttpStatusCode.BadRequest => ErrorCode.InvalidArgument,
        _ => ErrorCode.Unavailable,
    };

    /// <summary>
    /// Finds a torrent qBittorrent refused because it already has it: by the info hash in a magnet link, else by the name
    /// the torrent gives its content. The hash of a <c>.torrent</c> file is a SHA-1 the host does not compute.
    /// </summary>
    private async Task<Outcome<TorrentInfo>> ExistingAsync(TorrentSource source, CancellationToken cancellationToken)
    {
        Outcome<TorrentInfo> refused = Outcome.Failure<TorrentInfo>(ErrorCode.InvalidArgument, "qBittorrent did not accept the torrent.");
        if (source.Magnet is { } magnet && MagnetHash(magnet) is { } hash)
        {
            Outcome<TorrentInfo> byHash = await this.GetAsync(hash, cancellationToken).ConfigureAwait(false);
            return byHash.IsSuccess ? byHash : refused;
        }

        string? name = source.Magnet is { } link ? MagnetName(link) : TorrentFileName.Read(source.File.Span);
        if (name is null)
        {
            return refused;
        }

        Outcome<QBitTorrent[]> all = await this.InfoAsync(string.Empty, cancellationToken).ConfigureAwait(false);
        if (!all.IsSuccess)
        {
            return Outcome.Failure<TorrentInfo>(all.Error);
        }

        QBitTorrent? match = Array.Find(all.Value, torrent => string.Equals(torrent.Name, name, StringComparison.Ordinal));
        return match is null ? refused : await this.GetAsync(match.Hash, cancellationToken).ConfigureAwait(false);
    }

    private string Local(string remote)
    {
        if (this.credentials.PathFrom is { Length: > 0 } from
            && this.credentials.PathTo is { } to
            && remote.StartsWith(from, StringComparison.Ordinal))
        {
            return Path.Combine(to, remote[from.Length..].TrimStart('/', '\\').Replace('\\', '/'));
        }

        return remote;
    }

    private async Task<Outcome<Layout>> LayoutAsync(string hash, int fileIndex, CancellationToken cancellationToken)
    {
        string key = hash + ":" + fileIndex.ToString(CultureInfo.InvariantCulture);
        if (this.layouts.TryGetValue(key, out Layout? known))
        {
            return Outcome.Success(known);
        }

        Outcome<QBitFile[]> files = await this.FilesAsync(hash, cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess)
        {
            return Outcome.Failure<Layout>(files.Error);
        }

        QBitFile? file = Array.Find(files.Value, candidate => candidate.Index == fileIndex);
        if (file is null)
        {
            return Outcome.Failure<Layout>(ErrorCode.NotFound, "The torrent has no such file.");
        }

        Outcome<string> properties = await this.GetTextAsync("api/v2/torrents/properties?hash=" + Uri.EscapeDataString(hash), cancellationToken).ConfigureAwait(false);
        if (!properties.IsSuccess)
        {
            return Outcome.Failure<Layout>(properties.Error);
        }

        QBitProperties? details = JsonSerializer.Deserialize(properties.Value, QBittorrentJson.Default.QBitProperties);
        if (details is null || details.PieceSize <= 0)
        {
            return Outcome.Failure<Layout>(ErrorCode.Internal, "qBittorrent sent torrent properties that could not be read.");
        }

        // Files are laid out one after another in index order, and pieces run across that whole run.
        long start = files.Value.Where(candidate => candidate.Index < fileIndex).Sum(candidate => candidate.Size);
        string remote = details.SavePath.TrimEnd('/', '\\') + "/" + file.Name;
        Layout layout = new(start, file.Size, details.PieceSize, remote);
        this.layouts[key] = layout;
        return Outcome.Success(layout);
    }

    private async Task<Outcome<QBitTorrent[]>> InfoAsync(string query, CancellationToken cancellationToken)
    {
        Outcome<string> body = await this.GetTextAsync("api/v2/torrents/info?" + query, cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return Outcome.Failure<QBitTorrent[]>(body.Error);
        }

        QBitTorrent[]? torrents = JsonSerializer.Deserialize(body.Value, QBittorrentJson.Default.QBitTorrentArray);
        return torrents is null
            ? Outcome.Failure<QBitTorrent[]>(ErrorCode.Internal, "qBittorrent sent a torrent list that could not be read.")
            : Outcome.Success(torrents);
    }

    private async Task<Outcome<QBitFile[]>> FilesAsync(string hash, CancellationToken cancellationToken)
    {
        Outcome<string> body = await this.GetTextAsync("api/v2/torrents/files?hash=" + Uri.EscapeDataString(hash), cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return Outcome.Failure<QBitFile[]>(body.Error);
        }

        QBitFile[]? files = JsonSerializer.Deserialize(body.Value, QBittorrentJson.Default.QBitFileArray);
        return files is null
            ? Outcome.Failure<QBitFile[]>(ErrorCode.Internal, "qBittorrent sent a file list that could not be read.")
            : Outcome.Success(files);
    }

    private Task<Outcome<string>> GetTextAsync(string path, CancellationToken cancellationToken) =>
        this.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Relative(path)), cancellationToken);

    private Task<Outcome<string>> PostAsync(string path, (string Name, string Value)[] fields, CancellationToken cancellationToken) =>
        this.SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, Relative(path))
            {
                Content = new FormUrlEncodedContent(fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))),
            },
            cancellationToken);

    /// <summary>Sends a request, signing in first and once more if the session was refused.</summary>
    private async Task<Outcome<string>> SendAsync(Func<HttpRequestMessage> build, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Outcome<bool> authenticated = await this.EnsureSignedInAsync(forceNew: attempt > 0, cancellationToken).ConfigureAwait(false);
            if (!authenticated.IsSuccess)
            {
                return Outcome.Failure<string>(authenticated.Error);
            }

            using HttpRequestMessage request = build();
            this.Authorize(request);
            try
            {
                using HttpResponseMessage response = await this.client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized && this.credentials.Token is null)
                {
                    continue;
                }

                string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                return response.IsSuccessStatusCode
                    ? Outcome.Success(text)
                    : Outcome.Failure<string>(Classify(response.StatusCode), $"qBittorrent answered {(int)response.StatusCode}.");
            }
            catch (HttpRequestException exception)
            {
                return Outcome.Failure<string>(ErrorCode.Unavailable, "qBittorrent could not be reached: " + exception.Message);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Outcome.Failure<string>(ErrorCode.Unavailable, "qBittorrent did not answer in time.");
            }
        }

        return Outcome.Failure<string>(ErrorCode.Unauthorized, "qBittorrent refused the login.");
    }

    private void Authorize(HttpRequestMessage request)
    {
        if (this.credentials.Token is { Length: > 0 } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else if (this.session is { } cookie)
        {
            request.Headers.Add("Cookie", cookie);
        }
    }

    private async Task<Outcome<bool>> EnsureSignedInAsync(bool forceNew, CancellationToken cancellationToken)
    {
        if (this.credentials.Token is { Length: > 0 } || (this.session is not null && !forceNew))
        {
            return Outcome.Success(true);
        }

        await this.signIn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.session is not null && !forceNew)
            {
                return Outcome.Success(true);
            }

            this.session = null;
            if (this.credentials.Username is null || this.credentials.Password is null)
            {
                // A web UI with authentication switched off for this address needs no login.
                return Outcome.Success(true);
            }

            using HttpRequestMessage request = new(HttpMethod.Post, Relative("api/v2/auth/login"))
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("username", this.credentials.Username),
                    new KeyValuePair<string, string>("password", this.credentials.Password),
                ]),
            };

            // qBittorrent rejects a login whose Referer or Origin is not its own address.
            request.Headers.Referrer = this.credentials.BaseUrl;
            using HttpResponseMessage response = await this.client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || !text.StartsWith("Ok", StringComparison.OrdinalIgnoreCase))
            {
                return Outcome.Failure<bool>(ErrorCode.Unauthorized, "qBittorrent refused the user name or password.");
            }

            string? cookie = response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies)
                ? cookies.Select(value => value.Split(';')[0]).FirstOrDefault(value => value.StartsWith("SID=", StringComparison.Ordinal))
                : null;
            this.session = cookie ?? string.Empty;
            return Outcome.Success(true);
        }
        catch (HttpRequestException exception)
        {
            return Outcome.Failure<bool>(ErrorCode.Unavailable, "qBittorrent could not be reached: " + exception.Message);
        }
        finally
        {
            this.signIn.Release();
        }
    }

    private sealed record Layout(long Start, long Size, long PieceSize, string RemotePath);
}
