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
    public static async Task<IResult> Handle(CorrectWorkedTime route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.CorrectTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision(), Times = TimeForm.Read(form), Reason = form.Choice<TimeCorrection>("reason") }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowTime(route.Org, route.Worker, route.Entry).Url);
        var page = new TimeEntryPage(await api.GetTime(route.Org, route.Worker, route.Entry, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(TimeEntryPage.CorrectDrawer),
            Patch.Widgets(page.DetailBody(), page.CorrectForm(), page.VoidForm()),
            Shell.ToastPatch("Saved correction."),
        ]);
    }
}

/// <summary>One-click approval: Datastar patches KPIs and row in place without losing scroll position.</summary>
[Route("POST /orgs/{Org}/workers/{Worker}/time/{Entry}/approval")]
public sealed partial record ApproveWorkedTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(ApproveWorkedTime route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.ApproveTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision() }, cancellation);
        var day = form.Date("day");
        if (!http.IsDatastar())
            return Results.Redirect(day is { } d ? new ListTime(route.Org, d, form.Number("page")).Url : new ShowTime(route.Org, route.Worker, route.Entry).Url);
        if (day is { } weekDay)
        {
            var page = new TimePage(await api.ListTime(route.Org, weekDay, form.Number("page"), cancellation));
            return Patch.Combine([
                Patch.Widgets(page.Summary(), page.Entries()),
                Shell.ToastPatch("Approved time entry."),
            ]);
        }
        var detail = new TimeEntryPage(await api.GetTime(route.Org, route.Worker, route.Entry, cancellation));
        return Patch.Combine([
            Patch.Widgets(detail.DetailBody(), detail.CorrectForm(), detail.VoidForm()),
            Shell.ToastPatch("Approved time entry."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/time/{Entry}/void")]
public sealed partial record VoidWorkedTime(string Org, string Worker, string Entry)
{
    public static async Task<IResult> Handle(VoidWorkedTime route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.VoidTime(route.Org, route.Worker, route.Entry, new() { Revision = form.Revision(), Reason = form.Choice<TimeVoiding>("reason") }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowTime(route.Org, route.Worker, route.Entry).Url);
        var detail = new TimeEntryPage(await api.GetTime(route.Org, route.Worker, route.Entry, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(TimeEntryPage.VoidDialog),
            Patch.Widgets(detail.DetailBody(), detail.CorrectForm(), detail.VoidForm()),
            Shell.ToastPatch("Voided time entry."),
        ]);
    }
}
