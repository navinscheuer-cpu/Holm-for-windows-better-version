using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WinNotch;

namespace Holm.App;

/// <summary>The links of a text as lines you can click; they open in the browser.</summary>
internal static class LinkViews
{
    public static void Fill(Panel panel, string? text, IBrush color)
    {
        panel.Children.Clear();
        foreach (var uri in TextLinks.Find(text))
        {
            var line = new TextBlock
            {
                Text = "↗ " + uri.AbsoluteUri, Foreground = color, TextDecorations = TextDecorations.Underline, FontSize = 12,
                MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = new Cursor(StandardCursorType.Hand),
                Margin = new Thickness(0, 4, 0, 0),
            };
            ToolTip.SetTip(line, uri.AbsoluteUri); // see where it goes before you click
            line.PointerReleased += async (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Left) return;
                e.Handled = true;
                if (TopLevel.GetTopLevel(line) is { } top) await top.Launcher.LaunchUriAsync(uri);
            };
            panel.Children.Add(line);
        }
        panel.IsVisible = panel.Children.Count > 0;
    }

    /// <summary>The content with its links under it, or the content alone when there are none.</summary>
    public static Control Under(Control content, string text, IBrush color)
    {
        var links = new StackPanel();
        Fill(links, text, color);
        if (!links.IsVisible) return content;
        return new StackPanel { Children = { content, links } };
    }
}
