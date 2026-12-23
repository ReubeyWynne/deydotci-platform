using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Deydotci.Web.Live;

/// <summary>A short text that is the same for equal content on every copy of this host.</summary>
internal static class Fingerprint
{
    /// <summary>Identifies an answer of the API. The generated client has no value equality, so its JSON stands for it.</summary>
    public static string Of<TAnswer>(TAnswer answer) =>
        Of(JsonSerializer.SerializeToUtf8Bytes(answer, PlatformApiSerializerContext.Default.GetTypeInfo(typeof(TAnswer))
            ?? throw new InvalidOperationException($"{typeof(TAnswer).Name} isn't an answer of the API.")));

    /// <summary>Identifies what a form offers.</summary>
    public static string Of(IEnumerable<ChoiceOption> options) =>
        Of(Encoding.UTF8.GetBytes(string.Join('\n', options.Select(option => $"{option.Value} {option.Label}"))));

    private static string Of(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..16];
}
