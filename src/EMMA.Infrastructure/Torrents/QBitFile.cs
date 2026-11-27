using System.Text.Json.Serialization;

namespace EMMA.Infrastructure.Torrents;

/// <summary>One entry of <c>torrents/files</c>.</summary>
internal sealed record QBitFile(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("progress")] double Progress,
    [property: JsonPropertyName("piece_range")] int[] PieceRange);
