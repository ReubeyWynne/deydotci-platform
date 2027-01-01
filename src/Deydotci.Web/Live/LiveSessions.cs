using Deydotci.Web.SignIn;

namespace Deydotci.Web.Live;

/// <summary>Lets Hyper end every live stream with the session of the person who watches it.</summary>
internal static class LiveSessions
{
    /// <summary>
    /// A stream ends by itself with its access token, within five minutes, and the browser opens it again. Hyper's own limit
    /// is a little later, because after that one the browser doesn't come back.
    /// </summary>
    private static readonly TimeSpan LongestStream = TimeSpan.FromMinutes(6);

    public static string SignIn(string returnTo) => new ChooseSignIn(returnTo).Url;

    public static void AddLiveSessions(this IServiceCollection services) => services.AddSessionStreams(options =>
    {
        options.SignInUrl = SignIn;
        options.MaximumGrantAge = LongestStream;
        options.Notice = LiveRegion.Stopped;
    });
}
