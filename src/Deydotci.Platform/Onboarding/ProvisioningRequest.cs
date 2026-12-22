using System.Security.Cryptography;
using System.Text;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using JasperFx;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// One submission of the provisioning form. The page issues a random request ID when it renders the form. The first
/// POST stores the ID with the caller, the inputs and every ID that provisioning will use. A retry of the same form
/// finds the stored request and provisions with the same IDs, so it can't create a second organisation.
/// </summary>
public record ProvisioningRequest(
    Guid Id, string Caller, string Name, string FounderName, StorageChoice Storage,
    Guid Organisation, Guid RootUnit, Guid Founder, Guid FounderMembership, Guid FounderGrant)
{
    public static ProvisioningRequest Create(Guid id, string caller, IdentityId founder, string name, string founderName, StorageChoice storage) =>
        new(id, HashCaller(caller), name.Trim(), founderName.Trim(), storage,
            RootOrganisationId.New().Value, OrganisationUnitId.New().Value, founder.Value, MembershipId.New().Value, GrantId.New().Value);

    public ProvisionOrganisation Command() =>
        new(new(Organisation), new(RootUnit), Name, new(Founder), FounderName, new(FounderMembership), new(FounderGrant));

    /// <summary>Whether another submission is a retry of this one: the same caller with the same inputs.</summary>
    public bool IsRetryOf(ProvisioningRequest other) =>
        other.Id == Id && other.Caller == Caller && other.Name == Name && other.FounderName == FounderName && other.Storage == Storage;

    /// <summary>The caller is a signed-in identity, or the bootstrap cookie of a visitor who isn't signed in yet.</summary>
    private static string HashCaller(string caller) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(caller)));
}

public static class ProvisioningRequests
{
    /// <summary>
    /// Stores the request, or returns the stored one when this is a retry of it. The insert is atomic, so of two
    /// concurrent submissions one stores the request and the other reads it. Reuse with other inputs or by another
    /// caller is rejected.
    /// </summary>
    public static async Task<ProvisioningRequest> ClaimAsync(IControlPlaneStore store, ProvisioningRequest request, CancellationToken cancellation)
    {
        try
        {
            await using var session = store.LightweightSession();
            session.Insert(request);
            await session.SaveChangesAsync(cancellation);
            return request;
        }
        catch (DocumentAlreadyExistsException)
        {
            await using var session = store.QuerySession();
            var stored = await session.LoadAsync<ProvisioningRequest>(request.Id, cancellation);
            return stored is not null && stored.IsRetryOf(request)
                ? stored
                : throw new InvalidCommandException("This form was already used to provision another organisation. Reload the page and try again.");
        }
    }
}
