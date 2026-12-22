using Marten;

namespace Deydotci.Platform.Signals;

public static class SignalsSetup
{
    /// <summary>
    /// Sends a signal after each commit to an organisation's storage. Add it before Wolverine, so that it stops after the
    /// last message handler. A host that only runs a command sends signals and receives none.
    /// </summary>
    public static void AddChangeSignals(this IServiceCollection services, string controlPlane, bool receives)
    {
        services.AddSingleton(new SignalConnections(controlPlane));
        services.AddSingleton<ChangeSender>();
        services.AddHostedService(host => host.GetRequiredService<ChangeSender>());
        services.AddSingleton<ChangeFeed>();
        if (receives) services.AddHostedService(host => host.GetRequiredService<ChangeFeed>());
        services.ConfigureMarten((host, options) => options.Listeners.Add(new CommitListener(host.GetRequiredService<ChangeSender>())));
    }
}
