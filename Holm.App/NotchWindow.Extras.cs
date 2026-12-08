using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Holm.App.Controls;
using WinNotch;

namespace Holm.App;

/// <summary>Own tools in the open notch: the translator and quick launch.</summary>
public sealed partial class NotchWindow
{
    readonly StackPanel _translatePage = new() { IsVisible = false, Spacing = 6 };
    readonly StackPanel _launchPage = new() { IsVisible = false, Spacing = 6 };
    NotchButton _translateToolBtn = null!, _launchToolBtn = null!, _calendarToolBtn = null!, _mailToolBtn = null!, _spotifyToolBtn = null!, _listenToolBtn = null!;
    readonly TextBox _translateBox = NotchTextBox(), _launchName = NotchTextBox(), _launchTarget = NotchTextBox();
    readonly TextBlock _translateResult = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0) };
    readonly WrapPanel _launchButtons = new();
    int _translateFrom, _translateTo = 1, _translateRun; // 0 is "Auto", 1 Deutsch
    string? _translation;

    static string LaunchFile => Path.Combine(Diag.Folder, "quicklaunch.json");

    void BuildExtraButtons()
    {
        _translateToolBtn = ActionButton("Translate", "", "Translator", () => ToggleTool(Tool.Translate));
        _launchToolBtn = ActionButton("Start", "", "Quick launch and chance", () => ToggleTool(Tool.Launch));
        _calendarToolBtn = ActionButton("Calendar", "", "Calendar", () =>
        {
            CloseFromInside();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowHub("calendar"), Avalonia.Threading.DispatcherPriority.Background);
        });
        _listenToolBtn = ActionButton("Listen", "\uE720", "Lesson notes (microphone)", () =>
        {
            CloseFromInside();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowHub("listen"), Avalonia.Threading.DispatcherPriority.Background);
        });
        _mailToolBtn = ActionButton("Mail", "", "Mail (right-click for Gmail)", () => OpenFirst("Mail", "outlookmail:", "https://outlook.live.com/mail/"));
        var gmail = new MenuItem { Header = "Open Gmail" };
        gmail.Click += (_, _) => OpenFirst("Gmail", "https://mail.google.com/");
        _mailToolBtn.ContextMenu = new ContextMenu { Items = { gmail } };
        _spotifyToolBtn = ActionButton("Spotify", "", "Spotify", () => OpenFirst("Spotify", "spotify:", "https://open.spotify.com/"));
    }

    NotchButton ActionButton(string word, string glyph, string tip, Action act)
    {
        var button = ToolWord(word, glyph);
        ToolTip.SetTip(button, tip);
        button.Click += () => act();
        _toolBar.Children.Add(button);
        return button;
    }

    /// <summary>Opens the app, or else its website.</summary>
    void OpenFirst(string name, params string[] targets)
    {
        CloseFromInside();
        foreach (string target in targets)
        {
            try { _shell.Open(target); return; }
            catch (Exception ex) { Diag.Log(name + ": " + ex.Message); }
        }
        ShowPeek(null, $"Couldn't open {name}", "", null, seconds: 3);
    }

    static Button SmallButton(string label, Action act)
    {
        var button = new Button { Content = label, FontSize = 11.5, Foreground = Look.Ink, Background = Look.InkA(0x1F), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 4), Margin = new Thickness(0, 0, 6, 4) };
        button.Click += (_, _) => act();
        return button;
    }

    Control BuildTranslatePage()
    {
        _translateBox.MaxLength = Translator.MaxBytes;
        _translateBox.PlaceholderText = "Type a text, then press Enter";
        _translateBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Translate();
        }, RoutingStrategies.Tunnel);
        AllowTyping(_translateBox);

        var targets = new WrapPanel();
        var chips = new System.Collections.Generic.List<Button>();
        void Mark()
        {
            for (int i = 0; i < chips.Count; i++) chips[i].Background = Look.InkA(i + 1 == _translateTo ? (byte)0x55 : (byte)0x1F);
        }
        for (int i = 1; i < Translator.Languages.Count; i++)
        {
            int index = i;
            var chip = SmallButton(Translator.Languages[i].Name, () => { _translateTo = index; Mark(); if (!string.IsNullOrWhiteSpace(_translateBox.Text)) Translate(); });
            chips.Add(chip);
            targets.Children.Add(chip);
        }
        Mark();
        Button from = null!;
        from = SmallButton("From: Auto", () =>
        {
            _translateFrom = (_translateFrom + 1) % Translator.Languages.Count;
            from.Content = "From: " + Translator.Languages[_translateFrom].Name;
        });
        var row = new WrapPanel();
        row.Children.Add(from);
        row.Children.Add(SmallButton("Translate", Translate));
        row.Children.Add(SmallButton("From clipboard", async () =>
        {
            try
            {
                if (Clipboard == null || await Clipboard.TryGetTextAsync() is not { Length: > 0 } text) { ShowTranslation(null, "No text in the clipboard"); return; }
                _translateBox.Text = text.Length > Translator.MaxBytes ? text[..Translator.MaxBytes] : text;
                Translate();
            }
            catch (Exception ex) { Diag.Log("Translator clipboard: " + ex.Message); }
        }));

        _translatePage.Children.Add(PageTitle("Translator · the text is sent to MyMemory"));
        _translatePage.Children.Add(_translateBox);
        _translatePage.Children.Add(targets);
        _translatePage.Children.Add(row);
        var result = NotchButton.Row(_translateResult);
        ToolTip.SetTip(result, "Click to copy");
        result.Click += async () =>
        {
            if (_translation is { } done && await TrySetClipboardAsync(done)) _translateResult.Text = done + "  \u2713 copied";
        };
        _translatePage.Children.Add(result);
        return _translatePage;
    }

    async void Translate()
    {
        int run = ++_translateRun;
        ShowTranslation(null, "Translating…");
        var (text, error) = await Translator.TranslateAsync(_translateBox.Text ?? "",
            Translator.Languages[_translateFrom].Code, Translator.Languages[_translateTo].Code);
        if (run == _translateRun) ShowTranslation(text, error);
    }

    void ShowTranslation(string? text, string? other)
    {
        _translation = text;
        _translateResult.Text = text ?? other ?? "";
        if (_state == NotchState.Expanded) ApplyState(animate: true);
    }

    Control BuildLaunchPage()
    {
        _launchName.PlaceholderText = "Name";
        _launchName.MaxLength = 30;
        _launchTarget.PlaceholderText = "Web address or path to a program or folder";
        AllowTyping(_launchName);
        AllowTyping(_launchTarget);
        _launchPage.Children.Add(PageTitle("Quick launch · right-click a button to remove it"));
        _launchPage.Children.Add(_launchButtons);
        _launchPage.Children.Add(_launchName);
        _launchPage.Children.Add(_launchTarget);
        var add = SmallButton("Add", () =>
        {
            var list = QuickLaunch.Load(LaunchFile);
            if (list.Count >= QuickLaunch.Max || QuickLaunch.Make(_launchName.Text, _launchTarget.Text) is not { } entry) return;
            list.Add(entry);
            QuickLaunch.Save(LaunchFile, list);
            _launchName.Text = _launchTarget.Text = "";
            ShowLaunchButtons();
        });
        add.HorizontalAlignment = HorizontalAlignment.Left;
        _launchPage.Children.Add(add);

        // Chance: dice, a coin, and one of your friends.
        var drawn = new TextBlock { FontSize = 22, FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 0), MinHeight = 30 };
        var chance = new WrapPanel();
        chance.Children.Add(SmallButton("Roll a die", () => drawn.Text = "\U0001F3B2 " + Random.Shared.Next(1, 7)));
        chance.Children.Add(SmallButton("Flip a coin", () => drawn.Text = "\U0001FA99 " + (Random.Shared.Next(2) == 0 ? "Heads (Kopf)" : "Tails (Zahl)")));
        chance.Children.Add(SmallButton("1\u2013100", () => drawn.Text = Random.Shared.Next(1, 101).ToString(System.Globalization.CultureInfo.CurrentCulture)));
        chance.Children.Add(SmallButton("Pick a friend", () =>
        {
            var friends = _friends.Friends;
            drawn.Text = friends.Count == 0 ? "No friends yet" : "\U0001F449 " + friends[Random.Shared.Next(friends.Count)].Name;
        }));
        _launchPage.Children.Add(PageTitle("Chance"));
        _launchPage.Children.Add(chance);
        _launchPage.Children.Add(drawn);
        return _launchPage;
    }

    void ShowLaunchButtons()
    {
        _launchButtons.Children.Clear();
        foreach (var entry in QuickLaunch.Load(LaunchFile))
        {
            var button = SmallButton(entry.Name, () =>
            {
                try { _shell.Open(entry.Target); }
                catch (Exception ex) { Diag.Log("Quick launch: " + ex.Message); ShowPeek(null, $"Couldn't open {entry.Name}", "", null, seconds: 3); }
            });
            ToolTip.SetTip(button, entry.Target);
            var remove = new MenuItem { Header = "Remove" };
            remove.Click += (_, _) =>
            {
                QuickLaunch.Save(LaunchFile, QuickLaunch.Load(LaunchFile).Where(e => e != entry).ToList());
                ShowLaunchButtons();
            };
            button.ContextMenu = new ContextMenu { Items = { remove } };
            _launchButtons.Children.Add(button);
        }
        if (_state == NotchState.Expanded) ApplyState(animate: true);
    }
}
