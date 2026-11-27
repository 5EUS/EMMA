// The fixtures name the addresses of a backend.
#pragma warning disable S1075
using EMMA.Application.Torrents;
using EMMA.Domain;
using EMMA.TestSupport;

using Microsoft.Extensions.Time.Testing;

using Xunit;

namespace EMMA.Application.Tests;

/// <summary>Tests for the login handling of <see cref="TorrentPipeline"/>.</summary>
public sealed class TorrentPipelineTests
{
    private static readonly Uri Address = new("http://localhost:8080/");

    private readonly FakeTorrentCredentials store = new();
    private readonly TorrentPipeline pipeline;

    /// <summary>Initializes a new instance of the <see cref="TorrentPipelineTests"/> class.</summary>
    public TorrentPipelineTests()
    {
        FakeTimeProvider time = new();
        this.pipeline = new TorrentPipeline(new NoTorrentBackend(), this.store, new FakeAssetFetcher(time), new FakePolicies(), TorrentOptions.Default, time);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>With no backend the capability reads as off and every call fails as unsupported.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task WithoutABackendTheCapabilityIsOff()
    {
        Asset asset = new(PlaybackVocabulary.TorrentMime, new InlineDelivery(new byte[] { 1 }), 1, []);

        Assert.False(await this.pipeline.IsConnectedAsync(Ct).ConfigureAwait(true));
        Assert.Equal(ErrorCode.Unsupported, (await this.pipeline.AddAsync(TestData.Plugin, asset, Ct).ConfigureAwait(true)).Error?.Code);
    }

    /// <summary>A secret the update leaves out is kept, and an empty one is removed.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task AbsentSecretsAreKeptAndEmptyOnesRemoved()
    {
        await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(Address, "admin", "pw", "tok", null, null), Ct).ConfigureAwait(true);

        await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(Address, "admin2", null, string.Empty, null, null), Ct).ConfigureAwait(true);

        TorrentCredentials? stored = await this.store.GetAsync(Ct).ConfigureAwait(true);
        Assert.Equal("admin2", stored?.Username);
        Assert.Equal("pw", stored?.Password);
        Assert.Null(stored?.Token);
    }

    /// <summary>Leaving out the address disconnects the backend and forgets the login.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task NoAddressDisconnects()
    {
        await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(Address, "admin", "pw", null, null, null), Ct).ConfigureAwait(true);

        Outcome<TorrentCredentials?> result = await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(null, null, null, null, null, null), Ct).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Null(await this.store.GetAsync(Ct).ConfigureAwait(true));
    }

    /// <summary>An address that is not http or https, and a half-given folder mapping, are refused and change nothing.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task BadSettingsAreRefused()
    {
        Outcome<TorrentCredentials?> scheme = await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(new Uri("ftp://host/"), null, null, null, null, null), Ct).ConfigureAwait(true);
        Outcome<TorrentCredentials?> mapping = await this.pipeline.UpdateCredentialsAsync(new TorrentCredentialsUpdate(Address, null, null, null, "/downloads", null), Ct).ConfigureAwait(true);

        Assert.Equal(ErrorCode.InvalidArgument, scheme.Error?.Code);
        Assert.Equal(ErrorCode.InvalidArgument, mapping.Error?.Code);
        Assert.Null(await this.store.GetAsync(Ct).ConfigureAwait(true));
    }
}
