using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Deydotci.Web.Client;
using Deydotci.Web.Live;
using Hyper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Deydotci.Web.Members;

[Verifies(typeof(MemberListChanges)), Verifies(typeof(LivePatches))]
public class MemberListChangesTests
{
    /// <summary>What Hyper allows for one patch on a protected stream.</summary>
    private const int Limit = 64 * 1024;

    private static readonly string Org = NewId();

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static MemberView Member(int grants, string name = "Ada Lovelace", string scope = "Birch and the units beneath it") => new()
    {
        Id = NewId(), DisplayName = name,
        Grants = [.. Enumerable.Range(0, grants).Select(_ => new GrantView { Id = NewId(), Role = "Workforce reader", Scope = scope, Status = GrantStatus.Active, Revocable = true })],
    };

    private static MemberView Renamed(MemberView member) => new() { Id = member.Id, DisplayName = member.DisplayName + " II", Grants = member.Grants };

    private static MembersView View(params MemberView[] members) => new()
    {
        Rows = members, Paging = new() { Page = 1, PageCount = 1, Total = members.Length }, CanEndMemberships = true, DelegableUnits = [], Roles = [],
    };

    private static async Task<List<string>> Sent(MembersView? before, MembersView now, string? search = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHyper(_ => { });
        await using var host = services.BuildServiceProvider();
        var sent = new List<string>();
        foreach (var patch in LivePatches.Packed(MemberListChanges.Between(new(Org, Q: search), before, now)))
        {
            var http = new DefaultHttpContext { RequestServices = host };
            http.Request.Headers["Datastar-Request"] = "true";
            var body = new MemoryStream();
            http.Response.Body = body;
            await ((IResult)patch).ExecuteAsync(http);
            await http.Response.BodyWriter.FlushAsync(TestContext.Current.CancellationToken);
            sent.Add(Encoding.UTF8.GetString(body.ToArray()));
        }
        return sent;
    }

    /// <summary>The elements that a patch replaces, adds or removes, without what is inside them.</summary>
    private static string[] Targets(string patch) =>
        [.. Regex.Matches(patch, "data: (?:elements <\\w+ id=\"([^\"]+)\"|selector (\\S+))").Select(match => match.Groups[1].Value + match.Groups[2].Value)];

    [Fact]
    public async Task AChangedMemberIsTheOnlyOneInThePatch()
    {
        MemberView[] members = [.. Enumerable.Range(0, 25).Select(_ => Member(2))];
        MemberView[] after = [.. members];
        after[7] = Renamed(after[7]);
        var patch = Assert.Single(await Sent(View(members), View(after)));
        Assert.Equal(["member-" + members[7].Id], Targets(patch));
        Assert.InRange(patch.Length, 1, 4000);
    }

    [Fact]
    public async Task AMemberWhoLeftIsRemovedAndNobodyElseIsSent()
    {
        MemberView[] members = [Member(1), Member(1), Member(1)];
        var patch = Assert.Single(await Sent(View(members), View(members[0], members[2])));
        Assert.Contains("mode remove", patch);
        Assert.Contains(members[1].Id, patch);
        Assert.DoesNotContain(members[0].Id, patch);
        Assert.DoesNotContain("member-list", patch);
    }

    /// <summary>An insertion that arrives twice would show somebody twice, so these send the whole list.</summary>
    [Fact]
    public async Task SomebodyNewOrANewOrderSendsTheList()
    {
        MemberView[] members = [Member(1), Member(1)];
        foreach (var now in new[] { View(members[0], Member(0), members[1]), View(members[1], members[0]), View() })
            Assert.Equal(["member-list"], Targets(Assert.Single(await Sent(View(members), now))));
        Assert.Equal(["member-list"], Targets(Assert.Single(await Sent(null, View(members)))));
    }

    [Theory]
    [InlineData(25, 2, 12)]
    [InlineData(25, 8, 200)]
    [InlineData(3, 200, 60)]
    public async Task EveryPatchFitsAProtectedStreamAndTogetherTheyHoldEverything(int count, int grants, int length)
    {
        // Each apostrophe takes five characters in HTML.
        var text = new string('\'', length);
        var view = View([.. Enumerable.Range(0, count).Select(_ => Member(grants, text, text))]);
        foreach (var before in new[] { null, View([.. view.Rows.Select(Renamed)]) })
        {
            var sent = await Sent(before, view, search: "ä/'&");
            Assert.All(sent, patch => Assert.InRange(Encoding.UTF8.GetByteCount(patch), 1, Limit));
            var all = string.Concat(sent);
            foreach (var member in view.Rows)
            {
                Assert.Single(Regex.Matches(all, $"id=\"member-{member.Id}\""));
                Assert.All(member.Grants, grant => Assert.Single(Regex.Matches(all, $"id=\"grant-{grant.Id}\"")));
            }
        }
    }
}
