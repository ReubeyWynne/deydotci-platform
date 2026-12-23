using Deydotci.Theme;
using Deydotci.Web.Attendance;
using Deydotci.Web.Members;
using Deydotci.Web.Organisation;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Ui;

/// <summary>The areas of an organisation, in the order of its navigation.</summary>
internal enum Area { Overview, Members, Workforce, Attendance, Audit }

/// <summary>A link to one area of an organisation.</summary>
internal sealed record AreaLink(Area Area, IRoute Route, SvgIcon Icon)
{
    public string Label => Area.ToString();

    /// <summary>The areas that the viewer can open.</summary>
    public static IReadOnlyList<AreaLink> Of(OrganisationContext context)
    {
        List<AreaLink> areas = [new(Area.Overview, new ShowOrganisation(context.Id), DeydotciIcons.Overview)];
        if (context.CanDelegate) areas.Add(new(Area.Members, new ListMembers(context.Id), DeydotciIcons.Members));
        areas.Add(new(Area.Workforce, new ListWorkers(context.Id), DeydotciIcons.Workforce));
        if (context.CanReadTime) areas.Add(new(Area.Attendance, new ListTime(context.Id), DeydotciIcons.Attendance));
        if (context.CanAudit) areas.Add(new(Area.Audit, new ListDisclosures(context.Id), DeydotciIcons.Audit));
        return areas;
    }
}
