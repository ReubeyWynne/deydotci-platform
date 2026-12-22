using System.Text.Json;
using System.Text.Json.Serialization;
using JasperFx.Core;

namespace Deydotci.Platform.Shared;

/// <summary>A typed identifier that wraps one GUID, so that tenant, actor and target IDs can't be swapped.</summary>
public interface IGuidId<TSelf> where TSelf : struct, IGuidId<TSelf>
{
    Guid Value { get; }
    static abstract TSelf From(Guid value);
}

/// <summary>Writes a typed identifier as its bare GUID, so that JSON, routes and forms see a plain value.</summary>
public sealed class GuidIdJsonConverter<T> : JsonConverter<T> where T : struct, IGuidId<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        T.From(reader.GetGuid());

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

/// <summary>
/// Generates identifiers once, outside pure decisions, in PostgreSQL index order.
/// Callers keep the generated value so that a retried command reuses it.
/// </summary>
public static class NewId
{
    public static Guid Next() => SequentialGuid.NextPostgresOrder();
}

[JsonConverter(typeof(GuidIdJsonConverter<RootOrganisationId>))]
public readonly record struct RootOrganisationId(Guid Value) : IGuidId<RootOrganisationId>
{
    public static RootOrganisationId From(Guid value) => new(value);
    public static RootOrganisationId New() => new(NewId.Next());

    /// <summary>The Marten tenant ID. It never changes, even if the organisation moves to other storage.</summary>
    /// <remarks>A method, not a property: Wolverine and Marten accept a typed ID only with one public property.</remarks>
    public string ToTenantId() => Value.ToString("N");

    public override string ToString() => ToTenantId();
}

[JsonConverter(typeof(GuidIdJsonConverter<OrganisationUnitId>))]
public readonly record struct OrganisationUnitId(Guid Value) : IGuidId<OrganisationUnitId>
{
    public static OrganisationUnitId From(Guid value) => new(value);
    public static OrganisationUnitId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<MembershipId>))]
public readonly record struct MembershipId(Guid Value) : IGuidId<MembershipId>
{
    public static MembershipId From(Guid value) => new(value);
    public static MembershipId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<IdentityId>))]
public readonly record struct IdentityId(Guid Value) : IGuidId<IdentityId>
{
    public static IdentityId From(Guid value) => new(value);
    public static IdentityId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<GrantId>))]
public readonly record struct GrantId(Guid Value) : IGuidId<GrantId>
{
    public static GrantId From(Guid value) => new(value);
    public static GrantId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

/// <summary>A person on the workforce register. It stays the same across employments, and it isn't an account.</summary>
[JsonConverter(typeof(GuidIdJsonConverter<WorkerId>))]
public readonly record struct WorkerId(Guid Value) : IGuidId<WorkerId>
{
    public static WorkerId From(Guid value) => new(value);
    public static WorkerId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<EmployerId>))]
public readonly record struct EmployerId(Guid Value) : IGuidId<EmployerId>
{
    public static EmployerId From(Guid value) => new(value);
    public static EmployerId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<EmploymentId>))]
public readonly record struct EmploymentId(Guid Value) : IGuidId<EmploymentId>
{
    public static EmploymentId From(Guid value) => new(value);
    public static EmploymentId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<AssignmentId>))]
public readonly record struct AssignmentId(Guid Value) : IGuidId<AssignmentId>
{
    public static AssignmentId From(Guid value) => new(value);
    public static AssignmentId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<ContractId>))]
public readonly record struct ContractId(Guid Value) : IGuidId<ContractId>
{
    public static ContractId From(Guid value) => new(value);
    public static ContractId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<TimeEntryId>))]
public readonly record struct TimeEntryId(Guid Value) : IGuidId<TimeEntryId>
{
    public static TimeEntryId From(Guid value) => new(value);
    public static TimeEntryId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

[JsonConverter(typeof(GuidIdJsonConverter<DisclosureId>))]
public readonly record struct DisclosureId(Guid Value) : IGuidId<DisclosureId>
{
    public static DisclosureId From(Guid value) => new(value);
    public static DisclosureId New() => new(NewId.Next());
    public override string ToString() => Value.ToString("N");
}

/// <summary>A role key from the role catalogue, such as <c>workforce-reader</c>.</summary>
[JsonConverter(typeof(RoleIdJsonConverter))]
public readonly record struct RoleId(string Value)
{
    public override string ToString() => Value;
}

public sealed class RoleIdJsonConverter : JsonConverter<RoleId>
{
    public override RoleId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("A role ID can't be null."));

    public override void Write(Utf8JsonWriter writer, RoleId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
