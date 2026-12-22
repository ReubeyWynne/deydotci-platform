using System.Globalization;
using System.Text.Json.Serialization;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using OpenIddict.Validation.AspNetCore;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

/// <summary>The HTTP API under <c>/api</c>, and everything that a request to it needs.</summary>
public static class ApiSetup
{
    public const string Prefix = "/api";

    /// <summary>The audience that the identity host writes into a token for this API.</summary>
    public const string Audience = "deydotci-platform";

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
        services.AddSingleton<MemberLookup>();
        services.AddScoped<Joins>();
        services.AddScoped<ProvisioningRequests>();
        services.AddSingleton<IAuthorizationHandler, MemberAuthorization>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, RefusedAccess>();
        // A host can have a token of its own for the change signals. Every other operation needs a token that names a person.
        services.AddAuthorization(options => options.DefaultPolicy = new AuthorizationPolicyBuilder(options.DefaultPolicy)
            .RequireAssertion(context => Caller.Of(context.User) is not null).Build());
        services.AddSingleton(new IdentityProviders(configuration.GetSection("Providers").GetChildren().Select(provider => new IdentityProvider(provider.Key, provider.Value ?? provider.Key))));
        // Only an access token from the identity host opens this API. It reads no cookie, so another site can't use a
        // person's browser against it. The host fetches the issuer's public keys once and then checks tokens by itself.
        services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        services.AddOpenIddict().AddValidation(options =>
        {
            options.SetIssuer(new Uri(configuration["Identity:Issuer"] ?? throw new InvalidOperationException("Set Identity:Issuer.")));
            // Where this host reads the issuer's keys, when it can't reach the address that browsers use.
            if (configuration["Identity:MetadataAddress"] is { Length: > 0 } metadata)
                options.Configure(validation => validation.ConfigurationEndpoint = new Uri(metadata));
            options.AddAudiences(Audience);
            options.UseSystemNetHttp();
            options.UseAspNetCore();
        });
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
        app.MapSignals();
        if (app.Environment.IsDevelopment()) app.MapOpenApi(DocumentPath);
    }
}
