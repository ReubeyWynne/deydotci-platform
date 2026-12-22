using System.Globalization;
using System.Text.Json.Serialization;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

/// <summary>The HTTP API under <c>/api</c>, and everything that a request to it needs.</summary>
public static class ApiSetup
{
    public const string Prefix = "/api";

    /// <summary>Where a development host describes the API. The repository holds the same document in docs/api.</summary>
    public const string DocumentPath = "/api/openapi.json";

    public static void AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddWolverineHttp();
        // A number is a number, never text that holds one, and the document says so.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new() { Title = "deydotci platform", Version = "v1" };
                // The document is the same on every host.
                document.Servers = [];
                document.Components?.Schemas?.Remove("ProblemDetails");
                return Task.CompletedTask;
            });
            options.AddOperationTransformer(DescribeRefusalsAsync);
        });
        services.AddSingleton(new DevelopmentSignInOption(configuration.GetValue<bool>("Auth:DevelopmentSignIn")));
        services.AddSingleton<MemberLookup>();
        services.AddScoped<Joins>();
        services.AddScoped<ProvisioningRequests>();
        services.AddSingleton<IAuthorizationHandler, MemberAuthorization>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, RefusedAccess>();
        services.AddAuthorization();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "deydotci";
                options.Cookie.SameSite = SameSiteMode.Lax;
                // An idle session ends after a working day. An organisation's sign-in policy can ask for less.
                options.ExpireTimeSpan = TimeSpan.FromHours(12);
                // Only the API extends a session. A page's own response would otherwise bring back a session that the
                // API has just ended or replaced for the same request.
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    context.ShouldRenew &= context.Request.Path.StartsWithSegments(Prefix);
                    return Task.CompletedTask;
                };
            })
            .AddProviders(configuration);
    }

    /// <summary>Tells the API document that an operation can refuse, and with what.</summary>
    internal static readonly ProducesResponseTypeMetadata RefusalMetadata = new(StatusCodes.Status400BadRequest, typeof(Refusal), ["application/problem+json"]);

    /// <summary>Every operation refuses in the same shape, with any status, so the document says that in place of Wolverine's own guesses.</summary>
    private static Task DescribeRefusalsAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellation)
    {
        var refusal = operation.Responses![StatusCodes.Status400BadRequest.ToString(CultureInfo.InvariantCulture)];
        refusal.Description = "The platform refused. The status code and the body say why.";
        foreach (var status in operation.Responses.Keys.Where(status => !status.StartsWith('2')).ToArray()) operation.Responses.Remove(status);
        operation.Responses["4XX"] = operation.Responses["5XX"] = refusal;
        return Task.CompletedTask;
    }

    /// <summary>Answers a failed API request with a <see cref="Refusal"/>. It goes before authentication and routing.</summary>
    public static void UseApiRefusals(this IApplicationBuilder app) =>
        app.UseWhen(http => http.Request.Path.StartsWithSegments(Prefix), api => api.Use(Refusals.AnswerAsync));

    public static void MapApi(this WebApplication app)
    {
        app.MapWolverineEndpoints(options =>
        {
            options.AddParameterHandlingStrategy<SignedInMemberParameter>();
            options.ConfigureEndpoints(chain => chain.Metadata.WithMetadata(RefusalMetadata));
        });
        if (app.Services.GetRequiredService<DevelopmentSignInOption>().On) DevelopmentEndpoints.Map(app);
        SignInEndpoints.MapChallenge(app);
        if (app.Environment.IsDevelopment()) app.MapOpenApi(DocumentPath);
    }

    /// <summary>
    /// Where the pages reach this API while they share its host: <c>Api:Address</c>, or the address that the server
    /// listens on.
    /// </summary>
    public static Uri AddressOf(IServiceProvider services)
    {
        if (services.GetRequiredService<IConfiguration>()["Api:Address"] is { Length: > 0 } configured) return new(configured);
        var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var own = BindingAddress.Parse(addresses.OrderBy(address => address.StartsWith("https", StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
            ?? throw new InvalidOperationException("The server has no address yet. Set Api:Address."));
        // A server that listens on every address names none that a client can call.
        return new($"{own.Scheme}://{(own.Host is "+" or "*" or "0.0.0.0" or "[::]" ? "localhost" : own.Host)}:{own.Port}");
    }
}
