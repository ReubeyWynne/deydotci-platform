using Deydotci.Web.Live;

namespace Deydotci.Web.Members;

/// <summary>Turns a change of the members list into small patches.</summary>
internal static class MemberListChanges
{
    /// <summary>The most grants that one part draws. A person's revoked grants stay in the list, so there can be many.</summary>
    private const int GrantsInOnePart = 30;

    /// <summary>
    /// Sends only the members who changed or left. It sends the whole list when members joined or moved, or when nobody knows
    /// what the page shows. A browser can apply the whole list twice, but it would show an inserted member twice.
    /// </summary>
    public static IEnumerable<LivePart> Between(ListMembers address, MembersView? before, MembersView now)
    {
        if (before is null || !KeepsItsFrame(before, now)) return Whole(address, now);
        var known = before.Rows.ToDictionary(member => member.Id, Fingerprint.Of);
        var left = known.Keys.Except(now.Rows.Select(member => member.Id)).Select(MemberEntry.KeyFor).ToArray();
        return
        [
            new(Patch.Remove(left), left.Length * 150),
            .. now.Rows.Where(member => known[member.Id] != Fingerprint.Of(member))
                .SelectMany(member => Parts(address, member, now.CanEndMemberships, entry => Patch.Widgets(entry))),
        ];
    }

    /// <summary>Whether everybody in the list was there before, in the same order, and nothing around them changed.</summary>
    private static bool KeepsItsFrame(MembersView before, MembersView now)
    {
        if (now.Rows.Count == 0 || before.CanEndMemberships != now.CanEndMemberships
            || (before.Paging.Page, before.Paging.PageCount) != (now.Paging.Page, now.Paging.PageCount)) return false;
        var ids = now.Rows.Select(member => member.Id).ToHashSet();
        return before.Rows.Select(member => member.Id).Where(ids.Contains).SequenceEqual(now.Rows.Select(member => member.Id));
    }

    /// <summary>The list with as many members as fit in one patch, and then the others. The first ones therefore never leave the page.</summary>
    private static IEnumerable<LivePart> Whole(ListMembers address, MembersView view)
    {
        var (size, fit) = (2000 + LivePart.SizeOf(address.Q ?? ""), 0);
        for (; fit < view.Rows.Count && view.Rows[fit].Grants.Count <= GrantsInOnePart; fit++)
        {
            var next = SizeOf(address, view.Rows[fit], view.Rows[fit].Grants);
            if (size + next > LivePatches.Room) break;
            size += next;
        }
        yield return new(Patch.Widgets(new MemberList(address, [.. view.Rows.Take(fit)], view.Paging, view.CanEndMemberships)), size);
        foreach (var member in view.Rows.Skip(fit))
            foreach (var part in Parts(address, member, view.CanEndMemberships, entry => Patch.Append(MemberList.Rows, entry)))
                yield return part;
    }

    /// <summary>One member, with the first grants in the entry itself and the others after it.</summary>
    private static IEnumerable<LivePart> Parts(ListMembers address, MemberView member, bool canEnd, Func<Widget, Patch> place)
    {
        GrantView[] first = [.. member.Grants.Take(GrantsInOnePart)];
        yield return new(place(new MemberEntry(address, new() { Id = member.Id, DisplayName = member.DisplayName, Grants = first }, canEnd)), SizeOf(address, member, first));
        foreach (var more in member.Grants.Skip(GrantsInOnePart).Chunk(GrantsInOnePart))
            yield return new(Patch.Append(MemberEntry.KeyFor(member.Id), more.Select(grant => new MemberGrant(address, member.Id, grant))), SizeOf(address, member, more));
    }

    /// <summary>The fixed numbers are the markup of an entry and of a grant without any text.</summary>
    private static int SizeOf(ListMembers address, MemberView member, IEnumerable<GrantView> grants)
    {
        var url = ConfirmMemberChange.Revoke(address, member.Id, member.Id).Url.Length;
        return 1400 + url + LivePart.SizeOf(member.DisplayName) + grants.Sum(grant => 850 + url + LivePart.SizeOf(grant.Role) + LivePart.SizeOf(grant.Scope));
    }
}
