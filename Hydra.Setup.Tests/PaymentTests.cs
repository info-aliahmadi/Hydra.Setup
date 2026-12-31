using System.Net;
using System.Text;
using Hydra.Setup.Services.Payments;
using Xunit;

namespace Hydra.Setup.Tests;

public class PaymentTests
{
    private static readonly PaymentDraft Draft = new("Online", "PayPal", "Sandbox", "demo", "private-value", "", "Sandbox", true);

    [Theory]
    [InlineData("Sandbox", "api-m.sandbox.paypal.com")]
    [InlineData("Live", "api-m.paypal.com")]
    public async Task TestOnlyRequestsAnOAuthToken(string mode, string host)
    {
        using var http = new HttpClient(new FakeProvider(host, HttpStatusCode.OK));
        var check = await new PayPalProbe(http).VerifyAsync(Draft with { Mode = mode }, default);
        Assert.True(check.Ready);
        Assert.DoesNotContain("fake-token", check.Value);
    }

    [Fact]
    public async Task RejectedCredentialsDoNotPass()
    {
        using var http = new HttpClient(new FakeProvider("api-m.sandbox.paypal.com", HttpStatusCode.Unauthorized));
        var check = await new PayPalProbe(http).VerifyAsync(Draft, default);
        Assert.False(check.Ready);
        Assert.DoesNotContain(Draft.ClientSecret, check.Value);
    }

    [Fact]
    public void ReviewRechecksShopCurrencyAndCredentials()
    {
        Assert.True(PaymentDraft.Review(Draft, Draft, "USD").Ready);
        Assert.False(PaymentDraft.Review(Draft, Draft, "IRT").Ready);
        Assert.Null(Draft.Error("EUR"));
        Assert.NotNull((Draft with { ClientSecret = "" }).Error("USD"));
        Assert.NotNull((Draft with { Mode = "Other" }).Error("USD"));
        Assert.False(Draft.MatchesPayPal(Draft with { Mode = "Live" }));
        Assert.False(Draft.MatchesPayPal(Draft with { ClientSecret = "changed" }));
        // A processor only makes sense for online payments.
        Assert.Null((Draft with { Method = "Disabled", Provider = null }).Error("IRT"));
        Assert.NotNull((Draft with { Method = "Disabled" }).Error("USD"));
        Assert.NotNull((Draft with { Provider = null }).Error("USD"));
        Assert.NotNull((Draft with { Provider = "FutureProvider" }).Error("USD"));
        var zarinpal = Draft with { Provider = "Zarinpal", MerchantId = Guid.NewGuid().ToString() };
        Assert.Null(zarinpal.Error("IRT"));
        Assert.NotNull(zarinpal.Error("EUR"));
        var section = PaymentDraft.Review(Draft, Draft, "USD");
        Assert.All(section.Rows, row => Assert.DoesNotContain(Draft.ClientSecret, row.Value));
    }

    private sealed class FakeProvider(string host, HttpStatusCode code) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://{host}/v1/oauth2/token", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("demo:private-value")),
                request.Headers.Authorization?.Parameter);
            Assert.Equal("grant_type=client_credentials", await request.Content!.ReadAsStringAsync(token));
            return new(code) { Content = new StringContent("""{"access_token":"fake-token"}""") };
        }
    }
}
