using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinNotch;
using WinNotch.Sharing;

namespace Holm.App;

/// <summary>Group chat: messages go to each member who is our friend, one sealed note each.</summary>
public sealed partial class NotchWindow
{
    GroupStore _groups = null!;
    ChatStore _groupChats = null!;

    void InitGroups()
    {
        _groups = new GroupStore(Path.Combine(Diag.Folder, "groups.json"));
        _groupChats = new ChatStore(Path.Combine(Diag.Folder, "groupchats.json"));
        _groupChats.Changed += _ => Avalonia.Threading.Dispatcher.UIThread.Post(() => _settingsWindow?.RefreshBadges());
        _friends.GroupChatReceived += OnGroupChatReceived;
    }

    /// <summary>The group the next chat page should open with.</summary>
    string? _hubGroup;

    MessengerPage NewMessengerPage()
    {
        var page = new MessengerPage(Social(), _groups, _groupChats, NewGroupsPage, _hubFriend, _hubGroup);
        (_hubFriend, _hubGroup) = (null, null);
        return page;
    }

    GroupsPage NewGroupsPage(string? with)
    {
        return new GroupsPage(_groups, _groupChats, Social(), new GroupActions
        {
            MyKey = () => _friends.EnsureMe().PublicKey,
            Send = (group, text) => SendGroupChat(group, text),
            Reply = SendGroupChat,
            SendGif = SendGroupGif,
            SendPoll = SendGroupPoll,
            Retry = RetryGroupChat,
            React = ReactInGroup,
            Vote = VoteInGroup,
            Change = ChangeGroup,
            SendFiles = SendGroupFiles,
        }, with);
    }

    void OpenGroup(string id)
    {
        _hubGroup = id;
        ShowHub("chat");
    }

    void OnGroupChatReceived(Friend sender, FriendNote note)
    {
        string me = _friends.EnsureMe().PublicKey;
        if (_groups.Accept(note.GroupId!, note.GroupName!, note.Members!, sender.Key, me) is not { } group) return;
        string member = FriendGroup.MemberId(sender.Key);
        switch (note.Action)
        {
            case GroupEvent.React:
                _groupChats.React(group.Id, note.MessageId!, member, note.Text);
                return;
            case GroupEvent.Vote:
                _groupChats.Vote(group.Id, note.MessageId!, member, int.Parse(note.Text!, System.Globalization.CultureInfo.InvariantCulture));
                return;
            case GroupEvent.Update:
                if (_groups.Update(group.Id, note.GroupName!, note.Members!, note.Sent, me) && _groups.Find(group.Id) == null)
                    _groupChats.Forget(group.Id);
                return;
        }
        bool reading = _settingsWindow is { IsActive: true, ShownView: MessengerPage page } && page.GroupId == group.Id;
        var message = new FriendMessage
        {
            Id = note.MessageId!, Mine = false, Text = note.Text!, Sent = note.Sent, State = ChatState.Received, Sender = sender.Name,
            Gif = note.Gif, Quote = note.Quote, Poll = note.Action == GroupEvent.Poll,
        };
        if (!_groupChats.Add(group.Id, message, unread: !reading)) return; // a note seen before
        if (reading || !_settings.ChatPopups) return;
        // The same as for a direct message (see Received in NotchWindow.Hub.cs).
        if (_busy || _taskVisible || _sharing || _hiddenForFullscreen)
        {
            ShowPeek(null, $"{sender.Name} in {group.Name}", "", null, seconds: 4);
            return;
        }
        string preview = message.Gif != null ? "Sent a GIF" : message.Poll ? "Poll: " + message.Text.Split('\n')[0] : FunText.Preview(message.Text).Replace('\n', ' ');
        if (preview.Length > 80) preview = preview[..80] + "…";
        string quick = ChatReaction.Quick(_settings.QuickReactions)[1];
        ShowTask(FaceText(sender.Name), FaceBrush(sender.Name), (FriendGroup.Mentions(message.Text, _friends.MyName) ? "@ " : "") + $"{sender.Name} · {group.Name}", preview, null,
                 ("Reply", () => { HideTask(); OpenGroup(group.Id); }),
                 // Groups have no reactions: the emoji goes as a message.
                 (quick, () => { HideTask(); SendGroupChat(group, quick); }), textIcon: true);
        _taskHide.Interval = TimeSpan.FromSeconds(10);
        _taskHide.Start();
    }

    void SendGroupChat(FriendGroup group, string text, string? quote = null)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (string part in FriendGroup.Split(text))
        {
            var message = new FriendMessage { Id = Guid.NewGuid().ToString("N"), Mine = true, Text = part, Sent = now, State = ChatState.Sending, Quote = quote };
            quote = null; // only the first part answers
            _groupChats.Add(group.Id, message, unread: false);
            _ = DeliverGroupAsync(group, message);
        }
    }

    void RetryGroupChat(FriendGroup group, FriendMessage message)
    {
        _groupChats.SetState(group.Id, message.Id, ChatState.Sending);
        _ = DeliverGroupAsync(group, message);
    }

    void SendGroupGif(FriendGroup group, string url)
    {
        if (ChatGif.Clean(url) is not { } clean) return;
        AddAndDeliver(group, new FriendMessage { Text = clean, Gif = clean });
        RememberGif(clean);
    }

    void SendGroupPoll(FriendGroup group, string poll) => AddAndDeliver(group, new FriendMessage { Text = poll, Poll = true });

    void AddAndDeliver(FriendGroup group, FriendMessage message)
    {
        (message.Id, message.Mine, message.State, message.Sent) =
            (Guid.NewGuid().ToString("N"), true, ChatState.Sending, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _groupChats.Add(group.Id, message, unread: false);
        _ = DeliverGroupAsync(group, message);
    }

    void ReactInGroup(FriendGroup group, FriendMessage message, string? emoji)
    {
        _groupChats.React(group.Id, message.Id, FriendGroup.MemberId(_friends.EnsureMe().PublicKey), emoji);
        _ = SendEventAsync(group, group.Members, GroupEvent.React, message.Id, emoji);
    }

    void VoteInGroup(FriendGroup group, FriendMessage message, int option)
    {
        _groupChats.Vote(group.Id, message.Id, FriendGroup.MemberId(_friends.EnsureMe().PublicKey), option);
        _ = SendEventAsync(group, group.Members, GroupEvent.Vote, message.Id, option.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>New name or members: those who were in it and those who are now both hear of it.</summary>
    bool ChangeGroup(FriendGroup group, string name, IReadOnlyList<string> members)
    {
        var everyone = group.Members.Union(members).ToList();
        long at = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), group.Changed + 1);
        if (!_groups.Update(group.Id, name, members, at, _friends.EnsureMe().PublicKey)) return false;
        _ = SendEventAsync(group, everyone, GroupEvent.Update, null, null, at);
        return true;
    }

    async Task SendEventAsync(FriendGroup group, IReadOnlyList<string> to, string action, string? messageId, string? text, long? at = null)
    {
        long sent = at ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var friend in _friends.Friends.Where(f => to.Contains(FriendGroup.MemberId(f.Key))).ToList())
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await _friends.SendGroupEventAsync(friend, group, action, messageId, text, sent, cts.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                Diag.Log("Group change not sent: " + ex.Message);
                ShowPeek(null, $"{friend.Name} didn't get the change", "", null, seconds: 4);
            }
        }
    }

    /// <summary>Files go by Beam to one member after the other; each of them is asked first.</summary>
    async void SendGroupFiles(FriendGroup group, string[] paths)
    {
        if (!_settings.Beam) { ShowPeek("", "Turn on Beam to send files", "", null); return; }
        if (_busy || _draggingOut) { ShowPeek("", "Wait until the current task finishes", "", null); return; }
        foreach (var friend in _friends.Friends.Where(f => group.Has(f.Key)).ToList())
        {
            if (_busy) break;
            await SendToFriendAsync(friend, paths.ToList());
        }
    }

    /// <summary>Sent only if it reached every member we can write to; a repeat is dropped by those who have it.</summary>
    async Task DeliverGroupAsync(FriendGroup group, FriendMessage message)
    {
        var members = _friends.Friends.Where(f => group.Has(f.Key)).ToList();
        bool all = members.Count > 0;
        foreach (var friend in members)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                if (message.Poll) await _friends.SendGroupEventAsync(friend, group, GroupEvent.Poll, message.Id, message.Text, message.Sent, cts.Token);
                else await _friends.SendGroupChatAsync(friend, group, message.Id, message.Text, message.Sent, cts.Token, message.Gif, message.Quote);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                Diag.Log("Group message not sent: " + ex.Message);
                all = false;
            }
        }
        _groupChats.SetState(group.Id, message.Id, all ? ChatState.Sent : ChatState.Failed);
    }
}
