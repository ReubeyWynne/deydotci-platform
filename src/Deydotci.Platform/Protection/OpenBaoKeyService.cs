using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Protection;

/// <summary>How the platform reaches OpenBao, from the <c>Keys</c> section.</summary>
public sealed class OpenBaoSettings
{
    public string Address { get; set; } = "";
    public string RoleId { get; set; } = "";
    public string SecretId { get; set; } = "";
}

/// <summary>
/// Creates and unwraps data keys through OpenBao's transit engine, with one AES-256 master key for each organisation.
/// It signs in when it first needs to and again when its token ends, so it carries on by itself after OpenBao restarts.
/// </summary>
/// <remarks>docs/operations/openbao.md explains how to restart, back up and recover OpenBao.</remarks>
public sealed class OpenBaoKeyService(HttpClient http, OpenBaoSettings settings) : IKeyService
{
    private string? token;

    public static string KeyName(RootOrganisationId organisation) => "org-" + organisation.ToTenantId();

    public async Task<(byte[] Plain, WrappedKey Wrapped)> CreateDataKeyAsync(SealingContext context, CancellationToken cancellation)
    {
        var name = KeyName(context.Organisation);
        var request = new Dictionary<string, object> { ["associated_data"] = Convert.ToBase64String(context.ToBytes()) };
        var answer = await SendAsync("transit/datakey/plaintext/" + name, request, cancellation);
        if (answer.KeyMissing)
        {
            // The organisation's first value. Creating a key that exists changes nothing, so two first values can race.
            // Unwrapping never creates a key, because a new key can't open an old value.
            await SendAsync("transit/keys/" + name, new() { ["type"] = "aes256-gcm96" }, cancellation);
            answer = await SendAsync("transit/datakey/plaintext/" + name, request, cancellation);
        }
        return (answer.Plaintext(), new(name, answer.Text("ciphertext")));
    }

    public async Task<byte[]> UnwrapAsync(WrappedKey key, SealingContext context, CancellationToken cancellation)
    {
        var name = KeyName(context.Organisation);
        if (key.MasterKey != name) throw new ProtectionException("The data key belongs to another organisation.");
        var answer = await SendAsync("transit/decrypt/" + name, new()
        {
            ["ciphertext"] = key.Value, ["associated_data"] = Convert.ToBase64String(context.ToBytes()),
        }, cancellation);
        return answer.Plaintext();
    }

    private async Task<Answer> SendAsync(string path, Dictionary<string, object> body, CancellationToken cancellation)
    {
        var used = token ??= await SignInAsync(cancellation);
        var (status, answer) = await PostAsync(path, body, used, cancellation);
        if (status == HttpStatusCode.Forbidden)
        {
            // The token has ended, or OpenBao lost it. Sign in once more. A second refusal is a real one.
            token = used = await SignInAsync(cancellation);
            (status, answer) = await PostAsync(path, body, used, cancellation);
        }
        var missing = status == HttpStatusCode.BadRequest && answer.HasError("encryption key not found");
        // The message has only the status, because the log may keep it.
        return (int)status < 300 || missing ? answer with { KeyMissing = missing }
            : throw new ProtectionException($"OpenBao answered {(int)status} to {path}.");
    }

    private async Task<string> SignInAsync(CancellationToken cancellation)
    {
        var (status, answer) = await PostAsync("auth/approle/login", new() { ["role_id"] = settings.RoleId, ["secret_id"] = settings.SecretId }, null, cancellation);
        return status == HttpStatusCode.OK ? answer.Token() : throw new ProtectionException($"OpenBao answered {(int)status} to the platform's sign-in.");
    }

    private async Task<(HttpStatusCode, Answer)> PostAsync(string path, Dictionary<string, object> body, string? authorisation, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/" + path) { Content = JsonContent.Create(body) };
        if (authorisation is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authorisation);
        try
        {
            using var response = await http.SendAsync(request, cancellation);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellation);
            return (response.StatusCode, new(bytes));
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new ProtectionException("OpenBao can't be reached.", ex);
        }
    }

    private readonly record struct Answer(byte[] Json, bool KeyMissing = false)
    {
        /// <summary>Decodes the data key straight to bytes, so that no string holds it.</summary>
        public byte[] Plaintext()
        {
            if (KeyMissing) throw new ProtectionException("The organisation's master key doesn't exist.");
            using var document = JsonDocument.Parse(Json);
            var key = document.RootElement.GetProperty("data").GetProperty("plaintext").GetBytesFromBase64();
            return key.Length == 32 ? key : throw new ProtectionException("OpenBao returned a data key of the wrong size.");
        }

        public string Text(string name)
        {
            using var document = JsonDocument.Parse(Json);
            return document.RootElement.GetProperty("data").GetProperty(name).GetString()!;
        }

        public string Token()
        {
            using var document = JsonDocument.Parse(Json);
            return document.RootElement.GetProperty("auth").GetProperty("client_token").GetString()!;
        }

        public bool HasError(string error)
        {
            using var document = JsonDocument.Parse(Json);
            return document.RootElement.TryGetProperty("errors", out var errors) && errors.EnumerateArray().Any(e => e.GetString() == error);
        }
    }
}

public static class KeyServices
{
    /// <summary>
    /// Registers OpenBao as the key service. The host refuses to start without complete settings, and outside
    /// development it needs HTTPS, because data keys travel over this connection. It does start while OpenBao is
    /// down or locked. Confidential details are then unavailable, and everything else works.
    /// </summary>
    public static IServiceCollection AddKeyService(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddSingleton<ValueProtector>();
        return services.AddSingleton<IKeyService>(_ =>
        {
            var settings = configuration.GetSection("Keys").Get<OpenBaoSettings>() ?? new();
            if (settings is { RoleId: "" } or { SecretId: "" } || !Uri.TryCreate(settings.Address.TrimEnd('/') + "/", UriKind.Absolute, out var address))
                throw new InvalidOperationException("Keys:Address, Keys:RoleId and Keys:SecretId must name an OpenBao server and the platform's credentials.");
            if (address.Scheme != Uri.UriSchemeHttps && !(environment.IsDevelopment() && address.Scheme == Uri.UriSchemeHttp))
                throw new InvalidOperationException("Keys:Address must use HTTPS outside development.");
            return new OpenBaoKeyService(new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(5) }, settings);
        });
    }
}
