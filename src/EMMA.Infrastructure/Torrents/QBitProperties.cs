using System.Text.Json.Serialization;

namespace EMMA.Infrastructure.Torrents;

/// <summary>The part of <c>torrents/properties</c> the adapter uses.</summary>
internal sealed record QBitProperties(
    [property: JsonPropertyName("piece_size")] long PieceSize,
    [property: JsonPropertyName("save_path")] string SavePath);
