using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// The permission keys as constants, for attribute arguments such as <see cref="RequirePermissionAttribute"/>.
/// Code that decides access uses <see cref="PermissionKey"/> instead.
/// </summary>
public static class Permissions
{
    public const string OrganisationManage = "organisation.manage";
    public const string AccessDelegate = "access.delegate";
    public const string WorkforceRead = "workforce.read";
    public const string WorkforceWrite = "workforce.write";
    public const string WorkforceDisclose = "workforce.disclose";
    public const string WorkforceAudit = "workforce.audit";
    public const string AttendanceRead = "attendance.read";
    public const string AttendanceWrite = "attendance.write";
    public const string AttendanceApprove = "attendance.approve";
}

/// <summary>
/// A permission key that modules publish. Only the known keys can be created, so an unknown or misspelt key
/// fails closed: <see cref="TryParse"/> refuses it, and the default value matches no role.
/// </summary>
public readonly record struct PermissionKey
{
    private PermissionKey(string value) => Value = value;

    public string Value { get; }

    public static readonly PermissionKey OrganisationManage = new(Permissions.OrganisationManage);
    public static readonly PermissionKey AccessDelegate = new(Permissions.AccessDelegate);
    public static readonly PermissionKey WorkforceRead = new(Permissions.WorkforceRead);
    public static readonly PermissionKey WorkforceWrite = new(Permissions.WorkforceWrite);

    /// <summary>Reveal a worker's confidential details, after a recent sign-in. <see cref="WorkforceRead"/> shows only that they exist.</summary>
    public static readonly PermissionKey WorkforceDisclose = new(Permissions.WorkforceDisclose);

    /// <summary>Read who revealed confidential details, or tried to.</summary>
    public static readonly PermissionKey WorkforceAudit = new(Permissions.WorkforceAudit);

    public static readonly PermissionKey AttendanceRead = new(Permissions.AttendanceRead);

    /// <summary>Record, correct and void worked time.</summary>
    public static readonly PermissionKey AttendanceWrite = new(Permissions.AttendanceWrite);

    /// <summary>Approve worked time, so that it can be paid.</summary>
    public static readonly PermissionKey AttendanceApprove = new(Permissions.AttendanceApprove);

    public static readonly PermissionKey[] Known =
        [OrganisationManage, AccessDelegate, WorkforceRead, WorkforceWrite, WorkforceDisclose, WorkforceAudit, AttendanceRead, AttendanceWrite, AttendanceApprove];

    public static bool TryParse(string? value, out PermissionKey key)
    {
        key = Array.Find(Known, known => known.Value == value);
        return key.Value is not null;
    }

    public override string ToString() => Value ?? "";
}

public record Role(RoleId Id, string Name, PermissionKey[] Permissions)
{
    public bool Includes(PermissionKey permission) => permission.Value is not null && Permissions.Contains(permission);
}

/// <summary>
/// The built-in roles. Customer-defined roles will group the same permission keys.
/// </summary>
public static class RoleCatalogue
{
    public static readonly Role Administrator = new(new("administrator"), "Administrator",
        [PermissionKey.OrganisationManage, PermissionKey.AccessDelegate, PermissionKey.WorkforceRead, PermissionKey.WorkforceWrite,
            PermissionKey.WorkforceDisclose, PermissionKey.WorkforceAudit,
            PermissionKey.AttendanceRead, PermissionKey.AttendanceWrite, PermissionKey.AttendanceApprove]);

    public static readonly Role WorkforceEditor = new(new("workforce-editor"), "Workforce editor",
        [PermissionKey.WorkforceRead, PermissionKey.WorkforceWrite]);

    public static readonly Role WorkforceReader = new(new("workforce-reader"), "Workforce reader",
        [PermissionKey.WorkforceRead]);

    public static readonly Role ConfidentialReader = new(new("confidential-reader"), "Confidential reader",
        [PermissionKey.WorkforceRead, PermissionKey.WorkforceDisclose]);

    /// <summary>Reads workers too, because time is recorded from a worker's page.</summary>
    public static readonly Role Timekeeper = new(new("timekeeper"), "Timekeeper",
        [PermissionKey.WorkforceRead, PermissionKey.AttendanceRead, PermissionKey.AttendanceWrite]);

    public static readonly Role TimeApprover = new(new("time-approver"), "Time approver",
        [PermissionKey.WorkforceRead, PermissionKey.AttendanceRead, PermissionKey.AttendanceApprove]);

    public static readonly Role[] All = [Administrator, WorkforceEditor, WorkforceReader, ConfidentialReader, Timekeeper, TimeApprover];

    public static Role? Find(RoleId id) => Array.Find(All, role => role.Id == id);

    public static Role Get(RoleId id) =>
        Find(id) ?? throw new InvalidCommandException($"The role {id} doesn't exist.");
}
