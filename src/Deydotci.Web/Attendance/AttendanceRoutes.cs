using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>One week of recorded time. Any day of the week names it, and no day means this week.</summary>
[Route("GET /orgs/{Org}/time")]
public sealed partial record ListTime(string Org, DateOnly? Day = null, int? Page = null)
{
    public static async Task<IResult> Handle(ListTime route, IPlatformApi api, CancellationToken cancellation) =>
        new TimePage(await api.ListTime(route.Org, route.Day, route.Page, cancellation));
}

[Route("GET /orgs/{Org}/workers/{Worker}/time/{Entry}")]
public sealed partial record ShowTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(ShowTime route, IPlatformApi api, CancellationToken cancellation) =>
        new TimeEntryPage(await api.GetTime(route.Org, route.Worker, route.Entry, cancellation));
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/time")]
public sealed partial record RecordWorkedTime(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(RecordWorkedTime route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var times = TimeForm.Read(form);
        await api.RecordTime(route.Org, route.Worker, route.Employment, new() { Entry = form.Id("entry"), Times = times }, cancellation);
        return Results.Redirect(new ListTime(route.Org, times.Day).Url);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/time/{Entry}")]
public sealed partial record CorrectWorkedTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(CorrectWorkedTime route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.CorrectTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision(), Times = TimeForm.Read(form), Reason = form.Choice<TimeCorrection>("reason") }, cancellation);
        return Results.Redirect(new ShowTime(route.Org, route.Worker, route.Entry).Url);
    }
}

/// <summary>Returns to the week and page of the list, so that someone can approve one entry after another.</summary>
[Route("POST /orgs/{Org}/workers/{Worker}/time/{Entry}/approval")]
public sealed partial record ApproveWorkedTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(ApproveWorkedTime route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.ApproveTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision() }, cancellation);
        return Results.Redirect(form.Date("day") is { } day ? new ListTime(route.Org, day, form.Number("page")).Url : new ShowTime(route.Org, route.Worker, route.Entry).Url);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/time/{Entry}/void")]
public sealed partial record VoidWorkedTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(VoidWorkedTime route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.VoidTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision(), Reason = form.Choice<TimeVoiding>("reason") }, cancellation);
        return Results.Redirect(new ShowTime(route.Org, route.Worker, route.Entry).Url);
    }
}
