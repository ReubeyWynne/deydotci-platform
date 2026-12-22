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
