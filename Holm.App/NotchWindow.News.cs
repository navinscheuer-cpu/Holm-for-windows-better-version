using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WinNotch;

namespace Holm.App;

/// <summary>"What's new": after an update Holm says so and shows the notes of the new version from GitHub.</summary>
public sealed partial class NotchWindow
{
    ReleaseNote? _news;

    static string VersionText => RunningVersion.ToString(3);

    static string ReportUrl => ReleaseNotes.ReportLink(VersionText, "Windows " + Environment.OSVersion.Version);

    HubView NewNewsPage() => new NewsPage(() => _news, async () => _news = await ReleaseNotes.FetchAsync(VersionText), url => _shell.Open(url), ReportUrl);

    /// <summary>
    /// A little after start: if this version is not the one that ran last time, Holm was updated (or just installed). The
    /// notes of the version come from GitHub; a pop-out offers to show them. Nothing else is sent: it is a plain request
    /// for a public page.
    /// </summary>
    async Task ShowWhatsNewAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            string file = Path.Combine(Diag.Folder, "lastversion.txt");
            string? before = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            if (before == VersionText) return;
            File.WriteAllText(file, VersionText);
            _news = await ReleaseNotes.FetchAsync(VersionText);
            if (_news == null || _busy || _taskVisible || _hiddenForFullscreen) return;
            string first = _news.Text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim('•', ' ') ?? "See what changed";
            if (first.Length > 70) first = first[..70] + "…";
            ShowTask("", GreenBrush, $"Holm {VersionText} is installed", first, null,
                     ("What's new", () => { HideTask(); ShowHub("news"); }), ("Later", HideTask));
            _taskHide.Interval = TimeSpan.FromSeconds(20);
            _taskHide.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diag.Log("What's new: " + ex.Message);
        }
    }
}
