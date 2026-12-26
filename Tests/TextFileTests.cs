using Shared;
using Xunit;

namespace NefMotoOpenSource.Tests;

public sealed class TextFileTests
{
    [Fact]
    public void Decode_Latin1Umlaut()
    {
        Assert.Equal("\u00fc", TextFile.Decode(new byte[] { 0xfc }));
    }

    [Fact]
    public void Decode_Utf8Umlaut()
    {
        Assert.Equal("\u00fc", TextFile.Decode(new byte[] { 0xc3, 0xbc }));
    }
}
