using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WinNotch.Sharing;

// Group chat (own addition): there is no group on any server. Each message goes to every member as its own sealed
// friend note, so members have to be friends with each other. The group travels with every message (id, name and the
// members' short ids), which is how the others learn of it.

/// <summary>A group as this PC knows it. Members are short ids of their public keys, our own included.</summary>
public sealed class FriendGroup
{
    public const int MaxMembers = 8;
    public const int MaxName = 30;
    public const int MaxQuote = 80;
    /// <summary>Less than a direct message has: the note also carries the group.</summary>
    public const int MaxTextBytes = 1000;
    const int MemberIdLength = 12;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Members { get; set; } = new();
    /// <summary>When the name or members were last changed (Unix time); an older change doesn't undo a newer one.</summary>
    public long Changed { get; set; }

    public static string MemberId(string publicKey)
        => FriendIdentity.Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(publicKey)))[..MemberIdLength];

    public bool Has(string publicKey) => Members.Contains(MemberId(publicKey));

    /// <summary>What a reply shows of the message it answers.</summary>
    public static string MakeQuote(string who, string text)
    {
        string quote = who + ": " + text.Replace('\n', ' ').Trim();
        if (quote.Length <= MaxQuote) return quote;
        int cut = MaxQuote - 1;
        if (char.IsHighSurrogate(quote[cut - 1])) cut--; // don't cut an emoji in half
        return quote[..cut] + "\u2026";
    }

    /// <summary>Whether a text mentions someone as @name.</summary>
    public static bool Mentions(string text, string name)
        => name.Trim().Length > 0 && text.Contains("@" + name.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public static string? CleanName(string? name) => FriendProfile.CleanText(name, MaxName);

    /// <summary>The member list as a note brings it; null if it isn't a valid one.</summary>
    public static string[]? ParseMembers(string? text)
    {
        if (text == null || text.Length > MaxMembers * (MemberIdLength + 1)) return null;
        var ids = text.Split(',');
        bool valid = ids.Length is >= 2 and <= MaxMembers
                     && ids.Distinct().Count() == ids.Length
                     && ids.All(id => id.Length == MemberIdLength && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        return valid ? ids : null;
    }

    /// <summary>The text in parts that each fit one group note.</summary>
    public static List<string> Split(string text)
    {
        var parts = new List<string>();
        foreach (string part in ChatText.Split(text))
        {
            if (Encoding.UTF8.GetByteCount(part) <= MaxTextBytes) { parts.Add(part); continue; }
            var current = new StringBuilder();
            int bytes = 0;
            var elements = System.Globalization.StringInfo.GetTextElementEnumerator(part);
            while (elements.MoveNext())
            {
                string element = elements.GetTextElement();
                int size = Encoding.UTF8.GetByteCount(element);
                if (bytes + size > MaxTextBytes && current.Length > 0) { parts.Add(current.ToString()); current.Clear(); bytes = 0; }
                current.Append(element);
                bytes += size;
            }
            if (current.Length > 0) parts.Add(current.ToString());
        }
        return parts;
    }
}

/// <summary>The groups we're in, and those we left (so their messages don't bring them back). UI thread only.</summary>
public sealed class GroupStore
{
    const int MaxGroups = 50;
    readonly string? _path;
    Data _data = new();

    public event Action? Changed;

    /// <param name="path">Where the groups are kept; null keeps them in memory only (tests).</param>
    public GroupStore(string? path)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        try { _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Diag.Log("Groups unreadable, starting empty: " + ex.Message);
        }
    }

    public IReadOnlyList<FriendGroup> All => _data.Groups;

    public FriendGroup? Find(string id) => _data.Groups.FirstOrDefault(g => g.Id == id);

    /// <summary>A new group of us and these friends; null if the name or the number of members doesn't work.</summary>
    public FriendGroup? Create(string name, string myKey, IEnumerable<string> friendKeys)
    {
        var members = friendKeys.Append(myKey).Select(FriendGroup.MemberId).Distinct().ToList();
        if (FriendGroup.CleanName(name) is not { } clean || members.Count is < 2 or > FriendGroup.MaxMembers
            || _data.Groups.Count >= MaxGroups) return null;
        var group = new FriendGroup { Id = Guid.NewGuid().ToString("N"), Name = clean, Members = members };
        _data.Groups.Add(group);
        Save();
        return group;
    }

    /// <summary>
    /// The group a received message belongs to, learned if it's new. Null if the message is to be ignored: we left the
    /// group, we or the sender aren't members, or there are too many groups.
    /// </summary>
    public FriendGroup? Accept(string id, string name, IReadOnlyList<string> members, string senderKey, string myKey)
    {
        if (_data.Left.Contains(id)) return null;
        // Who is in a group we know is what we have, not what the note says.
        if (Find(id) is { } known) return known.Has(senderKey) ? known : null;
        var group = new FriendGroup { Id = id, Name = name, Members = members.ToList() };
        if (!group.Has(senderKey) || !group.Has(myKey) || _data.Groups.Count >= MaxGroups) return null;
        _data.Groups.Add(group);
        Save();
        return group;
    }

    /// <summary>
    /// A new name or member list from a member (or our own). Without us in it the group goes from this PC.
    /// False if there is nothing to apply.
    /// </summary>
    public bool Update(string id, string name, IReadOnlyList<string> members, long at, string myKey)
    {
        if (Find(id) is not { } group || at <= group.Changed || FriendGroup.CleanName(name) is not { } clean
            || members.Count is < 2 or > FriendGroup.MaxMembers) return false;
        if (!members.Contains(FriendGroup.MemberId(myKey))) _data.Groups.Remove(group);
        else (group.Name, group.Members, group.Changed) = (clean, members.ToList(), at);
        Save();
        return true;
    }

    public void Leave(string id)
    {
        if (_data.Groups.RemoveAll(g => g.Id == id) == 0) return;
        _data.Left.Add(id);
        Save();
    }

    void Save()
    {
        Changed?.Invoke();
        if (_path == null || AppSettings.ReadOnly) return;
        try { SecurityGuards.WritePrivateFile(_path, JsonSerializer.Serialize(_data)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diag.Log("Couldn't save groups: " + ex.Message);
        }
    }

    sealed class Data
    {
        public List<FriendGroup> Groups { get; set; } = new();
        public HashSet<string> Left { get; set; } = new();
    }
}

/// <summary>What can happen in a group besides messages, and what each may carry.</summary>
public static class GroupEvent
{
    public const string Poll = "poll", Vote = "vote", React = "react", Update = "update";
    public const int MaxOptions = 6;

    public static bool Valid(string? action, string? messageId, string? text)
    {
        bool id = Guid.TryParseExact(messageId, "N", out _);
        return action switch
        {
            Poll => id && text != null && ChatText.Clean(text) == text && Options(text).Count >= 2,
            Vote => id && int.TryParse(text, out int option) && option is >= 0 and < MaxOptions,
            React => id && (text == null || ChatReaction.Clean(text) != null),
            Update => true,
            _ => false,
        };
    }

    /// <summary>The options of a poll text (the lines after the question); empty if it isn't a poll.</summary>
    public static IReadOnlyList<string> Options(string text)
    {
        var lines = text.Split('\n');
        return lines.Length is >= 3 and <= MaxOptions + 1 ? lines[1..] : Array.Empty<string>();
    }

    /// <summary>A poll as it travels; null if it needs a question, 2 to 6 options, or is too long.</summary>
    public static string? MakePoll(string? question, IEnumerable<string?> options)
    {
        string first = (question ?? "").Replace('\n', ' ').Trim();
        var rest = options.Select(o => (o ?? "").Replace('\n', ' ').Trim()).Where(o => o.Length > 0).ToList();
        if (first.Length == 0 || rest.Count is < 2 or > MaxOptions) return null;
        string? text = ChatText.Clean(string.Join('\n', rest.Prepend(first)));
        return text != null && Encoding.UTF8.GetByteCount(text) <= FriendGroup.MaxTextBytes ? text : null;
    }
}
