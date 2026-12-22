using System.Net.Http.Json;

namespace Deydotci.Web.Client;

/// <summary>The API refused a request, or a form can't become one. <see cref="Ui.RefusalPages"/> shows it.</summary>
public sealed class RefusedException(Refusal refusal) : Exception(refusal.Detail)
{
    public RefusedException(string detail) : this(new Refusal { Status = StatusCodes.Status400BadRequest, Detail = detail }) { }

    public Refusal Refusal => refusal;

    /// <summary>
    /// The refusal in an answer of the API, or null for a success. An answer without one, such as a fault of the platform's
    /// own, still keeps its status.
    /// </summary>
    public static async ValueTask<Exception?> FromAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return null;
        var refusal = response.Content.Headers.ContentType?.MediaType == "application/problem+json"
            ? await response.Content.ReadFromJsonAsync(PlatformApiSerializerContext.Default.Refusal) : null;
        refusal ??= new();
        refusal.Status = (int)response.StatusCode;
        return new RefusedException(refusal);
    }
}
