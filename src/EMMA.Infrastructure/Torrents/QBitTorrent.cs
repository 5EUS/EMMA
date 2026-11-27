using System.Text.Json.Serialization;

namespace EMMA.Infrastructure.Torrents;

/// <summary>One entry of <c>torrents/info</c>.</summary>
internal sealed record QBitTorrent(
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("progress")] double Progress,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("save_path")] string SavePath,
    [property: JsonPropertyName("seq_dl")] bool SequentialDownload,
    [property: JsonPropertyName("f_l_piece_prio")] bool FirstLastPiecePriority);
