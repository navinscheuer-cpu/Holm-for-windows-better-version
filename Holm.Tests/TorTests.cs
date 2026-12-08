using System.Linq;
using WinNotch;
using Xunit;

namespace Holm.Tests;

public class TorTests
{
    [Fact]
    public void ProgressIsReadFromTheLog()
    {
        Assert.Equal(75, TorSession.Progress("Dec 08 11:00:00.000 [notice] Bootstrapped 75% (enough_dirinfo): Loaded"));
        Assert.Null(TorSession.Progress("[warn] 86 connections have failed:"));
    }

    [Fact]
    public void OneCountryOnEachContinent()
        => Assert.Equal(6, TorSession.Countries.Select(c => c.Continent).Distinct().Count());
}
