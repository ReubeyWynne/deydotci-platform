using Deydotci.Platform.Shared;
using Marten;

namespace Deydotci.Platform.Tenancy;

/// <summary>The control plane's own Marten store. It holds identities, placements and provisioning requests.</summary>
public interface IControlPlaneStore : IDocumentStore;

/// <summary>Where a root organisation keeps its data. Every unit beneath the root inherits the choice.</summary>
public enum StorageChoice
{
    /// <summary>A conjoined tenant in the shared tenant database.</summary>
    Shared,

    /// <summary>The only tenant in a database of its own.</summary>
    Dedicated,
}

public enum PlacementStatus
{
    /// <summary>Storage exists, but founding access may not. Nobody can open the organisation yet.</summary>
    Provisioning,

    /// <summary>The founding administrator's access exists, so members can open the organisation.</summary>
    Active,
}

/// <summary>
/// The control plane's record of where one root organisation lives. The tenant ID never changes, so a later move
/// to other storage only changes <see cref="DatabaseId"/>.
/// </summary>
public record OrganisationPlacement(Guid Id, string Name, StorageChoice Storage, string DatabaseId, PlacementStatus Status,
    DateTimeOffset RequestedAt, DateTimeOffset? ActivatedAt)
{
    public RootOrganisationId Organisation => new(Id);

    public bool IsActive => Status == PlacementStatus.Active;
}

/// <summary>Pure decisions about placements.</summary>
public static class Placement
{
    public const string SharedDatabase = "shared";

    /// <summary>The pool's name for the database of a dedicated organisation. It is also the PostgreSQL database suffix.</summary>
    public static string DedicatedDatabase(RootOrganisationId organisation) => "org_" + organisation.Value.ToString("N");

    /// <summary>
    /// Decides a placement. A retry with the same choice returns the stored placement unchanged. A retry with another
    /// choice is rejected, because the first choice may already hold data.
    /// </summary>
    public static OrganisationPlacement Decide(OrganisationPlacement? existing, RootOrganisationId organisation, string name,
        StorageChoice storage, DateTimeOffset now)
    {
        if (existing is not null)
            return existing.Storage == storage
                ? existing
                : throw new InvalidCommandException("The organisation already has other storage.");
        if (!Enum.IsDefined(storage))
            throw new InvalidCommandException("Choose shared or dedicated storage.");
        var database = storage == StorageChoice.Shared ? SharedDatabase : DedicatedDatabase(organisation);
        return new(organisation.Value, name, storage, database, PlacementStatus.Provisioning, now, null);
    }

    /// <summary>Activates a placement once founding access exists. Activating twice changes nothing.</summary>
    public static OrganisationPlacement Activate(OrganisationPlacement placement, DateTimeOffset now) =>
        placement.IsActive ? placement : placement with { Status = PlacementStatus.Active, ActivatedAt = now };
}
