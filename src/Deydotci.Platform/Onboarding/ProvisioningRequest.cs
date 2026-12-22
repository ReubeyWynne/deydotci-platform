using System.Security.Cryptography;
using System.Text;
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
}

/// <summary>
/// One accepted submission of the provisioning form, kept after the work ends. The page issues a random request ID
/// when it renders the form. Acceptance stores the ID with the caller, the inputs and every ID that provisioning will
/// use, in the same transaction that starts the <see cref="ProvisioningSaga"/>. A late repeat of the same form finds
/// this record and gets the same root.
/// </summary>
public record ProvisioningRequest(
    Guid Id, string Caller, string Name, string FounderName, StorageChoice Storage,
    Guid Organisation, Guid RootUnit, Guid Founder, Guid FounderMembership, Guid FounderGrant,
    ProvisioningStatus Status = ProvisioningStatus.Accepted, string? Failure = null)
{
    /// <summary>
    /// Validates the inputs and allocates every ID. It throws before anything is stored, so a rejected form
    /// leaves no request, placement, tenant assignment or database.
    /// </summary>
    public static ProvisioningRequest Create(Guid id, string caller, IdentityId founder, string name, string founderName, StorageChoice storage)
    {
        Provisioning.Validate(name, founderName, storage);
        return new(id, HashCaller(caller), name.Trim(), founderName.Trim(), storage,
            RootOrganisationId.New().Value, OrganisationUnitId.New().Value, founder.Value, MembershipId.New().Value, GrantId.New().Value);
    }

    public RootOrganisationId Root => new(Organisation);

    public ProvisionOrganisation Command() =>
        new(new(Organisation), new(RootUnit), Name, new(Founder), FounderName, new(FounderMembership), new(FounderGrant));

    /// <summary>Whether another submission is a retry of this one: the same caller with the same inputs.</summary>
    public bool IsRetryOf(ProvisioningRequest other) =>
        other.Id == Id && other.Caller == Caller && other.Name == Name && other.FounderName == FounderName && other.Storage == Storage;

    public bool BelongsTo(string caller) => HashCaller(caller) == Caller;

    /// <summary>The caller is a signed-in identity, or the bootstrap cookie of a visitor who isn't signed in yet.</summary>
    private static string HashCaller(string caller) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(caller)));
}
