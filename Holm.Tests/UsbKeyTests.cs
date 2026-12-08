using System.IO;
using WinNotch;
using Xunit;

namespace Holm.Tests;

public class UsbKeyTests
{
    [Fact]
    public void OnlyTheRightStickIsTheKey()
    {
        var folder = Directory.CreateTempSubdirectory("holm-key-").FullName;
        try
        {
            Assert.False(UsbKey.Matches(folder, "ABC"));
            string id = UsbKey.Write(folder)!;
            Assert.True(UsbKey.Matches(folder, id));
            Assert.False(UsbKey.Matches(folder, id[..^1] + "x"));
            Assert.False(UsbKey.Matches(folder, ""));
        }
        finally { Directory.Delete(folder, true); }
    }
}
