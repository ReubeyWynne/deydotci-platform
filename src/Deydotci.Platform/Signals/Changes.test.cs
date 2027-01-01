using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Workforce;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Deydotci.Platform.Signals;

[Verifies(typeof(ChangeAreas)), Verifies(typeof(ChangeMessage)), Verifies(typeof(PendingChanges))]
public class ChangeTests
{
    private const string Acme = "0123456789abcdef0123456789abcdef", Birch = "fedcba9876543210fedcba9876543210";

    [Fact]
    public void ACommitNamesEachAreaOnceAndAnUnlistedTypeNamesThemAll()
    {
        Assert.Equal([new(Acme, ChangeArea.Access)], ChangeAreas.Of(Acme, [typeof(AccessGranted), typeof(AccessGranted), typeof(MemberAccess)]));
        Assert.Empty(ChangeAreas.Of(Acme, [typeof(MembershipDecision)]));
        Assert.Equal(Enum.GetValues<ChangeArea>(), ChangeAreas.Of(Acme, [typeof(string)]).Select(change => change.Area).Order());
    }

    [Fact]
    public void ANotificationCarriesEveryChangeWithinTheLimitOfPostgres()
    {
        var changes = Enumerable.Range(0, 250).SelectMany(_ => ChangeAreas.Of(Guid.NewGuid().ToString("N"), [typeof(string)])).ToArray();
        var notifications = ChangeMessage.Notifications(changes).ToArray();
        Assert.All(notifications, text => Assert.InRange(text.Length, 1, 7999));
        Assert.Equal(changes.ToHashSet(), notifications.SelectMany(ChangeMessage.Read).ToHashSet());
    }

    [Fact]
    public void AListedTypeNamesItsStreamAndAnythingElseNamesTheWholeArea()
    {
        Assert.Equal([new(Acme, ChangeArea.Workforce, "a1")], ChangeAreas.Of(Acme, new Touched[] { new(typeof(WorkerRegistered), "a1") }));
        // A document, an unlisted type and a resource that the text can't carry have no resource to name.
        Assert.Equal([new(Acme, ChangeArea.Workforce)], ChangeAreas.Of(Acme, new Touched[] { new(typeof(WorkerRecord)) }));
        Assert.Equal([new(Acme, ChangeArea.Workforce)], ChangeAreas.Of(Acme, new Touched[] { new(typeof(WorkerRegistered), "a;b") }));
        Assert.All(ChangeAreas.Of(Acme, new Touched[] { new(typeof(string), "a1") }), change => Assert.Null(change.Resource));
    }

    [Fact]
    public void AResourceTravelsNextToItsAreaAndAnOlderReaderFindsTheWholeArea()
    {
        Change[] changes = [new(Acme, ChangeArea.Workforce, "b2"), new(Acme, ChangeArea.Workforce, "a1"), new(Acme, ChangeArea.Access)];
        var entry = Assert.Single(ChangeMessage.Entries(changes));
        Assert.Equal($"{Acme} Access,Workforce,Workforce:a1|b2", entry);
        Assert.Equal(changes.ToHashSet(), ChangeMessage.Read(entry).ToHashSet());
        // A copy from before resources reads the same text. Its check that every word names an area fails, so it reads every area.
        Assert.Equal(Enum.GetValues<ChangeArea>(), ChangeMessage.Read($"{Acme} Payroll,Workforce:a1").Select(change => change.Area));
    }

    [Fact]
    public void ATextFromBeforeResourcesNamesWholeAreas() =>
        Assert.Equal([new(Acme, ChangeArea.Access), new(Acme, ChangeArea.Workforce)], ChangeMessage.Read($"{Acme} Access,Workforce"));

    [Fact]
    public void ANotificationCarriesManyResourcesWithinTheLimitOfPostgres()
    {
        var changes = Enumerable.Range(0, 120).SelectMany(_ => Enum.GetValues<ChangeArea>().SelectMany(area => Enumerable.Range(0, ChangeMessage.ResourcesPerArea)
            .Select(_ => new Change(Guid.NewGuid().ToString("N"), area, Guid.NewGuid().ToString("N"))))).ToArray();
        var notifications = ChangeMessage.Notifications(changes).ToArray();
        Assert.True(notifications.Length > 1);
        Assert.All(notifications, text => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(text), 1, 7999));
        Assert.Equal(changes.ToHashSet(), notifications.SelectMany(ChangeMessage.Read).ToHashSet());
    }

    [Fact]
    public async Task ResourcesWaitAsTheWholeAreaWhenThereAreTooManyOrOneNamesNone()
    {
        var pending = new PendingChanges();
        pending.Add(new(false, [new(Acme, ChangeArea.Workforce, "a1"), new(Acme, ChangeArea.Workforce, "a1"), new(Acme, ChangeArea.Access, "m1")]));
        Assert.Equal([new(Acme, ChangeArea.Access, "m1"), new(Acme, ChangeArea.Workforce, "a1")], (await pending.TakeAsync(TestContext.Current.CancellationToken)).Changes.Order(By));

        pending.Add(new(false, [.. Enumerable.Range(0, ChangeMessage.ResourcesPerArea + 1).Select(i => new Change(Acme, ChangeArea.Workforce, $"w{i}"))]));
        Assert.Equal([new(Acme, ChangeArea.Workforce)], (await pending.TakeAsync(TestContext.Current.CancellationToken)).Changes);

        pending.Add(new(false, [new(Acme, ChangeArea.Workforce, "a1"), new(Acme, ChangeArea.Workforce), new(Acme, ChangeArea.Workforce, "b2")]));
        Assert.Equal([new(Acme, ChangeArea.Workforce)], (await pending.TakeAsync(TestContext.Current.CancellationToken)).Changes);
    }

    private static readonly System.Collections.Generic.IComparer<Change> By = System.Collections.Generic.Comparer<Change>.Create((a, b) => a.Area.CompareTo(b.Area));

    [Fact]
    public void AnAreaFromANewerCopyCountsForEveryArea() =>
        Assert.Equal(Enum.GetValues<ChangeArea>(), ChangeMessage.Read($"{Acme} Payroll").Select(change => change.Area));

    [Fact]
    public async Task ManyChangesWaitAsOne()
    {
        var pending = new PendingChanges();
        for (var i = 0; i < 1000; i++) pending.Add(new(false, [new(Acme, ChangeArea.Access), new(Birch, ChangeArea.Workforce)]));
        var taken = await pending.TakeAsync(TestContext.Current.CancellationToken);
        Assert.Equal((false, 2), (taken.Everything, taken.Changes.Count));

        using var soon = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.TakeAsync(soon.Token));
        pending.Add(new(true, []));
        Assert.True((await pending.TakeAsync(TestContext.Current.CancellationToken)).Everything);
    }
}

public class StoredTypeTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    [Fact, Verifies(typeof(ChangeAreas), nameof(ChangeAreas.Names))]
    public void EveryStoredEventAndDocumentHasAnArea()
    {
        var options = app.Services.GetRequiredService<IDocumentStore>().Options;
        var documents = options.AllKnownDocumentTypes().Select(type => type.DocumentType).Where(type => type.Assembly == typeof(Program).Assembly).ToArray();
        // Every event builds one of the snapshots, through a Create or an Apply method.
        var events = documents.SelectMany(type => type.GetMethods()).Where(method => method.Name is "Create" or "Apply" && method.GetParameters().Length == 1)
            .Select(method => method.GetParameters()[0].ParameterType).Where(type => type.IsClass).ToArray();
        Type[] stored = [.. documents, .. events];
        Assert.Contains(typeof(WorkerRecord), stored);
        Assert.Contains(typeof(EmploymentEnded), stored);
        Assert.All(stored, type => Assert.True(ChangeAreas.Names(type), $"Name the area of {type.Name} in ChangeAreas."));
    }
}
