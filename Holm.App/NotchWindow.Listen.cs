using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WinNotch;

namespace Holm.App;

/// <summary>Lesson notes, and the red sign that is always on screen while the microphone listens.</summary>
public sealed partial class NotchWindow
{
    ListenController _listen = null!;
    Window? _listenSign;

    void InitListen()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        _listen = new ListenController(Path.Combine(Diag.Folder, "models"), Path.Combine(documents, "Holm Notes"));
        _listen.Changed += ShowListenSign;
    }

    HubView NewListenPage() => new ListenPage(_listen, MyCalendar(), TrySetClipboardAsync, target =>
    {
        try { _shell.Open(target); }
        catch (Exception ex) { Diag.Log("Notes folder: " + ex.Message); }
    });

    void ShowListenSign()
    {
        if (!_listen.Listening)
        {
            var old = _listenSign;
            _listenSign = null;
            old?.Close();
            return;
        }
        if (_listenSign != null) return;
        var stop = new Button { Content = "Stop", FontSize = 12, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3) };
        stop.Click += async (_, _) => await _listen.StopAsync();
        var open = new Button { Content = "● Holm is listening", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Background = Brushes.Transparent, Padding = new Thickness(4, 3) };
        open.Click += (_, _) => ShowHub("listen");
        var sign = new Window
        {
            WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, Topmost = true, CanResize = false, ShowActivated = false,
            SizeToContent = SizeToContent.WidthAndHeight, Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)), CornerRadius = new CornerRadius(16), Padding = new Thickness(10, 4, 6, 4),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, stop } },
            },
        };
        _listenSign = sign;
        sign.Opened += (_, _) =>
        {
            if ((Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null)) is not { } screen) return;
            var area = screen.WorkingArea;
            int width = (int)(sign.Bounds.Width * screen.Scaling);
            sign.Position = new PixelPoint(area.Right - width - 16, area.Y + 12);
        };
        // Closing the sign (Alt+F4) ends the listening: there is no listening without a sign.
        sign.Closed += async (_, _) => { if (_listenSign != sign) return; _listenSign = null; await _listen.StopAsync(); };
        sign.Show();
    }
}
