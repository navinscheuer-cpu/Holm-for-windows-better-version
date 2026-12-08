using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WinNotch;
using WinNotch.Sharing;

namespace Holm.App;

/// <summary>
/// One chat page for everything: friends and groups in one list, newest first. The right side is the conversation of
/// <see cref="ChatPage"/> or <see cref="GroupsPage"/>, whichever the chosen row is, with their own lists hidden.
/// </summary>
internal sealed class MessengerPage : HubView
{
    readonly SocialContext _social;
    readonly GroupStore _groups;
    readonly ChatStore _groupChats;
    readonly Func<string?, GroupsPage> _newGroups;
    readonly StackPanel _list = new();
    readonly TextBox _search = HubTheme.Field("Search");
    readonly Border _right = new();
    HubView? _inner;
    bool _gone;

    public MessengerPage(SocialContext social, GroupStore groups, ChatStore groupChats, Func<string?, GroupsPage> newGroups,
                         Friend? friend, string? group)
    {
        (_social, _groups, _groupChats, _newGroups) = (social, groups, groupChats, newGroups);

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(12, 12, 12, 8) };
        _search.Background = Look.InkA(0x14);
        _search.BorderBrush = Brushes.Transparent;
        _search.TextChanged += (_, _) => FillList();
        top.Children.Add(_search);
        var newGroup = Round(HubTheme.Glyph("", 14), "New group");
        newGroup.PointerReleased += (_, e) => { e.Handled = true; NewGroup(); };
        Grid.SetColumn(newGroup, 1);
        top.Children.Add(newGroup);
        var addFriend = Round(new TextBlock { Text = "+", FontSize = 20, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Add a friend");
        addFriend.PointerReleased += (_, e) => { e.Handled = true; _social.Open?.Invoke("add", null); };
        Grid.SetColumn(addFriend, 2);
        top.Children.Add(addFriend);

        var left = new Grid { Background = Look.InkA(0x0E), RowDefinitions = new RowDefinitions("Auto,*") };
        left.Children.Add(top);
        _list.Margin = new Thickness(8, 0, 2, 8);
        var scroll = HubTheme.Scroller(_list);
        Grid.SetRow(scroll, 1);
        left.Children.Add(scroll);

        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("272,1,*") };
        layout.Children.Add(left);
        var divider = new Border { Background = HubTheme.Line };
        Grid.SetColumn(divider, 1);
        layout.Children.Add(divider);
        Grid.SetColumn(_right, 2);
        layout.Children.Add(_right);
        var whole = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = layout };

        var friends = _social.Friends();
        if (friends.Count == 0 && _groups.All.Count == 0)
        {
            Child = AddFriendPage.EmptyWithAdd(_social, "", "No friends yet", "Send a friend your invite code, or type in theirs. Then chat here.");
            return;
        }
        Child = whole;
        _social.Chats.Changed += OnChanged;
        _groupChats.Changed += OnChanged;
        _groups.Changed += OnListChanged;
        _social.Changed += OnListChanged;

        // What was asked for, else something unread, else the newest.
        var first = Entries().OrderByDescending(e => e.Unread > 0).ThenByDescending(e => e.Sent).FirstOrDefault();
        if (group != null && _groups.Find(group) != null) OpenGroup(group);
        else if (friend != null && friends.FirstOrDefault(f => f.Key == friend.Key) is { } asked) OpenFriend(asked);
        else if (first?.Friend is { } newest) OpenFriend(newest);
        else if (first?.Group is { } newestGroup) OpenGroup(newestGroup.Id);
    }

    /// <summary>The friend whose conversation is shown.</summary>
    public Friend? Friend => (_inner as ChatPage)?.Friend;

    /// <summary>The group whose conversation is shown.</summary>
    public string? GroupId => (_inner as GroupsPage)?.GroupId;

    public void Seen()
    {
        (_inner as ChatPage)?.Seen();
        (_inner as GroupsPage)?.Seen();
    }

    public override void Detach()
    {
        _gone = true;
        _inner?.Detach();
        _social.Chats.Changed -= OnChanged;
        _groupChats.Changed -= OnChanged;
        _groups.Changed -= OnListChanged;
        _social.Changed -= OnListChanged;
    }

    void OnChanged(string key) => OnListChanged();

    void OnListChanged() => Dispatcher.UIThread.Post(() => { if (!_gone) FillList(); }, DispatcherPriority.Background);

    void Swap(HubView view)
    {
        _inner?.Detach();
        _inner = view;
        _right.Child = view;
        Anim.In(view, 0, 20, 360);
    }

    void OpenFriend(Friend friend)
    {
        if (_inner is ChatPage chat) chat.Select(friend);
        else
        {
            var page = new ChatPage(_social, friend);
            page.HideList();
            Swap(page);
        }
        FillList();
    }

    void OpenGroup(string id)
    {
        if (_inner is GroupsPage groups) groups.Show(id);
        else
        {
            var page = _newGroups(id);
            page.HideList();
            Swap(page);
        }
        FillList();
    }

    void NewGroup()
    {
        if (_inner is not GroupsPage groups)
        {
            groups = _newGroups(null);
            groups.HideList();
            Swap(groups);
        }
        groups.ShowCreate();
        FillList();
    }

    // ───────────── the list ─────────────

    sealed record Entry(Friend? Friend, FriendGroup? Group, string Name, string Line, long Sent, int Unread);

    IEnumerable<Entry> Entries()
    {
        foreach (var friend in _social.Friends())
        {
            var last = _social.Chats.Last(friend.Key);
            string line = last == null ? friend.Status ?? (_social.IsOnline(friend) ? "Active now" : "Say hi 👋")
                        : (last.Mine ? "You: " : "") + (last.Gif != null ? "GIF" : FunText.Preview(last.Text).Replace('\n', ' '));
            yield return new Entry(friend, null, friend.Name, line, last?.Sent ?? 0, _social.Chats.Unread(friend.Key));
        }
        foreach (var group in _groups.All)
        {
            var last = _groupChats.Last(group.Id);
            string line = last == null ? "Group · say hi 👋"
                        : (last.Mine ? "You" : last.Sender) + ": " + (last.Gif != null ? "GIF" : FunText.Preview(last.Text).Replace('\n', ' '));
            yield return new Entry(null, group, group.Name, line, last?.Sent ?? 0, _groupChats.Unread(group.Id));
        }
    }

    void FillList()
    {
        string filter = (_search.Text ?? "").Trim();
        _list.Children.Clear();
        foreach (var entry in Entries().Where(e => filter.Length == 0 || e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                                       .OrderByDescending(e => e.Sent).ThenBy(e => e.Name))
            _list.Children.Add(Row(entry));
        if (_list.Children.Count == 0 && filter.Length > 0)
            _list.Children.Add(new TextBlock { Text = $"Nothing called “{filter}”", Foreground = HubTheme.Dim, FontSize = 12, Margin = new Thickness(10, 12, 10, 0), TextWrapping = TextWrapping.Wrap });
    }

    Control Row(Entry entry)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var (letters, fill) = _social.Face(entry.Name);
        var face = new Grid { Width = 44, Height = 44, Children = { HubTheme.Face(letters, fill, 44) } };
        if (entry.Friend is { } friend && _social.IsOnline(friend))
            face.Children.Add(new Border
            {
                Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = HubTheme.Green, BorderBrush = HubTheme.Panel,
                BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            });
        if (entry.Group != null)
        {
            // A small people sign tells a group from a friend.
            var sign = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = HubTheme.Panel, Child = HubTheme.Glyph("", 9),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            };
            face.Children.Add(sign);
        }
        row.Children.Add(face);

        bool unread = entry.Unread > 0;
        var words = new StackPanel { Margin = new Thickness(11, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = entry.Name, FontSize = 13.5, FontWeight = unread ? FontWeight.Bold : FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock
        {
            Text = entry.Line, FontSize = 12, Foreground = unread ? Look.Ink : HubTheme.Dim, FontWeight = unread ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0),
        });
        Grid.SetColumn(words, 1);
        row.Children.Add(words);

        if (unread)
        {
            var badge = new Border
            {
                Background = HubTheme.Accent, CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = entry.Unread > 99 ? "99+" : entry.Unread.ToString(CultureInfo.CurrentCulture), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = HubTheme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }

        bool selected = entry.Friend != null ? entry.Friend.Key == Friend?.Key : entry.Group!.Id == GroupId;
        var item = new Border
        {
            Padding = new Thickness(8, 7, 8, 7), CornerRadius = new CornerRadius(10), Cursor = new Cursor(StandardCursorType.Hand), Child = row,
            Background = selected ? HubTheme.Selected : Brushes.Transparent, Margin = new Thickness(0, 0, 0, 1),
        };
        item.PointerEntered += (_, _) => { if (!selected) item.Background = HubTheme.Hover; };
        item.PointerExited += (_, _) => { if (!selected) item.Background = Brushes.Transparent; };
        item.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (entry.Friend is { } to) OpenFriend(to);
            else OpenGroup(entry.Group!.Id);
        };
        Anim.Springy(item, 1.02, 0.96);
        return item;
    }

    static Border Round(Control content, string tip)
    {
        var button = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Cursor = new Cursor(StandardCursorType.Hand),
            Background = HubTheme.Card, Child = content, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, tip);
        button.PointerEntered += (_, _) => button.Background = HubTheme.Selected;
        button.PointerExited += (_, _) => button.Background = HubTheme.Card;
        return button;
    }
}
