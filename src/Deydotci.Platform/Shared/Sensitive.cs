using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deydotci.Platform.Shared;

/// <summary>
/// A confidential value on its way to or from protected storage. Text output shows a mask, so a log line or an
/// exception that prints a message can't contain the value. JSON refuses it, so no message that carries one can reach
/// a durable queue or a dead letter.
/// </summary>
[JsonConverter(typeof(SensitiveJsonConverter))]
public sealed class Sensitive(string value)
{
    public const string Mask = "••••••";

    /// <summary>Returns the value itself. Call it only where the value is stored or shown.</summary>
    public string Reveal() => value;

    public override string ToString() => Mask;
}

public sealed class SensitiveJsonConverter : JsonConverter<Sensitive>
{
    public override Sensitive Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw Refusal();

    public override void Write(Utf8JsonWriter writer, Sensitive value, JsonSerializerOptions options) => throw Refusal();

    private static NotSupportedException Refusal() =>
        new("A confidential value can't be serialised. Send its message with InvokeAsync, which keeps it in memory.");
}
