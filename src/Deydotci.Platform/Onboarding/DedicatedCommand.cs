using JasperFx.CommandLine;

namespace Deydotci.Platform.Onboarding;

public class DedicatedInput : NetCoreInput
{
    [Description("approve or decline")]
    public string Action { get; set; } = "";

    [Description("The ID of the request, as the list shows it")]
    public string Request { get; set; } = "";

    [Description("Your name, which the request keeps with the decision")]
    public string ByFlag { get; set; } = "";
}

/// <summary>
/// How staff answer requests for dedicated databases. Only someone who can run commands on the platform's host can use it,
/// and the API offers nothing like it.
/// </summary>
[Description("Lists the requests for dedicated databases, and approves or declines one", Name = "dedicated")]
public class DedicatedCommand : JasperFxAsyncCommand<DedicatedInput>
{
    /// <summary>How long an approval waits for the organisation to open before it leaves the work to the server.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public DedicatedCommand()
    {
        Usage("List the requests that wait for approval").Arguments();
        Usage("Approve or decline a request").Arguments(input => input.Action, input => input.Request);
    }

    public override async Task<bool> Execute(DedicatedInput input)
    {
        using var host = input.BuildHost();
        // Wolverine must run, because an approval sends the first step of the work.
        await host.StartAsync();
        try
        {
            return await RunAsync(input, host.Services, Console.Out, CancellationToken.None);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    public static async Task<bool> RunAsync(DedicatedInput input, IServiceProvider services, TextWriter output, CancellationToken cancellation)
    {
        await using var scope = services.CreateAsyncScope();
        var requests = scope.ServiceProvider.GetRequiredService<ProvisioningRequests>();
        if (input.Action.Length == 0)
        {
            var waiting = await requests.AwaitingApprovalAsync(cancellation);
            if (waiting.Count == 0) await output.WriteLineAsync("No request waits for approval.");
            foreach (var (request, at) in waiting)
                await output.WriteLineAsync($"{request.Id:N}  {at:yyyy-MM-dd HH:mm} UTC  {OneLine(request.Name)}, requested by {OneLine(request.FounderName)}");
            return true;
        }

        if (input.Action is not ("approve" or "decline") || !Guid.TryParse(input.Request, out var id) || string.IsNullOrWhiteSpace(input.ByFlag))
        {
            await output.WriteLineAsync("Approve or decline a request by its ID, and give your name, such as: dedicated approve <request> --by \"Your name\"");
            return false;
        }
        var approved = input.Action == "approve";
        if (await requests.DecideAsync(id, approved, input.ByFlag, cancellation) is not { } decided)
        {
            await output.WriteLineAsync("No such request exists.");
            return false;
        }
        if (decided.Decision is not { } decision)
        {
            await output.WriteLineAsync($"{OneLine(decided.Name)} needs no approval.");
            return false;
        }
        await output.WriteLineAsync($"{OneLine(decided.Name)}: {(decision.Approved ? "approved" : "declined")} by {OneLine(decision.By)} at {decision.At:yyyy-MM-dd HH:mm} UTC.");
        if (decision.Approved != approved) return false;
        if (approved) await output.WriteLineAsync(await OutcomeAsync(requests, id, cancellation));
        return true;
    }

    /// <summary>Follows the work for a while. If this process ends first, the server finishes the stored steps.</summary>
    private static async Task<string> OutcomeAsync(ProvisioningRequests requests, Guid id, CancellationToken cancellation)
    {
        for (var waited = TimeSpan.Zero; waited < Patience; waited += TimeSpan.FromMilliseconds(250))
        {
            switch ((await requests.GetAsync(id, cancellation))?.Status)
            {
                case ProvisioningStatus.Completed: return "The database exists, and the organisation is open.";
                case ProvisioningStatus.Stalled: return "Setting it up has paused. The founder can press \"Try again\" on the progress page.";
                case ProvisioningStatus.Failed: return "Setting it up failed. The founder's progress page says why.";
            }
            await Task.Delay(250, cancellation);
        }
        return "Setting it up still runs. The server finishes it.";
    }

    /// <summary>Customers choose these names, so no control character of theirs may reach the terminal.</summary>
    private static string OneLine(string text) => string.Concat(text.Select(character => char.IsControl(character) ? ' ' : character));
}
