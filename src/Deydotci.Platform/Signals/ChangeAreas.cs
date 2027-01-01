using System.Collections.Frozen;
using Deydotci.Platform.Access;
using Deydotci.Platform.Attendance;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Workforce;

namespace Deydotci.Platform.Signals;

/// <summary>A part of an organisation that pages show. The pages know the areas by name, so a new name is a change to them too.</summary>
public enum ChangeArea
{
    /// <summary>The members, their grants, and what each member may do.</summary>
    Access,
    /// <summary>The chart, the employers and the sign-in policy.</summary>
    Organisation,
    /// <summary>The workers, their employments, and which confidential details are recorded.</summary>
    Workforce,
    /// <summary>The attempts to reveal a confidential detail.</summary>
    Audit,
    /// <summary>The time that workers worked, and its approvals.</summary>
    Attendance,
}

/// <summary>
/// Something changed in one area of one organisation. <paramref name="Resource"/> is the opaque ID of the event stream that
/// changed, or null when any part of the area may have changed. It holds no data, so it can't show anybody what they may not see.
/// </summary>
public readonly record struct Change(string Tenant, ChangeArea Area, string? Resource = null);

/// <summary>A stored type that a commit wrote, with the ID of its event stream. A document, a deletion and a stream with no ID have none.</summary>
public readonly record struct Touched(Type Type, string? Resource = null);

/// <summary>Names the area of every event and document that a tenant stores.</summary>
public static class ChangeAreas
{
    private static readonly ChangeArea[] Every = Enum.GetValues<ChangeArea>();

    private static readonly FrozenDictionary<Type, ChangeArea[]> Known = new Dictionary<Type, ChangeArea[]>
    {
        [typeof(MembershipStarted)] = [ChangeArea.Access],
        [typeof(MembershipLinked)] = [ChangeArea.Access],
        [typeof(MembershipRevoked)] = [ChangeArea.Access],
        [typeof(AccessGranted)] = [ChangeArea.Access],
        [typeof(AccessRevoked)] = [ChangeArea.Access],
        [typeof(OrganisationProvisioned)] = [ChangeArea.Organisation],
        [typeof(UnitAdded)] = [ChangeArea.Organisation],
        [typeof(EmployerAdded)] = [ChangeArea.Organisation],
        [typeof(SignInPolicyChanged)] = [ChangeArea.Organisation],
        [typeof(WorkerRegistered)] = [ChangeArea.Workforce],
        [typeof(EmploymentStarted)] = [ChangeArea.Workforce],
        [typeof(WorkerAssigned)] = [ChangeArea.Workforce],
        [typeof(ContractAgreed)] = [ChangeArea.Workforce],
        [typeof(EmploymentEnded)] = [ChangeArea.Workforce],
        [typeof(WorkerRecord)] = [ChangeArea.Workforce],
        [typeof(Employee)] = [ChangeArea.Workforce],
        [typeof(ConfidentialDetails)] = [ChangeArea.Workforce],
        [typeof(DisclosureRecord)] = [ChangeArea.Audit],
        [typeof(TimeRecorded)] = [ChangeArea.Attendance],
        [typeof(TimeCorrected)] = [ChangeArea.Attendance],
        [typeof(TimeApproved)] = [ChangeArea.Attendance],
        [typeof(TimeVoided)] = [ChangeArea.Attendance],
        // The events that build a snapshot already name its area.
        [typeof(OrganisationChart)] = [],
        [typeof(MemberAccess)] = [],
        [typeof(EmploymentHistory)] = [],
        [typeof(TimeEntry)] = [],
        // It holds nothing to show, and only commits with an event of an entry.
        [typeof(WorkerTime)] = [],
        // No page shows it. The membership's own events commit with it.
        [typeof(MembershipDecision)] = [],
    }.ToFrozenDictionary();

    public static bool Names(Type type) => Known.ContainsKey(type);

    /// <summary>A type that nobody has listed counts for every area. That costs some reads, and leaves no page out of date.</summary>
    public static ChangeArea[] Of(Type type) => Known.TryGetValue(type, out var areas) ? areas : Every;

    public static IEnumerable<Change> Of(string tenant, IEnumerable<Type> types) => Of(tenant, types.Select(type => new Touched(type)));

    /// <summary>
    /// A listed type with a resource names that resource. An unlisted type names the whole of every area, because nobody has
    /// said which of its streams a page depends on. A resource that the text form can't carry also names the whole area.
    /// </summary>
    public static IEnumerable<Change> Of(string tenant, IEnumerable<Touched> touched) => touched.Distinct()
        .SelectMany(item => Of(item.Type).Select(area => new Change(tenant, area, Known.ContainsKey(item.Type) && ChangeMessage.CanCarry(item.Resource) ? item.Resource : null)))
        .Distinct();
}
