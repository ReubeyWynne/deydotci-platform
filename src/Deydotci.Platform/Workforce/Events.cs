using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Workforce;

// Each fact holds the day from which it counts, and At, when the platform learnt it. A backdated change therefore stays
// visible as one. No fact holds a name, because events can't be changed and personal data must be.

/// <summary>A person joined the register. <see cref="WorkerRecord"/> holds their name.</summary>
public record WorkerRegistered(WorkerId Worker, MembershipId By, DateTimeOffset At);

/// <summary>A continuous engagement with one employer began, or will begin.</summary>
public record EmploymentStarted(EmploymentId Employment, EmployerId Employer, DateOnly FirstDay, MembershipId By, DateTimeOffset At);

/// <summary>The worker works in the unit from the day, until their next assignment or the end of the employment.</summary>
public record WorkerAssigned(EmploymentId Employment, AssignmentId Assignment, OrganisationUnitId Unit, DateOnly FirstDay, MembershipId By, DateTimeOffset At);

/// <summary>
/// The terms apply from the day, until the last day of a fixed term, the next contract or the end of the employment,
/// whichever comes first.
/// </summary>
public record ContractAgreed(EmploymentId Employment, ContractId Contract, ContractKind Kind, decimal WeeklyHours, DateOnly FirstDay, DateOnly? LastDay, MembershipId By, DateTimeOffset At);

/// <summary>The employment ends after the day. A later fact for the same employment corrects the day.</summary>
public record EmploymentEnded(EmploymentId Employment, DateOnly LastDay, MembershipId By, DateTimeOffset At);
