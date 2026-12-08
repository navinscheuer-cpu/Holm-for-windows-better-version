using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Holm.Platform;
using WinNotch;

namespace Holm.App;

/// <summary>The headings, cards and rows this page is built from, as on the other pages.</summary>
static class PageParts
{
    public static TextBlock Text(string text, double size = 13, IBrush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Look.Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = HubTheme.Dim, Margin = new Thickness(4, 14, 0, 6),
    };

    public static Border Card(Control content) => new()
    {
        Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(12)), Padding = new Thickness(16),
        BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = content,
    };
}

/// <summary>Turns a USB stick into a key and chooses what happens when it is plugged in.</summary>
internal sealed class UsbKeyPage : HubView
{
    readonly UsbKeySettings _key;
    readonly Action _save;
    readonly Func<List<RemovableDrive>> _drives;
    readonly ComboBox _stick = new() { Width = 260 };
    readonly TextBlock _status = PageParts.Text("", 12, HubTheme.Dim);
    List<RemovableDrive> _found = new();

    public UsbKeyPage(UsbKeySettings key, Action save, Func<List<RemovableDrive>> drives, Action test, Func<bool> watching)
    {
        (_key, _save, _drives) = (key, save, drives);
        var look = HubTheme.Action("Look again");
        var make = HubTheme.Action("Make it my key", primary: true);
        look.Click += async (_, _) => await FindAsync();
        make.Click += (_, _) =>
        {
            if (_stick.SelectedIndex < 0 || _stick.SelectedIndex >= _found.Count) { _status.Text = "Plug in a stick and press Look again."; return; }
            var drive = _found[_stick.SelectedIndex];
            if (UsbKey.Write(drive.Root) is not { } id) { _status.Text = "The stick can't be written to."; return; }
            _key.Id = id;
            _save();
            _status.Text = $"{drive.Name} is your key now. Pull it out and plug it in again.";
        };
        var forget = HubTheme.Action("Forget the key");
        forget.Click += (_, _) => { _key.Id = ""; _save(); _status.Text = "No key any more."; };

        var setup = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                PageParts.Text("Any USB stick works (USB-C too). Holm adds one small file, holm-key.txt. Your other files stay, and nothing on the stick is ever run."),
                new WrapPanel { Children = { _stick, new Border { Width = 8 }, look, new Border { Width = 8 }, make } },
                _status,
            },
        };
        if (!watching()) _status.Text = "Turn on “USB drives” in the settings, or Holm won't notice the stick.";
        else _status.Text = _key.Id.Length > 0 ? "You have a key." : "No key yet.";

        CheckBox Option(string label, bool on, Action<bool> set)
        {
            var box = new CheckBox { Content = label, IsChecked = on };
            box.IsCheckedChanged += (_, _) => { set(box.IsChecked == true); _save(); };
            return box;
        }
        var open = HubTheme.Field("Folder, program or website to open (optional)");
        open.Text = _key.Open;
        open.TextChanged += (_, _) => { _key.Open = open.Text ?? ""; _save(); };
        var tryIt = HubTheme.Action("Try it now");
        tryIt.Click += (_, _) => test();
        var actions = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Option("Greet me", _key.Greet, v => _key.Greet = v),
                Option("Start the music", _key.PlayMusic, v => _key.PlayMusic = v),
                Option("Lock the PC when I pull the stick out", _key.LockWhenPulled, v => _key.LockWhenPulled = v),
                open, tryIt,
            },
        };

        var column = new StackPanel();
        column.Children.Add(PageParts.Heading("Your key"));
        column.Children.Add(PageParts.Card(setup));
        column.Children.Add(PageParts.Heading("When it is plugged in"));
        column.Children.Add(PageParts.Card(actions));
        column.Children.Add(forget);
        forget.Margin = new Thickness(0, 12, 0, 0);
        Child = HubTheme.Scroller(column);
        _ = FindAsync();
        Anim.Cascade(column);
    }

    async Task FindAsync()
    {
        _found = await Task.Run(_drives);
        _stick.ItemsSource = _found.Select(d => d.Name).ToList();
        _stick.SelectedIndex = _found.Count > 0 ? 0 : -1;
        _stick.PlaceholderText = "No stick plugged in";
    }
}
