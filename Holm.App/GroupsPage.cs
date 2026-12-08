using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WinNotch;
using WinNotch.Sharing;

namespace Holm.App;

/// <summary>What the Groups page can ask the notch to do.</summary>
internal sealed class GroupActions
{
    public required Func<string> MyKey { get; init; }
    public required Action<FriendGroup, string> Send { get; init; }
    public required Action<FriendGroup, string, string?> Reply { get; init; }
    public required Action<FriendGroup, string> SendGif { get; init; }
    public required Action<FriendGroup, string> SendPoll { get; init; }
    public required Action<FriendGroup, FriendMessage> Retry { get; init; }
    public required Action<FriendGroup, FriendMessage, string?> React { get; init; }
    public required Action<FriendGroup, FriendMessage, int> Vote { get; init; }
    public required Func<FriendGroup, string, IReadOnlyList<string>, bool> Change { get; init; }
    public required Action<FriendGroup, string[]> SendFiles { get; init; }
}

/// <summary>
/// Group chat, looking like the Chat page: the groups on the left, the one you're in on the right with a header,
/// bubbles that run together and a round message box.
/// </summary>
internal sealed class GroupsPage : HubView
{
    static IBrush B(uint argb) => new SolidColorBrush(Color.FromUInt32(argb)).ToImmutable();

    // The same shades as ChatPage.
    static readonly IBrush ListBack = Look.InkA(0x0E), ConversationBack = HubTheme.ConversationVeil, TheirBubble = HubTheme.CardStrong,
        Composer = HubTheme.CardStrong, ComposerEdge = Look.InkA(0x1C);
    static readonly IBrush MyBubble = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromRgb(0x2E, 0x7B, 0xFF), 0), new GradientStop(Color.FromRgb(0x7B, 0x4D, 0xFF), 1) },
    }.ToImmutable();

    const long GroupSeconds = 180, TimeGapSeconds = 15 * 60;

    readonly GroupStore _groups;
    readonly ChatStore _chats;
    readonly SocialContext _social;
    readonly GroupActions _do;
    readonly StackPanel _list = new();
    readonly Border _right = new() { Background = ConversationBack };
    StackPanel _messages = new();
    Action<FriendMessage> _replyTo = _ => { };
    Action<string> _mention = _ => { };
    ScrollViewer? _scroll;
    bool _gone;
    readonly System.Collections.Generic.HashSet<string> _seen = new();
    bool _filled;

    /// <summary>The group whose conversation is shown.</summary>
    public string? GroupId { get; private set; }

    public GroupsPage(GroupStore groups, ChatStore chats, SocialContext social, GroupActions actions, string? with)
    {
        (_groups, _chats, _social, _do) = (groups, chats, social, actions);

        var left = new Grid { Background = ListBack, RowDefinitions = new RowDefinitions("Auto,*") };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(14, 12, 12, 8) };
        top.Children.Add(new TextBlock { Text = "Your groups", FontSize = 13.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var add = RoundButton(new TextBlock { Text = "+", FontSize = 20, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                              "New group", 34, HubTheme.Card, HubTheme.Selected);
        add.PointerReleased += (_, e) => { e.Handled = true; ShowCreate(); };
        Grid.SetColumn(add, 1);
        top.Children.Add(add);
        left.Children.Add(top);
        _list.Margin = new Thickness(8, 0, 2, 8);
        var listScroll = HubTheme.Scroller(_list);
        Grid.SetRow(listScroll, 1);
        left.Children.Add(listScroll);

        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("272,1,*") };
        layout.Children.Add(left);
        var divider = new Border { Background = HubTheme.Line };
        Grid.SetColumn(divider, 1);
        layout.Children.Add(divider);
        Grid.SetColumn(_right, 2);
        layout.Children.Add(_right);
        Child = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = layout };

        _chats.Changed += OnChatChanged;
        _groups.Changed += OnGroupsChanged;

        string? first = with != null && _groups.Find(with) != null ? with
            : _groups.All.OrderByDescending(g => _chats.Unread(g.Id)).ThenByDescending(g => _chats.Last(g.Id)?.Sent ?? 0).FirstOrDefault()?.Id;
        if (first != null) Show(first);
        else ShowCreate();
    }

    /// <summary>Only the conversation: the combined chat page has the list.</summary>
    internal void HideList()
    {
        if (Child is not Border { Child: Grid layout } frame) return;
        frame.BorderThickness = new Thickness(0);
        frame.CornerRadius = new CornerRadius(0);
        layout.ColumnDefinitions = new ColumnDefinitions("0,0,*");
        foreach (var part in layout.Children) part.IsVisible = Grid.GetColumn(part) == 2;
    }

    public override void Detach()
    {
        _gone = true;
        _chats.Changed -= OnChatChanged;
        _groups.Changed -= OnGroupsChanged;
    }

    /// <summary>Marks the shown group read when the window comes forward.</summary>
    public void Seen()
    {
        if (GroupId != null && TopLevel.GetTopLevel(this) is Window { IsActive: true }) _chats.MarkRead(GroupId);
    }

    void OnChatChanged(string id) => Dispatcher.UIThread.Post(() =>
    {
        if (_gone) return;
        if (id == GroupId)
        {
            FillMessages();
            if (TopLevel.GetTopLevel(this) is Window { IsActive: true }) _chats.MarkRead(id);
        }
        FillList();
    });

    void OnGroupsChanged() => Dispatcher.UIThread.Post(() => { if (!_gone) FillList(); });

    // ───────────── the groups ─────────────

    void FillList()
    {
        _list.Children.Clear();
        foreach (var group in _groups.All.OrderByDescending(g => _chats.Last(g.Id)?.Sent ?? 0)) _list.Children.Add(Row(group));
    }

    Control Row(FriendGroup group)
    {
        int unread = _chats.Unread(group.Id);
        var last = _chats.Last(group.Id);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        row.Children.Add(Face(group.Name, 44));
        var words = new StackPanel { Margin = new Thickness(11, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = group.Name, FontSize = 13.5, FontWeight = unread > 0 ? FontWeight.Bold : FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock
        {
            Text = last == null ? "Say hi \U0001F44B" : (last.Mine ? "You" : last.Sender) + ": " + FunText.Preview(last.Text).Replace('\n', ' '),
            FontSize = 12, Foreground = unread > 0 ? Look.Ink : HubTheme.Dim, FontWeight = unread > 0 ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0),
        });
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        if (unread > 0)
        {
            var badge = new Border
            {
                Background = HubTheme.Accent, CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = unread > 99 ? "99+" : unread.ToString(CultureInfo.CurrentCulture), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = HubTheme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }
        bool selected = group.Id == GroupId;
        var item = new Border
        {
            Padding = new Thickness(8, 7, 8, 7), CornerRadius = new CornerRadius(10), Cursor = new Cursor(StandardCursorType.Hand), Child = row,
            Background = selected ? HubTheme.Selected : Brushes.Transparent, Margin = new Thickness(0, 0, 0, 1),
        };
        item.PointerEntered += (_, _) => { if (!selected) item.Background = HubTheme.Hover; };
        item.PointerExited += (_, _) => { if (!selected) item.Background = Brushes.Transparent; };
        item.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Show(group.Id); };
        return item;
    }

    // ───────────── a new group ─────────────

    static TextBlock Note(string text) => new() { Text = text, Foreground = HubTheme.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap };

    internal void ShowCreate()
    {
        GroupId = null;
        _scroll = null;
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22) };
        form.Children.Add(new TextBlock { Text = "New group", FontSize = 18, FontWeight = FontWeight.SemiBold });
        form.Children.Add(Note($"Up to {FriendGroup.MaxMembers} people, you included. Everyone needs this version of Holm and has to be friends with all the others."));
        var name = HubTheme.Field("Group name");
        name.MaxLength = FriendGroup.MaxName;
        form.Children.Add(name);
        var boxes = new List<CheckBox>();
        foreach (var friend in _social.Friends())
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            label.Children.Add(Face(friend.Name, 30));
            label.Children.Add(new TextBlock { Text = friend.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Ink });
            var box = new CheckBox { Content = label, Tag = friend.Key };
            boxes.Add(box);
            form.Children.Add(box);
        }
        if (boxes.Count == 0) form.Children.Add(Note("You have no friends in Holm yet. Add them under “Add a friend” first."));
        var error = Note("");
        var create = HubTheme.Action("Create group", primary: true);
        create.Click += (_, _) =>
        {
            var chosen = boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList();
            var group = chosen.Count == 0 ? null : _groups.Create(name.Text ?? "", _do.MyKey(), chosen);
            if (group == null)
            {
                error.Text = $"Enter a name and choose 1 to {FriendGroup.MaxMembers - 1} friends.";
                return;
            }
            Show(group.Id);
            _do.Send(group, "\U0001F44B"); // the first message is how the others learn of the group
        };
        form.Children.Add(create);
        form.Children.Add(error);
        _right.Child = HubTheme.Scroller(form);
        FillList();
    }

    // ───────────── the one you're in ─────────────

    internal void Show(string id)
    {
        if (_groups.Find(id) is not { } group) return;
        GroupId = id;
        var view = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        head.Children.Add(Face(group.Name, 38));
        var names = _social.Friends().Where(f => group.Has(f.Key)).Select(f => f.Name).ToList();
        int unknown = group.Members.Count - 1 - names.Count;
        var words = new StackPanel { Margin = new Thickness(11, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = group.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        string members = "You" + string.Concat(names.Select(n => ", " + n)) + (unknown > 0 ? $" · {unknown} not in your friends yet" : "");
        var line = new TextBlock { Text = members, FontSize = 11.5, Foreground = HubTheme.Dim, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        ToolTip.SetTip(line, members);
        words.Children.Add(line);
        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        var leave = HubTheme.Action("Leave");
        leave.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(leave, "Removes the group on this PC. The others keep it.");
        leave.Click += (_, _) =>
        {
            _chats.Forget(group.Id);
            _groups.Leave(group.Id);
            if (_groups.All.Count > 0) Show(_groups.All[0].Id);
            else ShowCreate();
        };
        var edit = HubTheme.Action("Members");
        edit.Margin = new Thickness(0, 0, 8, 0);
        edit.Click += (_, _) => ShowEdit(group.Id);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { edit, leave } };
        Grid.SetColumn(buttons, 2);
        head.Children.Add(buttons);
        view.Children.Add(new Border { Padding = new Thickness(16, 10, 12, 10), BorderBrush = HubTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = ListBack, Child = head });

        _messages = new StackPanel { Margin = new Thickness(14, 6, 12, 10) }; // a panel can only ever sit in one scroller
        _scroll = HubTheme.Scroller(_messages);
        Grid.SetRow(_scroll, 1);
        view.Children.Add(_scroll);

        var input = HubTheme.Field("Message…", multiline: true);
        input.Background = Brushes.Transparent;
        input.BorderThickness = new Thickness(0);
        foreach (string state in new[] { "PointerOver", "Focused" }) input.Resources["TextControlBackground" + state] = Brushes.Transparent;
        input.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        input.Padding = new Thickness(4, 9, 4, 9);
        input.VerticalContentAlignment = VerticalAlignment.Center;
        input.FontSize = 13.5;
        input.MaxHeight = 120;
        input.AcceptsReturn = false;
        // Replying: what you answer shows above the box until you send or close it.
        string? quote = null;
        var quoting = new TextBlock { FontSize = 11.5, Foreground = HubTheme.Dim, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var quotingBar = new DockPanel { Margin = new Thickness(20, 4, 20, 0), IsVisible = false };
        var drop = HubTheme.Action("\u00d7");
        DockPanel.SetDock(drop, Dock.Right);
        drop.Click += (_, _) => { quote = null; quotingBar.IsVisible = false; };
        quotingBar.Children.Add(drop);
        quotingBar.Children.Add(quoting);
        _replyTo = message =>
        {
            quote = FriendGroup.MakeQuote(message.Mine ? _social.MyName() : message.Sender ?? "?", message.Gif != null ? "GIF" : FunText.Preview(message.Text));
            quoting.Text = "\u21a9 " + quote;
            quotingBar.IsVisible = true;
            input.Focus();
        };
        _mention = name =>
        {
            string text = input.Text ?? "";
            input.Text = text + (text.Length > 0 && !text.EndsWith(' ') ? " " : "") + "@" + name + " ";
            input.CaretIndex = input.Text.Length;
            input.Focus();
        };
        // Typing @ offers the names in this group.
        var mentions = new WrapPanel { Margin = new Thickness(20, 4, 20, 0), IsVisible = false };
        input.TextChanged += (_, _) =>
        {
            string text = input.Text ?? "";
            int at = text.LastIndexOf('@');
            mentions.Children.Clear();
            if (at >= 0 && (at == 0 || char.IsWhiteSpace(text[at - 1])))
                foreach (var friend in _social.Friends().Where(f => group.Has(f.Key) && f.Name.StartsWith(text[(at + 1)..], StringComparison.CurrentCultureIgnoreCase)))
                {
                    if (string.Equals(text[(at + 1)..].Trim(), friend.Name, StringComparison.CurrentCultureIgnoreCase)) continue;
                    var pick = HubTheme.Action("@" + friend.Name);
                    pick.Margin = new Thickness(0, 0, 6, 0);
                    string name = friend.Name;
                    pick.Click += (_, _) => { input.Text = text[..at] + "@" + name + " "; input.CaretIndex = input.Text.Length; input.Focus(); };
                    mentions.Children.Add(pick);
                }
            mentions.IsVisible = mentions.Children.Count > 0;
        };
        void Send()
        {
            if ((input.Text ?? "").Trim().Length == 0) return;
            if (ChatGif.FromTyped(input.Text) is { } link) _do.SendGif(group, link);
            else _do.Reply(group, input.Text!, quote);
            quote = null;
            quotingBar.IsVisible = false;
            input.Text = "";
        }
        input.KeyDown += (_, e) =>
        {
            // Enter sends, Shift+Enter starts a new line, as in Chat.
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                int caret = input.CaretIndex;
                input.Text = (input.Text ?? "").Insert(caret, "\n");
                input.CaretIndex = caret + 1;
                return;
            }
            Send();
        };
        var box = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(5, 0, 0, 0) };
        var extras = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        extras.Children.Add(ComposerButton("\U0001F4CE", "Send files to everyone (each is asked first)", async _ =>
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose files to send", AllowMultiple = true });
            var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length > 0) _do.SendFiles(group, paths);
        }));
        extras.Children.Add(ComposerButton("GIF", "Send a GIF", anchor => ChatExtras.ShowGifPicker(anchor, _social, url => _do.SendGif(group, url))));
        extras.Children.Add(ComposerButton("\U0001F4CA", "Start a poll", _ => ShowPoll(group.Id)));
        extras.Children.Add(ComposerButton("#", "Play tic-tac-toe (someone else starts)", _ => _do.Send(group, TicTacToe.New().ToString())));
        extras.Children.Add(ComposerButton("\u270F", "Draw something", anchor => FunViews.ShowPad(anchor, drawing => _do.Send(group, drawing))));
        box.Children.Add(extras);
        Grid.SetColumn(input, 1);
        box.Children.Add(input);
        var send = RoundButton(HubTheme.Glyph("", 13, HubTheme.OnAccent), "Send (Enter)", 32, HubTheme.Accent, HubTheme.Accent);
        send.Margin = new Thickness(4, 4, 5, 4);
        send.VerticalAlignment = VerticalAlignment.Bottom;
        send.PointerReleased += (_, e) => { e.Handled = true; Send(); };
        Grid.SetColumn(send, 2);
        box.Children.Add(send);
        var composer = new Border
        {
            Background = Composer, BorderBrush = ComposerEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(21),
            MinHeight = 42, Margin = new Thickness(14, 6, 14, 14), Child = box,
        };
        var bottom = new StackPanel { Children = { mentions, quotingBar, composer } };
        Grid.SetRow(bottom, 2);
        view.Children.Add(bottom);

        _right.Child = view;
        FillMessages();
        _chats.MarkRead(id);
        FillList();
        Dispatcher.UIThread.Post(() => input.Focus(), DispatcherPriority.Loaded);
    }

    static bool Together(FriendMessage? a, FriendMessage? b)
        => a != null && b != null && a.Mine == b.Mine && a.Sender == b.Sender && Math.Abs(b.Sent - a.Sent) < GroupSeconds;

    void FillMessages()
    {
        if (GroupId is not { } id || _groups.Find(id) is not { } group) return;
        bool atEnd = _scroll == null || _scroll.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height - 24;
        _messages.Children.Clear();
        var messages = _chats.With(id);
        for (int i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            var previous = i > 0 ? messages[i - 1] : null;
            var next = i + 1 < messages.Count ? messages[i + 1] : null;
            var at = DateTimeOffset.FromUnixTimeSeconds(message.Sent).LocalDateTime;
            bool newTime = previous == null || message.Sent - previous.Sent >= TimeGapSeconds;
            if (newTime)
                _messages.Children.Add(new TextBlock
                {
                    Text = (at.Date == DateTime.Today ? "Today" : at.ToString("ddd d MMM", CultureInfo.CurrentCulture)) + " " + at.ToString("t", CultureInfo.CurrentCulture),
                    FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = HubTheme.Faint,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 6),
                });
            bool joinsPrevious = !newTime && Together(previous, message);
            bool joinsNext = next != null && Together(message, next) && next.Sent - message.Sent < TimeGapSeconds;
            var bubble = Bubble(group, message, joinsPrevious, joinsNext);
            _messages.Children.Add(bubble);
            if (_seen.Add(message.Id) && _filled) Anim.Pop(bubble);
        }
        _filled = true;
        if (atEnd) Dispatcher.UIThread.Post(() => _scroll?.ScrollToEnd(), DispatcherPriority.Loaded);
    }

    Control Bubble(FriendGroup group, FriendMessage message, bool joinsPrevious, bool joinsNext)
    {
        bool gif = message.Gif != null;
        bool big = !gif && !message.Poll && ChatPage.IsBigEmoji(message.Text);
        const double round = 18, joined = 5;
        var bubble = new Border
        {
            Background = big || gif ? Brushes.Transparent : message.Mine ? MyBubble : TheirBubble,
            CornerRadius = message.Mine
                ? new CornerRadius(round, joinsPrevious ? joined : round, joinsNext ? joined : round, round)
                : new CornerRadius(joinsPrevious ? joined : round, round, round, joinsNext ? joined : round),
            Padding = big || gif ? new Thickness(0) : new Thickness(13, 8, 13, 9), MaxWidth = 380,
            Opacity = message.State == ChatState.Sending ? 0.6 : 1,
            Child = !gif && FunViews.For(message.Text, GroupMove(group, message)) is { } drawn ? drawn
                  : gif ? GifPlayer.View(message.Gif!, 220, 160, 0, _social.Animate(), maxSide: 320, fitHeight: true)
                  : message.Poll ? PollView(group, message)
                  : big ? new TextBlock { Text = message.Text.Trim(), FontSize = 40 }
                        : LinkViews.Under(new SelectableTextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Foreground = Look.Ink }, message.Text, Look.Ink),
        };
        ToolTip.SetTip(bubble, DateTimeOffset.FromUnixTimeSeconds(message.Sent).LocalDateTime.ToString("g", CultureInfo.CurrentCulture));

        // Right-click or double-click to react, as in Chat.
        string? mine = message.Reactions?.GetValueOrDefault(FriendGroup.MemberId(_do.MyKey()));
        bubble.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            _do.React(group, message, mine == ChatReaction.DoubleClick ? null : ChatReaction.DoubleClick);
        };
        var react = new MenuItem { Header = "React\u2026" };
        react.Click += (_, _) => ChatExtras.ShowReactionBar(bubble, _social, mine, emoji => _do.React(group, message, emoji));
        var copy = new MenuItem { Header = "Copy" };
        copy.Click += async (_, _) => await _social.Copy(message.Text);
        var reply = new MenuItem { Header = "Reply" };
        reply.Click += (_, _) => _replyTo(message);
        var menu = new ContextMenu { Items = { reply, react, copy } };
        if (!message.Mine && message.Sender is { } sender)
        {
            var mention = new MenuItem { Header = "Mention @" + sender };
            mention.Click += (_, _) => _mention(sender);
            menu.Items.Add(mention);
        }
        bubble.ContextMenu = menu;
        if (message.Quote is { } quoted)
        {
            var content = Detach(bubble);
            var above = new TextBlock { Text = "\u21a9 " + quoted, FontSize = 11, Opacity = 0.75, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            bubble.Child = new StackPanel { Children = { above, content } };
        }

        var stack = new StackPanel
        {
            HorizontalAlignment = message.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, joinsPrevious ? 2 : 8, 0, 0),
        };
        if (message.Mine) stack.Children.Add(bubble);
        else
        {
            // Who wrote it above their first bubble, their face beside their last one.
            if (!joinsPrevious)
                stack.Children.Add(new TextBlock { Text = message.Sender, FontSize = 11, Foreground = HubTheme.Dim, Margin = new Thickness(40, 0, 0, 3) });
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            Control face = joinsNext ? new Border { Width = 28 } : Face(message.Sender ?? "?", 28);
            face.VerticalAlignment = VerticalAlignment.Bottom;
            line.Children.Add(face);
            line.Children.Add(bubble);
            stack.Children.Add(line);
        }
        if (message.Reactions is { Count: > 0 } reactions)
            stack.Children.Add(new Border
            {
                Background = TheirBubble, CornerRadius = new CornerRadius(11), Padding = new Thickness(6, 1, 6, 2),
                Margin = new Thickness(message.Mine ? 0 : 46, 2, message.Mine ? 8 : 0, 0),
                HorizontalAlignment = message.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Child = new TextBlock { FontSize = 12, Text = string.Join(" ", reactions.Values.GroupBy(v => v).Select(g => g.Count() > 1 ? $"{g.Key} {g.Count()}" : g.Key)) },
            });
        if (message.State == ChatState.Failed)
        {
            var retry = new TextBlock
            {
                Text = "Not sent to everyone · Click to try again", FontSize = 11, Foreground = HubTheme.Red,
                Cursor = new Cursor(StandardCursorType.Hand), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 6, 0),
            };
            retry.PointerReleased += (_, _) => _do.Retry(group, message);
            stack.Children.Add(retry);
        }
        else if (message.State == ChatState.Sending)
            stack.Children.Add(new TextBlock { Text = "Sending…", FontSize = 10.5, Foreground = HubTheme.Faint, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 6, 0) });
        return stack;
    }

    /// <summary>A board can be played by anyone but whoever sent it, while it is the newest of its game.</summary>
    Action<string>? GroupMove(FriendGroup group, FriendMessage message)
        => !message.Mine && TicTacToe.Parse(message.Text) is { } game
           && _chats.With(group.Id).LastOrDefault(m => TicTacToe.Parse(m.Text)?.Game == game.Game)?.Id == message.Id
            ? next => _do.Send(group, next)
            : null;

    // ───────────── polls and members ─────────────

    Control PollView(FriendGroup group, FriendMessage message)
    {
        var panel = new StackPanel { Spacing = 5, MinWidth = 240 };
        panel.Children.Add(new TextBlock { Text = "\U0001F4CA " + message.Text.Split('\n')[0], FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Look.Ink });
        string me = FriendGroup.MemberId(_do.MyKey());
        var options = GroupEvent.Options(message.Text);
        for (int i = 0; i < options.Count; i++)
        {
            int option = i;
            int count = message.Votes?.Values.Count(v => v == option) ?? 0;
            bool chosen = message.Votes != null && message.Votes.TryGetValue(me, out int own) && own == option;
            var button = new Button
            {
                Content = new TextBlock { Text = $"{(chosen ? "\u2713 " : "")}{options[i]}  \u00b7  {count}", TextWrapping = TextWrapping.Wrap },
                HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = Look.Ink, Background = Look.InkA(chosen ? (byte)0x45 : (byte)0x1C),
                CornerRadius = new CornerRadius(10),
            };
            button.Click += (_, _) => _do.Vote(group, message, option);
            panel.Children.Add(button);
        }
        return panel;
    }

    /// <summary>A form in the conversation's place, with a button to go back.</summary>
    void ShowForm(string id, StackPanel form, Button ok, TextBlock error)
    {
        var back = HubTheme.Action("Cancel");
        back.Click += (_, _) => Show(id);
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, back } });
        form.Children.Add(error);
        GroupId = null; // a message arriving now mustn't redraw over the form
        _scroll = null;
        _right.Child = HubTheme.Scroller(form);
    }

    void ShowPoll(string id)
    {
        if (_groups.Find(id) is not { } group) return;
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22) };
        form.Children.Add(new TextBlock { Text = "New poll", FontSize = 18, FontWeight = FontWeight.SemiBold });
        var question = HubTheme.Field("Question");
        form.Children.Add(question);
        var options = Enumerable.Range(1, GroupEvent.MaxOptions).Select(i => HubTheme.Field($"Option {i}" + (i > 2 ? " (optional)" : ""))).ToList();
        foreach (var option in options) form.Children.Add(option);
        var error = Note("");
        var send = HubTheme.Action("Send poll", primary: true);
        send.Click += (_, _) =>
        {
            if (GroupEvent.MakePoll(question.Text, options.Select(o => o.Text)) is not { } poll)
            {
                error.Text = "A poll needs a question and at least two options, and mustn't be too long.";
                return;
            }
            Show(id);
            _do.SendPoll(group, poll);
        };
        ShowForm(id, form, send, error);
    }

    void ShowEdit(string id)
    {
        if (_groups.Find(id) is not { } group) return;
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22) };
        form.Children.Add(new TextBlock { Text = "Name and members", FontSize = 18, FontWeight = FontWeight.SemiBold });
        var name = HubTheme.Field("Group name");
        name.MaxLength = FriendGroup.MaxName;
        name.Text = group.Name;
        form.Children.Add(name);
        var boxes = _social.Friends().Select(f => new CheckBox { Content = f.Name, Tag = FriendGroup.MemberId(f.Key), IsChecked = group.Has(f.Key), Foreground = Look.Ink }).ToList();
        foreach (var box in boxes) form.Children.Add(box);
        form.Children.Add(Note("New members have to be friends with everyone in the group."));
        var error = Note("");
        var save = HubTheme.Action("Save", primary: true);
        save.Click += (_, _) =>
        {
            // Members who aren't our friends stay as they are; we only change those we can see.
            var shown = boxes.Select(b => (string)b.Tag!).ToHashSet();
            var members = group.Members.Where(m => !shown.Contains(m))
                .Concat(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!)).ToList();
            if (!_do.Change(group, name.Text ?? "", members))
            {
                error.Text = $"Enter a name and keep 2 to {FriendGroup.MaxMembers} people.";
                return;
            }
            Show(id);
        };
        ShowForm(id, form, save, error);
    }

    // ───────────── small pieces ─────────────

    static Control Detach(Border border)
    {
        var child = border.Child!;
        border.Child = null;
        return child;
    }

    static Border ComposerButton(string sign, string tip, Action<Control> act)
    {
        var label = new TextBlock { Text = sign, FontSize = sign == "GIF" ? 11 : 14, FontWeight = FontWeight.Bold, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var button = RoundButton(label, tip, 30, Brushes.Transparent, HubTheme.Hover);
        button.PointerReleased += (_, e) => { e.Handled = true; act(button); };
        return button;
    }

    Control Face(string name, double size)
    {
        var (text, fill) = _social.Face(name);
        return HubTheme.Face(text, fill, size);
    }

    static Border RoundButton(Control content, string tip, double size, IBrush rest, IBrush hover)
    {
        var button = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Cursor = new Cursor(StandardCursorType.Hand),
            Background = rest, Child = content,
        };
        ToolTip.SetTip(button, tip);
        button.PointerEntered += (_, _) => button.Background = hover;
        button.PointerExited += (_, _) => button.Background = rest;
        return button;
    }
}
