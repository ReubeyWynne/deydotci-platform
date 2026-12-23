using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

/// <summary>Where a page of a list sits in the whole list.</summary>
public sealed record Paging(int Page, int PageCount, long Total);

/// <summary>
/// What a session still needs: a sign-in through one of <see cref="Providers"/>, and a new one when <see cref="Fresh"/>.
/// The list holds only providers that would help. For a step-up, they are also linked to the account.
/// </summary>
public sealed record SignInNeeded(string Reason, ProviderView[] Providers, bool Fresh);

/// <summary>
/// Every refusal of the API, as problem details (RFC 9457). <see cref="Detail"/> is written for the person.
/// <see cref="Kind"/> says when a sign-in would help, and <see cref="SignIn"/> then says which.
/// </summary>
public sealed record Refusal(int Status, string? Detail, RefusalKind Kind = RefusalKind.Other, SignInNeeded? SignIn = null, string? Organisation = null);

[JsonConverter(typeof(NamesOnly<RefusalKind>))]
public enum RefusalKind
{
    Other,
    /// <summary>The organisation's policy doesn't accept the session. <see cref="Refusal.Organisation"/> names it.</summary>
    SignInPolicy,
    /// <summary>The action needs a sign-in from the last few minutes.</summary>
    StepUp,
}

/// <summary>Reads and writes an enum by name. It refuses numbers, which would accept values that don't exist.</summary>
public sealed class NamesOnly<T>() : JsonStringEnumConverter<T>(namingPolicy: null, allowIntegerValues: false) where T : struct, Enum;

/// <summary>The JSON of every contract, generated at compile time so that a client can use Native AOT.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SessionView))]
[JsonSerializable(typeof(ProvisionRoot)), JsonSerializable(typeof(ProvisioningView))]
[JsonSerializable(typeof(InvitationSecret)), JsonSerializable(typeof(InvitationView)), JsonSerializable(typeof(JoinView))]
[JsonSerializable(typeof(OrganisationView)), JsonSerializable(typeof(OrganisationMatches)), JsonSerializable(typeof(AddUnit)), JsonSerializable(typeof(AddEmployer)), JsonSerializable(typeof(SetSignInPolicy))]
[JsonSerializable(typeof(MembersView)), JsonSerializable(typeof(InviteMember)), JsonSerializable(typeof(InvitationIssued))]
[JsonSerializable(typeof(GrantRole))]
[JsonSerializable(typeof(WorkersView)), JsonSerializable(typeof(RegisterWorker)), JsonSerializable(typeof(WorkerDetailView))]
[JsonSerializable(typeof(StartEmployment)), JsonSerializable(typeof(MoveWorker)), JsonSerializable(typeof(EndEmployment))]
[JsonSerializable(typeof(AgreeContract)), JsonSerializable(typeof(SetEmployeeNumber))]
[JsonSerializable(typeof(RecordDetail)), JsonSerializable(typeof(DiscloseDetail)), JsonSerializable(typeof(DisclosedDetail)), JsonSerializable(typeof(DisclosuresView))]
[JsonSerializable(typeof(TimeView)), JsonSerializable(typeof(TimeDetailView)), JsonSerializable(typeof(RecordTime))]
[JsonSerializable(typeof(CorrectTime)), JsonSerializable(typeof(ApproveTime)), JsonSerializable(typeof(VoidTime))]
[JsonSerializable(typeof(Refusal))]
public sealed partial class ContractsJson : JsonSerializerContext;
