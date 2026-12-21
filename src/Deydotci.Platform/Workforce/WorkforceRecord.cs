using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Workforce;

/// <summary>
/// A placeholder workforce record that belongs to one unit. It exists so that milestone 0 can prove scoped reads,
/// totals and exports. People, employments and assignments replace it after onboarding.
/// </summary>
public record WorkforceRecord(Guid Id, Guid UnitId, string Name, DateTimeOffset RegisteredAt)
{
    public WorkerId Worker => new(Id);
    public OrganisationUnitId Unit => new(UnitId);
}

public record RegisterWorker(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, OrganisationUnitId Unit, string Name);

/// <summary>One page of the records that the actor may read, with the total across every page.</summary>
public record ListWorkers(RootOrganisationId Organisation, MembershipId Actor, int Page = 1, int PageSize = 25);

public record GetWorker(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker);

public record ExportWorkers(RootOrganisationId Organisation, MembershipId Actor);

public record WorkerRow(WorkerId Worker, string Name, OrganisationUnitId Unit, string UnitName);

public record WorkerPage(WorkerRow[] Rows, int Page, int PageSize, long Total)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

public record WorkerDetail(WorkerRow Row, string Explanation);
