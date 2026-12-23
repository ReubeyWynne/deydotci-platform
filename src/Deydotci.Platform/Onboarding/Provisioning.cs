using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// The facts that provisioning appends: the organisation, its first sign-in policy, the founder's membership and the
/// founder's grant.
/// </summary>
public record Provisioned(OrganisationProvisioned Organisation, SignInPolicyChanged? Policy, MembershipStarted Founder, AccessGranted Grant);

public static class Provisioning
{
    /// <summary>Checks the form's inputs before anything is stored or allocated.</summary>
    public static void Validate(string name, string founderName, StorageChoice storage)
    {
        DisplayName.Validate(name, "An organisation name");
        DisplayName.Validate(founderName, "The founder's name");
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

        var name = DisplayName.Validate(command.Name, "An organisation name");
        var founderName = DisplayName.Validate(command.FounderName, "The founder's name");

        return new(
            new OrganisationProvisioned(command.Organisation, name, command.RootUnit, now),
            command.Provider is { } provider ? new SignInPolicyChanged([provider], null, now) : null,
            new MembershipStarted(command.FounderMembership, command.Founder, founderName, null, now),
            new AccessGranted(command.FounderMembership, command.FounderGrant, RoleCatalogue.Administrator.Id,
                AccessScope.Subtree(command.RootUnit), new EffectivePeriod(now), null, now));
    }
}
