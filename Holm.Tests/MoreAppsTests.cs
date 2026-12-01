using WinNotch.Notify;

namespace WinNotch.Tests;

public class MoreAppsTests
{
    [Theory]
    [InlineData("mail.google.com", "gmail")]
    [InlineData("mail.proton.me", "protonmail")]
    [InlineData("instagram.com", "instagram")]
    public void A_browser_notification_is_recognised(string site, string key)
        => Assert.Equal(key, Messengers.Parse("Chrome", null, new[] { "Jonas", "Hi", site }, 1, DateTimeOffset.Now)!.App);
}
