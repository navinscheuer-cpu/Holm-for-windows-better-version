using WinNotch;

namespace WinNotch.Tests;

public class ExtrasTests
{
    [Fact]
    public void Only_web_links_are_found()
    {
        var links = TextLinks.Find("see https://example.com/a?b=1, www.example.org. not file://c/x or javascript:alert(1) or me@www.mail.com");
        Assert.Equal(new[] { "https://example.com/a?b=1", "https://www.example.org/" }, links.Select(l => l.AbsoluteUri));
    }

    [Fact]
    public void A_translation_is_read_and_a_refusal_is_not()
    {
        Assert.Equal("it's", Translator.Read("{\"responseData\":{\"translatedText\":\"it&#39;s\"},\"responseStatus\":200}"));
        Assert.Null(Translator.Read("{\"responseData\":{\"translatedText\":\"LIMIT\"},\"responseStatus\":\"429\"}"));
        Assert.Null(Translator.Read("nonsense"));
    }

    [Fact]
    public void Quick_launch_needs_a_name_and_a_target()
    {
        Assert.Equal("https://www.example.com", QuickLaunch.Make("Web", "www.example.com")!.Target);
        Assert.Null(QuickLaunch.Make("", "x"));
        Assert.Null(QuickLaunch.Make("x", " "));
    }
}
