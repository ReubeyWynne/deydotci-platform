using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;

namespace Deydotci.Platform.Onboarding;

/// <summary>The facts that provisioning appends: the organisation, the founder's membership and the founder's grant.</summary>
public record Provisioned(OrganisationProvisioned Organisation, MembershipStarted Founder, AccessGranted Grant);

public static class Provisioning
{
    /// <summary>Checks the form's inputs before anything is stored or allocated.</summary>
    public static void Validate(string name, string founderName, StorageChoice storage)
    {
        if (name.Trim().Length is 0 or > 80 || founderName.Trim().Length is 0 or > 80)
            throw new InvalidCommandException("Names must have 1 to 80 characters.");
        if (!Enum.IsDefined(storage))
            throw new InvalidCommandException("Choose shared or dedicated storage.");
    }

    /// <summary>
    /// Decides a provisioning command. It returns nothing for a retry that finds the organisation and the same
    /// founding membership, and rejects any other command for an existing organisation.
    /// </summary>
    public static Provisioned? Decide(ProvisionOrganisation command, OrganisationChart? existing, MemberAccess? founder, DateTimeOffset now)
    {
        if (existing is not null)
            return founder?.Identity == command.Founder
                ? null
                : throw new InvalidCommandException("The organisation already exists.");

        var name = command.Name.Trim();
        var founderName = command.FounderName.Trim();
        if (name.Length is 0 or > 80 || founderName.Length is 0 or > 80)
            throw new InvalidCommandException("Names must have 1 to 80 characters.");

        return new(
            new OrganisationProvisioned(command.Organisation, name, command.RootUnit, now),
            new MembershipStarted(command.FounderMembership, command.Founder, founderName, null, now),
            new AccessGranted(command.FounderMembership, command.FounderGrant, RoleCatalogue.Administrator.Id,
                AccessScope.Subtree(command.RootUnit), new EffectivePeriod(now), null, now));
    }
}
