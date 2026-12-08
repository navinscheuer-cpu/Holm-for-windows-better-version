using WinNotch;
using Xunit;

namespace Holm.Tests;

public class WarpTests
{
    [Theory]
    [InlineData("Status update: Connected\nSuccess", WarpState.On)]
    [InlineData("Status update: Disconnected\nReason: Manual", WarpState.Off)]
    [InlineData("Status update: Connecting", WarpState.Connecting)]
    [InlineData("Status update: Registration Missing", WarpState.NotSetUp)]
    [InlineData("", WarpState.Unknown)]
    public void TheStatusIsRead(string output, WarpState state) => Assert.Equal(state, Warp.Read(output));

    [Fact]
    public void TheCheckPageIsRead()
    {
        Assert.Equal(new WarpTrace("203.0.113.7", "CH", "ZRH", true), Warp.ReadTrace("fl=1\r\nip=203.0.113.7\r\ncolo=ZRH\r\nloc=CH\r\nwarp=on\r\n"));
        Assert.Null(Warp.ReadTrace("<html></html>"));
    }
}
