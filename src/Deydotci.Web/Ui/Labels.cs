namespace Deydotci.Web.Ui;

/// <summary>The words for each closed list of the contracts.</summary>
internal static class Labels
{
    public static string Of<T>(T value) where T : struct, Enum => value switch
    {
        DetailKind.HomeAddress => "Home address",
        DetailKind.BankAccount => "Bank account",
        DetailKind.NationalId => "National ID number",

        DisclosureReason.Payroll => "Run payroll",
        DisclosureReason.IdentityCheck => "Check the worker's identity",
        DisclosureReason.EmergencyContact => "Contact the worker in an emergency",
        DisclosureReason.WorkerRequest => "Answer the worker's own request",

        DisclosureResult.Disclosed => "Revealed",
        DisclosureResult.AccessDenied => "Refused: no permission",
        DisclosureResult.StepUpRequired => "Refused: no recent sign-in",
        DisclosureResult.NothingRecorded => "Nothing recorded",
        DisclosureResult.WorkerNotFound => "Worker not found",

        GrantStatus.Active => "active",
        GrantStatus.Scheduled => "scheduled",
        GrantStatus.Expired => "expired",
        GrantStatus.Revoked => "revoked",

        WorkStatus.Upcoming => "not started",
        WorkStatus.Current => "current",
        WorkStatus.Ended => "ended",

        ContractType.Permanent => "Permanent",
        ContractType.FixedTerm => "Fixed term",
        ContractType.Casual => "Casual",

        StorageKind.Shared => "shared database",
        StorageKind.Dedicated => "dedicated database",
        _ => value.ToString(),
    };
}
