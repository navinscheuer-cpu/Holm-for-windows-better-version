using System.Net;
using System.Net.Http.Headers;
using WinNotch.Updates;

namespace WinNotch.Tests;

public class UpdateCheckTests
{
    sealed class Github : HttpMessageHandler
    {
        public int Calls, NotModified;
        public bool SendsTag;

        const string Tag = "v9.9.9", Repo = "https://github.com/navinscheuer-cpu/Holm-for-windows-better-version";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (request.Headers.TryGetValues("If-None-Match", out var tags) && tags.Contains("\"abc\""))
            {
                SendsTag = true;
                NotModified++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            string name = $"Holm-9.9.9-win-x64.zip";
            string json = $$"""
                {"tag_name":"{{Tag}}","draft":false,"prerelease":false,"assets":[{"name":"{{name}}","state":"uploaded","size":1000,
                "digest":"sha256:{{new string('a', 64)}}","browser_download_url":"{{Repo}}/releases/download/{{Tag}}/{{name}}"}]}
                """;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            response.Headers.ETag = new EntityTagHeaderValue("\"abc\"");
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task A_repeated_check_asks_if_anything_changed_and_still_knows_the_answer()
    {
        var github = new Github();
        using var service = new UpdateService(new HttpClient(github));

        var first = await service.CheckAsync(new Version(1, 0, 0));
        var second = await service.CheckAsync(new Version(1, 0, 0));

        Assert.NotNull(first);
        Assert.Equal(new Version(9, 9, 9), second!.Version);
        Assert.Equal(1, github.NotModified);
        Assert.True(github.SendsTag);
        Assert.Null(await service.CheckAsync(new Version(9, 9, 9))); // nothing newer than what runs
    }
}
