using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Hydra.Setup.Services.Notifications;

public sealed class TwilioProbe(HttpClient client)
{
    public async Task<Check> RunAsync(SmsSettings settings, string? recipient, CancellationToken token)
    {
        var account = "https://api.twilio.com/2010-04-01/Accounts/" + settings.Sid;
        using var request = recipient == null
            ? new HttpRequestMessage(HttpMethod.Get, account + ".json")
            : new HttpRequestMessage(HttpMethod.Post, account + "/Messages.json")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["From"] = settings.From, ["To"] = recipient,
                    ["Body"] = "This test SMS was requested from Hydra Setup."
                })
            };
        var credential = Encoding.ASCII.GetBytes(settings.Sid + ":" + settings.Token);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credential));
        using var response = await client.SendAsync(request, token);
        if (!response.IsSuccessStatusCode)
            return new("sms", (int)response.StatusCode is 401 or 403 ? "ProbeLogin" : "ProbeFailed", false);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        var status = json.RootElement.GetProperty("status").GetString();
        var accepted = recipient == null ? status == "active"
            : status is "accepted" or "queued" or "sending" or "sent" or "delivered";
        return new("sms", accepted ? (recipient == null ? "ProbeSms" : "ProbeSmsSent") : "ProbeFailed", accepted);
    }
}
