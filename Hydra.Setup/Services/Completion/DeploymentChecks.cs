using System.Net;
using System.Text.Json;
using Hydra.Setup.Services.Initialization;

namespace Hydra.Setup.Services.Completion;

internal sealed record DeploymentReport(string Origin, bool Backend, bool Storefront, bool Login)
{
    internal bool Ready => Backend && Storefront && Login;
}

internal sealed class DeploymentChecks(HttpClient client, IConfiguration config)
{
    internal async Task<DeploymentReport> RunAsync(Checkpoint state, CancellationToken token)
    {
        using var json = JsonDocument.Parse(state.Files.Backend);
        var origin = json.RootElement.GetProperty("CoreOrigin").GetProperty("Url").GetString()!;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.HostNameType != UriHostNameType.Dns || origin != uri.GetLeftPart(UriPartial.Authority) ||
            uri.UserInfo.Length != 0) throw new InvalidDataException();
        var pushKey = json.RootElement.GetProperty("WebPush").GetProperty("PublicKey").GetString()!;
        var api = config.GetValue("Setup:BackendPort", 5000);
        var front = config.GetValue("Setup:FrontendPort", 3000);

        // Never make a server-side request to a host entered in a wizard form.
        var backend = Probe(api, "/internal/ready", HttpStatusCode.NoContent, request =>
            request.Headers.Add("X-Hydra-Installation", state.Id.ToString("N")));
        var build = Probe(front, "/internal/ready", HttpStatusCode.NoContent, request =>
        {
            request.Headers.Add("X-Hydra-Origin", origin);
            request.Headers.Add("X-Hydra-Push-Key", pushKey);
        });
        var home = Probe(front, "/", HttpStatusCode.OK);
        var login = Probe(front, "/login", HttpStatusCode.OK);
        await Task.WhenAll(backend, build, home, login);
        return new(origin, await backend, await build && await home, await login);

        async Task<bool> Probe(int port, string path, HttpStatusCode expected, Action<HttpRequestMessage>? configure = null)
        {
            if (port is < 1 or > 65535) return false;
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}{path}");
            configure?.Invoke(request);
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                return response.StatusCode == expected && (expected != HttpStatusCode.OK ||
                    response.Content.Headers.ContentType?.MediaType == "text/html");
            }
            catch (HttpRequestException) { return false; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        }
    }
}
