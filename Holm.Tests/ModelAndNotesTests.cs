using System.Net;
using System.Security.Cryptography;
using WinNotch;

namespace WinNotch.Tests;

public class ModelAndNotesTests
{
    sealed class Server(byte[] body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
            return Task.FromResult(response);
        }
    }

    static string Folder() => Path.Combine(Path.GetTempPath(), "holm-model-" + Guid.NewGuid().ToString("N"));

    static (byte[] Bytes, ModelInfo Model) Fake(int size = 5000)
    {
        var bytes = new byte[size];
        new Random(4).NextBytes(bytes);
        return (bytes, new ModelInfo("fake.onnx", "Fake", size, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
    }

    [Fact]
    public async Task A_model_is_fetched_once_checked_and_kept()
    {
        var (bytes, model) = Fake();
        var server = new Server(bytes);
        var folder = Folder();
        try
        {
            var store = new ModelStore(folder, new HttpClient(server));
            Assert.False(store.IsReady(model));
            Assert.Null(await store.EnsureAsync(model));
            Assert.True(store.IsReady(model));
            Assert.Null(await store.EnsureAsync(model)); // already there: no second download
            Assert.Equal(1, server.Calls);
            Assert.Empty(Directory.GetFiles(folder, "*.part"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task A_wrong_file_is_thrown_away()
    {
        var (bytes, model) = Fake();
        var tampered = bytes.ToArray();
        tampered[100] ^= 0xFF; // same size, different content
        var folder = Folder();
        try
        {
            var store = new ModelStore(folder, new HttpClient(new Server(tampered)));
            Assert.Contains("checksum", await store.EnsureAsync(model));
            Assert.False(store.IsReady(model));
            Assert.Empty(Directory.GetFiles(folder));
            Assert.NotNull(await new ModelStore(folder, new HttpClient(new Server(bytes, HttpStatusCode.NotFound))).EnsureAsync(model));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Release_notes_are_made_plain_and_the_link_has_no_personal_data()
    {
        var note = ReleaseNotes.Read("""{"name":"Holm 3.0","html_url":"https://github.com/x/y/releases/tag/v3.0","body":"## Neu\r\n- **Kamera** mit [Hilfe](https://x.y)\r\n- `Suche`\r\n\r\n\r\n\r\nEnde"}""", "3.0")!;
        Assert.Equal("Holm 3.0", note.Title);
        Assert.Equal("Neu\n• Kamera mit Hilfe\n• Suche\n\nEnde", note.Text);
        Assert.StartsWith("https://github.com/", ReleaseNotes.Read("""{"html_url":"https://evil.example/x"}""", "1")!.Url);
        Assert.Null(ReleaseNotes.Read("not json", "1"));

        string link = ReleaseNotes.ReportLink("2.19.0", "Windows 11");
        Assert.StartsWith("https://github.com/" + ModelInfo.Repository + "/issues/new?", link);
        Assert.Contains("Holm%202.19.0", link);
    }
}
