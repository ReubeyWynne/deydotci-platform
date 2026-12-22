using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Deydotci.SessionKeys;

/// <summary>
/// Keeps the keys that encrypt a host's cookies, so that a restart doesn't sign people out. ASP.NET Core creates and
/// replaces these keys. The host stores them, and a key file that only this host has encrypts them.
/// </summary>
public static class SessionKeysSetup
{
    /// <param name="host">A name that never changes. Without it, ASP.NET Core separates applications by their folder.</param>
    /// <param name="required">Whether the host must have a key file. Without one, ASP.NET Core keeps the keys in the user's profile.</param>
    /// <param name="store">Chooses where the encrypted keys are stored.</param>
    public static void AddSessionKeys(this IServiceCollection services, IConfiguration configuration, string host, bool required, Action<IDataProtectionBuilder> store)
    {
        var protection = services.AddDataProtection().SetApplicationName(host);
        string[] paths = [.. configuration.GetSection("SessionKeys:Files").GetChildren().Select(file => file.Value).OfType<string>()];
        if (paths.Length == 0)
        {
            if (required) throw new InvalidOperationException("Set SessionKeys:Files to the key files of this host.");
            return;
        }
        var files = new KeyFiles(host, paths);
        services.AddSingleton(files);
        services.Configure<KeyManagementOptions>(options => options.XmlEncryptor = new KeyFileEncryptor(files));
        store(protection);
    }

    /// <summary>
    /// Stops a host that can't read its store or write to it. ASP.NET Core only logs this at the start, and then fails each
    /// sign-in.
    /// </summary>
    public static void CheckSessionKeys(this IServiceProvider services) =>
        services.GetRequiredService<IDataProtectionProvider>().CreateProtector("startup").Protect([]);
}
