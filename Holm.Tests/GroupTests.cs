using WinNotch;
using WinNotch.Sharing;

namespace WinNotch.Tests;

public class GroupTests
{
    [Fact]
    public void The_largest_group_message_arrives_and_fits_one_inbox_message()
    {
        using var me = FriendIdentity.Create("Noah", null);
        using var lena = FriendIdentity.Create("Lena", null);
        var members = Enumerable.Range(0, FriendGroup.MaxMembers).Select(i => FriendGroup.MemberId("key" + i)).ToArray();
        var note = new FriendNote(FriendNoteKind.GroupChat, new string('N', 40), 5, Text: new string('x', FriendGroup.MaxTextBytes),
                                  MessageId: Guid.NewGuid().ToString("N"), GroupId: Guid.NewGuid().ToString("N"),
                                  GroupName: new string('ä', FriendGroup.MaxName), Members: members);

        string sealedNote = FriendNotes.Seal(me, lena.AsFriend(), note);
        var opened = FriendNotes.Open(lena, sealedNote, out _);

        Assert.True(sealedNote.Length < 4096, $"{sealedNote.Length} characters");
        Assert.Equal(FriendNoteKind.GroupChat, opened!.Kind);
        Assert.Equal(note.Text, opened.Text);
        Assert.Equal(note.GroupName, opened.GroupName);
        Assert.Equal(members, opened.Members);
    }

    [Fact]
    public void Only_members_can_write_to_a_group_and_a_left_group_stays_away()
    {
        var mine = new GroupStore(null);
        var group = mine.Create("School", "me", new[] { "lena", "tim" })!;
        var theirs = new GroupStore(null);

        Assert.Null(theirs.Accept(group.Id, group.Name, group.Members, "stranger", "lena"));
        Assert.NotNull(theirs.Accept(group.Id, group.Name, group.Members, "me", "lena"));
        var forged = group.Members.Append(FriendGroup.MemberId("stranger")).ToList();
        Assert.Null(theirs.Accept(group.Id, group.Name, forged, "stranger", "lena"));

        theirs.Leave(group.Id);
        Assert.Null(theirs.Accept(group.Id, group.Name, group.Members, "me", "lena"));
    }

    [Fact]
    public void A_poll_travels_and_votes_and_reactions_are_kept()
    {
        using var me = FriendIdentity.Create("Noah", null);
        using var lena = FriendIdentity.Create("Lena", null);
        string poll = GroupEvent.MakePoll("When?", new[] { "Today", "Tomorrow", "" })!;
        string id = Guid.NewGuid().ToString("N");
        var members = new[] { FriendGroup.MemberId("a"), FriendGroup.MemberId("b") };
        var note = new FriendNote(FriendNoteKind.GroupEvent, "Noah", 5, Text: poll, MessageId: id, GroupId: id, GroupName: "G", Members: members, Action: GroupEvent.Poll);

        var opened = FriendNotes.Open(lena, FriendNotes.Seal(me, lena.AsFriend(), note), out _);
        Assert.Equal(poll, opened!.Text);
        Assert.Equal(GroupEvent.Poll, opened.Action);

        var chats = new ChatStore(null);
        chats.Add("g", new FriendMessage { Id = id, Text = poll, Poll = true }, unread: false);
        chats.Vote("g", id, "a", 1);
        chats.Vote("g", id, "b", 9);
        chats.React("g", id, "a", "\U0001F44D");
        Assert.Equal(1, Assert.Single(chats.Find("g", id)!.Votes!).Value);
        Assert.Single(chats.Find("g", id)!.Reactions!);
        Assert.Null(GroupEvent.MakePoll("When?", new[] { "Today" }));
    }

    [Fact]
    public void Members_change_only_forward_in_time_and_being_left_out_removes_the_group()
    {
        var store = new GroupStore(null);
        var group = store.Create("School", "me", new[] { "lena" })!;
        var more = group.Members.Append(FriendGroup.MemberId("tim")).ToList();

        Assert.True(store.Update(group.Id, "Class", more, 100, "me"));
        Assert.False(store.Update(group.Id, "Old", more, 50, "me"));
        Assert.Equal("Class", store.Find(group.Id)!.Name);
        Assert.True(store.Update(group.Id, "Class", more.Where(m => m != FriendGroup.MemberId("me")).ToList(), 200, "me"));
        Assert.Null(store.Find(group.Id));
    }

    [Fact]
    public void A_reply_travels_with_what_it_answers_and_mentions_are_found()
    {
        using var me = FriendIdentity.Create("Noah", null);
        using var lena = FriendIdentity.Create("Lena", null);
        var members = Enumerable.Range(0, FriendGroup.MaxMembers).Select(i => FriendGroup.MemberId("key" + i)).ToArray();
        string quote = FriendGroup.MakeQuote("Lena", new string('\u00e4', 300));
        var note = new FriendNote(FriendNoteKind.GroupChat, "Noah", 5, Text: new string('x', FriendGroup.MaxTextBytes), MessageId: Guid.NewGuid().ToString("N"),
                                  GroupId: Guid.NewGuid().ToString("N"), GroupName: "G", Members: members, Quote: quote);

        string sealedNote = FriendNotes.Seal(me, lena.AsFriend(), note);

        Assert.True(sealedNote.Length < 4096, $"{sealedNote.Length} characters");
        Assert.True(quote.Length <= FriendGroup.MaxQuote);
        Assert.Equal(quote, FriendNotes.Open(lena, sealedNote, out _)!.Quote);
        Assert.True(FriendGroup.Mentions("hey @lena!", "Lena"));
        Assert.False(FriendGroup.Mentions("hey lena", "Lena"));
    }

    [Fact]
    public void Bad_groups_are_refused()
    {
        var store = new GroupStore(null);
        Assert.Null(store.Create("  ", "me", new[] { "lena" }));
        Assert.Null(store.Create("Solo", "me", Array.Empty<string>()));
        Assert.Null(store.Create("Big", "me", Enumerable.Range(0, FriendGroup.MaxMembers).Select(i => "k" + i)));
        Assert.Null(FriendGroup.ParseMembers("short,ids"));
        Assert.All(FriendGroup.Split(new string('x', 3000)), p => Assert.True(p.Length <= FriendGroup.MaxTextBytes));
    }
}
