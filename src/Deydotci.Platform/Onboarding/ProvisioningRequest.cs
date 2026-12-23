using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;

namespace Deydotci.Platform.Onboarding;

public enum ProvisioningStatus
{
    Accepted,
    /// <summary>A step ran out of retries on a transient failure. A resume continues with the same IDs.</summary>
    Stalled,
    Completed,
    Failed,
    /// <summary>A dedicated organisation that staff haven't approved yet. Nothing has been created for it.</summary>
    AwaitingApproval,
}

/// <summary>Whether staff approved a dedicated database, who decided and when. The request keeps it as the record.</summary>
public record StorageDecision(bool Approved, string By, DateTimeOffset At);

/// <summary>
/// One accepted submission of the provisioning form, kept after the work ends. The page issues a random request ID
/// when it renders the form. Acceptance stores the ID with the founder, the inputs and every ID that provisioning will
/// use, in the same transaction that starts the <see cref="ProvisioningSaga"/>. A late repeat of the same form finds
/// this record and gets the same root.
/// </summary>
public record ProvisioningRequest(
    Guid Id, string Name, string FounderName, StorageChoice Storage,
    Guid Organisation, Guid RootUnit, Guid Founder, Guid FounderMembership, Guid FounderGrant,
    ProvisioningStatus Status = ProvisioningStatus.Accepted, string? Failure = null,
    StorageDecision? Decision = null, string? Provider = null)
{
    /// <summary>What the founder reads when staff decline.</summary>
    public const string DeclinedReason = "Our staff declined the request for a dedicated database. You can provision the organisation with a shared database instead.";

    /// <summary>
    /// Validates the inputs and allocates every ID. It throws before anything is stored, so a rejected form
    /// leaves no request, placement, tenant assignment or database. A dedicated database waits for staff to approve it.
    /// </summary>
    public static ProvisioningRequest Create(Guid id, IdentityId founder, string name, string founderName, StorageChoice storage, string? provider = null)
    {
        Provisioning.Validate(name, founderName, storage);
        return new(id, name.Trim(), founderName.Trim(), storage,
            RootOrganisationId.New().Value, OrganisationUnitId.New().Value, founder.Value, MembershipId.New().Value, GrantId.New().Value,
            storage == StorageChoice.Dedicated ? ProvisioningStatus.AwaitingApproval : ProvisioningStatus.Accepted, Provider: provider);
    }

    /// <summary>Records what staff decided, or returns nothing when the request no longer waits for them.</summary>
    public ProvisioningRequest? Decide(bool approved, string by, DateTimeOffset now)
    {
        var decision = new StorageDecision(approved, DisplayName.Validate(by, "The name of the person who decides"), now);
        if (Status != ProvisioningStatus.AwaitingApproval) return null;
        return approved
            ? this with { Status = ProvisioningStatus.Accepted, Decision = decision }
            : this with { Status = ProvisioningStatus.Failed, Failure = DeclinedReason, Decision = decision };
    }

    public RootOrganisationId Root => new(Organisation);

    public ProvisionOrganisation Command() =>
        new(new(Organisation), new(RootUnit), Name, new(Founder), FounderName, new(FounderMembership), new(FounderGrant), Provider);

    /// <summary>Whether another submission is a retry of this one: the same founder with the same inputs. The first
    /// submission's provider counts, because the founder may have signed in again since.</summary>
    public bool IsRetryOf(ProvisioningRequest other) =>
        other.Id == Id && other.Founder == Founder && other.Name == Name && other.FounderName == FounderName && other.Storage == Storage;

    public bool BelongsTo(IdentityId identity) => Founder == identity.Value;
}
