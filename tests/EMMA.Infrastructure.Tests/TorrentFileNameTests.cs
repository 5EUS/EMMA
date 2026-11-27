using System.Text;

using EMMA.Infrastructure.Torrents;

using Xunit;

namespace EMMA.Infrastructure.Tests;

/// <summary>Tests for <see cref="TorrentFileName"/>.</summary>
public sealed class TorrentFileNameTests
{
    /// <summary>The name is read from the info dictionary, past the other keys before it.</summary>
    [Fact]
    public void TheNameIsReadFromTheInfoDictionary()
    {
        byte[] file = Encoding.UTF8.GetBytes("d8:announce20:http://tracker/x/ann4:infod6:lengthi100e4:name9:video.mkv12:piece lengthi16384eee");

        Assert.Equal("video.mkv", TorrentFileName.Read(file));
    }

    /// <summary>A name with characters outside ASCII is read as UTF-8, and lists and nested dictionaries are skipped over.</summary>
    [Fact]
    public void NonAsciiNamesAndNestedValuesAreHandled()
    {
        byte[] file = Encoding.UTF8.GetBytes("d13:announce-listll3:abcee4:infod5:filesld6:lengthi1e4:pathl1:aeee4:name6:寂寂ee");

        Assert.Equal("寂寂", TorrentFileName.Read(file));
    }

    /// <summary>Anything that is not a torrent, or is cut short, reads as no name rather than failing.</summary>
    /// <param name="text">The file's text.</param>
    [Theory]
    [InlineData("")]
    [InlineData("not a torrent")]
    [InlineData("d4:infod4:name9:vid")]
    [InlineData("d4:infod6:lengthi5eee")]
    [InlineData("d4:infod4:name99999999999:xee")]
    public void BrokenFilesHaveNoName(string text) => Assert.Null(TorrentFileName.Read(Encoding.UTF8.GetBytes(text)));
}
