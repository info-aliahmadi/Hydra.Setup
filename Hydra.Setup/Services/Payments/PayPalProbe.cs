using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Hydra.Setup.Services.Payments;

public sealed class PayPalProbe(HttpClient client)
{
    public async Task<Check> VerifyAsync(PaymentDraft draft, CancellationToken token)
    {
        // Use fixed PayPal hosts so a storefront URL cannot redirect credentials.
        var endpoint = draft.Mode switch
        {
            "Sandbox" => "https://api-m.sandbox.paypal.com/v1/oauth2/token",
            "Live" => "https://api-m.paypal.com/v1/oauth2/token",
            _ => throw new ArgumentException("Unknown PayPal environment.")
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        var credentials = Encoding.UTF8.GetBytes($"{draft.ClientId}:{draft.ClientSecret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" });
        using var response = await client.SendAsync(request, token);
        if (!response.IsSuccessStatusCode)
            return new("PayPal", response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                ? "PayPal rejected these credentials. Check the environment, client ID and secret."
                : "PayPal could not verify the credentials. Try again later.", false);
        // Check for a token without storing it or returning it to the wizard.
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
        if (body.RootElement.ValueKind != JsonValueKind.Object ||
            !body.RootElement.TryGetProperty("access_token", out var access) || access.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(access.GetString()))
            return new("PayPal", "PayPal did not return an access token.", false);
        return new("PayPal", $"{draft.Mode} credentials verified. No order was created.", true);
    }
}
