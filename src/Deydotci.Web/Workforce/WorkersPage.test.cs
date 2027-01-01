using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Deydotci.Web.Client;
using Hyper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Deydotci.Web.Workforce;

[Verifies(typeof(WorkersPage))]
public class WorkersPageTests
{
    private static WorkersView View(string unit, params WorkerView[] workers) => new()
    {
        Rows = workers, Paging = new() { Page = 1, PageCount = 4, Total = 100 }, WritableUnits = [new() { Id = "u", Name = unit }], Employers = [],
    };

    /// <summary>Hyper allows 64 KiB for one patch on a protected stream, and the kit's list can't go out in pieces.</summary>
    [Fact]
    public async Task AFullTableFitsInOnePatch()
    {
        string[] names = [.. Enumerable.Range(0, 4).Select(i => $"{i} {new string('n', 60)}")];
        var view = View("North", [.. Enumerable.Range(0, 25).Select(_ => new WorkerView { Id = Guid.NewGuid().ToString("N"), Name = names[0], Units = names, Employers = names, Status = WorkStatus.Upcoming })]);
        var patch = new WorkersPage(new("0f"), view).Changed(null).First().Patch;
        await using var host = new ServiceCollection().AddLogging().AddHyper(_ => { }).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = host };
        http.Request.Headers["Datastar-Request"] = "true";
        var body = new MemoryStream();
        http.Response.Body = body;
        await ((IResult)patch).ExecuteAsync(http);
        await http.Response.BodyWriter.FlushAsync(TestContext.Current.CancellationToken);
        Assert.InRange(body.Length, 10_000, 64 * 1024);
    }

    [Fact]
    public void AChangeToTheChoicesOfTheFormLeavesTheTableAlone()
    {
        var worker = new WorkerView { Id = "w", Name = "Nell", Units = ["North"], Employers = [], Status = WorkStatus.Current };
        Assert.Single(new WorkersPage(new("0f"), View("West", worker)).Changed(View("North", worker)));
        var left = new WorkerView { Id = "w", Name = "Nell", Units = ["North"], Employers = [], Status = WorkStatus.Upcoming };
        Assert.Equal(2, new WorkersPage(new("0f"), View("North", left)).Changed(View("North", worker)).Count());
    }
}
