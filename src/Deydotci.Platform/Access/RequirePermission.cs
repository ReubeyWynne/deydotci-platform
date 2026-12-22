using Microsoft.AspNetCore.Authorization;

namespace Deydotci.Platform.Access;

/// <summary>
/// Requires the signed-in member to hold a permission in the organisation named by the <c>org</c> route value.
/// It checks only that some active grant includes the permission. The handler then checks the resource's own
/// scope against data that it loads, through the same <see cref="AccessPolicy"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission)
    : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

/// <summary>
/// Requires the signed-in person to be a member of the organisation named by the <c>org</c> route value. Use it for
/// what every member may ask for, where the answer depends on their scope.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class RequireMemberAttribute : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}
