using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

/// <summary>Where a root organisation keeps its data: a tenant among many, or a database of its own.</summary>
[JsonConverter(typeof(NamesOnly<StorageKind>))]
public enum StorageKind { Shared, Dedicated }

/// <summary>How far a piece of work that outlives its request has come.</summary>
[JsonConverter(typeof(NamesOnly<Progress>))]
public enum Progress
{
    Working,
    /// <summary>It stopped on a failure that may pass. A retry carries on with the same IDs.</summary>
    Paused,
    Done,
    /// <summary>It ended without a result. A retry can't change that.</summary>
    Refused,
    /// <summary>It waits for the platform's staff to approve it. The caller can only wait.</summary>
    AwaitingApproval,
}

/// <summary>
/// Provisions a root organisation. <see cref="Request"/> is a random ID that the client chooses once for each form, so
/// a repeat finds the first request. The caller becomes its founder.
/// </summary>
public sealed record ProvisionRoot(string Request, string Name, StorageKind Storage);

/// <summary><see cref="Organisation"/> is set once the organisation can be opened.</summary>
public sealed record ProvisioningView(string Id, string Name, StorageKind Storage, Progress Progress, string? Reason, string? Organisation);

/// <summary>The secret part of an invitation's link. It travels in the body, so that no log of addresses holds it.</summary>
public sealed record InvitationSecret(string Secret);

/// <summary><see cref="Providers"/> are the ones that the inviting organisation accepts, and no others.</summary>
public sealed record InvitationView(string OrganisationName, string DisplayName, ProviderView[] Providers);

/// <summary><see cref="Organisation"/> is set once the organisation can be opened.</summary>
public sealed record JoinView(string Id, string OrganisationName, Progress Progress, string? Reason, string? Organisation);
