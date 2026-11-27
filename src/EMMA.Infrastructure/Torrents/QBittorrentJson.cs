using System.Text.Json.Serialization;

namespace EMMA.Infrastructure.Torrents;

/// <summary>Source-generated JSON for the qBittorrent web API (no reflection, for NativeAOT).</summary>
[JsonSerializable(typeof(QBitTorrent[]))]
[JsonSerializable(typeof(QBitFile[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(QBitProperties))]
internal sealed partial class QBittorrentJson : JsonSerializerContext
{
}
