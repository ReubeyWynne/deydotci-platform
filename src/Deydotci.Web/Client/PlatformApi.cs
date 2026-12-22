using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Deydotci.Web.Client;

/// <summary>
/// The platform's API, one method for each operation. Every method throws <see cref="RefusedException"/> when the API
/// refuses.
/// </summary>
public sealed class PlatformApi(HttpClient http)
{
    // Sessions and sign-in

    public Task<SessionView> Session(CancellationToken cancellation) => Get<SessionView>("session", cancellation);

    public Task SignOut(CancellationToken cancellation) => Send(HttpMethod.Delete, "session", cancellation);

    public Task SignInForDevelopment(DevelopmentSignIn body, CancellationToken cancellation) => Send(HttpMethod.Post, "development/session", body, cancellation);

    public Task CheckSignIn(string provider, bool link, CancellationToken cancellation) =>
        Send(HttpMethod.Get, $"sign-in/{Id(provider)}{(link ? "?link=true" : "")}", cancellation);

    public Task<SignInAnswer> CompleteSignIn(CancellationToken cancellation) => Read<SignInAnswer>(new(HttpMethod.Post, "sign-in/complete"), cancellation);

    public Task<SignInAnswer> Register(RegisterAccount body, CancellationToken cancellation) => Post<RegisterAccount, SignInAnswer>("sign-in/register", body, cancellation);

    public Task<SignInAnswer> Link(LinkAccount body, CancellationToken cancellation) => Post<LinkAccount, SignInAnswer>("sign-in/link", body, cancellation);

    // Provisioning and joining

    public Task<ProvisioningView> Provision(ProvisionRoot body, CancellationToken cancellation) => Post<ProvisionRoot, ProvisioningView>("provisioning", body, cancellation);

    public Task<ProvisioningView> Provisioning(string request, CancellationToken cancellation) => Get<ProvisioningView>($"provisioning/{Id(request)}", cancellation);

    public Task RetryProvisioning(string request, CancellationToken cancellation) => Send(HttpMethod.Post, $"provisioning/{Id(request)}/retry", cancellation);

    public Task<InvitationView> OpenInvitation(string secret, CancellationToken cancellation) =>
        Post<InvitationSecret, InvitationView>("invitations/open", new(secret), cancellation);

    public Task<JoinView> AcceptInvitation(string secret, CancellationToken cancellation) =>
        Post<InvitationSecret, JoinView>("invitations/accept", new(secret), cancellation);

    public Task<JoinView> Join(string join, CancellationToken cancellation) => Get<JoinView>($"joins/{Id(join)}", cancellation);

    public Task RetryJoin(string join, CancellationToken cancellation) => Send(HttpMethod.Post, $"joins/{Id(join)}/retry", cancellation);

    // Organisations

    public Task<OrganisationView> Organisation(string org, CancellationToken cancellation) => Get<OrganisationView>($"orgs/{Id(org)}", cancellation);

    public Task AddUnit(string org, AddUnit body, CancellationToken cancellation) => Send(HttpMethod.Post, $"orgs/{Id(org)}/units", body, cancellation);

    public Task SetSignInPolicy(string org, SetSignInPolicy body, CancellationToken cancellation) =>
        Send(HttpMethod.Put, $"orgs/{Id(org)}/sign-in-policy", body, cancellation);

    // Members and grants

    public Task<MembersView> Members(string org, int? page, CancellationToken cancellation) => Get<MembersView>($"orgs/{Id(org)}/members{PageOf(page)}", cancellation);

    public Task<InvitationIssued> Invite(string org, InviteMember body, CancellationToken cancellation) =>
        Post<InviteMember, InvitationIssued>($"orgs/{Id(org)}/invitations", body, cancellation);

    public Task AddMemberForDevelopment(string org, AddDevelopmentMember body, CancellationToken cancellation) =>
        Send(HttpMethod.Post, $"development/orgs/{Id(org)}/members", body, cancellation);

    public Task EndMembership(string org, string member, CancellationToken cancellation) =>
        Send(HttpMethod.Delete, $"orgs/{Id(org)}/members/{Id(member)}", cancellation);

    public Task Grant(string org, string member, GrantRole body, CancellationToken cancellation) =>
        Send(HttpMethod.Post, $"orgs/{Id(org)}/members/{Id(member)}/grants", body, cancellation);

    public Task Revoke(string org, string member, string grant, CancellationToken cancellation) =>
        Send(HttpMethod.Delete, $"orgs/{Id(org)}/members/{Id(member)}/grants/{Id(grant)}", cancellation);

    // Workforce

    public Task<WorkersView> Workers(string org, int? page, CancellationToken cancellation) => Get<WorkersView>($"orgs/{Id(org)}/workers{PageOf(page)}", cancellation);

    public Task RegisterWorker(string org, RegisterWorker body, CancellationToken cancellation) => Send(HttpMethod.Post, $"orgs/{Id(org)}/workers", body, cancellation);

    public async Task<string> ExportWorkers(string org, CancellationToken cancellation)
    {
        using var response = await SendAsync(new(HttpMethod.Get, $"orgs/{Id(org)}/workers.csv"), cancellation);
        return await response.Content.ReadAsStringAsync(cancellation);
    }

    public Task<WorkerDetailView> Worker(string org, string worker, CancellationToken cancellation) =>
        Get<WorkerDetailView>($"orgs/{Id(org)}/workers/{Id(worker)}", cancellation);

    public Task RecordDetail(string org, string worker, DetailKind kind, RecordDetail body, CancellationToken cancellation) =>
        Send(HttpMethod.Put, $"orgs/{Id(org)}/workers/{Id(worker)}/details/{kind}", body, cancellation);

    public Task<DisclosedDetail> Disclose(string org, string worker, DiscloseDetail body, CancellationToken cancellation) =>
        Post<DiscloseDetail, DisclosedDetail>($"orgs/{Id(org)}/workers/{Id(worker)}/disclosures", body, cancellation);

    public Task<DisclosuresView> Disclosures(string org, int? page, CancellationToken cancellation) =>
        Get<DisclosuresView>($"orgs/{Id(org)}/disclosures{PageOf(page)}", cancellation);

    private static string Id(string value) => Uri.EscapeDataString(value);

    private static string PageOf(int? page) => page is null ? "" : $"?page={page}";

    private Task<T> Get<T>(string path, CancellationToken cancellation) => Read<T>(new(HttpMethod.Get, path), cancellation);

    private Task<TAnswer> Post<TBody, TAnswer>(string path, TBody body, CancellationToken cancellation) =>
        Read<TAnswer>(new(HttpMethod.Post, path) { Content = Json(body) }, cancellation);

    private async Task Send(HttpMethod method, string path, CancellationToken cancellation) =>
        (await SendAsync(new(method, path), cancellation)).Dispose();

    private async Task Send<T>(HttpMethod method, string path, T body, CancellationToken cancellation) =>
        (await SendAsync(new(method, path) { Content = Json(body) }, cancellation)).Dispose();

    private async Task<T> Read<T>(HttpRequestMessage request, CancellationToken cancellation)
    {
        using var response = await SendAsync(request, cancellation);
        return await response.Content.ReadFromJsonAsync(TypeOf<T>(), cancellation) ?? throw new JsonException("The API sent an empty answer.");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        request.RequestUri = new("api/" + request.RequestUri, UriKind.Relative);
        using (request)
        {
            var response = await http.SendAsync(request, cancellation);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                var status = (int)response.StatusCode;
                var refusal = response.Content.Headers.ContentType?.MediaType == "application/problem+json"
                    ? await response.Content.ReadFromJsonAsync(ContractsJson.Default.Refusal, cancellation) : null;
                throw new RefusedException((refusal ?? new(status, null)) with { Status = status });
            }
        }
    }

    private static JsonContent Json<T>(T body) => JsonContent.Create(body, TypeOf<T>());

    private static JsonTypeInfo<T> TypeOf<T>() => (JsonTypeInfo<T>)ContractsJson.Default.GetTypeInfo(typeof(T))!;
}
