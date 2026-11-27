using System.Globalization;
using System.Text;

namespace EMMA.Infrastructure.Torrents;

/// <summary>
/// Reads the name a <c>.torrent</c> file gives its content (<c>info.name</c>) from its bencoding. It is only used to
/// recognise a torrent the backend already has, because the info hash that would name it is a SHA-1 the host does not compute.
/// </summary>
internal static class TorrentFileName
{
    private const int MaxDepth = 32;

    /// <summary>Reads the name.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <returns>The name, or <see langword="null"/> when the file has none or is not a torrent.</returns>
    public static string? Read(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data[0] != (byte)'d')
        {
            return null;
        }

        int position = 1;
        while (position < data.Length && data[position] != (byte)'e')
        {
            if (!ReadString(data, ref position, out ReadOnlySpan<byte> key))
            {
                return null;
            }

            if (key.SequenceEqual("info"u8) && position < data.Length && data[position] == (byte)'d')
            {
                position++;
                return NameIn(data, ref position);
            }

            if (!Skip(data, ref position, 1))
            {
                return null;
            }
        }

        return null;
    }

    private static string? NameIn(ReadOnlySpan<byte> data, ref int position)
    {
        while (position < data.Length && data[position] != (byte)'e')
        {
            if (!ReadString(data, ref position, out ReadOnlySpan<byte> key))
            {
                return null;
            }

            if (key.SequenceEqual("name"u8))
            {
                return ReadString(data, ref position, out ReadOnlySpan<byte> name) ? Encoding.UTF8.GetString(name) : null;
            }

            if (!Skip(data, ref position, 2))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Reads a length-prefixed string (<c>4:name</c>) and moves past it.</summary>
    private static bool ReadString(ReadOnlySpan<byte> data, ref int position, out ReadOnlySpan<byte> value)
    {
        value = default;
        int colon = position;
        while (colon < data.Length && data[colon] >= (byte)'0' && data[colon] <= (byte)'9' && colon - position < 9)
        {
            colon++;
        }

        if (colon == position || colon >= data.Length || data[colon] != (byte)':'
            || !int.TryParse(data[position..colon], NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length > data.Length - colon - 1)
        {
            return false;
        }

        value = data.Slice(colon + 1, length);
        position = colon + 1 + length;
        return true;
    }

    /// <summary>Moves past one value of any kind.</summary>
    private static bool Skip(ReadOnlySpan<byte> data, ref int position, int depth)
    {
        if (depth > MaxDepth || position >= data.Length)
        {
            return false;
        }

        switch (data[position])
        {
            case (byte)'i':
                int end = data[position..].IndexOf((byte)'e');
                if (end < 0)
                {
                    return false;
                }

                position += end + 1;
                return true;
            case (byte)'l':
                position++;
                while (position < data.Length && data[position] != (byte)'e')
                {
                    if (!Skip(data, ref position, depth + 1))
                    {
                        return false;
                    }
                }

                position++;
                return position <= data.Length;
            case (byte)'d':
                position++;
                while (position < data.Length && data[position] != (byte)'e')
                {
                    if (!ReadString(data, ref position, out _) || !Skip(data, ref position, depth + 1))
                    {
                        return false;
                    }
                }

                position++;
                return position <= data.Length;
            default:
                return ReadString(data, ref position, out _);
        }
    }
}
