using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>The stable permission keys that modules publish. Endpoints and handlers check these keys.</summary>
public static class Permissions
{
    public const string OrganisationManage = "organisation.manage";
    public const string AccessDelegate = "access.delegate";
    public const string WorkforceRead = "workforce.read";
    public const string WorkforceWrite = "workforce.write";
}

public record Role(RoleId Id, string Name, string[] Permissions);

/// <summary>
/// The built-in roles. Customer-defined roles will group the same permission keys.
/// </summary>
public static class RoleCatalogue
{
    public static readonly Role Administrator = new(new("administrator"), "Administrator",
        [Permissions.OrganisationManage, Permissions.AccessDelegate, Permissions.WorkforceRead, Permissions.WorkforceWrite]);

    public static readonly Role WorkforceEditor = new(new("workforce-editor"), "Workforce editor",
        [Permissions.WorkforceRead, Permissions.WorkforceWrite]);

    public static readonly Role WorkforceReader = new(new("workforce-reader"), "Workforce reader",
        [Permissions.WorkforceRead]);

    public static readonly Role[] All = [Administrator, WorkforceEditor, WorkforceReader];

    public static Role? Find(RoleId id) => Array.Find(All, role => role.Id == id);

    public static Role Get(RoleId id) =>
        Find(id) ?? throw new InvalidCommandException($"The role {id} doesn't exist.");
}
